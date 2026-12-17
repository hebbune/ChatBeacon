using System.Globalization;
using System.Numerics;
using System.Text;
using ChatTwo.Util;
using Dalamud.Bindings.ImGui;

namespace ChatTwo.Ui.Handler;

// Opt-in, one message at a time. No invisible input widgets, no row layout
// changes, no allocations for unselected text, no persistent history cache.
internal sealed class MessageTextSelection : IDisposable
{
    private Guid tabId;
    private Guid? messageId;
    private readonly Dictionary<Chunk, int> offsets = new(ReferenceEqualityComparer.Instance);
    private string body = "";
    private int anchor, endpoint, nearest;
    private float nearestDistance;
    private bool enabled, clicked, dragging, seen;

    internal IDisposable? Begin(Guid tab, bool contextActive = false)
    {
        enabled = Plugin.Config.BeaconDirectTextSelection && !PlayerUtil.ScreenshotMode && !contextActive;
        if (!enabled)
        {
            if (messageId.HasValue) Clear();
            return null;
        }
        if (tabId != tab) Clear();
        tabId = tab;
        clicked = enabled && ImGui.IsWindowHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Left);
        if (clicked) Clear();
        nearestDistance = float.PositiveInfinity;
        nearest = endpoint;
        seen = false;
        return this;
    }

    private void Clear()
    {
        messageId = null;
        offsets.Clear();
        body = "";
        anchor = endpoint = 0;
        dragging = false;
    }

    internal bool WantsSegment(Chunk chunk) =>
        enabled && chunk is TextChunk && chunk.Source == ChunkSource.Content && chunk.Message is { } message &&
        (messageId == message.Id || (clicked && chunk.Link == null && ImGui.IsItemHovered()));

    internal void Observe(Chunk chunk, string segment, int chunkOffset)
    {
        if (segment.Length == 0 || !ImGui.IsItemVisible() || chunk.Message is not { } message) return;
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        var mouse = ImGui.GetMousePos();
        if (messageId == null)
        {
            if (!clicked || chunk.Link != null || !ImGui.IsItemHovered()) return;
            var builder = new StringBuilder();
            foreach (var part in message.Content)
            {
                if (part is not TextChunk text) continue;
                offsets[part] = builder.Length;
                builder.Append(text.Content);
            }
            body = builder.ToString();
            if (!offsets.TryGetValue(chunk, out int start)) { Clear(); return; }
            messageId = message.Id;
            anchor = endpoint = RegressionPolicy.TextElementBoundary(body, start + chunkOffset + Hit(segment, mouse.X - min.X));
            dragging = true;
            clicked = false;
            nearest = endpoint;
        }
        if (messageId != message.Id || !offsets.TryGetValue(chunk, out int baseOffset)) return;
        int begin = baseOffset + chunkOffset, end = begin + segment.Length;
        if (begin < 0 || end > body.Length) return;
        seen = true;
        if (dragging)
        {
            float dy = MathF.Max(0, MathF.Max(min.Y - mouse.Y, mouse.Y - max.Y));
            float dx = MathF.Max(0, MathF.Max(min.X - mouse.X, mouse.X - max.X));
            float distance = dy * 4f + dx;
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearest = begin + Hit(segment, mouse.X - min.X);
            }
        }
        var (lo, hi) = RegressionPolicy.SelectionIntersection(anchor, endpoint, begin, end);
        if (hi <= lo) return;
        float x1 = min.X + Width(segment, lo - begin);
        float x2 = MathF.Min(max.X, min.X + Width(segment, hi - begin));
        if (x2 > x1)
            ImGui.GetWindowDrawList().AddRectFilled(new Vector2(x1, min.Y), new Vector2(x2, max.Y),
                ColourUtil.Vector4ToAbgr(Plugin.Config.BeaconAccent with { W = .32f }));
    }

    private static float Width(string text, int length) =>
        length <= 0 ? 0f : ImGui.CalcTextSize(text[..length]).X;

    private static int Hit(string text, float x)
    {
        if (x <= 0) return 0;
        if (x >= Width(text, text.Length)) return text.Length;
        // Text elements keep surrogate pairs and combining marks together.
        int[] starts = StringInfo.ParseCombiningCharacters(text);
        int lo = 0, hi = starts.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            int next = mid + 1 == starts.Length ? text.Length : starts[mid + 1];
            float center = (Width(text, starts[mid]) + Width(text, next)) * .5f;
            if (x < center) hi = mid;
            else lo = mid + 1;
        }
        return lo == starts.Length ? text.Length : starts[lo];
    }

    public void Dispose()
    {
        if (!enabled) return;
        if (PlayerUtil.ScreenshotMode || !Plugin.Config.BeaconDirectTextSelection) { Clear(); enabled = false; return; }
        if (dragging)
        {
            if (seen && float.IsFinite(nearestDistance)) endpoint = RegressionPolicy.TextElementBoundary(body, nearest);
            if (!ImGui.IsMouseDown(ImGuiMouseButton.Left)) dragging = false;
        }
        if (!seen && messageId.HasValue) Clear();
        if (messageId.HasValue && anchor != endpoint && ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows) &&
            !ImGui.IsAnyItemActive() && ImGui.GetIO().KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.C, false))
        {
            int from = Math.Min(anchor, endpoint), to = Math.Max(anchor, endpoint);
            if (from >= 0 && to <= body.Length) ImGui.SetClipboardText(body[from..to]);
        }
        enabled = false;
    }
}
