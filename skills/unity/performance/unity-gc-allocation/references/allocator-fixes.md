# Allocator fixes, before and after

Read this when the capture has named a call site and you need the fix. Each pair keeps the old behaviour; the
measured number is the dogfight's (4 clients + 3 bots, 50 Hz, development IL2CPP players) unless the co-op game is
named. The samples are written for this skill against Unity 6000.6 and were not compiled as printed.

## Numbers formatted per log row [proven: 77.6% of a client's allocation]

```csharp
// BEFORE: 15 strings and a join per row, ~9,000 rows/s on a fighting client
var inv = System.Globalization.CultureInfo.InvariantCulture;
string row = string.Join(",", tick.ToString(inv), x.ToString("F3", inv), y.ToString("F3", inv), kind);

// AFTER: digits written into a reused buffer; the writer takes (buffer, length)
static int Integer(char[] b, int at, long v)
{
    ulong m;
    if (v < 0) { b[at++] = '-'; m = (ulong)(-(v + 1)) + 1; } else m = (ulong)v;
    int start = at;
    do { b[at++] = (char)('0' + (int)(m % 10)); m /= 10; } while (m != 0);
    System.Array.Reverse(b, start, at - start);
    return at;
}
```

- Floats are the hard part. The dogfight's fixed-point writer reproduces the runtime's `"F"` format exactly (round to 7
  significant digits for a float, 15 for a double, then to the decimals; a result that rounds to zero loses its sign)
  and falls back to `ToString` for NaN, infinities and huge magnitudes. A test compares it with `ToString` on 10,000
  random values and 2,000 full rows, in the editor and the IL2CPP player alike. Without such a test, do not swap a
  formatter that someone parses.
- Keep the file writer open and flush on a timer instead of opening the file per append.

## A closure per event [proven: 29 KB/s on a client]

```csharp
// BEFORE: a new closure for every status that waits for its presentation tick
world.PresentAt(next.Tick, () => { if (this != null) Apply(next); });

// AFTER: the state goes into a queue; one cached delegate takes the oldest entry
readonly Queue<Status> _waiting = new Queue<Status>();
Action _applyNext;

void OnStatus(Status next)
{
    _waiting.Enqueue(next);
    world.PresentAt(next.Tick, _applyNext ??= ApplyNext);   // entries run in arrival order
}

void ApplyNext()
{
    if (_waiting.Count > 0 && this != null) Apply(_waiting.Dequeue());
}
```

A lambda that captures nothing is cached by the compiler; one that captures `this`, a local or a parameter allocates a
closure object and a delegate on each evaluation. Passing an instance method as a delegate (`PresentAt(t, ApplyNext)`)
also creates a new delegate each time under the C# version Unity compiles; cache it in a field as above. If the scheduler can drop entries (a clear on reset), give each
queued entry a generation number and skip stale ones, as the dogfight does.

## A multicast event with hundreds of listeners [proven: ~0.46 MB/s]

`+=` and `-=` on a delegate build a new invocation list each time. Debris pieces subscribing and leaving among a few
hundred others made a few KB per subscription.

```csharp
public static class TickClock
{
    static readonly List<Action<float>> List = new List<Action<float>>();
    static Action<float>[] _snapshot = new Action<float>[64];
    static int _snapshotCount, _depth;
    static bool _changed;

    // Same contract as an event: called in subscription order; a call sees the listeners of the moment it began.
    public static event Action<float> Tick
    {
        add { if (value != null) { List.Add(value); _changed = true; } }
        remove
        {
            int i = value != null ? List.LastIndexOf(value) : -1;   // -= removes the last matching one, as a delegate does
            if (i >= 0) { List.RemoveAt(i); _changed = true; }
        }
    }

    public static void Step(float dt)
    {
        if (_changed)
        {
            // a change during a call needs a new array: the running call is still walking the old one
            if (_depth > 0 || _snapshot.Length < List.Count) _snapshot = new Action<float>[Math.Max(List.Count * 2, 64)];
            List.CopyTo(_snapshot);
            if (_snapshotCount > List.Count) Array.Clear(_snapshot, List.Count, _snapshotCount - List.Count);
            _snapshotCount = List.Count;
            _changed = false;
        }
        var snapshot = _snapshot; int count = _snapshotCount;
        _depth++;
        try { for (int i = 0; i < count; i++) snapshot[i](dt); }
        finally { _depth--; }
    }

    [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Reset() { List.Clear(); Array.Clear(_snapshot, 0, _snapshot.Length); _snapshotCount = 0; _changed = false; }
}
```

Test the contract (order, a listener added during a call waits, one removed during a call still runs) beside the
allocation guard.

## `foreach` over an interface [proven: ~0.2 MB/s]

```csharp
// BEFORE: every loop boxes the HashSet's struct enumerator, even over an empty set
public static IReadOnlyCollection<Craft> Active => ActiveSet;

// AFTER: a struct that exposes the concrete enumerator; foreach binds to it, no box
public readonly struct CraftSet : IReadOnlyCollection<Craft>
{
    readonly HashSet<Craft> _set;
    public CraftSet(HashSet<Craft> set) => _set = set;
    public int Count => _set.Count;
    public HashSet<Craft>.Enumerator GetEnumerator() => _set.GetEnumerator();
    IEnumerator<Craft> IEnumerable<Craft>.GetEnumerator() => _set.GetEnumerator();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => _set.GetEnumerator();
}
public static CraftSet Active => new CraftSet(ActiveSet);
```

For an `IReadOnlyList<T>` loop by index instead (`for (int i = 0; i < list.Count; i++)`). The flight step, every
replayed tick and a picture query walked the set; the box was paid on each.

## A struct compared by `EqualityComparer<T>.Default` [proven: 20 KB/s on a server]

Without `IEquatable<T>` the default comparer calls `Equals(object)`, which boxes, and `ValueType.Equals` compares a
struct that holds reference fields by reflection (.NET behaviour). A synced value compared on every set pays it each
time.

```csharp
public struct CraftStatus : IEquatable<CraftStatus>
{
    public uint Tick; public byte Hull; public float Shield; public int[] Ammo;
    public bool Equals(CraftStatus o) => Tick == o.Tick && Hull == o.Hull && Shield.Equals(o.Shield)
                                         && ReferenceEquals(Ammo, o.Ammo);        // same meaning as before
    public override bool Equals(object obj) => obj is CraftStatus o && Equals(o);
    public override int GetHashCode() => HashCode.Combine(Tick, Hull);
}
```

Keep the old meaning field by field (floats by `Equals`, an array by reference if the old comparison did that). A
test that changes each field in turn and expects "not equal" catches the field added later without updating `Equals`.

## Arrays and lists per call [proven]

```csharp
// BEFORE: a new array per pad, per tick and per replayed tick (0.22 MB/s)
var colliders = pad.GetComponentsInChildren<Collider2D>();

// AFTER: the List overload into a reused list
static readonly List<Collider2D> PadColliders = new List<Collider2D>();
pad.GetComponentsInChildren(PadColliders);
// ... use, then
PadColliders.Clear();
```

```csharp
// BEFORE: one hit list per round object (~900 bytes a shot, 26 KB/s)
readonly List<RaycastHit2D> _hits = new List<RaycastHit2D>(16);

// AFTER: one scratch list shared by every round: main thread only, one query at a time
static readonly List<RaycastHit2D> Hits = new List<RaycastHit2D>(16);
int n = Physics2D.Raycast(from, dir, filter, Hits, distance);   // 3D: Physics.RaycastNonAlloc into a reused array
```

In the co-op game several `RaycastAll` calls filtered with LINQ became one cast into a reused buffer, part of its
28.7 to 0.6 KB per frame.

## A snapshot rebuilt on every publish [proven: 18 KB/s on a server]

```csharp
int[] _snapshot;

public int[] Snapshot()
{
    if (_snapshot != null && SameAsRounds(_snapshot)) return _snapshot;   // unchanged: the same array
    var fresh = new int[_rounds.Count * 2];                               // changed: a NEW array
    Fill(fresh);
    return _snapshot = fresh;
}
```

Never write into the cached array: a published value still holds it and compares it by reference.

## An object created per tick for a query [proven: ~0.25 MB/s]

A predicted explosion preview created a GameObject and an emitter per advancing front, per tick. One inactive query
object is kept and reconfigured; `Configure` sets every field, defaults included, so no value leaks from the last use.
On a dedicated server, skip what only draws (the dogfight's hit ring is built only with graphics).

## UI text [proven: 19 KB/s at 60 fps]

```csharp
// rebuild the status text at most 20 times a second, or at once when what it shows changed
if (text == null || Time.unscaledTime >= _nextTextAt || weapon != _shownWeapon || count != _shownCount || ready != _shownReady)
{
    text = mount.StatusText();            // the allocation, now rare
    _nextTextAt = Time.unscaledTime + 0.05f;
    _shownWeapon = weapon; _shownCount = count; _shownReady = ready;
}
```

## A pool whose Reset equals new [proven]

```csharp
[Test]
public void AResetProxyIsANewOne()
{
    var fresh = new RoundProxy();
    var used = new RoundProxy();
    var fields = typeof(RoundProxy).GetFields(BindingFlags.Instance | BindingFlags.Public);
    foreach (var f in fields) if (!f.IsInitOnly) f.SetValue(used, NonDefault(f.FieldType));
    used.Reset();
    foreach (var f in fields)
    {
        if (f.IsInitOnly) continue;
        object want = f.GetValue(fresh), got = f.GetValue(used);
        if (f.FieldType.IsValueType) Assert.AreEqual(want, got, f.Name + " is not reset");
        else Assert.IsTrue(ReferenceEquals(want, got), f.Name + " is not reset");
    }
}
```

`NonDefault` returns `true`, `3.5f`, a non-zero vector, an enum's value 1, and so on per type. Reset also clears what
readonly fields hold (a timeline list): check those by their own state.

## Not measured here [rec]

- **`params` arrays.** A call to a `params T[]` method builds an array each time unless an exact-arity overload exists.
  Add overloads for the hot path's arities; logging helpers are the usual case.
- **`new WaitForSeconds` in a coroutine loop.** Each `yield return new WaitForSeconds(x)` allocates; cache one per
  duration in a field. Neither game measured its share.
- **LINQ alone.** The co-op game removed LINQ together with lambdas, strings and casts; the share of LINQ by itself was
  not separated.
