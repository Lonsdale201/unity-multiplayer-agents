# The run record, the build label, the warm-up and the Burst check

Read this when setting up a runner or a benchmark that others will compare against. The samples are written for this
skill against Unity 6000.6 and were not compiled as printed; the patterns behind them ran in the two source games.

## What every run writes [proven]

One folder per run, never reused. A record file at the top, raw rows beside it, the report last.

| Field | Why |
|---|---|
| build label, code binary SHA-256 (`GameAssembly.dll` / `.so`, or the managed DLLs), build time | which code ran; a version number does not prove it |
| backend (Mono or IL2CPP), development flag, Burst enabled | what ran; a Burst-off run says nothing about a Burst-on player |
| role (dedicated server, listen host, guest, owner, observer, late joiner) | whose numbers these are |
| command-line flag names (values only when they cannot carry a secret) | the conditions |
| frame cap, vSync count, the measured frame rate, graphics API, window size or `-nographics` | per-frame costs scale with them |
| added latency, loss and jitter, and measured RTT min/p50/p90/max per client | the network condition actually met |
| machine: CPU, GPU, RAM, power source and mode **[rec]**, free disk, other heavy processes, process count | machine state and contention |
| start and stop time, the skipped warm-up seconds, the measured window | which part of the run the numbers cover |
| verdict: PASS, FAIL, INVALID or not-run, with the reason | the result and why |

Print "n/a" for a value the run could not read (an RTT before the first reply, a counter a release player lacks).
Never print 0 for "not measured".

## The build label

Write it from the build script, before the build call, into a text asset the player loads:

```csharp
// Editor build script, before BuildPipeline.BuildPlayer
string label = System.DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + " "
               + UnityEditor.EditorUserBuildSettings.activeBuildTarget;
System.IO.File.WriteAllText("Assets/Resources/BuildLabel.txt", label);
UnityEditor.AssetDatabase.ImportAsset("Assets/Resources/BuildLabel.txt");
```

Do not date a build by its binary: a rebuild that changed only a text resource left `GameAssembly.dll` with its old
date in the dogfight. The label and the binary hash together say which build ran.

## The start-up line [proven pattern]

```csharp
using System;
using UnityEngine;

public static class RunRecordLine
{
#if ENABLE_IL2CPP
    const string Backend = "IL2CPP";
#else
    const string Backend = "Mono";
#endif

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Write()
    {
        var label = Resources.Load<TextAsset>("BuildLabel");
        var flags = new System.Text.StringBuilder();
        foreach (var arg in Environment.GetCommandLineArgs())
            if (arg.StartsWith("-")) flags.Append(arg).Append(' ');   // names only: values may be join codes
        Debug.Log("run build=" + (label != null ? label.text.Trim() : "none")
                  + " backend=" + Backend
                  + " development=" + Debug.isDebugBuild
                  + " burst=" + Unity.Burst.BurstCompiler.IsEnabled          // needs the Burst assembly referenced
                  + " graphics=" + SystemInfo.graphicsDeviceType
                  + " vsync=" + QualitySettings.vSyncCount
                  + " targetFps=" + Application.targetFrameRate
                  + " flags=" + flags);
    }
}
```

Log `targetFrameRate` again a few seconds after the network starts: a networking library may write it on start
(FishNet's server does; see `fishnet-dedicated-server`). The co-op game failed every benchmark whose start line said
`burst=False`; the dogfight's journal writes the same facts at the top of every run, flags without their values.

## Refuse a stale build [proven]

Before starting a measured run, compare the newest game source with the build:

```python
import os, sys
def newest(paths, skip=("/Editor/",)):
    t = 0.0
    for root in paths:
        for d, _, files in os.walk(root):
            if any(s in d.replace("\\", "/") + "/" for s in skip):
                continue
            for f in files:
                if not f.endswith(".meta"):
                    t = max(t, os.path.getmtime(os.path.join(d, f)))
    return t

source = newest(["Assets/Scripts", "Assets/Prefabs", "Assets/Scenes", "Assets/Config"])
build = max(os.path.getmtime(p) for p in sys.argv[1:])   # GameAssembly.* or Managed/*.dll, plus globalgamemanagers
if source > build and "--allow-stale" not in sys.argv:
    sys.exit("build is older than the sources: rebuild, or pass --allow-stale for a deliberate old build")
```

An IL2CPP build has no `Managed` folder: a runner that requires one refuses every fresh IL2CPP build (it happened when
the dogfight switched backends).

Hash the binary into the record:

```bash
sha256sum Build/GameAssembly.so        # Linux server
# Windows: (Get-FileHash Build\GameAssembly.dll -Algorithm SHA256).Hash
```

## A warm-up spread over frames (Mono) [proven]

The dogfight compiled its combat path's methods all at once in the frame the craft appeared: 9,066 methods, 870 ms.
Spread over frames it costs 3 ms a frame in the menu and 40 ms a frame behind the loading screen, and is usually done
before the player has picked a server.

```csharp
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;

/// Compiles the named types' methods before their first call, a time slice at a time.
public sealed class WarmUpBatch
{
    const BindingFlags Declared = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public
                                  | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
    readonly Queue<Type> _types = new Queue<Type>();
    readonly HashSet<Type> _seen = new HashSet<Type>();
    readonly List<MethodBase> _methods = new List<MethodBase>();
    int _next;

    public WarmUpBatch(IEnumerable<Type> types)
    {
#if !ENABLE_IL2CPP
        foreach (var type in types) _types.Enqueue(type);   // IL2CPP compiled everything ahead of time
#endif
    }

    public bool Finished => _types.Count == 0 && _next >= _methods.Count;

    /// Compiles for about budgetMs (at least one method). Call once a frame.
    public void Step(double budgetMs)
    {
        var clock = Stopwatch.StartNew();
        while (!Finished && clock.Elapsed.TotalMilliseconds < budgetMs)
        {
            if (_next < _methods.Count) Compile(_methods[_next++]);
            else Open(_types.Dequeue());
        }
    }

    void Open(Type type)
    {
        if (type == null || type.ContainsGenericParameters || !_seen.Add(type)) return;
        _methods.AddRange(type.GetMethods(Declared));
        foreach (var ctor in type.GetConstructors(Declared)) if (!ctor.IsStatic) _methods.Add(ctor);
        foreach (var nested in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)) _types.Enqueue(nested);
        foreach (var field in type.GetFields(Declared))      // a Dictionary keyed by a struct gets its own code
            if (field.FieldType.IsConstructedGenericType && !field.FieldType.ContainsGenericParameters)
                _types.Enqueue(field.FieldType);
    }

    static void Compile(MethodBase method)
    {
        if (method.IsAbstract || method.ContainsGenericParameters
            || (method.Attributes & MethodAttributes.PinvokeImpl) != 0
            || (method.MethodImplementationFlags & MethodImplAttributes.InternalCall) != 0) return;
        try
        {
            RuntimeHelpers.PrepareMethod(method.MethodHandle);
            method.MethodHandle.GetFunctionPointer();        // Mono compiles when the code pointer is asked for
        }
        catch (Exception) { }
    }
}
```

Rules that came with it:

- Name the hot path's types in one list next to the code that owns them; a new weapon or system adds its types there.
- The engine side of a first use (the first instance of a component type, the first physics query of a kind) is not
  compiled by this; exercise it once behind the loading screen.
- A batch client has no loading screen: the rest compiles at world entry (~450 ms in the dogfight). Exclude its first
  second from player-facing frame metrics.
- Find a first-call cost in a recording as a large time gap between two rows inside one frame.
