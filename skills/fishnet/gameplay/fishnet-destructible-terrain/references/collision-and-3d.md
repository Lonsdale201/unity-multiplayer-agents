# Carved collision (2D) and what carries over to 3D

The worked example (a 2D physics dogfight; paper, cardboard and plastic sheets; cells of 0.125 u) builds collision
for every destructible object from a grid of solid cells. Everything in the first part is **2D, Physics2D (Box2D)**
and **[proven]** unless marked. The 3D part was not built in either source game and is **[rec]**.

## Rows of boxes [proven, 2D]

- The object keeps a bit per cell (solid or open) and an authored copy of it for healing. At runtime the authored
  outline collider (`PolygonCollider2D`) is disabled; the cell grid is the collision.
- One `BoxCollider2D` per run of solid cells in a row. An uncarved sheet is one box per row (46 for a typical sheet).
- **Only dirty rows are rebuilt.** A hole touches the rows it covers; the rest keep their boxes.
- **Reuse boxes.** A row keeps its list of boxes; a rebuild resizes and moves them, adds one only when a row has more
  runs than before, and parks spares disabled. Adding and destroying components per hole is the expensive path.
- **Retire a box by disabling it first.** `Object.Destroy` runs at the end of the frame; a box destroyed but still
  enabled collided with rounds in the same frame.
- **Seams.** Rows overlap by 2% of a cell vertically (0.0027 u here), so a fast round cannot slip between two rows;
  there is no overlap along a row, because that is where the holes are.
- Copy the contact settings of the authored outline onto every new box (physics material, trigger, effector use,
  include/exclude layers, layer override priority, force send/receive layers), or a new box behaves unlike its
  neighbours. Set density only after enabling the box: a disabled collider rejects the write.

## Which cells a hole opens [proven]

- A cell opens if the hole's outline touches it at all (a bias of half a cell's diagonal), not only if its centre is
  inside. With the centre rule, 0.18 u of paper that looked cut still stopped rounds.
- The outline is an integer table and the test is integer arithmetic, so the server (Linux) and clients (Windows)
  open the same cells. The shader draws the same outline in floats for the look only.

## Crumb tidy [proven]

After every hole, on every machine, from the collision bits alone:

1. Remove every thread narrower than 3 cells (0.375 u): a cell that no solid 3 x 3 block covers (a morphological
   opening).
2. Then remove every piece smaller than 64 cells (1 u^2), 8-connected.

- **Order-independent and idempotent**: an opening only removes cells, so any sequence of holes, each followed by the
  tidy, ends in the tidy of their union. The joiner's checkpoint replays holes sorted by cell, not in cut order, and
  still gets the same grid. A unit test applies the same holes in two orders.
- **Local**: only cells within 2 cells of the hole can change, and small pieces are searched only beside what was
  removed, each search stopping once it counted enough cells. The primary gun cuts about twenty holes a second.
- **The author's shape is protected**: threads the level was drawn with (a thin handle, a corner) stay, and a piece
  counts as too small only against half of the authored piece it belongs to, so a small prop is not wiped out by its
  first hole.
- Measured once, on a test arena with every carvable sheet shot down by 35% **[experimental]**: 36 detached pieces
  (25 under 8 cells) and 297 one-cell threads before; after, no piece under 64 cells; boxes 1293 -> 959 (-26%);
  0.18-0.29 ms per hole including the draw. The removed piece sheds its paper as debris and is erased from the picture by a mask pass.
- The two thresholds are collision on every machine: changing one is a protocol change.

## Cost [experimental]

- Server carve 0.2-0.4 ms per hole (apply, rows, tidy).
- The first hole of an arena cost 20-110 ms of CPU (2-10 ms before the torn outline) until the carve passes and the
  debris were warmed at load. Warm the whole path at load.
- The archived design note says the per-row rebuild is incremental and reuses components, but sustained-fire
  fragmentation was never compared against alternatives. **[rec]** before replacing it:
  - `CompositeCollider2D` merging the boxes into outlines (fewer shapes, a regeneration cost per change);
  - `CustomCollider2D` with shapes written directly (no components per run);
  - chunked objects, so a hole rebuilds one chunk.
  Measure box count, rebuild time and contact cost under sustained fire first; the APIs exist in every Unity 6
  release. **[docs]**
- Carved row objects are compound statics, the expensive neighbours for physics debris
  (`unity-2d-physics-worlds`).

## What carries over to 3D [rec]

Not built. The network half carries over unchanged; the geometry half needs its own measurements.

- **Unchanged**: a stable object id, an event quantised once into the object's local grid (voxel cells, or a
  hole-template index plus a quantised position for a mesh), an integer-only shape, the epoch, the bounded idempotent
  checkpoint, reliable per-tick batches, the joiner's snapshot, the rematch reset and the per-object hash over the
  solid bits.
- **Voxels**: the grid is 3D bits; the hash is over the bits; collision is rebuilt per dirty chunk, for example as
  box colliders per run or a mesh collider per chunk. A `MeshCollider` cook is far more expensive than resizing a box;
  budget it per chunk and keep chunks small.
- **Mesh boolean cuts** are rarely bit-identical across platforms (floating point in the cut). Prefer a voxel or cell
  representation for collision and let the visual mesh be approximate; or cut from a precomputed fracture set chosen
  by an integer index, so every machine picks the same pieces.
- **The pending hole** becomes a visual-only decal or a hidden visual chunk; collision still waits for the server.
- **NavMesh**: carve or rebuild the affected area after the event, on the server for server bots
  (`fishnet-server-bots`).
