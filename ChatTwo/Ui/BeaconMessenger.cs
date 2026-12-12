using System.Globalization;
using System.Numerics;
using ChatTwo.Code;
using ChatTwo.Ui.Handler;
using ChatTwo.Util;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Text;
using Dalamud.Interface.Utility.Raii;

namespace ChatTwo.Ui;

/// <summary>Optional, paged bubble layout for ordinary channels and conversations.</summary>
internal sealed class BeaconMessenger
{
    private const int PageSize = 200;
    private readonly Dictionary<Guid, int> pageEnds = new();

    internal static Vector4 BubbleColor(Configuration c, bool outgoing) =>
        c.BeaconCustomBubbleColors
            ? (outgoing ? c.BeaconOutgoingBubbleColor : c.BeaconIncomingBubbleColor)
            : (outgoing
                ? Vector4.Lerp(c.BeaconControlColor, c.BeaconAccent, .35f) with { W = .90f }
                : c.BeaconControlColor with { W = .85f });

    internal void Draw(Plugin plugin, Tab tab, ChunkHandler chunks, PayloadHandler handler, bool switchedTab)
    {
        var c = Plugin.Config;
        using var id = ImRaii.PushId("messenger-" + tab.Identifier);
        var follow = switchedTab || ImGui.GetScrollY() >= ImGui.GetScrollMaxY() - 6f;
        if (switchedTab) pageEnds.Remove(tab.Identifier);
        bool pageChanged = false;
        try
        {
            using var messages = tab.Messages.GetReadOnly(3);
            int count = messages.Count;
            int first = Math.Max(0, count - Math.Clamp(c.MaxLinesToRender, 1, 10000));
            int end = pageEnds.TryGetValue(tab.Identifier, out int saved)
                ? Math.Clamp(saved, first, count)
                : count;
            if (end <= first || end >= count)
            {
                end = count;
                pageEnds.Remove(tab.Identifier);
            }
            int start = Math.Max(first, end - PageSize);
            if (start > first || end < count)
            {
                if (start > first && ImGui.Button("Older messages"))
                {
                    end = start;
                    pageEnds[tab.Identifier] = end;
                    pageChanged = true;
                }
                if (end < count)
                {
                    if (start > first) ImGui.SameLine();
                    if (ImGui.Button("Newer"))
                    {
                        end = Math.Min(count, end + PageSize);
                        pageEnds[tab.Identifier] = end;
                        pageChanged = true;
                    }
                    ImGui.SameLine();
                    if (ImGui.Button("Latest"))
                    {
                        end = count;
                        pageChanged = true;
                    }
                }
                if (end == count) pageEnds.Remove(tab.Identifier);
                start = Math.Max(first, end - PageSize);
                ImGui.TextDisabled($"{start - first + 1}-{end - first} of {count - first} messages");
                ImGui.Separator();
            }
            DateTimeOffset? lastTime = null;
            float rowStart = ImGui.GetCursorPosX();
            for (int i = start; i < end; i++)
            {
                var message = messages[i];
                var time = message.Date.ToLocalTime();
                bool newDay = lastTime.HasValue && time.Date != lastTime.Value.ToLocalTime().Date;
                if (tab.DisplayTimestamp && (!lastTime.HasValue || newDay ||
                    (message.Date - lastTime.Value).TotalMinutes >= 5))
                {
                    var stamp = time.ToString("t", c.Use24HourClock ? CultureInfo.CreateSpecificCulture("de-DE") : null);
                    if (newDay || time.Date != DateTime.Today) stamp = time.ToString("d") + "  ·  " + stamp;
                    ImGui.SetCursorPosX(rowStart + MathF.Max(0f, (ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(stamp).X) / 2f));
                    ImGui.TextDisabled(stamp);
                    ImGui.SetCursorPosX(rowStart);
                    lastTime = message.Date;
                }

                // A mixed channel needs to keep channel identity and original rich sender text.
                bool player = message.Code.IsPlayerMessage() || message.Code.Type is ChatType.PvpTeam ||
                    message.ExtraChatChannel != Guid.Empty;
                if (player)
                {
                    bool outgoing = message.Code.Type == ChatType.TellOutgoing ||
                        (message.Code.Type != ChatType.TellIncoming &&
                            (message.Code.Source == XivChatRelationKind.LocalPlayer ||
                             (message.Receiver != 0 && message.ContentId == message.Receiver)));
                    DrawBubble(plugin, tab, message, chunks, handler, outgoing);
                }
                else
                {
                    // Avoid giant bubbles for battle spam, loot and other system events.
                    float width = ImGui.GetContentRegionAvail().X;
                    if (message.Sender.Count > 0)
                    {
                        chunks.DrawChunks(message.Sender, true, handler, width);
                        ImGui.SameLine();
                    }
                    chunks.DrawChunks(message.Content.Count > 0 ? message.Content :
                        new List<Chunk> { new TextChunk(ChunkSource.Content, null, " ") }, true, handler, width);
                }
                ImGui.SetCursorPosX(rowStart);
            }
            if (start > first || end < count)
            {
                using var bottomId = ImRaii.PushId("bottom-history-controls");
                ImGui.Separator();
                if (start > first && ImGui.Button("Older messages"))
                {
                    pageEnds[tab.Identifier] = start;
                    pageChanged = true;
                }
                if (end < count)
                {
                    if (start > first) ImGui.SameLine();
                    if (ImGui.Button("Newer"))
                    {
                        pageEnds[tab.Identifier] = Math.Min(count, end + PageSize);
                        pageChanged = true;
                    }
                    ImGui.SameLine();
                    if (ImGui.Button("Latest"))
                    {
                        pageEnds.Remove(tab.Identifier);
                        pageChanged = true;
                    }
                }
            }
            if (pageChanged || (follow && end == count)) ImGui.SetScrollHereY(1f);
        }
        catch (ApplicationException) { /* Timed-out message read lock. */ }
        catch (Exception ex) { Plugin.Log.Warning(ex, "Error drawing main Messenger layout"); }
        handler.Draw();
    }

    private static void DrawBubble(Plugin plugin, Tab tab, Message message, ChunkHandler chunks,
        PayloadHandler handler, bool outgoing)
    {
        float avail = ImGui.GetContentRegionAvail().X;
        if (avail < 12f) return;
        float padX = MathF.Min(9f, avail * .12f), padY = 5f;
        var text = string.Concat(message.Content.Select(chunk => chunk.StringValue()));
        if (string.IsNullOrWhiteSpace(text)) text = " ";
        var label = message.Code.Type.Name();
        var sender = string.Concat(message.Sender.Select(chunk => chunk.StringValue()));
        float headerWidth = ImGui.CalcTextSize(sender).X;
        float maxWidth = MathF.Min(avail, MathF.Max(48f, avail * .84f));
        float minWidth = MathF.Min(maxWidth, 48f);
        float width = Math.Clamp(MathF.Max(ImGui.CalcTextSize(text).X,
            MathF.Max(headerWidth + 48f, ImGui.CalcTextSize(label).X)) + padX * 2 + 6f, minWidth, maxWidth);
        float offset = outgoing ? avail - width : 0f;
        var row = ImGui.GetCursorScreenPos();
        var top = row + new Vector2(offset, 0);
        float inner = MathF.Max(1f, width - padX * 2);
        float right = top.X + width - padX;
        var draw = ImGui.GetWindowDrawList();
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
                    // Render channel names and original sender chunks (including player links).
                    ImGui.TextDisabled(label);
                    if (message.Sender.Count > 0)
                    {
                        plugin.Social.DrawTags(message, handler, chunks, inner);
                        chunks.DrawChunks(message.Sender, true, handler, inner, right);
                    }
                    chunks.DrawChunks(message.Content.Count > 0 ? message.Content :
                        new List<Chunk> { new TextChunk(ChunkSource.Content, null, " ") }, true, handler, inner, right);
                }
                finally { ImGui.EndGroup(); }
                bottom = MathF.Max(bottom, ImGui.GetItemRectMax().Y + padY);
            }
            finally { ImGui.Unindent(offset + padX); }
            draw.ChannelsSetCurrent(0);
            float rounding = float.IsFinite(Plugin.Config.BeaconBubbleRounding)
                ? Math.Clamp(Plugin.Config.BeaconBubbleRounding, 0f, 18f) : 8f;
            draw.AddRectFilled(top, new Vector2(top.X + width, bottom),
                ColourUtil.Vector4ToAbgr(BubbleColor(Plugin.Config, outgoing)), rounding);
        }
        finally { draw.ChannelsMerge(); }
        if (tab.DisplayTimestamp && message.Content.All(c => c.Link == null) &&
            message.Sender.All(c => c.Link == null) && ImGui.IsWindowHovered() &&
            ImGui.IsMouseHoveringRect(top, new Vector2(top.X + width, bottom)))
            ImGuiUtil.Tooltip(message.Date.ToLocalTime().ToString("F"));
        ImGui.SetCursorScreenPos(new Vector2(row.X, bottom + 3f));
        ImGui.Dummy(new Vector2(1f, 1f));
    }
}
