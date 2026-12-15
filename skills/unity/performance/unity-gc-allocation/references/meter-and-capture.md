# Meter, capture, and sum by call site

Read this when building the instruments: a per-second allocation meter in the game, a call-stack capture in a
development player, and an editor script that turns the capture into a table of call sites. The samples are written
for this skill against Unity 6000.6 and were not compiled as printed; the dogfight's versions of all three ran in its
load lab.

## The meter [proven]

```csharp
using System;
using Unity.Profiling;
using UnityEngine;

/// Running totals of managed allocation. The byte and count counters exist in the editor and development players
/// only; a release player falls back to gen-0 collections, which every player has.
public static class AllocationMeter
{
    static ProfilerRecorder _bytes, _count;
    static int _frame = -1;
    public static long TotalBytes { get; private set; }
    public static long TotalCount { get; private set; }
    public static bool Available => _bytes.Valid;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Begin()
    {
        if (_bytes.Valid) _bytes.Dispose();
        if (_count.Valid) _count.Dispose();
        _bytes = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
        _count = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocation In Frame Count");
        _frame = -1; TotalBytes = TotalCount = 0;
    }

    /// Call once a frame from any reader; the frame guard keeps one sum when several readers call.
    public static void Sample()
    {
        if (_frame == Time.frameCount) return;
        _frame = Time.frameCount;
        if (_bytes.Valid) TotalBytes += _bytes.LastValue;
        if (_count.Valid) TotalCount += _count.LastValue;
    }
}

/// Once a second: KB/s and allocations/s when available, gen-0 collections and the heap always.
public sealed class AllocationLine
{
    long _bytesAt, _countAt;
    int _gen0At = GC.CollectionCount(0);
    float _nextAt;

    public void Update(Action<string> write)
    {
        AllocationMeter.Sample();
        if (Time.unscaledTime < _nextAt) return;
        _nextAt = Time.unscaledTime + 1f;
        int gen0 = GC.CollectionCount(0);
        string alloc = AllocationMeter.Available
            ? ((AllocationMeter.TotalBytes - _bytesAt) / 1024) + " KB " + (AllocationMeter.TotalCount - _countAt) + " allocs"
            : "alloc n/a";                                    // release player: never print 0
        write(alloc + ", gen0 " + (gen0 - _gen0At) + ", heap " + (GC.GetTotalMemory(false) >> 20) + " MB");
        _bytesAt = AllocationMeter.TotalBytes; _countAt = AllocationMeter.TotalCount; _gen0At = gen0;
    }
}
```

The line itself allocates its string once a second: fine for a meter, and it shows in the capture as the meter's own
cost. Add the `GC.Collect` marker's ms per second from a marker recorder
([in-game-counters.md](../../unity-measurement-method/references/in-game-counters.md) in `unity-measurement-method`) in
development players.

The dogfight writes this as a minute line in its journal (`alloc X KB/s N/s`, gen-0 for the minute, heap) and as a
per-second row in its combat recording; a summary script reads the rows of several runs and compares their steady
state, first 30 s skipped.

## The capture [proven]

```csharp
using UnityEngine;
using UnityEngine.Profiling;

/// A development player writes seconds of profiler data with every managed allocation's call stack.
public sealed class AllocationCapture : MonoBehaviour
{
    public float delaySeconds = 50f, lengthSeconds = 20f;
    public string path;                                   // absolute; the profiler writes path + ".raw"
    float _start, _stop; bool _running, _done;

    void Start()
    {
        if (!Debug.isDebugBuild) { Debug.Log("alloc capture needs a development player"); _done = true; return; }
        _start = Time.realtimeSinceStartup + delaySeconds;
        _stop = _start + lengthSeconds;
    }

    void Update()
    {
        if (_done) return;
        float now = Time.realtimeSinceStartup;
        if (!_running && now >= _start)
        {
            Profiler.maxUsedMemory = 256 * 1024 * 1024;
            Profiler.logFile = path;
            Profiler.enableBinaryLog = true;
            Profiler.enableAllocationCallstacks = true;
            Profiler.enabled = true;
            _running = true;
        }
        else if (_running && now >= _stop)
        {
            Profiler.enabled = false;
            Profiler.enableAllocationCallstacks = false;
            Profiler.enableBinaryLog = false;
            Profiler.logFile = "";
            _running = false; _done = true;
        }
    }
}
```

- Start it mid-match, after the warm-up and the first spawns: start-up and the profiler's own buffers drown the steady
  state otherwise.
- Cap the length (the dogfight's flag refuses more than 120 s). The first captured frame is a ~300 ms hitch; 20 s was
  ~1 GB before the fixes. Delete the capture after the report.
- Capture the roles separately (the server, one client); each has its own allocators.

## Summing a capture in the editor [proven]

Load the `.raw`, walk every frame and thread, and add each `GC.Alloc` sample's size to three tables: the markers above
it, the first own method on its call stack, the short stack. Run it in slices on `EditorApplication.update` for a big
file; the version below is the plain loop.

```csharp
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor.Profiling;
using UnityEditorInternal;

public static class AllocationSummary
{
    public static Dictionary<string, long> ByFirstOwnMethod(string rawPath, string ownNamespace, out double seconds)
    {
        var bytes = new Dictionary<string, long>();
        var stack = new List<ulong>();
        var names = new Dictionary<ulong, string>();
        seconds = 0;
        if (!ProfilerDriver.LoadProfile(rawPath, false)) return bytes;
        for (int frame = ProfilerDriver.firstFrameIndex; frame <= ProfilerDriver.lastFrameIndex; frame++)
        {
            for (int thread = 0; ; thread++)
            {
                using (var view = ProfilerDriver.GetRawFrameDataView(frame, thread))
                {
                    if (view == null || !view.valid) break;
                    if (thread == 0) seconds += view.frameTimeMs / 1000.0;
                    int gcAlloc = view.GetMarkerId("GC.Alloc");
                    if (gcAlloc == FrameDataView.invalidMarkerId) continue;
                    for (int i = 0; i < view.sampleCount; i++)
                    {
                        if (view.GetSampleMarkerId(i) != gcAlloc) continue;
                        long size = view.GetSampleMetadataCount(i) > 0 ? view.GetSampleMetadataAsLong(i, 0) : 0;
                        view.GetSampleCallstack(i, stack);
                        string site = "(no own method)";
                        foreach (var address in stack)
                        {
                            if (!names.TryGetValue(address, out var name))
                                names[address] = name = view.ResolveMethodInfo(address).methodName ?? "";
                            if (name.Contains(ownNamespace)) { site = name; break; }
                        }
                        bytes.TryGetValue(site, out long sum);
                        bytes[site] = sum + size;
                    }
                }
            }
        }
        return bytes;   // divide by seconds for KB/s; sort descending
    }
}
#endif
```

- "Own" means your game's namespaces plus the libraries you can change (the dogfight counted its own namespace and
  the network library's). A site with no own frame is engine or runtime work; look at its markers instead.
- Report KB/s, allocations/s and share of bytes per site. The dogfight's first table named the combat-log formatter
  at 77.6% of the client's allocation; the rest of the work followed the table, not intuition.
- A capture without call stacks (the flag missed) still has the marker tables: print "call stacks: none" so nobody
  reads an empty table as "no allocations".
