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
    private readonly BeaconPrivateRowCache privateRows = new();
    private float lastPrivateContentEnd = float.NaN;
    private float lastPrivateViewportHeight = float.NaN;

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
        // Keep space for the recipient, composer and a small message viewport.
        // Ordinary channel popouts retain their previous resize behavior.
        if (tab.BeaconConversation)
            SizeConstraints = new WindowSizeConstraints
            {
                MinimumSize = new Vector2(200f, 140f),
                MaximumSize = new Vector2(float.MaxValue, float.MaxValue)
            };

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

        // ImGui treats a zero/negative child size as a request to fill the
        // remaining region (minus an offset), not as a tiny fixed viewport.
        // That can compete with the composer when a PM window is very short.
        if (Tab.BeaconConversation)
            remainingHeight = MathF.Max(1f, remainingHeight);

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
        float inputWidth = available - (showEmoji ? pickerWidth : 0f);
        if (Tab.BeaconConversation) inputWidth = MathF.Max(1f, inputWidth);
        InputHandler.DrawInputArea(Tab, inputWidth, ref tellSpecial, fullDraftTooltip);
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

        DrawConversationHeader();
        if (Plugin.MessageManager.EnsureConversationHistory(Tab) is { } historyStatus)
            ImGui.TextDisabled(historyStatus);
        ImGui.Spacing();

        using var messageFont = Plugin.FontManager.PushMessageFont(true);
        float scroll = ImGui.GetScrollY();
        float scrollMax = ImGui.GetScrollMaxY();
        bool scrollingUp = ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows) &&
            ImGui.GetIO().MouseWheel > 0f;
        bool follow = !scrollingUp && scroll >= scrollMax - 6f;
        bool layoutComplete = false;
        try
        {
            using var messages = Tab.Messages.GetReadOnly(3);
            var maxLines = Plugin.Config.MaxLinesToRender;
            var startLine = messages.Count > maxLines ? messages.Count - maxLines : 0;
            DateTimeOffset? lastTimestampShown = null;
            var rowStartX = ImGui.GetCursorPosX();
            // Measured spacer rows can alter ImGui's content extent slightly.
            // Never mix them with bottom-follow, including its settling zone.
            // The experiment is restricted to browsing older history until
            // cached and real rows are proven to have identical geometry.
            bool virtualize = Plugin.Performance.VirtualizePrivateRows &&
                !PlayerUtil.ScreenshotMode && !follow && scrollMax - scroll > 64f;
            privateRows.Begin(virtualize, Plugin.FontManager.FontRevision);

            for (var i = startLine; i < messages.Count; i++)
            {
                var message = messages[i];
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
                // Keep the first/last row real for child extents and follow-to-bottom.
                // Timestamp dividers are always submitted, even for skipped rows.
                if (virtualize && i > startLine && i < messages.Count - 1 &&
                    privateRows.TrySkip(message))
                {
                    Plugin.Performance.NoteSkippedPrivateRow();
                    continue;
                }
                float rowY = ImGui.GetCursorPosY();
                float dummyOffset = DrawBubbleMessage(message, outgoing);
                if (virtualize)
                    privateRows.Remember(message, dummyOffset, ImGui.GetCursorPosY() - rowY);
            }
            layoutComplete = true;
        }
        catch (ApplicationException)
        {
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Error drawing messenger conversation popout");
        }

        if (layoutComplete)
        {
            // SetScrollHereY targets the last item's rectangle and can oscillate
            // by a pixel as a narrow child rounds its content and scroll bounds.
            // Only request a new bottom target when content/viewport geometry
            // changes or the user is near but not quite at the bottom.
            float contentEnd = ImGui.GetCursorPosY();
            float viewportHeight = ImGui.GetWindowHeight();
            bool changed = !float.IsFinite(lastPrivateContentEnd) ||
                !float.IsFinite(lastPrivateViewportHeight) ||
                MathF.Abs(contentEnd - lastPrivateContentEnd) > 1f ||
                MathF.Abs(viewportHeight - lastPrivateViewportHeight) > 1f;
            if (follow && (changed || scrollMax - scroll > 1f))
            {
                // A finite target past the content end is clamped to the actual
                // scroll maximum by ImGui on the next frame. Avoid FLT_MAX
                // (ImGui's unset-target sentinel) and last-item rounding.
                ImGui.SetScrollY(MathF.Max(scrollMax, contentEnd) + viewportHeight);
            }
            lastPrivateContentEnd = contentEnd;
            lastPrivateViewportHeight = viewportHeight;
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
        ImGui.SetCursorPosX(0f);
    }

    private void DrawCenteredTimestamp(DateTimeOffset localTime, bool includeDate)
    {
        BeaconMessenger.DrawTimeDivider(localTime, includeDate, true, false, Plugin.Performance.ReduceBubbleAllocations);
    }

    private float DrawBubbleMessage(Message message, bool outgoing)
    {
        float avail = ImGui.GetContentRegionAvail().X;
        if (avail < 12f) return float.NaN;
        float startY = ImGui.GetCursorPosY();
        float padX = MathF.Min(9f, avail * .12f), padY = 5f;
        var plain = Plugin.Performance.ReduceBubbleAllocations && message.Content.Count == 1 &&
            message.Content[0] is TextChunk text
            ? text.Content ?? ""
            : string.Concat(message.Content.Select(chunk => chunk.StringValue()));
        if (string.IsNullOrWhiteSpace(plain)) plain = " ";
        float maxWidth = MathF.Min(avail, MathF.Max(48f, avail * .82f));
        float minWidth = MathF.Min(maxWidth, 48f);
        float width = Math.Clamp(ImGui.CalcTextSize(plain).X + padX * 2 + 6f, minWidth, maxWidth);
        float offset = outgoing ? avail - width : 0f;
        var row = ImGui.GetCursorScreenPos();
        var top = row + new Vector2(offset, 0);
        float inner = MathF.Max(1f, width - padX * 2);
        var draw = ImGui.GetWindowDrawList();
        // Render rich content in the foreground channel, then paint the measured
        // background behind it. No guessed line count, invisible button or second wrap pass.
        // A bubble starting entirely below the clip rect cannot contribute
        // visible background pixels. Keep laying out its rich content.
        bool cull = Plugin.Performance.CullBubblePaint;
        bool split = !cull || top.Y - 4f < draw.GetClipRectMax().Y;
        if (split) draw.ChannelsSplit(2);
        float bottom = top.Y + padY * 2 + ImGui.GetTextLineHeight();
        try
        {
            if (split) draw.ChannelsSetCurrent(1);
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
            if (split) draw.ChannelsSetCurrent(0);
            var end = new Vector2(top.X + width, bottom);
            if (!cull || (split && ImGui.IsRectVisible(top - new Vector2(4f), end + new Vector2(4f))))
            {
                var color = BeaconMessenger.BubbleColor(Plugin.Config, outgoing, BeaconMessenger.BubbleHovered(top, end));
                draw.AddRectFilled(top, end, ColourUtil.Vector4ToAbgr(color), float.IsFinite(Plugin.Config.BeaconBubbleRounding) ? Math.Clamp(Plugin.Config.BeaconBubbleRounding, 0f, 18f) : 8f);
            }
            else Plugin.Performance.NoteSkippedBubble();
        }
        finally { if (split) draw.ChannelsMerge(); }
        if (Tab.DisplayTimestamp && message.Content.All(c => c.Link == null) &&
            ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(top, new Vector2(top.X + width, bottom)))
            ImGuiUtil.Tooltip(message.Date.ToLocalTime().ToString("F"));
        ImGui.SetCursorScreenPos(new Vector2(row.X, bottom + 2f));
        float dummyOffset = ImGui.GetCursorPosY() - startY;
        ImGui.Dummy(new Vector2(1f, 1f));
        return dummyOffset;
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
        Plugin.ChatLog.ForgetPopout(Tab.Identifier);
        Plugin.WindowSystem.RemoveWindow(this);

        // Closing docks the same conversation; it never clears messages or deletes history.
        Tab.PopOut = false;
        if (Tab.BeaconConversation)
        {
            Plugin.SettingsWindow.SyncAutomaticConversation(Tab, created: false);
            Plugin.MessageManager.InvalidateConversationHistory(Tab);
        }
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
