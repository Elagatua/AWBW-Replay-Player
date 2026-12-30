# Reinforcement reach

An optional map overlay that shades every tile by **how soon each player could put
a freshly built unit on it**, and so by which player the tile belongs to and by how
much. Toggled with `T` or from *Map Visual Settings → Show Reinforcement Reach*;
its options then appear in a panel at the bottom of the player list column.

It measures *reinforcement latency*, not current control. See
[What it does not claim](#what-it-does-not-claim), which is the part most likely to
be misread.

## The quantity

For a chosen reference unit (default Tank) and each player `p`:

| Field on [`ReinforcementReachTile`](../AWBWApp.Game/Game/Logic/ReinforcementReachMap.cs) | Meaning |
|---|---|
| `OwnerID` | the player whose production reaches this tile soonest |
| `Arrival` | fractional turns for that player to arrive |
| `Margin` | how much later the next soonest player arrives |
| `ArrivalTurn` / `RunnerUpTurn` | the **whole** turn each of those two first has a unit standing here |
| `NeutralDistance` | how many of the owner's own moves this tile is back from the front |

`Margin` is where "safe" actually lives. 0 is a dead heat — a true frontline. 2 or
more means the owner gets a whole turn to react before anyone else can be there.

The two turn numbers are kept alongside it rather than derived from it, because they
answer a different question. A margin is a fraction of a turn; a turn is when a unit
is actually there. Both are needed to say where the front *is* — see
[What counts as contested](#what-counts-as-contested) — and a contested tile is drawn
as nobody's and left bare, with [the frontline](#the-frontline) running around the
band rather than through it.

`NeutralDistance` says how far from that front you are standing, and it is the one the
overlay's strength is drawn from. See [Strength](#strength).

### Which units can be measured

`GameMap.MEASURABLE_UNITS` — Infantry, Recon, Tank, B-Copter — rather than
everything buildable. Offering all twenty-odd overflowed the menu off the bottom of
the screen with no way to scroll to it, and these four already span the movement
types that read differently on a map: foot over mountains, tyres down roads, treads,
and air ignoring terrain entirely.

The generator itself has no such limit; widen the array to widen the menu.

### Qualifying buildings

Matched to the unit's `MovementType` by
`GameMap.GetProductionBuildingType`, so the sources are the buildings that could
really produce it:

| `MovementType` | `BuildingType` |
|---|---|
| `LightInf`, `HeavyInf`, `Tire`, `Tread` | `Base` |
| `Air` | `Airport` |
| `Sea`, `Lander` | `Port` |
| `Pipe` | none — piperunners have no source building, so they cannot be measured |

A player with no qualifying building has no field and drops out of the comparison.
Tiles nobody can reach are left untinted. Eliminated players are skipped.

## The algorithm

[`ReinforcementReachGenerator`](../AWBWApp.Game/Game/Logic/ReinforcementReachGenerator.cs)
runs a multi-turn Dijkstra. It is a generalisation of the one-move range display in
`GameMap.getMovementTiles`, and the two now share their cost lookup —
`GameMap.TryGetMoveCost`, which applies weather and the CO's day to day power — so
they cannot drift apart.

Search state per tile is `(turns, spent)`, where `spent` is movement used so far in
the turn of arrival. Relaxing `u → v` across a tile of cost `c`:

- `c > range` — `v` cannot be entered by this unit at all. Skip it.
- `spent + c <= range` — `(turns, spent + c)`, same turn.
- otherwise — `(turns + 1, c)`, a new turn.

That is legal because a unit may end its turn on any tile it can enter, and the
overlay ignores occupancy, so there is never a blocked stopping point.

**Seeding.** A unit cannot move on the turn it is built, so each source building is
seeded at `(0, range)` — turn 0 with nothing left to spend. The first step out of it
is therefore forced into turn 1, which makes "one tank move away" read as 1.

**Priority key.** `turns * (range + 1) + spent`. Since `spent <= range` this only
ever increases along an edge (by `c` within a turn, by at least 1 across one), so an
ordinary `PriorityQueue<Vector2I, int>` is a correct Dijkstra.

**Fractional arrival.** `turns - 1 + spent / range`. A source building reads exactly
0, the far edge of the first turn's reach reads 1.0, and one point into the second
turn reads 1.167. Without the fraction the whole map collapses into three or four
flat bands.

`Arrival` costs one multi-source pass per player, which is why the whole field
rebuilds comfortably inside a frame.

## Invalidation

The overlay is **derived state, like fog**: nothing is stored on an action and
nothing is undone. The field is rebuilt from whatever the map currently holds, which
is what keeps it clear of `GoToPreviousAction` — see
[gotchas.md](gotchas.md#undo-must-be-exactly-symmetric) for why that matters.

`GameMap.MarkReinforcementReachDirty` sets a flag; `GameMap.Update` rebuilds at most
once a frame. It is marked from:

- `GameMap.UpdateBuilding` — the one funnel for captures, destroyed pipe seams and
  fired silos. A change of hands **replaces** the `DrawableBuilding` rather than
  mutating it, so there is no ownership bindable to subscribe to instead.
- `CurrentWeather` — snow and rain change every movement cost on the map.
- `ReplayController.UpdateFogOfWar` — already called at every power start and expiry,
  which is what moves `MoveCostPerTile` and `MovementRangeIncrease`.
- the overlay's own settings.

`setToLoading` drops the generator, because the loading map is a different size to
whatever was being played.

## Fog

In a fogged replay with hidden information hidden, sources come from
`DrawableBuilding.ShownBuildingTile` — what the viewing team last saw — rather than
the true owner. Otherwise the overlay would quietly mark out every base the viewer
has never scouted.

## Rendering

[`ReinforcementReachDrawable`](../AWBWApp.Game/UI/ReinforcementReachDrawable.cs) is a
grid of one drawable per tile bound to the generator's field, sitting above the
building grid and below units.

Each tile draws three things, in this order:

- **Scrim** — a flat grey at `scrim_alpha` (0.35), under everything else and shown on
  every tile regardless of ownership. See [The scrim](#the-scrim).
- **Tint** — the owner's colour, alpha from `NeutralDistance`. Not the faction colour
  itself: see [Colour](#colour). For the alpha, see [Strength](#strength).
- **Frontline** — a 2px opaque edge in the owner's own colour, drawn only on the sides
  where that owner gives way. See [The frontline](#the-frontline).

### The frontline

A tile is **contested** when two players arrive on the same whole turn, or within
`ReinforcementReachGenerator.NEUTRAL_MARGIN` (0.5) of a turn of each other, and
`shownOwner` reports it as nobody's. Ask `IsContested` — never test either condition
yourself; see [What counts as contested](#what-counts-as-contested). Contested ground
is left completely bare — no tint — and the line is drawn *around* that band rather
than through it.

An edge is drawn on a side when the neighbour across it has a different shown owner.
Off the edge of the field counts as the same owner, so the map's own border is never
mistaken for a front.

The line takes the owner's colour rather than white, because it belongs to one player
and not to the gap. Each side of a no man's land therefore gets its own contour and
you can read which way a stretch of line faces off the line itself, where a single
white edging made the two sides look like one shared wall. It is drawn opaque, which
also keeps it visible along the front, where the tint is at its faintest.

> This replaced a 1px border on all four sides of every contested tile. Because the
> contested band is usually several tiles wide, that drew a box around each of them and
> a front came out as a field of loose squares rather than as a line. Drawing only the
> sides that are genuinely a boundary leaves one continuous contour per player, and
> shows the width of the no man's land between them as a side effect.

The field still knows who is marginally ahead on contested ground. It is simply not
worth saying, since the whole point of that band is that neither side holds it yet.

#### What counts as contested

**Ask `ReinforcementReachGenerator.IsContested`.** Never test the margin yourself —
there are two conditions and the margin is only one of them.

```
contested  =  the two players arrive on the SAME WHOLE TURN
           OR their fractional margin is within NEUTRAL_MARGIN
```

##### The same whole turn

A player contests a tile by having a unit standing on it, and **a turn is when that
happens**. Two tanks that both arrive on turn 3 are both there on turn 3, whatever
either had left over on the way in. So equal turns means neutral ground however wide
the fractional margin.

Leaving this out was a real misreading, reported on **Operation Mincemeat** (map
128091) at tile `(3,16)`:

| | arrival | whole turn | spent that turn |
|---|---|---|---|
| Blue Moon | 2.3333 | **3** | 2 of 6 |
| Orange Star, from the base at `(4,1)` | 3.0000 | **3** | 6 of 6 |

A margin of 0.67 is past the threshold, so the tile was drawn as settled Blue Moon —
while Orange Star could put a tank on it that same turn. Across that map the rule
moves 8 tiles of 425, taking contested ground from 73 to 81. It is a correction, not
a redesign.

The fraction still decides `OwnerID`, which is the job it is good at: of two players
arriving on the same turn, the one with movement to spare is genuinely better placed.
It is simply not what decides whether anybody else has a say.

> `RunnerUpTurn` is `int.MaxValue` where there is no runner-up. Guard that before
> comparing, or a tile nobody else reaches — and an empty field, where *both* turns are
> absent — compares equal and reads as a dead heat.

##### Or within `NEUTRAL_MARGIN`

The turn is a coarse unit, and two players can land either side of a boundary while
being as close as the measurement allows: the owner spending its whole turn to arrive
at 2.0, the runner-up arriving on the next turn's first point at 2.1667. A sixth of a
turn apart and plainly a frontline, which the same-turn rule alone would miss.

**Never compare that margin against `NEUTRAL_MARGIN` with a bare `<=`.**
`IsNeutralMargin` allows `1e-4`.

An arrival is `turns - 1 + spent / range`, in single precision. Two players exactly
half a turn apart — a tank reaching a tile with 1 movement point of its second turn
spent against another with 4 — have a true margin of exactly 0.5, but the subtraction
gives **0.500000119**. A bare `<=` then reads the most contested ground on the map as
settled, and hands the tile to whoever happened to be a rounding error ahead.

This is not a corner case. Half a turn apart is as close to the definition of a
frontline as the measurement gets, and ties are common on symmetric maps.

The tolerance cannot swallow a real gap. A margin is a difference of two arrivals, so
it moves in steps of a whole move's fraction — a sixth of a turn for a tank, a ninth
for the fastest thing on the board. Anything genuinely past the threshold is past it
by a hundred times the tolerance. `TestReinforcementReachMargin` pins both ends.

#### Pockets

Nobody owns a tile the reference unit cannot stand on, so a pipe, a mountain range or
a lake comes out of the search as a hole in the field. A hole is a boundary on every
side, so without `absorbPockets` its neighbours draw a complete box around it — a
scatter of little frames well behind the lines, pointing at ground neither player was
ever going to fight over.

`absorbPockets` flood-fills each connected run of ownerless tiles and counts the
distinct players bordering it. **One** means it is not a boundary at all, because
there is nobody on the far side, so the pocket is handed to that player. **Two or
more** means it genuinely lies between them, and it stays bare. Off the edge of the
map counts for nothing either way, so a bay in the corner of one player's ground is
absorbed just as an inland lake is.

An absorbed pocket takes the *lowest* `NeutralDistance` around its rim, so a lake
behind the lines reads as settled while one wedged against the fighting does not
suddenly read as safe ground.

> This does tint ground the reference unit cannot actually reach, which is the one
> place the overlay says something the search did not. It is the lesser of the two
> errors: the tile is unmistakably inside that player's area, the terrain sprite under
> the tint already says it is impassable, and the alternative is a field full of holes.

### The scrim

The terrain is not a blank page, and that is half the reason the overlay is hard to
read. A translucent tint over green grass comes out as a mixture of the two: a blue
wash reads teal over grass and slate over road.

Measured over the game's own tiles, a faction's **hue swings by about 60°** depending
on what it lands on — Blue Moon 63°, Silver Claw 77°, White Nova 101°. That is what
makes two players hard to tell apart even when each is plainly visible on its own, and
no choice of colours can fix it, because it is the terrain doing the mixing.

Washing the terrain toward a flat neutral first cuts the swing to roughly 40°:

| `scrim_alpha` | mean worst-case hue swing |
|---|---|
| 0 | 60.7° |
| 0.25 | 48.6° |
| 0.40 | 39.7° |

> Note that this does **not** show up in the distance-from-terrain measure that
> [Colour](#colour) is built on — by that metric a scrim is worth about nothing. The
> two are asking different questions. One is "how far did the tile move", which a
> scrim does not change; the other is "did it move somewhere that still reads as this
> faction's colour", which is what a scrim is for.

It is a compromise in one respect: a flat grey pulls fogged ground up as well as clear
ground down, so fog is a little less obvious while the overlay is showing.

### Strength

Alpha is **distance back from the front**, in whole moves of the unit being measured.
The contested ground is the most transparent thing on the map and territory thickens
behind it, each move back closing `falloff_per_move` of the distance that is left:

| Moves back | Alpha | Gained over the last band |
|---|---|---|
| 0 — the front | 0.3 | |
| 1 | 0.525 | 0.225 |
| 2 | 0.638 | 0.113 |
| 3 | 0.694 | 0.056 |
| 4 | 0.722 | 0.028 |
| ∞ | 0.75 | |

Only the first two moves off the line are really being read, and they take 0.338 of
the 0.45 between the floor and full strength. Everything from three moves back is
within 0.06 of settled.

Whole moves rather than a smooth ramp, because a move is what a player actually plans
in. The bands say "two turns behind the line" at a glance, which a gradient carrying
the same number does not.

**Closing on full strength rather than climbing to it evenly** is the point of the
table. The back of a player's territory is not what anyone reads the overlay for, so
spending the contrast evenly spends most of it separating two rear areas that are both
simply safe, and leaves too little to tell the first move off the line from the
second. It also means the scale never runs out: there is no map so large that
everything beyond some distance flattens, and none so small that the whole board lands
in one band.

`NeutralDistance` is measured after every player has been searched, because neutral
ground is defined by the comparison between them. Every tile `IsContested` accepts
seeds one further search per player, and a tile takes its answer from its own owner's.
It is the same test the drawable uses, so the ground the strength is measured from is
exactly the ground drawn bare.

That is what makes the unit the ruler: four mountains back from the line is further
than four plains, and a slower CO measures a longer way home.

A map with no neutral ground — one surviving player, or two sealed apart — has no
front to measure from, so every tile keeps an infinite distance and is drawn as
settled rather than as one long frontline.

> Strength was originally `Margin` itself, scaled from 0.14 at a dead heat to 0.45 at
> two clear turns. That answered "how safely is this held", which sounds like the same
> question and is not: it saturates a couple of tiles either side of the line and then
> says nothing, and it cannot tell four plains from four mountains, because margin
> grows with the *difference* between two arrivals rather than with the ground between
> you and the line.

When a map is first shown it is held back until `animateStart`'s fly-in has
finished, then faded in over 150ms — otherwise it sits at full strength over tiles
that are still arriving. `ScheduleUpdateToGameState` finishes transforms across the
whole map, so stepping the replay before that wait is up just shows it immediately.
Toggling the setting is never delayed.

Changing a player's country from the player list repaints the overlay through
`SetPlayerColours`. The field is keyed by player rather than country, so nothing is
recomputed — and `getPlayerIDFromCountryID` resolves against `OriginalCountryID`,
which a country change does not touch.

> `UI/FogOfWarDrawable.cs` looks like the precedent for this and reads like one, but
> it is dead code — nothing constructs it. Fog is actually drawn through per-tile
> `FogOfWarActive` bindables on `DrawableTile`. The reach overlay is a real container,
> so it is the live example of the pattern.

### Colour

The overlay does **not** draw territory in the faction colour. It draws it in an
evened-out colour derived from the faction colour by
[`ReinforcementReachPalette`](../AWBWApp.Game/Game/Logic/ReinforcementReachPalette.cs).
Everything else on screen — unit sprites, the player list — still shows the real one.

Taken at face value the faction colours are not usable as a territory wash. Measured
as the overlay actually draws them — blended over the game's own terrain tiles and
compared in Oklab — Orange Star moves a tile **3.8 times** as far as Grey Sky does.
Three things cause that:

- **The palette's own spread.** Chroma runs from 0.307 at Purple Lightning down to
  exactly 0.000 at Grey Sky. Orange Star's `#f00009` — which is red, not orange, in
  AWBW's own data — sits *precisely* on the edge of what sRGB can show at its hue.
  There is no headroom above it, so evening the overlay out can only ever mean raising
  the other nineteen.
- **The terrain.** The map is green, blue and brown, so Green Earth, Blue Moon and
  Teal Galaxy are camouflaged against the ground they are drawn on while red and
  magenta have no competitor anywhere in it. No palette can fix that, which is why the
  spread narrows rather than closes.
- **Fog**, which is the one that catches you out. See below.

### Fog is half the problem

A fogged tile is multiplied by `DrawableTile.FOG_COLOUR`, `rgb(150,150,150)` — and
osu!framework multiplies colours in **linear** space, so that is a factor of **0.305,
not 0.588**. Mean terrain lightness falls from 0.73 to 0.49.

That turns the obvious fix inside out. A colour picked to stand out against clear
ground by being *darker* than it lands on top of fogged ground instead and disappears.
Worse, the two conditions want opposite things: Silver Claw and Azure Asteroid score
**better** fogged than clear, because they are light and fogged ground is dark, while
Noir Eclipse, Grey Sky and Cobalt Ice are the reverse. So there is no single lightness
that serves the whole palette, and every country is judged on **whichever of the two
conditions it does worse in**.

> This was learned the hard way. The first version put every country at a common
> lightness of 0.45, chosen by measuring against clear terrain only. It looked
> reasonable in the clear and turned to mud under fog, because 0.45 is almost exactly
> where fogged ground sits. Measuring one condition and shipping for two is the whole
> of that mistake.

### What the derivation does

Keep each country's **hue**, which is what carries its identity. Draw it at the
lightness where that hue is **most colourful** in sRGB — its cusp, from
`OklabHelper.CuspLightness` — but **never darker than the country already is**. Then
take **chroma** to whatever that lightness and hue allow.

The cusps are nowhere near each other, and that is the point: yellow peaks around 0.93
where it is nearly white, blue down at 0.46 where it is nearly navy. Drawing every hue
at one lightness is what leaves half of them dim.

Measured worst-case across fog and clear, the spread comes in from **3.82x to about
2x** and the floor **doubles**. Nineteen of the twenty countries gain — Noir Eclipse
most, at +0.083, then Black Hole, Cobalt Ice, Acid Rain and Red Fire, all of which
roughly double. Blue Moon and Purple Lightning move by less than a thousandth, because
they were already sitting at their own cusp and there was never anything to take from
them.

> Nothing is ever drawn darker than its faction colour. That is not an aesthetic
> preference but a consequence of fog: the countries this exists to rescue are the dark
> ones, so moving anybody downwards would defeat it.

### The three that have no hue

Grey Sky is chroma 0.000, Noir Eclipse 0.018 and Jade Sun 0.037. At that distance from
grey the hue angle is rounding noise, so there is nothing to amplify — amplifying it
would pick a colour at random. A near-neutral tint can only ever *darken* a tile, and
the eye reads that as shading rather than as territory, which is why Grey Sky looks
invisible on the map even though it measures mid-table.

Each is handed a hue, chosen to suit the name and to fall in a gap the rest of the
palette leaves open. Having no hue, they have no lightness worth keeping either, so
they simply take their new hue's cusp rather than being floored at their own:

| Country | Hue | Drawn as | Was |
|---|---|---|---|
| Grey Sky | 230° | `#00c2ff`, a steel blue | `#5d5d5d` |
| Jade Sun | 163° | `#00ffb4`, the blue-green jade actually is | `#85927b` |
| Noir Eclipse | 355° | `#fe0098`, a deep crimson | `#574a4a` |

Everything else in the palette is chroma 0.07 or above, so nothing sits near the 0.04
line that separates the two cases. A near-neutral country added later with no hue named
for it is left alone rather than given one at random.

## Settings

| `AWBWSetting` | Default |
|---|---|
| `ReplayShowReinforcementReach` | false |
| `ReinforcementReachUnit` | `Tank` |
| `ReinforcementReachPipeSeamsAsPlains` | false |
| `ReinforcementReachTransports` | `None` |

## Transports

With `ReinforcementReachTransports` set past `None`, transports **already standing on
the board** become ferries. Only those — a transport that could be built later is
already accounted for by the production buildings that would build it.

`GameMap.transport_rules` is the only place in this codebase that states what carries
what, because the player otherwise never needs to know: it replays loads rather than
validating them. Landers take anything that walks or drives, black boats and APCs and
T-Copters take foot soldiers, cruisers and carriers take aircraft. `NavalOnly` keeps
the first four; `All` adds the APC and the T-Copter. Capacity is ignored, since a
lander being full this turn says nothing about whether the route exists.

A ferry needs no special rule to stay in its own water: both legs are searched with
the *transport's* movement type, so a lander is confined to the stretch of sea it is
already floating in, for the same reason a tank is confined to land.

### What a crossing costs

A transport is not a bridge fixed where it happens to be standing — it can sail over,
take a unit aboard and sail back — so a trip is searched as **two legs**.

1. **Empty.** Where the transport can get to on its own, from where it is now.
2. **Loaded.** Where it can get to carrying the unit, searched from every tile the two
   of them could meet on.

A pickup tile is any tile leg one reaches that the unit can reach the side of, and it
happens on the **later** of the two arrivals, since both have to be there. Leg two is
one search seeded at every such tile at its own turn, which is why a transport parked
far from the nearest base is still worth something.

Measuring only from where the transport currently stands was the earlier model and was
wrong whenever the transport had moved off the loading point — in a channel more than
one tile wide it found no boarding tile at all and the ferry simply vanished.

A unit put ashore cannot move until the turn after, so each drop point is seeded with
its turn already spent — the same state a production building is seeded in, and for the
same reason. A drop beside the pickup tile itself is kept rather than suppressed,
because a transport that has not yet moved really can load a unit and set it down on
the far side of a one tile channel in that same turn.

Two simplifications are deliberate. Stepping aboard is assumed to fit in the turn the
unit arrives alongside, which is slightly generous when it arrives with no movement
left. And a unit rides **one** ferry: it is never carried to a second transport and
taken further, because a second pass would need the first pass's drop turns for very
little gain.

**Pipe seams as plains** costs an intact seam as though it had already been blown.
Players break seams to open a route precisely to change reinforcement distance, so
on maps built around that the interesting field is the one after the break. It is
scoped to the overlay: `TryGetMoveCost` takes the flag as an argument, and the unit
range display passes the default, so selecting a unit still shows where it can
really go. Broken seams are terrain rather than buildings, so they never reach that
branch and need no special case.

### Where the controls live

The menu under **Map Visual Settings** carries only the on/off toggle, and `T` does
the same. Everything it controls lives in
[`ReinforcementReachPanel`](../AWBWApp.Game/UI/Replay/ReinforcementReachPanel.cs),
docked into the bottom of the player list column beside the fog dropdown and the
optional control bar. Driving the measured unit through three levels of submenu was
more friction than a setting you flick between while reading a position is worth.

Docking it there rather than floating it means it follows **Swap Sides** without
knowing that setting exists, and it cannot cover the map. It hides by fading to
alpha 0, which makes it not present, so the column's own auto size closes the gap
instead of leaving a hole.

The panel looks each unit up with `UnitStorage.GetUnitByCode`, which throws, so
`MEASURABLE_UNITS` drifting away from `Units.json` fails at startup rather than
silently showing an empty overlay. Its buttons are drawn with the active player's
unit sprites, refreshed from `sortList` — the overlay measures every player at once,
so that is only about the icons not looking like a claim about one side.

> A **reinforcement depth** channel — how many of the owner's bases could feed a
> tile within a horizon of *k* turns — was built and then removed. It counted
> correctly but read poorly as a square growing inside each tile, and the horizon
> slider it needed meant nothing on its own, since it only ever capped that count.
> The generator would need a pass per *building* rather than per player to bring it
> back.

## What it does not claim

- **It is not a control map.** By turn 15 the front is made of units already on the
  field, not of units walking out of bases. This measures how long until a *fresh*
  unit can arrive, which coincides with control in the opening and diverges later.
  The name says so on purpose.
- Funds are ignored. Four bases in reach does not mean four tanks are affordable.
- Transports are ignored unless asked for, so on the default setting reach across water
  is understated on naval maps. Even switched on, only transports already on the board
  count, and only one hop each.
- Neutral buildings are not sources, even when one is plainly about to fall to a
  particular player. Weighting them by who would capture first is recursive.
- Occupancy and blocking are ignored — reach assumes an empty board.
- `Teleport Tile` has no movement logic anywhere in this codebase. The existing range
  display is already wrong on teleporter maps and this inherits that.

## Diagnosing a blank overlay

Every rebuild reports itself through `reportReinforcementReach`, but only when the
line would differ from the last one — the field rebuilds on most actions, so logging
each one would bury the interesting case. A healthy map logs:

```
Reinforcement reach [1vs1 Stalingrad] Tank: 2 players, 4 sources, 380/441 tiles owned, alpha 1.00
```

and a blank one says which of the three ways out it took: the overlay being off, a
unit code absent from `Units.json`, or no qualifying building owned by any surviving
player — the last of which also prints the building count and the fog reveal
setting, since those are what decide which buildings count as sources.

`alpha` is reported because a correct field can still be invisible. If tiles are
owned and alpha is 0, the problem is the fade rather than the search.

Logs are at `%AppData%\AWBWReplayPlayer\logs\runtime.log`.

Nothing is shown on screen when the field comes out empty — no notification, no
message. A blank overlay is far more often correct than broken, and interrupting
someone for picking B-Copter on a map without airports is a heavier response than
picking a different unit deserves. The log line is the whole diagnosis.

### The blank that is not a bug

A map can legitimately have no sources for the measured unit, and then the overlay
is correctly empty. 1vs1 Stalingrad is the worked example: its only two airports are
**neutral**, and neutral buildings are deliberately not sources, so measuring
B-Copter there produces nothing at all until somebody captures one. Measuring Tank
on the same map is fine — it has four bases.

The setting persists across replays, so a unit chosen on one map silently produces
an empty overlay on the next. That is the likeliest explanation for any report of
the overlay "not rendering", and it is why the log names the building type it looked
for.

## Tests

[`TestSceneReinforcementReach`](../AWBWApp.Game.Tests/Visual/Logic/TestSceneReinforcementReach.cs)
builds a 13×5 plain map with one base at each end, where a Tank spends one point a
tile out of six a turn and every figure can be worked out by hand.

Note that assertions read the *owner's* numbers, not a particular player's. On that
map every tile of the bases' own row is within one turn of one end or the other, so
the spill into a second turn has to be looked for off that row.

[`TestReinforcementReachMargin`](../AWBWApp.Game.Tests/TestReinforcementReachMargin.cs)
covers [What counts as contested](#what-counts-as-contested): that two players arriving
on the same turn read as neutral however wide the margin between them, that arriving a
turn later does not, that a tile with no runner-up is not caught by two absent turn
numbers comparing equal, and — for the fractional half of the rule — that an exact dead
heat and an exact half turn both read as neutral while the next real margin up does not.

[`TestReinforcementReachPalette`](../AWBWApp.Game.Tests/TestReinforcementReachPalette.cs)
covers [Colour](#colour) — the Oklab conversions underneath it, and the palette itself.
It runs against the shipped `Countries.json` rather than against colours written out in
the test, so a country added or recoloured later is held to the same invariants instead
of quietly falling outside them: one shared lightness, hue preserved wherever there was
one, chroma at the edge of what each hue allows, no two countries landing on the same
wash, and the spread narrowing from the floor up.
