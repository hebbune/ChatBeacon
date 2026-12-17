using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using ChatTwo.Http;
using ChatTwo.Util;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Utility;
using Dalamud.Bindings.ImGui;
using SkiaSharp;
using System.Runtime.InteropServices;

namespace ChatTwo;

public static class EmoteCache
{
    private static readonly string[] NotWorking =
    [
        ":tf:", "(ditto)", "c!", "h!", "l!", "M&Mjc", "LUL3D", "p!",
        "POLICE2", "r!", "Pussy", "s!", "v!", "w!", "x0r6ztGiggle",
        "z!", "xar2EDM", "iron95Pls", "Clap2", "AlienPls3", "Life",
        "peepoPogClimbingTreeHard4House", "monkaGIGAftRobertDowneyJr",
        "DogLookingSussyAndCold", "DICKS"
    ];

    // Removed upstream assets, keyed by ID so a replacement with the same code can still work.
    private static readonly HashSet<string> MissingAssetIds = ["6a7344035ca9a7833c6ddedc"];

    private const string BetterTTV = "https://api.betterttv.net/3";
    private const string GlobalEmotes = $"{BetterTTV}/cached/emotes/global";
    private const string EmotePath = "https://cdn.betterttv.net/emote/{0}/3x";

    [Serializable]
    public struct Emote()
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        [JsonPropertyName("code")]
        public string Code { get; set; } = string.Empty;

        [JsonPropertyName("imageType")]
        public string ImageType { get; set; } = string.Empty;
    }

    public enum LoadingState
    {
        Unloaded,
        Loading,
        Done
    }

    // All of this data is uninitalized while State is not `LoadingState.Done`
    public static volatile LoadingState State = LoadingState.Unloaded;

    private static readonly Dictionary<string, Emote> Cache = new();
    private static readonly Dictionary<string, Emote?> CaseInsensitiveCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, EmoteBase> EmoteImages = new();

    // GetEmote is also called by the optional web server, not only by Draw.
    private static readonly object ImageGate = new();
    private static readonly SemaphoreSlim DecodeSlots = new(2, 2);
    private static readonly CancellationTokenSource Shutdown = new();
    private const int MaxEntries = 512;
    private const long TextureBudget = 128L * 1024 * 1024;
    private static long reservedTextureBytes;
    private static long nextMaintenance;
    private static bool stopping;

    private static bool TryReserve(long bytes)
    {
        long current;
        do
        {
            current = Interlocked.Read(ref reservedTextureBytes);
            if (!RegressionPolicy.CanReserveTexture(current, bytes, TextureBudget)) return false;
        } while (Interlocked.CompareExchange(ref reservedTextureBytes, current + bytes, current) != current);
        return true;
    }

    private static void Release(long bytes)
    {
        if (bytes != 0) Interlocked.Add(ref reservedTextureBytes, -bytes);
    }

    // Called before drawing any windows, never during the submission of an image.
    // Do not dispose textures still referenced by the current ImGui frame.
    internal static void Maintain()
    {
        var now = Environment.TickCount64;
        if (now < nextMaintenance) return;
        nextMaintenance = now + 5000;
        lock (ImageGate)
        {
            foreach (var pair in EmoteImages.ToArray())
            {
                if (now - pair.Value.LastUse < 60000) continue;
                EmoteImages.Remove(pair.Key);
                pair.Value.InnerDispose();
            }
        }
    }

    public static string[] SortedCodeArray = [];

    internal readonly record struct DiagnosticSnapshot(int Entries, int Loaded, int Animated,
        int Failed, long EncodedBytes, long TextureBytes);

    // Called only from the settings UI on explicit refresh. Image entries are
    // created on the rendering thread; workers publish flags and byte arrays.
    // No texture calls, downloads, evictions, decoding or disk access.
    internal static DiagnosticSnapshot GetDiagnosticSnapshot()
    {
        int loaded = 0, animated = 0, failed = 0;
        long bytes = 0;
        lock (ImageGate)
        {
            foreach (var image in EmoteImages.Values)
            {
                if (image.IsLoaded) loaded++;
                if (image is ImGuiGif) animated++;
                if (image.Failed) failed++;
                bytes += image.RawData.LongLength;
            }
            return new DiagnosticSnapshot(EmoteImages.Count, loaded, animated, failed, bytes,
                Interlocked.Read(ref reservedTextureBytes));
        }
    }

    public static async Task LoadData()
    {
        lock (ImageGate)
        {
            if (stopping || State is not LoadingState.Unloaded) return;
            State = LoadingState.Loading;
        }
        try
        {
            // The bundled/local catalogue must remain available when the
            // optional global network request fails.
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Shutdown.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(8));
                using var global = await ServerCore.HttpClient.GetAsync(GlobalEmotes, timeout.Token);
                global.EnsureSuccessStatusCode();
                var globalList = await global.Content.ReadAsStringAsync(timeout.Token);
                foreach (var emote in JsonSerializer.Deserialize<Emote[]>(globalList) ?? [])
                    if (!NotWorking.Contains(emote.Code) && !MissingAssetIds.Contains(emote.Id))
                        Cache.TryAdd(emote.Code, emote);
            }
            catch (Exception ex) { Plugin.Log.Debug("BetterTTV global catalogue unavailable: " + ex.GetType().Name); }

            // Mirror Messenger's changing top-100 catalogue. Only metadata is
            // fetched here, never the images; preserve the local catalogue on failure.
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Shutdown.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(8));
                using var top = await ServerCore.HttpClient.GetAsync(BetterTTV + "/emotes/shared/top?limit=100", timeout.Token);
                top.EnsureSuccessStatusCode();
                using var data = JsonDocument.Parse(await top.Content.ReadAsStringAsync(timeout.Token));
                foreach (var item in data.RootElement.EnumerateArray().Take(100))
                {
                    if (!item.TryGetProperty("emote", out var value)) continue;
                    var emote = value.Deserialize<Emote>();
                    if (RemoteEmoteLookup.IsValidCode(emote.Code) && emote.Id is { Length: 24 } &&
                        emote.Id.All(Uri.IsHexDigit) && emote.ImageType is "png" or "gif" or "webp" &&
                        !NotWorking.Contains(emote.Code) && !MissingAssetIds.Contains(emote.Id))
                    {
                        emote.ImageType = "png";
                        Cache.TryAdd(emote.Code, emote);
                    }
                }
            }
            catch (Exception ex) { Plugin.Log.Debug("BetterTTV top catalogue unavailable: " + ex.GetType().Name); }

            Shutdown.Token.ThrowIfCancellationRequested();
            var jsonString = await File.ReadAllTextAsync(Path.Combine(Plugin.Interface.AssemblyLocation.Directory!.FullName, "SharedEmoteList.json"), Shutdown.Token);

            foreach (var emote in JsonSerializer.Deserialize<Emote[]>(jsonString)!)
                if (!NotWorking.Contains(emote.Code) && !MissingAssetIds.Contains(emote.Id))
                    Cache.TryAdd(emote.Code, emote);

            // Imported mappings are explicitly chosen by the user. Prefer
            // their exact variant to the generic fallback; preserve safe IDs.
            foreach (var emote in MessengerEmoteImport.LoadSaved(Plugin.Interface.ConfigDirectory.FullName))
                if (!NotWorking.Contains(emote.Code) && !MissingAssetIds.Contains(emote.Id))
                    Cache[emote.Code] = emote;
            // A static PNG is available for both static and animated BTTV
            // assets. No search API is needed for these known identifiers.
            var existing = new HashSet<string>(Cache.Keys, StringComparer.OrdinalIgnoreCase);
            if (existing.Add("GIGACHAD")) Cache.TryAdd("GIGACHAD", new Emote { Code = "GIGACHAD", Id = "60a3f13c67644f1d67e888b0", ImageType = "png" });
            if (existing.Add("PepeLaugh")) Cache.TryAdd("PepeLaugh", new Emote { Code = "PepeLaugh", Id = "5c548025009a2e73916b3a37", ImageType = "png" });
            if (existing.Add("OMEGALUL")) Cache.TryAdd("OMEGALUL", new Emote { Code = "OMEGALUL", Id = "583089f4737a8e61abb0186b", ImageType = "png" });
            if (existing.Add("EZ")) Cache.TryAdd("EZ", new Emote { Code = "EZ", Id = "5590b223b344e2c42a9e28e3", ImageType = "png" });
            if (existing.Add("POGGERS")) Cache.TryAdd("POGGERS", new Emote { Code = "POGGERS", Id = "58ae8407ff7b7276f8e594f2", ImageType = "png" });
            if (existing.Add("PepeHands")) Cache.TryAdd("PepeHands", new Emote { Code = "PepeHands", Id = "59f27b3f4ebd8047f54dee29", ImageType = "png" });
            if (existing.Add("catKISS")) Cache.TryAdd("catKISS", new Emote { Code = "catKISS", Id = "5f455410b2efd65d77e8cb14", ImageType = "png" });
            if (existing.Add("Clap")) Cache.TryAdd("Clap", new Emote { Code = "Clap", Id = "55b6f480e66682f576dd94f5", ImageType = "png" });
            if (existing.Add("ratJAM")) Cache.TryAdd("ratJAM", new Emote { Code = "ratJAM", Id = "5f43037db2efd65d77e8a88f", ImageType = "png" });
            if (existing.Add("monkaW")) Cache.TryAdd("monkaW", new Emote { Code = "monkaW", Id = "59ca6551b27c823d5b1fd872", ImageType = "png" });
            if (existing.Add("Pog")) Cache.TryAdd("Pog", new Emote { Code = "Pog", Id = "5ff827395ef7d10c7912c106", ImageType = "png" });
            if (existing.Add("pepeD")) Cache.TryAdd("pepeD", new Emote { Code = "pepeD", Id = "5b1740221c5a6065a7bad4b5", ImageType = "png" });
            if (existing.Add("gachiHYPER")) Cache.TryAdd("gachiHYPER", new Emote { Code = "gachiHYPER", Id = "59143b496996b360ff9b807c", ImageType = "png" });
            if (existing.Add("5Head")) Cache.TryAdd("5Head", new Emote { Code = "5Head", Id = "5d6096974932b21d9c332904", ImageType = "png" });
            if (existing.Add("PepePls")) Cache.TryAdd("PepePls", new Emote { Code = "PepePls", Id = "55898e122612142e6aaa935b", ImageType = "png" });
            if (existing.Add("peepoClap")) Cache.TryAdd("peepoClap", new Emote { Code = "peepoClap", Id = "5d38aaa592fc550c2d5996b8", ImageType = "png" });
            if (existing.Add("peepoLeave")) Cache.TryAdd("peepoLeave", new Emote { Code = "peepoLeave", Id = "5d324913ff6ed36801311fd2", ImageType = "png" });
            if (existing.Add("gachiBASS")) Cache.TryAdd("gachiBASS", new Emote { Code = "gachiBASS", Id = "57719a9a6bdecd592c3ad59b", ImageType = "png" });
            if (existing.Add("peepoHey")) Cache.TryAdd("peepoHey", new Emote { Code = "peepoHey", Id = "5c0e1a3c6c146e7be4ff5c0c", ImageType = "png" });
            if (existing.Add("pikaOMG")) Cache.TryAdd("pikaOMG", new Emote { Code = "pikaOMG", Id = "5bec16e1c3cac7088d09bdd7", ImageType = "png" });
            if (existing.Add("pepeJAM")) Cache.TryAdd("pepeJAM", new Emote { Code = "pepeJAM", Id = "5b77ac3af7bddc567b1d5fb2", ImageType = "png" });
            if (existing.Add("monkaTOS")) Cache.TryAdd("monkaTOS", new Emote { Code = "monkaTOS", Id = "5a7fd054b694db72eac253f4", ImageType = "png" });
            if (existing.Add("pugPls")) Cache.TryAdd("pugPls", new Emote { Code = "pugPls", Id = "5de88ccef6e95977b50e6eb1", ImageType = "png" });
            if (existing.Add("vibePls")) Cache.TryAdd("vibePls", new Emote { Code = "vibePls", Id = "5e8507e08b4f04096c5a7b18", ImageType = "png" });
            if (existing.Add("catDance")) Cache.TryAdd("catDance", new Emote { Code = "catDance", Id = "5bc116eddd373363d2c76479", ImageType = "png" });
            if (existing.Add("DisGonBGud")) Cache.TryAdd("DisGonBGud", new Emote { Code = "DisGonBGud", Id = "55af136fa7f4576c661c53e9", ImageType = "png" });
            if (existing.Add("gachiW")) Cache.TryAdd("gachiW", new Emote { Code = "gachiW", Id = "5ce66e8c1281d44f03de8051", ImageType = "png" });
            if (existing.Add("Sigma")) Cache.TryAdd("Sigma", new Emote { Code = "Sigma", Id = "63c1a66b7762f1854567b383", ImageType = "png" });
            if (existing.Add("POLICE")) Cache.TryAdd("POLICE", new Emote { Code = "POLICE", Id = "606c8ab7fba15a03df2c94e6", ImageType = "png" });
            if (existing.Add("PepeWhy")) Cache.TryAdd("PepeWhy", new Emote { Code = "PepeWhy", Id = "5a9def77b7319a74f5bbdeda", ImageType = "png" });
            if (existing.Add("modCheck")) Cache.TryAdd("modCheck", new Emote { Code = "modCheck", Id = "5d7eefb7c0652668c9e4d394", ImageType = "png" });
            if (existing.Add("peepoArrive")) Cache.TryAdd("peepoArrive", new Emote { Code = "peepoArrive", Id = "5d922afbc0652668c9e52ead", ImageType = "png" });
            if (existing.Add("HUHH")) Cache.TryAdd("HUHH", new Emote { Code = "HUHH", Id = "6220c51b06fd6a9f5be613b4", ImageType = "png" });
            if (existing.Add("NODDERS")) Cache.TryAdd("NODDERS", new Emote { Code = "NODDERS", Id = "5eadf40074046462f7687d0f", ImageType = "png" });
            if (existing.Add("NOPERS")) Cache.TryAdd("NOPERS", new Emote { Code = "NOPERS", Id = "5ec39a9db289582eef76f733", ImageType = "png" });
            if (existing.Add("LETSGOOO")) Cache.TryAdd("LETSGOOO", new Emote { Code = "LETSGOOO", Id = "5f7cd139ce8bc74a94247828", ImageType = "png" });
            if (existing.Add("HYPERS")) Cache.TryAdd("HYPERS", new Emote { Code = "HYPERS", Id = "5c443919f13c030e98f74d13", ImageType = "png" });
            // Additional public BTTV name-to-ID metadata; static on-demand images.
            if (existing.Add("pepeJAMJAM")) Cache.TryAdd("pepeJAMJAM", new Emote { Code = "pepeJAMJAM", Id = "5c36fba2c6888455faa2e29f", ImageType = "png" });
            if (existing.Add("confusedCat")) Cache.TryAdd("confusedCat", new Emote { Code = "confusedCat", Id = "5d5d9fe322f52e1d9b41ac91", ImageType = "png" });
            if (existing.Add("ppOverheat")) Cache.TryAdd("ppOverheat", new Emote { Code = "ppOverheat", Id = "5b3e953a2c8a38720760c7f7", ImageType = "png" });
            if (existing.Add("peepoGiggles")) Cache.TryAdd("peepoGiggles", new Emote { Code = "peepoGiggles", Id = "5e0bcf69031ec77bab473476", ImageType = "png" });
            if (existing.Add("pepeSadJam")) Cache.TryAdd("pepeSadJam", new Emote { Code = "pepeSadJam", Id = "5baf7cfb9809cc1f5117d301", ImageType = "png" });
            if (existing.Add("ThisIsFine")) Cache.TryAdd("ThisIsFine", new Emote { Code = "ThisIsFine", Id = "5e2914861df9195f1a4cd411", ImageType = "png" });
            if (existing.Add("monkaSTEER")) Cache.TryAdd("monkaSTEER", new Emote { Code = "monkaSTEER", Id = "5ed0fd17f54be95e2a835054", ImageType = "png" });
            if (existing.Add("MYAAA")) Cache.TryAdd("MYAAA", new Emote { Code = "MYAAA", Id = "5de20a2c2dea2902de074598", ImageType = "png" });
            if (existing.Add("peepoSimp")) Cache.TryAdd("peepoSimp", new Emote { Code = "peepoSimp", Id = "5e3a2c6cd736527d5cd26836", ImageType = "png" });
            if (existing.Add("pressF")) Cache.TryAdd("pressF", new Emote { Code = "pressF", Id = "5c857788f779543bcdf37124", ImageType = "png" });
            if (existing.Add("bongoTap")) Cache.TryAdd("bongoTap", new Emote { Code = "bongoTap", Id = "5ba6d5ba6ee0c23989d52b10", ImageType = "png" });
            if (existing.Add("PartyParrot")) Cache.TryAdd("PartyParrot", new Emote { Code = "PartyParrot", Id = "59f06613ba7cdd47e9a4cad2", ImageType = "png" });
            if (existing.Add("PauseChamp")) Cache.TryAdd("PauseChamp", new Emote { Code = "PauseChamp", Id = "5cd6b08cf1dac14a18c4b61f", ImageType = "png" });
            if (existing.Add("HYPERCLAP")) Cache.TryAdd("HYPERCLAP", new Emote { Code = "HYPERCLAP", Id = "5b35ca08392c604c5fd81874", ImageType = "png" });
            if (existing.Add("ddHuh")) Cache.TryAdd("ddHuh", new Emote { Code = "ddHuh", Id = "58b20d74d07b273e0dcfd57c", ImageType = "png" });
            if (existing.Add("lickR")) Cache.TryAdd("lickR", new Emote { Code = "lickR", Id = "5afdd149b5f610729e2f6e75", ImageType = "png" });
            if (existing.Add("peepoRun")) Cache.TryAdd("peepoRun", new Emote { Code = "peepoRun", Id = "5bc7ff14664a3b079648dd66", ImageType = "png" });
            if (existing.Add("omegakekw")) Cache.TryAdd("omegakekw", new Emote { Code = "omegakekw", Id = "5d75d8eabd340415e9f32b8d", ImageType = "png" });
            if (existing.Add("kekl")) Cache.TryAdd("kekl", new Emote { Code = "kekl", Id = "5e6a0d0a8c0f5c3723a904ef", ImageType = "png" });
            if (existing.Add("kekg")) Cache.TryAdd("kekg", new Emote { Code = "kekg", Id = "5ea258fdce7cbf62fe15ac59", ImageType = "png" });
            if (existing.Add("icant")) Cache.TryAdd("icant", new Emote { Code = "icant", Id = "61e74edc06fd6a9f5be13c30", ImageType = "png" });
            if (existing.Add("pepepoint")) Cache.TryAdd("pepepoint", new Emote { Code = "pepepoint", Id = "5fedefa19d7d952e4059e68c", ImageType = "png" });
            if (existing.Add("peepocomfy")) Cache.TryAdd("peepocomfy", new Emote { Code = "peepocomfy", Id = "5e0502e69e2cd00d968d5677", ImageType = "png" });
            if (existing.Add("feelsstrongman")) Cache.TryAdd("feelsstrongman", new Emote { Code = "feelsstrongman", Id = "6247ca7f3c6f14b688442dda", ImageType = "png" });
            if (existing.Add("peepolove")) Cache.TryAdd("peepolove", new Emote { Code = "peepolove", Id = "60fc134d2d1eba5400d149d2", ImageType = "png" });
            if (existing.Add("smoge")) Cache.TryAdd("smoge", new Emote { Code = "smoge", Id = "5e8c3a008fb1ca5cde58723f", ImageType = "png" });
            if (existing.Add("sadgerain")) Cache.TryAdd("sadgerain", new Emote { Code = "sadgerain", Id = "60a072de67644f1d67e86ee1", ImageType = "png" });
            if (existing.Add("prayge")) Cache.TryAdd("prayge", new Emote { Code = "prayge", Id = "61145aca76ea4e2b9f76b228", ImageType = "png" });
            if (existing.Add("ayooo")) Cache.TryAdd("ayooo", new Emote { Code = "ayooo", Id = "61b199c1002cdeedc21ecbd9", ImageType = "png" });
            if (existing.Add("uhmmm")) Cache.TryAdd("uhmmm", new Emote { Code = "uhmmm", Id = "605fd4a97493072efdeb5ce3", ImageType = "png" });
            if (existing.Add("reallymad")) Cache.TryAdd("reallymad", new Emote { Code = "reallymad", Id = "637db77cb9076d0aaebccd94", ImageType = "png" });
            if (existing.Add("peepofinger")) Cache.TryAdd("peepofinger", new Emote { Code = "peepofinger", Id = "61e9f06406fd6a9f5be17d88", ImageType = "png" });
            if (existing.Add("timewaster")) Cache.TryAdd("timewaster", new Emote { Code = "timewaster", Id = "627528343c6f14b688472081", ImageType = "png" });
            if (existing.Add("pepespit")) Cache.TryAdd("pepespit", new Emote { Code = "pepespit", Id = "5e3f1caed736527d5cd29c13", ImageType = "png" });
            if (existing.Add("bandestiny")) Cache.TryAdd("bandestiny", new Emote { Code = "bandestiny", Id = "5f51134c0b77be6bfcacfe21", ImageType = "png" });
            if (existing.Add("banned")) Cache.TryAdd("banned", new Emote { Code = "banned", Id = "5e16e5a8b974112104805f23", ImageType = "png" });
            if (existing.Add("batchesting")) Cache.TryAdd("batchesting", new Emote { Code = "batchesting", Id = "613ec028686f1c747a85e679", ImageType = "png" });
            if (existing.Add("nerdge")) Cache.TryAdd("nerdge", new Emote { Code = "nerdge", Id = "615b1406b63cc97ee6d4c76c", ImageType = "png" });
            if (existing.Add("soyturn")) Cache.TryAdd("soyturn", new Emote { Code = "soyturn", Id = "63c5ceb5999b53d39ed72d07", ImageType = "png" });
            if (existing.Add("soying")) Cache.TryAdd("soying", new Emote { Code = "soying", Id = "61adc7fc002cdeedc21e6bc9", ImageType = "png" });
            if (existing.Add("soypog")) Cache.TryAdd("soypog", new Emote { Code = "soypog", Id = "6050a436306b602acc59df11", ImageType = "png" });
            if (existing.Add("soyrage")) Cache.TryAdd("soyrage", new Emote { Code = "soyrage", Id = "60cbcaa0f8b3f62601c3f72a", ImageType = "png" });
            if (existing.Add("soycope")) Cache.TryAdd("soycope", new Emote { Code = "soycope", Id = "620da0b606fd6a9f5be4c385", ImageType = "png" });
            if (existing.Add("soycreature")) Cache.TryAdd("soycreature", new Emote { Code = "soycreature", Id = "5b4bd961a0357239526660a2", ImageType = "png" });
            if (existing.Add("brainlet")) Cache.TryAdd("brainlet", new Emote { Code = "brainlet", Id = "5e3b01ce751afe7d553d4292", ImageType = "png" });
            if (existing.Add("redditmoment")) Cache.TryAdd("redditmoment", new Emote { Code = "redditmoment", Id = "6089862239b5010444d07e46", ImageType = "png" });
            if (existing.Add("npc")) Cache.TryAdd("npc", new Emote { Code = "npc", Id = "5bca90e10218ea750b6fa507", ImageType = "png" });
            if (existing.Add("yappp")) Cache.TryAdd("yappp", new Emote { Code = "yappp", Id = "616f2655054a252a431fc5d6", ImageType = "png" });
            if (existing.Add("3heading")) Cache.TryAdd("3heading", new Emote { Code = "3heading", Id = "5f5cbe0268d9d86c020e615c", ImageType = "png" });
            if (existing.Add("glowie")) Cache.TryAdd("glowie", new Emote { Code = "glowie", Id = "61dde99106fd6a9f5be04c9c", ImageType = "png" });
            if (existing.Add("snitch")) Cache.TryAdd("snitch", new Emote { Code = "snitch", Id = "5effb77019a5bd0524ebe87b", ImageType = "png" });
            if (existing.Add("copege")) Cache.TryAdd("copege", new Emote { Code = "copege", Id = "6041012b306b602acc596ddc", ImageType = "png" });
            if (existing.Add("copium")) Cache.TryAdd("copium", new Emote { Code = "copium", Id = "603b1d197c74605395f35b4b", ImageType = "png" });
            if (existing.Add("basedcigar")) Cache.TryAdd("basedcigar", new Emote { Code = "basedcigar", Id = "5fbe79480d141d6f06d83d24", ImageType = "png" });
            if (existing.Add("basedcredit")) Cache.TryAdd("basedcredit", new Emote { Code = "basedcredit", Id = "6251b9a03c6f14b68844cca3", ImageType = "png" });
            if (existing.Add("basado")) Cache.TryAdd("basado", new Emote { Code = "basado", Id = "6375366cb9076d0aaebc2fde", ImageType = "png" });
            if (existing.Add("halalbased")) Cache.TryAdd("halalbased", new Emote { Code = "halalbased", Id = "5fba44b90d141d6f06d7f486", ImageType = "png" });
            if (existing.Add("putincheers")) Cache.TryAdd("putincheers", new Emote { Code = "putincheers", Id = "5fb804cf2d6c386f224a25b4", ImageType = "png" });
            if (existing.Add("xijinping")) Cache.TryAdd("xijinping", new Emote { Code = "xijinping", Id = "619a5240be3521e96a7f2610", ImageType = "png" });
            if (existing.Add("chencheers")) Cache.TryAdd("chencheers", new Emote { Code = "chencheers", Id = "627a11653c6f14b688476ced", ImageType = "png" });
            if (existing.Add("maoistbased")) Cache.TryAdd("maoistbased", new Emote { Code = "maoistbased", Id = "640cc1e30ce190fe1c890fb7", ImageType = "png" });
            if (existing.Add("maoistez")) Cache.TryAdd("maoistez", new Emote { Code = "maoistez", Id = "640cc6cd0ce190fe1c8910ce", ImageType = "png" });
            if (existing.Add("halalchad")) Cache.TryAdd("halalchad", new Emote { Code = "halalchad", Id = "605857e49acbbd671d688f58", ImageType = "png" });
            if (existing.Add("chadakhound")) Cache.TryAdd("chadakhound", new Emote { Code = "chadakhound", Id = "642375e3aec9133850cd0257", ImageType = "png" });
            if (existing.Add("kekchad")) Cache.TryAdd("kekchad", new Emote { Code = "kekchad", Id = "62b51bd265092c1291b98908", ImageType = "png" });
            if (existing.Add("kekwmock")) Cache.TryAdd("kekwmock", new Emote { Code = "kekwmock", Id = "618701891f8ff7628e6cc0c2", ImageType = "png" });
            if (existing.Add("chadge")) Cache.TryAdd("chadge", new Emote { Code = "chadge", Id = "61f867ec06fd6a9f5be2e832", ImageType = "png" });
            if (existing.Add("chadxijinping")) Cache.TryAdd("chadxijinping", new Emote { Code = "chadxijinping", Id = "62fa66c4ecbd418154241af1", ImageType = "png" });
            if (existing.Add("alphafemale")) Cache.TryAdd("alphafemale", new Emote { Code = "alphafemale", Id = "6138f505af28e956864c9dd3", ImageType = "png" });
            if (existing.Add("chad")) Cache.TryAdd("chad", new Emote { Code = "chad", Id = "628e83263c6f14b68848b4bf", ImageType = "png" });
            if (existing.Add("sigmaarrive")) Cache.TryAdd("sigmaarrive", new Emote { Code = "sigmaarrive", Id = "6196fe8954f3344f88064209", ImageType = "png" });
            if (existing.Add("jinpingleave")) Cache.TryAdd("jinpingleave", new Emote { Code = "jinpingleave", Id = "605f94af7493072efdeb5a74", ImageType = "png" });
            if (existing.Add("noted")) Cache.TryAdd("noted", new Emote { Code = "noted", Id = "61268edcaf28e956864a13ec", ImageType = "png" });
            if (existing.Add("monkahmm")) Cache.TryAdd("monkahmm", new Emote { Code = "monkahmm", Id = "5aa16eb65d4a424654d7e3e5", ImageType = "png" });
            if (existing.Add("wesmart")) Cache.TryAdd("wesmart", new Emote { Code = "wesmart", Id = "5a311dd16405a95e4b0d4967", ImageType = "png" });
            if (existing.Add("trueing")) Cache.TryAdd("trueing", new Emote { Code = "trueing", Id = "5f34967cb2efd65d77e7c9bc", ImageType = "png" });
            if (existing.Add("grimesg")) Cache.TryAdd("grimesg", new Emote { Code = "grimesg", Id = "6159b6b4b63cc97ee6d49bcf", ImageType = "png" });
            if (existing.Add("thistbh")) Cache.TryAdd("thistbh", new Emote { Code = "thistbh", Id = "61faf5df06fd6a9f5be31fc9", ImageType = "png" });
            if (existing.Add("meatpotato")) Cache.TryAdd("meatpotato", new Emote { Code = "meatpotato", Id = "61adf862002cdeedc21e6ed5", ImageType = "png" });
            if (existing.Add("wott")) Cache.TryAdd("wott", new Emote { Code = "wott", Id = "6366c56c9013520589f580cf", ImageType = "png" });
            if (existing.Add("monkax")) Cache.TryAdd("monkax", new Emote { Code = "monkax", Id = "58e5abdaf3ef4c75c9c6f0f9", ImageType = "png" });
            if (existing.Add("monkagiga")) Cache.TryAdd("monkagiga", new Emote { Code = "monkagiga", Id = "58c36ac73c3bbd3e016b6e60", ImageType = "png" });
            if (existing.Add("monkachrist")) Cache.TryAdd("monkachrist", new Emote { Code = "monkachrist", Id = "5f65052c29c50203e0137f8e", ImageType = "png" });
            if (existing.Add("pepequran")) Cache.TryAdd("pepequran", new Emote { Code = "pepequran", Id = "618701dc1f8ff7628e6cc0d9", ImageType = "png" });
            if (existing.Add("booba")) Cache.TryAdd("booba", new Emote { Code = "booba", Id = "5fa99424eca18f6455c2bca5", ImageType = "png" });
            if (existing.Add("pogtasty")) Cache.TryAdd("pogtasty", new Emote { Code = "pogtasty", Id = "60e8c8b28ed8b373e4220299", ImageType = "png" });
            if (existing.Add("infrared")) Cache.TryAdd("infrared", new Emote { Code = "infrared", Id = "6208316306fd6a9f5be453d5", ImageType = "png" });
            if (existing.Add("sungorilla")) Cache.TryAdd("sungorilla", new Emote { Code = "sungorilla", Id = "61ff26f006fd6a9f5be389b6", ImageType = "png" });
            if (existing.Add("yott")) Cache.TryAdd("yott", new Emote { Code = "yott", Id = "61ff269b06fd6a9f5be389af", ImageType = "png" });
            if (existing.Add("khanvoy")) Cache.TryAdd("khanvoy", new Emote { Code = "khanvoy", Id = "6202972206fd6a9f5be3d3fd", ImageType = "png" });
            if (existing.Add("fez")) Cache.TryAdd("fez", new Emote { Code = "fez", Id = "58c30c9d2d1f490a92c85bf1", ImageType = "png" });
            if (existing.Add("fez2")) Cache.TryAdd("fez2", new Emote { Code = "fez2", Id = "55d20c6e42106105434fec4b", ImageType = "png" });
            if (existing.Add("coggers")) Cache.TryAdd("coggers", new Emote { Code = "coggers", Id = "61ad7b43002cdeedc21e66eb", ImageType = "png" });
            if (existing.Add("hazdance")) Cache.TryAdd("hazdance", new Emote { Code = "hazdance", Id = "612c08a1af28e956864adb86", ImageType = "png" });
            if (existing.Add("bonezone")) Cache.TryAdd("bonezone", new Emote { Code = "bonezone", Id = "5b6c5efadd8fb0185163bd4f", ImageType = "png" });
            if (existing.Add("hazillionaire")) Cache.TryAdd("hazillionaire", new Emote { Code = "hazillionaire", Id = "609aeea867644f1d67e84542", ImageType = "png" });
            if (existing.Add("hazyes")) Cache.TryAdd("hazyes", new Emote { Code = "hazyes", Id = "603937f27c74605395f34c99", ImageType = "png" });
            if (existing.Add("widehaz")) Cache.TryAdd("widehaz", new Emote { Code = "widehaz", Id = "609af4e767644f1d67e84589", ImageType = "png" });
            if (existing.Add("tssk")) Cache.TryAdd("tssk", new Emote { Code = "tssk", Id = "5fa1f87e1b017902db15aedd", ImageType = "png" });
            if (existing.Add("tankjam")) Cache.TryAdd("tankjam", new Emote { Code = "tankjam", Id = "5e7e2c338c0f5c3723aa1217", ImageType = "png" });
            if (existing.Add("duginrocket")) Cache.TryAdd("duginrocket", new Emote { Code = "duginrocket", Id = "620852ec06fd6a9f5be4569b", ImageType = "png" });
            if (existing.Add("salute")) Cache.TryAdd("salute", new Emote { Code = "salute", Id = "5fa688932d853564472cc7f2", ImageType = "png" });
            if (existing.Add("kkomrade")) Cache.TryAdd("kkomrade", new Emote { Code = "kkomrade", Id = "60df6c1e8ed8b373e421cb97", ImageType = "png" });
            if (existing.Add("mizkifmarch")) Cache.TryAdd("mizkifmarch", new Emote { Code = "mizkifmarch", Id = "5e1a2503bca2995f13fb3f76", ImageType = "png" });
            if (existing.Add("pepecowboy")) Cache.TryAdd("pepecowboy", new Emote { Code = "pepecowboy", Id = "60c5f579f8b3f62601c3d300", ImageType = "png" });
            if (existing.Add("krabspls")) Cache.TryAdd("krabspls", new Emote { Code = "krabspls", Id = "616f602a054a252a431fce3f", ImageType = "png" });
            if (existing.Add("peepoiran")) Cache.TryAdd("peepoiran", new Emote { Code = "peepoiran", Id = "6050ef72306b602acc59e1b3", ImageType = "png" });
            if (existing.Add("peepochina")) Cache.TryAdd("peepochina", new Emote { Code = "peepochina", Id = "63681b619013520589f59cb9", ImageType = "png" });
            if (existing.Add("peeporussia")) Cache.TryAdd("peeporussia", new Emote { Code = "peeporussia", Id = "5f67501129c50203e013a093", ImageType = "png" });
            if (existing.Add("sicklepls")) Cache.TryAdd("sicklepls", new Emote { Code = "sicklepls", Id = "56db0ea0d5d429963e27460f", ImageType = "png" });
            if (existing.Add("trolldespair")) Cache.TryAdd("trolldespair", new Emote { Code = "trolldespair", Id = "63d5c19ecf46f037c1935b47", ImageType = "png" });
            if (existing.Add("trollah")) Cache.TryAdd("trollah", new Emote { Code = "trollah", Id = "64177ba809065320f4a290dc", ImageType = "png" });
            if (existing.Add("trolllol")) Cache.TryAdd("trolllol", new Emote { Code = "trolllol", Id = "63ff98a4ec75d06c3f692848", ImageType = "png" });
            if (existing.Add("trollpsycho")) Cache.TryAdd("trollpsycho", new Emote { Code = "trollpsycho", Id = "601291a86c75a765d463f115", ImageType = "png" });
            if (existing.Add("trolled")) Cache.TryAdd("trolled", new Emote { Code = "trolled", Id = "62542c0d3c6f14b68844f62a", ImageType = "png" });
            if (existing.Add("aware")) Cache.TryAdd("aware", new Emote { Code = "aware", Id = "6151c623b63cc97ee6d39040", ImageType = "png" });
            if (existing.Add("amused")) Cache.TryAdd("amused", new Emote { Code = "amused", Id = "61e6e02e06fd6a9f5be12ffd", ImageType = "png" });
            if (existing.Add("trollmarx")) Cache.TryAdd("trollmarx", new Emote { Code = "trollmarx", Id = "61f9a20506fd6a9f5be30239", ImageType = "png" });
            if (existing.Add("trollpot")) Cache.TryAdd("trollpot", new Emote { Code = "trollpot", Id = "63e6d7787b3e63779e668fcd", ImageType = "png" });
            if (existing.Add("owlpipe")) Cache.TryAdd("owlpipe", new Emote { Code = "owlpipe", Id = "5f374042f93bbe5d717ee73f", ImageType = "png" });
            if (existing.Add("smoketime")) Cache.TryAdd("smoketime", new Emote { Code = "smoketime", Id = "5c86b32aa787200418a68742", ImageType = "png" });
            if (existing.Add("popcorntime")) Cache.TryAdd("popcorntime", new Emote { Code = "popcorntime", Id = "5ddad7a4e9fc805efbdbda61", ImageType = "png" });
            if (existing.Add("coffeetime")) Cache.TryAdd("coffeetime", new Emote { Code = "coffeetime", Id = "5f19ddc91ab9be446c4d5865", ImageType = "png" });
            if (existing.Add("watertime")) Cache.TryAdd("watertime", new Emote { Code = "watertime", Id = "5ea23f426c27013608bd148b", ImageType = "png" });
            if (existing.Add("pepesword")) Cache.TryAdd("pepesword", new Emote { Code = "pepesword", Id = "5ffb28e43dee85081e2cd59e", ImageType = "png" });
            if (existing.Add("steer")) Cache.TryAdd("steer", new Emote { Code = "steer", Id = "6333156eee60425d31b69d23", ImageType = "png" });
            if (existing.Add("magictime")) Cache.TryAdd("magictime", new Emote { Code = "magictime", Id = "5be4b149a550811484ecfade", ImageType = "png" });
            if (existing.Add("tomatotime")) Cache.TryAdd("tomatotime", new Emote { Code = "tomatotime", Id = "5eceba4e10aaa55e2946f227", ImageType = "png" });
            if (existing.Add("mask")) Cache.TryAdd("mask", new Emote { Code = "mask", Id = "5e76d399d6581c3724c0f0b8", ImageType = "png" });
            if (existing.Add("mictime")) Cache.TryAdd("mictime", new Emote { Code = "mictime", Id = "606ec8db39b5010444cfb2c4", ImageType = "png" });
            if (existing.Add("pianotime")) Cache.TryAdd("pianotime", new Emote { Code = "pianotime", Id = "5b4d2e45b7b52c3958c8f5cf", ImageType = "png" });
            if (existing.Add("drumstime")) Cache.TryAdd("drumstime", new Emote { Code = "drumstime", Id = "5e19c73e88e62a5f14dc45d0", ImageType = "png" });
            if (existing.Add("guitartime")) Cache.TryAdd("guitartime", new Emote { Code = "guitartime", Id = "576befd71f520d6039622f7e", ImageType = "png" });
            if (existing.Add("electricguitartime")) Cache.TryAdd("electricguitartime", new Emote { Code = "electricguitartime", Id = "5f87667297f70a4a9be8c520", ImageType = "png" });
            if (existing.Add("violintime")) Cache.TryAdd("violintime", new Emote { Code = "violintime", Id = "601eca1df4d51165feda1236", ImageType = "png" });
            if (existing.Add("trumpettime")) Cache.TryAdd("trumpettime", new Emote { Code = "trumpettime", Id = "5c05422c96129524f4d7d035", ImageType = "png" });
            if (existing.Add("trombonetime")) Cache.TryAdd("trombonetime", new Emote { Code = "trombonetime", Id = "606e3452fba15a03df2ca313", ImageType = "png" });
            if (existing.Add("saxtime")) Cache.TryAdd("saxtime", new Emote { Code = "saxtime", Id = "5cb4def7defb5a525926ba83", ImageType = "png" });
            if (existing.Add("flutetime")) Cache.TryAdd("flutetime", new Emote { Code = "flutetime", Id = "5e32cbb55e6f5751e76ca67c", ImageType = "png" });
            if (existing.Add("xar2edm")) Cache.TryAdd("xar2edm", new Emote { Code = "xar2edm", Id = "5b7e01fbe429f82909e0013a", ImageType = "png" });
            if (existing.Add("assadlul")) Cache.TryAdd("assadlul", new Emote { Code = "assadlul", Id = "5e20cf77bca2995f13fb9581", ImageType = "png" });
            if (existing.Add("khameneiwave")) Cache.TryAdd("khameneiwave", new Emote { Code = "khameneiwave", Id = "640130f7e1d9a8e7b2883c83", ImageType = "png" });
            if (existing.Add("kimsees")) Cache.TryAdd("kimsees", new Emote { Code = "kimsees", Id = "6401306be1d9a8e7b2883c46", ImageType = "png" });
            if (existing.Add("sing")) Cache.TryAdd("sing", new Emote { Code = "sing", Id = "6237dffe06fd6a9f5be79cbd", ImageType = "png" });
            if (existing.Add("pepedj")) Cache.TryAdd("pepedj", new Emote { Code = "pepedj", Id = "610250882d1eba5400d2347c", ImageType = "png" });
            if (existing.Add("cowjam")) Cache.TryAdd("cowjam", new Emote { Code = "cowjam", Id = "5f6ab4d59068f170aaed6b07", ImageType = "png" });
            if (existing.Add("zyzz")) Cache.TryAdd("zyzz", new Emote { Code = "zyzz", Id = "5fa13a5f40eb9502e223aeff", ImageType = "png" });
            if (existing.Add("rave")) Cache.TryAdd("rave", new Emote { Code = "rave", Id = "60bd9cc9f8b3f62601c39ed0", ImageType = "png" });
            if (existing.Add("lebronjam")) Cache.TryAdd("lebronjam", new Emote { Code = "lebronjam", Id = "60a819e767644f1d67e8a825", ImageType = "png" });
            if (existing.Add("lukashenkojam")) Cache.TryAdd("lukashenkojam", new Emote { Code = "lukashenkojam", Id = "5f3d823fb2efd65d77e85543", ImageType = "png" });
            if (existing.Add("trumppls")) Cache.TryAdd("trumppls", new Emote { Code = "trumppls", Id = "5f9963a71b017902db151d16", ImageType = "png" });
            if (existing.Add("alienpls")) Cache.TryAdd("alienpls", new Emote { Code = "alienpls", Id = "5805580c3d506fea7ee357d6", ImageType = "png" });
            if (existing.Add("kanyepls")) Cache.TryAdd("kanyepls", new Emote { Code = "kanyepls", Id = "5de54f10f6e95977b50e5c0a", ImageType = "png" });
            if (existing.Add("spongepls")) Cache.TryAdd("spongepls", new Emote { Code = "spongepls", Id = "5d9dd7391df66f68c80c9570", ImageType = "png" });
            if (existing.Add("patrickpls")) Cache.TryAdd("patrickpls", new Emote { Code = "patrickpls", Id = "6083bafb39b5010444d053a8", ImageType = "png" });
            if (existing.Add("rasputinpls")) Cache.TryAdd("rasputinpls", new Emote { Code = "rasputinpls", Id = "5e634f76d6581c3724c0022a", ImageType = "png" });
            if (existing.Add("cwalk")) Cache.TryAdd("cwalk", new Emote { Code = "cwalk", Id = "5c8e64111c49205b7d7d6e1c", ImageType = "png" });
            if (existing.Add("yallmind")) Cache.TryAdd("yallmind", new Emote { Code = "yallmind", Id = "5a867a6d50e8f52680c6e7ae", ImageType = "png" });
            if (existing.Add("abdulpls")) Cache.TryAdd("abdulpls", new Emote { Code = "abdulpls", Id = "59a4ea2865231102cde26e9c", ImageType = "png" });
            if (existing.Add("slavpls")) Cache.TryAdd("slavpls", new Emote { Code = "slavpls", Id = "60cc5c5bf8b3f62601c3fb0b", ImageType = "png" });
            if (existing.Add("triboom")) Cache.TryAdd("triboom", new Emote { Code = "triboom", Id = "5e30ef3861ff6b51e65239b8", ImageType = "png" });
            if (existing.Add("zzoomer")) Cache.TryAdd("zzoomer", new Emote { Code = "zzoomer", Id = "5d8b41c8d2458468c1f48d6e", ImageType = "png" });
            if (existing.Add("bboomer")) Cache.TryAdd("bboomer", new Emote { Code = "bboomer", Id = "5c447084f13c030e98f74f58", ImageType = "png" });
            if (existing.Add("mmao")) Cache.TryAdd("mmao", new Emote { Code = "mmao", Id = "6124ecd4af28e9568649d789", ImageType = "png" });
            if (existing.Add("hegelian")) Cache.TryAdd("hegelian", new Emote { Code = "hegelian", Id = "613fc8ef686f1c747a860bf5", ImageType = "png" });
            if (existing.Add("hyperdeng")) Cache.TryAdd("hyperdeng", new Emote { Code = "hyperdeng", Id = "62f458e2ecbd41815423d02d", ImageType = "png" });
            if (existing.Add("dprkek")) Cache.TryAdd("dprkek", new Emote { Code = "dprkek", Id = "61fd765306fd6a9f5be35fb7", ImageType = "png" });
            if (existing.Add("lysenko")) Cache.TryAdd("lysenko", new Emote { Code = "lysenko", Id = "63d8359d6a2e4d317b6c88ae", ImageType = "png" });
            if (existing.Add("jstalin")) Cache.TryAdd("jstalin", new Emote { Code = "jstalin", Id = "60393d127c74605395f34cd5", ImageType = "png" });
            if (existing.Add("vlenin")) Cache.TryAdd("vlenin", new Emote { Code = "vlenin", Id = "60393d717c74605395f34cda", ImageType = "png" });
            if (existing.Add("jacksoncigar")) Cache.TryAdd("jacksoncigar", new Emote { Code = "jacksoncigar", Id = "63d837136a2e4d317b6c88cb", ImageType = "png" });
            if (existing.Add("jacksonw")) Cache.TryAdd("jacksonw", new Emote { Code = "jacksonw", Id = "63e71f587b3e63779e6693ab", ImageType = "png" });
            if (existing.Add("jacksonchamp")) Cache.TryAdd("jacksonchamp", new Emote { Code = "jacksonchamp", Id = "63e7214c7b3e63779e6693d8", ImageType = "png" });
            if (existing.Add("putincall")) Cache.TryAdd("putincall", new Emote { Code = "putincall", Id = "5ed21a9810aaa55e2947338f", ImageType = "png" });
            if (existing.Add("dprkhat")) Cache.TryAdd("dprkhat", new Emote { Code = "dprkhat", Id = "63e201b6dc781fe9bd16e125", ImageType = "png" });
            if (existing.Add("zherkaweird")) Cache.TryAdd("zherkaweird", new Emote { Code = "zherkaweird", Id = "5c6dbef0bf34b0741944f87c", ImageType = "png" });
            if (existing.Add("flatearth")) Cache.TryAdd("flatearth", new Emote { Code = "flatearth", Id = "5f37a26aafb6965d6e7bc3b4", ImageType = "png" });
            if (existing.Add("happening")) Cache.TryAdd("happening", new Emote { Code = "happening", Id = "5f289d866f3782446602201d", ImageType = "png" });
            if (existing.Add("mongoljam")) Cache.TryAdd("mongoljam", new Emote { Code = "mongoljam", Id = "60032f4ba637883149c86006", ImageType = "png" });
            if (existing.Add("mongolpls")) Cache.TryAdd("mongolpls", new Emote { Code = "mongolpls", Id = "60079f3a8a320865dcf3131a", ImageType = "png" });
            if (existing.Add("putinwalk")) Cache.TryAdd("putinwalk", new Emote { Code = "putinwalk", Id = "5edd1989924aa35e32a73a25", ImageType = "png" });
            if (existing.Add("wideputin1")) Cache.TryAdd("wideputin1", new Emote { Code = "wideputin1", Id = "5ef647c051e3910deed60c21", ImageType = "png" });
            if (existing.Add("wideputin2")) Cache.TryAdd("wideputin2", new Emote { Code = "wideputin2", Id = "5ef647d951e3910deed60c23", ImageType = "png" });
            if (existing.Add("putinbear")) Cache.TryAdd("putinbear", new Emote { Code = "putinbear", Id = "5ff492ae661137047464f9fa", ImageType = "png" });
            if (existing.Add("joebiden")) Cache.TryAdd("joebiden", new Emote { Code = "joebiden", Id = "60528ea8306b602acc59ef12", ImageType = "png" });
            if (existing.Add("pepog")) Cache.TryAdd("pepog", new Emote { Code = "pepog", Id = "60590dc47493072efdeb29eb", ImageType = "png" });
            if (existing.Add("donowall")) Cache.TryAdd("donowall", new Emote { Code = "donowall", Id = "5efcd82551e3910deed68751", ImageType = "png" });
            if (existing.Add("muted")) Cache.TryAdd("muted", new Emote { Code = "muted", Id = "5a9a360c35035f0fd53689a0", ImageType = "png" });
            if (existing.Add("waytoodank")) Cache.TryAdd("waytoodank", new Emote { Code = "waytoodank", Id = "619528c654f3344f88060652", ImageType = "png" });
            if (existing.Add("earsbleed")) Cache.TryAdd("earsbleed", new Emote { Code = "earsbleed", Id = "5f073e6a73e8e20538d7ab9d", ImageType = "png" });
            if (existing.Add("klausschwab")) Cache.TryAdd("klausschwab", new Emote { Code = "klausschwab", Id = "62cdc0c6d991a3e26c1260db", ImageType = "png" });
            if (existing.Add("roach")) Cache.TryAdd("roach", new Emote { Code = "roach", Id = "5d61b1b14932b21d9c332f1b", ImageType = "png" });
            if (existing.Add("ukropig")) Cache.TryAdd("ukropig", new Emote { Code = "ukropig", Id = "63617c8ced98a03da0ce7b7b", ImageType = "png" });
            if (existing.Add("banderapig")) Cache.TryAdd("banderapig", new Emote { Code = "banderapig", Id = "63830869b9076d0aaebd2a23", ImageType = "png" });
            if (existing.Add("novax")) Cache.TryAdd("novax", new Emote { Code = "novax", Id = "6197c76454f3344f88065beb", ImageType = "png" });
            if (existing.Add("peepopoopoo")) Cache.TryAdd("peepopoopoo", new Emote { Code = "peepopoopoo", Id = "5c3427a55752683d16e409d1", ImageType = "png" });
            if (existing.Add("monke")) Cache.TryAdd("monke", new Emote { Code = "monke", Id = "603be3937c74605395f35fd6", ImageType = "png" });
            if (existing.Add("gulag")) Cache.TryAdd("gulag", new Emote { Code = "gulag", Id = "5e774ccfd112fc372574d6a1", ImageType = "png" });
            if (existing.Add("peepobox")) Cache.TryAdd("peepobox", new Emote { Code = "peepobox", Id = "5b9a383b6c095b77aed377e1", ImageType = "png" });
            if (existing.Add("peepobox2")) Cache.TryAdd("peepobox2", new Emote { Code = "peepobox2", Id = "5ba53bab8a8548129c5e1325", ImageType = "png" });
            if (existing.Add("chatting")) Cache.TryAdd("chatting", new Emote { Code = "chatting", Id = "60dce35c8ed8b373e421bd92", ImageType = "png" });
            if (existing.Add("chatting2")) Cache.TryAdd("chatting2", new Emote { Code = "chatting2", Id = "61eedf2b06fd6a9f5be1f8e5", ImageType = "png" });
            // SNIFFA also exists on 7TV; an imported BetterTTV mapping wins if present.
            if (existing.Add("SNIFFA")) Cache.TryAdd("SNIFFA", new Emote { Code = "SNIFFA", Id = "7tv-01GJ1ZE88G000AX3JVD75SVSSV", ImageType = "webp" });
            foreach (var emote in Cache.Values)
            {
                if (!CaseInsensitiveCache.TryAdd(emote.Code, emote))
                    CaseInsensitiveCache[emote.Code] = null; // ambiguous spelling
            }
            SortedCodeArray = Cache.Keys.Order().ToArray();
            Plugin.Log.Debug($"Loaded {SortedCodeArray.Length} BetterTTV emote codes.");
            lock (ImageGate)
            {
                if (!stopping) State = LoadingState.Done;
            }
        }
        catch (OperationCanceledException) when (Shutdown.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "BetterTTV cache wasn't initialized");
            lock (ImageGate)
            {
                if (!stopping)
                {
                    Cache.Clear();
                    CaseInsensitiveCache.Clear();
                    SortedCodeArray = [];
                    State = LoadingState.Unloaded;
                }
            }
        }
    }

    public static void Dispose()
    {
        RemoteEmoteLookup.Stop();
        lock (ImageGate)
        {
            stopping = true;
            Shutdown.Cancel();
            foreach (var emote in EmoteImages.Values)
                emote.InnerDispose();
            EmoteImages.Clear();
        }
    }

    public static bool Exists(string code)
    {
        return State is LoadingState.Done && Cache.ContainsKey(code);
    }

    internal static bool TryGetKnown(string code, out Emote emote)
    {
        emote = default;
        if (State != LoadingState.Done) return false;
        if (Cache.TryGetValue(code, out emote)) return true;
        if (CaseInsensitiveCache.TryGetValue(code, out var candidate) && candidate is { } match)
        {
            emote = match;
            return true;
        }
        return false;
    }

    public static bool IsAnimated(string code) =>
        State == LoadingState.Done && Cache.TryGetValue(code, out var emote) && emote.ImageType == "gif";

    public static EmoteBase? GetEmote(string code)
    {
        Emote emoteDetail;
        if (BeaconEmoji.TryRegular(code, out var regular))
            emoteDetail = new Emote { Code = code, Id = "twemoji-" + regular, ImageType = "png" };
        else if (code.StartsWith(BeaconEmoji.LookupPrefix, StringComparison.Ordinal))
        {
            var requested = code[BeaconEmoji.LookupPrefix.Length..];
            if (!TryGetKnown(requested, out emoteDetail) &&
                (!Plugin.Config.BeaconSearchUnknownEmotes ||
                 !RemoteEmoteLookup.TryGetResolved(requested, out emoteDetail)))
                return null;
        }
        else if (State is not LoadingState.Done || !Cache.TryGetValue(code, out emoteDetail))
            return null;

        lock (ImageGate)
        {
            if (stopping) return null;
            var now = Environment.TickCount64;
            if (EmoteImages.TryGetValue(emoteDetail.Id, out var emote))
            {
                emote.LastUse = now;
                if (!emote.BudgetDenied || now < emote.RetryAfter) return emote;
                // A denied reservation never published a texture.
                EmoteImages.Remove(emoteDetail.Id);
                emote.InnerDispose();
            }
            if (EmoteImages.Count >= MaxEntries) return null;
            try
            {
                EmoteBase created = emoteDetail.ImageType == "gif"
                    ? new ImGuiGif().Prepare(emoteDetail)
                    : new ImGuiEmote().Prepare(emoteDetail);
                created.LastUse = now;
                EmoteImages.Add(emoteDetail.Id, created);
                return created;
            }
            catch
            {
                Plugin.Log.Error("Failed to convert");
                return null;
            }
        }
    }

    public abstract class EmoteBase
    {
        public volatile bool Failed;
        public volatile bool IsLoaded;

        protected static void ReportLoadFailure(Emote emote, Exception ex)
        {
            if (ex is HttpRequestException { StatusCode: System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Gone })
            {
                Plugin.Log.Debug($"Emote {emote.Code} is unavailable upstream; showing text instead.");
                return;
            }
            Plugin.Log.Error(ex, $"Unable to load {emote.Code} with id {emote.Id}");
        }

        public volatile byte[] RawData = [];
        internal long LastUse;
        internal volatile bool BudgetDenied;
        internal long RetryAfter;
        protected readonly object Lifetime = new();
        protected volatile bool Disposed;
        protected long PublishedBytes;
        private string? cachePath;

        protected IDalamudTextureWrap? Texture;

        protected void DenyBudget()
        {
            RetryAfter = Environment.TickCount64 + 15000;
            BudgetDenied = true;
            Failed = true;
        }

        protected void CheckAlive()
        {
            Shutdown.Token.ThrowIfCancellationRequested();
            if (Disposed) throw new OperationCanceledException();
        }

        // Web requests use the disk cache instead of pinning every encoded image in RAM.
        internal async Task<byte[]> ReadEncodedAsync()
        {
            var raw = RawData;
            if (raw.Length != 0 && IsLoaded) return raw;
            var path = cachePath;
            if (!IsLoaded || path == null) return [];
            try
            {
                if (!File.Exists(path) || new FileInfo(path).Length > 8 * 1024 * 1024) return [];
                return await File.ReadAllBytesAsync(path, Shutdown.Token);
            }
            catch (IOException) { return []; }
            catch (UnauthorizedAccessException) { return []; }
            catch (OperationCanceledException) { return []; }
        }

        // Chat rows register exactly one layout item of the same size
        // whether a texture is ready or not. Animation changes pixels only.
        protected static void SubmitTexture(IDalamudTextureWrap? texture, Vector2 size, bool stableSlot)
        {
            if (!stableSlot)
            {
                if (texture != null) ImGui.Image(texture.Handle, size);
                return;
            }
            ImGui.Dummy(size);
            if (texture != null && ImGui.IsItemVisible())
                ImGui.GetWindowDrawList().AddImage(texture.Handle, ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        }

        public virtual void Draw(Vector2 size, bool stableSlot = false)
        {
            lock (Lifetime)
            {
                SubmitTexture(!Disposed && IsLoaded ? Texture : null, size, stableSlot);
            }
        }

        public async Task<byte[]> LoadAsync(Emote emote)
        {
            var dir = Path.Join(Plugin.Interface.ConfigDirectory.FullName, "EmoteCacheV1");
            Directory.CreateDirectory(dir);

            var filePath = Path.Join(dir, $"{emote.Id}.{emote.ImageType}");
            cachePath = filePath;
            if (File.Exists(filePath))
            {
                if (new FileInfo(filePath).Length > 8 * 1024 * 1024)
                    throw new InvalidDataException("Cached emote exceeds size limit.");
                RawData = await File.ReadAllBytesAsync(filePath, Shutdown.Token);
            }
            else
            {
                var regular = BeaconEmoji.TryRegular(emote.Code, out var file);
                var url = regular ? BeaconEmoji.ArtUrl + file + ".png" :
                    emote.Id == "7tv-01GJ1ZE88G000AX3JVD75SVSSV"
                        ? "https://cdn.7tv.app/emote/01GJ1ZE88G000AX3JVD75SVSSV/2x_static.webp"
                        : EmotePath.Format(emote.Id) + "." + emote.ImageType;
                using var content = await ServerCore.HttpClient.GetAsync(url, System.Net.Http.HttpCompletionOption.ResponseHeadersRead, Shutdown.Token);
                content.EnsureSuccessStatusCode();
                int limit = regular ? 128 * 1024 : 8 * 1024 * 1024;
                if (content.Content.Headers.ContentLength > limit) throw new InvalidDataException("Emote exceeds size limit.");
                await using var input = await content.Content.ReadAsStreamAsync(Shutdown.Token);
                using var output = new MemoryStream();
                var buffer = new byte[8192];
                int read;
                while ((read = await input.ReadAsync(buffer.AsMemory(), Shutdown.Token)) > 0)
                {
                    if (output.Length + read > limit) throw new InvalidDataException("Emote exceeds size limit.");
                    output.Write(buffer, 0, read);
                }
                RawData = output.ToArray();

                // A cancelled download must not leave a truncated final cache file.
                string tempPath = filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    await File.WriteAllBytesAsync(tempPath, RawData, Shutdown.Token);
                    Shutdown.Token.ThrowIfCancellationRequested();
                    File.Move(tempPath, filePath, overwrite: true);
                }
                finally
                {
                    try { File.Delete(tempPath); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }

            return RawData;
        }

        public abstract void InnerDispose();
    }

    public sealed class ImGuiEmote : EmoteBase
    {
        public ImGuiEmote Prepare(Emote emote)
        {
            Task.Run(() => Load(emote));
            return this;
        }

        private async Task Load(Emote emote)
        {
            bool entered = false;
            long reserved = 0;
            IDalamudTextureWrap? pending = null;
            try
            {
                await DecodeSlots.WaitAsync(Shutdown.Token);
                entered = true;
                CheckAlive();
                var image = await LoadAsync(emote);
                CheckAlive();
                if (image.Length <= 0)
                    throw new InvalidDataException("Emote image is empty.");

                // Validate decoded dimensions even for ordinary PNG/JPEG images.
                using (var validationStream = new MemoryStream(image, writable: false))
                using (var validation = SKCodec.Create(validationStream) ?? throw new InvalidDataException("Invalid emote image."))
                {
                    int w = validation.Info.Width, h = validation.Info.Height;
                    if (w <= 0 || h <= 0 || w > 512 || h > 512)
                        throw new InvalidDataException("Emote dimensions exceed the limit.");
                    long bytes = (long)w * h * 4;
                    if (!TryReserve(bytes)) { DenyBudget(); return; }
                    reserved = bytes;
                }

                // WIC on some Windows installations cannot decode WebP. Use
                // the existing SkiaSharp decoder and upload only the first frame.
                // This runs in the existing background loading task, not Draw().
                if (emote.ImageType == "webp" ||
                    (image.Length >= 12 && image.AsSpan(0, 4).SequenceEqual("RIFF"u8) &&
                     image.AsSpan(8, 4).SequenceEqual("WEBP"u8)))
                {
                    if (image.Length > 8 * 1024 * 1024)
                        throw new InvalidDataException("WebP exceeds encoded size limit.");
                    using var stream = new MemoryStream(image, writable: false);
                    using var codec = SKCodec.Create(stream) ?? throw new InvalidDataException("Invalid WebP emote.");
                    var width = codec.Info.Width;
                    var height = codec.Info.Height;
                    if (width <= 0 || height <= 0 || width > 512 || height > 512)
                        throw new InvalidDataException("WebP emote dimensions exceed the limit.");
                    var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
                    using var bitmap = new SKBitmap(info);
                    bitmap.Erase(SKColors.Transparent);
                    var result = codec.GetPixels(info, bitmap.GetPixels(), bitmap.RowBytes, new SKCodecOptions(0, -1));
                    if (result != SKCodecResult.Success)
                        throw new InvalidDataException($"WebP first frame: {result}");
                    var buffer = new byte[checked(width * height * 4)];
                    for (var y = 0; y < height; y++)
                        Marshal.Copy(IntPtr.Add(bitmap.GetPixels(), y * bitmap.RowBytes), buffer, y * width * 4, width * 4);
                    CheckAlive();
                    pending = await Plugin.TextureProvider.CreateFromRawAsync(RawImageSpecification.Rgba32(width, height), buffer);
                }
                else
                {
                    CheckAlive();
                    pending = await Plugin.TextureProvider.CreateFromImageAsync(image);
                }
                lock (Lifetime)
                {
                    if (Disposed) return;
                    Texture = pending;
                    pending = null;
                    PublishedBytes = reserved;
                    reserved = 0;
                    IsLoaded = true;
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Failed = true;
                ReportLoadFailure(emote, ex);
            }
            finally
            {
                pending?.Dispose();
                Release(reserved);
                RawData = [];
                if (entered) DecodeSlots.Release();
            }
        }

        public override void InnerDispose()
        {
            lock (Lifetime)
            {
                Disposed = true;
                IsLoaded = false;
                Texture?.Dispose();
                Texture = null;
                Release(PublishedBytes);
                PublishedBytes = 0;
            }
        }
    }

    public sealed class ImGuiGif : EmoteBase
    {
        private List<(IDalamudTextureWrap Texture, float Delay)> Frames = [];
        private float FrameTimer;
        private int CurrentFrame;
        private ulong GlobalFrameCount = ulong.MaxValue;
        private int DisplayFrame;

        public override void Draw(Vector2 size, bool stableSlot = false)
        {
            lock (Lifetime)
            {
                if (Disposed || !IsLoaded || Frames.Count == 0)
                {
                    SubmitTexture(null, size, stableSlot);
                    return;
                }

                ulong frameCount = Plugin.Interface.UiBuilder.FrameCount;
                if (GlobalFrameCount != frameCount)
                {
                    GlobalFrameCount = frameCount;
                    if (CurrentFrame >= Frames.Count)
                    {
                        CurrentFrame = 0;
                        FrameTimer = -1f;
                    }
                    // All instances of an emote in this UI frame use the
                    // same texture, even across the main chat and PMs.
                    DisplayFrame = CurrentFrame;
                    if (FrameTimer <= 0f)
                        FrameTimer = Frames[DisplayFrame].Delay;
                    FrameTimer -= ImGui.GetIO().DeltaTime;
                    if (FrameTimer <= 0f)
                        CurrentFrame++;
                }

                SubmitTexture(Frames[DisplayFrame].Texture, size, stableSlot);
            }
        }

        public override void InnerDispose()
        {
            lock (Lifetime)
            {
                Disposed = true;
                IsLoaded = false;
                Frames.ForEach(f => f.Texture.Dispose());
                Frames.Clear();
                Release(PublishedBytes);
                PublishedBytes = 0;
            }
        }

        public ImGuiGif Prepare(Emote emote)
        {
            Task.Run(() => Load(emote));
            return this;
        }

        private async Task Load(Emote emote)
        {
            var frames = new List<(IDalamudTextureWrap Texture, float Delay)>();
            bool entered = false;
            long reserved = 0;
            try
            {
                await DecodeSlots.WaitAsync(Shutdown.Token);
                entered = true;
                CheckAlive();
                var image = await LoadAsync(emote);
                CheckAlive();
                if (image.Length == 0 || image.Length > 8 * 1024 * 1024)
                    throw new InvalidDataException("GIF exceeds encoded size limit or is empty.");

                using var ms = new MemoryStream(image, writable: false);
                using var codec = SKCodec.Create(ms) ?? throw new InvalidDataException("Invalid GIF image.");
                if (codec.EncodedFormat != SKEncodedImageFormat.Gif)
                    throw new InvalidDataException("Expected a GIF emote.");
                var width = codec.Info.Width;
                var height = codec.Info.Height;
                if (width <= 0 || height <= 0 || width > 512 || height > 512)
                    throw new InvalidDataException("GIF emote dimensions exceed the limit.");
                var count = codec.FrameCount;
                if (count <= 0 || count > 240 || (long)width * height * count > 16_777_216)
                    throw new InvalidDataException("GIF emote exceeds the frame budget.");

                long bytes = (long)width * height * count * 4;
                if (!TryReserve(bytes)) { DenyBudget(); return; }
                reserved = bytes;
                var frameInfo = codec.FrameInfo;
                var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
                using var bitmap = new SKBitmap(info);
                for (var i = 0; i < count; i++)
                {
                    CheckAlive();
                    // Decode each frame from a clean buffer. No prior frame is supplied,
                    // so the codec is responsible for GIF disposal and compositing.
                    bitmap.Erase(SKColors.Transparent);
                    var result = codec.GetPixels(info, bitmap.GetPixels(), bitmap.RowBytes, new SKCodecOptions(i, -1));
                    if (result != SKCodecResult.Success)
                        throw new InvalidDataException($"GIF frame {i}: {result}");
                    var buffer = new byte[checked(width * height * 4)];
                    for (var y = 0; y < height; y++)
                        Marshal.Copy(IntPtr.Add(bitmap.GetPixels(), y * bitmap.RowBytes), buffer, y * width * 4, width * 4);
                    var delay = i < frameInfo.Length ? frameInfo[i].Duration / 1000f : 0.1f;
                    if (delay < 0.02f)
                        delay = 0.1f;
                    var texture = await Plugin.TextureProvider.CreateFromRawAsync(RawImageSpecification.Rgba32(width, height), buffer);
                    frames.Add((texture, delay));
                }

                lock (Lifetime)
                {
                    if (Disposed) return;
                    Frames = frames;
                    frames = [];
                    PublishedBytes = reserved;
                    reserved = 0;
                    IsLoaded = true;
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Failed = true;
                ReportLoadFailure(emote, ex);
            }
            finally
            {
                foreach (var frame in frames)
                    frame.Texture.Dispose();
                Release(reserved);
                RawData = [];
                if (entered) DecodeSlots.Release();
            }
        }
    }
}
