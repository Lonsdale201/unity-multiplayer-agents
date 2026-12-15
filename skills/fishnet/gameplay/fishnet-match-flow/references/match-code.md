# Match code: rules, feed mirror, match-state deltas, spawn choice, pickups

Short, generic shapes of what the dogfight (PvP, up to 12 craft, 50 Hz tick, dedicated Linux servers and listen
hosts) runs. FishNet 4.7.5 free, Unity 6000.6. Not compiled as written here; the members named are checked against the
4.7.5 source. Every Unity API used exists in 6000.0.

## Pure match rules [proven]

Keep the decisions free of networking and scene objects so a unit test can drive them.

```csharp
public struct RuleSet { public bool TeamMatch; public int KillLimit; public float RoundSeconds; public int MaxRounds; }
public struct RoundReading { public int TopPlayerKills; public int TopTeamKills; public float ElapsedSeconds; }
public enum RoundVerdict { Running, KillLimit, TimeUp }

public static class MatchRule
{
    public static RoundVerdict JudgeRound(in RoundReading r, in RuleSet rules)
    {
        int top = rules.TeamMatch ? r.TopTeamKills : r.TopPlayerKills;
        if (rules.KillLimit > 0 && top >= rules.KillLimit) return RoundVerdict.KillLimit;
        if (rules.RoundSeconds > 0f && r.ElapsedSeconds >= rules.RoundSeconds) return RoundVerdict.TimeUp;
        return RoundVerdict.Running;                       // both zero: practice, never ends
    }

    public static bool MatchOver(int roundsFinished, in RuleSet rules)
        => rules.MaxRounds > 0 && roundsFinished >= rules.MaxRounds;

    // A team-mate is never a kill, whatever friendly fire says. Team -1 belongs to nobody.
    public static bool IsKill(int killerId, int killerTeam, int victimId, int victimTeam)
        => killerId != victimId && (killerTeam < 0 || killerTeam != victimTeam);
}
```

The authority applies a death to the lines (victim deaths +1; on a kill, killer kills +1 and round kills +1 unless the
round is already over), then asks `JudgeRound`, then `MatchOver`. A line is created on first need and never for an id
in the departed set.

## Kill feed mirror [proven]

The server keeps a ring of the last 32 kill facts and a running total. Each feed message carries the ring tail and the
total. One function tells the client where the new ones start:

```csharp
public static class FeedMirror
{
    // seen: the client's watermark (total it has shown). sequence: the server's total.
    // carried: how many of the newest facts the message holds. Returns the index of the first unseen one.
    public static int FirstUnseen(long seen, long sequence, int carried)
        => carried <= 0 || sequence <= seen
            ? System.Math.Max(0, carried)                                  // nothing new (or nothing sent)
            : carried - (int)System.Math.Min(sequence - seen, carried);    // behind the ring: show all carried
}
```

It survives a duplicate or older frame (nothing new), a client further behind than the ring, and a joiner at
watermark 0. After showing, set `seen = max(seen, sequence)`. The same function serves session notices (joined, left,
the host's code); local-only notices are sent too but skipped on arrival, so indices stay aligned. A rematch advances
the server's scoring watermark to the event count; the feed itself is history and stays.

Each kill fact carries the weapon id (0 for a crash or an expired credit). The client resolves it in one list of all
weapon assets; a name or cause guess stays only as the fallback for a path that forgot the id.

## Match state as deltas [proven]

```csharp
public struct MatchFrame : IBroadcast
{
    public uint Epoch; public byte Round; public bool Breaking;
    public float Elapsed, NextIn;
    public long FeedSequence;
    public Standing[] Lines;   // null = unchanged since the last tracked frame
    public KillFact[] Feed;    // null = unchanged
}

// Server, on the tick: tracked frames to everyone, a full one every 100 ticks.
void OnTick(uint tick)
{
    if (tick % 10 == 0) SendToReady(Build(full: tick % 100 == 0, track: true));
}

// A joiner or a reset: full, to that connection only, and NOT tracked, so everyone else's deltas stay right.
void SendFull(NetworkConnection conn) => _nm.ServerManager.Broadcast(conn, Build(full: true, track: false));

MatchFrame Build(bool full, bool track)
{
    var f = new MatchFrame { Epoch = _epoch, Round = (byte)_match.Round, Breaking = _match.InBreak,
        Elapsed = _match.Elapsed, NextIn = _match.NextIn, FeedSequence = _feed.Total };
    if (full || _match.LinesVersion != _sentLines) f.Lines = _match.Standings();   // Name, Team, Kills, Deaths, RoundKills
    if (full || _feed.Total != _sentFeed) f.Feed = _feed.Tail();
    if (track) { _sentLines = _match.LinesVersion; _sentFeed = _feed.Total; }
    return f;
}

// Client, registered with ClientManager.RegisterBroadcast<MatchFrame>(OnMatchFrame).
void OnMatchFrame(MatchFrame f, Channel channel)
{
    if (!_world.Accept(f.Epoch)) return;               // another world's frame
    if (f.Lines != null) _lines = f.Lines;
    if (f.Feed != null)
    {
        for (int i = FeedMirror.FirstUnseen(_seen, f.FeedSequence, f.Feed.Length); i < f.Feed.Length; i++) Show(f.Feed[i]);
        _seen = System.Math.Max(_seen, f.FeedSequence);
    }
    _roundStartedAt = _clock.Now - f.Elapsed;          // the client's own clock, never "time left on arrival"
    _nextAt = _clock.Now + f.NextIn;
}
```

- `null = unchanged` is safe only on the reliable channel (the default of `ServerManager.Broadcast`,
  `Runtime/Managing/Server/ServerManager.Broadcast.cs`) **[docs]**, with the periodic full frame as the guard.
- Standings carry no Unity ids: an object id means nothing after a rejoin or a scene change.
- Measured: 8.4-9.2 to 2.3 KiB/s per client (4 clients + 3 bots, 50 Hz).

## Spawn choice [proven]

```csharp
public static class SpawnChoice
{
    public const float ClaimSeconds = 0.25f;

    // Ladder: free and unclaimed; else unclaimed; else any. A rotating scan always terminates.
    public static int Choose(IReadOnlyList<SpotState> spots, float now, int roll)
    {
        int n = spots.Count;
        if (n == 0) return -1;
        int start = (int)((uint)roll % (uint)n);
        for (int pass = 0; pass < 3; pass++)
            for (int k = 0; k < n; k++)
            {
                int i = (start + k) % n;
                bool claimed = ClaimHolds(spots[i].ClaimedAt, now);
                if (pass == 0 && (claimed || spots[i].Occupied)) continue;
                if (pass == 1 && claimed) continue;
                return i;
            }
        return start;
    }

    // A claim stamped in the future belongs to another session's clock: ignore it.
    public static bool ClaimHolds(float claimedAt, float now) => claimedAt <= now && now - claimedAt < ClaimSeconds;

    public static int Roll(int frame, int slot) => frame + slot * 7919;   // a slot, never an instance id
}
```

`Occupied` = a craft within 3 u of the spot. Claim memory and any other static is cleared in a
`[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]` method, because with domain reload
off a static outlives play mode.

## Pickups [proven]

- Spawned by the authority on the gameplay tick with its own `System.Random` (decided once, sent as a fact; never
  rolled on clients).
- A point: random inside the arena bounds minus a margin, at least a minimum distance from every craft and every other
  pickup, and not overlapping static geometry (`Physics2D.OverlapCircle` with a mask that leaves out dynamic bodies).
  Give up after a few tries this tick rather than loop.
- Interval min / max, maximum alive, lifetime. Kinds by weight; zero a weight when the session makes that kind pointless.
- Taken only by a flying, living craft that wants it: a full tank, full ammo, full hull or a shield already up leaves
  it floating.
- Effects go into state that already travels: reconciled values (fuel, the selected magazine) and the status block
  (hull, other magazines, a timed damage boost, a shield). Publish the status at once on a take instead of waiting for
  its turn. The damage boost is read at hit time on the server.
- Wire: the whole list (never more than a handful) on any change and to a joiner; a take event (id, kind, taker slot,
  position) for the burst. Both carry the world epoch; after a rematch an empty list goes out.
- Ids: a `ushort` counter that wraps to 1 (0 means none).
- One predicted picture: the owner's client hides the item and plays the burst when its predicted body is clearly
  inside (80% of the radius), and restores it if the server's take does not arrive within a short hold. No second
  burst when the server's take does arrive.
- Switch: a host setting. On by default for a menu host, off on a dedicated server unless its config asks. Debug-only
  overrides (one kind, a fixed interval) for the lab.
