# 10 — Looks for the design round

What the [pictures of the screens](09-screens.md) show that is a choice and not a fault. What was plainly broken is
mended already. Each row has the id of its screen in [`screens.json`](screens.json).

## Web: trade, Co-op, minds, mail, sailing and the quarry

| Screen | What to decide |
|---|---|
| `trade-exchange`, `trade-listings` | The asks and the bids are what the window is for, and they come last: below the gauges, the quest, the bulletin and the own listings |
| `trade-exchange` | Asks and bids scroll in a box of their own inside a window that scrolls too |
| `trade-posture`, `trade-atlas`, `trade-journeys`, `trade-contacts`, `trade-operations`, `trade-mind-berth` | They all open above the ship bay on the tab of the works. Whether they belong there at all |
| `trade-posture`, `trade-atlas`, `trade-journeys`, `trade-contacts` | The headings name typed commands, such as `@corridor` |
| `trade-advisors` | All advisors in one long list, which takes two pictures of full length |
| `trade-jobs`, `trade-works`, `trade-cores` | Their buttons are flat, and those of the windows around them have cut corners |
| `trade-jobs-salvage` | The forms to post a haul and an escort have hints and no labels |
| `coop-charter`, `coop-treasury`, `coop-vaults`, `coop-assets`, `coop-loans` | One narrow window that scrolls through all of them, with no tabs |
| `sailing-under-way`, `sailing-stopped` | The desk for a departure takes half of the window while she cannot depart |
| `sailing-route` | The four gauges of the ship are on each tab, also where they do not matter |
| `mind-workshop` | The library, three forms and the removal of a draft share one column |
| `mind-buy` | The form lies over the list that it is about |
| `mail-inbox` | A letter opens in the scene, and not in the window of the mail |
| `quarry-ground` | The sites are there twice: as rows with buttons, and as the printed survey below them |
| `vehicle-bay`, `detail-note` | Small windows with few words, beside the large ones that hold the same acts |

## Web: the main screen, the sheet, space, the station, the simulator and the studio

| Screen | What to decide |
|---|---|
| all | The bar at the top takes two rows at both sizes, and its second row holds two or six buttons |
| `main-log`, `main-bridge`, `main-3d-station` | The room, the quest, the row of windows and the row of actions take a third of the height before the talk begins |
| `main-bridge`, `main-under-way` | The row of windows and the row of actions name the ship and her state twice, one above the other. The second is cut |
| `main-toasts` | A notice hangs below the bar and lies over the people of the room for some seconds |
| `main-3d-station` at 1280x800 | The view takes the room of the talk. The column scrolls, but the wheel over the view zooms |
| `quests-log`, `quests-offer`, `sheet-pilot` | A step and its instructions often say the same |
| `rolls-recent` | The last roll is there twice, side by side |
| `unit-sections`, `unit-damage` | Three panes that no server fills. The addresses of the armor are for the staff |
| `actions-list` | Each action says its name twice, in its title and on its button |
| `person-vendor`, `detail-note` | The cross of a small window stands below the title at the left, and in the others at the right |
| `cargo-hold` | The good has its id below its name, and its category with the same word |
| `world-*`, `squad-*` | Seven and ten tabs in two rows. Half of the window is empty on `squad-black-box`, `squad-billets` and `world-intel` |
| `chart-sky` | The title names the kind of the reckoning and its rate. The table of the sky stands above the passages |
| `cockpit-seat` | With no picture, the left third is empty and the map stands in the middle |
| `cockpit-seat`, `cockpit-picture` | A contact has the bearing three times: in degrees, as a side and as the hour of a clock |
| `cockpit-picture` | The strip of the own state lies over the compass that the picture draws, and the compass above says the same |
| `replay-match` | The map takes half of the width, and the rest beside it is empty |
| `space-bridge`, `space-docking` | Sixteen rows of buttons and marks come before the picture. The state of the ship is read from about forty marks |
| `space-bridge` | The names of two ships that are near lie over each other in the picture, which the shared drawing code makes for all clients |
| `studio-*` | Four rows of bars and a column with three lines take half of the pane at 1280x800 |
| `studio-npcs`, `studio-quests`, `studio-units`, `studio-looks`, `studio-components` | The advice and the scores come before what is edited |
| `studio-stations` | A wall that is drawn on the edge of a room runs through the name of the room |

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

## Unity

At 1920x1080 and 1280x720 the pictures have the same layout, since the letters stand at the scale of the computer (150
percent on the one that took them). At 100 percent there is more room around the same windows.

**The whole client**
- A window hides what it would cover in half: the chat, the quest card, the small map, the bar at the bottom. The chat
  comes back above the window while the player writes in it. What the game answers to a button stands in a strip of four
  lines below a window that has no log of its own. Shall a window leave room for the chat instead? (`trade-exchange`,
  `mail-inbox`, `sheet-ship`, `directory-operations`, `main-key-help`)
- Titles name all that a window has ("SOCIAL, MAIL, CHANNELS, SQUAD & CAPTAIN'S LOG [O]"), and not where the player is in
  it. (`squad-party`, `world-factions`, `mind-market`, `directory-decks`)
- Buttons are capitals in one place and not in the next. Colors have no fixed meaning: green is "buy", "open" and "refresh".
  (`trade-history`, `trade-jobs`, `directory-operations`)
- The name of a room in the code stands in the line above the bar: "Room: room.c07_exchange". (`main-log`)
- A command that the client sends by itself stands in the log as if the player had typed it. (`main-log`)
- "MMORPG", "HUD" and "RHAI" are words for us, not for players. (`main-key-help`, `options-camera`, `mind-workshop`)

**On the station and aboard**
- The station is very dark with the bought models: the people behind the counter are black shapes, and the ceiling is one
  black plane. Light for the rooms and for the faces is a task of its own. (`main-3d-station`, `main-log`, `main-simulator`)
- The marks of the quest and of the door are plain bright shapes in that dark. (`main-3d-station`)
- The scene, the quest offer and the news line say the same thing one under the other. (`main-log`, `main-toasts`)
- The key E has a tall box with two lines over the bar. (`main-bridge`, `main-simulator`)

**The port window**
- Four gauges, the tabs and two or three rows of buttons stand above the first row of data, which has less than half of the
  window. (`trade-works`, `trade-atlas`, `trade-bench`, `trade-posture`, `trade-captives`)
- Two lists scroll one above the other, each 100 to 150 high. (`trade-bay`, `trade-refit`, `trade-works-quote`, `trade-mind-berth`)
- One act for each row, and rows that say half a sentence each. (`trade-jobs-crew`, `trade-bay`, `trade-jobs-passengers`)
- The debts, the asks, the bids, the treasury, the assets and the lots of a player are behind the tab "24W HISTORY".
  (`trade-debts`, `trade-listings`, `coop-treasury`, `coop-assets`)
- A refusal stands five times on one tab. (`trade-listings-refused`)
- The sailing tab has 17 buttons before the plan. (`sailing-plan`, `sailing-draft`, `sailing-stopped`)
- The gauges show the ship of the player, and the plan can be that of another ship. (`sailing-plan`, `coop-charter`)
- The words of the server have two lines at the foot of the history and the works, and the lists above gave up that room.
  (`trade-listings`, `trade-works`, `trade-atlas`)

**Fights, space and digs**
- At 150 percent there is no room for the card of the target: its cover, the scan of its sections, the best gun and the
  warning of an old plot are on no other card. At 125 percent it takes its room from the contacts. (`cockpit-seat`)
- At 150 percent the cards leave a gap of 300 in the middle, and the line of the match has three rows of small letters
  there. (`cockpit-seat`, `replay-match`)
- 20 orders to drive, 5 for the helm and 6 for the squad are on the screen all the time. (`cockpit-seat`)
- 22 maneuvers, 9 buttons for the lock and 3 rows of figures have letters of 8. (`space-bridge`)
- The upper half of the bar at the helm is empty when there is no rock to mine. (`space-bridge`, `space-docking`)
- The line under the cross of the helm can begin behind the list at the left. (`space-bridge`)
- The gates of the collar fill the whole view at two meters. (`space-docking`)

**Other windows**
- The console of the simulator is as high as the screen allows and has two large gaps. Its letters are the smallest of all
  windows at 1280x720. (`simulator-lobby`, `simulator-matches`)
- Windows with a few lines of text and an empty field below: `sheet-space-fit`, `sheet-ground`, `unit-sections`,
  `detail-note`, `person-vendor`, `main-ask-confirm`, `quests-offer`.
- The map of the ground says what its two colors mean with signs in a text line. (`quarry-ground`, `quarry-claims`)
- The chart starts with the words "kepler; moving (1000‰)". (`chart-sky`)
- The figure in the sheet is small beside its table of colors. (`avatar-hair`, `sheet-pilot`)
- "Funding: exact, contract #0" and the figures of the relay are the server's own record. (`squad-quarters`, `squad-relay`)

**The studio**
- Its letters are small: about 12 at 1920x1080 and 8 at 1280x720. At 1280x720 these are hard to read: the tiles of
  `studio-npcs`, the figures of `studio-components`, the letters in the cells of `studio-looks`, and the line of advice of
  `studio-stations`, which has twelve figures on one line, so that its end is cut.
- Fields have no frame, so they look like text. (`studio-stations`, `studio-workspace`)
- The tiles of rooms, quests and ports are black on black. (`studio-corridor`, `studio-quests`, `studio-npcs`)
