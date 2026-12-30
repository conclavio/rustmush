# The Unity HUD: design work still to do

**2026-12-29, after the first round of 13 boards.** This folder is a brief for the next design session. This page says what to
draw, in which order, and which questions need an answer. The six files beside it hold the facts for each board: what it must
show with real sample values, its buttons, its states and its limits.

**How to use it.** Give the design session this page, the handoff note of the first round, and the one file that the batch
names. A batch is one session's work.

## Rules for every board

The first round's handoff note still holds for tokens, type and components. These points are new or changed:

1. **The canvas is never smaller than 1600 by 900.** That is also the smallest window. Draw at 1600 by 900 and say which
   column grows on a wider one. No compact version is needed.
2. **Only draw what the facts file lists.** If a board needs a value or a button that is not there, mark it "proposed".
3. **Money and endings take a second press on the same button.** At rest it shows the name and the price, then "Confirm" with
   the total. It falls back after 8 seconds, or when the price changes. A confirm panel with a Cancel button may stay open.
   Selling one lot is one press everywhere. "Sell all lots" takes two.
4. **No run is marked best.** Show time, fuel, profit and risk, and let the captain choose. A form may open with an hour
   filled in, but it never ranks. Never hide a long flight.
5. **A button that is off says why, in the server's words, without a hover.** The client has no hover text today.
6. **Color never stands alone.** Amber is the quest and the next step only. The red and blue teams need a mark of their own,
   since red already means hostile.
7. **Show a key cap only where the key does that on that screen.** At the helm J and O steer the ship. In the arena G, L, M and
   N are taken. While docking, no window key works.
8. **American spelling.** Real names are long: try `Margit Søndergaard-Achebe` and `Tycho Mutual Assurance & Salvage`.
9. **Real time first**, time of the game in brackets. One day of the game is one real hour.
10. **Draw the crowded case**, not only the tidy one: the fullest list, the longest name, three things wrong at once.

## Corrections to the 13 boards

Small, and best done in the same session as the batch that touches the board.

| Board | Change |
|---|---|
| All | One status dot for the connection, also while a terminal is open. Room exits are names to click, without key caps. The deck map has the real shape of the deck, with doors, not an even grid |
| All | Add what the boards use and the token table lacks: the colors `#5B6B80`, `#B4C2D3` and `#7D8FA6`, and the panel widths 320, 380 and 520 |
| Main | One way to name a deck: "Public Deck", not "Deck 2, Floor 1". The welcome card and the tracker both offer the same quest: show one |
| Input row | A fourth mode, Command, which is the default. Otherwise `look` would be spoken aloud |
| Journal | The charter shows a deadline and what cash is missing, not "0 of 2". A trade run is a filed sailing plan |
| Quest | No Record button. The instructions of the next step stand under it. The lease row also shows its 5,000 cr deposit |
| Exchange | Tables by shop. Units by row, since ammunition comes in rounds and boxes. The card that picks one run becomes a link to the runs list |
| Works | Fuel and provisions are no conditions of a refit |
| Sailing | "Orders on arrival" is wrong: orders before a departure run at this port. Throttle is no general control |
| Helm | No "Hold station" and no heading tape on a voyage. The bar has room for a coast. Key caps W and S stand on the throttle only while she is flown by hand |
| Solar | Two loads, hers now and a full hold. Never the empty ship. Landing sites are rows to pick |
| Rig | Build from the copy in `project/`. No Prospect / Tactical switch, and no Stop beside Drive |
| Combat | Guns on 1 to 3, throttle on W and S, no Prospect / Tactical switch, and no caps on Tab for it |
| Simulator | Aboard a ship: no AI class, no minds, and only the sizes that her bay allows |
| Dossier | "Reset" means two things: undo my edits, and remove my saved look. Give each its own control. The license runs 7 real days (168 game days), and Extend takes a second press |
| Dossier, Combat, Simulator | Amber on "Unsaved", "Simulator pod", "1 rig" and the suggested drill. None of them is a quest |

## The boards to draw

**Batches 1 and 2 are drawn** (2026-12-29). [12](../12-unity-hud-second-round.md) says what the build changes in them. Next, in this order:

1. **Three additions to batch 2**, each one more state of a board that exists: the filed plan with a draft under it and the forms Sell, Wait for
   rigs and Depart; the open list "To", a landing site and the card under way on Sailing; the crowded chart with one card for
   ports and sites. The details are in §3 and §4 of that page.
2. **Batches 3, 4 and 5.** Works, Helm, Rig, Combat, Simulator and Dossier have the new frame but still show what the table above
   corrects.

The batches are in the order in which the build needs them.

### Batch 1: the frame and the small windows

Facts: [01-frame-and-small-windows.md](01-frame-and-small-windows.md)

| # | Board | Why it is needed |
|---|---|---|
| 1 | Kit of states: loading, empty, refused, out of date, off with a reason, armed, sent | Every other board uses it. The first round has none of these |
| 2 | Frame additions: Esc menu, connection, offers, target frame, talk prompt with E and F, log tools | Things in today's HUD that have no place on the boards |
| 3 | Detail window | One panel serves talks, plaques, server questions and small desks |
| 4 | Quest offer of a person | Every step of the tour goes through it |

### Batch 2: choosing a trip

Facts: [02-trade-and-sailing.md](02-trade-and-sailing.md)

| # | Board | Why it is needed |
|---|---|---|
| 5 | Captain's tools: the runs list, the row of days, "Tonight" | Doc 54 left their look to the design session. They change Sailing, Exchange and Solar |
| 6 | Sailing: arrival, route, leaving; draft, filed plan, held, under way, stopped | The choice of arrival is missing, and so is every state after filing |
| 7 | Exchange: armed, sent, selling, shops, notices; the Spreads tab | Only a quiet buying list is drawn |
| 8 | Solar chart: two loads, trade, top-up, landing sites, belts | Its figures were for an empty ship |

### Batch 3: the desks

Facts: [03-desks.md](03-desks.md)

| # | Board | Why it is needed |
|---|---|---|
| 9 | Works: one pattern for a section, and the ship bay | 17 of 18 sections are only names in the sidebar. The mind sections move to board 28 |
| 10 | Money desk and Market desk | Debts, treasury, loans, own offers and lots are hidden behind "24W HISTORY" today |
| 11 | Jobs and crew | Not drawn |
| 12 | Dossier: own description, condition, the other tabs | The text that others read has no place |
| 13 | Cargo window | Not drawn |
| 34 | Core shop | Not drawn. It fits the pattern of board 9 |
| 35 | Captives, posture and declared operations | Three small sections that need a home |

### Batch 4: the ground and the simulator

Facts: [04-surface-and-combat.md](04-surface-and-combat.md)

| # | Board | Why it is needed |
|---|---|---|
| 14 | Rig at the trial site | The tour mines there, and the board shows grades that the site does not have |
| 15 | Rig states: bay, several rigs, plan, tow, trouble | Only a normal drilling run is drawn |
| 16 | Combat: startup, alerts, target card, squad, end of match, replay | Without startup nothing else works |
| 17 | Simulator center, and the tabs Drills, Leaderboard, History, Debrief | Only the setup aboard a ship is drawn |

### Batch 5: the helm

Facts: [05-helm.md](05-helm.md)

| # | Board | Why it is needed |
|---|---|---|
| 18 | On the pad and at a berth | Every new player passes the pad |
| 19 | Voyage panel: coast, arrival, held, wreck | Long flights coast, and the board has no coast |
| 20 | Customs picket | Any trader can meet one |
| 21 | Encounter in space | About sixty controls today |
| 22 | Docking by hand | |
| 23 | Belt mining | |
| 24 | Free flight and towing | The rarest |

### Batch 6: the other windows

Facts: [06-other-windows.md](06-other-windows.md). These get the new colors first and can wait for their layout.

| # | Board |
|---|---|
| 25 | Mail, people and channels |
| 26 | Squad and party |
| 27 | World affairs, scenes, factions |
| 28 | Minds |
| 29 | Options and key help |
| 30 | Sign-in and character choice |
| 31 | Nav directory |
| 32 | Ground survey chart |
| 33 | Vehicle bay |

The Content Studio is for staff. It takes the new look and no new layout.

## Questions

The owner answered Q1 to Q10 on 2026-12-29: each as recommended, but for Q7. The design session takes D1 to D11 as recommended.

### Answered by the owner

| # | Question | Answer |
|---|---|---|
| Q1 | Where does the runs list live? | First page of the Sailing tab, with a link from the Exchange |
| Q2 | Is "Tonight" a page of its own? | No: "a night" in the runs list leads into it, so there is one path |
| Q3 | "Queue Top Loop", "Best Offer", "Best Return", "Plan Best" and the like pick for the player. Do they all go? | Yes. A sort that the player picks may stay |
| Q4 | Does "Go deeper" at the trial site ask twice? | No. The risk stands on the button, and it costs no money |
| Q5 | Does staking a rock in a belt ask twice? | Yes, as on the ground |
| Q6 | Is the machine powered up by itself when the pilot sits down? | No. Staying cold hides it from thermal sights, so it is a choice. Startup is the one bright button |
| Q7 | Guns on 1 to 3 and throttle on W and S: also at the helm of a ship? | **Ruled otherwise:** W and S step the throttle up and down while she is flown by hand, and do nothing while the autopilot flies her. The throttle holds until it is changed, and never goes into the fuel for the way home by itself. The guns keep Space, T and F, and 1 to 9 stay the action bar |
| Q8 | May a question from the game take the panel away from what is open? | No. It waits as a card with the time left |
| Q9 | Does the match-over card open by itself? | Yes for its pilots, at the side |
| Q10 | Quit and Change character are new. Is "Change character" wanted now? | Yes, back to the character list. It needs client work |

### For the design session

| # | Question | Recommendation |
|---|---|---|
| D1 | Where does the full sentence of an armed button stand? | Directly under the button |
| D2 | Row of days: real days or game days? | Real days with the weekday |
| D3 | Which clock leads on a long haul? | Time left, large, with the hour of arrival in the player's own time beside it |
| D4 | Pad panel and voyage panel: one or two? | One panel with states |
| D5 | Ports and landing sites: one list or two? | One list with two groups. Belts in a tab of their own |
| D6 | Money, Jobs and Minds: tabs or a sidebar? | The sidebar pattern of Works |
| D7 | Where do open works orders stand? | One strip above the catalog in all sections |
| D8 | Tow, load, pick up and scrap: where? | A card "On the ground here", only when something is in reach |
| D9 | How visible is Decouple on a quiet voyage? | Behind "Ops", with both warnings |
| D10 | Squad and Social: one window or two? | Two |
| D11 | Where do claims live? | In the Ground survey chart, with links from the rig and from World affairs |

### Data that must come first

These boards need a small server change. Draw them as if the value is there, and mark it.

| Board | What is missing |
|---|---|
| 5 | The whole runs list, any pair of ports, and the time for each day (doc 54, unit DP.3) |
| 8 | Under way, the chart from the port ahead |
| 15 | Whether a rig has something in tow |
| 17 | In the center: mode, AI class, minds and who leads |
| 20 | Which cargo customs would object to |
