# Load runs and allocation A/B

Measured on a 2D physics dogfight (FishNet 4.7.4 - 4.7.5, Unity 6000.6, 50 Hz tick, client prediction). Numbers
carry their conditions; reuse the method, not the numbers.

## Load run setup

- One server (dedicated, or a listen host whose own craft also fights), N batch clients, bots to fill the real
  player count. Every client presses every weapon, throttles, weaves and respawns at once after death: an upper
  bound, not a real match.
- Clients `-nographics` when the question is the server or the wire; windowed clients when the question is the
  player's frame (loading screen, HUD, first second after joining).
- Each process records once per second: bytes and packets in, tick cost, client replay cost (reconcile plus replay),
  process CPU, managed heap, allocation; FishNet's traffic statistics by packet kind (Reconcile, Replicate, Broadcast
  by type name) and by object; profiler marker totals in ms per second (development players).
- Read process CPU from `GetProcessTimes` on Windows or `/proc/self/stat` on Linux.
  `Process.TotalProcessorTime` throws in IL2CPP players.
- The machine running everything is part of the result. One 12-thread laptop: a rendering client took ~0.9 core;
  11 clients plus the server starved it into a tick spiral even headless (1.6-4.8 s frames). The usable local load
  was 5 clients + 7 bots = 12 craft. Per-client download depends on the craft count, not the connection count, and
  the server's per-connection upload multiplies by the real client count.
- Run the server as a non-development player for CPU (the development server cost ~25% more per craft); use a
  development player when you need markers and allocation counters, and say which one each number came from.

## Report fields

| Field | Why |
|---|---|
| server tick avg p50 / p90 / max (ms) | the budget is 1000 / tick rate |
| server CPU (cores) | the box size |
| longest frame, frames over 100 ms | spiral early warning |
| per-client download p50 by message kind (KiB/s) | what to cut first |
| server upload per connection | multiply by players for the line |
| client replay ms per second, replayed ticks per second, ms per replayed tick | prediction cost |
| corrections per minute, own picture steps over 1 unit per minute | how it feels |
| wrong contact guesses per minute, phantom own shots (%) | prediction misses |
| RTT p50 per client | the condition |

## Dogfight numbers (upper bound, everyone firing)

| | 12 craft, laptop, wire | 12 craft, laptop, typical profile | 8 craft, 2 vCPU VPS, real line | 12 craft, listen host (renders, own craft fights) |
|---|---|---|---|---|
| server tick avg p50 | 12.95 ms | 12.97 ms | 10.1 ms | 8.3 ms |
| server CPU | 0.97 core | 0.92 core | 0.82 core | 2.4 cores |
| client download p50 | 225 KiB/s | 234 KiB/s | 171 KiB/s | 241 KiB/s per joiner |
| client replay | 311 ms/s | 385 ms/s | 285 ms/s | - |
| corrections per minute | 76.8 | 115.0 | 74.2 | - |
| phantom own shots | 20.4% | 43.9% | 15.2% | - |

The columns come from different builds of the same game a few days apart. The listen-host column is a later build
whose server tick had become cheaper: a dedicated server on that build ran the same 12 craft at 5.7 ms and 0.6 core.
Compare within a column's build, not across columns.

Download breakdown at 12 craft (KiB/s): reconcile 72, projectile moves 51, replicate 50, world events 9.5, projectile
births 4.1. A hand-written reconcile serializer (178 to 88 bytes per craft at rest) cut reconcile 17-18% at the same
load; not resending a stale field after 25 ticks cut another 6-8%, measured in C B B C order with the control's
spread reported.

## Meter, capture and guard tests

The allocation meter (`ProfilerRecorder` on the GC counters, `GC.Collect` time, gen-0 counts), the call-stack capture
and its editor-side summary, and the `Is.Not.AllocatingGCMemory` guard tests are engine-level: see
`unity-gc-allocation` (its `references/meter-and-capture.md` and section 5). This file keeps what the dogfight found.

## What allocated, and the fix [proven]

Before: client 8.8 MB/s and 155,000 allocations/s, server 3.2 MB/s and 55,000/s.

| Allocator | Share | Fix |
|---|---|---|
| the per-row combat log formatter (15 `ToString` and a `Join` per row, ~9,000 rows/s on a client) | 78% client, 70% server | format into a reused `char[]`; prove it writes the same text (10,000 random values, 2,000 full rows) |
| multicast delegate `+=` / `-=` on a per-object clock event (copies the list each time) | ~0.46 MB/s | a list plus a snapshot for iteration, same event contract |
| `GetComponentsInChildren` every tick and replay | ~0.22 MB/s | a reused list |
| `foreach` over an interface-typed set (boxed enumerator) | ~0.2 MB/s | a struct wrapper exposing the set's own struct enumerator |
| a query `GameObject` created per tick for an explosion preview | ~0.25 MB/s | one reused, inactive query object, every field set by `Configure` |
| a ring mesh rebuilt per impulse | ~0.1 MB/s | a shared unit circle |
| HUD text rebuilt every frame | small | rebuild on change, at most 20 per second |
| arrays read from FishNet messages | second round | read into reused arrays up to a cap; `Array.Empty` for empty rows |
| projectile proxies created and destroyed | second round | a pool |
| a struct `SyncVar` value compared with `EqualityComparer<T>.Default` | second round | implement `IEquatable<T>` (FishNet 4.7.5 `Comparers.EqualityCompare` boxes otherwise) |
| per-tick copies on the server send path | second round | explicit loops into exact-length reused send arrays; send unchanged tables as `null`, a full copy every 100 ticks and on join |

Results (A = released build, B = candidate, both development, A B A B, 4 clients + 3 bots, typical profile, 150 s,
first 30 s skipped):

| | before | round 1 + 2 | round 3 |
|---|---|---|---|
| client allocation | 8.84 MB/s, 155,000/s | 0.82 MB/s, 8,500/s | 0.45 MB/s, 4,900/s |
| server allocation | 3.16 MB/s | 0.73 MB/s | 0.38 MB/s |
| client `GC.Collect` | 26.7 ms/s | 2.7 ms/s | 1.0-1.6 ms/s |
| server `GC.Collect` | 11.4 ms/s | 2.8 ms/s | 1.2-1.6 ms/s |
| gen-0 collections per minute, client | 390-430 | 48-59 | - |

Server `OnTick` p50/p90 stayed inside the spread of earlier runs. A single-run comparison once showed server
`OnTick` p90 310 to 609 ms/s; earlier runs scattered 400-500. Noise: compare runs, not a pair.

The lab's own scripted pilot was 33% of the remaining client allocation; a real client allocated ~0.3 MB/s. Subtract
or label fixture cost.

Guard tests for each fix: `unity-gc-allocation`, section 5. Generic allocators (formatters, closures, `foreach` over
interfaces, `IEquatable`) with their fixes: `unity-gc-allocation`, `references/allocator-fixes.md`.
