using System.Threading.Channels;
using System.Numerics;
using System.Globalization;
using System.Text;

namespace ChatTwo.Util;

// Pure policy shared by the game plugin and the standalone regression runner.
internal enum DraftInsertion { Append, Duplicate, Full }
internal static class RegressionPolicy
{
    internal static bool PointInPreview(Vector2 point, Vector2 min, Vector2 max) =>
        max.X > min.X && max.Y > min.Y && point.X >= min.X && point.X < max.X &&
        point.Y >= min.Y && point.Y < max.Y;

    internal static int NormalizeLinkPreviewMode(int mode) => mode is >= 0 and <= 2 ? mode : 0;

    internal static string PreviewLabel(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        // URI hosts are ASCII (IdnHost), and a bounded label prevents huge overlays.
        return value.Length <= 64 ? value : value[..61] + "...";
    }

    // Anchor to the hovered link. Prefer below, flip above near the
    // viewport edge, then clamp both axes (including oversized previews).
    internal static Vector2 PlaceLinkPreview(Vector2 anchorMin, Vector2 anchorMax, Vector2 size,
        Vector2 viewportPos, Vector2 viewportSize, float gap, float margin)
    {
        var min = viewportPos + new Vector2(margin);
        var max = Vector2.Max(min, viewportPos + viewportSize - size - new Vector2(margin));
        float y = anchorMax.Y + gap;
        float above = anchorMin.Y - gap - size.Y;
        if (y > max.Y && (above >= min.Y || anchorMin.Y - min.Y > viewportPos.Y + viewportSize.Y - margin - anchorMax.Y))
            y = above;
        return Vector2.Clamp(new Vector2(anchorMin.X, y), min, max);
    }

    internal const int PrivatePageSize = 200;
    internal const int PrivatePageStep = 100;

    internal static DraftInsertion LocationInsertion(string draft, string text, int bufferSize)
    {
        if (text.Length == 0 || draft.Contains(text, StringComparison.Ordinal))
            return DraftInsertion.Duplicate;
        return (long)Encoding.UTF8.GetByteCount(draft) + Encoding.UTF8.GetByteCount(text) >= bufferSize
            ? DraftInsertion.Full : DraftInsertion.Append;
    }

    internal static int HistoryFirst(int count, int limit) =>
        Math.Max(0, count - Math.Clamp(limit, 1, 10000));

    internal static int PageStart(int first, int end) => Math.Max(first, end - PrivatePageSize);

    internal static int NextPageEnd(int first, int end, int count, bool older) =>
        older ? Math.Min(count, Math.Max(first + PrivatePageSize, end - PrivatePageStep)) :
            Math.Min(count, end + PrivatePageStep);

    // Resolve the same pinned page in both chat renderers without copying
    // messages or allocating per-row state. The hint is only an optimization:
    // pruning, incoming messages and history merges may move the pinned ID.
    internal static (int First, int Start, int End, Guid? Pin, int Hint) ResolveHistoryPage<T>(
        IReadOnlyList<T> rows, int limit, Guid? pin, int hint, Func<T, Guid> id)
    {
        int count = rows.Count;
        int first = HistoryFirst(count, limit);
        int end = count;
        if (pin is Guid pinned)
        {
            int found = -1;
            hint = Math.Clamp(hint, first, count);
            for (int delta = 0; delta <= 8 && found < 0; delta++)
            {
                int left = hint - delta, right = hint + delta;
                if (left >= first && left < count && id(rows[left]) == pinned) found = left;
                else if (right >= first && right < count && id(rows[right]) == pinned) found = right;
            }
            if (found < 0)
                for (int i = first; i < count; i++)
                    if (id(rows[i]) == pinned) { found = i; break; }
            end = found >= 0 ? found + 1 : Math.Min(count, first + PrivatePageSize);
        }

        return (first, PageStart(first, end), end, end < count ? id(rows[end - 1]) : null, end - 1);
    }

    // A layout change or zero scroll range alone must never turn a page.
    internal static (bool Older, bool Newer) HistoryScrollIntent(bool initialized, bool restoring, bool settling,
        bool canOlder, bool canNewer, bool atTop, bool atBottom, float wheel, bool draggingScrollbar,
        bool movedToTop, bool movedToBottom)
    {
        bool ready = initialized && !restoring && !settling;
        bool older = ready && canOlder && atTop && (wheel > 0f || (draggingScrollbar && movedToTop));
        bool newer = !older && ready && canNewer && atBottom && (wheel < 0f || (draggingScrollbar && movedToBottom));
        return (older, newer);
    }

    internal static bool ShouldPulse(bool enabled, bool untilRead, long now, long last) =>
        enabled && last > 0 && now >= last && (untilRead || now - last < 4000);

    internal static (int Start, int End) SelectionIntersection(int anchor, int endpoint, int segmentStart, int segmentEnd) =>
        (Math.Max(Math.Min(anchor, endpoint), segmentStart), Math.Min(Math.Max(anchor, endpoint), segmentEnd));

    internal static bool PickerInputsMatch(bool previousRegular, bool regular, string previousFilter, string filter,
        string[]? previousCatalogue, string[]? catalogue, HashSet<string>? previousBlocked, HashSet<string> blocked) =>
        previousRegular == regular && string.Equals(previousFilter, filter, StringComparison.OrdinalIgnoreCase) &&
        ReferenceEquals(previousCatalogue, catalogue) && previousBlocked != null &&
        ReferenceEquals(previousBlocked.Comparer, blocked.Comparer) && previousBlocked.SetEquals(blocked);

    internal static int CompareHistory(DateTimeOffset leftDate, Guid leftId, DateTimeOffset rightDate, Guid rightId)
    {
        int byDate = leftDate.ToUnixTimeMilliseconds().CompareTo(rightDate.ToUnixTimeMilliseconds());
        return byDate != 0 ? byDate : leftId.CompareTo(rightId);
    }

    internal static int PruneCount(int count, int max) => Math.Max(0, count - Math.Max(0, max));

    internal static bool IsLiveSession(ulong receiver, ulong current, int captured, int generation, bool loggedIn) =>
        loggedIn && receiver != 0 && receiver == current && captured == generation;

    internal static int TextElementBoundary(string text, int offset)
    {
        offset = Math.Clamp(offset, 0, text.Length);
        if (offset == 0 || offset == text.Length) return offset;
        int[] starts = StringInfo.ParseCombiningCharacters(text);
        int index = Array.BinarySearch(starts, offset);
        return index >= 0 ? starts[index] : starts[Math.Max(0, ~index - 1)];
    }

    internal static bool CanReserveTexture(long current, long bytes, long budget) =>
        current >= 0 && current <= budget && bytes > 0 && bytes <= budget - current;
}


// A small frame-locality cache: a full cache discards old entries rather than
// pinning arbitrary chat history for the lifetime of a plugin instance.
internal sealed class BoundedRenderCache<TKey, TValue>(int capacity) where TKey : notnull
{
    private readonly Dictionary<TKey, TValue> entries = new();
    internal int Count => entries.Count;
    internal bool TryGet(TKey key, out TValue value) => entries.TryGetValue(key, out value!);
    internal void Store(TKey key, TValue value)
    {
        if (capacity <= 0) return;
        if (entries.Count >= capacity && !entries.ContainsKey(key)) entries.Clear();
        entries[key] = value;
    }
    internal void Clear() => entries.Clear();
}

// Single asynchronous consumer, multiple producers. The caller chooses how
// to handle a full queue; TryWrite never waits or silently drops entries.
internal sealed class BoundedEventQueue<T>
{
    private readonly Channel<T> channel;
    internal BoundedEventQueue(int capacity)
    {
        channel = Channel.CreateBounded<T>(new BoundedChannelOptions(capacity)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait,
            AllowSynchronousContinuations = false
        });
    }
    internal bool TryWrite(T value) => channel.Writer.TryWrite(value);
    internal void Complete() => channel.Writer.TryComplete();
    internal IAsyncEnumerable<T> ReadAllAsync(CancellationToken token) => channel.Reader.ReadAllAsync(token);
}


// Only one candidate can request rich tooltip work per UI frame.
internal sealed class HoverDwell<T>(long delayMs) where T : class
{
    private T? target;
    private ulong lastFrame, consumedFrame = ulong.MaxValue;
    private long since;
    internal void Reset()
    {
        target = null;
        consumedFrame = ulong.MaxValue;
        lastFrame = 0;
        since = 0;
    }
    internal void Observe(T value, ulong frame, long now)
    {
        if (!ReferenceEquals(target, value) || frame < lastFrame || frame - lastFrame > 1 || now < since)
            since = now;
        target = value;
        lastFrame = frame;
    }
    internal T? Take(ulong frame, long now)
    {
        if (target == null || frame != lastFrame)
        {
            target = null;
            return null;
        }
        if (consumedFrame == frame || now < since || now - since < delayMs) return null;
        consumedFrame = frame;
        return target;
    }
}
