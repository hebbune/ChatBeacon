using System.Globalization;
using System.Numerics;
using ChatTwo.Code;
using ChatTwo.GameFunctions.Types;
using ChatTwo.Resources;
using ChatTwo.Ui.Handler;
using ChatTwo.Util;
using Dalamud.Interface.Style;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Lumina.Extensions;

namespace ChatTwo.Ui;

public class Popout : Window, IChatWindow
{
    private readonly Plugin Plugin;
    private readonly Tab Tab;
    internal bool IsFor(Tab tab) => ReferenceEquals(Tab, tab);
    private bool privateColorPushed;
    private long lastInputFrame = -2;
    private long timestampTooltipResumeAt;
    // Match the main Messenger history window: bounded draw work, not a
    // history retention limit. A message ID pins older pages across arrivals.
    private const int PrivatePageSize = RegressionPolicy.PrivatePageSize;
    private const float PrivateEdgeTolerance = 6f;
    private Guid? privateEndId, privateAnchorId;
    private int privateEndHint;
    private float privateAnchorOffset, privateLastScroll, privateLastMax;
    private bool privateInitialized, privateSettling;

    // Cache only the scalar width, not a duplicate message string. Entries
    // are scoped to this window and bounded to two pages of history.
    private readonly BoundedRenderCache<Guid, (WeakReference<List<Chunk>> Content, int FontRevision, float FontSize, float Width)> privateWidths = new(400);

    private float MeasurePrivateBody(Message message)
    {
        int revision = Plugin.FontManager.FontRevision;
        float fontSize = ImGui.GetFontSize();
        var content = message.Content;
        if (privateWidths.TryGet(message.Id, out var cached) &&
            cached.Content.TryGetTarget(out var previousContent) && ReferenceEquals(previousContent, content) &&
            cached.FontRevision == revision && cached.FontSize == fontSize)
            return cached.Width;

        var plain = string.Concat(content.Select(chunk => chunk.StringValue()));
        if (string.IsNullOrWhiteSpace(plain)) plain = " ";
        float width = ImGui.CalcTextSize(plain).X;
        privateWidths.Store(message.Id, (new WeakReference<List<Chunk>>(content), revision, fontSize, width));
        return width;
    }

    internal bool DrewInputInFrame(long frame) => lastInputFrame == frame;
    internal bool CanResumeInput(long frame) =>
        Tab.BeaconConversation && Tab.PopOut && Tab.SupportsInput && !Tab.InputDisabled &&
        Tab.TellTarget.IsSet() && IsOpen && Collapsed != true &&
        lastInputFrame >= frame - 1 &&
        Plugin.Config.Tabs.Contains(Tab) && Plugin.ClientState.IsLoggedIn &&
        !Plugin.ClientState.IsPvP && !PlayerUtil.ScreenshotMode &&
        !(Plugin.Config.HideWhenUiHidden && Plugin.GameGui.GameUiHidden);

    internal void CancelInputRequest()
    {
        InputHandler.Activate = false;
        InputHandler.FocusedPreview = false;
        InputHandler.CancelPrivateRefocus();
    }

    internal void RequestInput()
    {
        // If the text box is already active, Enter belongs to that input
        // (send), not to a second focus request.
        if (InputHandler.InputFocused) return;
        InputHandler.Activate = true;
        LastActivityTime = Environment.TickCount64;
        InputHandler.LastActivityTime = LastActivityTime;
    }
    internal void Reveal()
    {
        LastActivityTime = Environment.TickCount64;
        IsOpen = true;
        Collapsed = false;
        CollapsedCondition = ImGuiCond.Always;
        BringToFront();
    }

    private long FrameTime; // set every frame
    private long LastActivityTime = Environment.TickCount64;

    private readonly string ChatChannelPicker = "chat-popout-channel-picker";

    public readonly InputHandler InputHandler;

    public Vector2 LastWindowPos { get; set; } = Vector2.Zero;
    public Vector2 LastWindowSize { get; set; } = Vector2.Zero;
    public HideState CurrentHideState { get; set; } = HideState.None;

    public Popout(Plugin plugin, Tab tab, int idx) : base($"{tab.Name}##popout")
    {
        Plugin = plugin;
        Tab = tab;

        InputHandler = new InputHandler(this, plugin, $"ChatLog{idx}-{tab.Name}");

        Size = tab.BeaconConversation ? new Vector2(420, 250) : new Vector2(350, 350);
        SizeCondition = ImGuiCond.FirstUseEver;

        IsOpen = true;
        RespectCloseHotkey = false;
        DisableWindowSounds = true;

        ChatChannelPicker += $"-{idx}-{tab.Name}";
    }

    public override void PreOpenCheck()
    {
        if (!Tab.PopOut)
            IsOpen = false;

        var alpha = Tab.IndependentOpacity ? Tab.Opacity : Plugin.Config.WindowAlpha;
        BgAlpha = Math.Clamp(alpha, 0f, 100f) / 100f;
    }

    public override bool DrawConditions()
    {
        FrameTime = Environment.TickCount64;
        // Conversation titles contain real names. Hide these windows in screenshot mode.
        if (Tab.BeaconConversation && (PlayerUtil.ScreenshotMode || !Plugin.ClientState.IsLoggedIn || Plugin.ClientState.IsPvP)) return false;

        var isHidden = Tab.IndependentHide
            ? HideStateHelper.HideStateCheck(this, Tab.HideInBattle, Tab.HideDuringCutscenes, Tab.HideWhenNotLoggedIn, false)
            : Plugin.ChatLog.IsHidden;

        if (isHidden)
            return false;

        if (!Plugin.Config.HideWhenInactive || (!Plugin.Config.InactivityHideActiveDuringBattle && Plugin.InBattle) || !Tab.UnhideOnActivity)
        {
            LastActivityTime = FrameTime;
            return true;
        }

        // Activity in the tab, this popout window, or the main chat log window.
        var lastActivityTime = Math.Max(Tab.LastActivity, LastActivityTime);
        lastActivityTime = Math.Max(lastActivityTime, InputHandler.LastActivityTime);
        return FrameTime - lastActivityTime <= 1000 * Plugin.Config.InactivityHideTimeout;
    }

    public override void PreDraw()
    {
        if (Plugin.Config is { BeaconThemeEnabled: false, OverrideStyle: true, ChosenStyle: not null })
            StyleModel.GetConfiguredStyles()?.FirstOrDefault(style => style.Name == Plugin.Config.ChosenStyle)?.Push();

        privateColorPushed = Plugin.Config.BeaconThemeEnabled && Tab.BeaconConversation && Plugin.Config.BeaconSeparatePrivateColor;
        if (privateColorPushed) ImGui.PushStyleColor(ImGuiCol.WindowBg, Plugin.Config.BeaconPrivateColor with { W = 1f });
        Flags = Tab.BeaconConversation ? ImGuiWindowFlags.NoFocusOnAppearing : ImGuiWindowFlags.None;
        if (Tab.BeaconConversation && Tab.BeaconAutoRevealPending)
        {
            // A reopened conversation can inherit its old collapsed state.
            // Keep the request until the actual window draws.
            Collapsed = false;
            CollapsedCondition = ImGuiCond.Always;
        }
        if (!Plugin.Config.ShowPopOutTitleBar && !Tab.BeaconConversation)
            Flags |= ImGuiWindowFlags.NoTitleBar;

        if (!Tab.CanMove)
            Flags |= ImGuiWindowFlags.NoMove;

        if (!Tab.CanResize)
            Flags |= ImGuiWindowFlags.NoResize;

    }

    public override void Draw()
    {
        using var id = ImRaii.PushId($"popout-{Tab.Identifier}");

        LastWindowSize = ImGui.GetWindowSize();
        LastWindowPos = ImGui.GetWindowPos();
        if (Tab.BeaconConversation)
        {
            if (Tab.BeaconAutoRevealPending)
            {
                // Raise the visual window once, without focusing it or changing
                // the remembered input recipient. Leave docked tabs alone.
                if (!ImGui.IsWindowDocked())
                    ImGuiP.BringWindowToDisplayFront(ImGuiP.GetCurrentWindow());
                Tab.BeaconAutoRevealPending = false;
                Plugin.Log.Debug("ChatBeacon: Automatically requested private window drawn.");
            }
            if (Tab.SupportsInput && !Tab.InputDisabled)
            {
                lastInputFrame = Plugin.ChatLog.InputFocusFrame;
                if (ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows) && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                    Plugin.ChatLog.RememberPrivateInput(this);
                if (InputHandler.Activate) ImGui.SetWindowFocus();
            }
            if (ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows)) Tab.Unread = 0;
            var contentStart = ImGui.GetCursorScreenPos();
            BeaconTheme.DrawGlow(Plugin.Config, contentStart - new Vector2(2), contentStart + ImGui.GetContentRegionAvail() + new Vector2(2));
        }

        if (ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows))
            LastActivityTime = FrameTime;

        if (!Plugin.Config.ShowPopOutTitleBar && !Tab.BeaconConversation)
        {
            ImGui.TextUnformatted(Tab.Name);
            ImGui.Separator();
        }

        var remainingHeight = Tab.SupportsInput
            ? Plugin.ChatLog.GetRemainingHeightForMessageLog(false)
            : ImGui.GetContentRegionAvail().Y;

        // Measure only this window's own nonempty draft, before laying out
        // history. The preview is read-only and never changes input focus.
        float draftPreviewHeight = 0f;
        bool fullDraftTooltip = false;
        string draftPreview = InputHandler.ChatInput;
        if (Tab.BeaconConversation && Tab.SupportsInput && !Tab.InputDisabled &&
            Plugin.Config.BeaconLongPrivateDraftPreview && draftPreview.Length > 0)
        {
            var style = ImGui.GetStyle();
            float width = ImGui.GetContentRegionAvail().X;
            float buttonSpace = ImGuiUtil.CalcIconButtonSize().X + style.ItemSpacing.X;
            float availableInput = width - buttonSpace;
            if (availableInput > buttonSpace + 32f) availableInput -= buttonSpace;
            availableInput = MathF.Max(1f, availableInput - 2f * style.FramePadding.X);
            if (ImGui.CalcTextSize(draftPreview).X > availableInput)
            {
                fullDraftTooltip = true;
                // Leave at least two history rows. Very small windows use the
                // full-draft hover tooltip instead of squeezing out history.
                float wrapWidth = MathF.Max(1f, width - 2f * style.WindowPadding.X - style.ScrollbarSize - 4f);
                float wanted = ImGui.CalcTextSize(draftPreview, false, wrapWidth).Y +
                    ImGui.GetTextLineHeightWithSpacing() + 2f * style.WindowPadding.Y + 2f * style.ItemSpacing.Y;
                float cap = MathF.Min(remainingHeight * .45f,
                    remainingHeight - 2f * ImGui.GetTextLineHeightWithSpacing() - style.ItemSpacing.Y);
                if (cap >= ImGui.GetTextLineHeightWithSpacing() * 2f)
                {
                    draftPreviewHeight = MathF.Min(wanted, cap);
                    remainingHeight -= draftPreviewHeight + style.ItemSpacing.Y;
                }
            }
        }

        if (Tab.BeaconConversation && Plugin.Config.BeaconMessengerPrivateLayout)
            DrawMessengerConversationLog(remainingHeight);
        else
            Plugin.ChatLog.DrawMessageLog(Tab, InputHandler.PayloadHandler, remainingHeight, false);

        if (!Tab.SupportsInput)
            return;

        if (draftPreviewHeight > 0f)
        {
            // A bounded scrollable region above the composer; the original
            // single-line input remains the only editable/sendable field.
            using var previewBg = ImRaii.PushColor(ImGuiCol.ChildBg, Plugin.Config.BeaconControlColor with { W = .65f }, Plugin.Config.BeaconThemeEnabled);
            using var preview = ImRaii.Child("##cb-long-private-draft", new Vector2(-1, draftPreviewHeight));
            if (preview.Success)
            {
                ImGui.TextDisabled("Draft preview");
                using var wrap = ImRaii.TextWrapPos(0f);
                ImGui.TextUnformatted(draftPreview);
            }
        }

        // This tab has a fixed channel, so we force this channel to be always set as current
        if (Tab.Channel is not null)
            Tab.CurrentChannel.SetChannel(Tab.Channel.Value);

        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero))
            Plugin.ChatLog.DrawChannelName(Tab);

        if (ImGuiUtil.IconButton(FontAwesomeIcon.Comment) && Tab.Channel is null)
            ImGui.OpenPopup(ChatChannelPicker);

        if (Tab.Channel is not null && ImGui.IsItemHovered())
            ImGuiUtil.Tooltip(Language.ChatLog_SwitcherDisabled);

        using (var popup = ImRaii.Popup(ChatChannelPicker))
        {
            if (popup)
            {
                foreach (var (name, channel) in GetValidPopupChannels())
                    if (ImGui.Selectable(name))
                        Tab.CurrentChannel.SetChannel(channel);
            }
        }

        ImGui.SameLine();

        var tellSpecial = false;
        var available = ImGui.GetContentRegionAvail().X;
        var pickerWidth = ImGuiUtil.CalcIconButtonSize().X + ImGui.GetStyle().ItemSpacing.X;
        bool showEmoji = !Tab.InputDisabled && available > pickerWidth + 32f;
        InputHandler.DrawInputArea(Tab, available - (showEmoji ? pickerWidth : 0f), ref tellSpecial, fullDraftTooltip);
        if (showEmoji)
        {
            ImGui.SameLine();
            InputHandler.EmojiPicker.DrawButton(InputHandler, Tab);
        }
        InputHandler.DrawMessageLength(Tab, tellSpecial);
    }

    private void DrawMessengerConversationLog(float childHeight)
    {
        using var clearChildBg = ImRaii.PushColor(ImGuiCol.ChildBg, Vector4.Zero);
        using var child = ImRaii.Child("##cb-messenger-messages", new Vector2(-1, childHeight));
        if (!child.Success)
            return;

        using var selection = InputHandler.PayloadHandler.TextSelection.Begin(Tab.Identifier);
        DrawConversationHeader();
        if (Plugin.MessageManager.EnsureConversationHistory(Tab) is { } historyStatus)
            ImGui.TextDisabled(historyStatus);
        ImGui.Spacing();

        using var messageFont = Plugin.FontManager.PushMessageFont(true);
        float scroll = ImGui.GetScrollY(), maxScroll = ImGui.GetScrollMaxY();
        bool atTop = scroll <= PrivateEdgeTolerance, atBottom = scroll >= maxScroll - PrivateEdgeTolerance;
        bool hovered = ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows);
        float wheel = hovered ? ImGui.GetIO().MouseWheel : 0f;
        bool follow = !privateInitialized || (atBottom && wheel <= 0f);
        long now = Environment.TickCount64;
        if (wheel != 0f) timestampTooltipResumeAt = now + 200;
        bool allowTimestampTooltip = now >= timestampTooltipResumeAt;
        try
        {
            using var messages = Tab.Messages.GetReadOnly(3);
            int count = messages.Count;
            int first = RegressionPolicy.HistoryFirst(count, Plugin.Config.MaxLinesToRender);
            int end = count;
            if (privateEndId is Guid pinned)
            {
                int found = -1;
                int hint = Math.Clamp(privateEndHint, first, count);
                for (int delta = 0; delta <= 8 && found < 0; delta++)
                {
                    int left = hint - delta, right = hint + delta;
                    if (left >= first && left < count && messages[left].Id == pinned) found = left;
                    else if (right >= first && right < count && messages[right].Id == pinned) found = right;
                }
                if (found < 0)
                    for (int i = first; i < count; i++)
                        if (messages[i].Id == pinned) { found = i; break; }
                end = found >= 0 ? found + 1 : Math.Min(count, first + PrivatePageSize);
                privateEndId = end < count ? messages[end - 1].Id : null;
                privateEndHint = end - 1;
            }
            int startLine = RegressionPolicy.PageStart(first, end);
            bool restoring = privateAnchorId.HasValue;
            bool movedToTop = privateLastScroll > PrivateEdgeTolerance && atTop;
            bool movedToBottom = privateLastScroll < privateLastMax - PrivateEdgeTolerance && atBottom;
            bool older = privateInitialized && !restoring && !privateSettling && startLine > first && atTop &&
                (wheel > 0f || (hovered && movedToTop && ImGui.IsMouseDown(ImGuiMouseButton.Left)));
            bool newer = !older && privateInitialized && !restoring && !privateSettling && end < count && atBottom &&
                (wheel < 0f || (hovered && movedToBottom && ImGui.IsMouseDown(ImGuiMouseButton.Left)));
            // Explicit controls also work with no scroll range or a touchpad.
            // Keep them separate from the measured message anchor coordinates.
            if (startLine > first && ImGui.SmallButton("Earlier messages##private-history"))
                older = !restoring && !privateSettling;
            if (older) newer = false;
            bool anchorFound = false;
            float anchorScroll = 0f;
            float firstRowY = ImGui.GetCursorPosY(), lastRowY = firstRowY;
            DateTimeOffset? lastTimestampShown = null;
            var rowStartX = ImGui.GetCursorPosX();

            for (var i = startLine; i < end; i++)
            {
                var message = messages[i];
                float rowY = ImGui.GetCursorPosY();
                if (i == startLine) firstRowY = rowY;
                if (i == end - 1) lastRowY = rowY;
                if (restoring && privateAnchorId == message.Id)
                {
                    anchorFound = true;
                    anchorScroll = rowY - privateAnchorOffset;
                }
                var outgoing = message.Code.Type == ChatType.TellOutgoing;
                var localTime = message.Date.ToLocalTime();
                bool newDay = lastTimestampShown.HasValue && localTime.Date != lastTimestampShown.Value.ToLocalTime().Date;
                bool showDivider = !lastTimestampShown.HasValue || newDay ||
                    (message.Date - lastTimestampShown.Value).TotalMinutes >= 5;
                if (Tab.DisplayTimestamp && showDivider)
                {
                    DrawCenteredTimestamp(localTime, newDay || localTime.Date != DateTime.Today);
                    lastTimestampShown = message.Date;
                }

                ImGui.SetCursorPosX(rowStartX);
                DrawBubbleMessage(message, outgoing, allowTimestampTooltip);
            }
            bool jumpLatest = false;
            if (end < count)
            {
                if (ImGui.SmallButton("Later messages##private-history") && !restoring && !privateSettling && !older)
                    newer = true;
                ImGui.SameLine();
                jumpLatest = ImGui.SmallButton("Latest##private-history");
            }
            if (jumpLatest)
            {
                privateEndId = null;
                privateAnchorId = null;
                // Resolve the scroll against the new page on its next draw.
                privateInitialized = false;
                privateSettling = false;
            }
            else if (restoring)
            {
                if (anchorFound) ImGui.SetScrollY(MathF.Max(0f, anchorScroll));
                else if (privateEndId == null) ImGui.SetScrollHereY(1f);
                else ImGui.SetScrollY(0f);
                privateAnchorId = null;
                privateSettling = true;
            }
            else if (older || newer)
            {
                int nextEnd = RegressionPolicy.NextPageEnd(first, end, count, older);
                privateAnchorId = messages[older ? startLine : end - 1].Id;
                privateAnchorOffset = (older ? firstRowY : lastRowY) - scroll;
                privateEndId = nextEnd < count ? messages[nextEnd - 1].Id : null;
                privateEndHint = nextEnd - 1;
            }
            else
            {
                if (follow && privateEndId == null && !privateSettling) ImGui.SetScrollHereY(1f);
                privateSettling = false;
            }
            if (!jumpLatest) privateInitialized = true;
            privateLastScroll = scroll;
            privateLastMax = maxScroll;
        }
        catch (ApplicationException)
        {
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Error drawing messenger conversation popout");
        }

        InputHandler.PayloadHandler.Draw();
    }

    private void DrawConversationHeader()
    {
        var name = Tab.TellTarget.Name;
        var worldName = string.Empty;
        if (Tab.TellTarget.World != 0 && Sheets.WorldSheet.TryGetRow(Tab.TellTarget.World, out var world))
            worldName = world.Name.ExtractText();

        ImGui.SetCursorPosX(MathF.Max(0f, (ImGui.GetContentRegionAvail().X - 220f) / 2f));
        ImGui.BeginGroup();
        ImGui.TextColored(Plugin.Social.NameColor(name, Tab.TellTarget.World) ?? Plugin.Config.BeaconAccent, string.IsNullOrWhiteSpace(name) ? Tab.Name : name);
        if (Plugin.Config.BeaconConversationWorlds && !string.IsNullOrWhiteSpace(worldName))
            ImGui.TextDisabled(worldName);
        ImGui.EndGroup();
        using (var menu = ImRaii.ContextPopupItem("##private-window-mode"))
        {
            if (menu.Success && ImGui.Selectable("Dock in main chat"))
            {
                Plugin.ChatLog.QueueTabWindowChoice(Tab, false);
                ImGui.CloseCurrentPopup();
            }
        }
        ImGui.SetCursorPosX(0f);
    }

    private void DrawCenteredTimestamp(DateTimeOffset localTime, bool includeDate)
    {
        BeaconMessenger.DrawTimeDivider(localTime, includeDate, true, false);
    }

    private void DrawBubbleMessage(Message message, bool outgoing, bool allowTimestampTooltip)
    {
        float avail = ImGui.GetContentRegionAvail().X;
        if (avail < 12f) return;
        float padX = MathF.Min(9f, avail * .12f), padY = 5f;
        float bodyWidth = MeasurePrivateBody(message);
        float maxWidth = MathF.Min(avail, MathF.Max(48f, avail * .82f));
        float minWidth = MathF.Min(maxWidth, 48f);
        float width = Math.Clamp(bodyWidth + padX * 2 + 6f, minWidth, maxWidth);
        float offset = outgoing ? avail - width : 0f;
        var row = ImGui.GetCursorScreenPos();
        var top = row + new Vector2(offset, 0);
        float inner = MathF.Max(1f, width - padX * 2);
        var draw = ImGui.GetWindowDrawList();
        // Render rich content in the foreground channel, then paint the measured
        // background behind it. No guessed line count, invisible button or second wrap pass.
        draw.ChannelsSplit(2);
        float bottom = top.Y + padY * 2 + ImGui.GetTextLineHeight();
        try
        {
            draw.ChannelsSetCurrent(1);
            ImGui.Indent(offset + padX);
            try
            {
                ImGui.SetCursorScreenPos(top + new Vector2(padX, padY));
                ImGui.BeginGroup();
                try
                {
                    var chunks = message.Content.Count == 0
                        ? new List<Chunk> { new TextChunk(ChunkSource.Content, null, " ") }
                        : message.Content;
                    InputHandler.ChunkHandler.DrawChunks(chunks, true, InputHandler.PayloadHandler, inner, top.X + width - padX);
                }
                finally { ImGui.EndGroup(); }
                bottom = MathF.Max(bottom, ImGui.GetItemRectMax().Y + padY);
            }
            finally { ImGui.Unindent(offset + padX); }
            draw.ChannelsSetCurrent(0);
            var end = new Vector2(top.X + width, bottom);
            var color = BeaconMessenger.BubbleColor(Plugin.Config, outgoing, BeaconMessenger.BubbleHovered(top, end));
            draw.AddRectFilled(top, end, ColourUtil.Vector4ToAbgr(color), float.IsFinite(Plugin.Config.BeaconBubbleRounding) ? Math.Clamp(Plugin.Config.BeaconBubbleRounding, 0f, 18f) : 8f);
        }
        finally { draw.ChannelsMerge(); }
        if (ImGui.IsMouseClicked(ImGuiMouseButton.Right) && ImGui.IsWindowHovered() &&
            ImGui.IsMouseHoveringRect(top, new Vector2(top.X + width, bottom)))
            InputHandler.PayloadHandler.OpenMessageContext(message);
        if (allowTimestampTooltip && Tab.DisplayTimestamp && ImGui.IsWindowHovered() &&
            ImGui.IsMouseHoveringRect(top, new Vector2(top.X + width, bottom)) &&
            message.Content.All(c => c.Link == null))
            ImGuiUtil.Tooltip(message.Date.ToLocalTime().ToString("F"));
        ImGui.SetCursorScreenPos(new Vector2(row.X, bottom + 2f));
        ImGui.Dummy(new Vector2(1f, 1f));
    }

    public override void PostDraw()
    {
        if (privateColorPushed) { ImGui.PopStyleColor(); privateColorPushed = false; }
        if (Collapsed == false && CollapsedCondition == ImGuiCond.Always) Collapsed = null;
        int index = Plugin.Config.Tabs.IndexOf(Tab);
        if (index >= 0 && index < Plugin.ChatLog.PopOutDocked.Count)
            Plugin.ChatLog.PopOutDocked[index] = ImGui.IsWindowDocked();

        if (Plugin.Config is { BeaconThemeEnabled: false, OverrideStyle: true, ChosenStyle: not null })
            StyleModel.GetConfiguredStyles()?.FirstOrDefault(style => style.Name == Plugin.Config.ChosenStyle)?.Pop();
    }

    public override void OnClose()
    {
        privateWidths.Clear();
        Plugin.ChatLog.ForgetPopout(Tab.Identifier);
        Plugin.WindowSystem.RemoveWindow(this);

        // Closing docks the same conversation; it never clears messages or deletes history.
        Tab.PopOut = false;
        Plugin.SettingsWindow.SyncLiveTabWindow(Tab, created: false);
        if (Tab.BeaconConversation)
            Plugin.MessageManager.InvalidateConversationHistory(Tab);
        Plugin.SaveConfig();
    }

    private Dictionary<string, InputChannel> GetValidPopupChannels()
    {
        var channels = new Dictionary<string, InputChannel>();
        foreach (var channel in Enum.GetValues<InputChannel>())
        {
            if (channel is InputChannel.Invalid or InputChannel.Tell)
                continue;

            var name = Sheets.LogFilterSheet.FirstOrNull(row => row.LogKind == (byte) channel.ToChatType())?.Name.ToString() ?? channel.ToChatType().Name();
            if (channel.IsLinkshell())
            {
                var lsName = GameFunctions.Chat.GetLinkshellName(channel.LinkshellIndex());
                if (string.IsNullOrWhiteSpace(lsName))
                    continue;

                name += $": {lsName}";
            }

            if (channel.IsCrossLinkshell())
            {
                var lsName = GameFunctions.Chat.GetCrossLinkshellName(channel.LinkshellIndex());
                if (string.IsNullOrWhiteSpace(lsName))
                    continue;

                name += $": {lsName}";
            }

            // Check if the linkshell with this index is registered in
            // the ExtraChat plugin by seeing if the command is
            // registered. The command gets registered only if a
            // linkshell is assigned (and even gets unassigned if the
            // index changes!).
            if (channel.IsExtraChatLinkshell() && !Plugin.CommandManager.Commands.ContainsKey(channel.Prefix()))
                continue;

            channels.Add(name, channel);
        }

        return channels;
    }
}
