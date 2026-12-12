using ChatTwo.Resources;
using ChatTwo.Util;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Bindings.ImGui;

namespace ChatTwo.Ui.SettingsTabs;

public sealed class Changelog : ISettingsTab
{
    private Configuration Mutable { get; }

    public string Name => Language.Options_Changelog_Tab + "###tabs-changelog";

    public Changelog(Configuration mutable)
    {
        Mutable = mutable;
    }

    public void Draw(bool changed)
    {
        using var wrap = ImRaii.TextWrapPos(0.0f);

        ImGui.TextWrapped("ChatBeacon release notes. A little less chaos with every update.");
        ImGui.TextWrapped("0.2.23: Grouped sender headers, refined alignment, separate world toggles, hover highlights, native-symbol-first picker and Tell routing fixes.\n0.2.22: Compact or roomy Messenger, saved conversations, independent chat colors, regular emoji and searchable emote picker.\n0.2.21: Separate interface, chat and PM font sizes; game UI hide fix.\n0.2.20: Updated SQLite dependencies; replaced ImageSharp with SkiaSharp for animated emotes. Pending build and audit.\n0.2.19: New community-contributed chimes: Dreamy, Glass and Droplet.\n0.2.18: New icon, release preparation and MessagePack update.\n0.2.17: Softer felt-like notification chimes.\n0.2.16: Fixed wrapped message bubbles.\n0.2.14: Grouped PM timestamps.\n0.2.12: Improved history restoration and shutdown saving.\n0.2.10: Native and custom notification sounds, per-person sounds and resizable settings.\n0.2.7: Custom themes and conversation list.\n0.2.5: Automatic private-message windows.");
        ImGuiUtil.OptionCheckbox(ref Mutable.PrintChangelog, Language.Options_PrintChangelog_Name, Language.Options_PrintChangelog_Description);

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        var changelog = Plugin.Interface.Manifest.Changelog;
        if (changelog != null)
        {
            ImGui.TextUnformatted(Language.Options_Changelog_Header);
            ImGui.TextUnformatted($"Version {Plugin.Interface.Manifest.AssemblyVersion.ToString(3)}");
            ImGui.Spacing();
            foreach (var sentence in changelog.Split("\n"))
            {
                if (sentence == string.Empty)
                {
                    ImGui.NewLine();
                    continue;
                }

                var condition = sentence.StartsWith('-') || sentence.StartsWith("  -");
                using var indent = ImRaii.PushIndent(10.0f, true, condition);
                ImGui.TextUnformatted(sentence);
            }
        }
        ImGui.Spacing();
    }
}
