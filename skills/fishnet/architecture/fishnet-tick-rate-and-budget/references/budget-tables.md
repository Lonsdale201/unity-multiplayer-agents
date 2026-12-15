# Per-tick budget tables (50 Hz load runs)

Measured on a 2D physics dogfight (PvP, up to 12 craft, 50 Hz tick, client prediction with server-final combat,
dedicated Linux servers and listen hosts), Physics2D (Box2D), FishNet 4.7.4 - 4.7.5, Unity 6000.6. Load runs are an
upper bound: every client fires every weapon, weaves and respawns at once. Rows come from builds a few days apart;
compare within a row's build. How the runs are made and recorded: `fishnet-net-lab`,
[load-and-allocation.md](../../../testing/fishnet-net-lab/references/load-and-allocation.md).

## Server tick

| Server | Build | Craft | Tick p50 / p90 | Longest tick | CPU | Outcome |
|---|---|---|---|---|---|---|
| Dedicated, 2 vCPU shared VPS, real line | release | 8 | 10.1 / 13.9 ms | 172 ms | 0.82 core | held 50 ticks/s |
| Dedicated, same VPS | release | 12 | 12-15 ms average | 40-105 ms, then 295 ms | 1.3 cores | spiral |
| Dedicated, 12-thread laptop, 5 rendering clients beside it | release | 12 | 12.95 / 18.0 ms | 317 ms | 0.97 core | held |
| Dedicated, same laptop, later build | release | 12 | 5.7 ms | - | 0.6 core (625 / 828 ms/s p50 / p90) | held |
| Listen host, same later build, renders 960x540, own craft fights | release | 12 | 8.3 ms | - | 2.4 cores (2367 / 3328 ms/s) | frame p50 / p90 19.1 / 21.7 ms against a 60 fps cap |

- Per craft: ~1.3 ms per craft per tick on the VPS build, so 10 craft ~13 ms and 12 craft ~15.5 ms of 20 ms.
- A development server cost ~25% more per craft; its tick debt ran away at 12 craft where the release server held.
- The spiral run in numbers: after the first 295 ms tick, frames of 1.1-1.9 s; the ticks run inside them averaged
  20-27 ms each; clients saw 1.4-3.5 s frames and the tick going backwards; no recovery while the load stayed.
- A stall that recovered: with nobody connected, 150-290 ms stalls appeared on a shared VPS several times in ten
  minutes (GC 13.5 ms at most, terrain work 0.2-0.4 ms). One of them: frames of 56 / 177 / 137 / 60 ms ran 19 ticks,
  the slowest 120 ms, about 0.35 s of hitch, then normal ticks. The cause is an open problem (CPU steal suspected).
- Idle: the same box at a 60 fps server cap ran 50-55 frames/s and ~0.17 core with two bots flying.

## Where a server tick went (development server, 9 craft)

| Marker | ms per tick |
|---|---|
| `TimeManager.OnTick` (all game tick work) | 7.3 |
| `Physics2D.Simulate` | 5.1 |

Every round was a `Rigidbody2D` on the server, ~150 in the air under load. A client stepped the same world in 0.74 ms
because it simulated only its own body and pictures. In the later build the dedicated server's `Physics2D.Simulate`
was 27 ms per second at 12 craft; the listen host's was 174 ms per second because it also stepped the client's
cosmetic debris in the same world.

## Client replay (12 craft)

| Quantity | Value |
|---|---|
| Reconciles per second | ~40-43 |
| Replayed ticks per reconcile, p50 | 10 with 80 ms ±10 added to the round trip (1% loss, 60 fps clients); 13-14 with 150 ms ±25 added (2% loss, 30 fps clients) |
| Cost per replayed tick | 0.97-1.30 ms (0.54-0.80 ms at 7 craft) |
| Replay CPU | 311 ms/s on one build (275 replayed ticks/s, ~1.1 ms each); 536-569 ms/s on a later, heavier one |
| Headless client | not cheaper than a rendering one: the cost is the simulation, not drawing |

Cosmetic debris in the replayed Physics2D world cost the replay too. Fixing it (no per-frame scale change on the root,
surface callbacks muted, pieces allowed to sleep) moved, old / new: 37.6 / 53.4 fps, correction 11.29 / 5.05 ms, live
step 1.81 / 0.97 ms per tick, replayed step 0.568 / 0.175 ms per tick, 2D physics ~332 / ~123 ms per second. Details
belong to `unity-2d-physics-worlds` and `fishnet-client-prediction`
([replay-cost.md](../../../prediction/fishnet-client-prediction/references/replay-cost.md)).

## Bandwidth per client (12 craft, 50 Hz, dedicated)

| Stream | KiB/s |
|---|---|
| Reconcile | 72 |
| Projectile moves | 51 |
| Replicate | 50 |
| World events and match state | 9.5 |
| Projectile births | 4.1 |
| Fire confirmations | 2.7 |
| Total p50 | ~225 |

A later build: ~8.8 KiB/s of reconcile per foreign craft per connection (the own craft ~52), replicate ~18, match
state ~9; ~180 KiB/s per joiner with nobody firing, ~240 KiB/s firing. FishNet 4.7.5 free does no delta compression of
reconciles (`Runtime/Object/NetworkBehaviour/NetworkBehaviour.Prediction.cs`, the delta writers sit behind
`#if DO_NOT_USE`) **[docs]**.

## Scaling the 50 Hz numbers to other rates [rec]

Arithmetic only; nothing below was measured. Cost per tick is assumed unchanged (it is roughly the same work per tick;
a shorter physics step is not much cheaper in Box2D or PhysX).

| Quantity | 30 Hz | 50 Hz (measured) | 60 Hz |
|---|---|---|---|
| Budget per tick | 33.3 ms | 20 ms | 16.7 ms |
| Tick time per second at 12 craft (VPS build, ~15.5 ms per tick) | ~0.47 s | ~0.78 s | ~0.93 s |
| Per-client download at 12 craft | ~135 KiB/s | ~225 KiB/s | ~270 KiB/s |
| Listen host upload, 11 guests | ~13 Mbit/s | ~21 Mbit/s | ~25 Mbit/s |
| Replayed ticks per reconcile, 80 ms added to the round trip | ~6 | 10 | ~12 |
| Client replay CPU (rate squared) | ~0.36 x | 1 x | ~1.44 x |
| One input-buffer step | 33 ms | 20 ms (13 ms measured on the input path) | 16.7 ms |
| Distance a 220 u/s round moves per tick | 7.3 u | 4.4 u | 3.7 u |

The tick-time row is not process CPU: at 8 craft the VPS showed 0.82 core for ~0.5 s of tick time per second, the
rest being work outside the measured tick, not broken down further. It is also the average, not the spikes: the
40-105 ms single ticks and the 295 ms one do not shrink with the rate, and at 60 Hz they are a larger multiple of the
budget.
