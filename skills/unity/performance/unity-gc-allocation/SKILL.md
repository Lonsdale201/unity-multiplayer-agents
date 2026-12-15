---
name: unity-gc-allocation
description: >-
  Finds and removes managed garbage in Unity gameplay, UI and network code. Covers metering it (the GC Allocated In
  Frame and GC Allocation In Frame Count counters that release players lack, the GC.Collect marker in ms per second,
  gen-0 collections per minute), capturing allocation call stacks in a development player and summing them by the
  first own frame, the usual allocators and their fixes (string formatting and concatenation in logs and UI, closures
  and lambdas, LINQ, boxing through EqualityComparer for structs without IEquatable, foreach over an interface,
  multicast delegate += and -=, params arrays, per-message array reads, new WaitForSeconds, temporary lists and arrays,
  objects created per tick), pooling rules (Reset equals a fresh object), guard tests with
  Is.Not.AllocatingGCMemory, and incremental GC. Use for GC spikes, GC.Alloc in the profiler, "garbage", regular
  hitches, rising gen-0 counts, a server whose collections delay every player's tick, or before optimising
  allocation on a guess.
metadata:
  uma-author: "Soczó Kristóf"
  uma-contact: "https://github.com/Lonsdale201"
  uma-framework: "unity"
  uma-version-tested: "Unity 6000.6 (Mono and IL2CPP players), FishNet 4.7.5 (free)"
  uma-physics: "none"
  uma-maturity: "stable"
  uma-last-updated: "2026-12-15"
---

# Managed garbage in gameplay and network code

Measure how much a running game allocates, find the call sites, remove the steady-state allocators and keep them
removed with tests. Worked examples: a 2D physics dogfight (PvP, up to 12 craft, 50 Hz tick, client prediction with
server-final combat, dedicated Linux servers and listen hosts) and a 4-player co-op simulation (listen host over Unity
Relay, server-checked commands, hundreds of NPCs). It does not cover native memory, textures, asset memory or the
network layer's own wire format (`fishnet-client-prediction`, its reference
[wire-without-garbage.md](../../../fishnet/prediction/fishnet-client-prediction/references/wire-without-garbage.md)).

Tested on Unity 6000.6 only. Every engine API and package feature cited here also exists in Unity 6000.0 (checked
against the 6000.0 script reference and the Test Framework version it bundles); none needs a newer Unity 6 release.

Applies to: no physics engine. One allocator is a physics query's result list; the Physics2D call is named with its
3D counterpart.

Evidence marks: **[proven]** built and measured in one of the two games, **[docs]** Unity documentation or the FishNet
4.7.5 source (file named), **[rec]** a recommendation not measured.

## When to use this skill

- The profiler shows `GC.Alloc` every frame, `GC.Collect` time, or regular hitches.
- Gen-0 collections per minute climb when players join.
- A dedicated server's collections show up as late ticks for every player.
- Code in a per-frame or per-tick path builds strings, uses LINQ or lambdas, subscribes events, iterates interfaces,
  creates arrays, lists, GameObjects or meshes.
- An allocation fix needs a test so it stays fixed.

## What it was worth [proven]

Dogfight, 4 headless clients + 3 bots, 50 Hz, development IL2CPP players, +80 ms simulated latency with 10 ms jitter
and 1% loss, 150 s runs, first 30 s skipped, the released build (A) against the candidate (B) alternated A B A B on
one machine:

| | before | first two rounds | third round |
|---|---|---|---|
| client allocation | 8.84 MB/s, 155,000/s | 0.82 MB/s, 8,500/s | 0.45 MB/s, 4,900/s |
| server allocation | 3.16 MB/s | 0.73 MB/s | 0.38 MB/s |
| client `GC.Collect` | 26.7 ms/s | 2.7 ms/s | 1.0-1.6 ms/s |
| server `GC.Collect` | 11.4 ms/s | 2.8 ms/s | 1.2-1.6 ms/s |
| gen-0 collections per minute, client / server | 390-430 / 176-185 | 48-59 / 43-54 | - |

Tick and update time stayed inside the spread of earlier runs. Before the fixes a live release server went from 23 to
89 gen-0 collections a minute once players joined. The co-op game's crowd code went from 28.7 KB to 0.6 KB a frame
after removing lambdas and LINQ in hot loops, building strings only for a problem and querying physics into reused
buffers; before, it ran 22-35 collections every 30 s.

## 1. Meter it [proven + docs]

| Signal | Where it exists | Read it as |
|---|---|---|
| "GC Allocated In Frame" (bytes), "GC Allocation In Frame Count" via `ProfilerRecorder` | editor and development players only [docs: counters reference; proven: a release server reports it unavailable] | KB/s and allocations/s |
| `GC.Collect` marker via a marker recorder | editor and development players | ms per second spent collecting |
| `GC.CollectionCount(0)` | every player | gen-0 collections per minute; the release fallback |
| `GC.GetTotalMemory(false)` | every player | managed heap at start and end |

- Sum the counters once per frame (a frame guard keeps one sum when several readers call), write differences once a
  second, report the steady state. Code: `references/meter-and-capture.md`.
- **Fix the frame cap.** A per-frame allocator scales with the frame rate (a HUD's text: 19 KB/s at 60 fps, more above);
  a per-tick one does not. Say which kind a fix removed.
- **Skip the start** (30 s in the dogfight): loading, warm-up and the first spawns are not the steady state the
  collector pays for.
- **Label fixture cost.** The lab's scripted pilot was 33% of a client's remaining allocation; a real client allocated
  ~0.3 MB/s. A headless client skips rendering-only allocators (a hit ring built only with graphics), so it reads low.
- **Compare builds interleaved** (A B A B), both development players, on one machine. A single pair once showed the
  server's tick p90 doubling (310 to 609 ms/s) while earlier runs scattered 400-500: noise. Order and spread:
  `unity-measurement-method`.

## 2. Find the call sites [proven]

- Capture in a **development player**, in the middle of a match, for a fixed window (20 s): `Profiler.logFile`,
  `enableBinaryLog`, `enableAllocationCallstacks`, `enabled`, then all off. The first captured frame is a ~300 ms hitch
  and 20 s took ~1 GB before the fixes: delete the capture after the report.
- Sum every `GC.Alloc` sample three ways: by the markers above it, by the **first own frame** of its call stack (your
  game's or your libraries' namespaces), and by a short stack. Report KB/s and allocations/s per site. An editor-side
  reader over `RawFrameDataView` is in `references/meter-and-capture.md`.
- For a case the editor reproduces, the Profiler window's CPU module with call stacks on for `GC.Alloc` shows the same
  [docs: CPU module, call stacks].
- **Measure before blaming the network library.** The dogfight's largest allocator was its own combat-log row
  formatter: 77.6% of the client's and 70.3% of the server's allocation, not FishNet. It ran on a writer thread; a
  background thread's garbage is the same heap's.

## 3. The usual allocators and their fixes

| Allocator | Measured | Fix |
|---|---|---|
| Numbers formatted with `ToString` and joined per log row (15 strings and a join, ~9,000 rows/s) | 77.6% client, 70.3% server [proven] | format into a reused `char[]`; a test proves the same text |
| UI text rebuilt on every read | 19 KB/s at 60 fps [proven] | rebuild on change, at most 20 times a second |
| Strings built for every check, read only on a problem | part of the co-op 28.7 to 0.6 KB a frame [proven] | build the string only when there is a problem to report |
| A closure per event capturing its state (a deferred status apply) | 29 KB/s on a client [proven] | one cached delegate plus a queue of the states |
| LINQ and lambdas in hot loops, `RaycastAll` + LINQ | part of the co-op 28.7 to 0.6 KB a frame [proven] | plain loops; one query that fills a reused list or array |
| Multicast delegate `+=` / `-=` with hundreds of listeners (it copies the invocation list) | ~0.46 MB/s [proven] | a list plus a snapshot array copied only after a change, same event contract |
| `foreach` over an interface-typed collection (boxed enumerator, even when empty) | ~0.2 MB/s [proven] | expose a struct wrapper with the concrete struct enumerator; index loops over `IReadOnlyList` |
| A struct compared with `EqualityComparer<T>.Default` without `IEquatable<T>` (boxes and reflects) | 20 KB/s on a server [proven] | implement `IEquatable<T>`, `Equals(object)`, `GetHashCode`; test each field |
| `GetComponentsInChildren<T>()` per tick | 0.22 MB/s [proven] | the `List<T>` overload into a reused list |
| A scratch list per object (one per round for its sweep) | ~900 B a shot, 26 KB/s [proven] | one static scratch list for one query at a time, main thread only |
| Arrays read per network message, empty ones included | 39 + 20 KB/s per client [proven] | reused exact-length arrays, `Array.Empty<T>()`; FishNet specifics in `fishnet-client-prediction` |
| A new snapshot array on every publish | 18 KB/s on a server [proven] | return the cached array while the data is unchanged; a change makes a NEW array |
| A GameObject and component created per tick for a query | ~0.25 MB/s [proven] | one reused, inactive query object; `Configure` sets every field |
| A ring's geometry rebuilt per push effect | ~0.1 MB/s [proven] | one shared unit circle and a reused curve |
| Proxies created and destroyed per round | part of the third round [proven] | a pool (section 4) |
| A file opened for every append | part of the third round [proven] | keep the writer open, flush on a timer |
| `params` arrays on a hot call | not measured [rec] | fixed-arity overloads for the hot path |
| `new WaitForSeconds` per loop | not measured [rec] | cache one instance per duration |

Code pairs for each fix: `references/allocator-fixes.md`.

The struct-comparer row is also a FishNet fact: in 4.7.5 `SyncVar<T>` decides "changed" through
`Comparers.EqualityCompare`, which is `EqualityComparer<T>.Default.Equals` (`Runtime/Object/Synchronizing/SyncVar.cs`,
`Runtime/Serializing/Helping/Comparers.cs`) [docs]. A struct SyncVar without `IEquatable<T>` boxes on every set.

## 4. Pooling rules [proven]

- **`Reset()` leaves an object equal to a new one.** A reflection test sets every public field to a non-default value,
  calls `Reset`, and compares each field with a freshly constructed instance (value types equal, references the same).
  It catches the field someone adds later.
- **Cap the pool** (256 proxies in the dogfight) and allocate past the cap as before; a burst must not grow it forever.
- **A reused buffer is valid until its consumer returns.** Copy what you keep. Never hand a reused array to anything
  that stores it or compares it by reference (a state snapshot, a synced value); only the shared empty array may be
  shared with a stored value, because nobody can write into it.
- **Never write into an array already handed out.** The snapshot cache returns the old array while nothing changed and
  makes a new one on a change, because the published value still holds the old array.
- **One cache per direction** when one process both sends and receives (a listen host): with one shared cache the
  server's send and the local client's receive can get the same array.
- **Shared static scratch** (one list for all objects) only for main-thread, one-query-at-a-time use.
- Unity ships `ObjectPool<T>` and `ListPool<T>` [docs]; the source games used small hand-written pools (Unity's pools
  not tried here).

## 5. Guard the fixes with tests [proven + docs]

```csharp
using NUnit.Framework;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

public class AllocationGuards
{
    [Test]
    public void SubscribingAndStepping200ListenersAllocatesNothing()
    {
        var listeners = new System.Action<float>[200];
        for (int i = 0; i < listeners.Length; i++) listeners[i] = _ => { };
        foreach (var l in listeners) TickClock.Tick += l;
        TickClock.Step(0.02f);                                   // warm-up: sizes the snapshot, compiles the path
        try
        {
            System.Action<float> extra = _ => { };
            TickClock.Tick += extra; TickClock.Tick -= extra;    // first add/remove outside the assert
            Assert.That(() => { TickClock.Tick += extra; TickClock.Tick -= extra; }, Is.Not.AllocatingGCMemory());
            Assert.That(() => TickClock.Step(0.02f), Is.Not.AllocatingGCMemory());
        }
        finally { foreach (var l in listeners) TickClock.Tick -= l; }
    }
}
```

- One test per fixed allocator: the row formatter, the event with 200 listeners, the set iteration, the HUD update.
  They fail the moment someone brings the allocation back.
- **Warm up before the assert.** A first call may size a buffer, run a static constructor or compile; the dogfight's
  tests call once outside the constraint.
- **Prove a rewrite equals the old behaviour**: the formatter wrote the same text as `ToString` for 10,000 random
  values and 2,000 full rows; the struct's `Equals` test changes each field in turn and expects "not equal".
- `Is.Not.AllocatingGCMemory()` is Unity Test Framework's constraint (`UnityEngine.TestTools.Constraints`), documented
  in Test Framework 1.4 and in 1.6, the version Unity 6000.0 bundles [docs]. The source games resolved 1.8.0 on 6000.6
  and run these as EditMode tests.

## 6. Incremental GC [proven + docs]

- Both games ship with incremental GC on (Player Settings, `PlayerSettings.gcIncremental`). It spreads a collection's
  marking over several frames; it does not remove the work. The dogfight's clients still spent 26.7 ms of every second
  in `GC.Collect` at 8.8 MB/s, and gen-0 counts were the visible symptom. Cut the rate first.
- On a server every collection delays the tick that every player waits for; count its gen-0 rate in release, where the
  allocation counters are absent.
- `GarbageCollector.GCMode` (`Enabled`, `Disabled`, `Manual`), `GarbageCollector.CollectIncremental` and
  `incrementalTimeSliceNanoseconds` control when and how long it collects [docs]. Not tried in either game.

## Traps

- **"FishNet makes garbage"** -> the game's own formatter was 70-78% -> capture call stacks before changing anything.
- **Allocation counter reads nothing** -> release player -> a development player, or gen-0 per minute.
- **Allocation rate changed with the frame rate** -> a per-frame allocator -> fix the cap; report per frame or per tick.
- **Guard test fails only the first time** -> a buffer sized or a method compiled on first call -> call once before the
  assert.
- **A pooled object starts with an old life's state** -> `Reset` missed a field -> the reflection test.
- **Values change under a consumer after a buffer reuse** -> a stored or shared reused array -> copy on keep, separate
  send and receive caches, new array on change.
- **Fix measured as zero** -> the window included start-up, or fixture code dominates -> skip the start, label fixture cost.
- **Headless lab client shows less garbage than a player** -> rendering-only allocators skipped -> measure a windowed
  client too.
- **Capture fills the disk or hitches** -> profiler buffers -> a 20 s window mid-match, delete after the report.

## Cross-references

- `unity-measurement-method`: run order, repeats, development vs release players, the run record.
- `fishnet-net-lab`: load runs where the dogfight measured these numbers, allocation A/B between builds.
- `fishnet-client-prediction`:
  [wire-without-garbage.md](../../../fishnet/prediction/fishnet-client-prediction/references/wire-without-garbage.md)
  for FishNet's generated array readers, SyncVar structs, delta match state and the transport's remaining receive cost.

## What this skill does NOT cover

- Native memory, textures, meshes as assets, Memory Profiler snapshots.
- Burst and `NativeContainer` allocation.
- The network library's wire format (see the cross-reference above).

## References

- Unity documentation, 6000.6 pages (each also checked in the 6000.0 reference):
  - Garbage collector overview: <https://docs.unity.com/en-us/engine/6000.6/manual/analysis/performance-memory/managed-memory/garbage-collector>
  - Incremental garbage collection: <https://docs.unity.com/en-us/engine/6000.6/manual/analysis/performance-memory/managed-memory/incremental-garbage-collection>
  - Garbage collection best practices: <https://docs.unity.com/en-us/engine/6000.6/manual/analysis/performance-memory/managed-memory/optimizing-code-managed-memory>
  - Reference types and boxing: <https://docs.unity.com/en-us/engine/6000.6/manual/analysis/performance-memory/managed-memory/optimizing-code-managed-memory/reference-types>
  - GarbageCollector: <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/scripting/garbagecollector>
  - GarbageCollector.GCMode: <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/scripting/garbagecollector/gcmode>
  - GarbageCollector.CollectIncremental: <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/scripting/garbagecollector/collectincremental>
  - PlayerSettings.gcIncremental: <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityeditor/playersettings/gcincremental>
  - Profiler counters reference (allocation counters unavailable in release players, the same in 6000.0): <https://docs.unity.com/en-us/engine/6000.6/manual/analysis/profiler/counters-reference>
  - ProfilerRecorder: <https://docs.unity.com/en-us/engine/6000.6/script-reference/unity/profiling/profilerrecorder>
  - Profiler.enableAllocationCallstacks: <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/profiling/profiler/enableallocationcallstacks>
  - CPU Usage module: <https://docs.unity.com/en-us/engine/6000.6/manual/analysis/profiler/visualizing-data/cpu/cpu>
  - RawFrameDataView.GetSampleCallstack: <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityeditor/profiling/rawframedataview/getsamplecallstack>
  - ObjectPool: <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/pool/objectpool1>
- Test Framework 1.6 (bundled with 6000.0), `AllocatingGCMemoryConstraint`:
  <https://docs.unity3d.com/Packages/com.unity.test-framework@1.6/api/UnityEngine.TestTools.Constraints.AllocatingGCMemoryConstraint.html>
- FishNet source (4.7.5, paths relative to the package root): `Runtime/Object/Synchronizing/SyncVar.cs`,
  `Runtime/Serializing/Helping/Comparers.cs` (`EqualityCompare`).
- Detailed material: `references/meter-and-capture.md` (meter, capture, editor-side summary),
  `references/allocator-fixes.md` (before/after code for each fix).
