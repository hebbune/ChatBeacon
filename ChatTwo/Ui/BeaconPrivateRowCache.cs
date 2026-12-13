using System.Numerics;
using System.Runtime.CompilerServices;
using ChatTwo.Util;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace ChatTwo.Ui;

// Experimental, dedicated PM renderer only. All geometry comes from the
// original renderer. A cache miss always submits the original bubble.
internal sealed class BeaconPrivateRowCache
{
    private readonly record struct Layout(nint Font, int Revision, float Size, float Scale,
        float Width, float CursorX, Vector2 Spacing, Vector2 Padding, float ScrollX);
    private sealed class Row
    {
        internal string? Text;
        internal float DummyOffset, Advance;
    }
    private ConditionalWeakTable<TextChunk, Row> rows = new();
    private Layout? layout;
    private int entries, frames;
    private bool enabled, canSkip;
    private float clipTop, clipBottom;

    private void Clear()
    {
        rows = new();
        entries = frames = 0;
    }

    internal unsafe void Begin(bool active, int revision)
    {
        if (!active)
        {
            if (enabled) { Clear(); layout = null; }
            enabled = canSkip = false;
            return;
        }
        enabled = true;
        var style = ImGui.GetStyle();
        var next = new Layout((nint)ImGui.GetFont().Handle, revision, ImGui.GetFontSize(),
            ImGuiHelpers.GlobalScale, ImGui.GetContentRegionAvail().X, ImGui.GetCursorPosX(),
            style.ItemSpacing, style.WindowPadding, ImGui.GetScrollX());
        if (layout != next)
        {
            Clear();
            layout = next;
        }
        // Force a full normal layout at regular intervals to refresh measured
        // rows, including in the event of an external font atlas update.
        canSkip = frames++ % 120 != 0;
        var draw = ImGui.GetWindowDrawList();
        clipTop = draw.GetClipRectMin().Y;
        clipBottom = draw.GetClipRectMax().Y;
        if (!float.IsFinite(clipTop) || !float.IsFinite(clipBottom) || clipBottom <= clipTop)
            canSkip = false;
    }

    private static TextChunk? Plain(Message message) =>
        message.Content.Count == 1 && message.Content[0] is TextChunk text &&
        text.Link == null && !text.Italic && !string.IsNullOrWhiteSpace(text.Content) &&
        text.Content.Length <= 1024 ? text : null;

    private bool SameGeometry() => layout is { } current &&
        ImGui.GetContentRegionAvail().X == current.Width &&
        ImGui.GetCursorPosX() == current.CursorX;

    internal bool TrySkip(Message message)
    {
        if (!enabled || !canSkip || !SameGeometry() || Plain(message) is not { } text ||
            !rows.TryGetValue(text, out var row) || !ReferenceEquals(row.Text, text.Content))
            return false;
        var pos = ImGui.GetCursorScreenPos();
        // Keep a generous overscan margin; anything near the viewport is real.
        float margin = MathF.Max(64f, ImGui.GetTextLineHeightWithSpacing() * 3f);
        if (!(pos.Y + row.Advance < clipTop - margin || pos.Y > clipBottom + margin))
            return false;

        float before = ImGui.GetCursorPosY();
        // Reproduce the original renderer's final dummy item rather than
        // guessing a line count or changing the size of the child content.
        ImGui.SetCursorScreenPos(new Vector2(pos.X, pos.Y + row.DummyOffset));
        ImGui.Dummy(new Vector2(1f, 1f));
        ImGuiUtil.SkipUnlinkedText();
        if (MathF.Abs(ImGui.GetCursorPosY() - before - row.Advance) > .01f)
        {
            // Stop clipping this pass, rebuild on the next draw.
            canSkip = false;
            layout = null;
        }
        return true;
    }

    internal void Remember(Message message, float offset, float advance)
    {
        if (!enabled || !SameGeometry() || Plain(message) is not { } text ||
            !float.IsFinite(offset) || !float.IsFinite(advance) || offset <= 0 || advance <= offset)
            return;
        if (!rows.TryGetValue(text, out var row))
        {
            if (entries >= 2048)
            {
                Clear();
                canSkip = false;
            }
            row = new Row();
            rows.Add(text, row);
            entries++;
        }
        row.Text = text.Content;
        row.DummyOffset = offset;
        row.Advance = advance;
    }
}
