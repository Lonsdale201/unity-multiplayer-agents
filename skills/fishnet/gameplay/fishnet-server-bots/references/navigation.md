# Bot navigation in a destructible arena

How the worked example (a 2D physics dogfight with destructible paper and cardboard obstacles, craft about 1.6 u
long, arenas of roughly 90 x 51 to 120 x 68 u) lets a bot find its way. Everything here runs on the server only,
because only the server's pilot decides. The grid is built from **Physics2D** queries and is 2D; the 3D counterpart is
named at the end and is **[rec]**.

## Why a grid and not whiskers [proven]

The first bot flew on whiskers: seven casts fanned ahead of the nose. A whisker cannot tell a gap from a dead end, so
the bot flew into pockets it could not turn round in, and ground against a wall that filled its forward view. A
global grid gives a route before the first metre is flown.

## The grid: built from physics [proven, 2D]

- One cell per world unit. A cell is solid when `Physics2D.OverlapBox` on its centre touches a collider whose body is
  missing or not dynamic. That is the test the craft's own collider would fail, so the map cannot disagree with what
  the craft hits, including carved terrain, whose collision boxes change with every hole.
- Craft and rounds are dynamic bodies and are ignored; only static geometry blocks a cell.
- **Clearance**: the distance of every free cell to the nearest solid one, by a multi-source breadth-first search
  from all solid cells at once.
- **Openness**: how many free cells lie in a window around each cell (radius 6 cells). Computed as a separable box
  filter (rows, then columns): about 9k samples instead of 775k for the nested loop, which had measured 10.6 ms per
  rebuild on the main thread.
- **Rebuild on a timer, sliced, swapped whole.** Every 3 s, 8 rows per frame into a second buffer; the finished grid
  replaces the old one in one assignment and bumps a `Version` counter. A hole carved through a wall is a route within
  about 3 s, and no frame pays for the whole grid. The first build waits 0.25 s after the arena loads.
- One grid per arena, created on demand by whatever needs it, never saved into the scene. The homing missile's path
  reads the same grid.

## The flow field: Dijkstra out from the goal [proven]

The plan is a field, not a path. Dijkstra runs outward from the goal, so every cell holds the cost of reaching the
goal from there, and following the route is "step to the cheapest neighbour". A body with momentum gets knocked off
a list of points; a field answers "which way now" from any cell, including the one an explosion just threw it into.

| Cost term | Default | What it buys |
|---|---|---|
| Step length | 1 or 1.414 (8 neighbours) | the shortest route, all else equal |
| Hard clearance | 4 cells | cells closer to a wall are not traversable at all |
| Wall penalty | step x weight 6 x soft^2, soft = how far clearance is below 7 cells, as a fraction | the route keeps to the middle of a gap |
| Threat penalty | step x weight 6 x (1 - distance / 12 cells) near the threat | a route past the enemy costs more than one round it |
| Corner rule | a diagonal step only if both cells it passes between are traversable | no corner cutting |

```csharp
// Outline only: a binary heap reused between runs, arrays sized once per grid.
public static void Dijkstra(int w, int h, bool[] blocked, int[] clearance, in NavCosts c,
                            int goal, float[] cost, MinHeap heap)
{
    System.Array.Fill(cost, float.PositiveInfinity);
    heap.Clear();
    cost[goal] = 0f; heap.Push(goal, 0f);
    while (heap.TryPop(out int cell, out float d))
    {
        if (d > cost[cell]) continue;                       // stale heap entry
        int x = cell % w, y = cell / w;
        for (int k = 0; k < 8; k++)
        {
            int nx = x + Dx[k], ny = y + Dy[k];
            if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
            int n = ny * w + nx;
            if (!Traversable(blocked, clearance, n, c.HardClearance)) continue;
            if (k >= 4 && (!Traversable(blocked, clearance, y * w + nx, c.HardClearance)
                        || !Traversable(blocked, clearance, ny * w + x, c.HardClearance))) continue;  // no corner cutting
            float step = StepLength[k];
            float soft = Mathf.Clamp01((c.SoftClearance - clearance[n]) / c.SoftClearance);
            float next = d + step * (1f + c.WallWeight * soft * soft) + step * c.ThreatNear(nx, ny);
            if (next < cost[n]) { cost[n] = next; heap.Push(n, next); }
        }
    }
}
```

- Keep the rule pure (arrays in, arrays out). The cases that matter are shapes (a one-cell gap, a pocket with one way
  out, a threat in the only corridor), and as functions over arrays they are unit tests instead of flights.
- A hunt re-plan runs two passes: one from the bot, to know which goals it can reach, and one from the chosen goal,
  which is the field it follows. A flee re-plan runs three: from the threat (how safe each cell is), from the bot (how
  far), and from the chosen goal with the threat penalty.

## Goals [proven]

- **Hunt**: a stand-off point at the preferred range for the current secondary weapon, pushed sideways along an orbit
  tangent (0.38 x range) and led by 0.45 s of the target's velocity. The orbit side alternates by player index, so
  two bots do not take the same line. If that point lands in a pocket the bot cannot reach, fall back to the target's
  nearest open cell, then to a wander goal.
- **Flee and retreat**: score candidate cells by route distance from the threat, clearance (capped) and openness.
  A cell is not a goal if under 55% of its openness window is free (this is what refuses pockets: without it the bot
  chose a wedge between an obstacle and the wall and shuttled in it at 5 u/s), if it is closer than 6 u to the threat,
  or has under 6 cells of clearance. A new goal must beat the current one by a margin before the bot switches.
- **Arrive early.** Six cells from the goal the next one is chosen, so the bot flies through the old goal instead of
  stopping there; the next goal must lie 18 cells away from the last (at 10 it shuttled between two spots).

## Budget [proven + rec]

- Re-plan every 0.5 s per bot, twice as often within 12 u of the threat, and at once when the grid's `Version`
  changes. Between re-plans the bot only reads the field.
- Code notes put the three flee passes over a few thousand cells under 1 ms together. The pilot's cost was never
  profiled on the server; profile it with your own counters before raising the bot count
  (`unity-measurement-method`). **[rec]**
- Stagger re-plans across bots (an offset per bot) so several bots do not plan on the same tick. **[rec]**
- [rec] If many bots share one goal (a flag, a single target), one field serves all of them: compute it once per
  goal, not once per bot.

## Following the field [proven]

- Aim at the cell 9 cells ahead along the field, as far as a clear line reaches, not at the next cell.
- Look 0.9 s ahead along the velocity; if something solid is there, coast and brake.
- Check a direction with a hull-sized `Physics2D.CircleCast`, never a ray: a thin ray slipped through a thin wall
  that the hull could not pass.
- **Stuck watchdog**: under 2.5 u moved in 2 s counts as stuck; re-plan and fly a 0.8 s unstick manoeuvre (nose up
  and away, engine on).
- Flee speeds: 15 u/s cruise in open space (the turn radius grows with the square of speed; at 15 the craft can
  bend round a 7 u circle, which fits between the obstacles), 7 u/s in tight places, 19 u/s when the threat is close
  and there is room.

## Terrain changes under the bot [proven]

- A hole is a route only after the next rebuild (up to ~3 s plus the slice time). A breach shot opens a line of fire
  at once, because the server's collider changes on the carve tick, but the route through it only after the rebuild.
- Carved rows leave thin threads and crumbs; the terrain's crumb tidy (`fishnet-destructible-terrain`) removed pieces
  that made routes look blocked to the bots and the homing missile.

## 3D counterpart [rec]

Not built in the source games. The same rules carry over:

- Build walkability from the physics the craft hits: a NavMesh (AI Navigation package) updated for the changed area
  after a destruction event, or for flying craft a 3D occupancy grid from `Physics.OverlapBox` per cell, rebuilt in
  slices and swapped whole.
- A 3D grid grows with the cube of the size: use coarse cells plus a local cast check, or a sparse structure.
- Probe the way ahead with a hull-sized cast (`Physics.SphereCast`, `Physics.CapsuleCast`, or `NavMesh.Raycast` on a
  NavMesh), never a thin ray.
