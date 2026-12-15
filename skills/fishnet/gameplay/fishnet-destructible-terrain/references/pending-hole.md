# The client's own pending hole

How the worked example (a 2D physics dogfight with client prediction, 50 Hz tick) draws the hole an own shot will
make, before the server's carve arrives a round trip and a presentation delay later. The mask parts are **2D**
(a sprite shader reading a render texture); the confirm, withdraw and expire rules are engine-independent. Written
against Unity 6000.6; the samples were not compiled in this form.

## Why only a picture [proven]

Without it, an own round sparks on an untouched sheet and the hole appears a round trip later; a stream of rounds
sparks on the same spot. Cutting collision early would need a rollback when the server disagrees, which terrain
cannot afford (SKILL.md). So the guess is drawn, its debris falls, and collision waits.

- **Own shots only.** Another pilot's round is drawn from the server's word, and its hole comes with it.
- **The same event the server will make**: the client runs the same quantising function, on the same obstacle id,
  with the same radius rule and the same outline turn from the cell. Only the hit point can differ.
- **Never on the machine that runs the server.** A listen host's own client sees the server's hole on the server
  tick and predicts nothing.

## Where it is drawn [experimental, 2D]

The mask is one `RenderTexture` per obstacle, `RenderTextureFormat.ARGB32` with `RenderTextureReadWrite.Linear`
(the mask is data, not colour; an sRGB texture bent the values):

| Channel | Meaning |
|---|---|
| R | paper (1) or the server's hole (0) |
| G | soot or a charred rim around server holes (1 = clean) |
| B | paper or this client's pending holes |
| A | soot around pending holes |

- The sprite shader shows a pixel cut if either R or B says so. Holes are drawn with a minimum blend, so overlapping
  holes simply merge.
- Never a one-channel format: the shaders read all four channels, and a single-channel texture samples G as 0, which
  painted soot over every obstacle.
- About 32 pixels per unit, so a large obstacle is a few hundred kilobytes.
- Drawing is immediate-mode into the render texture (`RenderTexture.active`, a material pass, `GL.Begin(GL.QUADS)`).
  A headless server allocates no mask at all.

## Confirm, withdraw, expire [experimental]

```csharp
struct PendingHole { public CarveEvent Hole; public ShotKey Shot; public float Expires; }

// The server's carve for this obstacle arrived (live batch only).
public bool Confirm(in CarveEvent hole, out ShotKey shot)
{
    int best = -1, bestDistance = int.MaxValue; shot = default;
    for (int i = 0; i < _pending.Count; i++)
    {
        CarveEvent guess = _pending[i].Hole;
        if (Mathf.Abs(guess.CellRadius - hole.CellRadius) > 1) continue;         // same weapon, same sheet
        int reach = Mathf.Max(guess.CellRadius, hole.CellRadius) + 2;
        int dx = guess.CellX - hole.CellX, dy = guess.CellY - hole.CellY;
        if (Mathf.Abs(dx) > reach || Mathf.Abs(dy) > reach) continue;
        int d = dx * dx + dy * dy;
        if (d < bestDistance) { bestDistance = d; best = i; }
    }
    if (best < 0) return false;
    shot = _pending[best].Shot;
    _pending.RemoveAt(best);
    _redrawPending = true;     // B and A are cleared and every guess still standing is drawn again
    return true;
}
```

- **Confirm** by nearest guess within reach, not by exact cell: the server's round flew on its own tick and may hit a
  cell or two away. The server's hole is drawn into R and G; the guess leaves B and A; its debris already fell, so the
  confirmed hole sheds none.
- **Withdraw by shot id** when the contact is refuted or an explosion is withdrawn or corrected
  (`fishnet-client-prediction`). Matching by position would erase someone else's guess.
- **Expire** after `clamp(1.5 x RTT + 0.45 s, 0.5 s, 1 s)`: one and a half round trips plus the presentation delay
  the server's events are held for. FishNet's `TimeManager.RoundTripTime` is in milliseconds.
- **Redraw, do not subtract.** Holes are merged by a minimum blend, so one guess cannot be taken out of the channel
  alone: clear B and A and draw every remaining guess again. It happens only when a guess goes away.

## Contacts meet the shown wall [experimental]

- While a sheet holds pending holes, the client's picture of its next own rounds treats the pending cells as open:
  a contact query that hits such a sheet reads the cell a quarter-cell past the surface, and if a pending hole hides
  it, the round's picture flies on to where the sheet is shown solid. Without this the next round of a stream sparked
  inside the hole the client had just drawn.
- Picture only. The server and the collision never see pending holes.

## Measured [experimental]

- In lab runs, of 708 confirmations 36 (5%) were 2-5 cells (0.25-0.6 u) off. The bullet's guess starts from the
  pose the client saw, while the server's round flew from the server's pose. Blast holes matched exactly.
- **Open problem.** The confirmed hole then jumps by up to 0.6 u. An idea not built **[rec]**: start the bullet's
  guess from the predicted pose rather than the drawn one, and measure the offset again.
- Cost: the pending draw and its debris are timed per guess in the combat trace; no separate budget number was
  recorded.
