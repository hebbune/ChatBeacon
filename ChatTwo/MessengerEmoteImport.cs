using System.Text.Json;

namespace ChatTwo;

/// <summary>Explicit local import of Messenger's public emote identifiers.
/// No network requests, chat history access, or copying its private settings.</summary>
internal static class MessengerEmoteImport
{
    private const int MaxBytes = 4 * 1024 * 1024;
    private const int MaxEntries = 10000;
    private const string SavedName = "MessengerEmoteCatalog.json";
    private static int running;
    private static volatile string status = "No local import requested.";
    internal static string Status => status;

    private static bool Valid(EmoteCache.Emote e) =>
        e.Code is not null && RemoteEmoteLookup.IsValidCode(e.Code) &&
        e.Id is { Length: 24 } && e.Id.All(Uri.IsHexDigit) &&
        e.ImageType is "png" or "gif" or "webp";

    internal static EmoteCache.Emote[] LoadSaved(string directory)
    {
        try
        {
            var path = Path.Combine(directory, SavedName);
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > MaxBytes) return [];
            return (JsonSerializer.Deserialize<EmoteCache.Emote[]>(File.ReadAllText(path)) ?? [])
                .Where(Valid).Take(MaxEntries).ToArray();
        }
        catch (Exception) { return []; }
    }

    internal static void Begin(string directory)
    {
        if (Interlocked.Exchange(ref running, 1) != 0) return;
        status = "Importing locally...";
        _ = Task.Run(() =>
        {
            try
            {
                var parent = Directory.GetParent(directory);
                var path = Path.Combine(parent?.FullName ?? directory, "Messenger.json");
                var info = new FileInfo(path);
                if (!info.Exists) { status = "Messenger.json not found in pluginConfigs."; return; }
                if (info.Length > MaxBytes) { status = "Messenger configuration too large."; return; }
                using var document = JsonDocument.Parse(File.ReadAllText(path));
                var root = document.RootElement;
                var results = new Dictionary<string, EmoteCache.Emote>(StringComparer.OrdinalIgnoreCase);
                foreach (var name in new[] { "StaticBetterTTVEmojiCache", "DynamicBetterTTVEmojiCache" })
                {
                    if (!root.TryGetProperty(name, out var entries) || entries.ValueKind != JsonValueKind.Object)
                        continue;
                    foreach (var entry in entries.EnumerateObject())
                    {
                        if (entry.Value.ValueKind != JsonValueKind.String) continue;
                        var filename = entry.Value.GetString() ?? "";
                        var dot = filename.LastIndexOf('.');
                        if (dot != 24) continue;
                        var e = new EmoteCache.Emote { Code = entry.Name, Id = filename[..dot], ImageType = filename[(dot + 1)..] };
                        if (Valid(e) && (results.Count < MaxEntries || results.ContainsKey(e.Code)))
                            results[e.Code] = e;
                    }
                }
                if (results.Count == 0) { status = "No valid BetterTTV entries found; previous import retained."; return; }
                Directory.CreateDirectory(directory);
                var dest = Path.Combine(directory, SavedName);
                var temp = dest + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(results.Values));
                File.Move(temp, dest, overwrite: true);
                status = $"Imported {results.Count} names. Reload ChatBeacon to apply.";
            }
            catch (Exception ex) { status = "Import failed (" + ex.GetType().Name + ")."; }
            finally { Interlocked.Exchange(ref running, 0); }
        });
    }
}
