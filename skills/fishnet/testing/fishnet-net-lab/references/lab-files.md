# Lab files, jitter, the run folder and re-judging

Shapes that ran a FishNet net lab for a 2D physics dogfight (dedicated server + owner client + observer client, all
batch-mode players, one scenario per run). The runner and checkers can be in any language; the game side is C#.

## Catalog (one file, the only list of scenarios)

```json
{
  "scenarios": [
    {
      "name": "MovingTargetPrimary",
      "source": "asset",
      "weapon": "primary",
      "suite": ["quick", "full"],
      "checkers": [
        { "name": "shot_contract", "switches": ["--moving-target"] },
        { "name": "frame_continuity", "switches": [] }
      ],
      "run": { "durationSeconds": 6, "fireAfterSeconds": 2 }
    }
  ]
}
```

A PlayMode test loads the scenario assets and the code-built scenario list and fails when one is missing from the
catalog. A checker unit test fails when the catalog passes a switch the checker does not accept. The runner builds
its menu from this file; nothing else lists scenarios.

## Profiles

```json
{
  "wire":    { "latencyMs": 0,   "jitterMs": 0,  "loss": 0.00, "outOfOrder": 0.00, "clientFps": 60, "seed": 1 },
  "typical": { "latencyMs": 80,  "jitterMs": 10, "loss": 0.01, "outOfOrder": 0.01, "clientFps": 60, "seed": 1 },
  "bad":     { "latencyMs": 150, "jitterMs": 25, "loss": 0.02, "outOfOrder": 0.02, "clientFps": 60, "seed": 1 }
}
```

Loss and out-of-order are fractions, as `LatencySimulator` takes them. Write the profile, the measured RTT and the
client's real frame rate into every run record: the profile is what you asked for, the measurement is what you got.

## Jitter on top of FishNet's LatencySimulator

FishNet 4.7.5 `LatencySimulator` stamps each outgoing message with `Time.unscaledTime + latency` when it is queued
and releases a queue from the front until the first message that is not due. A new latency per tick therefore gives
jitter without reordering. Development builds only: a forgotten call in a release build would look exactly like the
bugs the lab hunts.

```csharp
using FishNet.Managing;
using FishNet.Managing.Transporting;

public static class LinkSim
{
    public static int LatencyMs, JitterMs, Seed = 1;
    public static float Loss, OutOfOrder;           // fractions 0-1
    static NetworkManager _manager;
    static System.Random _draw;

    public static void Apply(NetworkManager manager)
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        LatencySimulator sim = manager.TransportManager.LatencySimulator;
        sim.SetLatency(LatencyMs);
        sim.SetPacketLoss(Loss);
        sim.SetOutOfOrder(OutOfOrder);
        sim.SetEnabled(LatencyMs > 0 || JitterMs > 0 || Loss > 0f || OutOfOrder > 0f);

        if (_manager != null) _manager.TimeManager.OnPreTick -= Wander;
        _manager = null;
        if (JitterMs <= 0) return;
        _manager = manager;
        _draw = new System.Random(Seed);             // two runs wander the same way
        manager.TimeManager.OnPreTick += Wander;
#endif
    }

    // One draw per tick: everything this tick sends shares one delay.
    static void Wander()
    {
        long ms = System.Math.Max(0L, LatencyMs + (long)System.Math.Round((_draw.NextDouble() * 2d - 1d) * JitterMs));
        _manager.TransportManager.LatencySimulator.SetLatency(ms);
    }
}
```

Notes from `LatencySimulator.cs` (4.7.5):

- It delays what the process sends. Enable it on the client for client-to-server delay, on the server for
  server-to-client, on both for both. As host, the tooltip says the value is doubled; Simulate Host controls whether
  the host's own client is delayed.
- A dropped reliable packet is not dropped; its latency grows by 30%. Loss bites unreliable traffic only.
- Out-of-order inserts an unreliable message one slot before the last queued one; reliable traffic stays in order.
- Loss and out-of-order use an unseeded `System.Random`: those runs do not repeat exactly; the jitter above does.

## Thresholds

```json
{
  "rules": [
    { "metric": "owner.rendered_contact_wait_ms", "stat": "p50", "max": 20,
      "profiles": ["wire", "typical", "bad"], "scenarios": "Grenade*",
      "reason": "the owner's own explosion must be predicted, not waited for" },
    { "metric": "link.rtt_ms", "stat": "p90", "max": 220, "profiles": ["typical"],
      "reason": "the profile asked for 80 ms one way; more means the machine, not the code" }
  ]
}
```

Checkers emit `{ "metric": value }` per run; the report applies the table per scenario, profile and mode and prints
measured / limit / PASS with the rule's reason. The values above are examples. Treat a failed link rule as INVALID
(the condition you asked for was not met), not as a FAIL of the code **[rec]**.

## Run folder

```
Logs/NetLab/20261215-101500/
  lab.json            command line, build time and hash, profiles, mode, suite, repeat, machine
  runs.jsonl          one line per run: scenario, profile, mode, n, status, metrics, checker versions
  runs/<scenario>-<profile>-<mode>-<n>.json   checker output
  runs/<scenario>-<profile>-<mode>-<n>.log    runner log
  raw/<run>/server/  raw/<run>/owner/  raw/<run>/observer/   the recordings, never edited
  report.json  report.html
```

## Re-judging

1. Fix the checker, with its own reason and a unit test on a stored recording that shows the old and the new verdict.
2. Run the new checker on `raw/` of the old lab with the catalog's switches and the run's recorded mode.
3. Write the new verdict beside the old one (`previous_result`) and rebuild the report against the same baseline.
4. Never rewrite a recording; a recording that was incomplete stays INVALID.

## Ledger matcher, in steps

1. Load the client recording and the server recording of the same session (session file: build, protocol, role,
   UTC origin; reject a pair whose protocol or mode differs).
2. Cut both to the client's recording window.
3. Per event type, index server rows by key, then walk client rows: matched, client-only (drawn but never happened),
   server-only (happened but not predicted), position error, tick error, lead (how long before the server's answer the
   client showed it, on the client clock).
4. Report wrong guesses (withdrawn contacts or explosions) per minute next to the counts.
5. Do not pair deaths if the server does not log a death row and death is server-final by contract.
