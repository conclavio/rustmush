# rustmush interface documents

The client-facing surfaces: the SSH line mode (`mush-ansi`), the SSH TUI
(`mush-net-ssh/src/tui`), the web client (`web/`), the Unity 3D client
(`unity/`), and Discord (`mush-net-discord`). This folder holds the design handoff,
the plans that act on it, and a page on the Unity client. Programme letter: **I**
(interface); cuts are I1, I2, …; decisions are D-I-n.

| Doc | What it is |
|---|---|
| [mockups/](mockups/) | The Claude Design handoff bundle (2026-09-04): `Current State`, `Redesign` (turn 1, two web directions plus the shared TUI and line mode), `Ruleset TUI` (turn 2, five HUD screens). Open the `.dc.html` files with `support.js` beside them. |
| [01-assessment.md](01-assessment.md) | The bundle read against the tree: what already exists, what the mockups assume, effort by item, suggestions. |
| [02-implementation-plan.md](02-implementation-plan.md) | The I programme plan: eight cuts of groundwork and vertical slices through WoD and Shadowrun, with the TacSim HUD gated on E7. |
| [03-discord-owner-questions.md](03-discord-owner-questions.md) | Discord as the fourth interface (Draft 0.3, owner survey — every question answered, the library spike done: twilight): a follow is a real connection of the character's session; the verified link, the lossy DM policy, the comsys relay, staff paging, the on-call seams (§7a). |
| [04-discord-implementation-plan.md](04-discord-implementation-plan.md) | The D programme plan (Draft 0.7, D1–D6 built): six cuts D1–D6 — identity and the privilege/audit ledger, the follow connection, interaction, the relay, the staff channel and on-call seams, consent — sixteen decisions D-D-1..16, constants, eight open questions with defaults. |
| [05-look-back.md](05-look-back.md) | I1–I13 look-back (Draft 0.1, grounded at `673db4c`): 576 claims audited, 29 confirmed gaps ranked with their smallest fix and test, the three debt lenses merged (LB-1..37), what I did not build, the E7/K hand-offs restated with owners, the single fold list (§7). |
| [06-ui-discord-review-fixes.md](06-ui-discord-review-fixes.md) | The seven findings of the 2026-09-07 UI and Discord review: the plan for each, what was built and how it was checked. |
| [07-unity-client.md](07-unity-client.md) | The Unity 3D client as it stands (2026-12-21): how it connects, its windows and desks, its talks, questions and quests, its trade terminal, its Content Studio, how it is built and tested, and what is not checked. |
| [08-panel-feeds.md](08-panel-feeds.md) | The rules for a client author that the six port feeds of the panels share (`port.industry`, `port.finance`, `port.fleet`, `port.operations`, `port.network`, `port.jobs`), and `party` and `campaign` with them: the sample frame of each, how a row, a list, a time and an amount are written, and how a frame says that a record could not be read or that rows were cut. |
| [09-screens.md](09-screens.md) | Pictures of every screen of the clients, side by side, from their recorded servers: how to take them, how to compare two runs, and how to add a screen. [screens.json](screens.json) is the list. |
| [10-looks-for-the-design-round.md](10-looks-for-the-design-round.md) | What those pictures show that is a choice for the design round and not a fault, by the id of the screen. |
| [11-unity-hud-assessment.md](11-unity-hud-assessment.md) | The Unity HUD redesign of 2026-12-29 (13 boards) read against the tree: what must be built, what the boards leave out or have wrong, server work, an order of cuts and the questions for the owner. |
| [12-unity-hud-second-round.md](12-unity-hud-second-round.md) | The second round of boards (frame, small windows, choosing a trip): what the build changes in them, three parts that need a drawing first, server work, the newer order of cuts, and cuts 5 and 6 as they are built, with what holds for the next boards. |
| [unity-hud-brief/](unity-hud-brief/) | What the next design sessions have to draw: the rules, corrections to the first boards, 35 more boards in six batches with checked facts for each, and the open questions. |

The design docs these build on live in [`../design/`](../design/): 02
(connectivity: SSH, session, web, protocol), 10 and 10b (TacSim foundations
and the E7 plan), 08f (E6, scenes and Shadowrun economy).
