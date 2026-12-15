---
name: fishnet-coop-command-bus
description: >-
  Builds a server-authoritative FishNet world that stays identical on every machine: every player action a small
  command struct sent by ServerRpc, checked by one validation switch, decided once on the server (random values,
  poses, prices written into the command), numbered and run in order everywhere through an ObserversRpc; net ids
  with id blocks from the server; server-only physics with unreliable pose batches plus a reliable settle; NPCs
  synced by intent; a shared clock; late joiners from a gzipped snapshot plus the commands after it; leaving
  players; multi-client runs that diff every machine's state; what changes for a dedicated-server RTS (no host
  player, fog of war, bandwidth per unit, ticks, lockstep). Use for co-op, sims, builders or RTS on FishNet, for
  ServerRpc, ObserversRpc, TargetRpc, RequireOwnership, late joiner, snapshot, or when the world differs between
  machines, it works alone but nothing happens in co-op, or the guest stutters while the host is fine.
metadata:
  uma-author: "Soczó Kristóf"
  uma-contact: "https://github.com/Lonsdale201"
  uma-framework: "fishnet"
  uma-version-tested: "FishNet 4.7.3 (free), FishyUnityTransport 2.0.0-pre.2, Unity 6000.6"
  uma-physics: "2d and 3d"
  uma-maturity: "stable"
  uma-last-updated: "2026-12-15"
---

# FishNet co-op command bus: one authoritative world, the same on every machine

Keep a co-op world identical on every machine by turning every state change into a command the server checks,
completes, numbers and broadcasts, and every machine executes the same way. Worked example: a 4-player co-op store
simulation on a listen host over Unity Relay, with hundreds of NPC shoppers and thousands of objects; four machines'
worlds were diffed object by object and stayed the same through stocking, pallets, furniture, vehicles, a cashier,
crowds and late joins. Not for fast-action avatars that must answer input on the same frame: that is
`fishnet-client-prediction`.

Applies to: 2D and 3D. The worked example runs on PhysX (`Rigidbody`). In 2D the rules are the same with
`Rigidbody2D`: where a 3D client sets `isKinematic = true`, a 2D client sets `bodyType = RigidbodyType2D.Kinematic`.

Evidence marks: **[proven]** built and verified with automated multi-client runs in the co-op game, **[docs]**
FishNet documentation or package source, **[rec]** recommendation not yet measured. The game ran FishNet 4.7.3; every
FishNet member named here was checked against the 4.7.5 source.

## When to use this skill

- A co-op game, sim, builder or RTS where a round trip before the world reacts is acceptable.
- The code has `[ServerRpc(RequireOwnership = false)]`, `[ObserversRpc]`, `[TargetRpc]` carrying game actions.
- "The world differs between machines", "works alone, nothing happens in co-op", "a late joiner sees a stale pose",
  "timers differ per machine", "the guest stutters, the host is fine".
- Planning a dedicated server or fog of war for such a game (`references/dedicated-server-and-rts.md`).

## The model

The world is a deterministic function of (start state + ordered commands). The server is the only one who decides.
Clients send *requests*; the server checks, completes and numbers them; every machine, the server included, runs the
same command the same way. Only physics and continuous poses are streamed, and only as looks.

## The contract (the review checklist)

1. **Every state change is a command.** Input never mutates shared state; it builds a command and calls one
   `Do(cmd, here)`.
2. **The server lets it through.** One validation switch with a case per client op; `default: return false`.
3. **Every machine executes it** in the server's order (`seq`) and re-checks guards: the state may have changed on
   the way.
4. **Decided once.** Anything random, physical, snapped or priced is decided on the sender or the server and carried
   in the command. Nobody decides it again.
5. **Logic before looks.** State is final at once; animations, flights and door swings only catch up and are never
   read by logic.
6. **Physics is the server's.** Clients show it with kinematic copies; they never simulate shared bodies.
7. **Ids.** Every networked thing has a stable id; objects made in play take ids from a block the server hands out.
8. **Late joiners.** All persistent state is in the snapshot and in the comparison script.
9. **NPCs think on the server.** Clients get intents and acts, never per-frame transforms or re-run decisions.
10. **Tunables are rules**, read from one rules asset on the server; the decision travels in the command.
11. **Covered by an automated multi-client run** that compares every machine's state.
12. **Problems are journaled**: every command logged, a check wherever new state can go wrong.

## Patterns

### 1. The command [proven]

One serializable struct for everything. FishNet generates serializers for public-field structs used in RPCs.

```csharp
public enum Op : byte { PickUp, PutDown, Throw, /* ... */ Settle }   // APPEND ONLY: the byte is the wire format
[System.Serializable] public struct Command
{
    public Op op; public int actor;   // actor: set by the SERVER from the connection, never trusted from a client
    public int a, b, c, d, e;         // object ids, slots, sub-acts, counts, seeds
    public string item, text;
    public Vector3 at, velocity, spin; public Quaternion turn; public bool flag;
    public int seq;                   // the server's order
}
```

- Append to the enum; never insert or reorder (saves, mixed builds). The same for every sub-act enum on the wire.
- A station with many small acts (a till: sit, scan, pay, change) gets ONE op with a sub-act enum in `b`, plus
  `Check(c, who)` (rules), `Prepare(ref c)` (the server decides: which item, how much) and `static Execute(c, who)`.
  About 65 ops covered the whole worked example this way.

### 2. Client side: one path, solo or networked [proven]

```csharp
void Do(Command c, System.Action here)
{
    if (send == null) { Presentation.ResolveAll(); here(); return; }  // solo: the same code Execute runs
    pending++; send(c);                                              // networked: wait for the server's echo
}
```

- Run solo as a local host nobody can join, so solo and multiplayer share every line and bugs show up alone too.
- While `pending > 0` the input path starts no new world action (no double sends during latency). A
  `[TargetRpc] Refused(NetworkConnection conn, Op op)` decrements it and shows "too far" and the like.
- A vehicle: getting in, out, picking up, dropping are commands; local motion waits for the reply, or the vehicle
  slides on during the round trip.

### 3. Server side: identify, refuse, validate, prepare, publish [proven]

```csharp
[ServerRpc(RequireOwnership = false)]
void Request(Command c, NetworkConnection sender = null)
{
    var player = PlayerOf(sender);                       // from sender.Objects, never from the command
    if (player == null || ServerOnly(c.op)) return;      // Settle, NPC acts: the server's own word only
    c.actor = player.Number;
    if (!Rules.Valid(player, c)) { Refused(sender, c.op); return; }
    if (!Rules.Prepare(ref c))   { Refused(sender, c.op); return; }   // decide once: outcome, price, timestamps
    int ids = Rules.IdsNeeded(c);
    if (ids > 0) { c.c = nextId + 1; nextId += ids; }   // an id block for what Execute will create
    Publish(c);
}
```

- `Valid` is one function with one case per op: reach from the eyes (the example: 2.6 m plus 1 m slack for movement
  in flight), the open side of a container, holding the right thing, locks. A shared rule ("another player drives
  it") is ONE static function called in `Valid` and again at the top of `Execute` on every machine.
- Validate with a tolerance where physics drifts between machines (a scan accepted within 0.6 m; a strict check
  refused a real scan 11 cm short), then carry the server's result in the command.
- `ServerRpc` with `RequireOwnership = false` and a trailing `NetworkConnection sender = null` is the documented way
  to know the caller **[docs]**, `Runtime/Object/NetworkBehaviour/Attributes.cs` (4.7.5).

### 4. Publish and run [proven]

```csharp
public void Publish(Command c)          // re-entrant: commands raised while executing wait in the queue
{
    queue.Enqueue(c); if (publishing) return; publishing = true;
    try { while (queue.Count > 0) { var n = queue.Dequeue(); n.seq = ++seq; log.Add(n); Run(n); Apply(n); } }
    finally { publishing = false; }
}
[ObserversRpc] void Apply(Command c) { if (!caughtUp) { early.Add(c); return; } Run(c); }
void Run(Command c) { if (c.seq <= done) return; done = c.seq; World.Execute(c); }
```

- The server runs a command before broadcasting it (commit, then announce). `Run` dedupes by `seq`, so the host's
  own observer copy is harmless. Keep a bounded log for joiners (the example: 1000, trimmed by 500).
- `Execute` must come out the same everywhere. Forbidden inside it: the local-player singleton, input, `Camera.main`,
  `UnityEngine.Random`, real time, `Dictionary` iteration order that can differ, and calling `Do()`.
- The full skeleton with catch-up and pose streaming: `references/command-bus-skeleton.md`.

### 5. Network ids [proven]

- A `NetId : MonoBehaviour { int id; }` with a static registry. Scene objects get ids when the scene is built (an
  editor builder); runtime objects get `NetId.Assign(go, id)` from the server's block. Not one NetworkObject per
  item: thousands of objects are plain GameObjects addressed by int; a few NetworkBehaviours carry the RPCs.
- One networked element per GameObject. Two doors on one object: opening the second opened the first. Make the
  builder throw on it.
- Index all loaded scenes before a restore and throw on duplicate ids before touching anything.
- New kinds of ids go at the END of the builder's numbering, so old numbers and old saves keep theirs.
- Count exactly what `Execute` will create when handing out a block (a furniture piece = its networked parts).

### 6. Physics on the server only [proven]

- Clients: every networked body kinematic.
- Server: watch every non-kinematic, awake networked body; at 15 Hz send an unreliable batch of poses
  (`[ObserversRpc(ExcludeServer = true)] void Motion(Pose[] p, Channel channel = Channel.Unreliable)`; a trailing
  `Channel` parameter picks the channel per call **[docs]**). When a body sleeps, or after 6 s, publish a reliable
  `Settle` command with the exact pose. Clients ease toward the latest pose (`1 - exp(-dt * 14)`) and snap on Settle.
- Stop following a body once something holds it (parented under a holder AND in its list). The server sends no
  Settle for a body held still, so a client followed a stale target forever, about 1 m off.
- Find bodies once a second into a reused list, not every frame (garbage, hitches). PhysX: `unity-3d-physics-worlds`.

### 7. Continuous poses: vehicles, ghosts, pushed carts [proven]

The driver's machine computes the pose and sends it at 15 Hz, unreliable, through a ServerRpc that checks the sender
really drives it. The server forwards it with an ObserversRpc; others smooth it; the driver ignores its own echo.
Getting in and out, lifting and placing are commands. A placement ghost the others see is a look; the placement
itself is a command.

### 8. NPCs by intent [proven]

- The server's NPC brain decides and publishes compact acts: `In(id, look, seed, at)`, `Go(target, from, facing)`,
  `Take(stock, slot)`, `Out`. Client NPCs are puppets: their NavMeshAgent walks to the target, animation follows
  motion, nothing is decided there. `Go` carries `from`, so a copy that drifted far is put there first.
- Local crowd avoidance diverges: a copy went round someone the other way, 15-20 % of samples over 0.6 m off, up to
  10 m. Fix: periodic marks from the server (position + velocity, 10 bytes, unreliable, a staggered quarter of the
  NPCs every 0.25 s); clients ease within a second. 300 NPCs cost about 3 KB/s per client.
- An NPC acting on the world uses the same commands as players with an actor number from a separate range (workers
  `100000 + id`, players from 1), so `Execute` routes to the NPC body.
- An NPC event a player answers: the NPC's ask is a server act, the click is a player command, the server settles
  the outcome on its clock and publishes the end once. Bots that play as players in a CSP game: `fishnet-server-bots`.

### 9. A shared clock [proven]

Carry the start and the full duration of every displayed timer in the command and the snapshot, never "time left on
arrival". `Time.time` is capped per frame (a late joiner was 1-2 s off), and FishNet's client tick estimate ran 7.5 s
ahead for over 10 s after a heavy load. This clock kept all machines within 0.1-0.2 s, a late joiner from its first
second:

```csharp
// server
double ServerNow() => TimeManager.TicksToTime(TimeManager.GetPreciseTick(TickType.Tick));

// client: a monotonic clock minus the smallest gap to the newest server tick seen in the last 10 s
// (a packet is never early, so the smallest gap is the least delayed one)
readonly Queue<(double at, double gap)> _gaps = new(); uint _lastSeen;
double ClientNow()
{
    double local = Time.realtimeSinceStartupAsDouble;
    uint last = TimeManager.LastPacketTick.LastRemoteTick;
    if (last != _lastSeen) { _lastSeen = last; _gaps.Enqueue((local, local - TimeManager.TicksToTime(last))); }
    while (_gaps.Count > 0 && local - _gaps.Peek().at > 10.0) _gaps.Dequeue();
    double smallest = double.MaxValue;
    foreach (var g in _gaps) smallest = System.Math.Min(smallest, g.gap);
    return _gaps.Count == 0 ? local : local - smallest;
}
```

`TicksToTime`, `GetPreciseTick(TickType)` and `LastPacketTick.LastRemoteTick` are in
`Runtime/Managing/Timing/TimeManager.cs` and `Runtime/Connection/EstimatedTick.cs` (4.7.5) **[docs]**.

### 10. Late joiners [proven]

1. Client `OnStartClient` calls an `AskCatchUp()` ServerRpc. Commands that arrive meanwhile go to `early`.
2. Server: `JsonUtility.ToJson(Capture())`, gzip (about 10x smaller), `[TargetRpc]` parts of 8000 bytes, then
   `CatchUp(conn, at = done, log after at)`.
3. Client: unpack, restore in a coroutine sliced by time (24 ms a frame behind the loading screen), replay `after`,
   then `early`, then set `caughtUp`. RPC handlers return at once; heavy work never runs inside the RPC.
4. Time out on stall, not on size: give up after 30 s without progress (a part, a restore step), 600 s absolute. A
   fixed 30 s sent every guest of a big world (4,330 containers) back to the menu.
5. The host's own client gets no snapshot (`sender.IsLocalClient`): it was 6.7 s of a 9.5 s load, thrown away.
6. Restore lists by saved slot and drop destroyed members (arrival order gave guests slots 3-5 and the host 0-2).
7. A half-done process (a sale in progress) is in the snapshot too.
8. Catch-up commands run in a coroutine, live ones in FishNet's tick: a look must ask logic at the moment it writes,
   never keep a reference taken earlier in the frame.
9. Anything "in a player's hands" must survive every path: stand-in hands when a command names a player not here
   yet, a leaver's orphaned items, the holder number in the snapshot.

### 11. Leaving players [proven]

The server publishes, as the leaver's actor, what they held: put down in front of them, vehicle exited where it
stands, carried furniture packed, a seat released. Every machine executes it like any command. The host leaving and
a full session: [`fishnet-match-flow`](../../gameplay/fishnet-match-flow/references/coop-listen-host.md).

## Testing and the RTS case

- Automated multi-client runs with a per-machine state dump and a comparer: `references/multi-client-testing.md`.
- Dedicated server and RTS (no host player, untrusted fields, observers and fog of war, bandwidth per unit, ticks,
  lockstep): `references/dedicated-server-and-rts.md`.

## Traps

- **Works alone, nothing happens in co-op** -> a new op with no case in `Valid` (`default` refuses silently) -> add
  the case; check enum against switch in review or a test.
- **Host fine, guest at 100 ms a frame** -> a per-object check skipped kinematic bodies on the host, but on guests
  everything is kinematic and took the slow path (4,330 boxes asked every holder) -> gather once per update into a
  set. Profile every role (server, client, late joiner), not only the host.
- **A guest differs by centimetres** -> a "fix" changed what guests follow -> A/B the suspect line on the same build.
- **A late joiner shows a stale pose** -> a look wrote from a reference taken before catch-up ran -> re-query logic.
- **Timers differ per machine** -> `Time.time` or the client tick estimate -> the shared clock (pattern 9).
- **Server full: an error every frame, cannot rejoin** -> FishyUnityTransport 2.0.0-pre.2 left its driver open after
  a Relay "max players" refusal -> close it on client stop; recheck after transport updates.
- **The diff says DIFFERENT, no bug** -> machines captured at different moments while the clock and NPCs ran ->
  capture at a common moment (pause the clock or capture on the server's signal).
- **The diff says SAME, the feature never ran** -> read the bot's own "done" and "n of N" lines; SAME with nothing
  done proves nothing.
- **The bot passes, players cannot** -> the bot called the API instead of aiming and clicking -> drive the real input
  path, and never let a bot do what a player cannot.

## Cross-references

- `fishnet-architecture` to confirm a command bus is the right model.
- `fishnet-time-and-identity` for clocks, ticks and ids beyond the shared clock here.
- `fishnet-dedicated-server` for the headless build and deploy.

## What this skill does NOT cover

- Client-side prediction of a fast avatar (`fishnet-client-prediction`).
- Relay, lobby or session setup (`fishnet-unity-relay`).
- Bit-exact lockstep implementation (fixed-point maths, deterministic physics).

## References

- FishNet documentation:
  - Remote procedure calls: https://fish-networking.gitbook.io/docs/guides/features/network-communication/remote-procedure-calls
  - Observers: https://fish-networking.gitbook.io/docs/guides/features/observers
  - TimeManager: https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/time-manager
- FishNet source (4.7.5, paths relative to the package root):
  - `Runtime/Object/NetworkBehaviour/Attributes.cs` (`RequireOwnership`, `ExcludeServer`, `BufferLast`)
  - `CodeGenerating/Processing/Rpc/RpcProcessor.cs` (`GetChannelParameter`: the trailing `Channel` parameter)
  - `Runtime/Managing/Timing/TimeManager.cs` (`TicksToTime`, `GetPreciseTick`, `LastPacketTick`)
  - `Runtime/Connection/EstimatedTick.cs` (`LastRemoteTick`), `Runtime/Connection/NetworkConnection.cs` (`Objects`),
    `Runtime/Connection/NetworkConnection.QOL.cs` (`IsLocalClient`)
- Detailed material: `references/command-bus-skeleton.md`, `references/multi-client-testing.md`,
  `references/dedicated-server-and-rts.md`.
