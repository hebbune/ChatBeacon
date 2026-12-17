using System.Text;
using ChatTwo.Code;
using ChatTwo.Util;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using System.Text.RegularExpressions;
using ChatTwo.GameFunctions.Types;
using Dalamud.Game.Text;
using Dalamud.Utility;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace ChatTwo;

public partial class Message
{
    public Guid Id { get; } = Guid.NewGuid();
    public ulong Receiver { get; }
    public ulong ContentId { get; set; }
    public ulong AccountId { get; set; } // 0 if not set

    public DateTimeOffset Date { get; }
    public ChatCode Code { get; }
    public List<Chunk> Sender { get; }

    // A view-only, lazily cached alternative. Never change Sender, SenderSource,
    // player payloads or persisted messages when the world visibility option changes.
    private IReadOnlyList<Chunk>? senderWithoutWorlds;
    private IReadOnlyList<Chunk>? senderWithWorlds;

    internal IReadOnlyList<Chunk> DisplaySender(bool showWorlds)
    {
        if (showWorlds) return senderWithWorlds ??= BuildSenderWithLinkedWorld();
        return senderWithoutWorlds ??= BuildSenderWithoutWorlds();
    }

    private IReadOnlyList<Chunk> BuildSenderWithLinkedWorld()
    {
        // The native client can omit a same-world sender suffix even when
        // the original player payload contains a valid home world.
        if (Sender.Any(c => c is IconChunk icon && icon.Icon == BitmapFontIcon.CrossWorld))
            return Sender;
        if (!Code.IsPlayerMessage() && Code.Type != ChatType.PvpTeam && ExtraChatChannel == Guid.Empty)
            return Sender;
        var player = SenderSource.Payloads.OfType<PlayerPayload>().FirstOrDefault()
            ?? Sender.Where(c => c.Source == ChunkSource.Sender).Select(c => c.Link)
                .OfType<PlayerPayload>().FirstOrDefault();
        if (player == null || string.IsNullOrWhiteSpace(player.PlayerName) || player.World.RowId == 0)
            return Sender;
        return BuildSenderWithOwnWorld(player.PlayerName, player.World.RowId);
    }

    private (string Name, uint World)? ownWorldKey;
    private IReadOnlyList<Chunk>? senderWithOwnWorld;

    internal IReadOnlyList<Chunk> DisplayOwnSender(bool showWorld, string name, uint worldId)
    {
        if (!showWorld) return DisplaySender(false);
        if (worldId == 0 || string.IsNullOrWhiteSpace(name)) return Sender;
        var key = (name, worldId);
        if (ownWorldKey == key && senderWithOwnWorld != null) return senderWithOwnWorld;
        ownWorldKey = key;
        return senderWithOwnWorld = BuildSenderWithOwnWorld(name, worldId);
    }

    private IReadOnlyList<Chunk> BuildSenderWithOwnWorld(string name, uint worldId)
    {
        // Add a known home world to a display-only sender view, without
        // touching the original identity, formatting, or saved chat history.
        if (Sender.Any(c => c is IconChunk icon && icon.Icon == BitmapFontIcon.CrossWorld) ||
            !Sheets.WorldSheet.TryGetRow(worldId, out var world) || !world.IsPublic)
            return Sender;
        var worldName = world.Name.ToString();
        if (string.IsNullOrWhiteSpace(worldName)) return Sender;
        for (int i = 0; i < Sender.Count; i++)
        {
            if (Sender[i] is not TextChunk text || text.Source != ChunkSource.Sender) continue;
            var value = text.Content ?? "";
            int index = value.IndexOf(name, StringComparison.OrdinalIgnoreCase);
            if (index < 0) continue;
            int end = index + name.Length;
            if ((index > 0 && char.IsLetter(value[index - 1])) ||
                (end < value.Length && char.IsLetter(value[end]))) continue;
            if (value[end..].Contains(worldName, StringComparison.OrdinalIgnoreCase)) return Sender;
            var result = new List<Chunk>(Sender.Count + 3);
            result.AddRange(Sender.Take(i));
            TextChunk Copy(string part)
            {
                var copy = text.NewWithStyle(text, part);
                copy.Message = this;
                return copy;
            }
            result.Add(Copy(value[..end]));
            result.Add(new IconChunk(ChunkSource.Sender, text.Link, BitmapFontIcon.CrossWorld) { Message = this });
            result.Add(Copy(worldName));
            if (end < value.Length) result.Add(Copy(value[end..]));
            result.AddRange(Sender.Skip(i + 1));
            return result;
        }
        return Sender;
    }

    private IReadOnlyList<Chunk> BuildSenderWithoutWorlds()
    {
        if (!Sender.Any(c => c is IconChunk icon && icon.Icon == BitmapFontIcon.CrossWorld))
            return Sender;
        var result = new List<Chunk>(Sender.Count);
        PlayerPayload? player = SenderSource.Payloads.OfType<PlayerPayload>().FirstOrDefault();
        for (int i = 0; i < Sender.Count; i++)
        {
            var chunk = Sender[i];
            if (chunk.Link is PlayerPayload linked) player = linked;
            if (chunk is IconChunk icon && icon.Icon == BitmapFontIcon.CrossWorld &&
                chunk.Source == ChunkSource.Sender && player != null &&
                Sheets.WorldSheet.TryGetRow(player.World.RowId, out var world) &&
                i + 1 < Sender.Count && Sender[i + 1] is TextChunk text &&
                text.Source == ChunkSource.Sender)
            {
                string name = world.Name.ToString();
                string value = (text.Content ?? "").TrimStart();
                // Remove only a verified world suffix, never arbitrary sender text.
                if (name.Length > 0 && value.StartsWith(name, StringComparison.OrdinalIgnoreCase) &&
                    (value.Length == name.Length || !char.IsLetterOrDigit(value[name.Length])))
                {
                    string remainder = value[name.Length..];
                    if (!string.IsNullOrWhiteSpace(remainder))
                    {
                        var display = text.NewWithStyle(text, remainder);
                        display.Message = this;
                        result.Add(display);
                    }
                    i++;
                    continue;
                }
            }
            result.Add(chunk);
        }
        return result.Count == Sender.Count ? Sender : result;
    }
    public List<Chunk> Content { get; private set; }

    public SeString SenderSource { get; }
    public SeString ContentSource { get; }

    public int SortCodeV2 { get; }
    public Guid ExtraChatChannel { get; }

    // Not stored in the database:
    public int Hash { get; }
    public Dictionary<Guid, float?> Height { get; } = new();
    public Dictionary<Guid, bool> IsVisible { get; } = new();

    public Message(ulong receiver, ulong contentId, ulong accountId, ChatCode code, List<Chunk> sender, List<Chunk> content, SeString senderSource, SeString contentSource, DateTimeOffset? receivedAt = null)
    {
        var extraChatChannel = ExtractExtraChatChannel(contentSource);
        Receiver = receiver;
        ContentId = contentId;
        AccountId = accountId;
        Date = receivedAt ?? DateTimeOffset.UtcNow;
        Code = code;
        Sender = sender;
        Content = CheckMessageContent(content, extraChatChannel);
        SenderSource = senderSource;
        ContentSource = contentSource;
        SortCodeV2 = Code.ToSortCodeV2();
        ExtraChatChannel = extraChatChannel;
        Hash = GenerateHash();

        foreach (var chunk in sender.Concat(content))
            chunk.Message = this;
    }

    public Message(Guid id, ulong receiver, ulong contentId, DateTimeOffset date, ChatCode code, List<Chunk> sender, List<Chunk> content, SeString senderSource, SeString contentSource, Guid extraChatChannel)
    {
        Id = id;
        Receiver = receiver;
        ContentId = contentId;
        Date = date;
        Code = code;
        Sender = sender;
        // Don't call ReplaceContentURLs here since we're loading the message
        // from the database, and it should already have parsed URL data.
        Content = content;
        SenderSource = senderSource;
        ContentSource = contentSource;
        SortCodeV2 = code.ToSortCodeV2();
        ExtraChatChannel = extraChatChannel;
        Hash = GenerateHash();

        foreach (var chunk in sender.Concat(content))
            chunk.Message = this;
    }

    public static Message FakeMessage(List<Chunk> content, ChatCode code)
    {
        return new Message(0, 0, 0, code, [], content, new SeString(), new SeString());
    }

    public bool Matches(Dictionary<ChatType, (ChatSource Source, ChatSource Target)> channels, bool allExtraChatChannels, HashSet<Guid> extraChatChannels)
    {
        if (ExtraChatChannel != Guid.Empty)
            return allExtraChatChannels || extraChatChannels.Contains(ExtraChatChannel);

        var source = (ChatSource)(1 << (int)Code.Source);
        var target = (ChatSource)(1 << (int)Code.Target);
        return Code.Type.IsGm()
               || channels.TryGetValue(Code.Type, out var sources)
               && (Code.Source is 0 || sources.Source.HasFlag(source) || sources.Target.HasFlag(target));
    }

    public bool MatchTellTarget(TellTarget tellTarget, bool allChannelsFromSender)
    {
        if (!allChannelsFromSender && Code.Type != ChatType.TellIncoming && Code.Type != ChatType.TellOutgoing)
            return false;

        return tellTarget.ContentId == ContentId;
    }

    private int GenerateHash()
    {
        var hash = SortCodeV2.GetHashCode()
                   ^ ExtraChatChannel.GetHashCode()
                   ^ string.Join("", Sender.Select(c => c.StringValue())).GetHashCode()
                   ^ string.Join("", Content.Select(c => c.StringValue())).GetHashCode();

        if (Plugin.Config.CollapseKeepUniqueLinks)
        {
            // Hash the link too for something like DeathRecap where the message is the same
            // but the link is different
            hash ^= string.Join("", Content.Select(c => c.Link?.GetHashCode())).GetHashCode();
        }

        return hash;
    }

    private static Guid ExtractExtraChatChannel(SeString contentSource)
    {
        if (contentSource.Payloads.Count > 0 && contentSource.Payloads[0] is RawPayload raw)
        {
            // this does an encode and clone every time it's accessed, so cache
            var data = raw.Data;
            try
            {
                if (data.Length == 21 && data[1] == 0x27 && data[2] == 18 && data[3] == 0x20)
                    return new Guid(data[4..^1]);
            }
            catch (ArgumentException ex)
            {
                Plugin.Log.Error(ex, "Failed to parse extra chat channel GUID");
                Plugin.Log.Error($"Byte Array: ${string.Join(", ", data[4..^1])}");
                return Guid.Empty;
            }
        }

        return Guid.Empty;
    }

    private List<Chunk> CheckMessageContent(List<Chunk> oldChunks, Guid extraChatChannel)
    {
        var newChunks = new List<Chunk>();
        void AddChunkWithMessage(TextChunk chunk)
        {
            if (string.IsNullOrEmpty(chunk.Content))
                return;

            chunk.Message = this;
            newChunks.Add(chunk);
        }

        var nextIsAutoTranslate = false;
        var checkForEmotes = (Code.IsPlayerMessage() || extraChatChannel != Guid.Empty) && Plugin.Config.ShowEmotes;
        foreach (var chunk in oldChunks)
        {
            // Use as is if it's not a text chunk, it already has a payload, or is auto translate
            if (chunk is not TextChunk text || chunk.Link != null || nextIsAutoTranslate)
            {
                nextIsAutoTranslate = chunk is IconChunk { Icon: BitmapFontIcon.AutoTranslateBegin };

                // No need to call AddChunkWithMessage here since the chunk
                // already has the Message field set.
                newChunks.Add(chunk);
                continue;
            }

            var wordBuilder = new StringBuilder();
            var sentenceBuilder = new StringBuilder();
            foreach (var token in Tokenizer.PrecedenceBasedRegexTokenizer.Tokenize(text.Content))
            {
                if (token.TokenType == Tokenizer.TokenType.StringValue)
                {
                    wordBuilder.Append(token.Value);
                    continue;
                }

                var word = wordBuilder.ToString();
                wordBuilder.Clear();


                var wordUsed = false;
                var tokenUsed = false;

                if (checkForEmotes && Plugin.Config.BeaconLegacyBareEmotes && EmoteCache.Exists(word) && !Plugin.Config.BlockedEmotes.Contains(word))
                {
                    // Add the previous sentence before adding the emote
                    AddChunkWithMessage(text.NewWithStyle(chunk, sentenceBuilder.ToString()));
                    AddChunkWithMessage(new TextChunk(chunk.Source, EmotePayload.ResolveEmote(word), word) { FallbackColor = text.FallbackColor });

                    wordUsed = true;
                    sentenceBuilder.Clear();
                }

                if (token.TokenType == Tokenizer.TokenType.EmoteCode && checkForEmotes &&
                    BeaconEmoji.Resolve(token.Value[1..^1]) is { } code &&
                    !Plugin.Config.BlockedEmotes.Contains(code) &&
                    !Plugin.Config.BlockedEmotes.Contains(token.Value[1..^1]))
                {
                    AddChunkWithMessage(text.NewWithStyle(chunk, sentenceBuilder.Append(!wordUsed ? word : "").ToString()));
                    AddChunkWithMessage(text.NewWithStyle(chunk.Source, EmotePayload.ResolveEmote(code), token.Value));
                    wordUsed = true;
                    tokenUsed = true;
                    sentenceBuilder.Clear();
                }

                if (token.TokenType == Tokenizer.TokenType.UrlString)
                {
                    // Add the previous sentence before adding the url
                    AddChunkWithMessage(text.NewWithStyle(chunk.Source, chunk.Link, sentenceBuilder.Append(!wordUsed ? word : "").ToString()));
                    try
                    {
                        AddChunkWithMessage(text.NewWithStyle(chunk.Source, UriPayload.ResolveUri(token.Value), token.Value));
                    }
                    catch (UriFormatException)
                    {
                        AddChunkWithMessage(text.NewWithStyle(chunk.Source, chunk.Link, token.Value));
                        Plugin.Log.Debug($"Invalid URL accepted by Regex but failed URI parsing: '{token.Value}'");
                    }

                    wordUsed = true;
                    tokenUsed = true;
                    sentenceBuilder.Clear();
                }

                // Append match if we haven't reached end of string yet
                if (token.TokenType != Tokenizer.TokenType.SequenceTerminator)
                {
                    sentenceBuilder.Append(!wordUsed ? word : "");
                    sentenceBuilder.Append(!tokenUsed ? token.Value : "");
                    continue;
                }

                // End of string reached, we add our leftover
                AddChunkWithMessage(text.NewWithStyle(chunk, sentenceBuilder.Append(!wordUsed ? word : "").ToString()));
            }
        }

        return newChunks;
    }

    public unsafe void DecodeTextParam()
    {
        var newChunks = new List<Chunk>();
        void AddChunkWithMessage(TextChunk chunk)
        {
            if (string.IsNullOrEmpty(chunk.Content))
                return;

            chunk.Message = this;
            newChunks.Add(chunk);
        }

        foreach (var chunk in Content)
        {
            // Use as is if it's not a text chunk or it already has a payload.
            if (chunk is not TextChunk text || chunk.Link != null)
            {
                // No need to call AddChunkWithMessage here since the chunk
                // already has the Message field set.
                newChunks.Add(chunk);
                continue;
            }

            var splits = TextParamRegex().Split(text.Content);
            if (splits.Length == 1)
            {
                newChunks.Add(chunk);
                continue;
            }

            var nextIsMatch = false;
            foreach (var split in splits)
            {
                if (split == "" || !nextIsMatch)
                {
                    nextIsMatch = true;
                    AddChunkWithMessage(text.NewWithStyle(chunk.Source, chunk.Link, split));
                    continue;
                }

                nextIsMatch = false;
                try
                {
                    if (split == "<item>")
                    {
                        var agentChat = AgentChatLog.Instance();
                        var item = agentChat->LinkedItem;

                        if (item.ItemId == 0)
                        {
                            AddChunkWithMessage(text.NewWithStyle(chunk.Source, chunk.Link, split));
                            continue;
                        }

                        var kind = item.ItemId switch
                        {
                            < 500_000 => ItemKind.Normal,
                            < 1_000_000 => ItemKind.Collectible,
                            < 2_000_000 => ItemKind.Hq,
                            _ => ItemKind.EventItem
                        };

                        var name = kind != ItemKind.EventItem
                            ? Sheets.ItemSheet.GetRow(item.ItemId).Name.ToString()
                            : Sheets.EventItemSheet.GetRow(item.ItemId).Name.ToString();

                        var link = new ItemPayload(item.ItemId, kind, $"{SeIconChar.LinkMarker.ToIconChar()}{name}");
                        AddChunkWithMessage(text.NewWithStyle(chunk.Source, link, link.DisplayName ?? "Unknown"));
                    }
                    else if (split == "<status>")
                    {
                        var statusId = AgentChatLog.Instance()->ContextStatusId;
                        if (statusId == 0 || !Sheets.StatusSheet.TryGetRow(statusId, out var statusRow))
                        {
                            AddChunkWithMessage(text.NewWithStyle(chunk.Source, chunk.Link, split));
                            continue;
                        }

                        var nameValue = statusRow.Name.ToString();
                        var content = statusRow.StatusCategory switch
                        {
                            1 => $"{SeIconChar.Buff.ToIconString()}{nameValue}",
                            2 => $"{SeIconChar.Debuff.ToIconString()}{nameValue}",
                            _ => nameValue
                        };

                        var link = new StatusPayload(statusId);
                        AddChunkWithMessage(text.NewWithStyle(chunk.Source, link, content));
                    }
                    else if (split == "<flag>")
                    {
                        var agentMap = AgentMap.Instance();
                        if (agentMap->FlagMarkerCount == 0)
                        {
                            AddChunkWithMessage(text.NewWithStyle(chunk.Source, chunk.Link, split));
                            continue;
                        }

                        var mapCoords = agentMap->FlagMapMarkers[0];
                        var rawX = (int)(MathF.Round(mapCoords.XFloat, 3, MidpointRounding.AwayFromZero) * 1000);
                        var rawY = (int)(MathF.Round(mapCoords.YFloat, 3, MidpointRounding.AwayFromZero) * 1000);

                        var link = new MapLinkPayload(mapCoords.TerritoryId, mapCoords.MapId, rawX, rawY);
                        AddChunkWithMessage(text.NewWithStyle(chunk.Source, link, $"{SeIconChar.LinkMarker.ToIconChar()}{link.PlaceName} {link.CoordinateString}"));
                    }

                }
                catch (Exception)
                {
                    AddChunkWithMessage(text.NewWithStyle(chunk.Source, chunk.Link, split));
                    Plugin.Log.Debug($"Failed to parse the text param: '{split}'");
                }
            }
        }

        Content = newChunks;
    }

    [GeneratedRegex("(<item>|<flag>|<status>)")]
    private static partial Regex TextParamRegex();
}
