using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using ChatTwo.Code;
using ChatTwo.Resources;
using ChatTwo.Util;
using Dalamud.Game.Chat;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Hooking;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Text.Expressions;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;

namespace ChatTwo;

public class MessageManager : IAsyncDisposable
{
    public const int MessageDisplayLimit = 10_000;

    private Plugin Plugin { get; }
    public MessageStore Store { get; }

    private Dictionary<ChatType, NameFormatting> Formats { get; } = [];
    private ulong LastContentId { get; set; }

    // Messages go into the PendingSync queue first, which will be consumed one
    // at a time in the main thread. This is to delay the async processing until
    // after we've received the content ID from the ContentIdResolver hook.
    //
    // After that, the message is enqueued in the PendingAsync queue, which will
    // be consumed in a separate thread and perform more processing (emotes,
    // URLs) as well as inserting the message into the database.
    private Queue<PendingMessage> PendingSync { get; } = [];
    private readonly object PendingSyncLock = new();
    private volatile bool restoreHistoryPending = true;
    private ConcurrentQueue<PendingMessage> PendingAsync { get; } = [];
    private readonly AutoResetEvent PendingWake = new(false);
    private bool acceptingMessages = true;
    private int historyGeneration;
    // The worker publishes live tells only; history loading never opens windows.
    private readonly ConcurrentQueue<Message> LiveTellPopouts = new();
    // Explicit menu actions are consumed before windows draw, even if auto pop-outs are disabled.
    private (ulong Receiver, string Name, uint World)? manualTellRequest;
    private readonly object AutoTellTabLock = new();
    // UI-thread bookkeeping only; readers have separate, read-only SQLite connections.
    private sealed class ConversationLoad(ulong receiver, string name, uint world)
    {
        public readonly ulong Receiver = receiver;
        public readonly string Name = name;
        public readonly uint World = world;
        public Task<Message[]>? Work;
        public bool Loaded;
        public long RetryAfter;
    }
    private readonly Dictionary<Tab, ConversationLoad> conversationLoads = new();
    private readonly SemaphoreSlim conversationReadGate = new(1, 1);
    private readonly Thread PendingMessageThread;
    private readonly CancellationTokenSource PendingThreadCancellationToken = new();

    private Hook<RaptureLogModule.Delegates.AddMsgSourceEntry>? ContentIdResolverHook { get; init; }

    public ulong CurrentContentId
    {
        get
        {
            var contentId = Plugin.PlayerState.ContentId;
            return contentId == 0 ? LastContentId : contentId;
        }
    }

    public unsafe MessageManager(Plugin plugin)
    {
        Plugin = plugin;

        // Fail closed rather than opening a fresh database after a migration error.
        Store = new MessageStore(plugin, DatabasePath());

        PendingMessageThread = new Thread(() => ProcessPendingMessages(PendingThreadCancellationToken.Token))
        {
            IsBackground = true,
            Name = "ChatBeacon message writer"
        };

        ContentIdResolverHook = Plugin.GameInteropProvider.HookFromAddress<RaptureLogModule.Delegates.AddMsgSourceEntry>(RaptureLogModule.MemberFunctionPointers.AddMsgSourceEntry, ContentIdResolver);
        ContentIdResolverHook.Enable();
        PendingMessageThread.Start();

        Plugin.ChatGui.ChatMessageUnhandled += ChatMessage;
        Plugin.Framework.Update += OnFrameworkUpdate;
        Plugin.ClientState.Logout += Logout;
    }

    public async ValueTask DisposeAsync()
    {
        ContentIdResolverHook?.Dispose();
        Plugin.ClientState.Logout -= Logout;
        Plugin.Framework.Update -= OnFrameworkUpdate;
        Plugin.ChatGui.ChatMessageUnhandled -= ChatMessage;

        // Stop accepting new callbacks before draining the last batch.
        lock (PendingSyncLock)
        {
            acceptingMessages = false;
            DrainPendingSync();
        }
        await PendingThreadCancellationToken.CancelAsync();
        var timeout = 10_000; // 10s
        while (timeout > 0)
        {
            if (!PendingMessageThread.IsAlive)
                break;

            timeout -= 100;
            await Task.Delay(100);
            Plugin.Log.Debug("Sleeping because PendingMessageThread thread still alive");
        }

        if (!PendingMessageThread.IsAlive)
        {
            lock (PendingSyncLock) PendingWake.Dispose();
            PendingThreadCancellationToken.Dispose();
            Store.Dispose();
        }
        else
        {
            Plugin.Log.Warning("ChatBeacon message writer did not finish within the shutdown timeout; closing its resources after the writer exits.");
            _ = Task.Run(() =>
            {
                PendingMessageThread.Join();
                lock (PendingSyncLock) PendingWake.Dispose();
                PendingThreadCancellationToken.Dispose();
                Store.Dispose();
            });
        }
    }

    public static string DatabasePath()
    {
        return Path.Join(Plugin.Interface.ConfigDirectory.FullName, "chatbeacon-sqlite.db");
    }

    private void Logout(int logoutType, int logoutCode)
    {
        restoreHistoryPending = false;
        Interlocked.Increment(ref historyGeneration);
        DrainPendingSync();
        LastContentId = 0;
        while (LiveTellPopouts.TryDequeue(out _)) { }
        manualTellRequest = null;
        conversationLoads.Clear();
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        var contentId = Plugin.PlayerState.ContentId;
        if (contentId != 0)
            LastContentId = contentId;

        DrainPendingSync();
        if (restoreHistoryPending && contentId != 0 && Plugin.ClientState.IsLoggedIn)
        {
            restoreHistoryPending = false;
            FilterAllTabsAsync(onLogin: true);
        }
    }

    internal void RequestHistoryRestore() => restoreHistoryPending = true;

    private void DrainPendingSync()
    {
        lock (PendingSyncLock)
        {
            bool queued = false;
            while (PendingSync.TryDequeue(out var pending))
            {
                PendingAsync.Enqueue(pending);
                queued = true;
            }
            if (queued) PendingWake.Set();
        }
    }

    private void ProcessPendingMessages(CancellationToken token)
    {
        WaitHandle[] wakeHandles = [PendingWake, token.WaitHandle];
        while (!token.IsCancellationRequested || !PendingAsync.IsEmpty)
        {
            if (PendingAsync.TryDequeue(out var pendingMessage))
            {
                try
                {
                    ProcessMessage(pendingMessage, persistOnly: token.IsCancellationRequested);
                }
                catch (Exception ex)
                {
                    Plugin.Log.Error(ex, "Error processing pending message");
                }
            }
            else
            {
                // Wake immediately on a new batch or shutdown; no idle polling.
                WaitHandle.WaitAny(wakeHandles);
            }
        }
    }

    public void ClearAllTabs()
    {
        // Invalidate in-flight reloads before clearing tabs.
        Interlocked.Increment(ref historyGeneration);
        // Tab replacement and logout must not reuse a previous character's load state.
        conversationLoads.Clear();
        foreach (var tab in Plugin.Config.Tabs)
            tab.Clear();
    }

    public void FilterAllTabs(bool onLogin = false, ulong? receiverId = null, int? requestedGeneration = null)
    {
        int generation = requestedGeneration ?? Volatile.Read(ref historyGeneration);
        var receiver = receiverId ?? CurrentContentId;
        if (receiver == 0 || PendingThreadCancellationToken.IsCancellationRequested ||
            generation != Volatile.Read(ref historyGeneration)) return;
        DateTimeOffset? since = null;
        if (!Plugin.Config.FilterIncludePreviousSessions || (onLogin && !Plugin.Config.LoadPreviousSession))
            since = Plugin.GameStarted;

        using var messages = Store.GetMostRecentMessages(receiver, since);

        // We store the pending messages to be added to the chat log in a
        // temporary list, and apply them all at once after filtering.
        var pendingTabs = SnapshotTabs().Select(tab => (tab, new List<Message>())).ToList();
        foreach (var message in messages)
        {
            if (PendingThreadCancellationToken.IsCancellationRequested ||
                generation != Volatile.Read(ref historyGeneration)) return;
            foreach (var (tab, pendingMessages) in pendingTabs)
                if (tab.Matches(message)) pendingMessages.Add(message);
        }

        // Recheck under the destination list's lock, not just before
        // acquiring it. ClearAllTabs invalidates the generation before clearing.
        bool StillCurrent() => !PendingThreadCancellationToken.IsCancellationRequested &&
            Plugin.ClientState.IsLoggedIn && CurrentContentId == receiver &&
            generation == Volatile.Read(ref historyGeneration);
        if (!StillCurrent()) return;
        foreach (var (tab, pendingMessages) in pendingTabs)
            tab.Messages.AddSortPrune(pendingMessages, MessageDisplayLimit, StillCurrent);

        if (!messages.DidError) return;

        WrapperUtil.AddNotification(Language.LoadMessages_Error, NotificationType.Error);

        // A decoder failure is not user consent to delete history. Leave the
        // original rows intact so a later decoder or archive can recover them.
        Plugin.Log.Warning($"History load skipped {messages.FailedMessageIds().Count} identified unreadable rows; originals retained.");
    }

    public void FilterAllTabsAsync(bool onLogin = false)
    {
        var receiver = CurrentContentId;
        if (receiver == 0) return;
        int generation = Interlocked.Increment(ref historyGeneration);
        Task.Run(() =>
        {
            var stopwatch = Stopwatch.StartNew();
            try
            {
                FilterAllTabs(onLogin, receiver, generation);
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, "Error in FilterAllTabs");
            }

            Plugin.Log.Debug($"FilterAllTabs took {stopwatch.ElapsedMilliseconds}ms");
        });
    }

    public (SeString? Sender, SeString? Message) LastMessage = (null, null);
    private void ChatMessage(IChatMessage message)
    {
        LastMessage = (message.Sender, message.Message);
        Plugin.Social.Enqueue(message);

        var pendingMessage = new PendingMessage
        {
            Receiver = CurrentContentId,
            ReceivedAt = DateTimeOffset.UtcNow,
            ContentId = 0,
            AccountId = 0,
            LogKind = message.LogKind,
            SourceKind = message.SourceKind,
            TargetKind = message.TargetKind,
            Sender = message.Sender,
            Content = message.Message,
        };

        // Update colour codes.
        GlobalParametersCache.Refresh();

        // We delay messages to be handed off to the async processing thread
        // in the next tick, otherwise we can't get the content ID from the hook
        // below.
        lock (PendingSyncLock)
        {
            if (acceptingMessages) PendingSync.Enqueue(pendingMessage);
        }
    }

    // This hook is called immediately after receiving a message with the
    // message's content ID. If multiple messages are received in the same tick,
    // this will be called for each message immediately after ChatMessage is
    // called for each message.
    private unsafe void ContentIdResolver(RaptureLogModule* agent, ulong contentId, ulong accountId, int messageIndex, ushort worldId, ushort chatType)
    {
        try
        {
            ContentIdResolverHook?.Original(agent, contentId, accountId, messageIndex, worldId, chatType);
            lock (PendingSyncLock)
            {
                if (PendingSync.Count == 0) return;
                PendingSync.Last().ContentId = contentId;
                PendingSync.Last().AccountId = accountId;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Error in ContentIdResolver");
        }
    }

    private void ProcessMessage(PendingMessage pendingMessage, bool persistOnly = false)
    {
        var chatCode = new ChatCode(pendingMessage.LogKind, pendingMessage.SourceKind, pendingMessage.TargetKind);

        NameFormatting? formatting = null;
        if (pendingMessage.Sender.Payloads.Count > 0)
            formatting = FormatFor(chatCode.Type);

        var senderChunks = new List<Chunk>();
        if (formatting is { IsPresent: true })
        {
            senderChunks.Add(new TextChunk(ChunkSource.None, null, formatting.Before) { FallbackColor = chatCode.Type });
            senderChunks.AddRange(ChunkUtil.ToChunks(pendingMessage.Sender, ChunkSource.Sender, chatCode.Type));
            senderChunks.Add(new TextChunk(ChunkSource.None, null, formatting.After) { FallbackColor = chatCode.Type });
        }

        var contentChunks = ChunkUtil.ToChunks(pendingMessage.Content, ChunkSource.Content, chatCode.Type).ToList();
        var message = new Message(pendingMessage.Receiver, pendingMessage.ContentId, pendingMessage.AccountId, chatCode, senderChunks, contentChunks, pendingMessage.Sender, pendingMessage.Content, pendingMessage.ReceivedAt);

        var isBattle = message.Code.IsBattle();
        var isCraftOrGather = message.Code.IsCraftOrGather();
        if ((!isBattle && !isCraftOrGather) || (isBattle && Plugin.Config.DatabaseBattleMessages) || (isCraftOrGather && Plugin.Config.DatabaseGatherCraftMessages))
        {
            try { Store.UpsertMessage(message); }
            catch (Exception ex)
            {
                // Storage failure must not hide a live chat message. Retain
                // the original ID and continue to deliver it to the UI.
                Plugin.Log.Error(ex, "ChatBeacon could not save a message to history; live delivery will continue.");
            }
        }

        if (persistOnly || PendingThreadCancellationToken.IsCancellationRequested || pendingMessage.Receiver != CurrentContentId) return;

        // Publish the live conversation event independently of the selected tab,
        // unread filtering and optional web-interface delivery. The UI drain
        // deduplicates the triggering message against normal tab distribution.
        bool incoming = chatCode.Type == ChatType.TellIncoming;
        bool outgoing = chatCode.Type == ChatType.TellOutgoing;
        if (((incoming && (Plugin.Config.BeaconAutoTellPopouts || Plugin.Config.BeaconConversationList)) ||
             (outgoing && Plugin.Config.BeaconAutoOutgoingTellPopouts)) && LiveTellPopouts.Count < 256)
            LiveTellPopouts.Enqueue(message);

        var tabs = SnapshotTabs();
        // Use the same snapshot for the selected tab and distribution.
        int selectedIndex = Plugin.LastTab;
        var currentTab = selectedIndex >= 0 && selectedIndex < tabs.Length ? tabs[selectedIndex] : null;
        var currentTabId = currentTab?.Identifier;
        var currentMatches = currentTab?.Matches(message) == true;
        foreach (var tab in tabs)
        {
            var unread = !(tab.UnreadMode == UnreadMode.Unseen && currentTab != tab && currentMatches);

            if (tab.Matches(message))
            {
                tab.AddMessage(message, tab.BeaconConversation ? chatCode.Type == ChatType.TellIncoming : unread);

                if (tab.Identifier == currentTabId)
                    Plugin.ServerCore.SendNewMessage(message);
            }
        }

    }

    // Called when a private tab is actually displayed, including after docking,
    // opening an old tab, settings replacement, login or reopening a pop-out.
    // Never clear the current list: live messages can arrive while the query runs.
    internal string? EnsureConversationHistory(Tab tab)
    {
        if (!tab.BeaconConversation || !tab.TellTarget.IsSet()) return null;
        if (!Plugin.ClientState.IsLoggedIn || Plugin.ClientState.IsPvP || PlayerUtil.ScreenshotMode ||
            Plugin.PlayerState.ContentId == 0) return null;
        var receiver = Plugin.PlayerState.ContentId;
        var name = tab.TellTarget.Name;
        var world = tab.TellTarget.World;
        if (!conversationLoads.TryGetValue(tab, out var load) || load.Receiver != receiver ||
            load.World != world || !string.Equals(load.Name, name, StringComparison.OrdinalIgnoreCase))
        {
            load = new ConversationLoad(receiver, name, world);
            conversationLoads[tab] = load;
        }

        if (load.Loaded) return null;
        if (load.Work is { IsCompleted: true } completed)
        {
            load.Work = null;
            if (completed.IsCompletedSuccessfully)
            {
                // Apply only to the same live tab and logged-in character.
                if (!Plugin.Config.Tabs.Contains(tab) || Plugin.PlayerState.ContentId != receiver) return null;
                tab.Messages.AddSortPrune(completed.Result.Where(m => m.Receiver == receiver && tab.Matches(m)), MessageDisplayLimit);
                load.Loaded = true;
                return null;
            }
            load.RetryAfter = Environment.TickCount64 + 10_000;
            Plugin.Log.Warning("Could not restore private conversation history. Saved rows were not modified.");
        }
        if (load.Work != null) return "Restoring saved conversation...";
        if (Environment.TickCount64 < load.RetryAfter) return "History unavailable — retrying shortly.";

        var path = DatabasePath();
        var token = PendingThreadCancellationToken.Token;
        load.Work = Task.Run(async () =>
        {
            await conversationReadGate.WaitAsync(token).ConfigureAwait(false);
            try { return BeaconConversationArchive.ReadConversation(path, receiver, name, world, token); }
            finally { conversationReadGate.Release(); }
        }, token);
        // Observe faults even if the tab was removed before the task completed.
        _ = load.Work.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
        return "Restoring saved conversation...";
    }

    internal void InvalidateConversationHistory(Tab tab)
    {
        // A rapid close/reopen can reuse an in-flight read instead of queuing a
        // redundant full scan. A completed load is refreshed on the next open.
        if (conversationLoads.TryGetValue(tab, out var load) && load.Work is { IsCompleted: false }) return;
        conversationLoads.Remove(tab);
    }

    // Called only on the UI thread after an explicit archive selection.
    internal string OpenArchivedConversation(ulong receiver, string name, uint worldId, Message[] history)
    {
        if (!Plugin.ClientState.IsLoggedIn || Plugin.ClientState.IsPvP || PlayerUtil.ScreenshotMode ||
            Sheets.IsInForay() || receiver == 0 || Plugin.PlayerState.ContentId != receiver)
            return "The current character or game state changed. Reopen the archive.";
        if (string.IsNullOrWhiteSpace(name) || !Sheets.WorldSheet.TryGetRow(worldId, out var world) || !world.IsPublic)
            return "This saved character's world is no longer available for replies.";

        lock (AutoTellTabLock)
        {
            var tabs = Plugin.Config.Tabs;
            var conversation = tabs.FirstOrDefault(t => t.BeaconConversation && t.TellTarget.IsSet() &&
                t.TellTarget.World == worldId && string.Equals(t.TellTarget.Name, name, StringComparison.OrdinalIgnoreCase));
            if (conversation == null)
            {
                if (tabs.Count(t => t.BeaconConversation) >= 200)
                    return "Conversation list is full. Remove an old conversation tab first; saved history stays in the database.";
                conversation = TabsUtil.VanillaTellExclusive;
                conversation.Name = name + " @ " + world.Name.ExtractText();
                conversation.BeaconConversation = true;
                conversation.AllSenderMessages = false;
                conversation.TellTarget = new ChatTwo.GameFunctions.Types.TellTarget(name, worldId, 0, ChatTwo.GameFunctions.Types.TellReason.Direct);
                conversation.SupportsInput = true;
                conversation.UnhideOnActivity = true;
                conversation.IndependentHide = true;
                conversation.HideDuringCutscenes = Plugin.Config.HideDuringCutscenes;
                conversation.HideInBattle = Plugin.Config.HideInBattle;
                conversation.PopOut = false;
                tabs.Add(conversation);
                Plugin.SettingsWindow.SyncLiveTabWindow(conversation, created: true);
            }
            conversation.Messages.AddSortPrune(history.Where(m => m.Receiver == receiver && conversation.Matches(m)), MessageDisplayLimit);
            conversation.LastActivity = Environment.TickCount64;
            conversation.Unread = 0;
            if (conversation.PopOut)
                Plugin.ChatLog.RevealArchivedPopout(conversation.Identifier);
            else
                Plugin.ChatLog.ChangeTab(tabs.IndexOf(conversation));
        }
        Plugin.SaveConfig();
        return "";
    }

    private Tab[] SnapshotTabs()
    {
        lock (AutoTellTabLock) return Plugin.Config.Tabs.ToArray();
    }

    // Called from the player popup while a chat window is drawing. Do not
    // modify tabs or switch windows in the middle of that draw.
    internal void QueueManualTell(string name, uint world)
    {
        manualTellRequest = (Plugin.PlayerState.ContentId, name, world);
    }

    private void DrainManualTell()
    {
        if (manualTellRequest is not { } request) return;
        manualTellRequest = null;
        if (!Plugin.ClientState.IsLoggedIn || Plugin.ClientState.IsPvP || PlayerUtil.ScreenshotMode ||
            Sheets.IsInForay() || request.Receiver == 0 ||
            Plugin.PlayerState.ContentId != request.Receiver || string.IsNullOrWhiteSpace(request.Name) ||
            !Sheets.WorldSheet.TryGetRow(request.World, out var world) || !world.IsPublic)
            return;

        lock (AutoTellTabLock)
        {
            var tabs = Plugin.Config.Tabs;
            var conversation = tabs.FirstOrDefault(t => t.BeaconConversation && t.TellTarget.IsSet() &&
                t.TellTarget.World == request.World &&
                string.Equals(t.TellTarget.Name, request.Name, StringComparison.OrdinalIgnoreCase));
            bool created = conversation == null;
            if (conversation == null)
            {
                if (tabs.Count(t => t.BeaconConversation) >= 200)
                {
                    WrapperUtil.AddNotification("Conversation list is full. Remove an old conversation tab first; saved history is retained.", NotificationType.Error);
                    return;
                }
                conversation = TabsUtil.VanillaTellExclusive;
                conversation.Name = request.Name + " @ " + world.Name.ExtractText();
                conversation.BeaconConversation = true;
                conversation.AllSenderMessages = false;
                conversation.TellTarget = new ChatTwo.GameFunctions.Types.TellTarget(request.Name, request.World, 0, ChatTwo.GameFunctions.Types.TellReason.Direct);
                conversation.SupportsInput = true;
                conversation.UnhideOnActivity = true;
                conversation.IndependentHide = true;
                conversation.HideDuringCutscenes = Plugin.Config.HideDuringCutscenes;
                conversation.HideInBattle = Plugin.Config.HideInBattle;
                tabs.Add(conversation);
            }

            conversation.LastActivity = Environment.TickCount64;
            conversation.SupportsInput = true;
            conversation.BeaconKeepConversationDocked = false;
            if (!conversation.PopOut)
            {
                // Explicit opens do not consume the automatic-open preference.
                // Preserve at least one tab in the main chat.
                int fallback = tabs.FindIndex(t => !t.PopOut && !ReferenceEquals(t, conversation));
                int index = tabs.IndexOf(conversation);
                if (fallback < 0)
                {
                    Plugin.ChatLog.ChangeTab(index);
                    Plugin.SettingsWindow.SyncLiveTabWindow(conversation, created);
                    Plugin.SaveConfig();
                    return;
                }
                if (Plugin.LastTab == index) { Plugin.LastTab = fallback; Plugin.WantedTab = fallback; }
                else if (Plugin.WantedTab == index) Plugin.WantedTab = fallback;
                conversation.PopOut = true;
            }
            // Existing windows are revealed immediately; newly registered
            // windows consume the same pending reveal flag on their first draw.
            conversation.BeaconAutoRevealPending = true;
            Plugin.ChatLog.RevealArchivedPopout(conversation.Identifier);
            Plugin.SettingsWindow.SyncLiveTabWindow(conversation, created);
        }
        // History is restored lazily by EnsureConversationHistory on display.
        Plugin.SaveConfig();
    }

    // Called from Plugin.Draw before WindowSystem.Draw. All tab/window changes stay
    // on the UI thread, never inside the background message processing loop.
    internal void DrainTellPopouts()
    {
        DrainManualTell();
        foreach (var tab in conversationLoads.Keys.ToArray())
            if (!Plugin.Config.Tabs.Contains(tab)) conversationLoads.Remove(tab);
        if ((!Plugin.Config.BeaconAutoTellPopouts && !Plugin.Config.BeaconAutoOutgoingTellPopouts && !Plugin.Config.BeaconConversationList) || !Plugin.ClientState.IsLoggedIn ||
            Plugin.ClientState.IsPvP || PlayerUtil.ScreenshotMode || Sheets.IsInForay())
        {
            while (LiveTellPopouts.TryDequeue(out _)) { }
            return;
        }
        // Synchronize automatic conversation changes into the open settings
        // editor instead of delaying live tells until the editor closes.
        if (Plugin.ObjectTable.LocalPlayer is not { } self) return;
        var receiver = Plugin.PlayerState.ContentId;
        if (receiver == 0) return;
        bool changed = false;
        for (int i = 0; i < 64 && LiveTellPopouts.TryDequeue(out var message); i++)
        {
            if (message.Receiver != receiver || DateTimeOffset.UtcNow - message.Date > TimeSpan.FromMinutes(5)) continue;
            bool outgoing = message.Code.Type == ChatType.TellOutgoing;
            if (outgoing && !Plugin.Config.BeaconAutoOutgoingTellPopouts) continue;
            if (!outgoing && message.Code.Type != ChatType.TellIncoming) continue;
            // Outgoing native tell events link the recipient in SenderSource.
            // Never infer a recipient from message text, the draft or current tab.
            var peers = message.SenderSource.Payloads.OfType<Dalamud.Game.Text.SeStringHandling.Payloads.PlayerPayload>()
                .Where(p => !string.IsNullOrWhiteSpace(p.PlayerName) && p.World.RowId != 0 &&
                    !(p.World.RowId == self.HomeWorld.RowId && string.Equals(p.PlayerName, self.Name.TextValue, StringComparison.OrdinalIgnoreCase)))
                .DistinctBy(p => (p.PlayerName.ToUpperInvariant(), p.World.RowId)).Take(2).ToArray();
            if (peers.Length != 1) continue;
            var sender = peers[0];
            if (!Sheets.WorldSheet.TryGetRow(sender.World.RowId, out var world) || !world.IsPublic) continue;
            lock (AutoTellTabLock)
            {
                var tabs = Plugin.Config.Tabs;
                var conversation = tabs.FirstOrDefault(t => t.BeaconConversation && t.TellTarget.IsSet() &&
                    t.TellTarget.World == sender.World.RowId && string.Equals(t.TellTarget.Name, sender.PlayerName, StringComparison.OrdinalIgnoreCase));
                int limit = Math.Clamp(Plugin.Config.BeaconMaxTellPopouts, 1, 20);
                bool autoOpen = outgoing ? Plugin.Config.BeaconAutoOutgoingTellPopouts : Plugin.Config.BeaconAutoTellPopouts;
                bool room = autoOpen && tabs.Count(t => t.BeaconConversation && t.PopOut) < limit;
                if (conversation is null)
                {
                    if ((!room && !Plugin.Config.BeaconConversationList) || tabs.Count(t => t.BeaconConversation) >= 200) continue; // Normal chat/history retain every tell.
                    conversation = TabsUtil.VanillaTellExclusive;
                    conversation.Name = sender.PlayerName + " @ " + world.Name.ExtractText();
                    conversation.BeaconConversation = true;
                    conversation.AllSenderMessages = false;
                    conversation.TellTarget = new ChatTwo.GameFunctions.Types.TellTarget(sender.PlayerName, sender.World.RowId, 0, ChatTwo.GameFunctions.Types.TellReason.Direct);
                    conversation.SupportsInput = true;
                    conversation.UnhideOnActivity = true;
                    conversation.IndependentHide = true;
                    conversation.HideDuringCutscenes = Plugin.Config.HideDuringCutscenes;
                    conversation.HideInBattle = Plugin.Config.HideInBattle;
                    conversation.PopOut = room;
                    conversation.BeaconAutoRevealPending = room;
                    Plugin.Log.Debug("ChatBeacon: New live tell conversation created; outgoing: {Outgoing}; automatic window requested: {Room}", outgoing, room);
                    tabs.Add(conversation);
                    Plugin.SettingsWindow.SyncLiveTabWindow(conversation, created: true);
                    changed = true;
                }
                else if (!conversation.PopOut && !conversation.BeaconKeepConversationDocked && room && (outgoing || Plugin.Config.BeaconReopenTellPopouts))
                {
                    // Leave at least one ordinary tab in the main chat window.
                    int fallback = tabs.FindIndex(t => !t.PopOut && !ReferenceEquals(t, conversation));
                    if (fallback >= 0)
                    {
                        int index = tabs.IndexOf(conversation);
                        if (Plugin.LastTab == index) { Plugin.LastTab = fallback; Plugin.WantedTab = fallback; }
                        else if (Plugin.WantedTab == index) Plugin.WantedTab = fallback;
                        conversation.SupportsInput = true;
                        conversation.PopOut = true;
                        conversation.BeaconAutoRevealPending = true;
                        Plugin.Log.Debug("ChatBeacon: Live tell requested reopening a private window; outgoing: {Outgoing}", outgoing);
                        Plugin.SettingsWindow.SyncLiveTabWindow(conversation, created: false);
                        changed = true;
                    }
                }
                // An existing window can be behind the main chat or collapsed.
                // Request the same non-focusing visual reveal as a new pop-out
                // on an eligible incoming tell. Never reopen a closed window
                // against the user's reopen preference or window limit.
                if (!outgoing && autoOpen && conversation.PopOut)
                    conversation.BeaconAutoRevealPending = true;

                // MessageList deduplicates by message ID whether tab distribution
                // or the live event reaches the conversation first.
                if (conversation.Messages.TryAddPrune(message, MessageDisplayLimit) && !outgoing) conversation.NoteUnread();
                conversation.LastActivity = Environment.TickCount64;
            }
        }
        if (changed) Plugin.SaveConfig();
    }

    public class NameFormatting
    {
        public string Before { get; private set; } = string.Empty;
        public string After { get; private set; } = string.Empty;
        public bool IsPresent { get; private set; } = true;

        public static NameFormatting Empty()
        {
            return new NameFormatting { IsPresent = false, };
        }

        public static NameFormatting Of(string before, string after)
        {
            return new NameFormatting
            {
                Before = before,
                After = after,
            };
        }
    }

    private NameFormatting FormatFor(ChatType type)
    {
        if (Formats.TryGetValue(type, out var cached))
            return cached;

        var formats = Sheets.LogKindSheet.GetRow((uint)type).Format.ToList();
        static bool IsStringParam(ReadOnlySePayload payload, byte num)
        {
            if (payload.MacroCode != MacroCode.String)
                return false;

            return payload.TryGetExpression(out var expr1)
                && expr1.TryGetParameterExpression(out var expressionType, out var operand)
                && expressionType == (byte)ExpressionType.LocalString
                && operand.TryGetInt(out var lstrIndex)
                && lstrIndex == num;
        }

        var firstStringParam = formats.FindIndex(payload => IsStringParam(payload, 1));
        var secondStringParam = formats.FindIndex(payload => IsStringParam(payload, 2));

        if (firstStringParam == -1 || secondStringParam == -1)
            return NameFormatting.Empty();

        var before = formats
            .GetRange(0, firstStringParam)
            .Where(payload => payload.Type == ReadOnlySePayloadType.Text)
            .Select(text => Encoding.UTF8.GetString(text.Body.Span));
        var after = formats
            .GetRange(firstStringParam + 1, secondStringParam - firstStringParam)
            .Where(payload => payload.Type == ReadOnlySePayloadType.Text)
            .Select(text => Encoding.UTF8.GetString(text.Body.Span)); // Can't use `ToString()` as it defaults to macro

        var nameFormatting = NameFormatting.Of(string.Join("", before), string.Join("", after));
        Formats[type] = nameFormatting;

        return nameFormatting;
    }

    private class PendingMessage
    {
        public ulong Receiver; // Capture at receipt, not later on the background writer.
        public DateTimeOffset ReceivedAt;
        public ulong ContentId; // 0 if unknown
        public ulong AccountId; // 0 if unknown
        public XivChatType LogKind;
        public XivChatRelationKind SourceKind;
        public XivChatRelationKind TargetKind;
        public required SeString Sender;
        public required SeString Content;
    }
}
