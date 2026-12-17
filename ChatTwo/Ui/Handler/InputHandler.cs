using System.Numerics;
using System.Text;
using System.Runtime.InteropServices;
using ChatTwo.Code;
using ChatTwo.GameFunctions;
using ChatTwo.GameFunctions.Types;
using ChatTwo.Resources;
using ChatTwo.Util;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Memory;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace ChatTwo.Ui.Handler;

public class InputHandler
{
    public const uint ChatOpenSfx = 35u;
    internal const int DraftBufferSize = 500;
    internal const int ChatEntryBudget = 500;
    public const uint ChatCloseSfx = 3u;

    private const ImGuiInputTextFlags InputFlags = ImGuiInputTextFlags.CallbackAlways | ImGuiInputTextFlags.CallbackCharFilter |
                                                   ImGuiInputTextFlags.CallbackCompletion | ImGuiInputTextFlags.CallbackHistory;

    public readonly Plugin Plugin;
    public readonly IChatWindow MainWindow;

    public readonly SendHandler SendHandler;
    public readonly AutoCompleteHandler AutoCompleteHandler;
    public readonly PayloadHandler PayloadHandler;
    public readonly ChunkHandler ChunkHandler;
    internal readonly BeaconEmojiPicker EmojiPicker = new();

    public string ChatInput = string.Empty;

    // An active ImGui input owns its edit buffer; writing ChatInput directly
    // can be overwritten on the next callback. Consume native map insertions
    // once inside that buffer, while keeping inactive-draft insertion immediate.
    private readonly Queue<string> pendingNativeLocations = new();

    internal void ClearNativeLocationInsertions() => pendingNativeLocations.Clear();

    internal void InsertNativeLocation(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (InputFocused || pendingNativeLocations.Count != 0)
        {
            if (pendingNativeLocations.Contains(text)) return;
            if (pendingNativeLocations.Count >= 8)
            {
                Plugin.ChatGui.PrintError("ChatBeacon: Too many pending location insertions.");
                return;
            }
            pendingNativeLocations.Enqueue(text);
            Activate = true;
            return;
        }

        var decision = RegressionPolicy.LocationInsertion(ChatInput, text, DraftBufferSize);
        if (decision == DraftInsertion.Duplicate) return;
        if (decision == DraftInsertion.Full)
        {
            Plugin.ChatGui.PrintError("ChatBeacon: Not enough room in the draft for the location link.");
            return;
        }
        ChatInput += text;
        ActivatePos = Encoding.UTF8.GetByteCount(ChatInput);
        Activate = true;
    }

    public bool FocusedPreview;
    public bool Activate;
    public bool InputFocused;
    // One-shot focus request, valid only on the next UI frame after a send.
    private long privateRefocusFrame = -1;
    internal void CancelPrivateRefocus() => privateRefocusFrame = -1;

    public bool PlayedClosingSound = true;

    public long FrameTime; // set every frame
    public long LastActivityTime = Environment.TickCount64;

    public int CursorPos;
    public int ActivatePos = -1;

    public readonly string InputHandlerId;

    public InputHandler(IChatWindow mainWindow, Plugin plugin, string id)
    {
        MainWindow = mainWindow;
        Plugin = plugin;
        InputHandlerId = id;

        SendHandler = new SendHandler(plugin);
        ChunkHandler = new ChunkHandler(plugin);
        PayloadHandler = new PayloadHandler(this);
        AutoCompleteHandler = new AutoCompleteHandler(this);
    }

    public void DrawInputArea(Tab activeTab, float inputWidth, ref bool tellSpecial, bool fullDraftTooltip = false)
    {
        var inputType = activeTab.CurrentChannel.UseTempChannel
            ? activeTab.CurrentChannel.TempChannel.ToChatType()
            : activeTab.CurrentChannel.Channel.ToChatType();

        var isCommand = ChatInput.Trim().StartsWith('/');
        if (isCommand)
        {
            var command = ChatInput.Split(' ')[0];
            if (Plugin.Commands.TextCommandChannels.TryGetValue(command, out var channel))
                inputType = channel;

            if (!IsValidCommand(command))
                inputType = ChatType.Error;
        }

        var normalColor = ImGui.GetColorU32(ImGuiCol.Text);
        var inputColour = Plugin.Config.ChatColours.TryGetValue(inputType, out var inputCol) ? inputCol : inputType.DefaultColor();

        if (!isCommand && Plugin.ExtraChat.ChannelOverride is var (_, overrideColour))
            inputColour = overrideColour;

        if (isCommand && Plugin.ExtraChat.ChannelCommandColours.TryGetValue(ChatInput.Split(' ')[0], out var ecColour))
            inputColour = ecColour;

        var push = inputColour != null;
        using (ImRaii.PushColor(ImGuiCol.Text, push ? ColourUtil.RgbaToAbgr(inputColour!.Value) : 0, push))
        {
            var isChatEnabled = activeTab is { InputDisabled: false };
            bool resumeAfterSend = privateRefocusFrame == Plugin.ChatLog.InputFocusFrame &&
                Plugin.Config.BeaconKeepPrivateInputAfterSend && activeTab.BeaconConversation &&
                MainWindow is Popout &&
                ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows) &&
                !ImGui.IsKeyDown(ImGuiKey.Escape) &&
                !ImGui.IsMouseClicked(ImGuiMouseButton.Left) &&
                !ImGui.IsMouseClicked(ImGuiMouseButton.Right) &&
                !ImGui.IsMouseClicked(ImGuiMouseButton.Middle) &&
                !ImGui.IsAnyItemActive();
            privateRefocusFrame = -1;
            if (isChatEnabled && (Activate || FocusedPreview || resumeAfterSend))
            {
                FocusedPreview = false;
                ImGui.SetKeyboardFocusHere();
            }

            var chatCopy = ChatInput;
            using (ImRaii.Disabled(!isChatEnabled))
            {
                var flags = InputFlags | (!isChatEnabled ? ImGuiInputTextFlags.ReadOnly : ImGuiInputTextFlags.None);
                ImGui.SetNextItemWidth(inputWidth);
                ImGui.InputTextWithHint("##chat2-input", isChatEnabled ? "": Language.ChatLog_DisabledInput, ref ChatInput, DraftBufferSize, flags, Callback);
            }
            var inputActive = ImGui.IsItemActive();
            bool inputDeactivated = ImGui.IsItemDeactivated();
            InputFocused = isChatEnabled && inputActive;
            if (InputFocused && ImGui.IsItemActivated())
            {
                if (MainWindow is Popout popout)
                    Plugin.ChatLog.RememberPrivateInput(popout);
                else
                    Plugin.ChatLog.PreferMainInput();
            }

            // The inherited rich preview belongs to the main input handler,
            // so never show its text when hovering a different PM's input.
            var tooltipDraw = MainWindow is not Popout &&
                Plugin.Config.PreviewPosition is PreviewPosition.Tooltip && Plugin.InputPreview.IsDrawable;
            if (fullDraftTooltip && ChatInput.Length > 0 && ImGui.IsItemHovered())
            {
                ImGuiUtil.PinNextWindowToCurrentViewport();
                using var tooltip = ImRaii.Tooltip();
                ImGui.TextDisabled("Full draft (not sent)");
                using var wrap = ImRaii.TextWrapPos(ImGui.GetCursorPosX() + 420f * ImGuiHelpers.GlobalScale);
                ImGui.TextUnformatted(ChatInput);
            }
            else if (tooltipDraw && ImGui.IsItemHovered())
            {
                ImGui.SetNextWindowSize(new Vector2(500 * ImGuiHelpers.GlobalScale, -1));
                ImGuiUtil.PinNextWindowToCurrentViewport();
                using var tooltip = ImRaii.Tooltip();
                Plugin.InputPreview.DrawPreview();
            }

            if (inputDeactivated)
            {
                if (ImGui.IsKeyDown(ImGuiKey.Escape))
                {
                    ChatInput = chatCopy;

                    if (activeTab.CurrentChannel.UseTempChannel)
                    {
                        activeTab.CurrentChannel.ResetTempChannel();
                        tellSpecial = false;
                        if (!activeTab.PopOut && ReferenceEquals(activeTab, Plugin.CurrentTab))
                            Plugin.Functions.Chat.SetChannelWithExtraChat(activeTab.EffectiveInputChannel);
                    }
                }

                if (ImGui.IsKeyDown(ImGuiKey.Enter) || ImGui.IsKeyDown(ImGuiKey.KeypadEnter))
                {
                    Plugin.CommandHelpWindow.IsOpen = false;
                    bool usedTemporaryChannel = activeTab.CurrentChannel.UseTempChannel;
                    bool keepTyping = isChatEnabled && Plugin.Config.BeaconKeepPrivateInputAfterSend &&
                        MainWindow is Popout && activeTab.BeaconConversation &&
                        activeTab.EffectiveInputChannel == InputChannel.Tell &&
                        !string.IsNullOrWhiteSpace(ChatInput) && !ChatInput.TrimStart().StartsWith('/') &&
                        !ImGui.IsKeyDown(ImGuiKey.Escape) &&
                        ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows);
                    SendHandler.SendChatBox(activeTab, ref ChatInput, ref tellSpecial);

                    if (keepTyping && string.IsNullOrEmpty(ChatInput))
                    {
                        // Single-line ImGui input deactivates on Enter. Request
                        // focus only for the next frame, without raising the
                        // window or intercepting movement keys ourselves.
                        privateRefocusFrame = Plugin.ChatLog.InputFocusFrame + 1;
                        ImGui.SetNextFrameWantCaptureKeyboard(true);
                    }

                    if (usedTemporaryChannel || activeTab.CurrentChannel.UseTempChannel)
                    {
                        activeTab.CurrentChannel.ResetTempChannel();
                        tellSpecial = false;
                        if (!activeTab.PopOut && ReferenceEquals(activeTab, Plugin.CurrentTab))
                            Plugin.Functions.Chat.SetChannelWithExtraChat(activeTab.EffectiveInputChannel);
                    }
                }
            }

            // Process keybinds that have modifiers while the chat is focused.
            if (inputActive)
            {
                // Native ImGui owns standard text editing shortcuts.
                var io = ImGui.GetIO();
                if (!(io.KeyCtrl && !io.KeyAlt &&
                    (ImGui.IsKeyDown(ImGuiKey.A) || ImGui.IsKeyDown(ImGuiKey.C) ||
                     ImGui.IsKeyDown(ImGuiKey.V) || ImGui.IsKeyDown(ImGuiKey.X) ||
                     ImGui.IsKeyDown(ImGuiKey.Z) || ImGui.IsKeyDown(ImGuiKey.Y))))
                    Plugin.Functions.KeybindManager.HandleKeybinds(KeyboardSource.ImGui, true, true);
                LastActivityTime = FrameTime;
            }

            // Only trigger unfocused if we are currently not calling the auto complete
            if (!Activate && !inputActive && privateRefocusFrame < 0 && AutoCompleteHandler.AutoCompleteInfo == null)
            {
                if (Plugin.Config.PlaySounds && !PlayedClosingSound)
                {
                    PlayedClosingSound = true;
                    unsafe { UIGlobals.PlaySoundEffect(ChatCloseSfx); }
                }

                if (activeTab.CurrentChannel.UseTempChannel)
                {
                    activeTab.CurrentChannel.ResetTempChannel();
                    tellSpecial = false;
                    if (!activeTab.PopOut && ReferenceEquals(activeTab, Plugin.CurrentTab))
                        Plugin.Functions.Chat.SetChannelWithExtraChat(activeTab.EffectiveInputChannel);
                }
            }

            using (var context = ImRaii.ContextPopupItem("ChatInputContext"))
            {
                if (context)
                {
                    using var pushedColor = ImRaii.PushColor(ImGuiCol.Text, normalColor);
                    using (ImRaii.Disabled(ChatInput.Length == 0))
                    {
                        if (ImGui.Selectable("Copy draft")) ImGui.SetClipboardText(ChatInput);
                    }
                    using (ImRaii.Disabled(!isChatEnabled))
                    {
                        if (ImGui.Selectable("Paste into draft"))
                        {
                            // Explicit fallback: append without replacing or sending
                            // the existing draft. Native Ctrl+V still inserts at selection.
                            var clipboard = ImGui.GetClipboardText() ?? "";
                            var builder = new StringBuilder(ChatInput);
                            int remaining = DraftBufferSize - 1 - Encoding.UTF8.GetByteCount(ChatInput);
                            foreach (var rune in clipboard.EnumerateRunes())
                            {
                                if (rune.Value is 10 or 13 or 9)
                                {
                                    if (remaining <= 0) break;
                                    builder.Append(' ');
                                    remaining--;
                                    continue;
                                }
                                if (Rune.IsControl(rune) || !rune.IsBmp ||
                                    !Plugin.Functions.Chat.IsCharValid((char)rune.Value)) continue;
                                if (rune.Utf8SequenceLength > remaining) break;
                                builder.Append(rune.ToString());
                                remaining -= rune.Utf8SequenceLength;
                            }
                            ChatInput = builder.ToString();
                            ActivatePos = Encoding.UTF8.GetByteCount(ChatInput);
                            Activate = true;
                        }
                    }
                    ImGui.Separator();
                    if (ImGui.Selectable(Language.ChatLog_HideChat))
                        MainWindow.CurrentHideState = HideState.User;
                }
            }
        }
    }

    internal static float MessageLengthBarHeight => 4f + ImGui.GetStyle().ItemSpacing.Y;

    internal void DrawMessageLength(Tab tab, bool tellSpecial)
    {
        if (!Plugin.Config.BeaconShowMessageLength) return;
        // Match the input's conservative UTF-8 buffer budget, reserving a NUL byte.
        int draftLimit = DraftBufferSize - 1;
        int draftBytes = Encoding.UTF8.GetByteCount(ChatInput);
        string trimmed = ChatInput.Trim();
        int estimatedBytes = Encoding.UTF8.GetByteCount(trimmed);

        // Ordinary outgoing chat is prefixed by SendHandler; direct tells don't need
        // a /tell command, but archived targets with no content ID do.
        if (trimmed.Length > 0 && !trimmed.StartsWith('/') && !tellSpecial &&
            !trimmed.StartsWith("<at:", StringComparison.Ordinal))
        {
            var target = tab.ResolveInputTellTarget();
            if (target != null)
            {
                if (target.ContentId == 0)
                    estimatedBytes += Encoding.UTF8.GetByteCount($"/tell {target.ToTargetString()} ");
            }
            else
            {
                var channel = tab.CurrentChannel.UseTempChannel
                    ? tab.CurrentChannel.TempChannel : tab.CurrentChannel.Channel;
                estimatedBytes += Encoding.UTF8.GetByteCount(channel.Prefix() + " ");
            }
        }

        // Native placeholder/pronoun expansion can change the final length. This
        // is an advisory estimate, not a new send restriction or a truncation rule.
        float fraction = MathF.Max(draftBytes / (float)draftLimit, estimatedBytes / (float)ChatEntryBudget);
        float width = ImGui.GetContentRegionAvail().X;
        if (width <= 0f) return;
        var pos = ImGui.GetCursorScreenPos();
        const float height = 4f;
        var end = pos + new Vector2(width, height);
        var draw = ImGui.GetWindowDrawList();
        var track = new Vector4(.45f, .52f, .58f, .20f);
        var fill = fraction >= .98f ? new Vector4(.96f, .33f, .36f, 1f) :
            fraction >= .80f ? new Vector4(1f, .73f, .30f, 1f) :
            Plugin.Config.BeaconAccent with { W = .90f };
        draw.AddRectFilled(pos, end, ColourUtil.Vector4ToAbgr(track), 2f);
        if (fraction > 0f)
            draw.AddRectFilled(pos, pos + new Vector2(width * Math.Clamp(fraction, 0f, 1f), height),
                ColourUtil.Vector4ToAbgr(fill), 2f);
        ImGui.Dummy(new Vector2(width, height));
        if (ImGui.IsItemHovered())
        {
            ImGuiUtil.Tooltip($"Draft: {draftBytes}/{draftLimit} UTF-8 bytes\n" +
                $"Estimated chat entry: {estimatedBytes}/{ChatEntryBudget} bytes\n" +
                "Includes channel/target prefix where applicable. Game placeholders may change the final length.");
        }
    }

    private bool IsValidCommand(string command)
    {
        return Plugin.CommandManager.Commands.ContainsKey(command) || Plugin.Commands.AllCommands.ContainsKey(command);
    }

    private unsafe int Callback(scoped ref ImGuiInputTextCallbackData data)
    {
        // Character-filter callbacks do not expose the editable buffer.
        // Return immediately for accepted AND rejected characters, including paste.
        if (data.EventFlag == ImGuiInputTextFlags.CallbackCharFilter)
            return Plugin.Functions.Chat.IsCharValid((char)data.EventChar) ? 0 : 1;

        // We play the opening sound here only if closing sound has been played before
        if (Plugin.Config.PlaySounds && PlayedClosingSound)
        {
            PlayedClosingSound = false;
            UIGlobals.PlaySoundEffect(ChatOpenSfx);
        }

        // Set the cursor pos to the user selected
        if (Plugin.InputPreview.SelectedCursorPos != -1)
        {
            data.CursorPos = Plugin.InputPreview.SelectedCursorPos;
            Plugin.InputPreview.SelectedCursorPos = -1;
        }

        if (data.EventFlag == ImGuiInputTextFlags.CallbackAlways && pendingNativeLocations.Count != 0)
        {
            while (pendingNativeLocations.TryDequeue(out var insertion))
            {
                var current = MemoryHelper.ReadString((nint)data.Buf, data.BufTextLen);
                var decision = RegressionPolicy.LocationInsertion(current, insertion, DraftBufferSize);
                if (decision == DraftInsertion.Duplicate) continue;
                if (decision == DraftInsertion.Full || data.BufTextLen + Encoding.UTF8.GetByteCount(insertion) >= DraftBufferSize)
                {
                    Plugin.ChatGui.PrintError("ChatBeacon: Not enough room in the draft for the location link.");
                    continue;
                }
                data.InsertChars(data.BufTextLen, insertion);
                data.CursorPos = data.BufTextLen;
                data.SelectionStart = data.SelectionEnd = data.CursorPos;
                ActivatePos = data.CursorPos;
            }
        }

        CursorPos = data.CursorPos;
        if (data.EventFlag == ImGuiInputTextFlags.CallbackCompletion)
        {
            if (data.CursorPos == 0)
            {
                AutoCompleteHandler.AutoCompleteInfo = new AutoCompleteInfo(string.Empty, data.CursorPos, data.CursorPos);
                AutoCompleteHandler.AutoCompleteOpen = true;
                AutoCompleteHandler.AutoCompleteSelection = 0;

                return 0;
            }

            int white;
            for (white = data.CursorPos - 1; white >= 0; white--)
                if (data.Buf[white] == ' ')
                    break;

            var start = data.Buf + white + 1;
            var end = data.CursorPos - white - 1;
            var utf8Message = Marshal.PtrToStringUTF8((nint)start, end);
            var correctedCursor = data.CursorPos - (end - utf8Message.Length);
            AutoCompleteHandler.AutoCompleteInfo = new AutoCompleteInfo(utf8Message, white + 1, correctedCursor);
            AutoCompleteHandler.AutoCompleteOpen = true;
            AutoCompleteHandler.AutoCompleteSelection = 0;
            return 0;
        }


        if (Activate)
        {
            Activate = false;
            data.CursorPos = ActivatePos > -1 ? Math.Clamp(ActivatePos, 0, data.BufTextLen) : data.BufTextLen;
            data.SelectionStart = data.SelectionEnd = data.CursorPos;
            ActivatePos = -1;
        }

        Plugin.CommandHelpWindow.IsOpen = false;
        var text = MemoryHelper.ReadString((nint) data.Buf, data.BufTextLen);
        if (text.StartsWith('/'))
        {
            var command = text.Split(' ')[0];
            if (Plugin.Commands.AllCommands.TryGetValue(command, out var textCommand))
                Plugin.CommandHelpWindow.UpdateContent(textCommand.Description);
            else if (Plugin.CommandManager.Commands.TryGetValue(command, out var info) && info.ShowInHelp)
                Plugin.CommandHelpWindow.UpdateContent(info.HelpMessage);
        }

        if (data.EventFlag != ImGuiInputTextFlags.CallbackHistory)
            return 0;

        var prevPos = SendHandler.InputBacklogIdx;
        switch (data.EventKey)
        {
            case ImGuiKey.UpArrow:
                switch (SendHandler.InputBacklogIdx)
                {
                    case -1:
                        var offset = 0;

                        if (!string.IsNullOrWhiteSpace(ChatInput))
                        {
                            SendHandler.AddBacklog(ChatInput);
                            offset = 1;
                        }

                        SendHandler.InputBacklogIdx = SendHandler.InputBacklog.Count - 1 - offset;
                        break;
                    case > 0:
                        SendHandler.InputBacklogIdx--;
                        break;
                }
                break;
            case ImGuiKey.DownArrow:
                if (SendHandler.InputBacklogIdx != -1)
                    if (++SendHandler.InputBacklogIdx >= SendHandler.InputBacklog.Count)
                        SendHandler.InputBacklogIdx = -1;
                break;
        }

        if (prevPos == SendHandler.InputBacklogIdx)
            return 0;

        var historyStr = SendHandler.InputBacklogIdx >= 0 ? SendHandler.InputBacklog[SendHandler.InputBacklogIdx] : string.Empty;
        data.DeleteChars(0, data.BufTextLen);
        data.InsertChars(0, historyStr);

        return 0;
    }
}