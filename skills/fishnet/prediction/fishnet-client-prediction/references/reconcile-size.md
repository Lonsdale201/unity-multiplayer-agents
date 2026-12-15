# The reconcile's size: the state struct is the bill

Read this when reconcile traffic dominates a client's download, or before adding fields to a predicted object's
reconcile state. Holds for 2D and 3D; the body writer differs only by name and by the velocity fields: the 2D
body state writes a `Vector3` position, a quaternion, a `Vector2` velocity and one float of angular velocity, the 3D
one two `Vector3` velocities, 12 bytes more per body before packing **[docs]**
(`Runtime/Generated/Component/Prediction/RigidbodyState.cs`, 4.7.5). The game's own fields grow more in 3D.

## What FishNet 4.7.5 sends [docs]

From `Runtime/Object/NetworkBehaviour/NetworkBehaviour.Prediction.cs` and `Runtime/Managing/Prediction/PredictionManager.cs`:

- `Server_SendReconcileRpc` writes the whole struct with `WriteReconcile<T>`. The delta path
  (`WriteDeltaReconcile` / `ReadDeltaReconcile`) is compiled out behind `#if DO_NOT_USE`.
- With state forwarding on (`NetworkObject`, `_enableStateForwarding = true` by default) the state goes to every
  observer; with it off, only to the owner.
- It is sent while `_remainingReconcileResends` is above zero. The counter is reset to `RedundancyCount`
  (`StateInterpolation + 1`; State Interpolation defaults to 2) whenever a non-default input runs, a queued created
  input runs on the server, or the server's transform moved past a small threshold. A reconcile on
  `Channel.Reliable` is sent once.
- State packets leave on `Channel.Unreliable` (`PredictionManager.SendStateUpdate`).
- There is no per-connection filter inside that loop. Sending far or off-screen objects less often needs an
  embedded, patched copy of FishNet.

So every byte of the state struct is multiplied by objects x observers x tick rate while anything moves.

## The measured bill [proven]

2D dogfight, 12 craft, 50 Hz: the reconcile was the largest message kind, about 180 B per craft per tick per
receiver, 92.5 KiB/s of a client's 241 KiB/s download.

## Hand-write the serializer, lossless [proven]

FishNet uses a static `WriteX(this Writer, X)` / `ReadX(this Reader)` pair instead of its generated serializer.
Give the state a presence mask: one bit per optional part, and skip a part only when all its bits are zero. Every
part that is sent goes through the same FishNet writer as before. No quantising: the client gets the struct bit for
bit, so prediction sees exactly what it saw before the change.

```csharp
public static class CraftStateSerializer
{
    [System.Flags] private enum Parts : uint { None = 0, LastPush = 1 << 0, Contact = 1 << 1, Boost = 1 << 2 }

    public static void WriteCraftState(this Writer w, CraftState v)
    {
        Parts parts = PartsOf(v);
        w.WriteUInt32((uint)parts);
        w.WritePredictionRigidbody2D(v.Body);   // by name; 3D: WritePredictionRigidbody
        w.Write(v.PendingPushes);
        w.Write(v.Life);
        w.Write(v.Position);
        if ((parts & Parts.LastPush) != 0) w.Write(v.LastPush);
        if ((parts & Parts.Contact) != 0) w.WriteSingle(v.ContactLeft);
        if ((parts & Parts.Boost) != 0) w.Write(v.Boost);
    }

    public static CraftState ReadCraftState(this Reader r)
    {
        var parts = (Parts)r.ReadUInt32();
        var v = new CraftState();
        v.Body = r.ReadPredictionRigidbody2D();
        v.PendingPushes = r.Read<PendingPush[]>();   // allocates per message: see wire-without-garbage.md
        v.Life = r.Read<uint>();
        v.Position = r.Read<Vector2>();
        if ((parts & Parts.LastPush) != 0) v.LastPush = r.Read<PushAnchor>();
        if ((parts & Parts.Contact) != 0) v.ContactLeft = r.ReadSingle();
        if ((parts & Parts.Boost) != 0) v.Boost = r.Read<BoostState>();
        return v;
    }

    // Bit tests, not ==: -0f equals 0f but is not zero bits, and NaN equals nothing.
    private static bool IsZero(float f) => System.BitConverter.SingleToInt32Bits(f) == 0;
    private static Parts PartsOf(in CraftState v) { /* one IsZero test per optional part */ return Parts.None; }
}
```

Measured: 178 B -> 88 B per craft idle, 112 B with a push in flight.

- **Call the body writer by name.** Inside the hand-written writer, a generic `w.Write<PredictionRigidbody2D>(...)`
  made the code generator build a field writer for the class; it wrote one byte and no body, and the body silently
  stopped reconciling. A pending-push reconcile test caught it. In 4.7.5 the 3D serializers
  (`PredictionRigidbodySerializers`) carry `[DefaultWriter]` / `[DefaultReader]` and the 2D ones do not; call
  `WritePredictionRigidbody2D` / `WritePredictionRigidbody` by name in both.
- **Test every field.** A reflection test sets each field to a non-default value one at a time (nested structs and
  array elements included), round-trips the struct through `WriterPool.Retrieve()` and
  `ReaderPool.Retrieve(writer.GetArraySegment(), null)`, and expects a bit-exact result. A field forgotten in the
  writer or the reader fails there, not in a playtest.
- **A new state field goes into the serializer too.** Put that rule in the serializer's header comment and in the
  test's failure message.

## Event data kept in state needs a resend window [proven]

A one-off fact stored in the state (the last push's motion anchor) rode along every tick until the next death, on
about 5 of 12 craft in combat, 25 B each.

- The server sends it for N ticks after its own tick (25 ticks = 0.5 s at 50 Hz), then default.
- The client takes each event once, keyed by its tick.
- Prove the cut drops nothing: pair the server's sent rows with the clients' received rows. In the example every
  anchor arrived, the first copy within 3 ticks.

## Result [proven]

12 craft (5 firing clients + 7 bots), 50 Hz, against the build before both cuts, interleaved runs:

| Measure | Before | After |
|---|---|---|
| Reconcile, listen host | 92.5 KiB/s | 71.6 KiB/s |
| Reconcile, dedicated | 93.9 KiB/s | 73.0 KiB/s |
| A client's download, listen host / dedicated | 241 / 256 KiB/s | 217 / 234.5 KiB/s |
| Listen-host upload, 11 players | 21.7 Mbit/s | 19.6 Mbit/s |
| Replicate | 50 KiB/s | unchanged |

Judge such a change against the spread of interleaved control runs, not one before/after pair.

## Documentation

- FishNet custom serializers: <https://fish-networking.gitbook.io/docs/guides/features/data-serialization/custom-serializers-guides>
- FishNet PredictionManager settings (State Interpolation): <https://fish-networking.gitbook.io/docs/fishnet-building-blocks/components/managers/predictionmanager>
