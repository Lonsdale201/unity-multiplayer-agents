# Projectiles and flight timers inside a slow-motion window

Read this when rounds, mines, homing missiles, tethers or expanding waves fly through a slow-motion window. The
worked example is a 2D physics dogfight at 50 Hz with ballistic rounds, airburst rounds, mines, homing missiles and
a tether weapon; the depth was 0.35x for 4.5 s.

## Two numbers per round

| Number | Clock | Why |
|---|---|---|
| Age: real seconds since launch, `ticks since launch x TickDelta` | real ticks | It names a server step. Server frames, contact ages and the age a predicted push lands at are keyed by it. |
| Distance flown between two ages | world time | The server's body moves `TickDelta x scale` per tick. |

The step that takes a round from age `a` to `a + TickDelta` is the physics of server tick `launch + a / TickDelta`,
with the world step `TickDelta x scale(that tick)`. Every client path must integrate with these steps:

- the own shot drawn before the server's copy is born;
- a round flown on the client's own ticks (predicted rounds, push probes);
- a remote or adopted round extrapolated past its newest server frame.

On a client the launch tick is a local tick; map it to the server tick it stands for with the same offset the
present tick uses (`fishnet-slow-motion` section 3).

```csharp
// Ballistic flight between two ages, step for step with the server. Matches Box2D's semi-implicit Euler with
// its damping divisor; reproduce your own engine's integrator (PhysX damps differently) and test it against the body.
public static Vector2 Fly(Vector2 pos, Vector2 vel, Vector2 gravity, float damping,
                          float fromAge, float toAge, float tickDelta, double serverLaunch, out Vector2 velOut)
{
    int steps = Mathf.RoundToInt((toAge - fromAge) / tickDelta);
    for (int i = 0; i < steps; i++)
    {
        double tick = serverLaunch + Math.Floor((fromAge + i * tickDelta) / tickDelta + 1e-3);
        float world = tickDelta * WorldClock.ScaleAt(tick);
        vel = (vel + gravity * world) / (1f + damping * world);
        pos += vel * world;
    }
    velOut = vel;
    return pos;
}
```

Outside a window this must equal the old full-speed sampler step for step. The source game checks whether any
window touches the span first and falls back to the old code, so normal play is bit-identical **[proven]**.

## The three clock-mixing bugs **[proven]**

1. The own shot before its server birth was drawn with its real age and full-speed ballistics. In slow motion it ran
   ahead, and the birth pulled it back.
2. A drawn round past its newest server frame added world seconds to a real age. The picture's age lagged its
   position, so it flew past its contact point and was pulled back onto it.
3. The first version drew rounds from the server's frames around a window instead of flying them on the client's
   ticks. Every round in flight switched source when the window began (a jump), and another pilot's blasts were no
   longer predicted, so their pushes arrived late, with the server's correction.

Two pictures had the same fault: a confirmed blast's ring expanded in real time while the server's wave front
expanded in world time, so the ring ran ahead of its push; and the visual age of a homing missile and of a mine,
computed from the difference of real and world seconds, sat on its lower clamp for the whole window.

The fix in one sentence: the age stays real, only the distance slows, and every path asks the same world-step helper.

## Measured

Local dedicated server, chance 1.0, 4.5 s at 0.35x, two scripted combat clients at 40 ms plus 5 ms jitter, 4 bots,
140 s, about 22 windows per run. Error = drawn round vs the server's round at the same flight age.

| Case | Inside a window | Outside |
|---|---|---|
| Before, heavy ballistic round | p50 0.63 u, p90 1.13 u, 150-162 of 1000 samples above 1 u | p50 0.001 u |
| After, heavy ballistic round | p50 0.000 u, p90 0.002-0.005 u, 2-14 of 1000 above 1 u | unchanged |
| After, own heavy round | p90 0.002-0.003 u (before: p90 0.90 u) | unchanged |
| After, blast round | p90 0.008-0.012 u; own p90 0.024-0.028 u | unchanged |
| Own rounds stepping back | 6.5 -> 0.42-0.45 per 1000 steps | |

Over a real network (two scripted clients, 8 windows, 36 s): inside p50 0.002 u, p90 0.017-0.037 u; outside p90
0.013-0.018 u. The server's behaviour did not change for this fix; only clients changed, so the wire stayed compatible.

## Flight timers in world seconds

Every timer that stands for a distance reads world seconds; the source game had these on real time first, and at
0.35x the blast round burst at a third of its range **[proven]**.

| Timer kind | Helper |
|---|---|
| Fuse, arming delay, lifetime, muzzle grace, self-harm grace stamped on this machine's tick clock | `WorldSince(stamp, now)`: map the stamp's local tick to its server tick, integrate |
| Times already on the server's clock (a tether's peg times, a wave's birth) | `Seconds(fromServerTick, toServerTick)` |
| A flight phase between two ages of one round | integrate from the launch's server tick, as above |
| A predicted fuse tick (mine, timed round) | walk ticks from the trigger tick, summing `TickDelta x scale(tick)`, until the fuse is burnt |

The predicted fuse walk gives the client and the server the same burst tick inside a window; test that equality.

Stays on real ticks: fire cadence, cooldowns, respawn, match time, a path re-plan budget. A rocket motor that adds
force every physics step is already slowed by the shorter step; do not slow it twice.

Inventory before editing: list every timer of every weapon with its clock and its owner (server, client copy, both).
The source game's list covered blast and EMP fuses, muzzle grace, airburst range, a bullet's self-harm grace, mine
arming, life and fuse, the homing missile's age, speed profile, steering, stuck, lost and short-circuit timers, and
the tether's path, pegs, life and reel.

## Tests worth keeping

- Outside a window every helper returns the real difference to the bit.
- A fused round's range is the same inside and outside a window.
- The client's predicted round asks the same age, and reaches the same position, as the server's round.
- A mine's predicted burst tick equals the server's tick inside a window.
- A tether's path and reel run on world time.
- The sampler with no window equals the old sampler; step by step equals one span; backwards equals forwards
  reversed; a push at an age lands where the server's push does.
