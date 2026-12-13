using System.Globalization;
using System.Numerics;
using ChatTwo.Code;
using ChatTwo.Ui.Handler;
using ChatTwo.Util;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Interface.Utility.Raii;

namespace ChatTwo.Ui;

/// <summary>Optional, paged bubble layout for ordinary channels and conversations.</summary>
internal sealed class BeaconMessenger
{
    private const int PageSize = 200;
    private const int PageStep = 100;
    private const float EdgeTolerance = 6f;
    private sealed class HistoryPage
    {
        // Null means live/latest. Pin older pages to a message ID, not a
        // moving index, so appending or pruning live messages cannot shift them.
        public Guid? EndId;
        public int EndHint;
        public Guid? AnchorId;
        public float AnchorOffset;
        public bool Initialized;
        public float LastScroll;
        public float LastMax;
        public bool Settling;
    }
    private readonly Dictionary<Guid, HistoryPage> historyPages = new();

    // Actual ImGui group widths can differ from the sum of rich chunk estimates.
    // Keep only a bounded set of recent sender measurements, not chat history.
    private static readonly Dictionary<Guid, (float Estimate, float FontSize, bool Anonymous, float Width)> headerWidths = new();

    internal static Vector4 BubbleColor(Configuration c, bool outgoing, bool hovered = false)
    {
        if (c.BeaconCustomBubbleColors)
        {
            var color = outgoing ? c.BeaconOutgoingBubbleColor : c.BeaconIncomingBubbleColor;
            return hovered ? Vector4.Lerp(color, Vector4.One, .12f) with { W = color.W } : color;
        }
        // Direction is indicated by alignment; reserve the bright accent for hover.
        float tint = hovered ? (outgoing ? .35f : .20f) : (outgoing ? .08f : 0f);
        return Vector4.Lerp(c.BeaconControlColor, c.BeaconAccent, tint) with
            { W = hovered ? .90f : .85f };
    }

    internal static bool BubbleHovered(Vector2 top, Vector2 bottom) =>
        ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(top, bottom);

    // Center within the message pane, not the whole window (which includes the sidebar).
    internal static void DrawTimeDivider(DateTimeOffset localTime, bool includeDate, bool includeTime, bool compact)
    {
        var day = localTime.Date == DateTime.Today ? "Today" :
            localTime.Date == DateTime.Today.AddDays(-1) ? "Yesterday" : localTime.ToString("d");
        var time = localTime.ToString("t", Plugin.Config.Use24HourClock ? CultureInfo.CreateSpecificCulture("de-DE") : null);
        var label = includeDate ? (includeTime ? day + "  ·  " + time : day) : time;
        var startX = ImGui.GetCursorPosX();
        float avail = ImGui.GetContentRegionAvail().X;
        if (avail <= 1f) return;
        var size = ImGui.CalcTextSize(label);
        float gap = compact ? 2f : 4f;
        if (avail < size.X)
        {
            using (ImRaii.PushColor(ImGuiCol.Text, ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]))
                ImGui.TextWrapped(label);
            return;
        }
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + gap);
        var start = ImGui.GetCursorScreenPos();
        float offset = (avail - size.X) * .5f;
        var draw = ImGui.GetWindowDrawList();
        float y = start.Y + size.Y * .5f;
        float inset = 5f, lineGap = 9f;
        uint color = ImGui.GetColorU32(ImGuiCol.Separator);
        if (offset > inset + lineGap + 4f)
        {
            draw.AddLine(new Vector2(start.X + inset, y), new Vector2(start.X + offset - lineGap, y), color);
            draw.AddLine(new Vector2(start.X + offset + size.X + lineGap, y), new Vector2(start.X + avail - inset, y), color);
        }
        ImGui.SetCursorPosX(startX + offset);
        ImGui.TextDisabled(label);
        ImGui.SetCursorPosX(startX);
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + gap);
    }

    internal void Draw(Plugin plugin, Tab tab, ChunkHandler chunks, PayloadHandler handler, bool switchedTab)
    {
        var c = Plugin.Config;
        using var id = ImRaii.PushId("messenger-" + tab.Identifier);
        if (switchedTab) historyPages.Remove(tab.Identifier);
        if (!historyPages.TryGetValue(tab.Identifier, out var page))
        {
            // Bound state for removed tabs; never retain message objects.
            if (historyPages.Count >= 512) historyPages.Clear();
            historyPages[tab.Identifier] = page = new HistoryPage();
        }
        float scroll = ImGui.GetScrollY();
        float maxScroll = ImGui.GetScrollMaxY();
        bool atTop = scroll <= EdgeTolerance;
        bool atBottom = scroll >= maxScroll - EdgeTolerance;
        bool hovered = ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows);
        float wheel = hovered ? ImGui.GetIO().MouseWheel : 0f;
        bool movedToTop = page.LastScroll > EdgeTolerance && atTop;
        bool movedToBottom = page.LastScroll < page.LastMax - EdgeTolerance && atBottom;
        bool restoring = page.AnchorId.HasValue;
        bool follow = !page.Initialized || switchedTab || (atBottom && wheel <= 0f);
        try
        {
            using var messages = tab.Messages.GetReadOnly(3);
            int count = messages.Count;
            int first = Math.Max(0, count - Math.Clamp(c.MaxLinesToRender, 1, 10000));
            int end = count;
            if (page.EndId is Guid pinned)
            {
                int found = -1;
                // Usually unchanged, or shifted by one when the oldest row is
                // pruned. Only search the retained range when the hint is stale.
                int hint = Math.Clamp(page.EndHint, first, count);
                for (int delta = 0; delta <= 8 && found < 0; delta++)
                {
                    int left = hint - delta, right = hint + delta;
                    if (left >= first && left < count && messages[left].Id == pinned) found = left;
                    else if (right >= first && right < count && messages[right].Id == pinned) found = right;
                }
                if (found < 0)
                    for (int i = first; i < count; i++)
                        if (messages[i].Id == pinned) { found = i; break; }
                end = found >= 0 ? found + 1 : Math.Min(count, first + PageSize);
                if (end >= count) page.EndId = null;
                else
                {
                    page.EndHint = end - 1;
                    page.EndId = messages[end - 1].Id;
                }
            }
            int start = Math.Max(first, end - PageSize);
            bool canOlder = start > first;
            bool canNewer = end < count;
            // Edge transitions require user scroll intent, never merely a
            // newly opened or resized pane having a zero scroll range.
            bool changeOlder = page.Initialized && !restoring && !page.Settling && canOlder && atTop &&
                (wheel > 0f || (hovered && movedToTop && ImGui.IsMouseDown(ImGuiMouseButton.Left)));
            bool changeNewer = !changeOlder && page.Initialized && !restoring && !page.Settling && canNewer && atBottom &&
                (wheel < 0f || (hovered && movedToBottom && ImGui.IsMouseDown(ImGuiMouseButton.Left)));
            bool anchorFound = false;
            float anchorScroll = 0f;
            float firstRowY = ImGui.GetCursorPosY(), lastRowY = firstRowY;
            bool compact = c.BeaconCompactMessenger;
            // A dedicated Party/FC/etc. tab already tells the user which channel it is.
            static ChatType ChannelFamily(ChatType t) => t switch
            {
                ChatType.CrossParty or ChatType.Alliance => ChatType.Party,
                ChatType.TellOutgoing => ChatType.TellIncoming,
                _ => t
            };
            bool mixed = tab.SelectedChannels.Keys.Where(t =>
                new ChatCode((XivChatType)t, (XivChatRelationKind)0, (XivChatRelationKind)0).IsPlayerMessage()
                || t == ChatType.PvpTeam).Select(ChannelFamily).Distinct().Skip(1).Any()
                || tab.ExtraChatAll || tab.ExtraChatChannels.Count > 0;
            (ChatType Type, Guid Extra)? lastChannel = null;
            DateTimeOffset? lastTime = null;
            SenderRun incomingRun = default, outgoingRun = default;
            bool previousWasPlayer = false;
            bool previousOutgoing = false;
            int repeatMinutes = Math.Clamp(c.BeaconMessengerHeaderMinutes, 1, 5);
            float rowStart = ImGui.GetCursorPosX();
            for (int i = start; i < end; i++)
            {
                var message = messages[i];
                float rowY = ImGui.GetCursorPosY();
                if (i == start) firstRowY = rowY;
                if (i == end - 1) lastRowY = rowY;
                if (restoring && page.AnchorId == message.Id)
                {
                    anchorFound = true;
                    anchorScroll = rowY - page.AnchorOffset;
                }
                var time = message.Date.ToLocalTime();
                bool newDay = lastTime.HasValue && time.Date != lastTime.Value.ToLocalTime().Date;
                string? inlineTime = null;
                bool timestampBreak = tab.DisplayTimestamp && (!lastTime.HasValue || newDay ||
                    (message.Date - lastTime.Value).TotalMinutes >= 5);
                if (timestampBreak)
                {
                    incomingRun = outgoingRun = default;
                    var stamp = time.ToString("t", c.Use24HourClock ? CultureInfo.CreateSpecificCulture("de-DE") : null);
                    bool showDate = newDay || !lastTime.HasValue;
                    if (compact && c.BeaconInlineMessengerTimes)
                    {
                        inlineTime = stamp;
                        if (showDate) DrawTimeDivider(time, true, false, true);
                    }
                    else DrawTimeDivider(time, showDate, true, compact);
                    lastTime = message.Date;
                }

                // A mixed channel needs to keep channel identity and original rich sender text.
                bool player = message.Code.IsPlayerMessage() || message.Code.Type is ChatType.PvpTeam ||
                    message.ExtraChatChannel != Guid.Empty;
                if (player)
                {
                    bool outgoing = IsOutgoing(plugin, message);
                    int layout = c.MessengerLayoutFor(message.Code.Type);
                    bool hybrid = layout == 2;
                    bool namesAbove = layout == 1 || (layout == 0 && c.BeaconMessengerNamesAbove);
                    bool rowCompact = compact || hybrid;
                    var channelKey = (Type: message.Code.Type, Extra: message.ExtraChatChannel);
                    // Reset both sides on a channel change, except the two directions of Tell.
                    static ChatType GroupChannel(ChatType type) => type == ChatType.TellOutgoing ? ChatType.TellIncoming : type;
                    if (lastChannel is { } last && (GroupChannel(last.Type) != GroupChannel(channelKey.Type) ||
                        last.Extra != channelKey.Extra))
                        incomingRun = outgoingRun = default;
                    if (!c.BeaconMessengerRememberSide && previousWasPlayer && previousOutgoing != outgoing)
                        incomingRun = outgoingRun = default;
                    var run = outgoing ? outgoingRun : incomingRun;
                    var identity = c.BeaconMessengerGroupMessages ? GroupIdentity(message, outgoing) : default;
                    bool grouped = c.BeaconMessengerGroupMessages && identity.Kind != 0 &&
                        run.Identity.Matches(identity) && run.Channel == channelKey &&
                        message.Date >= run.LastMessage && time.Date == run.LastMessage.ToLocalTime().Date &&
                        (message.Date - run.HeaderAt).TotalMinutes < repeatMinutes &&
                        !(c.BeaconMentions && plugin.Social.IsMention(message));
                    bool showChannel = !tab.BeaconConversation && (!rowCompact ||
                        (mixed && c.BeaconCompactChannelLabels &&
                            (lastChannel != channelKey || (namesAbove && !grouped))));
                    if (grouped && c.BeaconMessengerGroupMessages && lastChannel == channelKey) showChannel = false;
                    if (!hybrid && c.BeaconMessengerGroupMessages && !grouped && previousWasPlayer && !timestampBreak)
                        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + (rowCompact ? 3f : 6f));
                    bool hideOwn = hybrid && c.BeaconHybridHideOwnName && outgoing &&
                        message.Code.Type is not (ChatType.TellOutgoing or ChatType.TellIncoming);
                    DrawBubble(plugin, tab, message, chunks, handler, outgoing, rowCompact, showChannel, inlineTime,
                        !grouped && !hideOwn, namesAbove, hybrid);
                    var nextRun = new SenderRun(identity, channelKey, message.Date, grouped ? run.HeaderAt : message.Date);
                    if (outgoing) outgoingRun = nextRun;
                    else incomingRun = nextRun;
                    previousWasPlayer = true;
                    previousOutgoing = outgoing;
                    lastChannel = channelKey;
                }
                else
                {
                    // System messages break a sender run.
                    incomingRun = outgoingRun = default;
                    previousWasPlayer = false;
                    lastChannel = null;
                    // Avoid giant bubbles for battle spam, loot and other system events.
                    float width = ImGui.GetContentRegionAvail().X;
                    if (inlineTime != null)
                    {
                        ImGui.TextDisabled(inlineTime);
                        if (width > ImGui.CalcTextSize(inlineTime).X + ImGui.GetFontSize() * 2) ImGui.SameLine();
                    }
                    if (message.Sender.Count > 0)
                    {
                        chunks.DrawChunks(message.DisplaySender(c.BeaconConversationWorlds), true, handler, width);
                        ImGui.SameLine();
                    }
                    chunks.DrawChunks(message.Content.Count > 0 ? message.Content :
                        new List<Chunk> { new TextChunk(ChunkSource.Content, null, " ") }, true, handler, width);
                }
                ImGui.SetCursorPosX(rowStart);
            }
            if (restoring)
            {
                // ImGui applies the scroll target on the next child frame.
                // Anchor by actual rendered row coordinates (variable heights).
                if (anchorFound) ImGui.SetScrollY(MathF.Max(0f, anchorScroll));
                else if (page.EndId == null) ImGui.SetScrollHereY(1f);
                else ImGui.SetScrollY(0f);
                page.AnchorId = null;
                page.Settling = true;
            }
            else if (changeOlder || changeNewer)
            {
                // Half-page overlap keeps the boundary row inside both pages.
                // Move only after drawing the old page and record its offset.
                int nextEnd = changeOlder
                    ? Math.Max(first + PageSize, end - PageStep)
                    : Math.Min(count, end + PageStep);
                int anchorIndex = changeOlder ? start : end - 1;
                page.AnchorId = messages[anchorIndex].Id;
                page.AnchorOffset = (changeOlder ? firstRowY : lastRowY) - scroll;
                page.EndId = nextEnd < count ? messages[nextEnd - 1].Id : null;
                page.EndHint = nextEnd - 1;
            }
            else
            {
                if (follow && page.EndId == null && !page.Settling) ImGui.SetScrollHereY(1f);
                page.Settling = false;
            }
            page.Initialized = true;
            page.LastScroll = scroll;
            page.LastMax = maxScroll;
        }
        catch (ApplicationException) { /* Timed-out message read lock. */ }
        catch (Exception ex) { Plugin.Log.Warning(ex, "Error drawing main Messenger layout"); }
        handler.Draw();
    }

    // Keep diagnostics bounded and exclude message text, names and raw IDs.
    private static readonly HashSet<Guid> alignmentDiagnostics = new();

    private static string BareSenderName(string value)
    {
        // Native party slots, brackets, cross-world glyphs and formatting marks
        // can be represented as text instead of separate IconPayloads.
        static bool Decoration(char c) => char.IsWhiteSpace(c) || char.IsPunctuation(c) ||
            char.IsSymbol(c) || char.IsDigit(c) || char.IsControl(c) ||
            char.GetUnicodeCategory(c) is UnicodeCategory.PrivateUse or UnicodeCategory.Format;
        int start = 0, end = value.Length;
        while (start < end && Decoration(value[start])) start++;
        while (end > start && Decoration(value[end - 1])) end--;
        return value[start..end];
    }

    internal static IReadOnlyList<Chunk> DisplaySender(Plugin plugin, Message message, bool? outgoing = null)
    {
        var config = Plugin.Config;
        // Both directions of Tell display the other person's identity, not ours.
        bool groupSender = message.Code.Type is not (ChatType.TellIncoming or ChatType.TellOutgoing) &&
            (message.Code.IsPlayerMessage() || message.Code.Type == ChatType.PvpTeam || message.ExtraChatChannel != Guid.Empty);
        if (groupSender && (outgoing ?? IsOutgoing(plugin, message)))
        {
            if (Plugin.ObjectTable.LocalPlayer is { } self)
                return message.DisplayOwnSender(config.BeaconOwnWorld, self.Name.TextValue, self.HomeWorld.RowId);
            return message.DisplaySender(config.BeaconOwnWorld);
        }
        return message.DisplaySender(config.BeaconConversationWorlds);
    }

    private static bool IsOutgoing(Plugin plugin, Message message)
    {
        if (message.Code.Type == ChatType.TellOutgoing) return true;
        if (message.Code.Type == ChatType.TellIncoming) return false;
        if (message.Code.Source == XivChatRelationKind.LocalPlayer) return true;

        if (Plugin.ObjectTable.LocalPlayer is not { } self)
            return message.Receiver != 0 && message.ContentId == message.Receiver;
        var receiver = plugin.MessageManager.CurrentContentId;
        if (receiver != 0 && message.Receiver != 0 && message.Receiver != receiver) return false;
        var selfName = self.Name.TextValue;
        var linked = message.SenderSource.Payloads.OfType<PlayerPayload>().FirstOrDefault()
            ?? message.Sender.Where(c => c.Source == ChunkSource.Sender)
                .Select(c => c.Link).OfType<PlayerPayload>().FirstOrDefault();
        bool linkedName = linked != null && string.Equals(BareSenderName(linked.PlayerName), selfName,
            StringComparison.OrdinalIgnoreCase);
        bool knownWorld = linked != null && linked.World.RowId != 0 &&
            Sheets.WorldSheet.TryGetRow(linked.World.RowId, out var world) && world.IsPublic;
        // A valid linked identity wins over potentially stale resolver metadata.
        if (knownWorld && linkedName && linked!.World.RowId == self.HomeWorld.RowId) return true;
        if (knownWorld && message.Code.Type is not (ChatType.Party or ChatType.CrossParty)) return false;

        var rawName = BareSenderName(message.SenderSource.TextValue);
        var chunkName = BareSenderName(string.Concat(message.Sender.OfType<TextChunk>()
            .Where(c => c.Source == ChunkSource.Sender).Select(c => c.Content)));
        bool rawMatch = string.Equals(rawName, selfName, StringComparison.OrdinalIgnoreCase);
        bool chunkMatch = string.Equals(chunkName, selfName, StringComparison.OrdinalIgnoreCase);
        bool idMatch = receiver != 0 && message.ContentId == receiver;
        // Unlinked same-world sender names may include a party slot or brackets.
        bool outgoing = knownWorld ? false : linked != null ? linkedName : rawMatch || chunkMatch || idMatch;
        if (message.Code.Type is ChatType.Party or ChatType.CrossParty &&
            DateTimeOffset.UtcNow - message.Date < TimeSpan.FromMinutes(2) &&
            alignmentDiagnostics.Count < 24 && alignmentDiagnostics.Add(message.Id))
        {
            Plugin.Log.Debug($"Messenger party alignment: source={message.Code.Source}, linked={linked != null}, linkedNameMatch={linkedName}, knownWorld={knownWorld}, worldMatch={linked?.World.RowId == self.HomeWorld.RowId}, rawMatch={rawMatch}, chunkMatch={chunkMatch}, idMatch={idMatch}, outgoing={outgoing}");
        }
        return outgoing;
    }

    // Value types: no interpolated identity strings or per-frame dictionaries.
    private readonly record struct SenderIdentity(byte Kind, uint World, ulong Id, string? Name)
    {
        public bool Matches(SenderIdentity other) => Kind != 0 && Kind == other.Kind &&
            World == other.World && Id == other.Id &&
            string.Equals(Name, other.Name, StringComparison.OrdinalIgnoreCase);
    }

    private readonly record struct SenderRun(SenderIdentity Identity, (ChatType Type, Guid Extra) Channel,
        DateTimeOffset LastMessage, DateTimeOffset HeaderAt);

    private static SenderIdentity GroupIdentity(Message message, bool outgoing)
    {
        // Outgoing non-Tells are already identified as the local player.
        if (outgoing && message.Code.Type != ChatType.TellOutgoing)
            return new SenderIdentity(1, 0, message.Receiver, null);
        PlayerPayload? linked = null;
        foreach (var payload in message.SenderSource.Payloads)
            if (payload is PlayerPayload player) { linked = player; break; }
        if (linked == null)
            foreach (var chunk in message.Sender)
                if (chunk.Source == ChunkSource.Sender && chunk.Link is PlayerPayload player)
                { linked = player; break; }
        if (linked != null && !string.IsNullOrWhiteSpace(linked.PlayerName) && linked.World.RowId != 0)
            return new SenderIdentity(2, linked.World.RowId, 0, linked.PlayerName);
        // Unknown senders must not be merged just because their names match.
        if (message.ContentId != 0 && message.Code.Type != ChatType.TellOutgoing)
        {
            var raw = BareSenderName(message.SenderSource.TextValue);
            if (raw.Length > 0) return new SenderIdentity(3, 0, message.ContentId, raw);
        }
        return default;
    }

    private static void DrawBubble(Plugin plugin, Tab tab, Message message, ChunkHandler chunks,
        PayloadHandler handler, bool outgoing, bool compact, bool showChannel, string? inlineTime, bool showSender,
        bool namesAbove, bool hybrid)
    {
        float avail = ImGui.GetContentRegionAvail().X;
        if (avail < 12f) return;
        float padX = MathF.Min(compact ? 7f : 10f, avail * .12f), padY = compact ? 2f : 5f;
        float Measure(IReadOnlyList<Chunk> parts)
        {
            if (!plugin.Performance.MeasurementCacheEnabled)
                return parts.Sum(part =>
                    part is IconChunk icon ? (IconUtil.GfdFileView.TryGetEntry((uint)icon.Icon, out var iconEntry)
                        ? iconEntry.Width * (ImGui.GetFontSize() / iconEntry.Height) : 0f) :
                    part is TextChunk t && t.Link is EmotePayload emote && BeaconEmoji.CanRender(t, emote.Code)
                        ? ImGui.CalcTextSize("W").X * 1.5f
                        : ImGui.CalcTextSize(part.StringValue()).X);
            // Preserve the original accumulation order and measurement rules.
            double total = 0;
            for (int i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                float width = part is IconChunk icon
                    ? (IconUtil.GfdFileView.TryGetEntry((uint)icon.Icon, out var iconEntry)
                        ? iconEntry.Width * (ImGui.GetFontSize() / iconEntry.Height) : 0f)
                    : part is TextChunk t && t.Link is EmotePayload emote && BeaconEmoji.CanRender(t, emote.Code)
                        ? ImGui.CalcTextSize("W").X * 1.5f
                        : part is TextChunk text && text.Link == null
                            ? plugin.Performance.MeasurePlain(text, plugin.FontManager.FontRevision)
                            : ImGui.CalcTextSize(part.StringValue()).X;
                total += width;
            }
            return (float)total;
        }
        float bodyWidth = Measure(message.Content);
        var label = showChannel || !plugin.Performance.MeasurementCacheEnabled ? message.Code.Type.Name() : "";
        var sender = showSender ? DisplaySender(plugin, message, outgoing) : Array.Empty<Chunk>();
        var itemSpacing = ImGui.GetStyle().ItemSpacing;
        float MeasureHeader()
        {
            if (sender.Count == 0) return 0f;
            float headerWidth = Measure(sender);
            float TagWidth(string? value) => string.IsNullOrWhiteSpace(value) ? 0f :
                ImGui.CalcTextSize(value.Trim()).X + itemSpacing.X;
            int flags = plugin.Social.Flags(message);
            var cfg = Plugin.Config;
            if (!PlayerUtil.ScreenshotMode)
            {
                if (cfg.BeaconFriends && (flags & 8) != 0) headerWidth += TagWidth(cfg.BeaconFriendSymbol);
                if (cfg.BeaconSync)
                {
                    if ((flags & 1) != 0) headerWidth += TagWidth(cfg.BeaconLightlessSymbol);
                    if ((flags & 2) != 0) headerWidth += TagWidth(cfg.BeaconPlayerSyncSymbol);
                    if ((flags & 4) != 0) headerWidth += TagWidth(cfg.BeaconSnowcloakSymbol);
                }
                if (cfg.BeaconMentions && plugin.Social.IsMention(message)) headerWidth += TagWidth("@ ");
            }
            return headerWidth;
        }
        float headerWidth = 0f;
        // The sender header occupies its own row, independently of the
        // message width. Anchor it to the pane edge and use the rich renderer
        // so player links, world icons and social tags remain interactive.
        if (namesAbove && sender.Count > 0)
        {
            using var headerFont = plugin.FontManager.PushSenderHeaderFont();
            float measuredHeaderWidth = MeasureHeader();
            // Align the outer edges, rather than adding the bubble's text
            // padding to the independent sender row. Short names are drawn
            // without wrapping; very narrow panes still wrap safely.
            float headerMax = MathF.Max(1f, avail);
            float fontSize = ImGui.GetFontSize();
            bool anonymous = PlayerUtil.ScreenshotMode;
            bool singleLine = measuredHeaderWidth + 4f <= headerMax;
            float actualWidth = MathF.Ceiling(measuredHeaderWidth);
            if (outgoing && headerWidths.TryGetValue(message.Id, out var cached) &&
                cached.Estimate == measuredHeaderWidth && cached.FontSize == fontSize &&
                cached.Anonymous == anonymous)
            {
                actualWidth = cached.Width;
                singleLine &= actualWidth <= headerMax;
            }
            float headerOffset = outgoing && singleLine ? MathF.Max(0f, avail - actualWidth) : 0f;
            var headerStart = ImGui.GetCursorScreenPos();
            float headerRowX = ImGui.GetCursorPosX();
            using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(itemSpacing.X, compact ? 1f : 2f)))
            {
                // ImGui.Indent(0) means the default indent, not zero.
                if (headerOffset > 0f) ImGui.Indent(headerOffset);
                try
                {
                    ImGui.SetCursorScreenPos(headerStart + new Vector2(headerOffset, 0f));
                    ImGui.BeginGroup();
                    try
                    {
                        float headerRight = headerStart.X + avail;
                        plugin.Social.DrawTags(message, handler, chunks, headerMax);
                        chunks.DrawChunks(sender, !singleLine, handler, headerMax, headerRight);
                    }
                    finally { ImGui.EndGroup(); }
                    if (outgoing && singleLine)
                    {
                        float measured = ImGui.GetItemRectSize().X;
                        if (float.IsFinite(measured) && measured > 0f)
                        {
                            if (headerWidths.Count >= 1024) headerWidths.Clear();
                            headerWidths[message.Id] = (measuredHeaderWidth, fontSize, anonymous, measured);
                        }
                    }
                }
                finally { if (headerOffset > 0f) ImGui.Unindent(headerOffset); }
            }
            ImGui.SetCursorPosX(headerRowX);
            sender = Array.Empty<Chunk>();
        }
        else if (sender.Count > 0)
        {
            // Measure inline names using the same cached font used to render
            // them. Leave body measurement and wrapping at the normal size.
            using var headerFont = hybrid ? plugin.FontManager.PushSenderHeaderFont() : null;
            headerWidth = MeasureHeader();
        }
        float labelWidth = showChannel ? ImGui.CalcTextSize(label).X + 4f : 0f;
        float timeWidth = inlineTime != null ? ImGui.CalcTextSize(inlineTime).X + 4f : 0f;
        float maxWidth = MathF.Min(avail, MathF.Max(48f, avail * (compact ? .97f : .84f)));
        float minWidth = MathF.Min(maxWidth, compact ? 24f : 48f);
        // Restore the proven compact width allowance. A two-pixel margin
        // caused the native word wrapper to split even very short messages.
        float desired = compact ? bodyWidth + headerWidth + labelWidth + timeWidth + 18f
            : MathF.Max(bodyWidth, MathF.Max(headerWidth, labelWidth)) + 10f;
        float width = Math.Clamp(desired + padX * 2, minWidth, maxWidth);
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
                    // Inline when there is room; the existing rich chunk renderer wraps to the bubble edge.
                    void ContinueInline(float nextWidth)
                    {
                        if (!compact) return;
                        // A short reply (e.g. LOL) needs only its real width, not two full font heights.
                        float needed = Math.Clamp(nextWidth, 1f, ImGui.GetFontSize() * 2f);
                        if (right - ImGui.GetItemRectMax().X >= needed + 5f)
                            ImGui.SameLine(0f, 4f);
                    }
                    if (inlineTime != null)
                    {
                        ImGui.TextDisabled(inlineTime);
                        ContinueInline(showChannel ? labelWidth : headerWidth > 0 ? headerWidth : bodyWidth);
                    }
                    if (showChannel)
                    {
                        // Wrap the channel label as well, instead of overflowing in tiny chat windows.
                        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + MathF.Max(1f, right - ImGui.GetCursorScreenPos().X));
                        try { ImGui.TextDisabled(label); }
                        finally { ImGui.PopTextWrapPos(); }
                        ContinueInline(headerWidth > 0 ? headerWidth : bodyWidth);
                    }
                    if (sender.Count > 0)
                    {
                        ImGui.BeginGroup();
                        try
                        {
                            using var headerFont = hybrid ? plugin.FontManager.PushSenderHeaderFont() : null;
                            plugin.Social.DrawTags(message, handler, chunks, inner);
                            // Only wrap names that cannot fit in the remaining
                            // line; preserve rich links and normal word wrapping.
                            bool wrapSender = !hybrid || headerWidth + 4f > right - ImGui.GetCursorScreenPos().X;
                            chunks.DrawChunks(sender, wrapSender, handler, inner, right);
                        }
                        finally { ImGui.EndGroup(); }
                        ContinueInline(bodyWidth);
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
            var end = new Vector2(top.X + width, bottom);
            draw.AddRectFilled(top, end,
                ColourUtil.Vector4ToAbgr(BubbleColor(Plugin.Config, outgoing, BubbleHovered(top, end))), rounding);
        }
        finally { draw.ChannelsMerge(); }
        if (tab.DisplayTimestamp && message.Content.All(c => c.Link == null) &&
            (sender.Count == 0 || sender.All(c => c.Link == null)) && ImGui.IsWindowHovered() &&
            ImGui.IsMouseHoveringRect(top, new Vector2(top.X + width, bottom)))
            ImGuiUtil.Tooltip(message.Date.ToLocalTime().ToString("F"));
        ImGui.SetCursorScreenPos(new Vector2(row.X, bottom + (compact ? 2f : 4f)));
        // Register the row's end without adding another normal item-spacing gap.
        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero))
            ImGui.Dummy(new Vector2(1f, 1f));
    }
}
