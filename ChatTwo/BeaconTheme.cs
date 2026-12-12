using System.Numerics;
using Dalamud.Bindings.ImGui;
namespace ChatTwo;
internal sealed class BeaconTheme : IDisposable
{
    private readonly bool active;
    private int colorCount = 17;
    private static readonly ImGuiCol? SelectedTab = Enum.TryParse<ImGuiCol>("TabSelected", out var selected) || Enum.TryParse<ImGuiCol>("TabActive", out selected) ? selected : null;
    private static Vector4 Solid(Vector4 c) => c with { W = 1f };
    private static Vector4 Lift(Vector4 c, float x) => new(Math.Clamp(c.X+x,0,1),Math.Clamp(c.Y+x,0,1),Math.Clamp(c.Z+x,0,1),1);
    internal static Vector4 Glow(Configuration c, float opacity) => c.BeaconGlowColor with { W = Math.Clamp(c.BeaconGlowStrength,0,1)*opacity };
    public BeaconTheme(Configuration c)
    {
        active = c.BeaconThemeEnabled;
        if (!active) return;
        var a = c.BeaconAccent;
        var tab = Solid(c.BeaconTabColor);
        var control = Solid(c.BeaconControlColor);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 9f);
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 7f);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 5f);
        ImGui.PushStyleVar(ImGuiStyleVar.GrabRounding, 5f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1f);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, Solid(c.BeaconBackground));
        ImGui.PushStyleColor(ImGuiCol.ChildBg, c.BeaconBackground with { W = .5f });
        ImGui.PushStyleColor(ImGuiCol.FrameBg, control);
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, Lift(control,.06f));
        ImGui.PushStyleColor(ImGuiCol.Header, tab);
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, Lift(tab,.08f));
        ImGui.PushStyleColor(ImGuiCol.HeaderActive, Lift(tab,.13f));
        ImGui.PushStyleColor(ImGuiCol.Button, control);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Lift(control,.08f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, tab);
        ImGui.PushStyleColor(ImGuiCol.CheckMark, a);
        ImGui.PushStyleColor(ImGuiCol.TitleBgActive, tab);
        ImGui.PushStyleColor(ImGuiCol.TitleBg, control);
        ImGui.PushStyleColor(ImGuiCol.Border, Glow(c, .7f));
        ImGui.PushStyleColor(ImGuiCol.BorderShadow, Glow(c,.25f));
        ImGui.PushStyleColor(ImGuiCol.Tab, control);
        ImGui.PushStyleColor(ImGuiCol.TabHovered, Lift(tab,.08f));
        if (SelectedTab is { } selectedColor) { ImGui.PushStyleColor(selectedColor, tab); colorCount++; }
    }
    internal static void DrawGlow(Configuration c, Vector2 min, Vector2 max)
    {
        if (!c.BeaconThemeEnabled || c.BeaconGlowStrength <= 0 || max.X-min.X < 8 || max.Y-min.Y < 8) return;
        var draw = ImGui.GetWindowDrawList();
        // Layered inset edges: soft-looking highlight, without a shader or extra texture.
        for (int i=3; i>=1; i--)
        {
            var p = new Vector2(i);
            draw.AddRect(min+p, max-p, ImGui.ColorConvertFloat4ToU32(Glow(c, i==1 ? .7f : .16f)), 4f);
        }
    }
    public void Dispose() { if(active) { ImGui.PopStyleColor(colorCount); ImGui.PopStyleVar(5); } }
}
