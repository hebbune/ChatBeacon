namespace ChatTwo;

/// <summary>Curated, static, standard smileys; original artwork loaded from the pinned Twemoji CDN.</summary>
internal static class BeaconEmoji
{
    internal const string Prefix = "cbemoji_";
    internal const string LookupPrefix = "cblookup:";
    internal const string ArtUrl = "https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/72x72/";
    internal const string Attribution = "Twemoji graphics © Twitter, Inc. and contributors — CC BY 4.0. Unmodified PNGs.";
    internal static readonly Dictionary<string, string> Regular = new(StringComparer.Ordinal)
    {
        ["grin"] = "1f600", ["smile"] = "1f604", ["laugh"] = "1f606", ["joy"] = "1f602",
        ["rofl"] = "1f923", ["wink"] = "1f609", ["blush"] = "1f60a", ["innocent"] = "1f607",
        ["heart_eyes"] = "1f60d", ["love"] = "1f970", ["kiss"] = "1f618", ["kissing"] = "1f617",
        ["yum"] = "1f60b", ["tongue"] = "1f61b", ["silly"] = "1f61c", ["zany"] = "1f92a",
        ["thinking"] = "1f914", ["shush"] = "1f92b", ["hug"] = "1f917", ["salute"] = "1fae1",
        ["smirk"] = "1f60f", ["sunglasses"] = "1f60e", ["nerd"] = "1f913", ["pleading"] = "1f97a",
        ["sad"] = "1f614", ["cry"] = "1f622", ["sob"] = "1f62d", ["angry"] = "1f620",
        ["rage"] = "1f621", ["confused"] = "1f615", ["rolling_eyes"] = "1f644", ["flushed"] = "1f633",
        ["surprised"] = "1f62e", ["scream"] = "1f631", ["sweat"] = "1f613", ["sleepy"] = "1f62a",
        ["sleep"] = "1f634", ["skull"] = "1f480", ["clown"] = "1f921", ["ghost"] = "1f47b",
        ["cat"] = "1f431", ["cat_heart"] = "1f63b", ["dog"] = "1f436", ["fox"] = "1f98a",
        ["heart"] = "2764", ["pink_heart"] = "1f497", ["blue_heart"] = "1f499", ["purple_heart"] = "1f49c",
        ["broken_heart"] = "1f494", ["sparkles"] = "2728", ["star"] = "2b50", ["fire"] = "1f525",
        ["thumbsup"] = "1f44d", ["thumbsdown"] = "1f44e", ["wave"] = "1f44b", ["clap"] = "1f44f",
        ["pray"] = "1f64f", ["peace"] = "270c", ["eyes"] = "1f440", ["party"] = "1f389",
        ["rose"] = "1f339", ["coffee"] = "2615", ["cookie"] = "1f36a", ["music"] = "1f3b5"
    };

    internal static bool TryRegular(string code, out string file)
    {
        file = "";
        return code.StartsWith(Prefix, StringComparison.Ordinal) &&
            Regular.TryGetValue(code[Prefix.Length..], out file!);
    }

    internal static string BttvShortcode(string code) =>
        Regular.ContainsKey(code) || code.StartsWith("bttv_", StringComparison.Ordinal) ? "bttv_" + code : code;

    internal static bool IsSafeCode(string code) =>
        code.Length is > 0 and <= 80 && code.All(ch => char.IsAsciiLetterOrDigit(ch) || "_+-!()&".Contains(ch));

    internal static string? Resolve(string shortcode)
    {
        if (Regular.ContainsKey(shortcode)) return Prefix + shortcode;
        if (shortcode.StartsWith("bttv_", StringComparison.OrdinalIgnoreCase)) shortcode = shortcode[5..];
        if (EmoteCache.Exists(shortcode)) return shortcode;
        // Exact spelling wins; otherwise accept an unambiguous case-insensitive match.
        // BetterTTV has codes such as Hello as well as lowercase words.
        if (EmoteCache.State == EmoteCache.LoadingState.Done)
        {
            var matches = EmoteCache.SortedCodeArray.Where(k => string.Equals(k, shortcode, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
            if (matches.Length == 1) return matches[0];
            if (matches.Length > 1) return null;
        }
        // Store an unresolved explicit shortcode as an ordinary emote payload.
        // Its original text is retained for copy/history and failed lookups.
        return Plugin.Config.BeaconSearchUnknownEmotes && RemoteEmoteLookup.IsValidCode(shortcode)
            ? LookupPrefix + shortcode : null;
    }

    internal static bool CanRender(TextChunk text, string code)
    {
        if (!Plugin.Config.ShowEmotes || Plugin.Config.BlockedEmotes.Contains(code)) return false;
        var value = text.Content;
        if (code.StartsWith(LookupPrefix, StringComparison.Ordinal))
        {
            if (!Plugin.Config.BeaconSearchUnknownEmotes || value.Length < 3 ||
                value[0] != ':' || value[^1] != ':') return false;
            var requested = code[LookupPrefix.Length..];
            var raw = value[1..^1];
            if (!string.Equals(raw, requested, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(raw, "bttv_" + requested, StringComparison.OrdinalIgnoreCase)) return false;
            if (Plugin.Config.BlockedEmotes.Any(x => string.Equals(x, requested, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(x, raw, StringComparison.OrdinalIgnoreCase))) return false;
            return RemoteEmoteLookup.TryResolve(requested, out var found) &&
                !Plugin.Config.BlockedEmotes.Any(x => string.Equals(x, found.Code, StringComparison.OrdinalIgnoreCase));
        }
        if (value.Length >= 3 && value[0] == ':' && value[^1] == ':')
        {
            var shortcode = value[1..^1];
            if (Plugin.Config.BlockedEmotes.Contains(shortcode)) return false;
            return TryRegular(code, out _) ? code == Prefix + shortcode :
                string.Equals(shortcode, code, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(shortcode, "bttv_" + code, StringComparison.OrdinalIgnoreCase);
        }
        return Plugin.Config.BeaconLegacyBareEmotes && !TryRegular(code, out _);
    }
}
