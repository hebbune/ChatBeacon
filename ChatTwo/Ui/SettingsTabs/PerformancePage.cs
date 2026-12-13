using System.Globalization;
using ChatTwo.Util;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace ChatTwo.Ui.SettingsTabs;

internal sealed class PerformancePage(Plugin plugin) : ISettingsTab
{
    public string Name => "Performance";
    internal const string SearchKeywords = "fps lag hitch cpu ram memory cache diagnostics render time animation gif emote benchmark";

    private ResourceSnapshot? resources;
    private sealed record ResourceSnapshot(int Tabs, int OpenPrivate, long MessageEntries,
        int BusyTabs, EmoteCache.DiagnosticSnapshot Emotes, bool SyncEnabled);
    private string snapshotError = "";

    private void RefreshResources()
    {
        try
        {
            int tabs = 0, open = 0, busy = 0;
            long messages = 0;
            foreach (var tab in Plugin.Config.Tabs)
            {
                tabs++;
                if (tab.BeaconConversation && tab.PopOut) open++;
                if (tab.Messages.TryGetDiagnosticCount(out int count)) messages += count;
                else busy++;
            }
            resources = new ResourceSnapshot(tabs, open, messages, busy,
                EmoteCache.GetDiagnosticSnapshot(), Plugin.Config.BeaconSync);
            snapshotError = "";
        }
        catch (InvalidOperationException)
        {
            snapshotError = "Cache changed during sampling. Refresh again.";
        }
    }

    private static string Ms(double value) => value.ToString("F3", CultureInfo.InvariantCulture) + " ms";

    public void Draw(bool changed)
    {
        var perf = plugin.Performance;
        ImGui.TextColored(Plugin.Config.BeaconAccent, "UI draw diagnostics");
        ImGui.TextWrapped("Measure ChatBeacon's existing UI draw callback for 30 seconds. Start a capture, close Settings and use chat normally, then return to see the results. Measurements stay local and reset on plugin reload.");
        bool cull = perf.CullBubblePaint;
        using (ImRaii.Disabled(perf.Running))
        {
            if (ImGui.Checkbox("Experimental off-screen bubble paint culling", ref cull))
                perf.SetBubbleCulling(cull);
        }
        ImGuiUtil.HelpText("Session only; off by default. Skip painting fully off-screen bubble backgrounds; all rows still use their normal layout and rich text renderer. Disable for the original path.");
        bool privateRows = perf.VirtualizePrivateRows;
        using (ImRaii.Disabled(perf.Running))
        {
            if (ImGui.Checkbox("Experimental plain PM row clipping", ref privateRows))
                perf.SetPrivateVirtualization(privateRows);
        }
        ImGuiUtil.HelpText("Session only; off by default. Dedicated Messenger PM windows only: reuse measured heights for off-screen plain-text bubbles while browsing older history. Near the live bottom, use the original row renderer to prevent scroll jitter. Rich messages and timestamps remain fully rendered. Turn off if scrolling behaves unexpectedly.");
        bool reduceAllocations = perf.ReduceBubbleAllocations;
        using (ImRaii.Disabled(perf.Running))
        {
            if (ImGui.Checkbox("Experimental lower-allocation bubble rendering", ref reduceAllocations))
                perf.SetAllocationReduction(reduceAllocations);
        }
        ImGuiUtil.HelpText("Session only; off by default. Avoid temporary arrays for short wrapped bubble text and redundant timestamp formatting. No cached geometry or changes to the wrapping algorithm. Independent of row clipping.");
        if (perf.Running)
        {
            if (ImGui.Button("Stop capture")) perf.Stop();
        }
        else if (ImGui.Button("Start 30-second capture")) perf.Start();

        if (perf.Running || perf.ElapsedSeconds > 0)
        {
            var accent = Plugin.Config.BeaconAccent with { W = 1f };
            using var progressColor = ImRaii.PushColor(ImGuiCol.PlotHistogram, accent);
            ImGui.ProgressBar((float)Math.Clamp(perf.ElapsedSeconds / BeaconPerformance.CaptureSeconds, 0, 1),
                new System.Numerics.Vector2(-1, 0),
                perf.Running ? $"Recording {perf.ElapsedSeconds:F1}s / 30s" : $"Capture complete ({perf.ElapsedSeconds:F1}s)");
        }

        if (perf.Samples > 0)
        {
            double n = perf.Samples;
            ImGui.TextDisabled("Capture mode: " + (perf.CaptureUsesCulling ? "Off-screen bubble paint culling ON" : "Original renderer"));
            if (perf.CaptureUsesCulling)
                ImGui.TextUnformatted($"Skipped background paints (approx.): {perf.SkippedBubblePaints / n:F1} per draw");
            ImGui.TextDisabled("Plain PM row clipping: " + (perf.CaptureUsesPrivateVirtualization ? "ON" : "OFF"));
            if (perf.CaptureUsesPrivateVirtualization)
            {
                ImGui.TextUnformatted($"Skipped plain PM rows (approx.): {perf.SkippedPrivateRows / n:F1} per draw");
                ImGui.TextDisabled("Row clipping pauses near the live bottom of PM history.");
            }
            ImGui.TextDisabled("Lower-allocation bubble rendering: " + (perf.CaptureUsesAllocationReduction ? "ON" : "OFF"));
            ImGui.TextColored(Plugin.Config.BeaconAccent, "Average draw: " + Ms(perf.TotalMs / n));
            ImGui.TextUnformatted($"Managed allocations: {perf.AllocatedBytes / n / 1024d:F2} KiB/draw");
            ImGui.TextUnformatted($"Managed allocations during capture: {perf.AllocatedBytes / 1048576d:F2} MiB");
            ImGui.TextUnformatted("Peak draw: " + Ms(perf.PeakMs));
            if (!perf.Running)
                ImGui.TextUnformatted("P95 / P99 upper estimates: " + Ms(perf.PercentileUpperBound(.95)) + " / " + Ms(perf.PercentileUpperBound(.99)));
            ImGui.TextUnformatted($"Samples: {perf.Samples:N0}");
            ImGui.Separator();
            ImGui.TextUnformatted("Average fonts / setup: " + Ms(perf.FontMs / n));
            ImGui.TextUnformatted("Average preparation: " + Ms(perf.PreparationMs / n));
            ImGui.TextUnformatted("Average window drawing: " + Ms(perf.WindowMs / n));
            ImGui.TextUnformatted("Average remaining work: " +
                Ms(Math.Max(0, (perf.TotalMs - perf.FontMs - perf.PreparationMs - perf.WindowMs) / n)));
            ImGui.TextUnformatted($"Draws >= 16.67 ms: {perf.Over16Ms:N0} | >= 100 ms: {perf.Over100Ms:N0}");
        }
        else ImGui.TextDisabled("No draw samples yet.");

        ImGuiUtil.HelpText("CPU wall time, not GPU time or total game FPS. Managed allocations count bytes allocated on the draw thread during sampled callbacks, not retained RAM, native memory, VRAM or background allocations. Includes all ChatBeacon windows and its setup/finalization. Hidden or skipped draws are not sampled. Settings itself contributes to draw time; compare captures under similar conditions.");
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.TextColored(Plugin.Config.BeaconAccent, "Local resource snapshot");
        if (ImGui.Button("Refresh resource snapshot")) RefreshResources();
        if (snapshotError.Length > 0) ImGui.TextWrapped(snapshotError);

        if (resources is { } r)
        {
            ImGui.TextUnformatted($"Chat tabs: {r.Tabs:N0} | Open PM flags: {r.OpenPrivate:N0}");
            ImGui.TextUnformatted($"Cached tab message entries: {r.MessageEntries:N0}");
            if (r.BusyTabs > 0) ImGui.TextDisabled($"{r.BusyTabs} busy tab(s) skipped; count is partial.");
            ImGui.TextUnformatted($"Emote entries: {r.Emotes.Entries:N0} | Loaded: {r.Emotes.Loaded:N0}");
            ImGui.TextUnformatted($"Animated entries: {r.Emotes.Animated:N0} | Failed: {r.Emotes.Failed:N0}");
            ImGui.TextUnformatted($"Retained encoded emote data: {r.Emotes.EncodedBytes / 1048576d:F2} MiB");
            ImGui.TextUnformatted("Sync integrations: " + (r.SyncEnabled ? "Enabled" : "Disabled"));
        }
        else ImGui.TextDisabled("Refresh to inspect current resources.");

        ImGuiUtil.HelpText("Messages can appear in multiple tabs, so this is an entry count, not unique messages. Encoded emote bytes exclude decoded textures, object overhead and GPU memory. Open PM flags include temporarily hidden windows. Snapshot values are not continuously refreshed.");
        ImGui.TextDisabled("Resource diagnostics are read-only. Experimental render options are session-only.");
    }
}
