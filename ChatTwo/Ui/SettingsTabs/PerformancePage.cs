using System.Globalization;
using ChatTwo.Util;
using Dalamud.Bindings.ImGui;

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
        if (perf.Running)
        {
            if (ImGui.Button("Stop capture")) perf.Stop();
        }
        else if (ImGui.Button("Start 30-second capture")) perf.Start();

        if (perf.Running || perf.ElapsedSeconds > 0)
        {
            ImGui.ProgressBar((float)Math.Clamp(perf.ElapsedSeconds / BeaconPerformance.CaptureSeconds, 0, 1),
                new System.Numerics.Vector2(-1, 0),
                perf.Running ? $"Recording {perf.ElapsedSeconds:F1}s / 30s" : $"Capture complete ({perf.ElapsedSeconds:F1}s)");
        }

        if (perf.Samples > 0)
        {
            double n = perf.Samples;
            ImGui.TextColored(Plugin.Config.BeaconAccent, "Average draw: " + Ms(perf.TotalMs / n));
            ImGui.TextUnformatted("Peak draw: " + Ms(perf.PeakMs));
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

        ImGuiUtil.HelpText("CPU wall time, not GPU time or total game FPS. Includes all ChatBeacon windows and its setup/finalization. Hidden or skipped draws are not sampled. Settings itself contributes to draw time; compare captures under similar conditions.");
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.TextColored(Plugin.Config.BeaconAccent, "Context popup diagnostics");
        ImGui.TextWrapped("Right-click a message with Settings closed, then return here. The latest opening is recorded automatically, including the next draw interval.");
        var context = perf.Context;
        if (ImGui.Button(context.EmptyNext ? "Cancel empty-popup test" : "Test empty popup once"))
            context.EmptyNext = !context.EmptyNext;
        if (context.EmptyNext)
            ImGui.TextWrapped("Close Settings, then right-click any message. The next context menu is a test with no actions. Dismiss it and return here; subsequent menus are normal.");
        if (context.OpenCount == 0) ImGui.TextDisabled("No context menu opened yet.");
        else
        {
            ImGui.TextUnformatted($"Last type: {context.Kind} | Openings: {context.OpenCount}");
            ImGui.TextUnformatted("Separate ImGui viewport: " + (context.SeparateViewport ? "Yes" : "No"));
            ImGui.TextUnformatted("OpenPopup: " + Ms(context.OpenMs));
            ImGui.TextUnformatted("BeginPopup: " + Ms(context.BeginMs));
            ImGui.TextUnformatted("Payload actions: " + Ms(context.PayloadMs));
            ImGui.TextUnformatted("Message actions: " + Ms(context.FooterMs));
            ImGui.TextUnformatted("Integrations: " + Ms(context.IntegrationsMs));
            ImGui.TextUnformatted("EndPopup: " + Ms(context.EndMs));
            ImGui.TextUnformatted("Total opening: " + Ms(context.PopupMs));
            ImGui.TextUnformatted("Peak popup draw: " + Ms(context.PeakPopupMs));
            ImGui.TextUnformatted("Peak interval while interacting: " + Ms(context.PeakContextIntervalMs));
            ImGui.TextUnformatted($"Submenu draws: {context.SubmenuDraws} | Separate submenu viewport: " +
                (context.SubmenuDraws == 0 ? "Not sampled" : context.SubmenuSeparateViewport ? "Yes" : "No"));
            ImGui.TextUnformatted("Entire plugin callback: " + Ms(context.CallbackMs));
            if (context.HasNextFrame)
            {
                ImGui.TextUnformatted("Next draw interval: " + Ms(context.NextFrameIntervalMs));
                ImGui.TextUnformatted("Time outside opening callback: " + Ms(context.OutsideCallbackMs));
                ImGui.TextUnformatted($"Peak following draw interval ({context.FollowingSamples}/8): " + Ms(context.PeakFollowingIntervalMs));
            }
        }
        ImGuiUtil.HelpText("Outside callback time includes normal game rendering, other plugins and frame pacing; it is not a direct measurement of ImGui platform-window creation. No private message text is recorded.");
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
            ImGui.TextUnformatted($"In-flight encoded emote data: {r.Emotes.EncodedBytes / 1048576d:F2} MiB");
            ImGui.TextUnformatted($"Estimated reserved texture bytes: {r.Emotes.TextureBytes / 1048576d:F2} / 128 MiB");
            ImGui.TextUnformatted("Sync integrations: " + (r.SyncEnabled ? "Enabled" : "Disabled"));
        }
        else ImGui.TextDisabled("Refresh to inspect current resources.");

        ImGuiUtil.HelpText("Messages can appear in multiple tabs, so this is an entry count, not unique messages. Texture reservation is an RGBA byte estimate, not measured GPU usage; excludes driver overhead and other game textures. Open PM flags include temporarily hidden windows. Snapshot values are not continuously refreshed.");
        ImGui.TextDisabled("Read-only diagnostics. No cache clearing or configuration changes.");
    }
}
