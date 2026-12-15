# Replay: what it costs and whether it reproduces

Read this when the client's CPU goes into prediction, when the own craft "jerks sometimes", or before tuning the
server's input buffer. The loop and the buffer apply to 2D and 3D; the reproduction result was measured on
Physics2D only.

## The loop [docs]

`PredictionManager` (4.7.5, `Runtime/Managing/Prediction/PredictionManager.cs`), once per received state, before
`OnTick`:

```
OnPreReconcile, OnReconcile            every predicted object restores its state
Physics.SyncTransforms, Physics2D.SyncTransforms   (PhysicsMode == TimeManager)
for each tick from the state tick + 1 up to, not including, the present:
    OnPreReplicateReplay, OnReplicateReplay, physics step, OnPostReplicateReplay
OnPostReconcile
```

- The physics step is `TimeManager.SimulatePhysics`, which calls `Physics.Simulate` AND `Physics2D.Simulate` on the
  whole default scene: terrain, rounds and every hull, not only the predicted bodies. Only with
  `PhysicsMode.TimeManager`; in `Unity` or `Disabled` mode a replay steps no physics. A 3D game's resting bodies and
  side scenes: `unity-3d-physics-worlds`.
- The step is skipped when `TickDelta x GetPhysicsTimeScale()` is not above zero.
- With `_reduceReconcilesWithFramerate` on (the default), a client whose frame rate falls below
  `_minimumClientReconcileFramerate` (default 50) reconciles at most once per 0.25 s. A 30 fps client therefore
  corrects far less often than a 60 fps one; name the frame rate in every replay measurement.

**Read the restored position from the state, not the body.** `Rigidbody2D.SetState` writes position and rotation
through the transform (`transform.position`; the 3D `Rigidbody.SetState` writes `transform.localPosition`) and sets
velocity on the body at once (`Runtime/Generated/Component/Prediction/RigidbodyState.cs`, 4.7.5). Inside
`OnReconcile`, `Rigidbody2D.position` / `Rigidbody.position` is still the present pose until the SyncTransforms
that follows. The first drift trace read the body and reported 2 u "errors" that were the round trip's travel.

## The cost [proven]

FishNet 4.7.5, Unity 6000.6 IL2CPP, 50 Hz, 2D dogfight, client and server on one laptop:

| Measure | Result |
|---|---|
| Reconciles per second | about 40-43: nearly every tick, and each one replays every predicted object |
| Replay length (p50) | 10 ticks at 80 ms ±10 ms added to the round trip (lab delay); 13-14 ticks at 150 ms ±25 ms added |
| Replayed ticks per second | 420-460; 530-590 on the bad network |
| 7 craft, 1 client | 0.54-0.80 ms per replayed tick, 250-340 ms/s: 56-76% of the client's tick time |
| One replayed tick, 7 craft | physics step ~0.31 ms; the game's replicate code ~0.23 ms (~33 µs per craft) |
| 12 craft, 5 clients on one laptop | 1.0-1.3 ms per replayed tick, 540-570 ms/s |

The replay is the client's largest CPU item. It grows with predicted objects x replay length x reconcile rate.

## Does the replay reproduce itself? [proven, Physics2D only]

In 25-32% of the own craft's reconciles the server's velocity at the state tick matched the first prediction within
0.001 u/s. In those, the replay ended where the first prediction had been: p50 0.00000 u, p90 0.0013 u, also between
a Linux IL2CPP server and a Windows IL2CPP client. The legacy Physics2D replay adds no noise of its own: every
correction is a real difference from the server. Look for the cause in what the client could not know, and leave the
engine alone. PhysX (3D) was not measured; run the same comparison before assuming it.

## What the corrections were [proven]

Rows: the own craft's position after the replay minus its first prediction, 7-12 craft bot brawl.

- Corrections of 0.3 u or more: 105-113 per minute at 80 ms, about 225 per minute at 150 ms.
- Within 0.4 s before a big correction, compared with any reconcile: the craft's own damage was 1.5-2.5 times as
  likely, a server shove 1.5-2.7 times, contact with another hull about 2 times (bad network).
- Held inputs: 31% (80 ms) and 47% (150 ms) of the big corrections had, in their window, a tick where the server got
  no input in time and repeated the previous one. A reconcile containing such a tick was big 32% of the time; other
  reconciles 3.5% (80 ms) and 10.7% (150 ms). The client predicted with the input it really pressed; the server flew
  the old one.

## The server's input buffer is a correction knob [docs + proven]

`PredictionManager` "Maximum Server Replicates" (`_maximumServerReplicates`, default 15, shown when Drop Excessive
Replicates is on; `SetMaximumServerReplicates(byte)` at runtime, clamped to 2-255): the most inputs the server keeps
queued per object; past it the oldest is discarded. It decides how often a late input finds the queue empty. The
example game had lowered it to 2 for shot latency. A/B at 2, 3 and 4; 1 client and 6 bots, 90 s each:

| Buffer | Big corrections/min, 80 ms | 150 ms ±25, 2% loss | Held inputs/s (80 / 150 ms) | Input created -> server ran it, p50 |
|---|---|---|---|---|
| 2 | 89-122 | 244 | 1.5-1.8 / 6.6 | 135 ms / 208 ms |
| 3 | 51 | 140 | 0.5 / 2.8 | 148 ms / 220 ms |
| 4 | 41 | 72 | 0.3 / 1.1 | 161 ms / 233 ms |

Each buffer step costs about 13 ms on the input's way to the server (wall clock, both processes on one machine) and
one more replayed tick per reconcile (+~40 replayed ticks/s). It buys fewer held inputs, so fewer corrections of the
own craft. Choose per game and write the choice down: a twitch shooter may accept the jerks for the latency; a
flight game with momentum feels the jerks more than 13 ms. Read the value from the server's config at start and call
`SetMaximumServerReplicates`, so an A/B needs no rebuild.

## Ways to lower the cost [rec]

None measured yet.

1. Step fewer bodies per replayed tick: a physics scene of only the predicted craft plus static geometry; for 2D, a
   Unity 6.6 2D Physics Core world with snapshot and restore (`unity-2d-physics-worlds`); an own motion step for
   craft that touch nothing.
2. Replay less often: skip a reconcile whose every state matches the prediction. That needs a change inside
   FishNet's loop, because the loop replays all objects together.
3. Make the per-object replicate code cheaper (about 33 µs per craft per tick in the example).

## Documentation

- FishNet PredictionManager settings: <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/predictionmanager>
- Unity `Physics2D.SyncTransforms`: <https://docs.unity3d.com/ScriptReference/Physics2D.SyncTransforms.html>
- Unity `Physics.SyncTransforms`: <https://docs.unity3d.com/ScriptReference/Physics.SyncTransforms.html>
- Unity `Physics2D.Simulate`: <https://docs.unity3d.com/ScriptReference/Physics2D.Simulate.html>
- Unity `Physics.Simulate`: <https://docs.unity3d.com/ScriptReference/Physics.Simulate.html>
