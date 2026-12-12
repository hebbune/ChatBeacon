using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace ChatTwo;

// Read-only provider IPCs. No reflection, native dereferencing, account IDs,
// sync mutations, or network requests. A handled object is not proof of an
// unpaused pair: provider APIs report object handlers, not permissions.
internal sealed class DirectSync
{
    private readonly record struct Key(nint Address, ulong ObjectId, string Name, uint World);
    private readonly record struct Context(uint Territory, uint Map, uint Instance, ulong Player, int Mask);
    private sealed record Snapshot(Context Context, Dictionary<Key, int> Players, int Available, string Status, long At);
    private static readonly Snapshot Empty = new(default, new(), 0, "Waiting for direct sync APIs.", 0);
    private volatile Snapshot snapshot = Empty;
    private long nextRead;
    private Context lastContext;
    private readonly object gate = new();
    private static readonly (int Flag, string Name, string Channel)[] Providers =
    [
        (1, "LL", "LightlessSync.GetHandledAddresses"),
        (2, "PS", "PlayerSync.GetHandledAddresses"),
        (4, "SC", "Snowcloak.GetHandledAddresses")
    ];

    public bool Ready => snapshot.Available != 0 && Environment.TickCount64 - snapshot.At <= 3000;
    public string Status => snapshot.Status;

    public void Clear()
    {
        lock (gate)
        {
            snapshot = Empty;
            nextRead = 0;
            lastContext = default;
        }
    }

    public void Validate(uint territory, uint map, uint instance, ulong local, int mask)
    {
        var current = new Context(territory, map, instance, local, mask);
        // Prevent a stale zone/config snapshot from being used by the renderer.
        if (snapshot.At != 0 && snapshot.Context != current) Clear();
    }

    // Called only from IFramework.Update: PlayerSync explicitly requires it.
    public void Refresh(IDalamudPluginInterface pi, IObjectTable objects, int mask, long now,
        uint territory, uint map, uint instance, ulong local)
    {
        if (mask == 0 || local == 0) { if (snapshot.At != 0) Clear(); return; }
        var current = new Context(territory, map, instance, local, mask);
        lock (gate)
        {
            if (lastContext != current) { snapshot = Empty; nextRead = 0; lastContext = current; }
            if (now < nextRead) return;
            nextRead = now + 1000;
            var handles = new Dictionary<nint, int>();
            int available = 0;
            var status = new List<string>(3);
            foreach (var (flag, name, channel) in Providers)
            {
                if ((mask & flag) == 0) { status.Add($"{name}: off"); continue; }
                try
                {
                    var addresses = pi.GetIpcSubscriber<List<nint>>(channel).InvokeFunc();
                    if (addresses is null) { status.Add($"{name}: no response"); continue; }
                    foreach (var address in addresses)
                        if (address != nint.Zero) handles[address] = handles.GetValueOrDefault(address) | flag;
                    available |= flag;
                    status.Add($"{name}: API ready ({addresses.Count})");
                }
                catch (Exception) { status.Add($"{name}: unavailable"); }
            }
            var players = new Dictionary<Key, int>();
            try
            {
                // Intersect provider handles with normal, currently targetable player objects.
                // Bind the snapshot to the object ID AND public character name/world as well.
                if (handles.Count != 0)
                    foreach (var obj in objects.PlayerObjects)
                    {
                        if (obj is not IPlayerCharacter p || !p.IsValid() || !p.IsTargetable ||
                            (ulong)p.GameObjectId == local || p.HomeWorld.RowId == 0 ||
                            !handles.TryGetValue(p.Address, out int flags)) continue;
                        var key = new Key(p.Address, (ulong)p.GameObjectId, p.Name.TextValue, p.HomeWorld.RowId);
                        players[key] = flags;
                    }
            }
            catch (Exception)
            {
                players.Clear(); available = 0; status.Add("Object snapshot unavailable");
            }
            snapshot = new Snapshot(current, players, available,
                string.Join(" | ", status) + $". Loaded handled players: {players.Count}.", now);
        }
    }

    public int Lookup(IPlayerCharacter p)
    {
        var s = snapshot;
        if (s.Available == 0 || Environment.TickCount64 - s.At > 3000 || s.Players.Count == 0 ||
            !p.IsValid() || !p.IsTargetable || p.HomeWorld.RowId == 0) return 0;
        return s.Players.GetValueOrDefault(new Key(p.Address, (ulong)p.GameObjectId, p.Name.TextValue, p.HomeWorld.RowId));
    }
}
