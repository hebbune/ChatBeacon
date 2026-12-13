using System.Text;
using ChatTwo.Code;
using ChatTwo.GameFunctions;
using ChatTwo.GameFunctions.Types;
using ChatTwo.Util;

namespace ChatTwo.Ui.Handler;

public class SendHandler
{
    private readonly Plugin Plugin;

    public List<string> InputBacklog = [];
    public int InputBacklogIdx = -1;

    private string Message = string.Empty;
    private bool TellSpecialUnused;

    public SendHandler(Plugin plugin)
    {
        Plugin = plugin;
    }

    public void SendWithoutContext(string message)
    {
        Message = message;
        SendChatBox(Plugin.CurrentTab, ref Message, ref TellSpecialUnused);
    }

    public void SendChatBox(Tab activeTab, ref string chatInput, ref bool tellSpecial)
    {
        if (!string.IsNullOrWhiteSpace(chatInput))
        {
            var trimmed = chatInput.Trim();
            AddBacklog(trimmed);
            InputBacklogIdx = -1;

            if (HasTranslationCommand(trimmed))
            {
                activeTab.CurrentChannel.ResetTempChannel();
                chatInput = string.Empty;
                return;
            }

            // Explicit slash commands must always reach the game command parser,
            // even if a prior native Tell activation left this flag set.
            if (trimmed.StartsWith('/') ||
                (activeTab.EffectiveInputChannel != InputChannel.Tell &&
                 !(Sheets.IsInForay() && activeTab.CurrentChannel.UseTempChannel)))
                tellSpecial = false;
            if (tellSpecial)
            {
                var tellBytes = Encoding.UTF8.GetBytes(trimmed);
                AutoTranslate.ReplaceWithPayload(ref tellBytes);

                Plugin.Functions.Chat.SendTellUsingCommandInner(tellBytes);
                tellSpecial = false;

                activeTab.CurrentChannel.ResetTempChannel();
                chatInput = string.Empty;
                return;
            }

            if (!trimmed.StartsWith('/'))
            {
                var target = activeTab.ResolveInputTellTarget();
                var channel = activeTab.EffectiveInputChannel;
                if (channel == InputChannel.Tell && target?.IsSet() != true)
                {
                    Plugin.ChatGui.PrintError("ChatBeacon: Select a valid tell recipient before sending.");
                    return;
                }
                if (target != null)
                {
                    // ContentId 0 is a case where we can't directly send messages, so we send a /tell formatted message and let the game handle it
                    if (target.ContentId == 0)
                    {
                        trimmed = $"/tell {target.ToTargetString()} {trimmed}";
                        var tellBytes = Encoding.UTF8.GetBytes(trimmed);
                        AutoTranslate.ReplaceWithPayload(ref tellBytes);

                        ChatBox.SendMessageUnsafe(tellBytes);

                        activeTab.CurrentChannel.ResetTempChannel();
                        chatInput = string.Empty;
                        return;
                    }

                    var reason = target.Reason;
                    var world = Sheets.WorldSheet.GetRow(target.World);
                    if (world is { IsPublic: true })
                    {
                        if (reason == TellReason.Reply && GameFunctions.GameFunctions.GetFriends().Any(friend => friend.ContentId == target.ContentId))
                            reason = TellReason.Friend;

                        var tellBytes = Encoding.UTF8.GetBytes(trimmed);
                        AutoTranslate.ReplaceWithPayload(ref tellBytes);

                        Plugin.Functions.Chat.SendTell(reason, target.ContentId, target.Name, (ushort) world.RowId, tellBytes, trimmed);
                    }

                    activeTab.CurrentChannel.ResetTempChannel();
                    chatInput = string.Empty;
                    return;
                }

                if (channel == InputChannel.Invalid)
                {
                    Plugin.ChatGui.PrintError("ChatBeacon: Chat channel is not initialized. Select a channel or use a slash command.");
                    return;
                }
                trimmed = $"{channel.Prefix()} {trimmed}";
            }

            var bytes = Encoding.UTF8.GetBytes(trimmed);
            AutoTranslate.ReplaceWithPayload(ref bytes);

            ChatBox.SendMessageUnsafe(bytes);
            // A bare native channel command can change the shell before the
            // hidden chat addon's label callback fires. Read the actual result
            // immediately, not a guessed channel, and don't override fixed tabs.
            if (IsStandaloneChannelCommand(trimmed) && ReferenceEquals(activeTab, Plugin.CurrentTab) &&
                activeTab.Channel == null && !activeTab.PopOut)
                Plugin.Functions.Chat.RefreshInputChannel();
        }

        activeTab.CurrentChannel.ResetTempChannel();
        chatInput = string.Empty;
    }

    private static readonly HashSet<string> StandaloneChannelCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "/s", "/say", "/p", "/party", "/a", "/alliance", "/fc", "/freecompany",
        "/y", "/yell", "/sh", "/shout", "/b", "/beginner", "/pt", "/pvpteam",
        "/l", "/linkshell", "/cwl", "/cwlinkshell",
    };

    private static bool IsStandaloneChannelCommand(string text)
    {
        if (StandaloneChannelCommands.Contains(text)) return true;
        for (int i = 1; i <= 8; i++)
            if (text.Equals($"/l{i}", StringComparison.OrdinalIgnoreCase) ||
                text.Equals($"/linkshell{i}", StringComparison.OrdinalIgnoreCase) ||
                text.Equals($"/cwl{i}", StringComparison.OrdinalIgnoreCase) ||
                text.Equals($"/cwlinkshell{i}", StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    private bool HasTranslationCommand(string trimmed)
    {
        var messageBytes = Encoding.UTF8.GetBytes(trimmed);
        if (AutoTranslate.StartsWithCommand(ref messageBytes))
        {
            ChatBox.SendMessageUnsafe(messageBytes);
            return true;
        }

        return false;
    }

    public void AddBacklog(string message)
    {
        for (var i = 0; i < InputBacklog.Count; i++)
        {
            if (InputBacklog[i] != message)
                continue;

            InputBacklog.RemoveAt(i);
            break;
        }

        InputBacklog.Add(message);
    }
}