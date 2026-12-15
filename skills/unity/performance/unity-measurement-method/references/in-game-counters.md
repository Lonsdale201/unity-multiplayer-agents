# Counters inside the game

Read this when a build must report its own costs: a load run, a benchmark mode, a journal a player sends back. The
samples are written for this skill against Unity 6000.6 and were not compiled as printed; each pattern ran in one of
the two source games.

## Which counter exists where

| Counter | Editor | Development player | Release player | Use it for |
|---|---|---|---|---|
| your own `ProfilerMarker`, a `ProfilerRecorder` on any marker | yes | yes | no | ms per second of a named part |
| "GC Allocated In Frame", "GC Allocation In Frame Count" | yes | yes | no | allocation rate (`unity-gc-allocation`) |
| `GC.CollectionCount(0)`, `GC.GetTotalMemory(false)` | yes | yes | yes | collections per minute, heap |
| `FrameTimingManager` | yes | with Frame Timing Stats on | with Frame Timing Stats on | GPU vs main thread |
| `Stopwatch` running means, player-loop timing | yes | yes | yes | release-player costs, hitch culprits |

The release rows are proven: the dogfight's release server wrote no marker rows and reported its allocation counter
as unavailable. A development player costs more (the development server ~25% more CPU per craft), so measure CPU on a
release player and name the player type beside every number.

## Marker totals per second [proven]

```csharp
using System;
using System.Collections.Generic;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;

/// Sums named markers per frame; a reader writes the totals once a second. Development players and the editor.
public sealed class MarkerTotals : IDisposable
{
    readonly string[] _names;
    readonly ProfilerRecorder[] _recorders;
    public readonly double[] Ms;
    readonly List<ProfilerRecorderHandle> _handles = new List<ProfilerRecorderHandle>();

    public MarkerTotals(params string[] names)
    {
        _names = names;
        _recorders = new ProfilerRecorder[names.Length];
        Ms = new double[names.Length];
        Find();
    }

    /// Markers are listed only once they exist; call again every few seconds while one is missing.
    public void Find()
    {
        _handles.Clear();
        ProfilerRecorderHandle.GetAvailable(_handles);
        foreach (var handle in _handles)
        {
            int i = Array.IndexOf(_names, ProfilerRecorderHandle.GetDescription(handle).Name);
            if (i >= 0 && !_recorders[i].Valid)
                _recorders[i] = new ProfilerRecorder(handle, 1,
                    ProfilerRecorderOptions.Default | ProfilerRecorderOptions.StartImmediately);
        }
    }

    /// Once a frame: adds the last finished frame's time (nanoseconds) to each total.
    public void Sample()
    {
        for (int i = 0; i < _recorders.Length; i++)
            if (_recorders[i].Valid) Ms[i] += _recorders[i].LastValue * 1e-6;
    }

    public void Dispose()
    {
        for (int i = 0; i < _recorders.Length; i++) if (_recorders[i].Valid) _recorders[i].Dispose();
    }
}
```

- Marker names are exact strings, parameters included, as the profiler shows them (`"GC.Collect"`,
  `"BehaviourUpdate"`, a library's `"TimeManager.OnTick()"`).
- `PlayerLoop` contains the frame cap's wait; it is not a cost.
- A marker that spans a phase holds everything inside it. A tick meter from pre-tick to post-tick "exploded" in the
  dogfight because it held the whole client reconcile and replay (76% of the tick): time the parts.

## Your own marker around your own work [proven]

```csharp
static readonly ProfilerMarker StepPhysicsMarker = new ProfilerMarker("World.StepPhysics");

void StepPhysics(float dt)
{
    using (StepPhysicsMarker.Auto())
        Physics2D.Simulate(dt);      // 3D: Physics.Simulate(dt)
}
```

When the game steps something a library would otherwise step, the library's marker reads 0; only your marker shows
the cost.

## Running mean per system (any player) [proven]

The co-op game keeps one per crowd system and writes it beside frame, GPU and main-thread time in its bench rows, so a
regression shows as its own column.

```csharp
using System.Diagnostics;

public struct RunningMs
{
    public double Average;
    long _start;
    public void Begin() => _start = Stopwatch.GetTimestamp();
    public void End()
    {
        double ms = (Stopwatch.GetTimestamp() - _start) * 1000.0 / Stopwatch.Frequency;
        Average = Average * 0.95 + ms * 0.05;
    }
}
```

Log it per machine and per role. The co-op game's guest-only cost (20-136 ms a frame on guests, 0.2-4.5 ms on the host)
was a per-system number on each machine, not a frame time on the host.

## Frame timing: GPU or main thread [proven]

Needs **Player Settings > Frame Timing Stats** (`PlayerSettings.enableFrameTimingStats = true` before the build).

```csharp
static readonly FrameTiming[] Timings = new FrameTiming[1];

void LateUpdate()
{
    FrameTimingManager.CaptureFrameTimings();
    if (FrameTimingManager.GetLatestTimings(1, Timings) > 0)
    {
        double gpuMs = Timings[0].gpuFrameTime;
        double mainMs = Timings[0].cpuMainThreadFrameTime;   // includes waits for the render thread and present
        double presentWaitMs = Timings[0].cpuMainThreadPresentWaitTime;
        // accumulate per second, p50/p90/p99 at the end of the step
    }
}
```

## Player-loop timing for a release hitch [proven pattern]

The co-op game's tool inserts a timestamp system before every subsystem of the player loop. At the next mark, the
previous system's share is known; on a frame over 50 ms it logs the top systems, the cameras that rendered in the six
frames before, and four frames later the GPU times of those frames.

```csharp
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine.LowLevel;

public static class LoopTimes
{
    static readonly List<string> Names = new List<string>();
    static double[] _ms;
    static long _last;
    static int _lastIndex = -1;
    struct Mark { }

    public static void Install()
    {
        var root = PlayerLoop.GetCurrentPlayerLoop();
        var phases = root.subSystemList;
        for (int p = 0; p < phases.Length; p++)
        {
            var inner = phases[p].subSystemList;
            if (inner == null) continue;
            var list = new List<PlayerLoopSystem>();
            foreach (var system in inner)
            {
                int index = Names.Count;
                Names.Add(phases[p].type.Name + "." + (system.type != null ? system.type.Name : "?"));
                list.Add(new PlayerLoopSystem { type = typeof(Mark), updateDelegate = () => Stamp(index) });
                list.Add(system);
            }
            phases[p].subSystemList = list.ToArray();
        }
        root.subSystemList = phases;
        _ms = new double[Names.Count];
        PlayerLoop.SetPlayerLoop(root);
    }

    static void Stamp(int index)
    {
        long now = Stopwatch.GetTimestamp();
        if (_lastIndex >= 0) _ms[_lastIndex] = (now - _last) * 1000.0 / Stopwatch.Frequency;
        _last = now;
        _lastIndex = index;
    }

    /// The last measured time of each system (ms); the frame's last system includes the wait until the next frame.
    public static IReadOnlyList<string> SystemNames => Names;
    public static double[] Milliseconds => _ms;
}
```

A hitch inside `TimeUpdate.WaitForLastPresentationAndUpdateTime` is the main thread waiting for the previous frame's
GPU or render thread: look at what was submitted one or two frames earlier, not at scripts.

## Coroutine steps [proven pattern]

A slow coroutine step shows only as `Update.ScriptRunDelayedDynamicFrameRate`. Wrap the top coroutine behind a switch;
without the switch return the coroutine untouched, so the wrapper costs nothing in normal play.

```csharp
public static System.Collections.IEnumerator Timed(System.Collections.IEnumerator inner, string owner, double limitMs = 15)
{
    var stack = new System.Collections.Generic.Stack<System.Collections.IEnumerator>();
    stack.Push(inner);
    while (stack.Count > 0)
    {
        var top = stack.Peek();
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        bool more = top.MoveNext();
        double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0
                    / System.Diagnostics.Stopwatch.Frequency;
        if (ms > limitMs)
            UnityEngine.Debug.Log($"slow step {ms:0.0} ms {top.GetType().Name} {owner} frame {UnityEngine.Time.frameCount}");
        if (!more) { stack.Pop(); continue; }
        if (top.Current is System.Collections.IEnumerator nested) { stack.Push(nested); continue; }
        yield return top.Current;
    }
}
```

The iterator's type name (`<Name>d__N`) names the method. The co-op game found a shopping-list step re-weighing the
whole product pool (6.8 ms a list, 1.0 after) and a placement step walking every 1 cm cell (15-50 ms an item).

## Recording rows

- Stamp each row with `Time.unscaledTimeAsDouble` (the frame's start, the same for the whole frame), not a clock read
  when the row is written late in a heavy frame. Sum real frame deltas; never compute time as frames / 60.
- Process CPU: `Process.TotalProcessorTime` throws in an IL2CPP player. Read it from the OS (`GetProcessTimes` on
  Windows, `/proc/self/stat` on Linux).
- A recording with writer errors, dropped rows or runtime warnings is INVALID. Count what the writer dropped and print it.
