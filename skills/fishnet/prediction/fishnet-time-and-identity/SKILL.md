---
name: fishnet-time-and-identity
description: >-
  Names every clock and identity in a FishNet game: owner input tick (TimeManager.LocalTick), the owner's
  server-tick estimate (TimeManager.Tick on a client), the authoritative server tick, one display clock, replay
  and state ticks (ClientReplayTick, ServerReplayTick), unscaled and wall time; shared timers as start plus
  duration; announced future events that carry their server tick; shot keys (owner, life, weapon, input tick,
  barrel), life versions and world epochs instead of instance ids or GetHashCode; append-only wire enums and
  protocol version bumps; tick dropping and the catch-up spiral. Use when code subtracts ticks taken on different
  machines or uses GetPreciseTick, TicksToTime or LastPacketTick, or the symptom is an event firing one tick late
  at random, a timer that differs between clients or for a late joiner, shots lost or doubled by dedupe, an old
  effect hitting a respawned player, pictures jumping when the tick mapping steps, or a server that never recovers
  after one long frame.
metadata:
  uma-author: "Soczó Kristóf"
  uma-contact: "https://github.com/Lonsdale201"
  uma-framework: "fishnet"
  uma-version-tested: "FishNet 4.7.4 - 4.7.5 (free), Unity 6000.6"
  uma-physics: "none"
  uma-maturity: "stable"
  uma-last-updated: "2026-12-15"
---

# FishNet: name every clock, identify every event

Give every time value in a FishNet game a named domain, and every network event an identity that survives replays,
respawns, world resets and late joins. For any FishNet game: prediction shooters, co-op command-bus games, RTS. It
does not cover the prediction loop itself or the full rules of a world-wide slow motion.

Applies to: any FishNet game; no physics engine dependency. Worked examples: a 2D physics dogfight with client-side
prediction (up to 12 players, 50 Hz, dedicated server or listen host) and a co-op simulation on a listen host driven
by a command bus.

## When to use this skill

- The code reads `TimeManager.LocalTick`, `TimeManager.Tick`, `GetPreciseTick`, `TicksToTime`, `LastPacketTick`,
  `PredictionManager.ClientReplayTick` / `ServerReplayTick` / `ClientStateTick` / `ServerStateTick`, or uses
  `Time.time` in network code.
- An id is built from `GetInstanceID()`, an object name or `GetHashCode()`.
- The symptom is an event one tick late at random, a countdown that differs per client or for a late joiner, a shot
  that dedupe swallowed or doubled, a late hit landing on a respawned player, pictures that jump 60-80 ms forward
  and back, or a server whose frames grow after one spike and never recover.

## Every time value has a named domain [proven + docs]

| Time | FishNet source | Use it for | Typical misuse |
|---|---|---|---|
| Owner's input tick | `TimeManager.LocalTick` on the owner; `GetTick()` of the replicate data | own commands, shot ids, own replay history, cooldown deadlines | subtracting another machine's tick from it as "latency" |
| Owner's estimate of the server tick | `TimeManager.Tick` on a client, copied into the input | a bounded server-side catch-up | an unbounded rewind the client dictates |
| Authoritative server tick | `TimeManager.Tick` on the server; the tick stamped in world messages | when a server event happened, body snapshots | showing it on arrival instead of at its display time |
| Display clock | derived, one per client (below) | when a picture is drawn: rounds, explosions, hazards | taking the local spawn moment as the shared birth time |
| Replay and state ticks | `PredictionManager.ClientReplayTick` / `ServerReplayTick`, `ClientStateTick` / `ServerStateTick` | replay and reconcile of locally predicted pushes, also on others' bodies | using a remote replicate's server tick as a local push key |
| Unscaled and wall time | `Time.unscaledTime`, `Time.realtimeSinceStartupAsDouble`, UTC | local VFX, timeouts, measurement; UTC for session search | claiming one-way latency between peers from UTC differences |

FishNet facts (4.7.5, `Runtime/Managing/Timing/TimeManager.cs`) [docs]:

- `LocalTick` only increases; on the server it returns `Tick`. On a client `Tick` is an estimate of the server tick
  that may move backwards as timing adjusts. Use `LocalTick` for keys and ordering on a client.
- `TimeManager` ticks on `Time.unscaledDeltaTime`; `Time.timeScale` does not change the tick rate.
- `LocalTickToTick(localTick)` converts with the current difference between the two, so its answer moves with the
  estimate.

Write the domain in the variable name or the comment. Most "it fires one tick late at random" bugs are a value from
one domain compared with another, or two tick-derived times compared without a tolerance.

```csharp
// WRONG: this client's input tick minus the server's tick: two machines, two domains
uint age = TimeManager.LocalTick - msg.ServerTick;
// RIGHT: both sides on this client's display clock, in seconds
double age = DisplaySeconds() - msg.ServerTick * TimeManager.TickDelta;
```

## One display clock, and a smoothed picture offset [proven]

- Map the owner's ticks onto the server's from the own reconcile: the state answers an input tick (`GetTick()`) and
  names the server tick that ran it (put it in the state). `offset = serverTick - inputTick`. Display time in the
  example: `(LocalTick - 2 + GetTickPercentAsDouble() + offset) * TickDelta`; the predicted craft are drawn between
  the last two completed ticks, so everything else shows that same moment.
- Every picture reads that one clock: craft, rounds, explosions, waves, contact effects. Two display clocks in one
  frame (the world on a buffered clock, the craft on the present) split one event into two moments.
- **Smooth the picture's clock, never the simulation's mapping.** The raw offset moves in steps: one state arriving
  a tick late changes it by 3-4 ticks, and any snap rule applies that at once. Every picture on a raw clock then
  jumps 60-80 ms forward and back (1.2-1.6 world units at 20 units/s). Keep two values:
  - the raw mapping, for simulation: catch-up, announced ticks, replay keys and any anchor a rule reads must match
    the server to the tick;
  - a picture offset that follows it exponentially (tau 0.2 s), its rate capped at ±0.4 tick per tick, so the
    picture runs at 0.6-1.4x speed and never backwards; it snaps only on a gap above 25 ticks (a respawn or a
    reconnect).

```csharp
static double Follow(double shown, double target, double realSeconds, double tickDelta)
{
    double gap = target - shown;
    if (System.Math.Abs(gap) > 25) return target;                    // respawn, reconnect
    double step = gap * (1 - System.Math.Exp(-realSeconds / 0.2));
    double cap = 0.4 * realSeconds / tickDelta;                       // ±0.4 tick per tick
    return shown + System.Math.Clamp(step, -cap, cap);
}
```

| Network (lab A/B, half the clients on the raw clock) | Raw clock | Smoothed picture |
|---|---|---|
| 150 ms ±25 ms, 2% loss, 30 fps | 8 steps of 3-4 ticks, forward and back | 0 steps above 1.5 ticks; at most 2.85 ticks behind raw during a step |
| 80 ms ±10 ms | no steps | within 0.4 tick of raw |

Check first what actually reads the clock: in the example the remote craft were drawn on the local predicted tick,
so this fix moved rounds and effects but not a single craft.

## Shared timers: start + duration, never "time left" [proven]

A timer every machine displays (a build timer, another player's cooldown, the round clock) travels as its start and
full duration, in the command and in the snapshot. `Time.time` is capped per frame (a late joiner ran 1-2 s off),
and FishNet's client tick estimate after a heavy load ran 7.5 s ahead for over 10 s. FishNet's `SyncTimer` (4.7.5,
`Runtime/Object/Synchronizing/SyncTimer.cs`) sends the remaining time and counts down from its arrival [docs]: fine
for a HUD countdown that may be off by the one-way delay, not for a timer every machine must agree on.

A clock that held all machines within 0.1-0.2 s, a late joiner from its first second:

```csharp
// Server: authoritative seconds
double ServerSeconds() => _tm.TicksToTime(_tm.GetPreciseTick(TickType.Tick));

// Client: a packet is never early, so the smallest (local - remote) gap over the last 10 s is the offset
double ClientSeconds()
{
    double local = Time.realtimeSinceStartupAsDouble;
    double remote = _tm.TicksToTime(_tm.LastPacketTick.LastRemoteTick);
    _gaps.Add(local, local - remote);     // a 10 s window of samples
    return local - _gaps.Min();
}
```

## Announced future: timed events carry their server tick [proven]

- Announce anything on a timer (a periodic hazard wave, a mine's arm and fuse, a round's fuse) with the server tick
  it fires on, the world epoch and a non-zero emitter id, on a reliable message.
- Clients schedule it on their clock and show it exactly; they never run their own periodic timer.
- A late joiner, a repeated or old message, and an epoch reset must not make an extra event: dedupe by emitter,
  epoch and tick.
- Under client-side prediction the client can then predict the effect of a known future event (the push of the
  announced wave) the same way as its own shots.

## Identity: what pairs, dedupes and expires [proven]

| Id | Meaning |
|---|---|
| Shot key: owner, life, weapon, input tick, barrel | one shot made from one input; each barrel its own key |
| Server projectile id | the round the server tracks; it does not replace the shot key |
| Life version | the current life of a craft or player; a late effect must not touch the new life |
| World epoch | the world before and after a match or map reset; on every world message |
| Weapon or content id | a stable content key, never reused for another item |
| Target + target life + local point | binds a homing round's end picture to the same living target |
| Emitter id + epoch + birth tick | one wave of an arena hazard |

- An id pairs and dedupes; it grants no permission. Validate the sender separately.
- **Never** use a Unity instance id, an object name or `GetHashCode()` as a network identity: they differ per
  process. For seeds and tie-breaks use something meaningful (player index, slot).
- One key per terminal event. A push command that carries its source shot gives one terminal wave per shot; a
  weapon that pulses several times needs a per-pulse event id through the whole wire and reconcile life, or dedupe
  eats every pulse after the first.
- Command enums and sub-act enums on the wire are append-only: the byte is the format (old saves, mixed builds).

## Protocol version [proven]

- Keep a wire version separate from the game version. A shader fix may let an older client play; a broadcast that
  gains a field may not.
- Bump it for every wire field, added or removed message, or change of network meaning; not for a tuned number
  that travels as a value.
- Check it at the door, so a mismatch is refused before the match, not halfway through it. The dogfight checks it
  in the client's hello after the scene has loaded **[proven]**; checking it in FishNet's `Authenticator`, before the
  scene loads, is the better door **[rec]**. Show it in the server list and the status endpoint
  (`fishnet-community-servers`).
- The same protocol number does not prove the same build: record build hashes for client and server.

## Late joiners and the clock [proven]

- Commands that arrive while a joiner restores its snapshot go to an early queue and run after the snapshot and the
  log that follows it.
- A joiner must see announced events still in the future (the wave due in 2 s) and must not replay past ones: keep
  each announcement in the snapshot with its tick.
- The host's own client needs no snapshot (`NetworkConnection.IsLocalClient`); building one anyway cost 6.7 s of a
  9.5 s load.

## Server tick budget and the catch-up spiral [docs + proven]

- `TimeManager` runs as many ticks as real time demands. With tick dropping off, every missed tick runs in one frame
  and an overloaded server never comes out: 1.1-1.9 s frames after one 295 ms tick, at 12 craft **[proven]**. Tick
  dropping caps that debt, but it was never measured under overload here **[rec]**. The budget, the settings and the
  diagnosis: `fishnet-tick-rate-and-budget`.
- A catch-up driven by a client value is bounded on the server: fast-forward or rewind by the owner's estimate only
  up to a fixed limit (0.4 s in the example), never as far as the client says.

## Slow motion: sort clocks by what they measure [proven]

A world-wide slow motion exposes every clock whose domain was never decided. Real ticks measure the player's hands
and the match: input, fire cadence, cooldowns, respawn, the match clock, work budgets. World seconds measure things
that move: a fuse, an arming delay, a lifetime, a guidance phase, a wave front's radius. A fuse left on real time
outruns its slowed round: at 35% speed a wave burst at a third of its range. Decide the domain of every timer before
writing a slow motion; the full rules are in `fishnet-slow-motion`.

## Traps

- **Event fires a tick late at random** -> two tick-derived times compared exactly, or values from two domains ->
  name the domain, compare with a tolerance.
- **Timer differs per client or for a late joiner** -> "time left" sent, or read on `Time.time` -> start + duration on
  a shared clock.
- **Rounds and effects jump forward and back** -> pictures read the raw tick mapping -> a smoothed picture offset;
  the simulation keeps the raw one.
- **Second pulse of a weapon never lands** -> every pulse shares the shot's key -> a per-pulse event id.
- **Late explosion damages the respawned player** -> no life version on the effect -> carry and check it.
- **Extra hazard wave after a reset or on join** -> client-side periodic timer -> announced tick + epoch + emitter id.
- **Server frames grow after one spike** -> tick dropping off -> leave it on or prove the overload case.

## Cross-references

- `fishnet-client-prediction` for replay, reconcile and the pushes these clocks key.
- `fishnet-slow-motion` for scaling motion under prediction and the world-seconds clock.
- `fishnet-coop-command-bus` for snapshots, early queues and late joiners in a command-bus game.

## What this skill does NOT cover

- The prediction loop, input snapshots and reconcile state.
- Lag compensation and collider rollback for hitscan (FishNet Pro; not used or tested here).
- Transport-level RTT measurement and hosting.

## References

- FishNet documentation:
  - TimeManager: <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/time-manager>
  - Configuring the TimeManager for prediction: <https://fish-networking.gitbook.io/docs/guides/features/prediction/configuring-timemanager>
  - PredictionManager settings: <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/predictionmanager>
  - SyncTimer: <https://fish-networking.gitbook.io/docs/guides/features/network-communication/synchronizing/synctimer>
- Unity documentation:
  - `Time.unscaledDeltaTime`: <https://docs.unity3d.com/ScriptReference/Time-unscaledDeltaTime.html>
  - `Time.timeScale`: <https://docs.unity3d.com/ScriptReference/Time-timeScale.html>
- FishNet source (4.7.5, paths relative to the package root):
  - `Runtime/Managing/Timing/TimeManager.cs` (`LocalTick`, `Tick`, `GetPreciseTick`, `TicksToTime`,
    `LocalTickToTick`, `GetTickPercentAsDouble`, `_allowTickDropping`, `_maximumFrameTicks`)
  - `Runtime/Connection/EstimatedTick.cs` (`LastRemoteTick`)
  - `Runtime/Managing/Prediction/PredictionManager.cs` (`ClientReplayTick`, `ServerReplayTick`, `ClientStateTick`,
    `ServerStateTick`)
  - `Runtime/Connection/NetworkConnection.QOL.cs` (`IsLocalClient`)
