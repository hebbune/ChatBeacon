using ChatTwo.Util;
using Dalamud.Bindings.ImGui;

namespace ChatTwo.Ui.SettingsTabs;

internal static class BeaconSoundEditor
{
    private static readonly string[] Sources = ["Built-in ChatBeacon chime", "FFXIV notification sound", "Custom WAV / MP3", "Silent"];

    public static void Draw(Configuration c, Plugin plugin, string id, BeaconSoundChoice choice, int kind)
    {
        ImGui.PushID(id);
        try
        {
            choice.Source = Math.Clamp(choice.Source, 0, Sources.Length - 1);
            string ChimeLabel(int chime) => $"Built-in chime: {BeaconSoundChoice.BuiltInName(chime)}";
            string SourceLabel(int index) => index == 0 ? ChimeLabel(choice.ResolveBuiltIn(kind)) : Sources[index];
            ImGui.SetNextItemWidth(-1);
            if (ImGui.BeginCombo("##source", SourceLabel(choice.Source)))
            {
                try
                {
                    // Every notification (and personal tell override) shares the same chime library.
                    for (int i = 0; i < 3; i++)
                    {
                        if (ImGui.Selectable(ChimeLabel(i), choice.Source == 0 && choice.ResolveBuiltIn(kind) == i))
                        {
                            choice.Source = 0;
                            choice.BuiltInChime = i;
                        }
                    }
                    ImGui.Separator();
                    for (int i = 1; i < Sources.Length; i++)
                        if (ImGui.Selectable(SourceLabel(i), choice.Source == i)) choice.Source = i;
                }
                finally { ImGui.EndCombo(); }
            }
            if (choice.Source == 0)
            {
                if (ImGui.SmallButton("Reset chime to default"))
                    choice.BuiltInChime = -1;
            }
            if (choice.Source == 1)
            {
                choice.GameSound = Math.Clamp(choice.GameSound, 1, 16);
                ImGui.SetNextItemWidth(-1);
                if (ImGui.BeginCombo("##game-sound", $"Sound {choice.GameSound}  (<se.{choice.GameSound}>)"))
                {
                    try
                    {
                        for (int i = 1; i <= 16; i++)
                            if (ImGui.Selectable($"Sound {i}  (<se.{i}>)", choice.GameSound == i)) choice.GameSound = i;
                    }
                    finally { ImGui.EndCombo(); }
                }
                ImGui.TextWrapped("Native sounds use your FFXIV audio settings. No message is sent to chat.");
            }
            else if (choice.Source == 2)
            {
                choice.FilePath ??= "";
                ImGui.SetNextItemWidth(-1);
                ImGui.InputTextWithHint("##file", "Choose a local audio file...", ref choice.FilePath, 1024);
                if (ImGui.Button("Browse..."))
                    Plugin.FileDialogManager.OpenFileDialog("Choose notification sound", ".wav,.mp3", (bool ok, string path) =>
                    {
                        if (ok) choice.FilePath = path;
                    });
                ImGui.SameLine();
                if (ImGui.Button("Clear file")) choice.FilePath = "";
                ImGuiUtil.HelpText("Use a WAV or MP3 clip up to 30 seconds and 20 MB. The file stays on your PC; keep it in the same folder.");
            }
            if (choice.Source is 0 or 2)
            {
                int percent = (int)Math.Round((float.IsFinite(choice.Volume) ? Math.Clamp(choice.Volume, 0, 1) : .65f) * 100);
                if (ImGui.SliderInt("Volume", ref percent, 0, 100, "%d%%")) choice.Volume = percent / 100f;
            }
            if (ImGui.Button("Test sound")) plugin.Social.Play(c, kind, true, choice);
            if (choice.Source is 0 or 2)
            {
                ImGui.SameLine();
                if (ImGui.Button("Stop")) plugin.Social.StopSound();
            }
            ImGui.TextWrapped("Audio status: " + plugin.Social.SoundStatus);
        }
        finally { ImGui.PopID(); }
    }
}
