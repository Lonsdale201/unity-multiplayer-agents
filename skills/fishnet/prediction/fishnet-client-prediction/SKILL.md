---
name: fishnet-client-prediction
description: >-
  Client-side prediction for FishNet action games with [Replicate], [Reconcile] and PredictionRigidbody or
  PredictionRigidbody2D: one input snapshot per tick, press counters and a life id so a respawn never fires an old
  press, Created vs Replayed (a replay restores state, never repeats a one-shot), cooldowns as input-tick
  deadlines, pushes through the body's force queue reconciled with their pending forces, Velocity() and
  AngularVelocity() dropping queued forces, enemy rounds as numbers ticked on the client, explosions and terrain
  holes as reversible pictures, Sim vs Seen poses, one bounded correction, last-breath shots, lethal hit-stop.
  References: reconcile size, replay CPU cost, garbage-free wire code. Use when code uses ReplicateState,
  CreateReconcile, OnReconcile or OnPostReplicateReplay, or the symptom is rubber banding, a shot that fires twice
  or right after respawn, knockback that vanishes or jerks, cooldown desync, an effect repeating on replay, heavy
  reconcile bandwidth or per-tick GC spikes.
metadata:
  uma-author: "Soczó Kristóf"
  uma-contact: "https://github.com/Lonsdale201"
  uma-framework: "fishnet"
  uma-version-tested: "FishNet 4.7.4 - 4.7.5 (free), Unity 6000.6"
  uma-physics: "2d and 3d"
  uma-maturity: "stable"
  uma-last-updated: "2026-12-15"
---

# FishNet client-side prediction for action games

Predict an owned craft, its weapons and the pushes it takes with FishNet's `[Replicate]` / `[Reconcile]`, so a replay
reproduces the server and every picture the player sees stays honest. For shooters, physics brawlers and vehicle
games where damage stays server-final. It does not choose between prediction and a command bus, and it does not cover
lag-compensated hitscan.

Applies to: 2D and 3D. The worked example is a 2D physics dogfight (up to 12 craft, 50 Hz tick, dedicated Linux
server or listen host) on `PredictionRigidbody2D`. `PredictionRigidbody` (3D) has the same force queue, the same
`Velocity()` behaviour and the same reconcile in 4.7.5; differences are named where they exist. The one 2D-only
measurement (the replay reproduces itself bit for bit) is marked in `references/replay-cost.md`.

## When to use this skill

- The code has `[Replicate]`, `[Reconcile]`, `ReplicateState`, `CreateReconcile`, `PredictionRigidbody` /
  `PredictionRigidbody2D`, or subscribes to `PredictionManager.OnReconcile` / `OnPostReplicateReplay`.
- A weapon, ability, boost or knockback is being added to a predicted object.
- The symptom is rubber banding after a push, a shot right after respawn, a charged weapon firing at once, a sound
  or effect repeating on every replay, a cooldown that differs between owner and server, a push that vanishes when
  braking, or a round that is drawn and then disappears.
- Reconcile bandwidth, replay CPU or garbage at 30-60 Hz: start here, then the references.

## The loop

```
Input System callback -> pending press counter
Update:  press + held + aim published TOGETHER as one snapshot
OnTick:  build the replicate data (life, server-tick estimate, quantised input, press counters)
Replicate(data, state): one rule step (motor + weapons) -> body.Simulate()
OnPostTick, CreateReconcile: body + game state + pending pushes + receipts, at one snapshot boundary
Reconcile: FishNet restores every object, then replays the stored inputs after the state tick
```

## Input: one snapshot, counted presses, a life [proven]

- **Publish press, held and aim together**, once per Update, into the snapshot the tick reads. A callback that set
  the press while Update still published the old held value made a charged weapon fire at once.
- **Count presses, do not sample them.** Send a cumulative counter per button. A tap between two ticks cannot vanish,
  and a repeated input is harmless because the count did not change. The weapon's own rule decides whether a press
  with the button already released still counts.
- **Render/tick ratio is not constant.** Test one Update per tick AND several Updates before one tick: several
  Updates once erased a cursor value the tick had not consumed yet.
- **Life identity.** Put the craft's life version in the input; the replicate turns an input from another life into
  default. After a respawn or while input is disabled, set `inputReady = false`; only a created input with every
  button released re-arms it, and that tick takes no action. An old press counter or a button held through the
  respawn otherwise fires in the new life. A render-side "just respawned" flag does not fix it.
- **Replay never reads live input.** Mouse, UI and key state are read only when the input is created. Settings that
  shape intent (sensitivity, bindings) are applied on the client and travel inside the input; the server does not
  recompute them from its own config.
- Test with real Input System events, not only a scripted pilot: the scripted pilot bypassed the race that shipped.

## Created, Replayed, Future [docs + proven]

`ReplicateState` flags in 4.7.5: `Ticked`, `Replayed`, `Created`. Helpers: `ContainsCreated()`, `ContainsReplayed()`
(`IsReplayed()` is obsolete), `IsFuture()` (`Replayed` alone: an input FishNet invented, no real data).

- A replay recomputes state (ammo, cooldowns, cast phase). It never spawns a second picture, sound or round.
- On a tick without a created input, repeat the last created one for a few ticks (5 at 50 Hz on the server), so
  one late packet does not cut the engine. A client predicting someone else's craft may hold longer; it only moves a
  picture. Press counters keep the repeat from inventing a new press.
- **Read the replay flag inside the replicate body.** A game-level "replaying" flag set around the body is already
  false when the body returns; a one-shot raised after it (a trace, an event, a forced shot) then fires on every
  replay of a remote craft. Measured: one wave-forced shot traced 9-10 times per wave on each client.

```csharp
[Replicate]
private void RunInput(CraftInput input, ReplicateState state = ReplicateState.Invalid,
                      Channel channel = Channel.Unreliable)
{
    bool replayed = state.ContainsReplayed();            // capture here, not in a field set by the caller
    bool fired = _weapons.Step(input, input.GetTick());  // ammo and cooldowns recomputed on every run
    _motor.Step(input, _body);
    _body.Simulate();
    _forces.SimulationCompleted();
    if (fired && !replayed && (IsOwner || IsServerInitialized))
        _effects.PlayMuzzle();                           // one-shot: first run only
}
```

- Everything that changes the next tick's result is either recomputed from the recorded input or restored from the
  reconcile state. For every new state field find BOTH the capture in `CreateReconcile` and the restore in the
  reconcile method; a timer the reconcile never restores is not network state.

## Cooldowns, deadlines and abilities live in input ticks [proven]

- Replay steps the weapons again, on the replayed input's tick. A deadline stored as "now" or as server time lands
  on the wrong tick. Store `NextReadyTick` in input ticks inside the command and compute it with one shared helper.
  Before this fix about half of the held wave shots at 80 ms RTT were never drawn on the owner.
- Ammo that is not in the reconcile state must not be paid twice by a replay.
- An ability on timers and input edges (a boost earned by 1.25 s off the throttle, then 0.7 s of extra thrust) keeps
  its whole state in a small struct, stepped by a pure rule from the replicated input, inside the reconcile state.
  Edges come from the replicated input (released -> pressed between two input ticks), never from live input. Reset
  it wherever the craft stops being free (landed, halted, dead). The motion effect goes inside the predicted motor
  step; its look (a trail) only reads the state. Passed PlayMode tests inside FishNet's prediction step; not yet
  measured under latency **[experimental]**.
- A server-drawn object (a homing missile the clients only draw) needs no prediction for a new behaviour; a server
  limit (two alive per owner) travels as an existing status flag, not a new field.

## Pushes go through the body's force queue [docs + proven]

- Every external force on a predicted body goes through one adapter onto the `PredictionRigidbody(2D)` queue, consumed
  by `Simulate()` inside the replicate. Never step physics or write velocity or position from an explosion callback.
- **FishNet does not send the pending queue.** In 4.7.5 `WritePredictionRigidbody2D` and `WritePredictionRigidbody`
  write the body state and a `null` force list, and `Reconcile(pr)` replaces the local queue with that empty list. A
  push queued after a physics step but not yet simulated is lost unless your own state carries it.
- **Body, pending pushes and receipts reconcile together.** Restore the body, then re-queue the pending pushes, then
  restore the predicted claims and receipts (which shots already pushed this life). Clear the adapter's copy only
  after `Simulate()` consumed it. Keep centre force, force at a point and pure torque as separate kinds: a centre push
  restored as a positional force spun the craft once the body stood somewhere else.

```csharp
// in the reconcile method, in this order
_body.Reconcile(state.Body);            // FishNet: body state, queue replaced by the received (empty) list
_forces.Restore(state.PendingPushes);   // re-queue what the server had not simulated yet
_claims.Restore(state.Receipts);        // pushes this life already took: no double push on replay
```

- **`Velocity()` and `AngularVelocity()` drop queued forces** (4.7.5, both classes). `Velocity(v)` removes pending
  `AddForce` and `AddRelativeForce` entries (3D also `AddExplosiveForce`). `AngularVelocity(w)` removes `AddTorque` and
  `AddForceAtPosition` (3D also `AddRelativeTorque`). `ClearVelocities()` calls both. A brake written as "velocity 0"
  erased a shove that was already queued.

```csharp
// WRONG: also deletes a knockback queued earlier this tick
_body.Velocity(Vector3.zero);
// RIGHT: an opposing force through the same queue (3D: _body.Rigidbody.linearVelocity)
_body.AddForce(-_body.Rigidbody2D.linearVelocity * _brakeGain);
```

- Forced respawn or teleport corrections are a different operation from gameplay pushes; they may clear the queue.
- **The push anchor carries its own tick.** Stamp the pre-push pose with the tick of the state the last physics step
  left: `n` when the push arrives after tick n's physics (a contact explosion), `n - 1` when it arrives at the start
  of n (a travelling wave front, a fuse, a collision inside the replicate). Stamping it always `n` froze the craft for
  a tick and then jumped it 1-2 world units (u) on every push.
- A predicted push needs its own proof of a good picture: a correct end velocity says nothing about the frame-to-frame
  path, the hand-off, or a wall the old offset carried the craft through.

## Predicted rounds: numbers on the client, the server's rule [proven]

- One rule interface per round type, called by the server component AND the client tick: contact accepted, fuse,
  range, sweep radius, the sweep itself (first hit along the path), ballistics, explosion point on a surface, the
  push a wave gives a flying round.
- **Rounds are numbers on the client, not colliding bodies.** A round never stops on another round, because a client
  cannot predict a contact it cannot see. Keep every round kind in one "is a round" list the contact rule checks first.
- **Own round:** launched on the shooter's input tick. Under client-side prediction the server runs that input on
  the same tick, so for a shot aimed at the present it neither rewinds hulls nor fast-forwards the round. The input
  marks such a shot with a flag; the flag asks for LESS compensation, so a modified client gains nothing by it.
- **Someone else's round:** seeded from the server's birth message, its server tick mapped onto the client's grid,
  then fast-forwarded (4-13 ticks in the first step) while sweeping craft at their recorded pose for each past tick.
  The next replay picks up a past contact's push. If a later server frame shows the round was pushed in flight, the
  client round follows the server.
- **Age from the server launch, not the input tick.** The server runs pilots' inputs with varying delay; ages from
  input ticks put a fifth of wave pushes 1-3 ticks off.
- Compare times computed from two ticks with a tolerance; an integer fuse otherwise fires a tick late at random.
- Warm up the whole path at load (types, first explosion, first death picture): each first call in a fresh Mono
  process cost 13-46 ms in its own frame and looked like a netcode bug.

## Explosions, holes and deaths are reversible pictures [proven]

- A predicted explosion may push the own craft (reversible, above) and draw at once. It never removes HP and never
  shows a death early.
- Bodies hit by one prediction are claimed together; if any part is refused, every claim and picture is withdrawn.
  Confirmation checks place AND direct target AND the target's life: a nearby other craft, an old life or a wall/craft
  mix-up is not a match.
- A wave travelling outward pushes each body once, when its front reaches it. The client predicts the same sweep for
  the next tick, and the drawn ring runs on the same clock as the push (a ring started at display time put the push
  1.6-3.1 u ahead of the drawn front).
- **Destructible terrain cannot be rolled back.** Draw the predicted hole on a separate "pending" mask only; only the
  server's ordered, quantised carve event cuts the collider and replaces the pending hole. A refuted contact or a
  withdrawn explosion erases it; pass the shot id so the withdrawal finds it. Wire format, checkpoint, joiners and
  rematch: `fishnet-destructible-terrain`.
- **Last breath:** the owner runs ahead by the input wait, so it can fire after the server already decided its death.
  Let the server accept a press from the same life when the input's server-tick estimate is within the input wait
  after the death tick and the server runs it at most ~15 ticks (50 Hz) after the death; the round leaves the wreck
  where the server has it. Otherwise the drawn round simply vanished.
- **Lethal hit-stop:** when the server's own damage rule, with the same inputs, prices a predicted hit at or above the
  known hull, freeze the own picture on the hit with a small shake until the server's death arrives, or a bounded
  timeout (RTT + 12 ticks). Picture only: physics keeps predicting, no HP change or death effect early.

## Sim and Seen, and the one correction [proven]

Name both poses in every measurement: **Sim** is the rule/physics pose, **Seen** the drawn model. Visible-hit tests
use Seen (the actual render transform); the authoritative body never moves to the picture. Correct with one bounded
blend toward the current authoritative pose (tau 0.08 s, cap 20 u/s in the example); never re-apply an old fixed
offset after a later wall bounce. Do not hide a continuity bug by removing force or growing the interpolation buffer
blindly: measure Sim/Seen path, start of motion, receipt, largest frame jump, angle jump and hand-off end, on the
owner AND an observer. Server-run bots are observed craft too; their open picture problem: `fishnet-server-bots`.

## Cost: bandwidth, CPU, garbage [proven + docs]

- **Reconcile size.** 4.7.5 writes the whole reconcile state to every observer while resends remain (the delta
  writers sit behind `#if DO_NOT_USE`). At 12 craft and 50 Hz it was the largest message kind (~180 B per craft per
  tick per receiver). A hand-written lossless serializer with a presence mask cut it 22-23%. See
  `references/reconcile-size.md`.
- **Replay CPU.** Nearly every tick reconciles and replays every predicted object over the whole physics scene;
  0.54-0.80 ms per replayed tick at 7 craft, 56-76% of the client's tick time. The server's input buffer
  (`SetMaximumServerReplicates`) trades ~13 ms of input latency per step for fewer owner corrections. See
  `references/replay-cost.md`.
- **Garbage.** 0.7-0.8 MB/s at 50 Hz with 7 craft came mostly from the game's own code, then from generated array
  readers. See `references/wire-without-garbage.md`.

## Traps

- **Shot fired right after respawn** -> old press counter or held button crossed the life -> life id in the input,
  re-arm only on a created all-released input.
- **Charged shot fires at once** -> press and held published at different moments -> one snapshot per Update.
- **Owner misses half of its own held shots at latency** -> cooldown stored as present or server time -> deadline
  in input ticks.
- **A one-shot fires once per replay** -> replay flag read after the replicate body ended -> capture it inside.
- **Push vanishes when braking or steering** -> `Velocity()` / `AngularVelocity()` removed the queued force ->
  opposing force or torque through the queue.
- **Push lost on reconcile** -> FishNet sends no pending forces -> carry pending pushes in your state, restore after
  `Reconcile`.
- **Craft freezes a tick, then jumps on every push** -> anchor stamped with the wrong tick -> the state's own tick.
- **Round explodes on another round on the server only** -> the contact rule's round list missed a kind -> one list,
  a test that walks every rule.
- **First shot of a run hitches 13-46 ms** -> first-call JIT in a fresh process -> warm-up, not a looser threshold.
- **Phantom own shots (drawn, never confirmed) grow with load** (8% at 4 craft, 15-44% at 8-12) -> remote inputs and
  pushes the client could not know -> track the rate as a load metric; it is not one bug.

## Cross-references

- `fishnet-architecture` to decide whether the object should be predicted at all.
- `fishnet-time-and-identity` for input tick vs server tick vs display clock, shot keys and life versions.
- `fishnet-net-lab` to prove a prediction change under latency, loss and load before shipping it.

## What this skill does NOT cover

- Choosing prediction vs a server-authoritative command bus, and NetworkTransform-only games.
- Lag compensation and collider rollback for hitscan (FishNet Pro; not used or tested here).
- A world-wide slow motion under prediction, hosting, transports and Relay.

## References

- FishNet documentation:
  - Client-side prediction overview: <https://fish-networking.gitbook.io/docs/guides/features/prediction>
  - Creating prediction code: <https://fish-networking.gitbook.io/docs/guides/features/prediction/creating-code>
  - ReplicateState: <https://fish-networking.gitbook.io/docs/guides/features/prediction/creating-code/understanding-replicatestate>
  - PredictionRigidbody: <https://fish-networking.gitbook.io/docs/guides/features/prediction/predictionrigidbody>
  - PredictionManager settings: <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/predictionmanager>
- FishNet source (4.7.5, paths relative to the package root):
  - `Runtime/Object/Prediction/ReplicateState.cs` (flags, `IsFuture`, obsolete `IsReplayed`)
  - `Runtime/Object/Prediction/PredictionRigidbody2D.cs`, `Runtime/Object/Prediction/PredictionRigidbody.cs`
    (`Velocity`, `AngularVelocity`, `RemoveForces`, `Simulate`, `Reconcile`, the serializers writing a `null` list)
  - `Runtime/Object/NetworkBehaviour/NetworkBehaviour.Prediction.cs` (`Server_SendReconcileRpc`, `DO_NOT_USE`)
  - `Runtime/Managing/Prediction/PredictionManager.cs` (reconcile and replay loop)
- Detailed material: `references/reconcile-size.md`, `references/replay-cost.md`,
  `references/wire-without-garbage.md`.
