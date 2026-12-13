using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using ChatTwo.Http;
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

    public static string[] SortedCodeArray = [];

    internal readonly record struct DiagnosticSnapshot(int Entries, int Loaded, int Animated,
        int Failed, long EncodedBytes);

    // Called only from the settings UI on explicit refresh. Image entries are
    // created on the rendering thread; workers publish flags and byte arrays.
    // No texture calls, downloads, evictions, decoding or disk access.
    internal static DiagnosticSnapshot GetDiagnosticSnapshot()
    {
        int loaded = 0, animated = 0, failed = 0;
        long bytes = 0;
        foreach (var image in EmoteImages.Values)
        {
            if (image.IsLoaded) loaded++;
            if (image is ImGuiGif) animated++;
            if (image.Failed) failed++;
            bytes += image.RawData.LongLength;
        }
        return new DiagnosticSnapshot(EmoteImages.Count, loaded, animated, failed, bytes);
    }

    public static async Task LoadData()
    {
        if (State is not LoadingState.Unloaded)
            return;

        State = LoadingState.Loading;
        try
        {
            // The bundled/local catalogue must remain available when the
            // optional global network request fails.
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                using var global = await ServerCore.HttpClient.GetAsync(GlobalEmotes, timeout.Token);
                global.EnsureSuccessStatusCode();
                var globalList = await global.Content.ReadAsStringAsync(timeout.Token);
                foreach (var emote in JsonSerializer.Deserialize<Emote[]>(globalList) ?? [])
                    if (!NotWorking.Contains(emote.Code) && !MissingAssetIds.Contains(emote.Id))
                        Cache.TryAdd(emote.Code, emote);
            }
            catch (Exception ex) { Plugin.Log.Debug("BetterTTV global catalogue unavailable: " + ex.GetType().Name); }

            var jsonString = await File.ReadAllTextAsync(Path.Combine(Plugin.Interface.AssemblyLocation.Directory!.FullName, "SharedEmoteList.json"));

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
            foreach (var emote in Cache.Values)
            {
                if (!CaseInsensitiveCache.TryAdd(emote.Code, emote))
                    CaseInsensitiveCache[emote.Code] = null; // ambiguous spelling
            }
            SortedCodeArray = Cache.Keys.Order().ToArray();
            Plugin.Log.Debug($"Loaded {SortedCodeArray.Length} BetterTTV emote codes.");
            State = LoadingState.Done;
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "BetterTTV cache wasn't initialized");
        }
    }

    public static void Dispose()
    {
        RemoteEmoteLookup.Stop();
        foreach (var emote in EmoteImages.Values)
            emote.InnerDispose();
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

        if (EmoteImages.TryGetValue(emoteDetail.Id, out var emote))
            return emote;

        try
        {
            if (emoteDetail.ImageType == "gif")
            {
                var animatedEmote = new ImGuiGif().Prepare(emoteDetail);
                EmoteImages.Add(emoteDetail.Id, animatedEmote);
                return animatedEmote;
            }

            var staticEmote = new ImGuiEmote().Prepare(emoteDetail);
            EmoteImages.Add(emoteDetail.Id, staticEmote);

            return staticEmote;
        }
        catch
        {
            Plugin.Log.Error("Failed to convert");
            return null;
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

        public byte[] RawData = [];

        protected IDalamudTextureWrap? Texture;

        public virtual void Draw(Vector2 size)
        {
            ImGui.Image(Texture!.Handle, size);
        }

        public async Task<byte[]> LoadAsync(Emote emote)
        {
            var dir = Path.Join(Plugin.Interface.ConfigDirectory.FullName, "EmoteCacheV1");
            Directory.CreateDirectory(dir);

            var filePath = Path.Join(dir, $"{emote.Id}.{emote.ImageType}");
            if (File.Exists(filePath))
            {
                RawData = await File.ReadAllBytesAsync(filePath);
            }
            else
            {
                var regular = BeaconEmoji.TryRegular(emote.Code, out var file);
                var url = regular ? BeaconEmoji.ArtUrl + file + ".png" : EmotePath.Format(emote.Id) + "." + emote.ImageType;
                using var content = await ServerCore.HttpClient.GetAsync(url, System.Net.Http.HttpCompletionOption.ResponseHeadersRead);
                content.EnsureSuccessStatusCode();
                int limit = regular ? 128 * 1024 : 8 * 1024 * 1024;
                if (content.Content.Headers.ContentLength > limit) throw new InvalidDataException("Emote exceeds size limit.");
                await using var input = await content.Content.ReadAsStreamAsync();
                using var output = new MemoryStream();
                var buffer = new byte[8192];
                int read;
                while ((read = await input.ReadAsync(buffer)) > 0)
                {
                    if (output.Length + read > limit) throw new InvalidDataException("Emote exceeds size limit.");
                    output.Write(buffer, 0, read);
                }
                RawData = output.ToArray();

                await using var stream = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.Read);
                stream.Write(RawData, 0, RawData.Length);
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

        private async void Load(Emote emote)
        {
            try
            {
                var image = await LoadAsync(emote);
                if (image.Length <= 0)
                    throw new InvalidDataException("Emote image is empty.");

                Texture = await Plugin.TextureProvider.CreateFromImageAsync(image);
                IsLoaded = true;
            }
            catch (Exception ex)
            {
                Failed = true;
                ReportLoadFailure(emote, ex);
            }
        }

        public override void InnerDispose()
        {
            Texture?.Dispose();
        }
    }

    public sealed class ImGuiGif : EmoteBase
    {
        private List<(IDalamudTextureWrap Texture, float Delay)> Frames = [];
        private float FrameTimer;
        private int CurrentFrame;
        private ulong GlobalFrameCount;

        public override void Draw(Vector2 size)
        {
            if (Frames.Count == 0)
                return;

            if (CurrentFrame >= Frames.Count)
            {
                CurrentFrame = 0;
                FrameTimer = -1f;
            }

            var frame = Frames[CurrentFrame];
            if (FrameTimer <= 0.0f)
                FrameTimer = frame.Delay;

            ImGui.Image(frame.Texture.Handle, size);

            if (GlobalFrameCount == Plugin.Interface.UiBuilder.FrameCount)
                return;

            GlobalFrameCount = Plugin.Interface.UiBuilder.FrameCount;

            FrameTimer -= ImGui.GetIO().DeltaTime;
            if (FrameTimer <= 0f)
                CurrentFrame++;
        }

        public override void InnerDispose()
        {
            Frames.ForEach(f => f.Texture.Dispose());
            Frames.Clear();
        }

        public ImGuiGif Prepare(Emote emote)
        {
            Task.Run(() => Load(emote));
            return this;
        }

        private async void Load(Emote emote)
        {
            var frames = new List<(IDalamudTextureWrap Texture, float Delay)>();
            try
            {
                var image = await LoadAsync(emote);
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

                var frameInfo = codec.FrameInfo;
                var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
                using var bitmap = new SKBitmap(info);
                for (var i = 0; i < count; i++)
                {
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

                Frames = frames;
                IsLoaded = true;
            }
            catch (Exception ex)
            {
                foreach (var frame in frames)
                    frame.Texture.Dispose();
                Failed = true;
                ReportLoadFailure(emote, ex);
            }
        }
    }
}
