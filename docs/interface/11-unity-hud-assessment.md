# 11 — The Unity HUD redesign: assessment

**2026-12-29.** The Claude Design export in `docs/interface/mockups/unity-hud/` (13 boards and a `HANDOFF.md`) read
against the tree at `2198fab05`. It says what the boards need, what they get wrong, what they leave out, and an order of
work. It is an assessment and not yet a plan.

**The owner ruled the same day:** the smallest window is 1600 by 900, with no compact layout, and every other
recommendation of §9 stands. The boards still to be drawn are in [the brief](unity-hud-brief/).

**How it was checked.** All 13 boards were rendered and looked at. Six readers compared them with the client and the
server's feeds, and two more tried to refute the claims that matter most. Nothing was run in Unity, so frame cost, text
fit and the look of the colors are unproven. Counts of code come from scripts and are close, not exact.

**Sizes** are changed lines with tests: **S** under 150, **M** to 600, **L** to 2,000, **XL** more.

## 1. Verdict

The boards can be built, and nearly all of their data already reaches the client. No server change is needed to start.
Three things make it a large job all the same:

1. **The boards do not fit the client's own default scale.** This must be settled first (§3).
2. **They draw 13 of the 135 Unity screens** in [`screens.json`](screens.json). The other 122 need at least the new look,
   and some need a design (§5).
3. **Colors, sizes and positions are written into the code of each window.** A theme change alters the shape of
   everything, but not its colors or its layout.

The whole is several XL. The first visible gain, windows docked beside a chat and map that stay in sight, is only M.

## 2. The two copies

Twelve of the thirteen boards are the same but for their script tags. **`Rig.dc.html` differs**, and the copy in
`project/` is the right one. It agrees with `HANDOFF.md` and with the server's help for `+tv`:

| Control | `project/` (use this) | Top level (wrong) |
|---|---|---|
| Slot 5 | Unload | Load. That order lifts a towed casualty |
| Slot 7 | Recover, to the bay | Recover, end trip. A recover ends nothing |
| Run card | Posture: return | When full: return. Posture is what a rig does with nobody at its controls |
| Drive strip | no such button | Return to bay, which is Recover again |

**Before the folder is committed:** put the `project/` copy of the Rig in place of the other, keep one set of boards, and
replace the generic `README.md`. In the main checkout the September bundle (`mockups/README.md` and `mockups/project/`)
is deleted and not committed. [01](01-assessment.md), [02](02-implementation-plan.md) and the [README](README.md) still
refer to it.

## 3. The scale

A board is 1600 by 900 canvas units. The client divides 1920 by 1080 by its UI scale, and takes that scale from Windows on
the first start (`TacSimDisplayOptions.cs:189-217`). The size of the monitor does not matter, only the scale:

| UI scale | Canvas at 16:9 | A board |
|---|---|---|
| 100% | 1920 x 1080 | fits, with room to spare and small letters |
| 120% (not a preset) | 1600 x 900 | fits exactly |
| 125% | 1536 x 864 | nearly: works with flexible columns |
| 135% | 1422 x 800 | does not fit |
| 150%, the highest automatic value | 1280 x 720 | does not fit. A terminal has 796 of its 1116 units |

**Ruled:** 100% means 1600 by 900, the client stops copying the Windows percentage, and the saved value is reset once. The
window is never smaller than 1600 by 900. The UI scale goes up only as far as the window still holds a whole board, so up
to 120% at 1920 by 1080, 160% at 2560 by 1440 and 200% at 3840 by 2160. There is no compact layout. The handoff's rule
"multiply by 1.2 at 100%" must not be built: it would cancel the player's own setting.

The picture tool takes 1920x1080 and 1280x720 at the scale of the computer. It must be able to pin the scale before it
can show a board at its drawn size.

## 4. What must be built

### 4.1 Foundation

| Part | Today | Work |
|---|---|---|
| Flat panels, buttons, inputs | About 90 calls go through `TacSimUiTheme`, so the shape changes in one file. The hairline must be a graphic of its own, since one tinted sprite has one color. The bought sprite pack overrides everything and has to go | M |
| Palette | About 3,500 colors are literals in the UI files, and about 1,100 more stand in rich text. Map the common ones to roles in the theme now, and clear each file in the cut that redesigns it | M, then a part of each cut |
| See-through colors | The project blends in linear light and the boards in sRGB. By calculation the hairlines come out about twice as bright as drawn. Use ready-mixed colors | S |
| Fonts | IBM Plex is under the Open Font License and can be committed, in a folder such as `Assets/_TacSim/Fonts/Resources`. `Assets/_TacSim/Resources` is ignored by git | M |
| Letter spacing | The handoff says legacy `Text` cannot do it. A small subclass can. Moving the HUD to TextMeshPro would be XL and is not needed | in fonts |
| Parts | Key cap, tabs, segments, table, gauge, action slot, badge, callout, terminal shell | L |

New parts need new files: `TacSimHudController.cs` and `TacSimMissionOverlays.cs` have about 400 and 340 lines left under
the long-files gate.

### 4.2 The shared frame

| Part | What it takes | Size |
|---|---|---|
| Windows beside the left column | Change where `TacSimWindowRoom` puts them. The two charts and the Minds window need their own change | M |
| Left column, header, status strip | About 350 lines of fixed offsets. The fight cards lean on them | L |
| Nav bar and an Esc menu | **There is no menu today.** It must hold Options, Minds, Bug, World and scenes, Ground chart and Quit | M |
| Log with the right tabs and speakers | The server types its lines; Unity flattens them and guesses the tab from words. The client can fix this alone | M |
| Log as rows | Must stay as cheap as the block log just built. Aligned tables in the log would need the server and three clients: leave them out | L |
| Say, Pose, Page | Add **Command** and make it the default, or `look` would be spoken aloud | M |
| Deck map | The pack has rooms, doors and floors. Draw it from them: the even 3 by 3 grid suits only Ceres and hides walls | L |
| Action bar, talk prompt, welcome card | The acts stay, the look changes | M |

### 4.3 The screens

| Board | Main work | Size |
|---|---|---|
| Main, Journal, Quest | Three blocks of rich text become real rows. The offer window of an NPC needs the same parts | tracker L, journal L, offer M |
| Co-op desk | All data is there. Belongs with the Journal's side panel, not with the terminals | M |
| Exchange | Tables by shop: goods for sale carry a shop and no category | shell L, tables L, spreads M |
| Works | Only one of 18 sections is drawn | yard M, the others L |
| Sailing | Tables from `sky.chart`, card from `port.passage`, plan and draft | L and L |
| Solar | The chart exists; the right side is new | M and L |
| Dossier | Two tabs. The sentence about an unsaved look needs a copy of the server's wording in C# | L |
| Simulator setup | Data is in the feed, contrary to the handoff | L |
| Helm | The quiet voyage is good and its data exists. Every other helm state is undrawn | L, and L to restyle the rest |
| Rig | See §5 for the trial site | L, with shared parts L |
| Combat | Replaces about 2,900 lines | L to XL |

### 4.4 Tests

The Unity suite has about 2,280 tests, and about 540 of them name labels, panels or markup. At least 31 steps of the
picture tool press visible labels such as `[C] SHEET`. Give the nav buttons stable names before their words change.

## 5. What the boards leave out

This is the main risk: a cut that follows a board to the letter loses working features.

**Must have a place before the screen is built:**

| Screen | Missing |
|---|---|
| Sailing | **The choice of arrival** (soonest, later and cheaper, coasting), the choice of route, and the filed plan and its draft |
| Exchange, Quest | **The second press for spending** (ruling Q-53-7). Buy license, Lease rig and Buy are drawn with one press. The lease also takes a deposit of 5,000 cr, which its row does not show |
| Quest | The instructions of a step, which hold the commands and the warnings |
| Rig | **The trial site at Ahuna Flank**, where the tour mines on dev1: echoes and single cores, no grades. Also several rigs, launch, dump, towing |
| Combat | Startup, without which a cold unit cannot act. Squad orders, the jammer, hold fire, the target card |
| Helm | Fights, customs pickets, belt mining, free flight, docking by hand, arrival, the pad |
| Solar | Belts, cargo payout per destination, top-up, Ground chart |
| Dossier | The player's own description and the condition block |
| Frame | Offer buttons from the server, unread mail, log search, `F` to talk to the person behind a desk |

**States that no board shows:** loading, refused, connection lost, no ship, captive or stranded, replay, spectating.

**Whole windows without a board:** sign-in, mail and social, squad, world affairs, cargo, minds, options, studio, the money
and jobs desks, ground survey. The most useful one to design is the generic detail window, which serves four screens.

**The captain's tools.** [Doc 54, §6](../design/54-ports-distance-and-prices.md#6-the-captains-tools) holds the runs list,
"Arrive at", the row of days and "Tonight" for the owner's design session. No board has them, and they change Sailing,
Exchange and Solar. The Exchange card "Run from today's bulletin" picks one run, while doc 54 says that the list informs and
marks no row as best.

## 6. What is wrong as drawn

| Board | Drawn | In fact |
|---|---|---|
| Helm | Hold station | No such order. `+helm/station` gives out bridge seats |
| Helm | Heading tape at 279° | On a passage that number is the bearing of Ceres, not a course. The client could work a course out from the chart; until then show no tape |
| Helm | J Journal, O Social | Both keys steer the ship there |
| Solar | Table for an empty Dray | [08](08-panel-feeds.md) says to show the empty figures nowhere as a trip. Use her load now, and a full hold |
| Solar, under way | "Figures for your next departure" | They are for the lane's first station, not for the port ahead |
| Solar | Tank 26 t short | The server's own figure is `tank_short_t`. It differs for landing sites |
| Exchange | Ammunition in tonnes | It is counted in rounds and boxes |
| Quest | Record, on step 4 | Steps are recorded in order, and the client does it by itself |
| Quest | Costs read from the text of a step | The clients may not read prose. The figures are in the feeds |
| Journal | Charter "0 of 2", run "0 of 4" | The seven days start again at each departure, and the buyout is paid at once. A stored run exists only as a sailing plan |
| Rig, Combat | Prospect / Tactical switch on Tab | Not a real switch: bipeds are only in the simulator, and Tab is taken on both screens |
| Rig | X Stop, and Drive while drilling | Nothing stops a rover on its way. While it drills, the server refuses Drive |
| Combat | Guns on 1 to 3 | 1 to 4 are the throttle |
| Simulator | AI class and minds in a ship's bay | Refused or dead aboard. They work in the simulator center |
| Simulator | 4 v 4 needs a larger bay, and so does 6 v 6 | 4 v 4 fits a hull with four pods. 6 v 6 is only in the center |
| All | Exits as keys N, E, S, D | Those keys open Nav, use and walk. Make them names to click |
| Dossier | licence, colour | American spelling. The gate does not read C#, so CI will not catch it |

**The faults that the handoff reports in today's client** (its section 8) are real, with two limits. A refused shot now
comes only from the numbered gun buttons, and 4 v 4 and 6 v 6 are already grayed out.

## 7. Server work

None of it blocks the start.

| Item | Why | Size |
|---|---|---|
| `sky.chart` from the port ahead while under way | The Solar board promises it | M |
| `site.map`: number of readings by ore family | The feed has one family and at most 12 rows | S to M |
| When a charter lapses, after the first departure | For the charter entry in the Journal | S to M |
| Cost and deposit for each quest step | Can be joined on the client; one field serves three clients better | M |
| The real course of a ship on a passage | Same: possible on the client, cleaner on the server | S to M |
| A topic on system lines (Quest, Clearance, Rig) | For the colored first words in the log | M, optional |

## 8. Order of work

**[12](12-unity-hud-second-round.md#6-order-of-work) has the newer order**, after the second round of boards.

The handoff's order has no cut for the helm, the action bar or the welcome card, and puts Co-op with the terminals.
Proposed instead:

| Cut | What | Size | Waits for |
|---|---|---|---|
| 0, written | Faults that need no design: the tour's step count in three clients, Mine names the ore of the quest, no doubled hits in the log, gun buttons off while cycling, dead and idle lobby buttons hidden, the lobby reads the bay's own default unit | S to M | nothing |
| 1 | Scale and smallest window, pictures at 1600x900, a baseline run | S | nothing |
| 2 | Palette, flat look, fonts | M + M | nothing |
| 3 | Typed log lines, nav bar and Esc menu, windows docked beside the column | M + M + M | 1 |
| 4 | Parts, then the left column, log rows and deck map | L + XL | 2, 3 |
| 5 | Side panel: tracker, Journal, NPC offer, Co-op, detail window | XL | 4 |
| 6 | Terminal shell and Exchange | L + L | 5; its side card waits for board 5 |
| 7 | Works, Dossier, simulator setup, Solar | XL | 6 |
| 8 | Sailing | L + L | boards 5 and 6 |
| 9 | Quiet helm, with its other panels restyled | L + L | 4 |
| 10 | Rig, then Combat | XL | boards 14 to 16 |

`scripts/redeploy.sh` builds this client with each deploy, so each cut must be fit to ship. Old and new windows can live
side by side; two frames cannot. Put the log, the live figures and the body of a terminal on canvases of their own, since
the whole HUD shares one today.

## 9. Rulings of the owner, 2026-12-29

1. 100% UI scale is the 1600 by 900 board, and that is also the smallest window. No compact layout.
2. IBM Plex is committed, the text stays on legacy `Text`, and the bought sprites for panels and buttons go. The bought
   icons of goods stay.
3. The captain's tools of doc 54 are designed before Sailing and the Exchange's side card.
4. The rig gets a board of its own for the trial site.
5. In ground combat the guns are on 1 to 3 and the throttle on W and S. At the helm of a ship W and S are the throttle while
   she is flown by hand, and do nothing while the autopilot flies her. Built on 2026-12-29 in all three clients.
   In free flight the throttle now holds until it is changed, and ends before it goes into the return reserve.
6. The client puts charters and filed plans into the Journal. The server does not send a list of its own.
7. No Prospect / Tactical switch: the screen follows where the player sits.
8. AI class and minds only in the simulator center; aboard, only the sizes that the bay allows.
9. The chart shows two loads, hers now and a full hold.
10. Buying keeps its second press, on the button itself.
11. A small Bug button stays in sight during the playtest.
12. Windows without a board take the new look in cut 2 and keep their layout.
