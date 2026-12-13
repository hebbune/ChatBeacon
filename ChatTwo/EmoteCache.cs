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
            using var global = await ServerCore.HttpClient.GetAsync(GlobalEmotes);
            global.EnsureSuccessStatusCode();
            var globalList = await global.Content.ReadAsStringAsync();

            foreach (var emote in JsonSerializer.Deserialize<Emote[]>(globalList)!)
                if (!NotWorking.Contains(emote.Code) && !MissingAssetIds.Contains(emote.Id))
                    Cache.TryAdd(emote.Code, emote);

            var jsonString = await File.ReadAllTextAsync(Path.Combine(Plugin.Interface.AssemblyLocation.Directory!.FullName, "SharedEmoteList.json"));

            foreach (var emote in JsonSerializer.Deserialize<Emote[]>(jsonString)!)
                if (!NotWorking.Contains(emote.Code) && !MissingAssetIds.Contains(emote.Id))
                    Cache.TryAdd(emote.Code, emote);

            // Common shared emote missing from our bundled snapshot. Use the
            // existing CDN image path, without depending on the search API.
            Cache.TryAdd("PepeLaugh", new Emote
            {
                Code = "PepeLaugh", Id = "5c548025009a2e73916b3a37", ImageType = "png"
            });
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
                var url = regular ? BeaconEmoji.ArtUrl + file + ".png" : EmotePath.Format(emote.Id);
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
