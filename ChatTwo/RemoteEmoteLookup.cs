using System.Collections.Concurrent;
using System.Net.Http;
using System.Text.Json;

namespace ChatTwo;

/// <summary>Bounded, opt-in discovery of explicit BetterTTV shortcodes.
/// No HTTP, JSON parsing or image decoding runs on the UI thread.</summary>
internal static class RemoteEmoteLookup
{
    private const int MaxNames = 64;
    private const int MaxResponseBytes = 256 * 1024;
    private static readonly ConcurrentDictionary<string, Entry> Entries = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object Admission = new();
    private static readonly SemaphoreSlim Serial = new(1, 1);
    private static readonly CancellationTokenSource Lifetime = new();
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(12) };
    private static volatile bool AccessDenied;
    private static volatile string LastStatus = "No requests yet";
    internal static string Status => LastStatus;

    private sealed record Result(EmoteCache.Emote Emote);
    private sealed class Entry
    {
        public volatile Result? Found;
    }

    internal static bool IsValidCode(string code) =>
        code.Length is > 0 and <= 80 && code.Any(char.IsAsciiLetter) &&
        code.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-');

    internal static bool TryGetResolved(string code, out EmoteCache.Emote emote)
    {
        if (Entries.TryGetValue(code, out var entry) && entry.Found is { } found)
        {
            emote = found.Emote;
            return true;
        }
        emote = default;
        return false;
    }

    internal static bool TryResolve(string code, out EmoteCache.Emote emote)
    {
        if (TryGetResolved(code, out emote)) return true;
        if (Entries.ContainsKey(code) || Entries.Count >= MaxNames || Lifetime.IsCancellationRequested || AccessDenied ||
            !IsValidCode(code)) return false;
        // Only first encounters take this lock; the worker never holds it.
        lock (Admission)
        {
            if (Entries.Count >= MaxNames || Entries.ContainsKey(code) || Lifetime.IsCancellationRequested || AccessDenied)
                return false;
            var entry = new Entry();
            Entries[code] = entry;
            LastStatus = "Lookup queued";
            _ = Task.Run(() => Search(code, entry));
        }
        return false;
    }

    private static async Task Search(string code, Entry entry)
    {
        var token = Lifetime.Token;
        try
        {
            await Serial.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (!Plugin.Config.BeaconSearchUnknownEmotes || !Plugin.Config.ShowEmotes || AccessDenied) return;
                LastStatus = "Contacting BetterTTV";
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(12));
                var ct = timeout.Token;
                using var response = await Client.GetAsync(
                    "https://api.betterttv.net/3/emotes/shared/search?query=" + Uri.EscapeDataString(code) + "&limit=100",
                    HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    int status = (int)response.StatusCode;
                    if (status is 401 or 403 or 429) AccessDenied = true;
                    LastStatus = $"BetterTTV HTTP {status}" + (AccessDenied ? " — searches paused until reload" : "");
                    return;
                }
                if (response.Content.Headers.ContentLength > MaxResponseBytes)
                {
                    LastStatus = "Response exceeded size limit";
                    return;
                }
                await using var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                using var output = new MemoryStream();
                var buffer = new byte[8192];
                int read;
                while ((read = await input.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false)) != 0)
                {
                    if (output.Length + read > MaxResponseBytes)
                    {
                        LastStatus = "Response exceeded size limit";
                        return;
                    }
                    output.Write(buffer, 0, read);
                }
                var matches = JsonSerializer.Deserialize<EmoteCache.Emote[]>(output.ToArray()) ?? [];
                var valid = matches.Where(x =>
                    x.Id is { Length: 24 } && x.Id.All(Uri.IsHexDigit) &&
                    x.ImageType is "png" or "gif" or "webp" &&
                    string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase));
                var match = valid.OrderByDescending(x => string.Equals(x.Code, code, StringComparison.Ordinal)).FirstOrDefault();
                if (!string.IsNullOrEmpty(match.Id) && !token.IsCancellationRequested)
                {
                    entry.Found = new Result(match);
                    LastStatus = "Exact emote found";
                }
                else LastStatus = "No exact emote found";
            }
            finally
            {
                // Pace successes, misses and errors alike. Always release on unload.
                try { await Task.Delay(1000, token).ConfigureAwait(false); }
                finally { Serial.Release(); }
            }
        }
        catch (OperationCanceledException)
        {
            if (!token.IsCancellationRequested) LastStatus = "Lookup timed out";
        }
        catch (Exception ex)
        {
            // No private shortcode text or URL in diagnostics.
            LastStatus = "Lookup failed (" + ex.GetType().Name + ")";
        }
    }

    internal static void Stop()
    {
        Lifetime.Cancel();
        Client.Dispose();
    }
}
