using System.Numerics;
using System.Collections.Concurrent;
using ChatTwo.Code;
using ChatTwo.Ui.Handler;
using ChatTwo.Util;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Chat;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Enums;
using FFXIVClientStructs.FFXIV.Client.UI.Info;

namespace ChatTwo;

// Read-only social metadata. No account identifiers, remote searches or persisted sync state.
internal sealed class BeaconSocial
{
    private readonly record struct Identity(string Name, uint World);
    private sealed record Snapshot(Dictionary<Identity, int> Flags, Identity Self);
    private static readonly Snapshot Empty = new(new(), default);
    private volatile Snapshot snapshot = Empty;
    private readonly DirectSync sync = new();
    private readonly ConcurrentQueue<(Identity Person, ChatType Type, string Text)> alerts = new();
    private long nextRead, lastSound;
    public string Status => sync.Status;
    private readonly BeaconAudio audio = new();
    public string SoundStatus => audio.Status;
    public void StopSound() => audio.Stop();
    public void Dispose() { audio.Dispose(); while (alerts.TryDequeue(out _)) { } }
    private static Identity? Sender(SeString s)
    {
        var p = s.Payloads.OfType<PlayerPayload>().FirstOrDefault();
        return p is not null && p.World.RowId != 0 ? new(p.PlayerName, p.World.RowId) : null;
    }
    private static bool SocialType(ChatType t) => new ChatCode((XivChatType)t, (XivChatRelationKind)0, (XivChatRelationKind)0).IsPlayerMessage() || t is ChatType.StandardEmote or ChatType.CustomEmote;
    private static bool PartyType(ChatType t) => t is ChatType.Party or ChatType.CrossParty;
    private static BeaconChannelSound? ChannelSetting(Configuration c, ChatType type) =>
        BeaconChannelSound.Supports(type) && c.BeaconChannelSounds != null &&
        c.BeaconChannelSounds.TryGetValue(type, out var setting) ? setting : null;
    public void Enqueue(IChatMessage message)
    {
        try
        {
            var c = Plugin.Config;
            var type = (ChatType)message.LogKind;
            if (c.BeaconQuiet || type == ChatType.TellOutgoing ||
                message.SourceKind == XivChatRelationKind.LocalPlayer || alerts.Count >= 64) return;
            var channel = ChannelSetting(c, type);
            bool channelEnabled = channel != null ? channel.Enabled : PartyType(type) && c.BeaconPartySound;
            bool generalEnabled = (SocialType(type) || type is ChatType.Alliance or ChatType.PvpTeam) &&
                (c.BeaconTellSound || c.BeaconMentionSound || c.BeaconFriendSound);
            if (!channelEnabled && !generalEnabled) return;
            if (Sender(message.Sender) is { } id) alerts.Enqueue((id, type, message.Message.TextValue));
        }
        catch (Exception) { /* Never interrupt the original chat pipeline. */ }
    }
    public unsafe void Update()
    {
        try
        {
            audio.Tick();
            var c = Plugin.Config;
            var local = Plugin.ObjectTable.LocalPlayer;
            if (!Plugin.ClientState.IsLoggedIn || Plugin.ClientState.IsPvP || local is null)
            {
                audio.Dispose(); snapshot = Empty; sync.Clear(); nextRead = 0;
                while (alerts.TryDequeue(out _)) { }
                return;
            }
            long now = Environment.TickCount64;
            var self = new Identity(local.Name.TextValue, local.HomeWorld.RowId);
            if (snapshot.Self != self) { snapshot = Empty; nextRead = 0; sync.Clear(); while (alerts.TryDequeue(out _)) { } }
            if (now >= nextRead)
            {
                nextRead = now + 1500;
                var flags = new Dictionary<Identity, int>();
                // Keep the friend palette available even when hearts and alerts are disabled.
                {
                    var proxy = InfoProxyFriendList.Instance();
                    if (proxy != null && proxy->EntryCount <= 200 && (proxy->EntryCount == 0 || proxy->CharData != null))
                        foreach (var f in proxy->CharDataSpan)
                            if (!f.WaitingForFriendListApproval && f.HomeWorld != 0 && !string.IsNullOrWhiteSpace(f.NameString))
                                flags[new(f.NameString, f.HomeWorld)] = 8;
                }
                if (c.BeaconSync) sync.Refresh(Plugin.Interface, Plugin.ObjectTable, 7, now, Plugin.ClientState.TerritoryType, Plugin.ClientState.MapId, Plugin.ClientState.Instance, (ulong)local.GameObjectId);
                else sync.Clear();
                foreach (var o in Plugin.ObjectTable.PlayerObjects)
                {
                    if (o is not IPlayerCharacter p || p.GameObjectId == local.GameObjectId || !p.IsValid() || !p.IsTargetable || p.HomeWorld.RowId == 0) continue;
                    var id = new Identity(p.Name.TextValue, p.HomeWorld.RowId);
                    int bits = (p.StatusFlags & StatusFlags.Friend) != 0 ? 8 : 0;
                    if (c.BeaconSync) bits |= sync.Lookup(p);
                    if (bits != 0) flags[id] = flags.GetValueOrDefault(id) | bits;
                }
                snapshot = new(flags, self);
            }
            while (alerts.TryDequeue(out var a))
            {
                if (c.BeaconQuiet || a.Person == self) continue;
                if (a.Type == ChatType.TellIncoming && c.BeaconTellSound)
                {
                    BeaconSoundChoice? choice = null;
                    c.BeaconConversationSounds?.TryGetValue(BeaconSoundChoice.ConversationKey(a.Person.Name, a.Person.World), out choice);
                    Play(c, 0, choice: choice);
                }
                else if (c.BeaconMentionSound && Mention(a.Text, c, self.Name)) Play(c, 1);
                else
                {
                    var channel = ChannelSetting(c, a.Type);
                    if (channel is { Enabled: true, Choice: not null }) Play(c, 3, choice: channel.Choice);
                    else if (channel == null && c.BeaconPartySound && PartyType(a.Type)) Play(c, 3);
                    else if (c.BeaconFriendSound && (snapshot.Flags.GetValueOrDefault(a.Person) & 8) != 0) Play(c, 2);
                }
            }
        }
        catch (Exception) { snapshot = Empty; sync.Clear(); while (alerts.TryDequeue(out _)) { } }
    }
    // Immutable snapshot keyed by the exact setting; callers may run on different
    // threads. A single published tuple avoids mismatched keyword/value pairs.
    private sealed record KeywordSnapshot(string Source, string[] Words);
    private static volatile KeywordSnapshot keywordSnapshot = new("", []);
    private static bool Mention(string text, Configuration c, string? self)
    {
        if (!string.IsNullOrWhiteSpace(self) && text.Contains(self, StringComparison.OrdinalIgnoreCase)) return true;
        string source = c.BeaconKeywords ?? "";
        var keywords = keywordSnapshot;
        if (!string.Equals(keywords.Source, source, StringComparison.Ordinal))
        {
            keywords = new KeywordSnapshot(source, source.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
            keywordSnapshot = keywords;
        }
        foreach (var word in keywords.Words)
            if (text.Contains(word, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
    internal (string Name, uint World)[] FriendNames() => snapshot.Flags
        .Where(kv => (kv.Value & 8) != 0)
        .Select(kv => (kv.Key.Name, kv.Key.World)).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToArray();

    internal Vector4? NameColor(string name, uint world)
    {
        if (PlayerUtil.ScreenshotMode) return null;
        var c = Plugin.Config;
        if (world != 0 && c.BeaconPersonalNameColors != null &&
            c.BeaconPersonalNameColors.TryGetValue(BeaconSoundChoice.ConversationKey(name, world), out var personal))
            return personal with { W = 1f };
        if (world != 0 && c.BeaconCustomFriendNameColor &&
            (snapshot.Flags.GetValueOrDefault(new Identity(name, world)) & 8) != 0)
            return c.BeaconFriendNameColor with { W = 1f };
        return c.BeaconCustomNameColor ? c.BeaconNameColor with { W = 1f } : null;
    }

    internal Vector4? ChatTextColor(TextChunk text)
    {
        if (text.Message is not { } message || !SocialType(message.Code.Type) &&
            message.Code.Type != ChatType.PvpTeam && message.ExtraChatChannel == Guid.Empty)
            return null;
        if (text.Source == ChunkSource.Sender)
        {
            if (text.Link is PlayerPayload player) return NameColor(player.PlayerName, player.World.RowId);
            if (text.Link == null && text.Foreground == null && !PlayerUtil.ScreenshotMode && Plugin.Config.BeaconCustomNameColor)
                return Plugin.Config.BeaconNameColor with { W = 1f };
        }
        // Only override ordinary body text. Explicit payload colors, links and icons remain intact.
        if (text.Source == ChunkSource.Content && text.Link == null && text.Foreground == null &&
            text.Color == null && Plugin.Config.BeaconSeparateMessageColor)
            return Plugin.Config.BeaconMessageTextColor with { W = 1f };
        return null;
    }

    public int Flags(Message m) => Sender(m.SenderSource) is { } id && id != snapshot.Self ? snapshot.Flags.GetValueOrDefault(id) : 0;
    public bool IsMention(Message m) => SocialType(m.Code.Type) && m.Code.Type != ChatType.TellOutgoing && m.Code.Source != XivChatRelationKind.LocalPlayer && Sender(m.SenderSource) is { } id && id != snapshot.Self && Mention(m.ContentSource.TextValue, Plugin.Config, snapshot.Self.Name);
    public bool HighlightMention(Message m) => !PlayerUtil.ScreenshotMode && Plugin.Config.BeaconMentions && Plugin.Config.BeaconMentionHighlight && IsMention(m);
    public static Vector4 MentionTint(Configuration c) => c.BeaconMentionColor with { W = float.IsFinite(c.BeaconMentionHighlightOpacity) ? Math.Clamp(c.BeaconMentionHighlightOpacity, 0f, .4f) : .14f };
    public static void DrawMentionAccent(ImDrawListPtr draw, Vector2 min, Vector2 max, Configuration c)
    {
        if (!c.BeaconMentionAccentBar || max.Y <= min.Y || max.X <= min.X) return;
        draw.AddRectFilled(min, new Vector2(MathF.Min(min.X + 2f, max.X), max.Y), ColourUtil.Vector4ToAbgr(c.BeaconMentionColor), 1f);
    }
    public void DrawTags(Message m, PayloadHandler handler, ChunkHandler chunks, float width)
    {
        if (PlayerUtil.ScreenshotMode || !SocialType(m.Code.Type)) return;
        var c = Plugin.Config;
        int flags = Flags(m);
        void Tag(string? text, Vector4 color) { if (string.IsNullOrWhiteSpace(text)) return; ImGui.TextColored(color, text.Trim()); ImGui.SameLine(); }
        if (c.BeaconFriends && (flags & 8) != 0) Tag(c.BeaconFriendSymbol, c.BeaconFriendColor);
        if (c.BeaconSync)
        {
            if ((flags & 1) != 0) Tag(c.BeaconLightlessSymbol, c.BeaconLightlessColor);
            if ((flags & 2) != 0) Tag(c.BeaconPlayerSyncSymbol, c.BeaconPlayerSyncColor);
            if ((flags & 4) != 0) Tag(c.BeaconSnowcloakSymbol, c.BeaconSnowcloakColor);
        }
        if (c.BeaconMentions && IsMention(m))
        {
            var pos = ImGui.GetCursorScreenPos();
            var size = ImGui.CalcTextSize("@");
            ImGui.GetWindowDrawList().AddRectFilled(pos, pos + size, ColourUtil.Vector4ToAbgr(c.BeaconMentionColor with { W = .22f }), 2f);
            Tag("@", c.BeaconMentionColor);
        }
    }
    public void Play(Configuration c, int kind, bool test = false, BeaconSoundChoice? choice = null)
    {
        choice ??= c.SoundFor(kind);
        long now = Environment.TickCount64;
        if (!test && (c.BeaconQuiet || choice.Source == 3 || now-lastSound < 2500)) return;
        if (!test) lastSound = now;
        audio.Play(choice, kind);
    }
    // One-time migration of recognizable stock group tabs only.
    // Do not alter explicitly assigned channels or mixed/custom filters.
    internal static void MigrateGroupInputDefaults(Configuration c)
    {
        foreach (var tab in c.Tabs)
        {
            if (tab.Channel != null || tab.BeaconConversation || tab.InputDisabled ||
                tab.TellTarget.IsSet() || tab.ExtraChatAll || tab.ExtraChatChannels.Count != 0) continue;
            var channels = tab.SelectedChannels;
            InputChannel? channel = null;
            if (string.Equals(tab.Name, "Party", StringComparison.OrdinalIgnoreCase) &&
                (channels.ContainsKey(ChatType.Party) || channels.ContainsKey(ChatType.CrossParty)) &&
                channels.Keys.All(t => t is ChatType.Party or ChatType.CrossParty or ChatType.Alliance))
                channel = InputChannel.Party;
            else if (string.Equals(tab.Name, "FC", StringComparison.OrdinalIgnoreCase) &&
                channels.ContainsKey(ChatType.FreeCompany) &&
                channels.Keys.All(t => t is ChatType.FreeCompany or ChatType.FreeCompanyAnnouncement or ChatType.FreeCompanyLoginLogout))
                channel = InputChannel.FreeCompany;
            if (channel is not { } fixedChannel) continue;
            tab.Channel = fixedChannel;
            tab.CurrentChannel.SetChannel(fixedChannel);
            tab.CurrentChannel.ResetTempChannel();
        }
    }

    public static void CreateDefaultTabs(Configuration c)
    {
        var all = TabsUtil.VanillaGeneral; all.Name = "All"; c.Tabs.Add(all);
        Tab Make(string name, IEnumerable<ChatType> types) => new() { Name = name, SelectedChannels = types.Distinct().ToDictionary(t => t, _ => (ChatSourceExt.All, ChatSourceExt.All)) };
        c.Tabs.Add(Make("Social", [ChatType.Say, ChatType.Yell, ChatType.Shout, ChatType.StandardEmote, ChatType.CustomEmote]));
        c.Tabs.Add(Make("Tells", [ChatType.TellIncoming, ChatType.TellOutgoing]));
        var party = Make("Party", [ChatType.Party, ChatType.CrossParty, ChatType.Alliance]);
        party.Channel = InputChannel.Party;
        c.Tabs.Add(party);
        var fc = Make("FC", [ChatType.FreeCompany, ChatType.FreeCompanyAnnouncement, ChatType.FreeCompanyLoginLogout]);
        fc.Channel = InputChannel.FreeCompany;
        c.Tabs.Add(fc);
        c.Tabs.Add(Make("Linkshells", Enum.GetValues<ChatType>().Where(t => t.ToString().StartsWith("Linkshell") || t.ToString().StartsWith("CrossLinkshell"))));
        c.Tabs.Add(Make("System", [ChatType.System, ChatType.Echo, ChatType.Error, ChatType.Notice, ChatType.NpcDialogue]));
    }
}
