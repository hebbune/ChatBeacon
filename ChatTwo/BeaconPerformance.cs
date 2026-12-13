using System.Diagnostics;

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

    // Session-only, default-off experiment. Never changes row layout.
    internal bool CullBubblePaint { get; private set; }
    internal bool CaptureUsesCulling { get; private set; }
    internal long SkippedBubblePaints { get; private set; }
    internal void SetBubbleCulling(bool enabled)
    {
        if (!Running) CullBubblePaint = enabled;
    }
    internal void NoteSkippedBubble()
    {
        if (capturing) SkippedBubblePaints++;
    }

    internal void Start()
    {
        started = Stopwatch.GetTimestamp();
        deadline = started + (long)(CaptureSeconds * Stopwatch.Frequency);
        stopped = 0;
        Samples = Over16Ms = Over100Ms = SkippedBubblePaints = 0;
        CaptureUsesCulling = CullBubblePaint;
        TotalMs = PeakMs = FontMs = PreparationMs = WindowMs = 0;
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
