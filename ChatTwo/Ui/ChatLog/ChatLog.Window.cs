using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using ChatTwo.Code;
using ChatTwo.GameFunctions;
using ChatTwo.GameFunctions.Types;
using ChatTwo.Resources;
using ChatTwo.Ui.Handler;
using ChatTwo.Util;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Interface;
using Dalamud.Interface.Style;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using FFXIVClientStructs.FFXIV.Client.UI;
using Dalamud.Bindings.ImGui;
using Lumina.Extensions;

namespace ChatTwo.Ui.ChatLog;

public partial class ChatLog : Window, IChatWindow
{
    private const string ChatChannelPicker = "chat-channel-picker";

    private readonly Plugin Plugin;
    public readonly InputHandler InputHandler;

    public bool TellSpecial;
    private readonly Stopwatch LastResize = new();
    private readonly Dictionary<Guid, (int Font, bool Worlds, bool OwnWorld)> messageFontRevisions = new();
    private readonly BeaconMessenger messenger = new();
    private bool bottomTabChanged;
    private int lastTabLayout = -1;

    // Used to detect channel changes for the webinterface
    public Chunk[] PreviousChannel = [];

    private unsafe ImGuiViewport* LastViewport;
    private bool DrewThisFrame;

    public bool IsHidden;
    public HideState CurrentHideState { get; set; } = HideState.None;

    public Vector2 LastWindowPos { get; set; } = Vector2.Zero;
    public Vector2 LastWindowSize { get; set; } = Vector2.Zero;

    public readonly List<bool> PopOutDocked = [];
    public readonly HashSet<Guid> PopOutWindows = [];
    private readonly Dictionary<Guid, Popout> activePopouts = new();
    private Popout? preferredPrivateInput;
    private (Tab Tab, bool PopOut)? pendingTabWindowChoice;
    internal long InputFocusFrame { get; private set; }

    internal void RememberPrivateInput(Popout window)
    {
        if (!Plugin.Config.BeaconPreferPrivateInput || !window.CanResumeInput(InputFocusFrame)) return;
        if (!ReferenceEquals(preferredPrivateInput, window))
            preferredPrivateInput?.CancelInputRequest();
        preferredPrivateInput = window;
        InputHandler.Activate = false;
        InputHandler.FocusedPreview = false;
    }

    internal void PreferMainInput()
    {
        preferredPrivateInput?.CancelInputRequest();
        preferredPrivateInput = null;
    }

    private bool TryResumePrivateInput(ChatActivatedArgs args)
    {
        // Only the ordinary open-chat activation is redirected. Explicit
        // channel/reply shortcuts, slash-command activation and native tells
        // keep their original main-chat semantics.
        if (args.ChannelSwitchInfo.Channel != null || args.ChannelSwitchInfo.Text != null ||
            !string.IsNullOrEmpty(args.Input) || !string.IsNullOrEmpty(args.AddIfNotPresent) ||
            args.TellSpecial || args.TellTarget != null || args.TellReason != null)
            return false;
        if (Plugin.Config.BeaconPreferPrivateInput && preferredPrivateInput is { } window &&
            window.CanResumeInput(InputFocusFrame))
        {
            InputHandler.Activate = false;
            InputHandler.FocusedPreview = false;
            window.RequestInput();
            return true;
        }
        return false;
    }

    internal void RevealArchivedPopout(Guid id)
    {
        if (activePopouts.TryGetValue(id, out var window)) window.Reveal();
    }

    internal void ForgetPopout(Guid id)
    {
        if (activePopouts.TryGetValue(id, out var window) && ReferenceEquals(preferredPrivateInput, window))
            PreferMainInput();
        PopOutWindows.Remove(id);
        activePopouts.Remove(id);
    }

    public ChatLog(Plugin plugin) : base($"{Plugin.PluginName}###chatbeacon")
    {
        Plugin = plugin;

        Size = new Vector2(920, 420);
        SizeCondition = ImGuiCond.FirstUseEver;

        PositionCondition = ImGuiCond.Always;

        IsOpen = true;
        RespectCloseHotkey = false;
        DisableWindowSounds = true;

        InputHandler = new InputHandler(this, plugin, "MainChatLog");

        Plugin.Commands.Register("/cbclear", "Clear the ChatBeacon chat log").Execute += ClearLog;
        Plugin.Commands.Register("/chatbeacon").Execute += ToggleChat;

        Plugin.ClientState.Login += Login;
        Plugin.ClientState.Logout += Logout;

        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, "ItemDetail", MoveTooltip);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, "ActionDetail", MoveTooltip);
    }

    public void Dispose()
    {
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PostUpdate, "ItemDetail", MoveTooltip);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PostUpdate, "ActionDetail", MoveTooltip);

        Plugin.ClientState.Logout -= Logout;
        Plugin.ClientState.Login -= Login;
        Plugin.Commands.Register("/chatbeacon").Execute -= ToggleChat;
        Plugin.Commands.Register("/cbclear").Execute -= ClearLog;
    }

    private void Logout(int _, int __)
    {
        PreferMainInput();
        InputHandler.ClearNativeLocationInsertions();
        Plugin.MessageManager.ClearAllTabs();
    }

    private void Login()
    {
        Plugin.MessageManager.RequestHistoryRestore();
    }

    public unsafe void Activated(ChatActivatedArgs args)
    {
        if (TryResumePrivateInput(args)) return;
        PreferMainInput();
        Plugin.Functions.Chat.EnsureInitialChannel();
        TellSpecial = args.TellSpecial;

        InputHandler.Activate = true;
        InputHandler.PlayedClosingSound = false;
        if (Plugin.Config.PlaySounds)
            UIGlobals.PlaySoundEffect(InputHandler.ChatOpenSfx);

        // Don't set the channel or text content when activating a disabled tab.
        if (Plugin.CurrentTab.InputDisabled)
        {
            // The closing sound would've been immediately played in this case.
            InputHandler.PlayedClosingSound = true;
            return;
        }

        if (args.AddIfNotPresent is { } nativeText)
        {
            if (!nativeText.StartsWith('/') &&
                (nativeText.Contains("<flag>", StringComparison.OrdinalIgnoreCase) ||
                 nativeText.Contains("<pos>", StringComparison.OrdinalIgnoreCase)))
            {
                // Native map insertion belongs to the main draft; do not send
                // it automatically or redirect it to a remembered private window.
                InputHandler.InsertNativeLocation(nativeText);
            }
            else if (!InputHandler.ChatInput.Contains(nativeText))
            {
                // Preserve the original behavior for other native activations.
                if (nativeText.StartsWith('/'))
                    InputHandler.ChatInput = nativeText;
                else
                    InputHandler.ChatInput += nativeText;
            }
        }

        if (args.Input != null)
        {
            // Replace the full chat input if it's a command
            if (args.Input.StartsWith('/'))
                InputHandler.ChatInput = args.Input;
            else
                InputHandler.ChatInput += args.Input;
        }

        var (info, reason, target) = (args.ChannelSwitchInfo, args.TellReason, args.TellTarget);
        if (info.Channel != null)
        {
            // Explicit channel shortcuts can temporarily override a fixed tab,
            // but must not permanently replace its configured sending channel.
            if (info.Permanent && Plugin.CurrentTab.Channel is { } fixedChannel &&
                (fixedChannel != info.Channel || (fixedChannel == InputChannel.Tell && Plugin.CurrentTab.TellTarget.IsSet())))
                info = new ChannelSwitchInfo(info.Channel, false, info.Rotate, info.Text);
            var targetChannel = info.Channel;
            if (info.Channel is InputChannel.Tell)
            {
                if (info.Rotate != RotateMode.None)
                {
                    var idx = Plugin.CurrentTab.CurrentChannel.TempChannel != InputChannel.Tell
                        ? 0 : info.Rotate == RotateMode.Reverse
                            ? -1 : 1;

                    var tellInfo = Plugin.Functions.Chat.GetTellHistoryInfo(idx);
                    if (tellInfo == null || reason == null) return;
                    var replyTarget = new TellTarget(tellInfo.Name, (ushort) tellInfo.World, tellInfo.ContentId, reason.Value);
                    if (!replyTarget.IsSet()) return;
                    if (info.Permanent)
                    {
                        SelectMainTell(Plugin.CurrentTab, replyTarget);
                        return;
                    }
                    Plugin.CurrentTab.CurrentChannel.TempTellTarget = replyTarget;
                }
                else
                {
                    if (target?.IsSet() != true) return;
                    if (info.Permanent)
                    {
                        Plugin.CurrentTab.CurrentChannel.TellTarget = target;
                    }
                    else
                    {
                        Plugin.CurrentTab.CurrentChannel.UseTempChannel = true;
                        Plugin.CurrentTab.CurrentChannel.TempTellTarget = target;
                    }
                }
            }
            else
            {
                Plugin.CurrentTab.CurrentChannel.TempTellTarget = null;
                if (info.Permanent)
                    Plugin.CurrentTab.CurrentChannel.TellTarget = null;
            }

            if (info.Channel is InputChannel.Linkshell1 or InputChannel.CrossLinkshell1 && info.Rotate != RotateMode.None)
            {
                var module = UIModule.Instance();

                // If any of these operations fail, do nothing.
                if (info.Permanent)
                {
                    // Rotate using the game's code.
                    if (info.Channel == InputChannel.Linkshell1)
                    {
                        Chat.RotateLinkshellHistory(info.Rotate);
                        targetChannel = info.Channel + (uint)module->LinkshellCycle;
                    }
                    else
                    {
                        Chat.RotateCrossLinkshellHistory(info.Rotate);
                        targetChannel = info.Channel + (uint)module->CrossWorldLinkshellCycle;
                    }
                }
                else
                {
                    targetChannel = Chat.ResolveTempInputChannel(Plugin.CurrentTab.CurrentChannel.TempChannel, info.Channel.Value, info.Rotate);
                }
            }

            if (targetChannel == null || !Chat.IsChannelOrExistingLinkshell(targetChannel.Value))
            {
                Plugin.Log.Warning($"Channel was set to an invalid value '{targetChannel}', ignoring");
                return;
            }

            if (info.Permanent)
            {
                Plugin.CurrentTab.CurrentChannel.ResetTempChannel();
                Plugin.Functions.Chat.SetChannelWithExtraChat(targetChannel);
            }
            else
            {
                Plugin.CurrentTab.CurrentChannel.UseTempChannel = true;
                Plugin.CurrentTab.CurrentChannel.TempChannel = targetChannel.Value;
            }
        }

        if (info.Text != null && InputHandler.ChatInput.Length == 0)
            InputHandler.ChatInput = info.Text;
    }

    public float GetRemainingHeightForMessageLog(bool supportsInputPreview)
    {
        var height = ImGui.GetContentRegionAvail().Y - ImGui.CalcTextSize("A").Y * 2 - ImGui.GetStyle().ItemSpacing.Y - ImGui.GetStyle().FramePadding.Y * 2;

        if (Plugin.Config.BeaconShowMessageLength)
            height -= global::ChatTwo.Ui.Handler.InputHandler.MessageLengthBarHeight;

        if (supportsInputPreview && Plugin.Config.PreviewPosition is PreviewPosition.Inside)
            height -= Plugin.InputPreview.PreviewHeight;

        return height;
    }

    public void ChangeTab(int index) {
        PreferMainInput();
        Plugin.WantedTab = index;
        InputHandler.LastActivityTime = InputHandler.FrameTime;
    }

    public void ChangeTabDelta(int offset)
    {
        var newIndex = (Plugin.LastTab + offset) % Plugin.Config.Tabs.Count;
        while (newIndex < 0)
            newIndex += Plugin.Config.Tabs.Count;
        ChangeTab(newIndex);
    }

    private void TabSwitched(Tab newTab, Tab previousTab)
    {
        PreferMainInput();
        // Use the fixed channel if set by the user, or set it to the current tabs channel if this tab wasn't accessed before
        if (newTab.Channel is not null)
        {
            newTab.CurrentChannel.SetChannel(newTab.Channel.Value);
            newTab.CurrentChannel.TellTarget = newTab.Channel == InputChannel.Tell && newTab.TellTarget.IsSet()
                ? newTab.TellTarget.Clone() : null;
        }
        else if (newTab.CurrentChannel.Channel is InputChannel.Invalid)
        {
            newTab.CurrentChannel = previousTab.CurrentChannel.Clone();
            if (newTab.CurrentChannel.Channel == InputChannel.Invalid)
                Plugin.Functions.Chat.RefreshInputChannel();
        }
        newTab.CurrentChannel.ResetTempChannel();
        TellSpecial = false;
        Plugin.Functions.Chat.SetChannelWithExtraChat(newTab.CurrentChannel.Channel);

        // Inform the webinterface about tab switch
        // TODO implement tabs in the webinterface
        Plugin.ServerCore.SendNewLogin();
    }

    public void BeginFrame()
    {
        InputFocusFrame++;
        DrewThisFrame = false;
    }

    public void FinalizeFrame()
    {
        if (!DrewThisFrame)
            InputHandler.InputFocused = false;
        // A collapsed/hidden/removed popout does not draw its input this frame.
        if (preferredPrivateInput is { } window && !window.DrewInputInFrame(InputFocusFrame))
            PreferMainInput();
    }

    public override void PreOpenCheck()
    {
        Flags = ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoFocusOnAppearing;
        if (!Plugin.Config.CanMove)
            Flags |= ImGuiWindowFlags.NoMove;

        if (!Plugin.Config.CanResize)
            Flags |= ImGuiWindowFlags.NoResize;

        if (!Plugin.Config.ShowTitleBar)
            Flags |= ImGuiWindowFlags.NoTitleBar;

        // Set this before Begin for every frame, not from an unrelated current window.
        BgAlpha = Math.Clamp(Plugin.Config.WindowAlpha, 0f, 100f) / 100f;
    }

    public override bool DrawConditions()
    {
        InputHandler.FrameTime = Environment.TickCount64;
        if (IsHidden)
            return false;

        if (!Plugin.Config.HideWhenInactive || (!Plugin.Config.InactivityHideActiveDuringBattle && Plugin.InBattle) ||  InputHandler.Activate)
        {
            InputHandler.LastActivityTime =  InputHandler.FrameTime;
            return true;
        }

        var currentTab = Plugin.CurrentTab; // local to avoid calling the getter repeatedly
        var lastActivityTime = Plugin.Config.Tabs
            .Where(tab => !tab.PopOut && (tab.UnhideOnActivity || tab == currentTab))
            .Select(tab => tab.LastActivity)
            .Append( InputHandler.LastActivityTime)
            .Max();
        return  InputHandler.FrameTime - lastActivityTime <= 1000 * Plugin.Config.InactivityHideTimeout;
    }

    public override void PreDraw()
    {
        if (Plugin.Config.KeepInputFocus &&  InputHandler.Activate)
            ImGui.SetWindowFocus(WindowName);

        if (Plugin.Config is { BeaconThemeEnabled: false, OverrideStyle: true, ChosenStyle: not null })
            StyleModel.GetConfiguredStyles()?.FirstOrDefault(style => style.Name == Plugin.Config.ChosenStyle)?.Push();
    }

    public override void PostDraw()
    {
        // Set Activate to false after draw to avoid repeatedly trying to focus
        // the text input in a tab with input disabled. The usual way that
        // Activate gets disabled is via the text input callback, but that
        // doesn't get called if the input is disabled.
        if (Plugin.CurrentTab.InputDisabled)
            InputHandler.Activate = false;

        if (Plugin.Config is { BeaconThemeEnabled: false, OverrideStyle: true, ChosenStyle: not null })
            StyleModel.GetConfiguredStyles()?.FirstOrDefault(style => style.Name == Plugin.Config.ChosenStyle)?.Pop();
    }

    public override void OnClose()
    {
        // We force the main log to be always open
        IsOpen = true;
    }

    public override void Draw()
    {
        DrewThisFrame = true;
        if (ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows) && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            PreferMainInput();
        try
        {
            DrawChatLog();
            InputHandler.AutoCompleteHandler.DrawAutoComplete();
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Error drawing Chat Log window");
            // Prevent recurring draw failures from constantly trying to grab
            // input focus, which breaks every other ImGui window.
            InputHandler.Activate = false;
        }
    }

    private void DrawScreenshotModeBanner()
    {
        if (!PlayerUtil.ScreenshotMode) return;

        var style = ImGui.GetStyle();
        float width = MathF.Max(1f, ImGui.GetContentRegionAvail().X);
        // Match the current theme rather than forcing a bright warning color.
        // The whole strip is a single accessible, clearly labelled exit action.
        var accent = Plugin.Config.BeaconThemeEnabled
            ? Plugin.Config.BeaconAccent
            : style.Colors[(int)ImGuiCol.Text];
        var surface = style.Colors[(int)ImGuiCol.FrameBg] with { W = 1f };
        var normal = Vector4.Lerp(surface, accent with { W = 1f }, .14f);
        var hovered = Vector4.Lerp(surface, accent with { W = 1f }, .26f);
        var pressed = Vector4.Lerp(surface, accent with { W = 1f }, .36f);
        string label = "Screenshot mode active   |   Disable";
        if (ImGui.CalcTextSize(label).X + style.FramePadding.X * 2f > width)
            label = "Screenshot mode | Exit";
        if (ImGui.CalcTextSize(label).X + style.FramePadding.X * 2f > width)
            label = "Privacy mode | Exit";
        if (ImGui.CalcTextSize(label).X + style.FramePadding.X * 2f > width)
            label = "Exit privacy";

        using var normalColor = ImRaii.PushColor(ImGuiCol.Button, normal);
        using var hoverColor = ImRaii.PushColor(ImGuiCol.ButtonHovered, hovered);
        using var activeColor = ImRaii.PushColor(ImGuiCol.ButtonActive, pressed);
        using var rounding = ImRaii.PushStyle(ImGuiStyleVar.FrameRounding, MathF.Max(4f, style.FrameRounding));
        if (ImGui.Button(label + "###cb-exit-screenshot-mode", new Vector2(width, 0f)))
        {
            PlayerUtil.ScreenshotMode = false;
            // Same update as the original message context menu toggle.
            Plugin.ServerCore.SendBulkMessageList();
        }
        if (ImGui.IsItemHovered())
            ImGuiUtil.Tooltip("Screenshot mode is active. Character names are anonymized and private windows/history are hidden. Click to disable and reveal real names again.");
    }

    private static bool IsChatMode => Plugin.Config.PreviewPosition is PreviewPosition.Inside or PreviewPosition.Tooltip;
    private unsafe void DrawChatLog()
    {
        // Position change has applied, so we set it to null again
        Position = null;

        var currentSize = ImGui.GetWindowSize();
        var resized = LastWindowSize != currentSize;
        LastWindowSize = currentSize;
        LastWindowPos = ImGui.GetWindowPos();
        // Capture the actual chat viewport only while drawing the chat window.
        LastViewport = ImGui.GetWindowViewport().Handle;

        if (resized)
            LastResize.Restart();

        if (IsChatMode && Plugin.InputPreview.IsDrawable)
            Plugin.InputPreview.CalculatePreview();

        // Draw before sizing either chat layout, so the remaining history
        // height automatically accounts for the single-line privacy banner.
        DrawScreenshotModeBanner();

        int layout = Plugin.Config.SidebarTabView ? 0 : Plugin.Config.BeaconBottomTabs ? 2 : 1;
        if (layout != lastTabLayout)
        {
            // Each horizontal tab bar has independent ImGui selection state.
            // Restore the current channel unless an explicit switch is queued.
            if (layout != 0 && Plugin.WantedTab == null &&
                Plugin.LastTab >= 0 && Plugin.LastTab < Plugin.Config.Tabs.Count &&
                !Plugin.Config.Tabs[Plugin.LastTab].PopOut)
                Plugin.WantedTab = Plugin.LastTab;
            lastTabLayout = layout;
        }

        if (Plugin.Config.SidebarTabView)
        {
            bottomTabChanged = false;
            DrawTabSidebar();
        }
        else if (Plugin.Config.BeaconBottomTabs)
        {
            float height = MathF.Max(1f, GetRemainingHeightForMessageLog(true) - ImGui.GetFrameHeightWithSpacing());
            DrawMessageLog(Plugin.CurrentTab, InputHandler.PayloadHandler, height, bottomTabChanged);
            bottomTabChanged = DrawTabBar(drawHistory: false);
        }
        else
        {
            bottomTabChanged = false;
            DrawTabBar();
        }

        var activeTab = Plugin.CurrentTab;

        // This tab has a fixed channel, so we force this channel to be always set as current
        if (activeTab.Channel is not null && activeTab.CurrentChannel.Channel != activeTab.Channel.Value)
        {
            activeTab.CurrentChannel.SetChannel(activeTab.Channel.Value);
            activeTab.CurrentChannel.TellTarget = activeTab.Channel == InputChannel.Tell && activeTab.TellTarget.IsSet()
                ? activeTab.TellTarget.Clone() : null;
        }

        if (Plugin.Config.PreviewPosition is PreviewPosition.Inside && Plugin.InputPreview.IsDrawable)
            Plugin.InputPreview.DrawPreview();

        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero))
            DrawChannelName(activeTab, true);

        if (ImGuiUtil.IconButton(FontAwesomeIcon.Comment) && activeTab.Channel is null)
            ImGui.OpenPopup(ChatChannelPicker);

        if (activeTab.Channel is not null && ImGui.IsItemHovered())
            ImGuiUtil.Tooltip(Language.ChatLog_SwitcherDisabled);

        ImGuiUtil.PinNextWindowToCurrentViewport();
        using (var popup = ImRaii.Popup(ChatChannelPicker))
        {
            if (popup)
            {
                if (!PlayerUtil.ScreenshotMode && !Plugin.ClientState.IsPvP && !Sheets.IsInForay())
                {
                    ImGui.TextDisabled("Tell — reply in main chat");
                    var targets = new List<TellTarget>();
                    var recent = Plugin.Functions.Chat.GetTellHistoryInfo(0);
                    if (recent != null)
                        targets.Add(new TellTarget(recent.Name, recent.World, recent.ContentId, TellReason.Reply));
                    targets.AddRange(Plugin.Config.Tabs.Where(t => t.BeaconConversation && t.TellTarget.IsSet())
                        .OrderByDescending(t => t.LastActivity).Select(t => t.TellTarget));
                    foreach (var target in targets.Where(t => t.IsSet() &&
                        Sheets.WorldSheet.TryGetRow(t.World, out var world) && world.IsPublic)
                        .DistinctBy(t => (t.Name.ToUpperInvariant(), t.World)))
                    {
                        if (ImGui.Selectable("Tell: " + target.ToTargetString()))
                        {
                            SelectMainTell(activeTab, target);
                            break;
                        }
                    }
                    if (targets.Count == 0) ImGui.TextDisabled("No recent tell contacts.");
                    ImGui.Separator();
                }
                foreach (var (name, channel) in GetValidChannels())
                    if (channel != InputChannel.Tell && ImGui.Selectable(name))
                    {
                        activeTab.CurrentChannel.ResetTempChannel();
                        Plugin.Functions.Chat.SetChannelWithExtraChat(channel);
                    }
            }
        }

        ImGui.SameLine();

        var buttonWidth = ImGuiUtil.CalcIconButtonSize().X;
        var showNovice = Plugin.Config.ShowNoviceNetwork && GameFunctions.GameFunctions.IsMentor();
        var buttonsRight = 2 + (showNovice ? 1 : 0) + (Plugin.Config.ShowHideButton ? 1 : 0);
        var showEmoji = !activeTab.InputDisabled &&
            ImGui.GetContentRegionAvail().X > (buttonWidth + ImGui.GetStyle().ItemSpacing.X) * (buttonsRight + 1) + 32f;
        if (showEmoji) buttonsRight++;
        var inputWidth = MathF.Max(1f, ImGui.GetContentRegionAvail().X - buttonWidth * buttonsRight - ImGui.GetStyle().ItemSpacing.X * buttonsRight);
        InputHandler.DrawInputArea(activeTab, inputWidth, ref TellSpecial);

        ImGui.SameLine();

        if (showEmoji)
        {
            InputHandler.EmojiPicker.DrawButton(InputHandler, activeTab);
            ImGui.SameLine();
        }
        // Reuse the existing movement setting so the quick control and
        // settings page cannot disagree. Resizing remains independent.
        bool canMove = Plugin.Config.CanMove;
        if (ImGuiUtil.IconButton(canMove ? FontAwesomeIcon.Unlock : FontAwesomeIcon.Lock,
            id: "main-chat-position-lock",
            tooltip: canMove ? "Lock chat position" : "Unlock chat position"))
        {
            Plugin.Config.CanMove = !canMove;
            Plugin.SettingsWindow.SyncChatMovement(!canMove);
            // Apply the live flag immediately; coalesce disk serialization.
            Plugin.DeferredSaveFrames = 60;
        }
        ImGui.SameLine();
        if (ImGuiUtil.IconButton(FontAwesomeIcon.Cog))
            Plugin.SettingsWindow.Toggle();

        if (Plugin.Config.ShowHideButton)
        {
            ImGui.SameLine();
            if (ImGuiUtil.IconButton(FontAwesomeIcon.EyeSlash))
                UserHide();
        }

        if (ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows))
            InputHandler.LastActivityTime = InputHandler.FrameTime;

        if (showNovice)
        {
            ImGui.SameLine();
            if (ImGuiUtil.IconButton(FontAwesomeIcon.Leaf))
                GameFunctions.GameFunctions.ClickNoviceNetworkButton();
        }

        InputHandler.DrawMessageLength(activeTab, TellSpecial);
    }

    // Select a named recipient, not the bare Tell enum. Pop-outs stay independent.
    private void SelectMainTell(Tab tab, TellTarget target)
    {
        if (tab.InputDisabled || tab.Channel is not null || !target.IsSet() ||
            !Sheets.WorldSheet.TryGetRow(target.World, out var world) || !world.IsPublic)
            return;
        var selected = target.Clone();
        tab.CurrentChannel.ResetTempChannel();
        tab.CurrentChannel.TellTarget = selected;
        Plugin.Functions.Chat.SetChannelWithExtraChat(InputChannel.Tell);
        // The native channel hook can replace UsedChannel during ChangeChatChannel.
        // Keep the explicitly selected identity (including its content ID) in our input.
        tab.CurrentChannel.SetChannel(InputChannel.Tell);
        tab.CurrentChannel.TellTarget = selected;
        TellSpecial = false;
        InputHandler.Activate = true;
        InputHandler.LastActivityTime = InputHandler.FrameTime;
    }

    public Dictionary<string, InputChannel> GetValidChannels()
    {
        var channels = new Dictionary<string, InputChannel>();
        foreach (var channel in Enum.GetValues<InputChannel>())
        {
            if (!channel.IsValid())
                continue;

            var name = Sheets.LogFilterSheet.FirstOrNull(row => row.LogKind == (byte) channel.ToChatType())?.Name.ToString() ?? channel.ToChatType().Name();
            if (channel.IsLinkshell())
            {
                var lsName = Chat.GetLinkshellName(channel.LinkshellIndex());
                if (string.IsNullOrWhiteSpace(lsName))
                    continue;

                name += $": {lsName}";
            }

            if (channel.IsCrossLinkshell())
            {
                var lsName = Chat.GetCrossLinkshellName(channel.LinkshellIndex());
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

    private Chunk[] ReadChannelName(Tab activeTab)
    {
        Chunk[] channelNameChunks;
        // Check the temp channel before others
        if (activeTab.CurrentChannel.UseTempChannel)
        {
            if (activeTab.CurrentChannel.TempChannel == InputChannel.Tell &&
                activeTab.CurrentChannel.TempTellTarget != null && activeTab.CurrentChannel.TempTellTarget.IsSet())
            {
                channelNameChunks = GenerateTellTargetName(activeTab.CurrentChannel.TempTellTarget);
            }
            else
            {
                string name;
                if (activeTab.CurrentChannel.TempChannel.IsLinkshell())
                {
                    var idx = (uint) activeTab.CurrentChannel.TempChannel - (uint) InputChannel.Linkshell1;
                    var lsName = Chat.GetLinkshellName(idx);
                    name = $"LS #{idx + 1}: {lsName}";
                }
                else if (activeTab.CurrentChannel.TempChannel.IsCrossLinkshell())
                {
                    var idx = (uint) activeTab.CurrentChannel.TempChannel - (uint) InputChannel.CrossLinkshell1;
                    var cwlsName = Chat.GetCrossLinkshellName(idx);
                    name = $"CWLS [{idx + 1}]: {cwlsName}";
                }
                else
                {
                    name = activeTab.CurrentChannel.TempChannel.ToChatType().Name();
                }

                channelNameChunks = [new TextChunk(ChunkSource.None, null, name)];
            }
        }
        else if (activeTab.EffectiveInputChannel == InputChannel.Tell &&
            activeTab.ResolveInputTellTarget() is { } recipient && recipient.IsSet())
        {
            channelNameChunks = GenerateTellTargetName(recipient);
        }
        else if (activeTab.Channel is null && activeTab.CurrentChannel.Channel == InputChannel.Tell)
        {
            channelNameChunks = [new TextChunk(ChunkSource.None, null, "Tell (select recipient)")];
        }
        else if (activeTab is { Channel: { } channel })
        {
            if (channel == InputChannel.Tell && activeTab.TellTarget.IsSet())
            {
                channelNameChunks = GenerateTellTargetName(activeTab.TellTarget);
            }
            else
            {
                // We cannot lookup ExtraChat channel names from index over
                // IPC so we just don't show the name if it's the tabs channel.
                //
                // We don't call channel.ToChatType().Name() as it has the
                // long name as used in the settings window.
                channelNameChunks = [new TextChunk(ChunkSource.None, null, channel.IsExtraChatLinkshell() ? $"ECLS [{channel.LinkshellIndex() + 1}]" : channel.ToChatType().Name())];
            }
        }
        else if (Plugin.ExtraChat.ChannelOverride is var (overrideName, _))
        {
            // If the current channel is not an ExtraChat Linkshell add a warning for the user
            var warning = activeTab.CurrentChannel.Channel.IsExtraChatLinkshell()
                ? ""
                : $" (Warning: {activeTab.CurrentChannel.Channel.ToChatType().Name()})";

            channelNameChunks = [new TextChunk(ChunkSource.None, null, $"{overrideName}{warning}")];
        }
        else if (PlayerUtil.ScreenshotMode && activeTab.CurrentChannel.Channel is InputChannel.Tell && activeTab.CurrentChannel.TellTarget != null)
        {
            if (!string.IsNullOrWhiteSpace(activeTab.CurrentChannel.TellTarget.Name) && activeTab.CurrentChannel.TellTarget.World != 0)
            {
                // Note: don't use HidePlayerInString here because abbreviation settings do not affect this.
                var playerName = PlayerUtil.HashPlayer(activeTab.CurrentChannel.TellTarget.Name, activeTab.CurrentChannel.TellTarget.World);
                var world = Sheets.WorldSheet.TryGetRow(activeTab.CurrentChannel.TellTarget.World, out var worldRow)
                    ? worldRow.Name.ToString()
                    : "???";

                channelNameChunks =
                [
                    new TextChunk(ChunkSource.None, null, "Tell "),
                    new TextChunk(ChunkSource.None, null, playerName),
                    new IconChunk(ChunkSource.None, null, BitmapFontIcon.CrossWorld),
                    new TextChunk(ChunkSource.None, null, world),
                ];
            }
            else
            {
                // We still need to censor the name if we couldn't read valid data.
                channelNameChunks = [new TextChunk(ChunkSource.None, null, "Tell")];
            }
        }
        else
        {
            channelNameChunks = activeTab.CurrentChannel.Name.Count > 0
                ? activeTab.CurrentChannel.Name.ToArray()
                : [new TextChunk(ChunkSource.None, null, activeTab.CurrentChannel.Channel.ToChatType().Name())];
        }

        return channelNameChunks;
    }

    private Chunk[] GenerateTellTargetName(TellTarget tellTarget)
    {
        var playerName = tellTarget.Name;
        if (PlayerUtil.ScreenshotMode)
            // Note: don't use HidePlayerInString here because
            // abbreviation settings do not affect this.
            playerName = PlayerUtil.HashPlayer(tellTarget.Name, tellTarget.World);

        var world = Sheets.WorldSheet.TryGetRow(tellTarget.World, out var worldRow)
            ? worldRow.Name.ToString()
            : "???";

        return
        [
            new TextChunk(ChunkSource.None, null, "Tell "),
            new TextChunk(ChunkSource.None, null, playerName),
            new IconChunk(ChunkSource.None, null, BitmapFontIcon.CrossWorld),
            new TextChunk(ChunkSource.None, null, world)
        ];
    }

    public void UserHide()
    {
        CurrentHideState = HideState.User;
    }

    public void DrawMessageLog(Tab tab, PayloadHandler handler, float childHeight, bool switchedTab)
    {
        // The main window owns the backdrop. A second painted child masks its opacity.
        using var clearChildBg = ImRaii.PushColor(ImGuiCol.ChildBg, Vector4.Zero);
        using var child = ImRaii.Child("##chat2-messages", new Vector2(-1, childHeight));
        if (!child.Success)
            return;

        handler.BeginContextFrame(tab.Identifier);
        using var selection = handler.TextSelection.Begin(tab.Identifier);
        if (Plugin.MessageManager.EnsureConversationHistory(tab) is { } historyStatus)
            ImGui.TextDisabled(historyStatus);
        using var messageFont = Plugin.FontManager.PushMessageFont(tab.BeaconConversation);
        if (Plugin.Config.BeaconMessengerAllChats)
        {
            messenger.Draw(Plugin, tab, InputHandler.ChunkHandler, handler, switchedTab);
            return;
        }
        if (tab.DisplayTimestamp && Plugin.Config.PrettierTimestamps)
            DrawLogTableStyle(tab, handler, switchedTab);
        else
            DrawLogNormalStyle(tab, handler, switchedTab);
    }

    private void DrawLogNormalStyle(Tab tab, PayloadHandler handler, bool switchedTab)
    {
        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero))
            DrawMessages(tab, handler, false);

        if (switchedTab || ImGui.GetScrollY() >= ImGui.GetScrollMaxY())
            ImGui.SetScrollHereY(1f);

        handler.Draw();
    }

    private void DrawLogTableStyle(Tab tab, PayloadHandler handler, bool switchedTab)
    {
        var compact = Plugin.Config.MoreCompactPretty;
        var oldItemSpacing = ImGui.GetStyle().ItemSpacing;
        var oldCellPadding = ImGui.GetStyle().CellPadding;

        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero))
        using (ImRaii.PushStyle(ImGuiStyleVar.CellPadding, oldCellPadding with { Y = 0 }, compact))
        {
            using var table = ImRaii.Table("timestamp-table", 2, ImGuiTableFlags.PreciseWidths);
            if (!table.Success)
                return;

            ImGui.TableSetupColumn("timestamps", ImGuiTableColumnFlags.WidthFixed);
            ImGui.TableSetupColumn("messages", ImGuiTableColumnFlags.WidthStretch);

            DrawMessages(tab, handler, true, compact, oldCellPadding.Y);

            using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, oldItemSpacing))
            using (ImRaii.PushStyle(ImGuiStyleVar.CellPadding, oldCellPadding))
            {
                // Custom styles can have cellPadding that go above 4, which GetScrollY isn't respecting
                var cellPaddingOffset = !compact && oldCellPadding.Y > 4f ? oldCellPadding.Y - 4f : 0f;
                if (switchedTab || ImGui.GetScrollY() + cellPaddingOffset >= ImGui.GetScrollMaxY())
                    ImGui.SetScrollHereY(1f);

                handler.Draw();
            }
        }
    }

    private void DrawMessages(Tab tab, PayloadHandler handler, bool isTable, bool moreCompact = false, float oldCellPaddingY = 0)
    {
        try
        {
            // This may produce ApplicationException which is catched below.
            using var messages = tab.Messages.GetReadOnly(3);

            var revision = (Plugin.FontManager.FontRevision, Plugin.Config.BeaconConversationWorlds, Plugin.Config.BeaconOwnWorld);
            var reset = !messageFontRevisions.TryGetValue(tab.Identifier, out var previousRevision) || previousRevision != revision;
            if (!messageFontRevisions.ContainsKey(tab.Identifier) && messageFontRevisions.Count >= 512)
                messageFontRevisions.Clear();
            messageFontRevisions[tab.Identifier] = revision;
            if (LastResize is { IsRunning: true, Elapsed.TotalSeconds: > 0.25 })
            {
                LastResize.Stop();
                LastResize.Reset();
                reset = true;
            }

            var lastPosY = ImGui.GetCursorPosY();
            var lastTimestamp = string.Empty;
            int? lastMessageHash = null;
            var sameCount = 0;

            var maxLines = Plugin.Config.MaxLinesToRender;
            var startLine = messages.Count > maxLines ? messages.Count - maxLines : 0;
            for (var i = startLine; i < messages.Count; i++)
            {
                var message = messages[i];
                if (reset)
                {
                    message.Height[tab.Identifier] = null;
                    message.IsVisible[tab.Identifier] = false;
                }

                if (Plugin.Config.CollapseDuplicateMessages)
                {
                    var messageHash = message.Hash;
                    var same = lastMessageHash == messageHash;
                    if (same)
                    {
                        sameCount += 1;
                        message.IsVisible[tab.Identifier] = false;
                        if (i != messages.Count - 1)
                            continue;
                    }

                    if (sameCount > 0)
                    {
                        ImGui.SameLine();
                        InputHandler.ChunkHandler.DrawChunks(
                            [new TextChunk(ChunkSource.None, null, $" ({sameCount + 1}x)") { FallbackColor = ChatType.System, Italic = true }],
                            true,
                            handler,
                            ImGui.GetContentRegionAvail().X
                        );
                        sameCount = 0;
                    }

                    lastMessageHash = messageHash;
                    if (same && i == messages.Count - 1)
                        continue;
                }

                // go to next row
                if (isTable)
                    ImGui.TableNextColumn();

                // Set the height of the previous message. `lastPosY` is set to
                // the top of the previous message, and the current cursor is at
                // the top of the current message.
                if (i > 0)
                {
                    var prevMessage = messages[i - 1];
                    prevMessage.Height.TryGetValue(tab.Identifier, out var prevHeight);
                    if (prevHeight == null || (prevMessage.IsVisible.TryGetValue(tab.Identifier, out var prevVisible) && prevVisible))
                    {
                        var newHeight = ImGui.GetCursorPosY() - lastPosY;

                        // Remove the padding from the bottom of the previous row and the top of the current row.
                        if (isTable && !moreCompact)
                            newHeight -= oldCellPaddingY * 2;

                        if (newHeight != 0)
                            prevMessage.Height[tab.Identifier] = newHeight;
                    }
                }
                lastPosY = ImGui.GetCursorPosY();

                // message has rendered once
                // message isn't visible, so render dummy
                message.Height.TryGetValue(tab.Identifier, out var height);
                message.IsVisible.TryGetValue(tab.Identifier, out var visible);
                if (height != null && !visible)
                {
                    var beforeDummy = ImGui.GetCursorPos();

                    // skip to the message column for vis test
                    if (isTable)
                        ImGui.TableNextColumn();

                    ImGui.Dummy(new Vector2(10f, height.Value));

                    var nowVisible = ImGui.IsItemVisible();
                    if (!nowVisible)
                        continue;

                    if (isTable)
                        ImGui.TableSetColumnIndex(0);

                    ImGui.SetCursorPos(beforeDummy);
                    message.IsVisible[tab.Identifier] = nowVisible;
                }

                bool mentionHighlight = Plugin.Social.HighlightMention(message);
                var mentionStart = ImGui.GetCursorScreenPos();
                var mentionWidth = ImGui.GetContentRegionAvail().X;
                var mentionDraw = ImGui.GetWindowDrawList();
                bool splitMention = mentionHighlight && !isTable;
                if (splitMention) mentionDraw.ChannelsSplit(2);
                try
                {
                    if (splitMention) mentionDraw.ChannelsSetCurrent(1);
                    if (mentionHighlight && isTable)
                        ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ColourUtil.Vector4ToAbgr(BeaconSocial.MentionTint(Plugin.Config)));
                    if (tab.DisplayTimestamp)
                    {
                        var localTime = message.Date.ToLocalTime();
                        var timestamp = localTime.ToString("t", !Plugin.Config.Use24HourClock ? null : CultureInfo.GetCultureInfo("de-DE"));
                        if (isTable)
                        {
                            if (!Plugin.Config.HideSameTimestamps || timestamp != lastTimestamp)
                            {
                                lastTimestamp = timestamp;
                                ImGui.TextUnformatted(timestamp);

                                // We use an IsItemHovered() check here instead of
                                // just calling Tooltip() to avoid computing the
                                // tooltip string for all visible items on every
                                // frame.
                                if (ImGui.IsItemHovered())
                                    ImGuiUtil.Tooltip(localTime.ToString("F"));
                            }
                            else
                            {
                                // Avoids rendering issues caused by emojis in
                                // message content.
                                ImGui.TextUnformatted("");
                            }
                        }
                        else
                        {
                            InputHandler.ChunkHandler.DrawChunk(new TextChunk(ChunkSource.None, null, $"[{timestamp}] ") { Foreground = 0xFFFFFFFF, Color = ColourUtil.RgbaToVector4(0xFFFFFFFF)});
                            ImGui.SameLine();
                        }
                    }

                    if (isTable)
                        ImGui.TableNextColumn();

                    var lineWidth = ImGui.GetContentRegionAvail().X;
                    if (message.Sender.Count > 0)
                    {
                        Plugin.Social.DrawTags(message, handler, InputHandler.ChunkHandler, lineWidth);
                        InputHandler.ChunkHandler.DrawChunks(BeaconMessenger.DisplaySender(Plugin, message), true, handler, lineWidth);
                        if (!Plugin.Config.BeaconStacked || !message.Code.IsPlayerMessage())
                            ImGui.SameLine();
                    }

                    // We need to draw something otherwise the item visibility check below won't work.
                    if (message.Content.Count == 0)
                        InputHandler.ChunkHandler.DrawChunks([new TextChunk(ChunkSource.Content, null, " ")], true, handler, lineWidth);
                    else
                        InputHandler.ChunkHandler.DrawChunks(message.Content, true, handler, lineWidth);

                    message.IsVisible[tab.Identifier] = ImGui.IsItemVisible();
                    if (mentionHighlight)
                    {
                        var end = new Vector2(mentionStart.X + mentionWidth, ImGui.GetCursorScreenPos().Y);
                        if (splitMention)
                        {
                            mentionDraw.ChannelsSetCurrent(0);
                            mentionDraw.AddRectFilled(mentionStart, end, ColourUtil.Vector4ToAbgr(BeaconSocial.MentionTint(Plugin.Config)), 2f);
                        }
                        BeaconSocial.DrawMentionAccent(mentionDraw, mentionStart, end, Plugin.Config);
                    }
                }
                finally { if (splitMention) mentionDraw.ChannelsMerge(); }
            }
        }
        catch (ApplicationException)
        {
            // We couldn't get a reader lock on messages within 3ms, so
            // don't draw anything (and don't log a warning either).
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Error drawing chat log");
        }
    }

    // Draw only on the existing tab item, not inside the chat message loop.
    // No timers, allocations, new widgets or changes to the scroll layout.
    private static void DrawUnreadTabGlow(Tab tab, bool selected)
    {
        var c = Plugin.Config;
        if (!c.BeaconUnreadTabGlow || selected || tab.Unread == 0 ||
            tab.UnreadMode == UnreadMode.None || !ImGui.IsItemVisible()) return;

        long now = Environment.TickCount64;
        long last = Volatile.Read(ref tab.BeaconLastUnreadAt);
        float strength = .68f;
        // Slow breathing rather than a rapid strobe. Use a shared phase so
        // frequent messages extend the animation instead of constantly restarting it.
        bool pulsing = RegressionPolicy.ShouldPulse(c.BeaconUnreadTabPulse, c.BeaconUnreadPulseUntilRead, now, last);
        if (pulsing)
            strength = .68f + .26f * MathF.Sin((now % 1600) * (2f * MathF.PI / 1600f));
        var min = ImGui.GetItemRectMin() + new Vector2(1f);
        var max = ImGui.GetItemRectMax() - new Vector2(1f);
        if (max.X <= min.X || max.Y <= min.Y) return;
        var accent = c.BeaconAccent;
        var draw = ImGui.GetWindowDrawList();
        if (pulsing && c.BeaconUnreadPulseUntilRead)
            draw.AddRectFilled(min, max, ColourUtil.Vector4ToAbgr(accent with { W = strength * .20f }), 3f);
        draw.AddRectFilled(new Vector2(min.X, min.Y + 2f),
            new Vector2(MathF.Min(min.X + 3f, max.X), MathF.Max(min.Y + 2f, max.Y - 2f)),
            ColourUtil.Vector4ToAbgr(accent with { W = strength }), 1f);
        draw.AddRect(min, max, ColourUtil.Vector4ToAbgr(accent with { W = strength * .65f }), 3f);
    }

    private bool DrawTabBar(bool drawHistory = true)
    {
        using var tabBar = ImRaii.TabBar(drawHistory ? "##chat2-tabs" : "##chat2-tabs-bottom");
        if (!tabBar.Success)
            return false;

        bool changed = false;
        var previousTab = Plugin.CurrentTab;
        for (var tabI = 0; tabI < Plugin.Config.Tabs.Count; tabI++)
        {
            var tab = Plugin.Config.Tabs[tabI];
            if (tab.PopOut)
                continue;

            var unread = tabI == Plugin.LastTab || tab.UnreadMode == UnreadMode.None || tab.Unread == 0 ? "" : $" ({tab.Unread})";
            var flags = ImGuiTabItemFlags.None;
            if (Plugin.WantedTab == tabI)
                flags |= ImGuiTabItemFlags.SetSelected;

            var displayName = PlayerUtil.ScreenshotMode && tab.TellTarget.IsSet() ? "Private tell" : tab.Name;
            using var tabItem = ImRaii.TabItem($"{displayName}{unread}###log-tab-{tabI}", flags);
            DrawUnreadTabGlow(tab, tabItem.Success || tabI == Plugin.WantedTab);
            if (!(PlayerUtil.ScreenshotMode && tab.TellTarget.IsSet())) DrawTabContextMenu(tab, tabI);

            if (!tabItem.Success)
                continue;

            var hasTabSwitched = Plugin.LastTab != tabI;
            Plugin.LastTab = tabI;

            if (hasTabSwitched)
                TabSwitched(tab, previousTab);

            tab.Unread = 0;
            changed |= hasTabSwitched;
            if (drawHistory)
                DrawMessageLog(tab, InputHandler.PayloadHandler, GetRemainingHeightForMessageLog(true), hasTabSwitched);
        }

        Plugin.WantedTab = null;
        return changed;
    }

    private void DrawTabSidebar()
    {
        using var clearChildBg = ImRaii.PushColor(ImGuiCol.ChildBg, Vector4.Zero);
        var currentTab = -1;
        using var tabTable = ImRaii.Table("tabs-table", 2, ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.Resizable);
        if (!tabTable.Success)
            return;

        ImGui.TableSetupColumn("tabs", ImGuiTableColumnFlags.WidthStretch, 0.82f);
        ImGui.TableSetupColumn("chat", ImGuiTableColumnFlags.WidthStretch, 4.75f);

        ImGui.TableNextColumn();

        var hasTabSwitched = false;
        var childHeight = GetRemainingHeightForMessageLog(true);
        using (var child = ImRaii.Child("##chat2-tab-sidebar", new Vector2(-1, childHeight)))
        {
            if (child)
            {
                ImGui.TextColored(Plugin.Config.BeaconAccent, "CHANNELS");
                if (Plugin.Config.BeaconShowSidebarSearch && ImGui.Button("Search chat", new Vector2(-1, 0)))
                    Plugin.Search.Toggle();
                if (Plugin.Config.BeaconShowSidebarConversations && ImGui.Button("Find conversations", new Vector2(-1, 0)))
                    Plugin.Archive.Toggle();
                ImGui.Separator();
                var previousTab = Plugin.CurrentTab;
                var separate = Plugin.Config.BeaconConversationList;
                var tabs = Plugin.Config.Tabs;
                // Snapshot indices, but stop drawing after a context-menu edit changes the list.
                var entries = tabs.Select((tab, index) => (tab, index)).ToArray();
                var ordinary = entries.Where(e => (!e.tab.PopOut || (!separate && e.tab.BeaconConversation)) && (!separate || !e.tab.BeaconConversation));
                var conversations = entries.Where(e => separate && e.tab.BeaconConversation).OrderByDescending(e => e.tab.LastActivity).ToArray();
                // Count once rather than scanning every conversation for every row.
                var duplicateNames = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in conversations)
                {
                    var name = entry.tab.TellTarget.Name;
                    if (name != null) duplicateNames[name] = duplicateNames.GetValueOrDefault(name) + 1;
                }
                bool DrawRow(Tab tab, int tabI, bool conversation)
                {
                    if (tabI >= tabs.Count || !ReferenceEquals(tabs[tabI], tab)) return false;
                    bool selected = !tab.PopOut && (Plugin.LastTab == tabI || Plugin.WantedTab == tabI);
                    var unread = selected || tab.UnreadMode == UnreadMode.None || tab.Unread == 0 ? "" : $" ({tab.Unread})";
                    bool privateMode = PlayerUtil.ScreenshotMode && tab.TellTarget.IsSet();
                    string displayName = privateMode ? "Private tell" : tab.Name;
                    if (conversation && !privateMode && tab.TellTarget.IsSet())
                    {
                        bool duplicate = tab.TellTarget.Name is { } name && duplicateNames.GetValueOrDefault(name) > 1;
                        displayName = Plugin.Config.BeaconConversationWorlds || duplicate ? tab.TellTarget.ToTargetString() : tab.TellTarget.Name;
                    }
                    var openMark = conversation && tab.PopOut ? " *" : "";
                    var clicked = ImGui.Selectable($"{displayName}{openMark}{unread}###log-tab-{tabI}", selected);
                    if (selected) BeaconTheme.DrawGlow(Plugin.Config, ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
                    else DrawUnreadTabGlow(tab, clicked);
                    if (conversation && !privateMode && ImGui.IsItemHovered()) ImGui.SetTooltip(tab.TellTarget.ToTargetString() + (tab.PopOut ? " | Click to bring window forward; right-click to dock" : " | Click to read; right-click to pop out"));
                    // Handle explicit clicks before the context menu can change tab indices.
                    if (tab.PopOut)
                    {
                        if (clicked && !privateMode && activePopouts.TryGetValue(tab.Identifier, out var window)) window.Reveal();
                    }
                    else if (clicked || Plugin.WantedTab == tabI)
                    {
                        currentTab = tabI;
                        hasTabSwitched = Plugin.LastTab != tabI;
                        Plugin.LastTab = tabI;
                        if (hasTabSwitched || (clicked && tab.Channel != null))
                            TabSwitched(tab, previousTab);
                        tab.Unread = 0;
                    }
                    if (!privateMode) DrawTabContextMenu(tab, tabI);
                    return tabI < tabs.Count && ReferenceEquals(tabs[tabI], tab);
                }
                bool stable = true;
                foreach (var entry in ordinary)
                    if (!DrawRow(entry.tab, entry.index, false)) { stable = false; break; }
                if (stable && separate)
                {
                    ImGui.Spacing(); ImGui.Separator();
                    ImGui.TextColored(Plugin.Config.BeaconAccent, "CONVERSATIONS");
                    if (conversations.Length == 0) ImGui.TextDisabled("No private chats yet.");
                    foreach (var entry in conversations)
                        if (!DrawRow(entry.tab, entry.index, true)) break;
                }
            }
        }

        ImGui.TableNextColumn();

        if (currentTab < 0 || currentTab >= Plugin.Config.Tabs.Count || Plugin.Config.Tabs[currentTab].PopOut)
        {
            currentTab = Plugin.LastTab >= 0 && Plugin.LastTab < Plugin.Config.Tabs.Count && !Plugin.Config.Tabs[Plugin.LastTab].PopOut
                ? Plugin.LastTab : Plugin.Config.Tabs.FindIndex(t => !t.PopOut);
            if (currentTab >= 0)
            {
                if (Plugin.LastTab != currentTab) { var previous = Plugin.CurrentTab; Plugin.LastTab = currentTab; TabSwitched(Plugin.CurrentTab, previous); hasTabSwitched = true; }
                Plugin.Config.Tabs[currentTab].Unread = 0;
            }
        }

        if (currentTab > -1)
            DrawMessageLog(Plugin.Config.Tabs[currentTab], InputHandler.PayloadHandler, childHeight, hasTabSwitched);

        Plugin.WantedTab = null;
    }

    private void DrawTabContextMenu(Tab tab, int i)
    {
        using var contextMenu = ImRaii.ContextPopupItem($"tab-context-menu-{i}");
        if (!contextMenu.Success)
            return;

        var anyChanged = false;
        var tabs = Plugin.Config.Tabs;

        if (tab.BeaconConversation || tab.Channel == InputChannel.Tell)
        {
            using (ImRaii.Disabled(!tab.PopOut && !tabs.Any(t => !t.PopOut && !ReferenceEquals(t, tab))))
            {
                if (ImGui.Selectable(tab.PopOut ? "Dock in main chat" : "Open as separate PM window"))
                {
                    QueueTabWindowChoice(tab, !tab.PopOut);
                    ImGui.CloseCurrentPopup();
                    return;
                }
            }
            ImGui.Separator();
        }

        ImGui.SetNextItemWidth(250f * ImGuiHelpers.GlobalScale);
        if (ImGui.InputText("##tab-name", ref tab.Name, 128))
            anyChanged = true;

        if (ImGuiUtil.IconButton(FontAwesomeIcon.TrashAlt, tooltip: Language.ChatLog_Tabs_Delete))
        {
            tabs.RemoveAt(i);
            Plugin.WantedTab = 0;

            anyChanged = true;
        }

        ImGui.SameLine();

        var (leftIcon, leftTooltip) = Plugin.Config.SidebarTabView
            ? (FontAwesomeIcon.ArrowUp, Language.ChatLog_Tabs_MoveUp)
            : (FontAwesomeIcon.ArrowLeft, Language.ChatLog_Tabs_MoveLeft);
        if (ImGuiUtil.IconButton(leftIcon, tooltip: leftTooltip) && i > 0)
        {
            (tabs[i - 1], tabs[i]) = (tabs[i], tabs[i - 1]);
            ImGui.CloseCurrentPopup();
            anyChanged = true;
        }

        ImGui.SameLine();

        var (rightIcon, rightTooltip) = Plugin.Config.SidebarTabView
            ? (FontAwesomeIcon.ArrowDown, Language.ChatLog_Tabs_MoveDown)
            : (FontAwesomeIcon.ArrowRight, Language.ChatLog_Tabs_MoveRight);
        if (ImGuiUtil.IconButton(rightIcon, tooltip: rightTooltip) && i < tabs.Count - 1)
        {
            (tabs[i + 1], tabs[i]) = (tabs[i], tabs[i + 1]);
            ImGui.CloseCurrentPopup();
            anyChanged = true;
        }

        // Keep the original fourth icon for every tab, including Tell tabs.
        // Both this shortcut and the text action use the same deferred switch.
        ImGui.SameLine();
        using (ImRaii.Disabled(!tab.PopOut && !tabs.Any(t => !t.PopOut && !ReferenceEquals(t, tab))))
        {
            if (ImGuiUtil.IconButton(FontAwesomeIcon.WindowRestore,
                    tooltip: tab.PopOut ? "Dock in main chat" : Language.ChatLog_Tabs_PopOut))
            {
                QueueTabWindowChoice(tab, !tab.PopOut);
                ImGui.CloseCurrentPopup();
            }
        }

        if (anyChanged)
            Plugin.SaveConfig();
    }

    internal void QueueTabWindowChoice(Tab tab, bool popOut)
    {
        pendingTabWindowChoice = (tab, popOut);
    }

    private void ApplyTabWindowChoice()
    {
        if (pendingTabWindowChoice is not { } choice) return;
        pendingTabWindowChoice = null;
        var tabs = Plugin.Config.Tabs;
        var tab = choice.Tab;
        int index = tabs.IndexOf(tab);
        if (index < 0 ||
            (PlayerUtil.ScreenshotMode && tab.TellTarget.IsSet())) return;
        if (choice.PopOut)
        {
            int fallback = tabs.FindIndex(t => !t.PopOut && !ReferenceEquals(t, tab));
            if (fallback < 0) return;
            if (Plugin.LastTab == index) { Plugin.LastTab = fallback; Plugin.WantedTab = fallback; }
            else if (Plugin.WantedTab == index) Plugin.WantedTab = fallback;
            tab.PopOut = true;
            if (tab.BeaconConversation)
            {
                tab.BeaconKeepConversationDocked = false;
                tab.BeaconAutoRevealPending = true;
                tab.LastActivity = Environment.TickCount64;
                RevealArchivedPopout(tab.Identifier);
            }
        }
        else
        {
            tab.PopOut = false;
            if (tab.BeaconConversation)
            {
                tab.BeaconKeepConversationDocked = true;
                tab.BeaconAutoRevealPending = false;
            }
            ChangeTab(index);
        }
        Plugin.SettingsWindow.SyncLiveTabWindow(tab, created: false);
        Plugin.SaveConfig();
    }

    internal void AddPopOutsToDraw()
    {
        ApplyTabWindowChoice();
        foreach (var entry in activePopouts.ToArray())
        {
            if (Plugin.Config.Tabs.Any(t => t.PopOut && entry.Value.IsFor(t))) continue;
            Plugin.WindowSystem.RemoveWindow(entry.Value);
            ForgetPopout(entry.Key);
        }
        if (PopOutDocked.Count != Plugin.Config.Tabs.Count)
        {
            PopOutDocked.Clear();
            PopOutDocked.AddRange(Enumerable.Repeat(false, Plugin.Config.Tabs.Count));
        }

        for (var i = 0; i < Plugin.Config.Tabs.Count; i++)
        {
            var tab = Plugin.Config.Tabs[i];
            if (!tab.PopOut)
                continue;

            if (PopOutWindows.Contains(tab.Identifier))
                continue;

            var window = new Popout(Plugin, tab, i);

            Plugin.WindowSystem.AddWindow(window);
            PopOutWindows.Add(tab.Identifier);
            activePopouts[tab.Identifier] = window;
        }
    }
}
