using System.Diagnostics;
using System.Runtime.CompilerServices;
using ChatTwo.Util;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace ChatTwo;

// UI-thread-only, opt-in measurements. Reuses Plugin.Draw's existing clocks.
internal sealed class BeaconPerformance
{
    internal const double CaptureSeconds = 30;
    private long started;
    private long deadline;
    private long stopped;
    private bool capturing;
    internal bool IsCapturing => capturing;
    internal long Samples { get; private set; }
    internal double TotalMs { get; private set; }
    internal double PeakMs { get; private set; }
    internal double FontMs { get; private set; }
    internal double PreparationMs { get; private set; }
    internal double WindowMs { get; private set; }
    internal long Over16Ms { get; private set; }
    internal long Over100Ms { get; private set; }

    // Session-only experiment; the original measurement path is the default.
    internal bool MeasurementCacheEnabled { get; private set; }
    internal bool CaptureUsesMeasurementCache { get; private set; }
    private sealed class WidthEntry
    {
        internal string? Text;
        internal nint Font;
        internal int Revision;
        internal float Size, Scale, Width;
    }
    private ConditionalWeakTable<TextChunk, WidthEntry> widths = new();
    private int widthEntries;
    internal void SetMeasurementCache(bool enabled)
    {
        if (Running || MeasurementCacheEnabled == enabled) return;
        MeasurementCacheEnabled = enabled;
        widths = new();
        widthEntries = 0;
    }

    // Cache only plain, unlinked text with an exact font/context match.
    // Weak keys do not keep chat chunks alive; an explicit bound also limits
    // overhead for very large retained histories. No persistent chat data.
    internal unsafe float MeasurePlain(TextChunk chunk, int fontRevision)
    {
        string value = chunk.Content;
        if (!MeasurementCacheEnabled || PlayerUtil.ScreenshotMode || chunk.Link != null ||
            chunk.Italic || string.IsNullOrEmpty(value) || value.Length > 1024)
            return ImGui.CalcTextSize(value).X;

        nint font = (nint)ImGui.GetFont().Handle;
        float size = ImGui.GetFontSize(), scale = ImGuiHelpers.GlobalScale;
        if (!widths.TryGetValue(chunk, out var entry))
        {
            if (widthEntries >= 4096)
            {
                widths = new();
                widthEntries = 0;
            }
            entry = new WidthEntry();
            widths.Add(chunk, entry);
            widthEntries++;
        }
        if (ReferenceEquals(entry.Text, value) && entry.Font == font &&
            entry.Revision == fontRevision && entry.Size == size && entry.Scale == scale)
            return entry.Width;

        float result = ImGui.CalcTextSize(value).X;
        entry.Text = value;
        entry.Font = font;
        entry.Revision = fontRevision;
        entry.Size = size;
        entry.Scale = scale;
        entry.Width = result;
        return result;
    }

    internal void Start()
    {
        started = Stopwatch.GetTimestamp();
        deadline = started + (long)(CaptureSeconds * Stopwatch.Frequency);
        stopped = 0;
        Samples = Over16Ms = Over100Ms = 0;
        TotalMs = PeakMs = FontMs = PreparationMs = WindowMs = 0;
        CaptureUsesMeasurementCache = MeasurementCacheEnabled;
        capturing = true;
    }

    internal void Stop()
    {
        if (!capturing) return;
        stopped = Math.Min(Stopwatch.GetTimestamp(), deadline);
        capturing = false;
    }

    internal bool Running => capturing && Stopwatch.GetTimestamp() < deadline;
    internal double ElapsedSeconds => started == 0 ? 0 :
        Stopwatch.GetElapsedTime(started, stopped != 0 ? stopped :
            Math.Min(Stopwatch.GetTimestamp(), deadline)).TotalSeconds;

    internal void Record(long start, long fonts, long preparation, long windows, double totalMs)
    {
        // Exclude the partial draw in which the user started recording.
        if (!capturing || start < started) return;
        if (start >= deadline) { Stop(); return; }
        Samples++;
        TotalMs += totalMs;
        PeakMs = Math.Max(PeakMs, totalMs);
        FontMs += Stopwatch.GetElapsedTime(start, fonts).TotalMilliseconds;
        PreparationMs += Stopwatch.GetElapsedTime(fonts, preparation).TotalMilliseconds;
        WindowMs += Stopwatch.GetElapsedTime(preparation, windows).TotalMilliseconds;
        if (totalMs >= 16.67) Over16Ms++;
        if (totalMs >= 100) Over100Ms++;
        if (Stopwatch.GetTimestamp() >= deadline) Stop();
    }
}
