# Wire without garbage

Read this when a FishNet game allocates every tick: GC spikes on clients, or late ticks for every player when the
server collects. Engine-independent; nothing here depends on 2D or 3D physics.

## What it was worth [proven]

2D dogfight, 7 craft, 50 Hz: a client allocated 0.8 MB/s and the server 0.7 MB/s. A collection on the server shows
up as a late tick for every player. Two rounds of fixes brought the client to 0.45 MB/s and the server to 0.38 MB/s
and cut collection time by about 40%. The tick time stayed the same.

## Measure before you blame FishNet [proven]

The largest allocator was the game's own per-event CSV formatter: 77% of the client's allocation and 70% of the
server's, not the network layer. Capture allocation per call site in a development build (Unity Profiler, CPU
module, GC Alloc column with allocation call stacks), and A/B the fix against the previous build in interleaved runs.

## Generated array readers allocate per message [docs + proven]

FishNet 4.7.5 reads a `T[]` field through `Reader.ReadArrayAllocated<T>()` (`CodeGenerating/Helpers/ReaderImports.cs`,
`CodeGenerating/Processing/ReaderProcessor.cs`). That passes a `null` array to `ReadArray(ref T[])`
(`Runtime/Serializing/Reader.cs`), so every message gets a new array, and an empty one gets `new T[0]`. A list
read with `ReadList<T>()` comes from `CollectionCaches` instead. The wire format is a signed packed count (-1 = null,
0 = empty) followed by the elements (`Writer.WriteArray`).

Measured in the example (4 clients + 3 bots): round-move messages cost 39 KB/s on every client, the empty push arrays
inside the reconcile state 20 KB/s, and the server's per-tick chunk copies 95 KB/s.

For a message sent every tick, read the array yourself, keeping FishNet's format:

```csharp
public static class RoundMovesSerializer
{
    private const int CachedLength = 256;
    private static readonly RoundMove[][] _received = new RoundMove[CachedLength + 1][];  // receive side only

    public static void WriteRoundMoves(this Writer w, RoundMoves v)
    {
        w.WriteUInt32(v.Tick);
        w.WriteArray(v.Items);                      // same format as the generated writer
    }

    public static RoundMoves ReadRoundMoves(this Reader r)
    {
        var v = new RoundMoves { Tick = r.ReadUInt32() };
        int at = r.Position;
        long count = r.ReadSignedPackedWhole();
        if (count == 0) { v.Items = System.Array.Empty<RoundMove>(); return v; }
        if (count > 0 && count <= CachedLength && count <= r.Remaining)
        {
            int n = (int)count;
            RoundMove[] items = _received[n] ??= new RoundMove[n];  // exact length, reused
            for (int i = 0; i < items.Length; i++)
                items[i] = r.Read<RoundMove>();     // concrete Read<T> at the call site
            v.Items = items;
            return v;
        }
        r.Position = at;                            // null or too long: FishNet's read and its allocation guard
        v.Items = r.Read<RoundMove[]>();
        return v;
    }
}
```

Rules that came with it:

- **Read each element with a concrete `reader.Read<T>()` at the call site.** The code generator creates a reader only
  for a `Read<T>` / `Write<T>` call whose `T` is concrete; it skips one whose `T` is a generic parameter
  (`CodeGenerating/Processing/CustomSerializerProcessor.cs`, `CheckCallInstruction`, 4.7.5). A generic helper that
  calls `Read<T>()` leaves the type without a reader.
- **Keep the send cache and the receive cache separate.** A listen host sends and receives in the same process; with
  one shared cache the server's send and the local client's receive can get the same array.
- **A received array is valid only until the handler returns.** Copy what you keep.
- **Never share a reused array with a value FishNet stores** (a SyncVar, a reconcile state). For those, reuse only the
  shared empty array, which nobody can write into.
- **`ServerManager.Broadcast` serialises synchronously** (`Runtime/Managing/Server/ServerManager.Broadcast.cs`: the
  message is written into a pooled writer before the call returns), so an exact-length send array can be reused as
  soon as `Broadcast` returns.

## Send periodic match state as deltas [proven]

Write `null` for a part that did not change (scoreboard, kill feed, news) and treat `null` as "keep" on the client.
Send everything every N frames (every 100 ticks in the example, with frames every 10 ticks) and on join. A client's
match traffic went from 8.4-9.2 KiB/s to 2.3 KiB/s.

## SyncVar structs: implement IEquatable [docs + proven]

`SyncVar<T>` compares old and new values with `Comparers.EqualityCompare`, which is
`EqualityComparer<T>.Default.Equals` (`Runtime/Object/Synchronizing/SyncVar.cs`,
`Runtime/Serializing/Helping/Comparers.cs`, 4.7.5). A struct without `IEquatable<T>` falls back to
`ValueType.Equals` and boxes on every set.

```csharp
public struct CraftStatus : IEquatable<CraftStatus>
{
    public byte Hull; public byte Ammo; public bool RailFull;
    public bool Equals(CraftStatus o) => Hull == o.Hull && Ammo == o.Ammo && RailFull == o.RailFull;
    public override bool Equals(object obj) => obj is CraftStatus o && Equals(o);
    public override int GetHashCode() => (Hull << 16) | (Ammo << 8) | (RailFull ? 1 : 0);
}
```

## Pool the client's per-round proxies [proven]

A new proxy object per round is garbage at every shot. Pool them. The pool's `Reset()` must leave an object equal to
a new one: a reflection test that sets every field, resets, and compares the result with `new` catches the field you
forgot to reset.

## What remains is the transport [proven]

The Tugboat transport's LiteNetLib receive path (~57 KB/s allocated on a client in the example) lives inside the
FishNet package (`Runtime/Transporting/Transports/Tugboat/LiteNetLib`). It changes only with an embedded, patched
copy of the package.

## Documentation

- FishNet broadcasts: <https://fish-networking.gitbook.io/docs/guides/features/network-communication/broadcasts>
- FishNet SyncVar: <https://fish-networking.gitbook.io/docs/guides/features/network-communication/synchronizing/syncvar>
- FishNet custom serializers: <https://fish-networking.gitbook.io/docs/guides/features/data-serialization/custom-serializers-guides>
- Unity garbage collector: <https://docs.unity3d.com/Manual/performance-garbage-collector.html>
