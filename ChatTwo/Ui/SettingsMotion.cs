namespace ChatTwo.Ui;

// A bounded, settings-window-owned animation state. No background timers,
// tasks, or hooks into chat drawing. All transitions settle exactly at target.
internal sealed class SettingsMotion
{
    internal enum Track { Hover, Selected, Chevron, Reveal, Combo, Page }
    private readonly Dictionary<(string, Track), Transition> tracks = new();
    private readonly record struct Transition(float From, float To, long Start);
    internal void Clear() => tracks.Clear();

    private static float Sample(Transition t, long now, int duration)
    {
        if (t.From == t.To) return t.To;
        float x = Math.Clamp((now - t.Start) / (float)duration, 0f, 1f);
        float ease = x * x * (3f - 2f * x);
        return t.From + (t.To - t.From) * ease;
    }

    internal float To(string id, Track track, float target, bool enabled, int duration = 150, float? initial = null)
    {
        var key = (id, track);
        long now = Environment.TickCount64;
        if (!enabled)
        {
            tracks.Remove(key);
            return target;
        }
        if (!tracks.TryGetValue(key, out var t))
            t = new(initial ?? target, target, now);
        else if (t.To != target)
            t = new(Sample(t, now, duration), target, now);
        float value = Sample(t, now, duration);
        if (Math.Abs(value - target) < .001f) t = new(target, target, now);
        tracks[key] = t;
        return t.From == t.To ? target : value;
    }

    internal void Restart(string id, Track track)
        => tracks[(id, track)] = new(0f, 1f, Environment.TickCount64);
}
