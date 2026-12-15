---
name: fishnet-destructible-terrain
description: >-
  Makes destructible terrain agree on every machine in a FishNet game with client prediction: why terrain is not
  rolled back, carves as ordered, quantised server world events (stable obstacle id, integer cells, seed, world
  epoch) sent reliably in per-tick batches, a bounded idempotent checkpoint that late joiners and rejoiners rebuild
  from, a rematch that heals and re-carves under a new epoch, per-obstacle state hashes that detect divergence, the
  client's own predicted hole on a separate pending mask erased when refuted, collider rebuild cost, crumb removal,
  cosmetic debris, headless servers, and who holds the carve log on a listen host or over Unity Relay. The 2D parts
  (sprite masks, Physics2D box rows) are marked; 3D voxel or mesh destruction is untested carry-over. Use when adding
  destructible walls or terrain to a networked game, or when a hole exists on one machine only, a late joiner sees
  intact walls, a rematch keeps old holes, rounds pass through a wall on one client, or a carve costs a frame spike.
metadata:
  uma-author: "Soczó Kristóf"
  uma-contact: "https://github.com/Lonsdale201"
  uma-framework: "fishnet"
  uma-version-tested: "FishNet 4.7.4 - 4.7.5 (free), Unity 6000.6"
  uma-physics: "2d and 3d"
  uma-maturity: "stable"
  uma-last-updated: "2026-12-15"
---

# FishNet destructible terrain

Keep destructible terrain identical on the server and every client without rolling it back: the server cuts, a small
quantised event carries the cut, every machine applies the same integer rule, and a hash proves they agree. For
action games with client prediction where rounds, explosions or tools remove parts of the level. It does not cover
the prediction of the shots themselves or the physics of the falling pieces; it points to those skills.

Applies to: 2D and 3D for the network rules (events, ordering, epochs, checkpoints, hashes, hosting). The worked
example is a 2D physics dogfight (PvP, up to 12 craft, 50 Hz tick, client prediction with server-final combat,
dedicated Linux servers and listen hosts) with paper, cardboard and plastic sheets drawn as sprites with a mask and
collided as rows of `BoxCollider2D`; those parts are **2D only** and marked. Voxel or mesh destruction in 3D was not
built in either source game; the carry-over is **[rec]**.

## When to use this skill

- Adding walls, floors or props that shots or explosions destroy, in a networked game.
- A hole exists on one machine only; a round passes through a wall on one client and stops on another.
- A late joiner or a rejoining player sees intact walls; a rematch keeps last match's holes or loses new ones.
- A carve costs a frame spike, or collision of carved objects grows expensive.
- Deciding where the carve log lives on a listen host or a Unity Relay session.

## Why not roll it back [proven + docs]

- FishNet's prediction replays objects from a reconciled state (`fishnet-client-prediction`). Terrain is not a
  predicted object: it is a large, changing collision shape. Restoring it per reconcile means snapshotting and
  rebuilding colliders tens of times a second.
- Unity's 2D Physics Core world can snapshot and restore (`PhysicsWorld.CreateSnapshot` / `ApplySnapshot`, Unity
  6000.6 only), but its manual says snapshots are not intended for high frequency, and they cover that world only,
  not legacy colliders. **[docs]**
- So terrain changes on the server only, once, and is never predicted into collision. The client may draw a guess;
  collision waits for the server's event. **[proven]**

## The carve event [proven]

```csharp
public struct CarveEvent           // 8 bytes on the wire
{
    public ushort ObstacleId;      // stable id from the level, never an instance id
    public short CellX, CellY;     // centre in the obstacle's own grid cells
    public byte CellRadius;        // at least 1: a hit that leaves no mark reads as a broken weapon
    public byte Seed;              // outline turn and mirror from the cell, plus a look mark (soot, charred rim)
}
```

- **Stable obstacle ids.** Sort the destructible objects by hierarchy path (name and sibling index per level) and
  number them; every machine that loaded the same scene gets the same ids. Instance ids and `GetHashCode` differ per
  process. See `fishnet-time-and-identity` for identity in general.
- **Quantise once, in one function.** World hit point -> the obstacle's local space -> cells with `FloorToInt` per
  axis (cells may differ by axis on a stretched object). `FloorToInt` is monotonic across zero; rounding changes
  direction at .5. A second place that rounds will one day round differently. A stretched sheet once carved row 2
  for a hit in row 24, on every machine alike: agreement is not correctness, test the cell that was hit.
- **Integer-only shape.** The torn outline is a table of 32 radii in 1/64 steps; the cell test uses integers. The
  Linux server and Windows clients build the same grid bit for bit; a float sine can differ in its last bit between
  C runtimes and flip a rim cell. The shader draws the same knots as floats, for the look only.
- **Derive the outline's turn from the cell, not from a random roll.** Two holes at the same centre then have the same
  outline, so the larger contains the smaller, and a checkpoint may keep only the largest (below).
- **A hardness cliff.** A weapon below the material's hardness carves nothing; above it the hole grows with
  power / hardness up to a cap. A refusal is shown as a local "does not cut" spark.
- Changing the outline table or the cell rule changes every machine's collision: treat it as a protocol change.

## Server: apply at once, record, batch per tick [proven]

- The server's contact calls `Carve`: the collision changes immediately, on that tick, so the next round already
  meets the hole. A drawing machine also draws it. Then a hook hands the event to the world component.
- The world component stamps the stable id, adds the event to the obstacle's **checkpoint**, and only if the
  checkpoint changed queues it for this tick. At `PostTick` it sends the tick's holes as reliable broadcasts, at most
  128 per message (about 1 KB), each message carrying the world epoch and the tick, to ready connections only.
- Reliable and ordered: FishNet `Channel.Reliable` maps to LiteNetLib `ReliableOrdered` on Tugboat and to a
  `ReliableSequencedPipelineStage` pipeline in FishyUnityTransport, so the Relay path keeps the order too. **[docs]**
- A connection is "ready" after it loaded the arena scene and said so with its protocol version; it then receives
  the epoch first, then the checkpoint, then live batches. Nothing is sent to a connection still loading.

Message shapes, checkpoint, join and rematch code: `references/carve-wire-and-checkpoint.md`.

## Clients: epoch, dedupe, the shown tick [proven]

- Accept a world message only for the current epoch, and never on the machine that runs the server.
- Add each hole to the client's own copy of the checkpoint; apply it only if the checkpoint changed. Duplicates,
  resends and a joiner's snapshot overlapping a live batch are then harmless.
- Hold live holes until the tick they belong to is shown (the same presentation delay as other server events), so a
  wall opens when the drawn round arrives, not before it. Snapshot holes (tick 0) apply at once and shed no debris.

## Checkpoint, late joiners, rejoiners, rematch [proven + experimental]

- **One largest hole per centre cell**, keyed by the cell. Bounded by the obstacle's grid plus the largest radius,
  not by match length; adding is idempotent and order-independent. A whole-log replay would grow with the match.
- **Late joiner or rejoiner**: the epoch message, then every obstacle's checkpoint sorted row-major, in chunks of 128.
  A rejoiner is treated exactly like a joiner; it keeps nothing from its earlier visit.
- **Rematch**: the server heals every obstacle from an authored copy of its cells (a runtime heal, not an editor
  restore), empties the checkpoints, bumps the epoch and sends it. A client that sees a new epoch for the scene it has
  resets its masks, its checkpoints and its pending guesses. Without the reset, a new hole at a cell carved last match
  was dropped as a duplicate and that client kept a wall nobody else had. A level change bumps the epoch the same way.
- A lab lifecycle test asserts four states on server and clients at 80 ms latency, 2% loss, 2% reorder, 30 fps:
  intact, carved, healed, re-carved; grid hash, cell count, collider count and a GPU pixel read must agree. Lab
  only. **[experimental]**

## The client's own pending hole [experimental]

Detail: `references/pending-hole.md`.

- Only the client's own shots. Draw the predicted hole into a second pair of channels of the mask render texture,
  never into the server hole channel and never into collision. Debris may fall at once.
- **Confirm**: the server's hole replaces the nearest guess on that obstacle with a radius within 1 cell, centre
  within the larger radius + 2 cells. **Withdraw**: a refuted contact or a withdrawn explosion erases it by shot id.
  **Expire**: unconfirmed after `clamp(1.5 x RTT + 0.45 s, 0.5 s, 1 s)`.
- Measured: of 708 confirmations, 36 (5%) were 2-5 cells (0.25-0.6 u) off, because the bullet's guess starts from
  the pose the client saw; blast holes matched exactly. **Open problem.**

## Collision rebuild cost [proven + experimental, 2D]

Detail and the 3D carry-over: `references/collision-and-3d.md`.

- One `BoxCollider2D` per solid run per row; rebuild only dirty rows; reuse boxes and park spares disabled. Disable a
  box before `Destroy`, because `Destroy` is deferred to the end of the frame and the box would still collide.
- A cell is open if the torn outline touches it at all. With "open only if the core is inside", 0.18 u of paper that
  looked cut still stopped rounds.
- **Remove crumbs** after each hole: threads under 3 cells wide and pieces under 64 cells. It is order-independent,
  so every machine gets the same result. Crumbs had also hindered bot routes and the homing missile. **[proven]**
  Measured once, on a test arena shot to 35%: boxes 1293 -> 959 (-26%), 0.18-0.29 ms per hole including the draw.
  **[experimental]**
- Server carve 0.2-0.4 ms. The first hole of an arena cost 20-110 ms until the carve passes and debris were warmed
  at load. **[experimental]**
- Carved row objects are expensive neighbours for debris: `unity-2d-physics-worlds`.

## Debris is cosmetic and local [proven]

- **Pieces from a hole are pictures.** Every machine sheds its own from live holes: one pooled mesh (640 pieces, four
  vertices each, one draw call), no colliders, nothing decided, nothing sent. A snapshot or a rematch re-carve sheds
  nothing; a confirmed own guess does not shed twice; a headless server sheds nothing.
- **Physics debris that lands on terrain** (wreck pieces in the worked example) lives in a separate world, kept out
  of the prediction replays (`unity-2d-physics-worlds`). That world needs its own copy of the arena: when a carve
  resizes, adds or retires a box, tell the copy about that box only, so a hole costs the rows it touched.
- Version note: the worked example's debris world is a 2D Physics Core `PhysicsWorld` (namespace
  `Unity.U2D.Physics`, Unity 6000.5+; `UnityEngine.LowLevelPhysics2D` in 6000.3-6000.4; absent before 6000.3). A
  legacy second scene (`LocalPhysicsMode.Physics2D`) works in every Unity 6 release. **[docs]**

## Headless server [proven]

- Detect "no graphics" by `UNITY_SERVER`, `-nographics` or `SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null`.
  Batch mode alone is not headless: lab clients in batch mode do draw. Before the check a server logged about 230
  shader-pass errors per round from trying to draw holes.
- Build collision on the server anyway: it is the only collision that counts.

## Hash checks [proven + experimental]

- Per obstacle, a 32-bit FNV-1a over the solid-cell bits, logged after each carve on every machine. **[proven]**
- The lab compares the last hash per obstacle; the divergence limit is 0. Free-play lab runs: 0 diverged obstacles
  and 0 client-only holes in every mode. Lab only; live sessions are not compared. **[experimental]**
- Match obstacles across machines by stable id or by shared cells, never by a local id: one host logged the mask's
  own id (35-51) before the network ids (0-8) were assigned.
- A matching hash proves the grids agree after the fact; it does not prove every transient predicted contact matched.
  Lab and ledger: `fishnet-net-lab`.

## Listen host and Unity Relay [proven + docs + experimental]

- **The host is the authority.** The carve log, checkpoints and epoch live in the host's process; the host's
  machine runs the same server path as a dedicated server.
- **The host's own client sees a hole with no round trip**: the server cut it on that tick and the host draws the
  same mask. The host does not predict carves and ignores the world broadcasts (the accept rule refuses them where
  the server runs).
- Guests get the same reliable batches through Relay; ordering holds there too (above). **[docs]** When the host
  leaves, the session ends and the terrain with it; there is nothing to migrate. The Relay path was measured in a
  lab between two machines. **[experimental]** Sessions: `fishnet-unity-relay`.
- Fairness: the host sees holes about one round trip earlier than guests and could fire through a fresh hole sooner.
  This was not measured. **[rec]**

## Not finished in the source game [rec]

- The 5% bullet-guess offset above is open.
- A blast's hole is applied while its pushing wave still travels, so server and client may disagree on cover during
  the push. Decided, not built: defer the hole until the wave has passed.
- No terrain history for lag compensation: server replays of late inputs step against the present terrain (the craft
  have a hull history; the walls do not).
- A joiner's snapshot size and time on a heavily carved map were not measured.

## Traps

- **Hole on one machine only** -> a second rounding site, or float math in the shape -> one quantising function,
  integer outline, hash per obstacle.
- **A new hole is missing after a rematch** -> the client's dedupe still holds last match's cells -> reset
  checkpoints and masks on a new epoch.
- **Late joiner sees intact walls** -> holes sent before the joiner was ready, or the snapshot skipped -> send the
  epoch and the checkpoint on the ready handshake.
- **Old match's holes land in the new match** -> messages without an epoch -> epoch on every world message.
- **Rounds stop on paper that looks cut** -> cells cleared only when the core is inside the hole -> open any touched
  cell, remove crumbs.
- **A round stops on a box that a carve just removed** -> `Destroy` is deferred to the end of the frame -> disable
  the box first.
- **A guessed hole lingers or flickers** -> no expiry, or a withdrawal by position instead of by shot id -> expiry from
  RTT, withdraw by shot id.
- **First carve of a map hitches** -> first-call costs of passes and debris -> warm them at load.
- **Hundreds of shader errors on a server** -> drawing on a headless process -> detect no-graphics, skip the mask.

## Cross-references

- `fishnet-client-prediction` for predicted shots, withdrawals by shot id and the presentation clock.
- `unity-2d-physics-worlds` for debris bodies, sleeping, callbacks and the second world.
- `fishnet-unity-relay` for listen-host sessions over Relay and what happens when the host leaves.

## What this skill does NOT cover

- Predicting rounds and explosions themselves; damage rules; lag-compensated hitscan.
- Building 3D voxel or mesh destruction (only the carry-over is outlined).
- Bot routes through carved terrain (`fishnet-server-bots`).

## References

- FishNet documentation:
  - Broadcasts: <https://fish-networking.gitbook.io/docs/guides/features/network-communication/broadcasts>
  - Client-side prediction: <https://fish-networking.gitbook.io/docs/guides/features/prediction/what-is-client-side-prediction>
  - Server, client, host: <https://fish-networking.gitbook.io/docs/guides/high-level-overview/terminology/server-client-host>
  - Scene management: <https://fish-networking.gitbook.io/docs/guides/features/scene-management>
- Unity 6000.6 script reference (all exist in every Unity 6 release):
  - `BoxCollider2D`: <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/boxcollider2d.md>
  - `CompositeCollider2D`: <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/compositecollider2d.md>
  - `CustomCollider2D`: <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/customcollider2d.md>
  - `RenderTexture`: <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/rendertexture.md>
  - `SpriteMask`: <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/spritemask.md>
  - `SystemInfo.graphicsDeviceType`: <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/systeminfo/graphicsdevicetype.md>
  - `Object.Destroy`: <https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/object/destroy.md>
- FishNet 4.7.5 source (relative to the package root):
  - `Runtime/Managing/Server/ServerManager.Broadcast.cs` (`Broadcast<T>(NetworkConnection, T, bool, Channel)`)
  - `Runtime/Transporting/Transports/Tugboat/Core/ServerSocket.cs` (`Channel.Reliable` -> `ReliableOrdered`)
  - `Runtime/Utility/Template/TickNetworkBehaviour.cs` (`TimeManager_OnPostTick`)
- FishyUnityTransport 2.0.0-pre.2: `UnityTransport.cs` (`SelectSendPipeline`, reliable sequenced pipeline).
- Detailed material: `references/carve-wire-and-checkpoint.md`, `references/pending-hole.md`,
  `references/collision-and-3d.md`.
