using System.Text;

namespace ChatTwo.Util;

// Pure policy shared by the game plugin and the standalone regression runner.
internal enum DraftInsertion { Append, Duplicate, Full }
internal static class RegressionPolicy
{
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

    internal static bool ShouldPulse(bool enabled, bool untilRead, long now, long last) =>
        enabled && last > 0 && now >= last && (untilRead || now - last < 4000);

    internal static (int Start, int End) SelectionIntersection(int anchor, int endpoint, int segmentStart, int segmentEnd) =>
        (Math.Max(Math.Min(anchor, endpoint), segmentStart), Math.Min(Math.Max(anchor, endpoint), segmentEnd));

    internal static bool CanReserveTexture(long current, long bytes, long budget) =>
        current >= 0 && current <= budget && bytes > 0 && bytes <= budget - current;
}
