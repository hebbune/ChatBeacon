using System.Diagnostics;

namespace ChatTwo;

// UI-thread-only, opt-in measurements. Reuses Plugin.Draw's existing clocks.
internal sealed class BeaconPerformance
{
    internal const double CaptureSeconds = 30;
    internal ContextPopupProbe Context { get; } = new();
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

    internal void Start()
    {
        started = Stopwatch.GetTimestamp();
        deadline = started + (long)(CaptureSeconds * Stopwatch.Frequency);
        stopped = 0;
        Samples = Over16Ms = Over100Ms = 0;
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


// One bounded, local snapshot of the latest context popup opening. No
// message contents, URLs or player names are retained. Timings are recorded
// independently of the 30-second capture.
internal sealed class ContextPopupProbe
{
    internal string Kind { get; private set; } = "";
    internal int OpenCount { get; private set; }
    internal double OpenMs { get; private set; }
    internal double BeginMs { get; private set; }
    internal double PayloadMs { get; private set; }
    internal double FooterMs { get; private set; }
    internal double IntegrationsMs { get; private set; }
    internal double EndMs { get; private set; }
    internal double PopupMs { get; private set; }
    internal double PeakPopupMs { get; private set; }
    internal double CallbackMs { get; private set; }
    internal double NextFrameIntervalMs { get; private set; }
    internal double OutsideCallbackMs { get; private set; }
    internal bool HasNextFrame { get; private set; }
    internal bool SeparateViewport { get; private set; }
    internal bool EmptyNext { get; set; }
    internal bool ConsumeEmptyProbe()
    {
        bool value = EmptyNext;
        EmptyNext = false;
        return value;
    }
    internal double PeakFollowingIntervalMs { get; private set; }
    internal int FollowingSamples { get; private set; }
    private const int FollowingLimit = 8;
    private bool openingThisDraw, waitingNextDraw;
    private bool contextVisibleThisDraw, contextVisibleLastDraw;
    private long previousContextDrawStart;
    internal double PeakContextIntervalMs { get; private set; }
    internal int SubmenuDraws { get; private set; }
    internal bool SubmenuSeparateViewport { get; private set; }
    internal void RecordSubmenu(bool separateViewport)
    {
        SubmenuDraws++;
        SubmenuSeparateViewport |= separateViewport;
    }
    private long previousFollowingStart;
    private long openingDrawStart, openingDrawEnd;

    private static double Ms(long start, long end) =>
        end >= start ? Stopwatch.GetElapsedTime(start, end).TotalMilliseconds : 0;

    internal void BeginDraw(long start)
    {
        // Include the interval after each visible menu frame, not only
        // the first eight frames after opening.
        if (contextVisibleLastDraw)
            PeakContextIntervalMs = Math.Max(PeakContextIntervalMs, Ms(previousContextDrawStart, start));
        contextVisibleThisDraw = false;
        if (!waitingNextDraw) return;
        if (FollowingSamples == 0)
        {
            NextFrameIntervalMs = Ms(openingDrawStart, start);
            OutsideCallbackMs = Ms(openingDrawEnd, start);
            HasNextFrame = true;
        }
        PeakFollowingIntervalMs = Math.Max(PeakFollowingIntervalMs, Ms(previousFollowingStart, start));
        previousFollowingStart = start;
        FollowingSamples++;
        if (FollowingSamples >= FollowingLimit) waitingNextDraw = false;
    }

    internal void RecordPopup(bool opening, string kind, long start, long afterOpen,
        long afterBegin, long afterPayload, long afterFooter, long afterIntegrations, long end, bool separateViewport)
    {
        double total = Ms(start, end);
        contextVisibleThisDraw = true;
        if (opening)
        {
            Kind = kind;
            SeparateViewport = separateViewport;
            OpenCount++;
            openingThisDraw = true;
            HasNextFrame = false;
            OpenMs = Ms(start, afterOpen);
            BeginMs = Ms(afterOpen, afterBegin);
            PayloadMs = Ms(afterBegin, afterPayload);
            FooterMs = Ms(afterPayload, afterFooter);
            IntegrationsMs = Ms(afterFooter, afterIntegrations);
            EndMs = Ms(afterIntegrations, end);
            PopupMs = PeakPopupMs = total;
            CallbackMs = NextFrameIntervalMs = OutsideCallbackMs = PeakFollowingIntervalMs = 0;
            FollowingSamples = 0;
            PeakContextIntervalMs = 0;
            // Submenus cannot be open on the initial root opening unless
            // the UI already restored one. Preserve any recorded afterwards.
            SubmenuDraws = 0;
            SubmenuSeparateViewport = false;
        }
        else if (OpenCount > 0)
        {
            SeparateViewport |= separateViewport;
            PeakPopupMs = Math.Max(PeakPopupMs, total);
        }
    }

    internal void EndDraw(long start, long end)
    {
        contextVisibleLastDraw = contextVisibleThisDraw;
        if (contextVisibleThisDraw) previousContextDrawStart = start;
        if (!openingThisDraw) return;
        openingThisDraw = false;
        openingDrawStart = previousFollowingStart = start;
        openingDrawEnd = end;
        CallbackMs = Ms(start, end);
        waitingNextDraw = true;
    }
}
