# Command bus skeleton (FishNet 4.x)

The shape of the command bus from the worked example (a 4-player co-op simulation, FishNet 4.7.3), with generic
names. **Not compiled as written**: treat it as the structure and check it against your FishNet version. FishNet
members used here were checked in the 4.7.5 source. One scene NetworkObject carries it; the world's objects are plain
GameObjects addressed by `NetId` ints. `Rules`, `World`, `Snapshot`, `Presentation`, `Follower`, `LocalPlayer`,
`NetId` and `Gzip`/`Gunzip` are the game's own types and helpers.

```csharp
using System.Collections.Generic;
using FishNet.Connection;
using FishNet.Object;
using FishNet.Transporting;
using UnityEngine;

public partial class WorldSync : NetworkBehaviour
{
    public static WorldSync Instance { get; private set; }

    // server
    readonly List<Command> log = new();            // recent commands, for joiners
    readonly Queue<Command> queue = new(); bool publishing;
    int seq, nextId = 100000;                      // runtime ids start above every scene id
    // every machine
    readonly List<Command> early = new();          // arrived before catch-up finished
    readonly System.IO.MemoryStream incoming = new();
    int done; bool caughtUp;
    public bool CaughtUp => caughtUp;

    void Awake() => Instance = this;

    public override void OnStartServer()
    {
        base.OnStartServer();
        // restore a save here if the session loads one; nextId = max(nextId, save.nextId)
        // hook server-side deciders, e.g. the NPC brain publishes through Publish
    }

    public override void OnStartClient()
    {
        base.OnStartClient();
        caughtUp = false;
        if (!IsServerInitialized)
        {
            done = 0;
            // a pure client: shared physics is the server's, shown here
            // FindObjectsByType<T>() without arguments exists from Unity 6000.5;
            // on 6000.0 - 6000.4 write FindObjectsByType<Rigidbody>(FindObjectsSortMode.None)
            foreach (var rb in FindObjectsByType<Rigidbody>())
                if (NetId.Of(rb) != 0) rb.isKinematic = true;
            // 2D: Rigidbody2D and rb.bodyType = RigidbodyType2D.Kinematic
        }
        AskCatchUp();
    }

    // ------------------------------------------------------------------ requests

    public void Send(Command c) => Request(c);

    [ServerRpc(RequireOwnership = false)]
    void Request(Command c, NetworkConnection sender = null)
    {
        var player = PlayerOf(sender);                              // walk sender.Objects for the player component
        if (player == null || ServerOnly(c.op)) return;
        c.actor = player.Number;
        if (!Rules.Valid(player, c)) { Refused(sender, c.op); return; }   // one switch, default false
        if (!Rules.Prepare(ref c)) { Refused(sender, c.op); return; }     // decide once, on the server
        int ids = Rules.IdsNeeded(c);
        if (ids > 0) { c.c = nextId + 1; nextId += ids; }
        Publish(c);
    }

    [TargetRpc] void Refused(NetworkConnection conn, Op op) => LocalPlayer.Rejected(op);

    // ------------------------------------------------------------------ ordering and execution

    public void Publish(Command c)                                  // also the server's own word (NPCs, settles)
    {
        queue.Enqueue(c);
        if (publishing) return;
        publishing = true;
        try
        {
            while (queue.Count > 0)
            {
                var n = queue.Dequeue();
                n.seq = ++seq; log.Add(n);
                if (log.Count > 1000) log.RemoveRange(0, 500);
                Run(n);                                             // commit first
                Apply(n);                                           // then announce
            }
        }
        catch { queue.Clear(); throw; }
        finally { publishing = false; }
    }

    [ObserversRpc]
    void Apply(Command c) { if (!caughtUp) { early.Add(c); return; } Run(c); }

    void Run(Command c)
    {
        if (c.seq <= done) return;                                  // the host's own echo
        done = c.seq;
        Presentation.ResolveAll();                                  // looks in flight land first: logic never reads them
        World.Execute(c);                                           // deterministic: no Random, input, camera, real time
    }

    // ------------------------------------------------------------------ late joiners

    [ServerRpc(RequireOwnership = false)]
    void AskCatchUp(NetworkConnection sender = null)
    {
        if (!sender.IsLocalClient)                                  // the host's own client already has the world
        {
            var packed = Gzip(JsonUtility.ToJson(Snapshot.Capture(nextId)));
            const int size = 8000;
            int parts = (packed.Length + size - 1) / size;
            for (int i = 0; i < parts; i++)
            {
                var part = new byte[Mathf.Min(size, packed.Length - i * size)];
                System.Buffer.BlockCopy(packed, i * size, part, 0, part.Length);
                SnapshotPart(sender, i, parts, part);
            }
        }
        int at = done;
        CatchUp(sender, at, log.FindAll(x => x.seq > at).ToArray());
    }

    [TargetRpc]
    void SnapshotPart(NetworkConnection conn, int index, int count, byte[] bytes)
    {
        if (index == 0) incoming.SetLength(0);
        incoming.Write(bytes, 0, bytes.Length);                     // progress for the stall timer
    }

    [TargetRpc]
    void CatchUp(NetworkConnection conn, int at, Command[] after)
    {
        if (IsServerInitialized) { Replay(after); return; }        // host: nothing to restore
        StartCoroutine(Restore(Gunzip(incoming), at, after));     // never do the heavy work inside the RPC
    }

    System.Collections.IEnumerator Restore(string json, int at, Command[] after)
    {
        var work = Snapshot.RestoreRoutine(JsonUtility.FromJson<SnapshotData>(json));   // yields every ~24 ms
        while (work.MoveNext()) yield return work.Current;
        done = at;
        Replay(after);                                              // slice this too for long logs
    }

    void Replay(Command[] after)
    {
        foreach (var c in after) Run(c);
        foreach (var c in early) Run(c);
        early.Clear();
        caughtUp = true;
    }

    // ------------------------------------------------------------------ server physics shown on clients

    public struct Pose { public int id; public Vector3 at; public Quaternion turn; }

    [ObserversRpc(ExcludeServer = true)]
    void Motion(Pose[] poses, Channel channel = Channel.Unreliable) { if (caughtUp) Follower.Target(poses); }
    // Settle is a normal Command (Op.Settle, a = id, at, turn) the server publishes when a body sleeps.
}
```

Notes:

- `Channel channel = Channel.Unreliable` as the RPC's last optional parameter picks the channel per call. In a
  ServerRpc whose last parameter is `NetworkConnection sender = null`, the `Channel` goes second to last
  (`CodeGenerating/Processing/Rpc/RpcProcessor.cs`, `GetChannelParameter`, 4.7.5).
- `IsServerInitialized` (`Runtime/Object/NetworkBehaviour/NetworkBehaviour.QOL.cs`) is true on the server and on the
  host's client side of the same object; a pure client sees false.
- `NetworkConnection.IsLocalClient` is true only for the connection of the client running in the server's own process
  (`Runtime/Connection/NetworkConnection.QOL.cs`). On a dedicated server it never matches and `Run`'s dedupe never
  fires; both stay harmless.
- A single global `ObserversRpc` sends every command to every client. For fog of war send per client what it may see
  (`dedicated-server-and-rts.md`).
- `JsonUtility` keeps the snapshot readable and diffable; switch to a binary writer only when the measured snapshot
  size or restore time demands it **[rec]**.
