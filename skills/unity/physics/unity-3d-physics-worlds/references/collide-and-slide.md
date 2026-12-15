# Kinematic collide-and-slide for carried, pushed and driven objects

3D only (PhysX queries), Unity 6000.6. Worked example: a 4-player co-op simulation whose pushed carts, trolley, hand
truck, pallet jack, pallet truck and forklift-like vehicle all move kinematically through one shared resolver. Built
and in use for all of them; measured in editor probes and automated co-op runs, with no separate human verdict on the
feel **[experimental]**, unless a line says otherwise. The code below is written for this skill from the game's design;
it was not compiled here.

## The pose test

The resolver knows nothing about carts or forks. Each mover supplies one question: "standing at this pose, what stops
me, and which of my boxes met it?"

```csharp
public delegate bool PoseTest(Pose at, out Collider hit, out Vector3 centre, out Vector3 half, out Quaternion rot);

// A pushed cart: one box over its deck, from 6 cm above the floor up to the top of its load
Collider[] _hits = new Collider[32];

bool Blocked(Pose at, out Collider hit, out Vector3 centre, out Vector3 half, out Quaternion rot)
{
    hit = null; rot = at.rotation;
    half = new Vector3(_deck.x * 0.5f, (_loadTop - 0.06f) * 0.5f, _deck.y * 0.5f + 0.03f);
    centre = at.position + at.rotation * new Vector3(0f, 0.06f + half.y, 0f);
    int n;
    while ((n = Physics.OverlapBoxNonAlloc(centre, half, _hits, rot, ~0, QueryTriggerInteraction.Ignore)) == _hits.Length)
        System.Array.Resize(ref _hits, _hits.Length * 2);        // grown when full, never allocated per call
    for (int i = 0; i < n; i++)
    {
        var c = _hits[i];
        if (c.transform.IsChildOf(transform) || (_pusher && c.transform.IsChildOf(_pusher))) continue;
        if (c.attachedRigidbody && !c.attachedRigidbody.isKinematic) continue;   // a loose body: physics pushes it
        if (LetThroughByRule(c)) continue;      // a loose crate by GAME state: on a guest every body is kinematic
        hit = c; return true;
    }
    return false;
}
```

- **One buffer per call site, grown when full [proven].** A loaded pallet jack pressed against a door jamb retried its
  pose many times a frame with allocating overlap queries: 57 KB of garbage a frame, and the collections were the
  hitches.
- A vehicle tests several boxes: its body, its mast, and each fork blade as its own box (1 cm narrower each side than
  the model's metal, down to 5 mm above the floor while the forks are down). Return the box that met, not the whole
  vehicle's bounds: the push-out is computed for that box.
- What is let through is decided by game state, never by `isKinematic` alone: on a client that does not simulate,
  every shared body is kinematic (`SKILL.md`, multiplayer rule 1).

## The resolver

```csharp
using UnityEngine;

public static class KinematicSlide
{
    const float Skin = 0.004f;                        // m left between it and what it met
    const int PushOuts = 4;                           // a corner is two walls
    public const float TaperShift = 0.08f;            // m sideways, head on
    public const float TaperTurn = 1f;                // degrees per step, head on
    static readonly Vector3[] Pivots = new Vector3[4];
    static BoxCollider _probe;

    // Where a mover at `from` ends up when its step wants `to`. lost: share of the step that went into what it met.
    // If your test records side effects (what it would push), call it once more on the pose you finally take.
    public static Pose Resolve(Pose from, Pose to, PoseTest test, out float lost)
    {
        lost = 0f;
        Vector3 step = to.position - from.position; step.y = 0f;
        float len = step.magnitude;
        Vector3 way = len > 1e-5f ? step / len : Vector3.zero;
        Pose at = to;
        for (int i = 0; i < PushOuts; i++)
        {
            if (!test(at, out var hit, out var c, out var h, out var r))
            {
                // free, but pushed back so far that little of the step is left: head on, try the taper first
                bool headOn = i > 0 && len > 1e-5f && Vector3.Dot(at.position - from.position, way) < len * 0.5f;
                if (headOn && Guide(to, test, way, out var g, out float gl)) { lost = gl; return g; }
                return at;
            }
            if (hit == null || !FlatWayOut(hit, c, h, r, out var n, out float d)) break;
            if (len > 1e-5f && Vector3.Dot(n, way) > 0.2f) break;              // out ahead: through it, not off it
            if (len > 1e-5f) lost = Mathf.Max(lost, Mathf.Clamp01(-Vector3.Dot(way, n)));
            at.position += n * (d + Skin);
            Vector3 gone = at.position - from.position; gone.y = 0f;
            if (gone.magnitude > len * 1.5f + 0.02f) break;                    // never flung further than it went
        }
        if (len > 1e-5f && Guide(to, test, way, out var guided, out float guidedLost)) { lost = guidedLost; return guided; }
        float good = 0f, bad = 1f;                                             // the furthest free point of the step
        for (int i = 0; i < 6; i++)
        {
            float mid = (good + bad) * 0.5f;
            if (test(Lerp(from, to, mid), out _, out _, out _, out _)) bad = mid; else good = mid;
        }
        lost = 1f;
        return good > 0f ? Lerp(from, to, good) : from;
    }

    // Head on: the least sideways shift, else the least turn, that frees the step
    static bool Guide(Pose to, PoseTest test, Vector3 way, out Pose got, out float lost)
    {
        got = to; lost = 0f;
        if (!test(to, out var hit, out var c, out var h, out var r) || hit == null) return false;
        Vector3 side = Vector3.Cross(Vector3.up, way);
        for (float s = 0.01f; s <= TaperShift + 1e-4f; s += 0.01f)
            for (int k = -1; k <= 1; k += 2)
            {
                var p = new Pose(to.position + side * (k * s), to.rotation);
                if (!test(p, out _, out _, out _, out _)) { got = p; lost = 0.5f * s / TaperShift; return true; }
            }
        // turn about where it bears on what it met, the front of the box that met it, that box's middle, the mover
        Pivots[0] = hit is MeshCollider m && !m.convex ? hit.ClosestPointOnBounds(c) : hit.ClosestPoint(c);
        Pivots[1] = c + r * new Vector3(0f, 0f, h.z);
        Pivots[2] = c;
        Pivots[3] = to.position;
        for (float a = 0.25f; a <= TaperTurn + 1e-4f; a += 0.25f)
            for (int i = 0; i < Pivots.Length; i++)
            {
                var pivot = new Vector3(Pivots[i].x, to.position.y, Pivots[i].z);
                for (int k = -1; k <= 1; k += 2)
                {
                    var q = Quaternion.Euler(0f, k * a, 0f);
                    var p = new Pose(pivot + q * (to.position - pivot), q * to.rotation);
                    if (!test(p, out _, out _, out _, out _)) { got = p; lost = 0.3f; return true; }
                }
            }
        return false;
    }

    // The flat way out of a collider for one of the mover's boxes; false when it is not in it, or the way out is
    // mostly up or down (it stands on the thing, or is over it: not a wall)
    public static bool FlatWayOut(Collider other, Vector3 centre, Vector3 half, Quaternion rot, out Vector3 n, out float d)
    {
        n = Vector3.zero; d = 0f;
        if (!Physics.ComputePenetration(Probe(half), centre, rot, other, other.transform.position,
                other.transform.rotation, out var dir, out float dist)) return false;
        var flat = new Vector3(dir.x, 0f, dir.z);
        float m = flat.magnitude;
        if (m < 0.5f) return false;
        n = flat / m; d = dist / m;
        return d < 0.5f;
    }

    // How deep one of the mover's boxes is in a collider, and its least way out (for the "deeper" rule)
    public static float Depth(Collider other, Vector3 centre, Vector3 half, Quaternion rot, out Vector3 way) =>
        Physics.ComputePenetration(Probe(half), centre, rot, other, other.transform.position,
            other.transform.rotation, out way, out float d) ? d : 0f;

    // One hidden, enabled trigger box resized per query: ComputePenetration needs one primitive or convex collider
    static BoxCollider Probe(Vector3 half)
    {
        if (_probe == null)
        {
            var go = new GameObject("Slide probe") { hideFlags = HideFlags.HideAndDontSave };
            go.transform.position = new Vector3(0f, -5000f, 0f);     // its own pose is never used
            _probe = go.AddComponent<BoxCollider>();
            _probe.isTrigger = true;
        }
        _probe.size = half * 2f;
        return _probe;
    }

    static Pose Lerp(Pose a, Pose b, float t) =>
        new Pose(Vector3.Lerp(a.position, b.position, t), Quaternion.Slerp(a.rotation, b.rotation, t));
}
```

- `Physics.ComputePenetration` takes both colliders' poses as arguments, has no side effect on the scene, needs no
  spatial update first, and needs one of the two colliders to be a box, sphere, capsule or convex mesh **[docs]**. Its
  own example notes that both colliders must be enabled. The probe box above is all four.
- The returned direction is the least way out **[docs]**. Past the middle of a thin wall, that is the far side, which
  is why rule 4 in `SKILL.md` compares directions.
- For a non-convex `MeshCollider` the guide asks `ClosestPointOnBounds` instead of `ClosestPoint`.

## Driven vehicles: the touching set and the depth rule

A vehicle pressed against something must still be able to back away and slide along it. Before each step, note what
it touches where it stands, with the depth and the way out; at the candidate pose, block only on something new or on
going deeper.

```csharp
readonly Dictionary<Collider, (float depth, Vector3 way)> _touching = new(), _found = new();

bool Stops(Collider c)
{
    if (!_touching.TryGetValue(c, out var was)) return true;                      // a new contact
    return _found.TryGetValue(c, out var now) && Deeper(was.depth, was.way, now.depth, now.way);
}
```

- Fill `_touching` at the current pose and `_found` at the candidate pose with `KinematicSlide.Depth` for every box
  of the vehicle that overlaps each collider (keep the deepest), and remember which box found each collider: the
  resolver's push-out is computed for that box.
- Without the touching set, a forklift pushed against a cart never moved again. With depth alone, a fast step at a
  slant (12 cm and more) went through a thin wall.
- The forklift-like vehicle steps as a rear-steered bicycle about its front axle: the turn this step is
  `metres x tan(steer angle) / wheelbase`, capped per frame; the front axle moves straight along the heading turned
  by half the step's turn, and the body turns round it. Slower with the forks raised and in sharp turns.

```csharp
// After the resolver: keep the speed along a wall, lose it into one
var got = KinematicSlide.Resolve(from, new Pose(to, turn), SlideTest, out float lost);
speed = Mathf.MoveTowards(speed, 0f, lost * brake * 0.5f * Time.deltaTime);
if ((got.position - from.position).sqrMagnitude < 1e-10f && Quaternion.Angle(got.rotation, from.rotation) < 0.01f)
    speed = 0f;                                                                   // stopped at it
```

## Forks and pallets

- **Floor forks enter only between a pallet's bottom boards** [experimental]. The pallet's colliders are its real
  parts (3 bottom boards, 9 blocks, the deck: 13 boxes). A blade is stopped by a board or a block and by nothing else
  on the pallet. So a pallet jack or pallet truck goes in at a pallet's short ends only; forks raised well over the
  boards (a forklift, more than 0.3 m of lift) go in at any side once lifted. Real euro pallets: a hand pallet truck
  enters only from the 800 mm side.
- **A blade never pushes a pallet.** A blade meeting a board or block is a stop; only the body or the fork carriage
  push, and only with the forks all the way in. Before this, a pallet truck's blade tip met a block and shoved the
  pallet away instead of going under it.
- **The taper guides the blades in.** Measured in probes: the pallet truck enters a short end at up to 8 degrees and
  5 cm off and straightens to 2 degrees, and stops at 12 degrees; the forklift straightens from 12 to 4.7 degrees.
- **Pushing a pallet along the floor is not a physics contact** [experimental]. While pushed, the pallet becomes the
  vehicle's child, so it goes exactly where the vehicle goes on every machine, and it is the pusher's alone (nobody may
  take a crate off it). It is let off where it stands when the vehicle backs away, stands still for 0.6 s, or its
  player does anything else. A pushed pallet takes the next one along, three at most.
  Co-op: two commands, begin and end; the pusher's machine applies both at once (waiting for the host made the
  vehicle stutter), the host checks the begin and mends an end it cannot accept. **Open problem:** on a watching
  machine the pushed pallet may hop a few centimetres when the push begins or ends, because it hangs on that machine's
  copy of the vehicle, which runs a moment behind. Its rest pose is exact on every machine.

## Vehicles pushing loose crates on the host [proven]

- Every frame, each vehicle's velocity and yaw rate are measured from its transform (over 8 m/s or 720 degrees a
  second is a teleport and pushes nothing). Each solid part box of the vehicle and of its load is overlapped with 4 cm
  to spare; every loose dynamic crate found gets the part's own motion at that point, times 1.3 plus 0.35 m/s, turned
  out to the side (dead ahead: aside by the crate's id parity). The vehicle's own pose test lets loose crates through
  by rule, so it is never stopped by one.
- Runs only where physics runs (the host); it uses the vehicle's pose as that machine has it, so a guest-driven
  vehicle pushes from its streamed pose.
- Probe: light, middling and heavy crates pushed 1.75-4.2 m aside, the vehicles went on 4.3-5.9 m, and no crate was
  ever more than 5 cm inside a vehicle (7 of 7 checks). Co-op: a guest drove the forklift-like vehicle into a heavy
  crate, which went 2 m and lay in the same place on both machines.

## Carts pushed by a player

- **Order each frame [experimental]:** the cart's wanted pose is ahead of the player; if that is blocked, turn it only
  as far as it is free (8 tries between the current heading and the wanted one); if no turn frees it, collide and
  slide from where the player last stood free and move the player with the cart; only if that gets nowhere, put the
  player back where they last stood free.
- **Only the pusher's machine tests**; everyone else gets the streamed pose (`fishnet-coop-command-bus`, pattern 7).
- **Moving the walker:** the game disables the `CharacterController`, sets the position, and enables it again,
  whenever it moves a walker by hand.
- **Apart from the pusher [proven].** While pushing, every collider of the cart (and of its load) ignores every
  collider of the pusher. Letting go, the pair stays ignored until the capsule is clear by 5 cm (`ClosestPoint` from
  three points on the capsule's axis); the handle has no collider. Re-enabled at once, with the handle 0.27 m in front
  of a 0.28 m capsule, the controller put the player on top of the cart (a co-op run found it).
- **Ignore pairs after enabling colliders [proven].** A cart standing nested in a stand has its colliders off. The
  game's helper set ignore pairs only between enabled colliders, and it ran before the cart's colliders came back on:
  the player walked into the handle and climbed it to the ceiling. Set the pairs (again) after the colliders are
  enabled or added. Ignore pairs are not saved with a scene either **[docs]**.
- **An NPC's cart has no collider while it is the NPC's** [proven]: an arcade choice, its pose follows the NPC by
  logic on every machine (nothing streamed). Where the host parks it is checked instead: on the NavMesh
  (`NavMesh.SamplePosition`) and an overlap of its body, which ignores people, loose crates and other carts.
- 100 such carts moved by script: no measurable physics cost; it was all drawing (editor).

## Testing it

- **Editor probes** in an empty scene loaded additively far from the level (at y = -600), calling each mover's test
  and the resolver directly:
  - forks: in line goes in; across, at a long side, or 13 cm aside stops;
  - vehicles into a pallet: in line, aside, askew, long side. Line up the fork TIPS with the pallet, not the vehicle's
    middle: 3 degrees about a 2.75 m tip is 14 cm off;
  - steps of 2-20 cm at a thin wall. Make the wall longer than any slide: a 10 m test wall was driven round its end
    and looked like tunnelling.
- **A drive test in the built game**: a 40 m wall far from the level, every vehicle driven at it at 30 degrees; both
  slid along its whole length at their top speeds (2.4 and 3.0 m/s), on the right side.
- **Put the vehicle back where there is a floor before the driver gets out**: a test that left it elsewhere let the
  player step out and fall.

## References

- Physics.ComputePenetration: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/physics/computepenetration.md
- Physics.OverlapBox: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/physics/overlapbox.md
- Physics.OverlapBoxNonAlloc: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/physics/overlapboxnonalloc.md
- Collider.ClosestPoint: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/collider/closestpoint.md
- Collider.ClosestPointOnBounds: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/collider/closestpointonbounds.md
- Physics.IgnoreCollision: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/physics/ignorecollision.md
- CharacterController: https://docs.unity.com/en-us/engine/6000.6/script-reference/unityengine/charactercontroller.md
