# 10 — Looks for the design round

What the pictures of the screens ([09](09-screens.md)) show and no repair decides: what comes first, how full a window
is, what belongs in which window. Each line has the id of its screen. A look that is plainly broken is mended and does
not stand here.

## Terminal

Seen at 120x36 and at 160x50.

**Every screen**

- The number row and the action bar both say `1` to `8` and mean different things: a digit opens a screen, and Shift
  with the digit does an action. At 120 columns there is no room to say so.
- At 120 columns the screens lose their names and are bare digits and letters, but for the open one.
- `main-log`, `main-bridge`, `main-simulator`: the people, the quest, the scene and the actions share one column of 24.
  The quest shows its next step, and `+11` for the lines below it. At 160 the column is no wider.
- `main-3d-station`, `unit-doll`, `chart-orbits`: `Enter: chat` stands in the last two rows, one under the other.
- The top line of a picture names the graphics protocol and the size of the picture. Is that for a player?

**Desks** (`trade-*`, `sailing-plan`, `coop-*`, `world-*`, `squad-*`)

- The heading of the tab says its name for the second time, and "Select an action and press Enter" on every tab.
- The list gets half of the desk at most, also when nothing is below it: `trade-works`, `squad-foundry`, `squad-party`.
- "Answers (0 lines)" and its hint take two rows before the first answer.
- Acts stand as rows among the facts, five spaces in: `coop-lots`, `coop-contracts`, `world-site-proposal`. `(off)`
  does not say why; the details below do.
- A row that is a sentence is cut, and its details say it again: `trade-jobs`, `trade-cores`, `sailing-plan-held`,
  `world-isidis`.
- `trade-bay`: "unknown" three times. `trade-history`: one point is no trend, and the two charts are empty.

**The port drawer** (`trade-exchange`, `trade-bids`, `cargo-hold`, `trade-jobs-menu`, `simulator-lobby`)

- One row holds the tabs, the letters that buy and sell, the amount and four more keys:
  `<Buy(b)|Sell(l)|Hold(i)|Arb(a)> Qty[/]/M:5 [1/10] v:flt u:refuel r:ref`. `flt`, `ref`, `Arb` and `M` explain nothing.
- `trade-jobs-menu`, `trade-works-menu`: a menu whose rows open the tabs of a desk. Is the step needed?
- `sailing-route`: the ports say "a later leg" in most rows. `sailing-stopped`: two sentences in an empty window, and not
  why the ship stopped.
- `person-vendor`: the quest stands above the questions, in four colors.

**Pictures with a panel below**

- `space-tactical`, `space-bridge`: a mount takes two rows at 120, and the log of the fight shows its last lines only
  when few contacts are near. Point defense is named three times. While torpedoes come in, the top line at 120 cuts the
  command of the quest behind them.
- The key line of the bridge has sixteen entries. At 120 the last of them give way to `…`: which are needed least?
- `cockpit-picture`: at 120 a contact is cut after its bearing, so its odds and `LOCK` show only at the top. The last two
  actions are `+2`.
- `unit-sections`: three of seven panes have nothing to show. `unit-damage`: `facet/center_torso/rear/armor`.

**Others**

- `mind-workshop*`: a field has its name, its id, its channel, a bar, its value and its raw value in one row. The two
  rows of keys are the same on every page, also where a key does nothing.
- `quests-log`: each objective stands there twice when its instructions repeat it. The seven steps of the tour break in
  the middle of a name.
- `avatar-hair`: the look is a list of words with no picture. The last line but one is the spec that `+avatar/set` takes.
- `mail-inbox`: no date.
- `mail-sent`: the terminal never asks for this folder, so no player sees the screen. Its rows name the sender, who is
  the player. An entry on the wire does not say to whom it went; only a letter that is asked for by its id does.
- `quarry-site`, `quarry-ground`: the readings are wrapped into 24 columns beside a map with free room.
- `chart-sky`: each window repeats the ship, the span and the way of the search. What a buyer asks reads like a log.
