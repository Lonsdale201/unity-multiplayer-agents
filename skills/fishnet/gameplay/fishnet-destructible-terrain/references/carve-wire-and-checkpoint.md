# Carve wire format, checkpoint, join and rematch

Generic code in the shape the worked example (a 2D physics dogfight, 50 Hz tick, dedicated Linux servers and listen
hosts) uses. Written against FishNet 4.7.5 (free) and Unity 6000.6, not compiled in this form. Everything here is
engine-independent except where a 2D type is named.

## Messages [proven + docs]

```csharp
using FishNet.Broadcast;

public struct WorldReady : IBroadcast   { public int Protocol; public string Scene; }   // client -> server
public struct WorldBegin : IBroadcast   { public uint Epoch; public string Scene; }      // server -> client
public struct WorldCarves : IBroadcast  { public uint Epoch; public uint Tick; public CarveEvent[] Items; }
```

- `IBroadcast` is in `Runtime/Broadcast/IBroadcast.cs`; `ServerManager.Broadcast<T>(NetworkConnection, T, bool
  requireAuthenticated = true, Channel channel = Channel.Reliable)` in `Runtime/Managing/Server/ServerManager.Broadcast.cs`.
  **[docs]**
- `Tick == 0` marks a snapshot (apply at once, no debris); a live batch carries its server tick. **[proven]**
- 128 holes of 8 bytes per message: about 1 KB, well under a transport's fragmentation size. **[proven]**

## Stable obstacle ids [proven]

```csharp
// Every machine, after the arena scene loaded. FindObjectsSortMode.None compiles on every Unity 6 release.
var masks = new List<Destructible>(Object.FindObjectsByType<Destructible>(FindObjectsSortMode.None));
masks.RemoveAll(m => m.gameObject.scene != arenaScene);
masks.Sort((a, b) => string.CompareOrdinal(PathOf(a.transform), PathOf(b.transform)));
for (int i = 0; i < masks.Count; i++)
{
    ushort id = checked((ushort)i);
    _byId[id] = masks[i]; _idOf[masks[i]] = id;
    _checkpoints[id] = new CarveCheckpoint(masks[i].CellsX, masks[i].CellsY);
}

static string PathOf(Transform t) => t.parent == null
    ? t.name + ":" + t.GetSiblingIndex()
    : PathOf(t.parent) + "/" + t.name + ":" + t.GetSiblingIndex();
```

- The sibling index keeps two objects with the same name apart. Ids are per scene; a new scene gets a new epoch.
- Never spawn destructibles at runtime in a different order on different machines; if you must, send the id with the
  spawn.

## Checkpoint: bounded and idempotent [proven]

```csharp
public sealed class CarveCheckpoint
{
    private readonly Dictionary<int, CarveEvent> _holes = new();
    private readonly int _width, _height;
    public CarveCheckpoint(int width, int height) { _width = width; _height = height; }

    // True only if the obstacle changed: a new centre, or a larger hole at a known centre.
    public bool Add(CarveEvent hole)
    {
        if (hole.CellRadius == 0 || hole.CellX < -255 || hole.CellY < -255 ||
            hole.CellX >= _width + 255 || hole.CellY >= _height + 255) return false;   // bounded by the grid
        int key = ((ushort)hole.CellX << 16) | (ushort)hole.CellY;
        if (_holes.TryGetValue(key, out var old) && old.CellRadius >= hole.CellRadius) return false;
        _holes[key] = hole;
        return true;
    }

    public CarveEvent[] Snapshot()          // row-major: the same order on every machine
    {
        var list = new List<CarveEvent>(_holes.Values);
        list.Sort((a, b) => a.CellY != b.CellY ? a.CellY.CompareTo(b.CellY) : a.CellX.CompareTo(b.CellX));
        return list.ToArray();
    }
}
```

- "The larger hole replaces the smaller" is only true because holes at one centre share one outline (the turn comes
  from the cell) and the drawing uses a minimum blend. If you add per-hole random edge noise, this representation
  must change: keep the full log, or a per-cell bitmap. **[proven]**
- The bound check refuses events far outside the grid, so a forged or broken event cannot grow memory. **[proven]**
- The same class serves the server (what to send, what a joiner needs) and the client (dedupe). **[proven]**

## Server: record and batch [proven]

```csharp
// Raised by the destructible after the server applied the hole to collision (and to the mask if it draws).
void OnCarved(Destructible obstacle, CarveEvent hole)
{
    if (!_idOf.TryGetValue(obstacle, out ushort id)) return;
    hole.ObstacleId = id;
    if (_checkpoints[id].Add(hole)) _pending.Add(hole);          // a duplicate never reaches the wire
}

protected override void TimeManager_OnPostTick()                // TickNetworkBehaviour
{
    if (!IsServerStarted || _pending.Count == 0) return;
    uint tick = TimeManager.Tick;
    for (int at = 0; at < _pending.Count; at += 128)
        SendToReady(new WorldCarves { Epoch = _epoch, Tick = tick,
                                      Items = Slice(_pending, at, Math.Min(128, _pending.Count - at)) });
    _pending.Clear();
}

void SendToReady<T>(T message) where T : struct, IBroadcast
{
    foreach (var connection in _ready)
        if (connection.IsActive) ServerManager.Broadcast(connection, message, true, Channel.Reliable);
}
```

## Ready handshake and the joiner's snapshot [proven]

```csharp
void OnReady(NetworkConnection connection, WorldReady message, Channel channel)
{
    if (message.Protocol != Protocol) { Refuse(connection, "VERSION_MISMATCH"); return; }
    if (message.Scene != _scene || !connection.Scenes.Contains(_arenaScene))
    {
        Debug.Log($"[world] connection {connection.ClientId} not ready: scene '{message.Scene}' vs '{_scene}'");
        return;                                                 // the client retries; log why, never silently
    }
    if (!_ready.Add(connection)) return;
    ServerManager.Broadcast(connection, new WorldBegin { Epoch = _epoch, Scene = _scene });
    foreach (var checkpoint in _checkpoints.Values)
    {
        CarveEvent[] all = checkpoint.Snapshot();
        for (int at = 0; at < all.Length; at += 128)
            ServerManager.Broadcast(connection, new WorldCarves { Epoch = _epoch, Tick = 0,
                                                                  Items = Slice(all, at, Math.Min(128, all.Length - at)) });
    }
}
```

- The client sends `WorldReady` after its arena scene loaded, and repeats it once a second until `WorldBegin` arrives.
- Order matters and holds: the epoch first, then the snapshot, then live batches, on one reliable ordered channel
  (Tugboat `ReliableOrdered`; FishyUnityTransport `ReliableSequencedPipelineStage`). A live batch that overlaps the
  snapshot is deduped by the client's checkpoint. **[docs + proven]**
- A rejoiner is a joiner. It keeps nothing from its earlier visit, so nothing can be stale.
- A failed ready check used to return silently; on a dedicated server that was a player who saw the arena, had no
  craft, and left nothing in the log. Log the reason. **[proven]**

## Client: accept, dedupe, show on the right tick [proven]

```csharp
bool Accept(uint epoch) => !NetworkManager.IsServerStarted && _acceptedEpoch != 0 && epoch == _acceptedEpoch;

void OnCarves(WorldCarves message, Channel channel)
{
    if (!Accept(message.Epoch) || message.Items == null) return;
    _presentation.At(message.Tick, () => ApplyCarves(message)); // tick 0: now; live: when that tick is shown
}

void ApplyCarves(WorldCarves message)
{
    bool live = message.Tick != 0;
    foreach (var hole in message.Items)
    {
        if (!_byId.TryGetValue(hole.ObstacleId, out var obstacle) || obstacle == null) continue;
        if (!_checkpoints[hole.ObstacleId].Add(hole)) continue;        // duplicate or covered
        bool guessed = live && _pendingHoles.Confirm(obstacle, hole);  // replaces the own guess
        obstacle.Apply(hole, shedDebris: live && !guessed);
    }
}
```

- `IsServerStarted` on the host's machine means the host's own client ignores world broadcasts: its server already
  applied every hole to the shared scene objects.

## Rematch and level change [proven]

```csharp
// Server
void Rematch()
{
    foreach (var obstacle in _byId.Values) obstacle.Heal();       // from the authored copy of the cells
    foreach (var id in _byId.Keys) _checkpoints[id] = new CarveCheckpoint(_byId[id].CellsX, _byId[id].CellsY);
    _pending.Clear();
    _epoch++;
    foreach (var connection in _ready)
        if (connection.IsActive) ServerManager.Broadcast(connection, new WorldBegin { Epoch = _epoch, Scene = _scene });
}

// Client
void OnBegin(WorldBegin message, Channel channel)
{
    if (message.Scene != _scene) return;
    if (_acceptedEpoch != 0 && message.Epoch != _acceptedEpoch && !NetworkManager.IsServerStarted)
    {
        foreach (var obstacle in _byId.Values) obstacle.ResetToAuthored();
        foreach (var id in _byId.Keys) _checkpoints[id] = new CarveCheckpoint(_byId[id].CellsX, _byId[id].CellsY);
        _pendingHoles.Clear();
    }
    _acceptedEpoch = message.Epoch;
}
```

- Heal from a copy of the authored cells taken when the level loaded. An editor "restore from asset" path is not a
  runtime path. **[proven]**
- The epoch also tags every other world message (rounds, explosions, hazards), so nothing from the old match lands
  in the new one (`fishnet-time-and-identity`). **[proven]**
- A level change resets the session on both sides: new ids, new checkpoints, a new epoch. Players who stay connected
  through it send `WorldReady` again from the new level and get its epoch and checkpoint like a joiner (the server
  remembers them, so they are not announced as new arrivals). **[proven]**
