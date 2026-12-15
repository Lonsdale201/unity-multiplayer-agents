# Bot tactics: targets, weapons, beatable aim

The decision rules of the worked example's bot pilot (a 2D physics dogfight: one primary gun, one secondary and one
special per life, carried magazines that refill only on a landing pad). Weapons are named by role, not by the game's
names. Distances are world units (a craft is about 1.6 u long); times are seconds. The rules below are **[proven]**:
built, flown against players in online playtests and tuned from their feedback. The beatable-aim limits are
**[experimental]** (see there). The numbers are tuned for that game, not universal; keep the shape, measure your own.

Keep the decision as plain data: the pilot gathers a `Situation` (ranges, hull fraction, ammo fraction, aim error,
clear line, target behind, closing speed, enemies in a burst radius), a pure rule returns a `Decision` (preferred
range, retreat, fire primary, fire secondary, use special, breach), and the pilot presses the inputs. The rule then
runs in unit tests without flying a match, and on a server without a scene.

## Targets

| Rule | Value | Why |
|---|---|---|
| Candidate | nearest living hostile within sight range | the closest threat is the one that matters |
| Sight range | 58 u | a plain radius: picking checks no line of sight; the clear line matters only for firing |
| Skip | dead targets and respawn-protected targets | shooting a protected craft wastes the magazine |
| Re-pick at most every | 0.75 s | stops flicking between two near targets |
| Engage inside | 26 u | commit to a chase |
| Break off outside | 46 u | hysteresis: without a gap between the two the bot flickered in and out of the chase every few frames |
| Team modes | a hostility check by team | a team-mate is never a target |
| Craft list | refreshed once a second, not searched every tick | a scene search per bot per tick scales badly |

## Aim and fire

| Rule | Value | Why |
|---|---|---|
| Lead | first order: `target + velocity * min(range / roundSpeed, 1 s)` | a crossing target is hit; a perfect lead would be unbeatable, none would never hit |
| Round speed | muzzle speed plus the velocity the round inherits | the speed over the ground, as the round really flies |
| Lead cap | 1 s of flight | beyond it a fast crossing target leads to a point behind the bot |
| Primary aim tolerance | 7 deg off the lead bearing | aimed, not merely "in front" |
| Clear line | a hull-wide cast to the target is clear | shooting into terrain only feeds the carve system |
| Loaded | the magazine has rounds | magazines do not refill in the air, which is what makes it a fight |
| Aim overrides the route | only with a clear line | otherwise the bot keeps flying its field |

## Preferred range by secondary weapon

| Secondary role | Preferred range | Fire window and aim |
|---|---|---|
| Short-range push wave | 13 u | 3 u up to its maximum range, within 12 deg, and only when the push is useful: the target close to a wall or within 8 u |
| Lobbed shell | 8 u | 3 u up to its lob reach, within 16 deg of the aim point lifted for the drop (`0.5 * g * t^2`) |
| Straight unguided rockets | 14 u | 4-30 u, within 7 deg (the window where the rocket arrives before the target moves off) |
| Cursor-aimed long shot | 20 u | 6-34 u; aims with its cursor, not its nose (see beatable aim) |
| None or other | 17 u | - |

## Special weapons by situation

| Special role | Used when |
|---|---|
| Contact or trap mine | ready, target within 7 u and behind or closing at 3 u/s or more; also while retreating |
| Area disabler (a thrown ball that jams engine, guns and controls, no damage) | the target at its fuse range (give or take most of the burst) within 20 deg, and: 2 or more enemies in the burst; or 1 while this bot is hurt; or 1 that is closing at 4 u/s or more, behind, or flying faster than 6 u/s. Never at a parked or already jammed target: two seconds of nothing |
| Shield | recently shot at, or hull at 60% or less, or a target behind within 12 u |
| Tether harpoon | a pursuer behind within reach + 2 u and closing, or a target within reach + 1 u and 30 deg |
| Homing missile | target at 18 u or more, or faster than 10 u/s; beyond the missile's blind distance and within its tracking range; within 18 deg; never at a chaser close behind |

## Breach, retreat, loadout

| Rule | Value |
|---|---|
| Breach a destructible wall | the same destructible blocks the line for 0.65 s or more, primary ammo at 20% or more, target within 34 u, hull above 30% |
| Retreat | hull at 22% or less; or recently shot at (a round passed within 8 u) and hull at 65% or less |
| While retreating | preferred range 28 u; the trap mine, the disabler or the shield may be used; not the homing missile |
| Loadout | a new secondary and special drawn every life, chosen on the pad through the player's own switch rule, with a 0.55 s pad visit |

## Beatable aim [experimental]

A bot reads exact server state, so it would be perfect if allowed. These limits were added because players found the
bots too sharp; they are what a player also needs. They are built and in the playtest builds, but the players' verdict
on them is not in.

| Situation | Limit |
|---|---|
| Cursor-aimed long shot | holds the cast 0.8-1.4 s (random per cast) before it fires; aim error 1.8 deg drawn once per cast (about a hull's width at 25 u); fires only with the nose within 1.5 deg of its aim; gives up after 3 s without a shot |
| Caught on a tether harpoon | 1.1-2.2 s of "surprise" (random per catch), flying on as if nothing held it; then brakes to 2.5 u/s, turns onto the harpoon and shoots it in 0.3 s bursts with 0.7 s pauses, within 10 deg |
| Lead | first order only, capped at 1 s (above) |

## Not built [rec]

- **A general perception and reaction delay.** Read targets from a ring buffer of past world snapshots (for example
  0.15-0.4 s old) instead of the live state, so a bot reacts to a dodge as late as a human would.
- **Difficulty levels.** One struct per bot: reaction delay, aim error in degrees, aim tolerance, retarget interval,
  burst and pause lengths, whether it uses specials. Chosen per server or by the host, validated like the bot count.
- **Team tactics.** Hostility already follows teams; focus fire, spacing and covering a team-mate do not exist.
- **Long soak tuning.** The numbers were tuned in short sessions against a few players.
