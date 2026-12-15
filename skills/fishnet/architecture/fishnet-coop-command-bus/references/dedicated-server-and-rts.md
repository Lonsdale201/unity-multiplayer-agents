# Dedicated server and RTS: what carries over, what changes

The command bus was proven on a 4-player co-op game on a listen host. An RTS skirmish on a dedicated server is the
next likely use. Most of the model carries over; the trust and visibility rules change.

## What carries over

| Point | Status |
|---|---|
| An RTS order (move, attack, build, train) is a command: the server validates (owns the units, can afford, legal target), prepares (cost deducted, ids for spawned units), publishes | pattern **[proven]**, RTS use **[rec]** |
| Units move by intent: `Go(unitIds[], target)`; each machine paths on the same NavMesh; the server sends periodic marks to correct drift (10 bytes a mark, about 3 KB/s per client for 300 NPCs) | **[proven]** for NPC crowds, **[rec]** for combat units |
| One command for a group order (N unit ids + one target), not N commands | **[rec]** |
| Physics and combat outcomes on the server only; clients show them | **[proven]** for physics, **[rec]** for combat |
| Snapshot + command log for late joiners and reconnects | **[proven]** |
| A shared clock for build and cooldown timers (start + duration in the command) | **[proven]** |
| Multi-client automated runs with a state diff | **[proven]**; add a headless server instance **[rec]** |

## What changes

- **No local player on the server.** Remove every "host player" shortcut: the local-player singleton, `IsLocalClient`
  branches, "the host is also a client" assumptions, server code that reads the host's camera or input. The `Run`
  dedupe for the host's own observer copy becomes unnecessary but stays harmless. Solo and skirmish can still run as a
  local host. **[rec]**
- **Clients are untrusted.** The co-op game trusted client-chosen values in the command (drop position, throw
  velocity) after a reach check; fine for friends. In a competitive RTS validate every field (ownership of every unit
  id, ranges, cooldowns, rates) and rate-limit requests. **[rec]**
- **The server build.** Build the Dedicated Server subtarget (`-standaloneBuildSubtarget Server` on the command line,
  `StandaloneBuildSubtarget.Server` from script); Unity defines `UNITY_SERVER` **[docs, Unity]**. FishNet starts the
  server by itself in a headless build: `ServerManager` "Start On Headless", `_startOnHeadless = true`
  (`Runtime/Managing/Server/ServerManager.cs`, 4.7.5) **[docs]**. "Dedicated Server Optimizations" in Player settings
  strips shaders and fonts **[docs, FishNet dedicated server page]**. Strip visuals with `#if !UNITY_SERVER` or asmdef
  platform exclusion, but keep colliders, NavMesh and anything logic reads. Logic must never depend on Animator events,
  `Renderer.bounds` (the co-op reach check used it; on a server use colliders) or a `Camera`. **[rec]**
- **Interest management.** The co-op game used none: one world, everyone sees everything, few NetworkObjects, ints for
  the rest. An RTS map needs observers **[docs, 4.7.5 source]**:
  - `ObserverManager` adds its Default Conditions to every NetworkObject unless its `NetworkObserver` ignores the
    manager. The list is empty in code; the demo NetworkManager prefab ships a `SceneCondition`.
  - Built-in conditions: `SceneCondition` (Normal), `DistanceCondition` and `GridCondition` (Timed, re-checked on an
    interval), `OwnerOnlyCondition`, `HostOnlyCondition`, `MatchCondition`.
  - A custom condition derives from `ObserverCondition` and implements
    `bool ConditionMet(NetworkConnection connection, bool currentlyAdded, out bool notProcessed)` and
    `ObserverConditionType GetConditionType()` (`Runtime/Observing/ObserverCondition.cs`).
  - Force a re-check with `ServerManager.Objects.RebuildObservers(...)` (overloads per object, connection or lists,
    `Runtime/Managing/Server/Object/ServerObjects.Observers.cs`).
  - A connection that does not observe a NetworkObject receives no messages for it.
- **Fog of war against the command bus.** One global `ObserversRpc` sends every command to every client, so enemies
  would learn hidden orders. Either make units NetworkObjects with a visibility condition, or send each client only
  the visible units' intents with `[TargetRpc]`, plus a snapshot of newly revealed units when they come into view.
  **[rec, inference]**
- **Bandwidth per unit.** Budget bytes per unit per second: intents are event-driven (bytes per order), marks are
  periodic (10 bytes a mark in the co-op game). Avoid a NetworkTransform on hundreds of units. FishNet's per-observer
  Level of Detail is a Pro feature **[docs]**, not tried here; the co-op game, on the free package, avoided needing
  it by syncing intent **[proven decision]**.
- **Ticks, not frames.** The co-op game ran its world in `Update`, ordered by `seq` **[proven]**. For an RTS run the
  simulation in fixed steps on `TimeManager.OnTick` (events `OnPreTick`, `OnTick`, `OnPostTick`; `_tickRate = 30` by
  default in `Runtime/Managing/Timing/TimeManager.cs`, 4.7.5) and stamp each order with the tick it applies on, so
  server and clients advance unit logic in equal steps **[docs + rec]**. Physics on ticks: TimeManager
  `PhysicsMode.TimeManager` **[docs]**.
- **Lockstep is the other model.** Every client simulates everything from the same orders; only orders travel. It
  needs bit-exact determinism (fixed-point maths, no PhysX or Box2D in the simulation, ordered iteration). Cheap
  bandwidth for thousands of units, hard in Unity, and weak against map hacks because every client knows everything.
  Not proven here; consider it only if server-authoritative bandwidth measures too high. **[rec]**
- **Measure first.** Build a stress lab before the content: N units, a headless server plus 2-4 clients; record server
  CPU per tick, upload per client and client frame time; decide on observers (free) and whether Pro's LOD is worth
  evaluating from the numbers. The co-op
  game did this for 300 NPCs before building on them. **[rec]**

## References

- FishNet observers: https://fish-networking.gitbook.io/docs/guides/features/observers
- Custom conditions: https://fish-networking.gitbook.io/docs/guides/features/observers/custom-conditions
- ObserverManager: https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/observermanager
- Distance condition: https://fish-networking.gitbook.io/docs/fishnet-building-blocks/scriptableobjects/observerconditions/distancecondition
- Level of Detail (Pro): https://fish-networking.gitbook.io/docs/guides/features/level-of-detail
- TimeManager: https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/time-manager
- Building a dedicated server (FishNet): https://fish-networking.gitbook.io/docs/tutorials/simple/building-a-dedicated-server
- Dedicated Server build (Unity 6.6): https://docs.unity.com/en-us/engine/6000.6/manual/platform-specific/dedicated-server/build.md
- FishNet source (4.7.5): `Runtime/Observing/ObserverCondition.cs`, `Runtime/Observing/Conditions/*.cs`,
  `Runtime/Managing/Observing/ObserverManager.cs`, `Runtime/Managing/Server/Object/ServerObjects.Observers.cs`,
  `Runtime/Managing/Timing/TimeManager.cs`, `Runtime/Managing/Timing/PhysicsMode.cs`,
  `Runtime/Managing/Server/ServerManager.cs`, `Demos/Prefabs/NetworkManager.prefab`.
