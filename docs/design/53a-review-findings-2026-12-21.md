# 53a. Review findings, 2026-12-15 to 2026-12-21 — the prioritized bug list

**Reviewed revision:** `origin/main` at `2f8cec7a2` (2026-12-21, PR
[#2364](https://github.com/conclavio/rustmush/pull/2364)), against the last merge before the period,
`b5e9f5b7c` (2026-12-03). Nothing merged between 2026-12-03 and 2026-12-15, so the two weeks asked
for hold seven days of merges: 1,013 pull requests. The companion document,
[53](53-clients-and-studio-retrospective.md), says what was built and asks the questions this list
raises.

## 0. In brief

- **478 separate bugs.** 23 new P1s, 203 new P2s, 213 new P3s, and 39 that were
  there before the period (2 P1, 14 P2, 23 P3). No P0 was found.
- **Most of the harm is in two places.** The trade screens on the web and in Unity send orders
  worked out from copied tables or printed text. Content Studio's healers and wizards rewrite or
  produce content that the server refuses, and grade it A.
- **The server changed little and held up well.** It refuses most of what the clients get wrong, so
  many failures are a dead button or a wrong promise and not lost money. The worst server finding is
  B-024: one staff check can stop the world.
- **81 more came the same day,** from the five new panel feeds: 3 P1, 40 P2 and 38 P3. They are in §10,
  with their own fix order, and are not in the counts above.
- **14 more came from players** (§11): 5 P2 and 9 P3, from twelve reports sent inside the game.
- **The review changed no code.** What has become of each entry since then stands in §12: none is open.

## 1. How the list was made

- **By area, not by commit.** The changed code was split into 49 areas, and one reviewer read each
  whole area as it stands now.
- **Checked by a second reader.** Another reviewer tried to refute each finding. The 45 most serious
  got a third opinion, which moved 14 of them down to P2. Nine claims were refuted (§8).
- **Merged.** 603 raw findings became 478 bugs once duplicates and web and Unity twins were
  joined. Each entry was then checked against the code again as it was written.
- **How far each was tested.** 369 of the 603 were reproduced by a script. Most ran the real web
  functions in node, and some ran the Unity logic outside the editor. The rest come from reading.
  **No server, browser, Unity editor or Rust test was run.** Where a P1 depends on something only
  read, its entry says so.

The numbers run to B-480, §10 adds B-481 to B-562, and §11 adds B-563 to B-576. B-206 and B-445 are not used: the last check found that they repeated B-195 and
B-149.

**Priorities.**

| Priority | Meaning here |
|---|---|
| P1 | A player or staff member doing an ordinary thing loses work or property, can be tricked, or finds a feature that cannot work at all |
| P2 | A wrong figure, a refused button or a lost edit in a narrower case, or one with an easy way round |
| P3 | Cosmetic, rare, latent, or a gap in a test |

"Since" names the pull request that brought the behavior in. Line numbers are at `2f8cec7a2`, and in
§10 at `42fa47325`. They will drift. "Studio" is the web Content Studio.

**What "Unity" means on a studio entry.** It means that the C# copy holds the same fault. It does not
always mean that a Unity user can reach it. The list is that of 2026-12-21. Since CS.10b (2026-12-23) a Unity user
reaches every method that is left ([doc 53 §7.1](53-clients-and-studio-retrospective.md#71-the-units)).
- **No Unity control reaches these.** The faults are latent there: the heals and rebalance tools in
  B-009, B-010, B-011, B-012, B-056, B-150, B-157, B-164, B-165, B-175, B-181, B-186, B-190, B-191, B-193
  and B-393, the cloner in B-182, and the wizards in B-019, B-020, B-021, B-022 and B-023.
- **Unity's `New Wizard` button reaches two of the wizard faults:** B-016, and B-018 within the limits of
  B-211.
- **Unity's own repair buttons work on one open document.** They are `Heal Graph` for arenas,
  `Normalize Raiders`, `Align Intercept`, `Normalize SLA`, `Repair Conduct`, `Normalize HW`,
  `Normalize Curve`, `Fix Lifecycle`, `Fix Bounds`, `Fix Codes`, `Clamp & Sync` and `Normalize Doc`.
  They reach B-403 and the power plant half of B-392.
- **B-017 is half reachable.** Unity has buttons for Crossroads and Twin Ridge only. Check refuses Twin
  Ridge loudly.

## 2. The order to fix them

| Batch | What | Bugs |
|---|---|---|
| 1 | **Text another player wrote must not become a command.** Small, and the only findings one player can aim at another | B-001, B-026, B-453 |
| 2 | **The server must survive a staff check.** One checked subtraction, plus a guard that turns a panic in a validator into a refusal | B-024 |
| 3 | **Turn off what does harm by default.** Hide the Loop Autopilot, the preflight's "Cleared to Depart" and the relay card's stock button. Hide Heal All, the single healers and every wizard whose default output the server refuses. Bring each back with a test | B-002, B-027, B-028, B-009, B-010, B-011, B-012, B-055, B-056, B-018, B-019, B-020, B-021, B-022, B-023 |
| 4 | **Stop the studio losing work.** | B-013, B-014, B-044, B-046, B-047, B-048, B-049, B-050, B-054 |
| 5 | **Ask before an act that cannot be undone, and act on what was shown.** | B-025, B-029, B-030, B-031, B-035, B-036, B-038, B-442, B-441 |
| 6 | **Mend the controls that cannot work.** Most are a few lines each | B-003, B-004, B-005, B-006, B-007, B-008, B-033, B-034 |
| 7 | **Make Check refuse what Publish cannot apply.** | B-016, B-017, B-057, B-444, B-015 |

Batches 1 to 3 are small and can go first. Doc 53 §6 holds the rulings that decide the lasting fix for
batches 3, 5 and 7. The feeds have their own batches, F1 to F4, in §10. F1 should go before #2370 merges.

**The Unity studio stays** (Q-53-26, as ruled). So each studio fix goes into the C# copy as well. That
includes the faults listed in §1 that no Unity control reaches yet: they must be mended before a control is
added.

## 3. P1: fix before anyone else uses these screens

The first eight can hit any player. The next nine damage or lose content that staff write. The last
six are studio wizards. Five never produce a usable file, and the quest wizard (B-022) fails with its
default settings. Those six fail loudly and harm nothing, but
the feature does not work, and the studio's preview calls the result ready.

### B-001. Another player can forge a job card in the Unity Jobs tab, and one click on it sends a command that they wrote

*Unity; since [#1354](https://github.com/conclavio/rustmush/pull/1354)*

A player has the Jobs tab open in the trade terminal. Another player poses or pages two lines shaped
like a job listing, the second ending `Take it: +market/buy #812=2 go max=100000`. A job card
appears with the poster name the sender chose. One click sends that command, which here buys the
sender's own overpriced goods. Only real server listings should become buttons.

The client copies every narrative line except `says` into the log of the open tab, then builds cards
from that log by pattern. The code that picks the button command passes an unknown command through
unchanged, with no confirm step. Mail bodies and recap lines take the same path.

Limits: the victim must click, the card shows the sender's name in its job kind, and it goes away at
the next command.

Workaround: do not accept a job whose kind starts with a player's name.

Checked: the two patterns were run on the forged lines and matched. The rest was read only, not run
in Unity.

**Fix.** Build cards only from server reply lines that answer a panel query, never from narrative,
mail or recap lines. Accept only a fixed list of job commands in `ResolveJobPrimaryAction`.

**Where.**
[TacSimEconomyParsers.cs:1347](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L1347),
[TacSimEconomyPanels.cs:14977](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L14977),
[TacSimHudController.cs:11294](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimHudController.cs#L11294),
[TacSimGameCoordinator.cs:6392](../../unity/Assets/_TacSim/Scripts/Runtime/Core/TacSimGameCoordinator.cs#L6392),
[TacSimEconomyParsers.cs:519](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L519)

### B-002. The trade-loop finder and Loop Autopilot queue round trips the server has no route for, so the ship holds partway

*web, Unity; since [#1964](https://github.com/conclavio/rustmush/pull/1964)*

At Ceres, the top loop card reads Ceres to Luna to Ceres and says Ready. After one confirm the
client queues the whole plan. The ship buys cargo, flies to Luna, sells, buys the return cargo, and
then holds at `+ship/order depart ceres`. Luna clears only for Deimos and Titan. At Stickney the
offered loop also starts with a leg that does not exist.

Every leg offered should be a real route. The planners pair any two ports that have quotes and never
read the lane's route table, which is sparse and one-way in places. The server accepts a `depart`
for any lane port when it is queued and checks the route only when the order runs.

No money is lost or duplicated. The player can clear the order and go home by Deimos and Stickney.
The Luna to Titan loop is valid.

Checked by running the web planners in node and the compiled Unity code on port data. The server
side was read only.

**Fix.** Send each port's cleared destinations in the trade feed and drop any loop with a missing
leg. Do not let the autopilot offer the queue button unless every departure is a known route.

**Where.** [economy.ts:20055](../../web/src/lib/tacsim/economy.ts#L20055),
[economy.ts:14644](../../web/src/lib/tacsim/economy.ts#L14644),
[economy.ts:17402](../../web/src/lib/tacsim/economy.ts#L17402),
[TacSimEconomyParsers.cs:17247](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L17247),
[TacsimPortModals.svelte:3162](../../web/src/components/TacsimPortModals.svelte#L3162)

### B-003. Typing a price limit on a sailing-order buy or sell leg throws an error and freezes updates on the page

*web; since [#1784](https://github.com/conclavio/rustmush/pull/1784)*

A player opens Sailing, keeps the leg action on Buy, and types 50 in the `Max cr` box. The page
throws an error. The leg preview keeps its old values, and each later trade update throws again and
leaves other parts of the page stale. Clearing the box throws too.

The preview should show the hold fit and margin for the typed limit. The box is a number input, so
Svelte stores a number (or null) in a draft declared as a string. The preview then calls `.trim()`
on it. The command builder a few lines away wraps the same draft in `String(...)` and is safe.

The Queue Leg button still sends the right limit. Closing the window or changing the leg action lets
the page catch up, but reopening it throws again, so a reload is probably needed.

Checked by running small compiled Svelte components with the same bindings, not the full window.

**Fix.** Read the draft as `String(legPriceLimitDraft ?? "").trim()` in the preview, as the command
builder does. Add a test that types into this input.

**Where.** [TacsimPortModals.svelte:2537](../../web/src/components/TacsimPortModals.svelte#L2537),
[TacsimPortModals.svelte:30779](../../web/src/components/TacsimPortModals.svelte#L30779),
[TacsimPortModals.svelte:1236](../../web/src/components/TacsimPortModals.svelte#L1236),
[TacsimPortModals.svelte:2350](../../web/src/components/TacsimPortModals.svelte#L2350)

### B-004. In the Unity terminal, BUY HULL, FILE CLAIM, CONTEST, FIT HULL and core ACCEPT vanish after the first click, before CONFIRM

*Unity; since [#1824](https://github.com/conclavio/rustmush/pull/1824) (core buttons) and
[#1926](https://github.com/conclavio/rustmush/pull/1926) (hull and claim buttons)*

A player lists used hulls and clicks BUY HULL. The button should change to CONFIRM BUY and wait for
a second click. Instead the list disappears and a quote with no button takes its place. FILE CLAIM,
CONTEST, FIT HULL and ACCEPT on a core offer fail the same way.

The first click sends a preview command to the server. Any command sent while the terminal is open
clears the tab's reply lines and rebuilds the cards from the new reply. The preview reply has no
hull, claim or core row, so the card and its armed button are destroyed. The core SELL button works,
because its quote card has its own confirm button.

Workaround: type the command shown in the reply, or list again and click the same button within 8
seconds. BUY HULL also works from the Industry tab's salvage advisor.

Checked: the client patterns were run against the server's reply texts. The rest was read only, not
run in Unity.

**Fix.** Do not clear the tab's reply lines for a preview command, or put a confirm button on the
preview card as core SELL does. Add a test that sends the click through the coordinator.

**Where.**
[TacSimEconomyPanels.cs:14591](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L14591),
[TacSimEconomyPanels.cs:14622](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L14622),
[TacSimEconomyPanels.cs:17959](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L17959),
[TacSimGameCoordinator.cs:5468](../../unity/Assets/_TacSim/Scripts/Runtime/Core/TacSimGameCoordinator.cs#L5468),
[TacSimEconomyPanels.cs:13535](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L13535)

### B-005. The web mining collar panel and H key vanish at the moment a velocity match would be accepted

*web; since [#1356](https://github.com/conclavio/rustmush/pull/1356)*

A web player in an asteroid cluster clicks Approach on Rock A. While the ship closes, the panel
shows Match Velocity, but the server refuses it because the ship is moving at 8 m/s and the limit is
5. When the ship arrives and slows to 1.2 m/s, the panel disappears and the H key does nothing.

The button should be there when the match can succeed. The panel and the key appear only while the
server names a matched, lasered or approaching rock. The server clears the approaching rock in the
same step that slows the ship. Extract, Drones, Stake and Contest sit in the same panel, so buttons
alone cannot normally reach them on a first approach.

Workaround: type `+helm/match A`. The panel then returns with its other buttons.

Checked by running the client functions in node on the shipped cluster fixtures. The server side was
read only.

**Fix.** When no rock is named, fall back to the nearest rock within 2,000 m for both the panel and
the H key. Add a test with no approaching rock, 600 m range and 1.2 m/s.

**Where.** [space-fire.ts:1310](../../web/src/lib/tacsim/space-fire.ts#L1310),
[space-fire.ts:3270](../../web/src/lib/tacsim/space-fire.ts#L3270),
[TacsimSceneDeck.svelte:2802](../../web/src/components/TacsimSceneDeck.svelte#L2802),
[mining.rs:2166](../../crates/tacsim/src/space/mining.rs#L2166),
[mining.rs:1813](../../crates/tacsim/src/space/mining.rs#L1813)

### B-006. Sprint, Brake and sideways Evade buttons thrust along fixed map axes, so they push the wrong way once the ship has turned

*web, Unity; since [#1816](https://github.com/conclavio/rustmush/pull/1816)*

In a space fight a player presses Sprint +5 (BURN +5 in Unity). The client always sends
`+helm/thrust 500,1000,0,0`. The server applies that direction in map axes and does not turn it by
the ship's heading. At heading 180 the ship accelerates straight astern, Brake speeds it up, and
port and starboard are swapped. The buttons should act relative to the ship.

This needs no unusual heading. A waypoint interdiction starts the player's ship at heading 180,
except at the Kirkwood picket. The labels are right only at heading 0. Evade Up and Down are not
affected by heading.

The order is also a standing 50% thrust, not the short +5 burn the label suggests, and Brake ignores
the ship's real velocity.

Workaround: use the plain percentage thrust buttons, which follow the nose.

Checked: the web builder was run in node. The Unity and server code was read only.

**Fix.** Turn the direction by the ship's yaw and pitch before sending, and build Brake from the
opposite of the current velocity. Change both clients together.

**Since CL.8b** the server turns the direction: `+helm/thrust` and `+helm/burn` take the words ahead,
astern, port, starboard, up and down, and both clients send the words. This mended free flight too, where
the buttons still pushed along the axes of the map. Brake there sends `+helm/burn 5,brake 10`, which the
server turns against her course in every guidance mode.

**Where.**
[TacSimSpaceCombatTactics.cs:118](../../unity/Assets/_TacSim/Scripts/Runtime/Space/TacSimSpaceCombatTactics.cs#L118),
[space-fire.ts:2216](../../web/src/lib/tacsim/space-fire.ts#L2216),
[TacSimMissionOverlays.cs:4686](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimMissionOverlays.cs#L4686),
[TacsimSceneDeck.svelte:4841](../../web/src/components/TacsimSceneDeck.svelte#L4841),
[tick.rs:6051](../../crates/tacsim/src/space/tick.rs#L6051)

### B-007. INTERCEPT and MATCH VEL advice in a space fight sends a `+helm/guidance` order the server always refuses there

*web, Unity; since [#1423](https://github.com/conclavio/rustmush/pull/1423)*

A player in a space fight has a target locked and the range is opening. The client offers an
intercept button. Clicking it sends `+helm/guidance intercept`, and the server replies `Guidance
modes require decoupled free flight (+helm/decouple first).` Following that advice also fails,
because a ship cannot decouple during a fight.

The advice should send an order that works in a fight. A lock exists only inside a fight, and
guidance modes work only in free flight, so the advice can never succeed. The helm row has the
reverse fault. Its Intercept button needs a lock, so it is live where the server refuses it and
disabled in free flight where it would work. The web Match button has the same fault.

The player loses only the click. Workaround: use the heading and thrust controls.

Checked by running the web advice function in node. The server and Unity code were read only.

**Fix.** In a fight, offer a heading order toward the target plus thrust. Enable the guidance
buttons by free-flight state, not by target lock, in both clients.

**Since CL.8b** `intercept` and `match` work against the lock in a fight (Q-53-15), and the advice has its
button again. Every button follows `can_intercept` and `can_match` of the cockpit frame.

**Where.** [space-fire.ts:3553](../../web/src/lib/tacsim/space-fire.ts#L3553),
[TacsimSceneDeck.svelte:4546](../../web/src/components/TacsimSceneDeck.svelte#L4546),
[TacSimSpaceCombatTactics.cs:1215](../../unity/Assets/_TacSim/Scripts/Runtime/Space/TacSimSpaceCombatTactics.cs#L1215),
[TacSimHudController.cs:6736](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimHudController.cs#L6736),
[commands.rs:2277](../../crates/tacsim/src/space/commands.rs#L2277)

### B-008. Seven Unity surface rig buttons (TOW, LOAD, PICKUP, PLAN, QUIET SND, POST, SCRAP) do nothing

*Unity; since [#1927](https://github.com/conclavio/rustmush/pull/1927)*

A Unity player with a rig on the surface clicks `TOW`. The client sends the literal text
`surface:tow` to the server, which has no such command, and the rig does nothing. `LOAD`, `PICKUP`,
`PLAN`, `QUIET SND`, `POST` and `SCRAP` fail the same way. The `POST` button also changes its label
to GUARD or HOLD, so the screen shows a posture the rig never took.

Each button should send the matching `+tv` command, which the server supports. The client has a
function that translates these button tokens. The code that calls it checks a fixed list of older
tokens, and the new ones were never added to that list. The tests call the translator directly, so
they pass.

Scan, sound, drill, recover, unload, dump and launch still work. Workaround: type the `+tv` command
by hand.

Checked by reading the full path from button to socket and the server's command list. Unity was not
run.

**Fix.** Send every `surface:` token through the translator, and refuse an unknown one in the
client. Add a test that presses each button and checks the line sent.

**Where.**
[TacSimGameCoordinator.cs:5164](../../unity/Assets/_TacSim/Scripts/Runtime/Core/TacSimGameCoordinator.cs#L5164),
[TacSimGameCoordinator.cs:5482](../../unity/Assets/_TacSim/Scripts/Runtime/Core/TacSimGameCoordinator.cs#L5482),
[TacSimMissionOverlays.cs:6258](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimMissionOverlays.cs#L6258),
[TacSimMissionOverlays.cs:156](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimMissionOverlays.cs#L156)

### B-009. Heal All replaces references to anything new in the same workspace with stock rooms, NPCs, goods, units and rounds

*studio, web, Unity; since [#2067](https://github.com/conclavio/rustmush/pull/2067)*

A staff author uses the New Station wizard with its default starter cast, then presses `Heal All
Packs` or `Heal & Prepare PR`. Both new NPCs move out of the new station and into an existing one.
The grade rises from B to A, which looks like an improvement.

The same happens to a quest that names a new NPC or good, a raider entry that names a new unit, a
gun that names a new round, and a ship fit that names a new space mount. Each is swapped for a stock
entry.

References to staged packs should count as valid. The healers know only the live server catalog, or
a built-in stock list for rounds and mounts, and they overwrite any other name.

The stock names are real, so no refusal is expected, but the file diff shows the change. Workaround:
do not press heal while new content is staged.

Checked by running the heal in node, and in Unity for the catalog cases.

**Fix.** Build one catalog from the server data plus all staged files, and pass it to every audit
and healer, including the round and mount lists. Report an unknown reference instead of replacing
it.

**Where.**
[workspace-quality-rollup.ts:1294](../../web/src/lib/content/workspace-quality-rollup.ts#L1294),
[cast-pack-audit.ts:1287](../../web/src/lib/content/cast-pack-audit.ts#L1287),
[quest-integrity-audit.ts:945](../../web/src/lib/content/quest-integrity-audit.ts#L945),
[ground-weapon-audit.ts:742](../../web/src/lib/content/ground-weapon-audit.ts#L742),
[space-fit-audit.ts:1062](../../web/src/lib/content/space-fit-audit.ts#L1062)

### B-010. The unit healer turns the five shipped ground vehicles into spacecraft and writes a pack the server should refuse

*studio, web, Unity; since [#2016](https://github.com/conclavio/rustmush/pull/2016)*

A staff author opens a ground vehicle such as `tv_escort` or `tycho_crawler` and presses `Heal Unit
Full` or Heal All. The vehicle gains a ship drive and a propellant bay, and its payload ceiling
jumps (220 to 2,000 kg for `tv_escort`). Cloning one of these vehicles does the same with no heal
press, because auto-heal is on by default.

The five vehicles already grade A and should be left alone. The healer treats any unit with stowage
but no flip drive as an unfinished ship. The server documents a missing drive as correct for a
ground vehicle.

The new bay also writes `accepts` as plain text where the server needs a list, so Check should
refuse the pack. If the author corrects only that field, that refusal goes away and the unwanted
drive stays.

Workaround: use Undo, and turn off auto-heal before cloning.

Checked by running the healer in node over all 24 shipped units, and in Unity on two. The refusal
was read from the Rust types, not run.

**Fix.** Skip the flight check and heal when a unit has no drive, and write `accepts` as a list. Add
a test that heals every shipped unit and expects no change.

**Where.**
[ship-logistics-rail-audit.ts:917](../../web/src/lib/content/ship-logistics-rail-audit.ts#L917),
[ship-logistics-rail-audit.ts:1049](../../web/src/lib/content/ship-logistics-rail-audit.ts#L1049),
[ship-logistics-rail-audit.ts:775](../../web/src/lib/content/ship-logistics-rail-audit.ts#L775),
[unit-release-gate.ts:430](../../web/src/lib/content/unit-release-gate.ts#L430),
[TacSimShipLogisticsRailAuditModel.cs:768](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimShipLogisticsRailAuditModel.cs#L768)

### B-011. The industry healer makes a recipe output more mass than it takes in and multiplies build labor by 8 to 16

*studio, web, Unity; since [#2047](https://github.com/conclavio/rustmush/pull/2047)*

A staff author stages the industry recipe pack and presses `Heal Industry Pack` or Heal All. The
healer changes recipes they never touched. Fittings go from 5 t to 7 t of output on 6 t of input.
Labor rises on five others: the machine-gun mount from 24 to 205, and the ECM pod from 120 to 1,963.
The grade goes from F to A.

A healer should fix only values the server would refuse. This one treats a recipe that loses money
at reference prices as broken and raises its output with no mass check. It also cuts any recipe
above a credits-per-hour ceiling down to a flat target by raising its labor.

The loader only bounds these numbers, so the result can be published. Players would then see longer
builds and higher works fees. The author can avoid it by not pressing heal, or by using Undo.

Checked by running the healer in node and Unity on the shipped pack. The loader was read only.

**Fix.** Take output and labor retuning out of the automatic heal and report them as advice. If
output rebalancing stays, cap it by the input mass.

**Where.**
[industry-facility-audit.ts:530](../../web/src/lib/content/industry-facility-audit.ts#L530),
[supply-chain-graph.ts:475](../../web/src/lib/content/supply-chain-graph.ts#L475),
[industry-facility-audit.ts:1170](../../web/src/lib/content/industry-facility-audit.ts#L1170),
[CatalogStudio.svelte:2983](../../web/src/components/CatalogStudio.svelte#L2983),
[TacSimIndustryAuditModel.cs:716](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimIndustryAuditModel.cs#L716)

### B-012. Healing the shipped lane pack adds return routes that end where they start, and the server should refuse the pack

*studio, web, Unity; since [#1973](https://github.com/conclavio/rustmush/pull/1973)*

A staff author stages any edit to the shipped lane pack. The studio grades it D and prompts for a
heal. After `Heal All Packs`, `Heal & Prepare PR` or the Corridor tab's own heal button, the grade
is A. The pack now has four new return routes whose last stop is their own starting point. It also
has a stock row with issue 0 and a vendor that both sells and buys propellant.

Check should refuse all three, so the pull request is blocked until the author undoes the heal. The
healer reverses the list of legs, but each leg names only its destination. Design doc 19 also calls
two of the missing return routes deliberate.

The same buttons rewrite other packs. Healing the shipped packs unedited changed 23 of them, some in
ways no check was seen to refuse.

Workaround: use Undo, and leave the D grade.

Checked by running the heal in node on shipped packs. The refusals were read from the Rust source,
not run.

**Fix.** Rebuild return legs from the reversed list of stops, seed stock with issue 1 or more, and
let content mark a route as one-way on purpose. Show a diff and ask before any workspace heal is
applied.

**Where.**
[corridor-network-audit.ts:839](../../web/src/lib/content/corridor-network-audit.ts#L839),
[corridor-network-audit.ts:916](../../web/src/lib/content/corridor-network-audit.ts#L916),
[corridor-network-audit.ts:857](../../web/src/lib/content/corridor-network-audit.ts#L857),
[WorkspacePrDrawer.svelte:192](../../web/src/components/WorkspacePrDrawer.svelte#L192),
[pack.rs:529](../../crates/tacsim/src/pack.rs#L529)

### B-013. Editing an NPC or vendor in the Stations tab discards edits already staged on the same cast or lane pack

*studio, web; since [#1698](https://github.com/conclavio/rustmush/pull/1698)*

A staff author edits five NPCs in the Ceres cast pack, so the pack is staged. They open Stations,
pick Ceres and move one NPC. The staged cast pack now holds only the move. The five earlier edits
are gone from the workspace, the browser autosave and any pull request made from it, with no
warning.

The Stations tab should start from the staged copy, as the main editor does. Instead it always reads
the cast and lane packs from the server, which knows nothing about browser drafts. The next edit
then replaces the whole staged document.

A cast draft is lost after a tab change or a station switch. A lane draft is lost only after leaving
and reopening the tab. Published packs are not touched. Publishing the first edits before opening
Stations avoids the loss, and a saved workspace snapshot still holds them.

Checked by running the real workspace and editor functions in node. The Svelte component itself was
read only.

**Fix.** Load the cast and lane packs from the staged files first, and read the server only when
nothing is staged. Add a component test that visits station A, then B, then A again.

**Where.**
[StationLayoutStudio.svelte:346](../../web/src/components/StationLayoutStudio.svelte#L346),
[ContentStudio.svelte:627](../../web/src/components/ContentStudio.svelte#L627),
[ContentStudio.svelte:1357](../../web/src/components/ContentStudio.svelte#L1357),
[workspace-pr.ts:449](../../web/src/lib/content/workspace-pr.ts#L449)

### B-014. Changing one vendor price or stock figure in the Stations tab strips the daily refill from all that vendor's bids

*studio, web; since [#1695](https://github.com/conclavio/rustmush/pull/1695)*

A staff author opens Ceres in the Stations tab, changes one asking price by 1 cr and publishes the
lane pack. All three ore bids of that vendor lose their `refresh` setting, and the structural alloys
bid loses its `Freeport Works` name. The port then stops topping up its ore buying each game day.
Once the opening amount is filled, it buys again only when the old listing lapses, which is set at
90 real days.

Only the edited price should change. The editor rebuilds each bid from four fields and drops the
rest. Both lost fields are optional on the server, so Check passes.

Bid price, stock quantity, add ask and re-saving a vendor do the same. Changing a vendor's room or
signatory is safe. The Unity studio keeps the fields.

Workaround: edit prices in the raw JSON.

Checked by running the editor function in node over the shipped lane pack. The server side was read
only.

**Fix.** Copy the existing bid, ask and stock rows before writing the edited fields. Add a
round-trip test over every shipped vendor that expects only the edited field to change.

**Where.**
[station-layout-editor.ts:1757](../../web/src/lib/content/station-layout-editor.ts#L1757),
[station-layout-editor.ts:544](../../web/src/lib/content/station-layout-editor.ts#L544),
[StationLayoutStudio.svelte:874](../../web/src/components/StationLayoutStudio.svelte#L874),
[def.rs:1632](../../crates/tacsim/src/port/def.rs#L1632),
[stock.rs:1959](../../crates/tacsim/src/port/stock.rs#L1959)

### B-015. NPC Studio saves port ids such as `ceres_port` in crew and passenger terms, so the published NPC is never offered

*studio, web, Unity, server; since [#1790](https://github.com/conclavio/rustmush/pull/1790)*

A staff author clicks `+ New Crew`, accepts the defaults and publishes. The pack passes, and the NPC
stands in the station, but no port ever offers them for hire. New passengers fail the same way:
nobody can book them. Moving an existing NPC with Quick Move, or picking a passenger origin, breaks
a working offer.

The studio stores the port's entry id, `ceres_port`. The server matches these fields against the
port's venue word, `ceres`. The loader checks only that the value is a well-formed id, so nothing
refuses it. The server's own assist validator even demands the entry id.

The wrong ids are older than this review period. Before it, the editor wrote shapes the loader
refused, so the fault was loud. It is now silent.

Workaround: use Add From Preset, or type the venue word in the raw JSON.

Checked by running the editor functions in node on shipped packs. The server side was read only.

**Fix.** Store the port's venue in both studios, the relocate function and the assist path. Make the
server check refuse a crew or passenger port that no loaded port has as its venue.

**Where.** [NpcStudio.svelte:254](../../web/src/components/NpcStudio.svelte#L254),
[npc-editor.ts:299](../../web/src/lib/content/npc-editor.ts#L299),
[NpcStudio.svelte:1317](../../web/src/components/NpcStudio.svelte#L1317),
[mod.rs:155](../../crates/tacsim/src/detachment/crew/mod.rs#L155),
[TacSimContentStudioModel.cs:1835](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModel.cs#L1835)

### B-016. Stations with a lift exit from the New Station wizard or deck tools cannot be published: the server has no `lift` portal mode

*studio, web, Unity; since [#1712](https://github.com/conclavio/rustmush/pull/1712)*

A staff member makes a station with the New Station wizard. The wizard defaults to two decks and
joins them with an exit whose portal mode is `lift`. The vertical core wing stamp and the Pack &
Align All repair for isolated decks write the same mode.

The server knows door, gate, stair, ramp, ladder, hatch and open. It has no `lift`. The studio
validator reports no errors, and the server's Check also passes, because its exit check skips an
exit that it cannot decode. Publish then fails when it creates the exit, and it stops part way
through the apply. The studio should write a mode the server accepts, or Check should refuse the
document.

The Rust loader test for studio outputs passes fixtures that contain `lift`, because it never
decodes exits.

Workaround: change the exit to stair or ladder in its mode dropdown.

Checked: the web builders were run in node and wrote `lift`. The server side was read only.

**Fix.** Write `ladder` or `stair`, or add a lift mode to `PortalMode`. Make the studio validator
and the server's exit check refuse an exit that does not decode.

**Where.** [studio-wizards.ts:322](../../web/src/lib/content/studio-wizards.ts#L322),
[station-autolayout.ts:1265](../../web/src/lib/content/station-autolayout.ts#L1265),
[station-autolayout.ts:231](../../web/src/lib/content/station-autolayout.ts#L231),
[TacSimContentWizardModel.cs:191](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentWizardModel.cs#L191),
[record.rs:1159](../../crates/mush-atlas/src/record.rs#L1159)

### B-017. Three of four arena scenario presets write a mode or units that do not exist, and two of them fail in the middle of Publish

*studio, web, Unity, server; since [#1901](https://github.com/conclavio/rustmush/pull/1901)*

A staff member opens a live arena, applies the Central Citadel or Fast Recon Skirmish preset, and
publishes. Check passes. Publish places tanks in order until it meets a unit that does not exist
(`walker_med` or `light_tank`), then stops with an anomaly. The tanks placed before that point have
moved, and the store keeps the old arena definition. The roster reset should put them back when the
arena next goes idle.

Check should refuse the bad unit before anything is written. The server's arena check looks only for
a running match, and unit ids are looked up inside the placement loop.

Twin Ridge Corridor also writes modes `hold_north` and `hold_south`. The engine knows only `hold`,
so Check refuses that preset loudly. Crossroads Basin is not affected. The readiness card grades all
four at A 100%.

Workaround: replace the missing units with shipped ones before Publish.

Checked: the web presets were run in node on the three shipped arenas. The server side was read
only.

**Fix.** Use `hold` and shipped units in the presets. Look up every slot's unit in
`ArenaApplier::check`, so that a bad id is refused before any write.

**Where.** [arena-studio.ts:1269](../../web/src/lib/content/arena-studio.ts#L1269),
[arena-studio.ts:1296](../../web/src/lib/content/arena-studio.ts#L1296),
[arena-studio.ts:1226](../../web/src/lib/content/arena-studio.ts#L1226),
[TacSimArenaStudioModel.cs:1158](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimArenaStudioModel.cs#L1158),
[content.rs:619](../../crates/tacsim/src/content.rs#L619)

### B-018. Every pack set from the Storefront Bundle wizard is refused, because its counter item has a `tags` field the server rejects

*studio, web, Unity; since [#1719](https://github.com/conclavio/rustmush/pull/1719)*

A staff member fills in the Storefront Bundle wizard and presses generate. The wizard reports Grade
A 100% with no errors. The server then refuses the station pack at Check, whatever was entered. The
set should pass Check as generated.

The wizard writes the counter as an item with a `tags` field. The server's item type has no such
field and refuses unknown fields.

There is a second fault when the author enters a bid price; the default is 0. The wizard puts the
bid on the same good that it asks for, and the port rules refuse a vendor that both asks and bids
one good. The bid also names a `receiving` board, which the Ceres port does not have.

The refusal is loud and nothing is damaged.

Workaround: delete the `tags` field by hand and leave bids at 0.

Checked: the web wizard was run in node on the shipped Ceres packs. The server side was read only.

**Fix.** Drop `tags` from the item, give bids their own goods, and pick boards from the port's own
rooms. Add a test that loads the wizard output through the Rust loader.

**Where.** [storefront-bundle.ts:148](../../web/src/lib/content/storefront-bundle.ts#L148),
[TacSimStorefrontBundleModel.cs:136](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimStorefrontBundleModel.cs#L136),
[storefront-bundle.ts:264](../../web/src/lib/content/storefront-bundle.ts#L264),
[def.rs:577](../../crates/mush-atlas/src/def.rs#L577),
[def.rs:2774](../../crates/tacsim/src/port/def.rs#L2774)

### B-019. Every trade lane made by the New Solar Corridor wizard is refused at Check, after the wizard grades it ready

*studio, web, Unity; since [#2145](https://github.com/conclavio/rustmush/pull/2145)*

A staff member makes a trade lane with the New Solar Corridor wizard. The preview says ready, Grade
A 100%, for all three archetypes, with or without the mining site. The server refuses the pack at
Check. The output should load as generated.

The wizard writes shapes that the studio's own auditor accepts and the engine does not:

- Bodies have a `label` and no `period_days`.
- Ports have a prose venue and a list for `routes`, and lack `area` and `gallery`.
- Vendors lack a storefront and a signatory, and asks carry `stock`.
- Routes carry `duration_seconds` and lack `drive_class`.
- The mining site block lacks its name, issuer and zone.

The server types refuse unknown fields, so the first entry it decodes fails. The refusal is loud and
nothing is damaged.

Workaround: copy a shipped lane pack and edit it.

Checked: the web wizard was run in node. The server types were read, not run.

**Fix.** Generate the entries from the shape of a shipped lane pack. Add all three archetypes to the
Rust loader fixtures.

**Where.** [studio-wizards.ts:1234](../../web/src/lib/content/studio-wizards.ts#L1234),
[TacSimContentWizardModel.cs:1216](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentWizardModel.cs#L1216),
[pack.rs:794](../../crates/tacsim/src/pack.rs#L794),
[pack.rs:1293](../../crates/tacsim/src/pack.rs#L1293),
[def.rs:131](../../crates/tacsim/src/port/def.rs#L131)

### B-020. Every region made by the New Region Biome wizard is refused, because it writes a pack kind the server does not know

*studio, web, Unity; since [#2205](https://github.com/conclavio/rustmush/pull/2205)*

A staff member makes a region with the New Region Biome wizard. The preview says ready, Grade A
100%. The server refuses every output at Check, for all three archetypes. The region should load as
generated.

The wizard writes the manifest kind `atlas_region`; the server's word is `region`. If the kind is
corrected by hand, the ground mix fails next. The wizard writes a list of invented words such as
`basalt_scree`, and the engine wants pairs of a terrain class and a weight.

The resolution box also takes any value from 50 to 10000 cm, while the engine accepts six fixed
values. The default of 1000 is one of them.

The twin parity test data contains `atlas_region`, so the tests hold the wrong value in place. The
refusal is loud and nothing is damaged.

Workaround: set the kind to `region` and empty the mix by hand.

Checked: the web wizard was run in node. The server side was read only.

**Fix.** Write kind `region` and pairs of terrain class and weight, and offer only the allowed
resolutions. Regenerate the parity data and add a Rust loader fixture.

**Where.** [studio-wizards.ts:2713](../../web/src/lib/content/studio-wizards.ts#L2713),
[studio-wizards.ts:2590](../../web/src/lib/content/studio-wizards.ts#L2590),
[TacSimContentWizardModel.cs:2454](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentWizardModel.cs#L2454),
[pack.rs:81](../../crates/mush-content/src/pack.rs#L81),
[record.rs:245](../../crates/mush-atlas/src/record.rs#L245)

### B-021. The New Raider Encounters wizard writes a new file that the server refuses and the game never reads

*studio, web, Unity; since [#2170](https://github.com/conclavio/rustmush/pull/2170)*

A staff member makes raiders with the New Raider Encounters wizard. The preview says ready, Grade A
100%, for all three archetypes. Check then refuses the document: it has no manifest and is not a
recognized standalone table. The new raiders should be added to the table the game uses.

The wizard creates a separate file, `field/<slug>.json`. The server recognizes one raider table,
`field/raiders.json`, and the game compiles in only that file. If someone merged the new file by
hand, none of its raiders would ever appear.

The refusal is loud and nothing is damaged. Only the wizard is dead, not raider authoring.

Workaround: edit `field/raiders.json` directly in the studio.

Checked: the web wizard was run in node. The server side was read only.

**Fix.** Make the wizard append its parties to the staged copy of `field/raiders.json`, in place of
a new file.

**Where.** [studio-wizards.ts:1991](../../web/src/lib/content/studio-wizards.ts#L1991),
[TacSimContentWizardModel.cs:1973](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentWizardModel.cs#L1973),
[content_studio.rs:2965](../../crates/tacsim/src/content_studio.rs#L2965),
[raiders.rs:53](../../crates/tacsim/src/field/raiders.rs#L53)

### B-022. The New Quest Pack wizard is refused with its default settings: it names a room detail that no shipped station has

*studio, web, Unity; since [#2148](https://github.com/conclavio/rustmush/pull/2148)*

A staff member makes a quest pack with the wizard's defaults. The preview says ready, Grade A 100%,
and the server refuses it at Check. The default output should be accepted.

There are two causes:

- The default archetype, `station_onboarding`, and `branching_choice_arc` send the player to a room
  detail called `notice_board`. No shipped station has it, and the engine requires the detail to
  exist.
- All three archetypes require version 1 of the station pack. Ceres Freeport and Stickney Yards are
  at version 4. The server adds missing requirements but does not correct a version that is already
  listed.

`trade_delivery` avoids both faults at the 15 stations still at version 1.

The refusal is loud and nothing is damaged.

Workaround: correct the detail and the version in the raw JSON editor.

Checked: the web wizard was run in node and the shipped stations were searched. The server side was
read only.

**Fix.** Leave `requires` empty so that the server fills in the live version. Offer the real details
of the chosen room, or leave the detail out where the objective allows it.

**Where.** [studio-wizards.ts:1532](../../web/src/lib/content/studio-wizards.ts#L1532),
[studio-wizards.ts:1645](../../web/src/lib/content/studio-wizards.ts#L1645),
[studio-wizards.ts:1720](../../web/src/lib/content/studio-wizards.ts#L1720),
[TacSimContentWizardModel.cs:1572](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentWizardModel.cs#L1572),
[content.rs:408](../../crates/tacsim/src/quest/content.rs#L408)

### B-023. The New Mind Doctrine wizard always produces a draft the server refuses

*studio, web, Unity, server; since [#2219](https://github.com/conclavio/rustmush/pull/2219)*

A staff author opens New Mind Doctrine, accepts the defaults, sees `Grade A 100%` and presses Check.
The server answers `document has no manifest and is not a recognized standalone table`. No wizard
option changes that.

A fresh wizard draft should pass Check. The studio sends only the draft's id, and the server works
out the file path from it. It has no rule for `tacsim.mind.` ids, so it never reaches the right
check. Behind that, the doctrine envelope lacks two required fields and the manifest has the wrong
content version.

Nothing is published or damaged. Workaround: edit an existing shipped mind instead.

Checked by running the web wizard in node. The server side was read only.

**Fix.** Use the repository path as the draft id, or send the path with the request, and fill in the
missing envelope fields. Add a real-loader test for every wizard option.

**Where.** [studio-wizards.ts:2755](../../web/src/lib/content/studio-wizards.ts#L2755),
[studio-wizards.ts:3090](../../web/src/lib/content/studio-wizards.ts#L3090),
[content_studio.rs:871](../../crates/tacsim/src/content_studio.rs#L871)

## 4. P2 that spend, lose or stop something

These 34 come before the other P2s. Each one spends a player's money or property without a clear
yes, clears a plan the server will refuse or that ends badly, loses authored work, or stops the
server. §2 gives the order to fix them.

- **B-024. A staff Check of raider content with extreme cell numbers panics the world task and stops
  the server.** (server, studio; since [#1738](https://github.com/conclavio/rustmush/pull/1738)) A
  staff member runs Check on `field/raiders.json` with a huge positive carrier cell and a huge
  negative ramp cell. The parser subtracts them before its range test. Release builds trap overflow,
  so the world task panics and stops for everyone. An ordinary typo is refused cleanly, so this takes
  near-deliberate input. The expression was compiled alone and did panic; the server path was read,
  not run. **Fix:** Test the range of both cells before subtracting, or use checked arithmetic. Also
  turn a panic inside a studio validator into a refusal.
  [raiders.rs:267](../../crates/tacsim/src/field/raiders.rs#L267),
  [content_studio.rs:2967](../../crates/tacsim/src/content_studio.rs#L2967),
  [Cargo.toml:288](../../Cargo.toml#L288)
- **B-025. One click on 'Release Charter' gives up the ship, its fuel and its stores with no
  confirmation.** (web, Unity; since [#1358](https://github.com/conclavio/rustmush/pull/1358)) In the
  Co-op office with an empty hold, a pilot who misses 'Refresh Statement' by one button ends the
  charter at once. The Co-op takes back the ship with the fuel and stores aboard. Neither client asks
  for a second click, and `+coop/release` has no preview or `go` step. The stake is kept, and the
  pilot may charter again. 'Buy Out Hull' also acts on one click. This was read, not run. **Fix:** Use
  the two-click confirm already in both clients for release and buyout, and name what is forfeited.
  Consider a `go` word on the server command for typed use.
  [TacsimPortModals.svelte:31827](../../web/src/components/TacsimPortModals.svelte#L31827),
  [TacsimPortModals.svelte:31811](../../web/src/components/TacsimPortModals.svelte#L31811),
  [TacSimCharacterSheet.cs:789](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimCharacterSheet.cs#L789)
- **B-026. A line in a mail or a scene recap can plant a purchase chip that shows a false price.**
  (terminal; since [#1722](https://github.com/conclavio/rustmush/pull/1722)) A player with a live
  private core offer to you mails the line `+core/accept #99=go for 100 cr`. Reading it makes a chip,
  'Buy Core #99 (100 cr)'. Pressing Ctrl+Y twice sends `+core/accept #99=go` and pays the real offer
  price, which the chip never showed. The victim needs the funds. The filter from #1872 looks for a
  `From:` header in the same event, but the server sends each mail line as its own event. **Fix:**
  Build paid chips only from lines the server tags as its own offers. Have the core chip send
  `+core/accept #id` first, so the server states the price, and test with one event per mail line.
  [chat_offers.rs:60](../../crates/mush-net-ssh/src/tui/chat_offers.rs#L60),
  [app.rs:3101](../../crates/mush-net-ssh/src/tui/app.rs#L3101),
  [chat_offers.rs:555](../../crates/mush-net-ssh/src/tui/chat_offers.rs#L555)
- **B-027. The voyage preflight says 'Cleared to Depart' with far less fuel than the server needs.**
  (web, Unity; since [#1972](https://github.com/conclavio/rustmush/pull/1972)) At Ceres with 24 t of
  propellant, the card clears a round trip to Stickney. One way it clears at 12 t. The server's chart
  fixture gives 50 t for one passage, so `+ship/undock` would be refused. Days and tonnes come from a
  hand-written table. It also asks for far too many provisions, and it feeds the loop planners. The
  card's `+ship/plan` button prints the true burn. The builder was run in node. **Fix:** Delete the
  table and use the burn and crew-days the chart frame already carries for each destination. Without a
  live figure, show 'run +ship/plan' and no green status.
  [economy.ts:14579](../../web/src/lib/tacsim/economy.ts#L14579),
  [economy.ts:16416](../../web/src/lib/tacsim/economy.ts#L16416),
  [TacSimEconomyParsers.cs:12464](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L12464)
- **B-028. Stock buttons on read-only relay cards issue the foundry's one-time relay blanks instead
  of showing the stock.** (web, Unity; since [#2013](https://github.com/conclavio/rustmush/pull/2013))
  Six web buttons labeled `Relay Stock` or `Foundry Stock` sit among read-only buttons and send
  `+relaypair/stock` with no confirmation; the Unity cards carry the same command. On the server that
  switch issues the foundry's eight starting blanks, once. An authorized officer in the foundry
  commits it by looking. Everyone else is refused. The harm is small, because the issue is meant to
  happen once. The server was read, not run. **Fix:** Send bare `+relaypair` from these buttons, which
  is the read. Keep the issue on a labeled staff control with a confirmation, as the SSH desk does.
  [economy.ts:44363](../../web/src/lib/tacsim/economy.ts#L44363),
  [TacsimPortModals.svelte:20694](../../web/src/components/TacsimPortModals.svelte#L20694),
  [TacsimPortModals.svelte:14904](../../web/src/components/TacsimPortModals.svelte#L14904)
- **B-029. Unity `MOVE OUT` ends the first lease in the list without naming it, even when the player
  rents several homes.** (Unity; since [#1369](https://github.com/conclavio/rustmush/pull/1369)) A
  player with two homes clicks `MOVE OUT`, then `CONFIRM`. The client always sends `+home/leave` with
  the first lease's id, and the label does not say which home. Leaving cannot be undone. The server
  refuses a bare `+home/leave` in this case for that reason, but the client's id bypasses the check.
  Guest changes use the same first lease. Workaround: type `+home/leave #<id>`. Read only, not run.
  **Fix:** Let the player choose the lease, and name the home and its id on the confirm button.
  Disable the button when there are several leases and none is chosen.
  [TacSimSocialAndMailModal.cs:1557](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimSocialAndMailModal.cs#L1557),
  [TacSimSocialAndMailModal.cs:1533](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimSocialAndMailModal.cs#L1533),
  [TacSimSocialAndMailModal.cs:1545](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimSocialAndMailModal.cs#L1545)
- **B-030. Web Squad modal: `Confirm Fire?` opens fire on a different bearing than the one the
  player was warned about.** (web; since [#1890](https://github.com/conclavio/rustmush/pull/1890))
  Pick N, click Open Fire, change to E, then click `Confirm Fire?`. The client sends `+field/fire e`,
  while the hint still names bearing N. The armed state is a plain yes or no, and the bearing and band
  buttons do not clear it. The command is rebuilt from the current choice. The new bearing is
  highlighted, and the server still refuses if no contact is there. Read only, not run. **Fix:** Store
  the armed command and require it to equal the command being sent. Clear it when the bearing or band
  changes. [TacsimSquadModal.svelte:202](../../web/src/components/TacsimSquadModal.svelte#L202),
  [TacsimSquadModal.svelte:1525](../../web/src/components/TacsimSquadModal.svelte#L1525),
  [TacsimSquadModal.svelte:1537](../../web/src/components/TacsimSquadModal.svelte#L1537)
- **B-031. Confirm buttons stay armed when the form changes, so the second click can send a
  different command.** (web, Unity; since [#1935](https://github.com/conclavio/rustmush/pull/1935)) In
  the treasury desk, click Pay for account 12, change the destination to 13, then click once. The
  payment to 13 goes out without its own confirmation. The armed state stores a fixed word such as
  'pay', not the command, and in the web it outlives closing the dialog. The label shows the new
  amount but not the new destination. Unity arms expire after 8 seconds. This was read, not run.
  **Fix:** Use one confirm helper that stores the exact command and fires only if it is unchanged.
  Clear it when the dialog closes, and let it expire after a few seconds.
  [TacsimPortModals.svelte:1678](../../web/src/components/TacsimPortModals.svelte#L1678),
  [TacsimPortModals.svelte:31218](../../web/src/components/TacsimPortModals.svelte#L31218),
  [TacsimPortModals.svelte:2146](../../web/src/components/TacsimPortModals.svelte#L2146)
- **B-032. Plan and batch buttons keep sending orders after the server refuses one, so a ship can
  sail empty.** (web, Unity; since [#1993](https://github.com/conclavio/rustmush/pull/1993)) Unity's
  loop `QUEUE` button and four web plan buttons send every `+ship/order` at once. A pilot who may fly
  an organization's ship but not trade its hold has the buys refused and the departs accepted, so the
  ship runs empty. Unity's paced queue also misses refusals: after 'That did not go through. Nothing
  changed.' it sends the next paid command. The refusal pattern was run in node; the rest was read.
  **Fix:** Send all plans through the paced queue. Mark server errors by their tag, not by color or
  phrase, and stop on any of them.
  [TacSimEconomyPanels.cs:20295](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L20295),
  [TacsimPortModals.svelte:3071](../../web/src/components/TacsimPortModals.svelte#L3071),
  [TacsimPortModals.svelte:5977](../../web/src/components/TacsimPortModals.svelte#L5977)
- **B-033. The Co-op Drydock card blocks refits while provisions are aboard, though the server
  allows them.** (web, Unity; since [#2364](https://github.com/conclavio/rustmush/pull/2364)) A
  docked, empty, sound Dray with 30 crew-days of provisions gets 'Provisions Empty: 30 d provisions
  must be cleared', and both refit buttons on the card are disabled. PR #2364 changed the server to
  let provisions and propellant stay aboard when they fit the target hull. It did not change this
  gate. Other Prospector refit buttons still work. A return to standard needs `+coop/refit standard`
  typed. The web check was run in node. **Fix:** Drop the provisions check from the drydock gate in
  both clients, or test the stores against the target hull's limits. Use one readiness function for
  the card, the advisor and the quest strip.
  [economy.ts:4646](../../web/src/lib/tacsim/economy.ts#L4646),
  [TacsimPortModals.svelte:28876](../../web/src/components/TacsimPortModals.svelte#L28876),
  [TacsimPortModals.svelte:28897](../../web/src/components/TacsimPortModals.svelte#L28897)
- **B-034. The bay report shows every sound hull as damaged and blocks the Co-op Drydock card.**
  (web, Unity; since [#1362](https://github.com/conclavio/rustmush/pull/1362)) Run `+bay` on an
  undamaged ship. The server says 'Condition: operational.' and 'Nothing needs doing.'. The clients
  accept only 'nominal', 'intact' or 'ok' as healthy, so they mark damage, offer repairs and can show
  'Repair Recommended' before a voyage. The drydock card disables both refits while that report is
  held. No repair clears it. Other refit buttons still work. The web parser was run in node; the C#
  was read. **Fix:** Treat 'operational' as healthy, or take damage only from sections, components and
  quoted jobs. Change the test fixtures to the server's real lines.
  [economy.ts:5028](../../web/src/lib/tacsim/economy.ts#L5028),
  [TacSimEconomyParsers.cs:3511](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L3511),
  [TacsimPortModals.svelte:28444](../../web/src/components/TacsimPortModals.svelte#L28444)
- **B-035. After Inspect Plan on an invitation, Discard or Activate can act on the player's own
  draft.** (web; since [#1952](https://github.com/conclavio/rustmush/pull/1952)) A player has their
  own Draft 1 revision 1 and an invitation to another organizer's Draft 1 revision 1. They inspect the
  invitation, then discard it with two clicks. `+sortie/discard 1:1` deletes their own draft. The
  button copies only the draft id and revision, and the server looks in the player's own book. If the
  numbers differ, the server just refuses. This was read on both sides; only the command builder was
  run. **Fix:** Fill the draft box only for drafts the player organizes. Disable Discard, Activate,
  Work Point and Save Preset for all others.
  [TacsimPortModals.svelte:10708](../../web/src/components/TacsimPortModals.svelte#L10708),
  [TacsimPortModals.svelte:10837](../../web/src/components/TacsimPortModals.svelte#L10837),
  [economy.ts:11507](../../web/src/lib/tacsim/economy.ts#L11507)
- **B-036. Sortie consent buttons from an earlier plan stay on screen and accept that plan, not the
  one shown.** (web, Unity; since [#1952](https://github.com/conclavio/rustmush/pull/1952)) Inspect a
  plan that offers the player a slot, then a plan that does not. 'Accept Assignment' stays on screen
  and sends `+sortie/accept` for the first plan. The parser never clears the consent commands when a
  new draft starts, and the consent block does not name its draft. The web parser was run in node. The
  Unity parser has the same gap by reading. **Fix:** Keep the consent commands, work point and edit
  hint with the draft they followed, and reset them at each new draft. Name the draft and organizer in
  the consent block. [economy.ts:11504](../../web/src/lib/tacsim/economy.ts#L11504),
  [economy.ts:11460](../../web/src/lib/tacsim/economy.ts#L11460),
  [economy.ts:11533](../../web/src/lib/tacsim/economy.ts#L11533)
- **B-037. Opening the web Squad modal cancels the friendly-fire void offer that its own button is
  there to take.** (web, server; since [#1376](https://github.com/conclavio/rustmush/pull/1376)) The
  server drops a `+field/void` offer at the player's next command. The only web button for it is in
  the Squad modal, and opening that modal silently sends `+party`. The button is then refused with
  "Nothing your party's fire cost is yours to void now." Only the Field tab refresh has a guard.
  Workaround: type `+field/void` first, within about 25 real seconds. The client half was run; the
  server refusal was read only. **Fix:** Send no silent query while a void offer is pending, and open
  the modal on the Field tab. Better, have the server ignore marked read-only UI queries when it
  stamps player input. [tacsim.svelte.ts:2143](../../web/src/lib/stores/tacsim.svelte.ts#L2143),
  [tacsim.svelte.ts:2150](../../web/src/lib/stores/tacsim.svelte.ts#L2150),
  [TacsimSquadModal.svelte:1501](../../web/src/components/TacsimSquadModal.svelte#L1501)
- **B-038. Typing in 69 of the Unity economy panel's input fields fires global hotkeys.** (Unity) A
  player types a buyer's name into the private-to box, and letters such as M, G or C also toggle other
  windows. Typing `+`, `/`, `@` or Enter moves focus to chat. Hotkeys are held back only for fields in
  a hand-written list, and a script found 47 of the 116 fields listed. The price field
  of a sell listing and the haul quantity and fee fields are covered. The buy bid's price and quantity
  fields are not. The key handling was read, not played. No command is sent by itself. **Fix:** Register
  each field when it is created and test that list, or ask the event system whether an input field has
  focus.
  [TacSimEconomyPanels.cs:7481](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L7481),
  [TacSimHudController.cs:201](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimHudController.cs#L201),
  [TacSimHudController.cs:4932](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimHudController.cs#L4932)
- **B-039. Private-to, As org and other trade fields stay filled for the next character in Unity.**
  (Unity; since [#1918](https://github.com/conclavio/rustmush/pull/1918)) A player posts for an
  organization, then logs in as another character without a restart. As org and Private to still hold
  the old text. A post is refused, goes out for that organization if the new character may act for it,
  or stays private to the old buyer. The session reset never touches these fields, the escort mode or
  the jobs filter. The text is visible in the form. Read in code, not run. **Fix:** Register each
  input with its default value when it is created and reset the whole list in one loop, with the modes
  and filters.
  [TacSimEconomyPanels.cs:7647](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L7647),
  [TacSimEconomyPanels.cs:11483](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L11483),
  [TacSimEconomyPanels.cs:11534](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L11534)
- **B-040. "Paid X/u" and profit estimates are wrong for fuel, stores and any goods that left a hold
  without a market sale.** (web, Unity, terminal, server; since
  [#1350](https://github.com/conclavio/rustmush/pull/1350)) A pilot buys 40 t of propellant at 100,
  burns it, then buys 40 t at 200. The hold shows 150 per unit, "purchased". Every purchase adds to
  the cost ledger, but only some market sales reduce it. Burns, deliveries and `@inv/move` do not. A
  reassigned hull also shows the last pilot's prices. No money depends on the figure. The code was
  read, and a node port of the arithmetic gave 150. **Fix:** Before adding a purchase, clamp the
  ledger row to the quantity held. Clear a vault's rows when its hull changes hands, and carry the
  cost across a player's own `@inv/move`.
  [proceeds.rs:496](../../crates/tacsim/src/port/proceeds.rs#L496),
  [bulletin.rs:193](../../crates/tacsim/src/port/bulletin.rs#L193),
  [bulletin.rs:337](../../crates/tacsim/src/port/bulletin.rs#L337)
- **B-041. One cheap player listing makes the trade planners price a port's whole stock at that
  lowest price.** (web, Unity, terminal, server; since
  [#1350](https://github.com/conclavio/rustmush/pull/1350)) A player lists 1 t of structural alloys at
  1 credit beside 7,000 t at 450. The daily bulletin then says 7,001 t from 1 credit. The web
  planner's profit for a 50 t load rises from 3,500 to 25,950 credits. The bulletin pairs the best
  price with the quantity at every price. House listings alone give a negligible error, and real
  purchases use live prices. The web planner was run in node. **Fix:** Publish the quantity available
  at the best price, and send the total depth as a separate field.
  [bulletin.rs:557](../../crates/tacsim/src/port/bulletin.rs#L557),
  [bulletin.rs:561](../../crates/tacsim/src/port/bulletin.rs#L561),
  [trade.ts:4335](../../web/src/lib/tacsim/trade.ts#L4335)
- **B-042. Sell and deliver buttons count locker stock, but the server takes goods only from the
  docked hold.** (web, Unity; since [#1960](https://github.com/conclavio/rustmush/pull/1960)) Dock
  with no metals in the hold and 5 t in the locker. The card offers `+market/sell 134=5`, and the
  server refuses the whole sale as short. With 2 t in the hold and 5 t in the locker, even those 2 t
  are refused. Works delivery buttons have the same fault. With no tradeable ship docked, a locker
  sale does work. The builders were run; the refusals were read in the server code. **Fix:** Size sell
  and deliver commands from the hold only. Show locker stock separately and offer to move it to the
  hold first. [economy.ts:15743](../../web/src/lib/tacsim/economy.ts#L15743),
  [economy.ts:13496](../../web/src/lib/tacsim/economy.ts#L13496),
  [TacSimEconomyParsers.cs:13460](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L13460)
- **B-043. Purchase planners treat a zero balance as unlimited money and offer cargo the player
  cannot buy.** (web, Unity; since [#1960](https://github.com/conclavio/rustmush/pull/1960)) With 0
  credits, the cargo mix planner offers a 12,000 cr load, while a player with 10 cr is offered
  nothing. With exactly 8,000 cr it also offers 12,000 cr, because the balance reaches zero part way
  through the plan. The planners read 0 as 'balance unknown'. The buy-bid form has the same fault. The
  buttons only ask for quotes, or are left to the server to refuse. The planner was run in node.
  **Fix:** Use the snapshot's `hasCreditBalance` flag for an unknown balance and treat 0 as 0
  everywhere. Always cap by the remaining credits in the fill loop.
  [economy.ts:16704](../../web/src/lib/tacsim/economy.ts#L16704),
  [economy.ts:14625](../../web/src/lib/tacsim/economy.ts#L14625),
  [economy.ts:13896](../../web/src/lib/tacsim/economy.ts#L13896)
- **B-044. Opening a content PR from an old baseline silently reverts newer changes on the base
  branch.** (studio, web, Unity, server; since
  [#1698](https://github.com/conclavio/rustmush/pull/1698)) The server runs yesterday's build, and
  main gained a goods row overnight. Staff change one price and open a PR without preflight. The PR
  also deletes the new row, while the drawer shows only the price change. The submit request carries
  no baseline, and the server writes each file whole over the newest base. Skipping preflight is only
  a warning. The GitHub diff does show the deletion. The overwrite was simulated; the server was read.
  **Fix:** Send the baseline hash with the submit request, run the preflight comparison on the server,
  and refuse on drift unless the author overrides it. Fix the whole-number float fault in the
  preflight hash first. [content_pr.rs:71](../../crates/mush-net-web/src/content_pr.rs#L71),
  [content_pr.rs:642](../../crates/mush-net-web/src/content_pr.rs#L642),
  [content_pr.rs:817](../../crates/mush-net-web/src/content_pr.rs#L817)
- **B-045. A one-field studio edit rewrites most of the file in the PR, while the studio diff shows
  one changed line.** (studio, web, Unity, server; since
  [#1698](https://github.com/conclavio/rustmush/pull/1698)) Staff change one number in the corridor
  pack. The drawer shows a one-line edit, but the PR turns a 3,438-line file into one of 22,545 lines.
  The server sends keys in sorted order and the clients write their own layout. The studio diff
  formats both sides that way, so it hides the rewrite. This affects 120 of 142 shipped JSON files.
  Values do not change. The web formatter was run over the shipped files. **Fix:** Reformat all
  content files to one canonical layout in a single commit and check it in CI, or have the server
  apply edits to the existing file text.
  [workspace-pr.ts:235](../../web/src/lib/content/workspace-pr.ts#L235),
  [workspace-pr.ts:185](../../web/src/lib/content/workspace-pr.ts#L185),
  [content_pr.rs:817](../../crates/mush-net-web/src/content_pr.rs#L817)
- **B-046. A studio workspace of more than 32 files is saved but refused on reload, and the next
  edit overwrites the save.** (web, studio; since
  [#1723](https://github.com/conclavio/rustmush/pull/1723)) Autosave has no file limit, but restore
  refuses more than 32 files. Large cascades reach that: plants plus `ceres_freeport` gives about 37.
  After a reload the workspace opens empty with no message, and the next staged edit overwrites the
  saved copy. The refusal was reproduced in node with 33 files; the page reload was only read. The PR
  endpoint has the same limit, so such a workspace also cannot go out as one PR. **Fix:** Drop the
  file limit from restore and keep it only for the PR request. Show a failed restore on mount and
  never autosave over a snapshot that did not load.
  [workspace-pr.ts:608](../../web/src/lib/content/workspace-pr.ts#L608),
  [ContentStudio.svelte:531](../../web/src/components/ContentStudio.svelte#L531),
  [ContentStudio.svelte:618](../../web/src/components/ContentStudio.svelte#L618)
- **B-047. Signing a second upstream pack undoes the first one's version pin in shared dependents,
  which still show as signed.** (web, Unity, server, studio; since
  [#1698](https://github.com/conclavio/rustmush/pull/1698)) The server builds each cascade from the
  shipped bytes, and `markChecked` replaces an existing cascade entry. Bump `ceres_freeport` and then
  `stickney_yards`: `first_steps` ends with the old Ceres pin and is still marked signed. Packs that
  depend on a cascaded pack are not bumped either. Reproduced in node. The Dependencies gate only
  warns. Workaround: "Heal & Prepare PR" syncs drifted pins among staged files. **Fix:** Merge new
  pins into an existing cascade entry and mark it unsigned, and compute the cascade over the whole
  staged set until nothing changes. Block the PR on a drifted pin between staged packs.
  [workspace-pr.ts:517](../../web/src/lib/content/workspace-pr.ts#L517),
  [content_studio.rs:3492](../../crates/tacsim/src/content_studio.rs#L3492),
  [pr-readiness.ts:400](../../web/src/lib/content/pr-readiness.ts#L400)
- **B-048. A Check or Publish reply overwrites whatever the author typed while the request was in
  flight.** (web, Unity, studio; since [#1698](https://github.com/conclavio/rustmush/pull/1698)) Press
  Ctrl+S and keep typing. When the reply arrives, the form, the raw text and the staged copy go back
  to the version that was sent, with no undo step. The handler compares only the pack id, not a
  revision. If the raw JSON does not parse, Ctrl+S replaces it with the last valid document. The race
  on the web Check button is older; Ctrl+S and Check All are new. Read only. **Fix:** Keep an edit
  revision per pack and send it with each request. If it changed, keep the author's text and mark the
  file unsigned; refuse Ctrl+S while the raw JSON does not parse.
  [ContentStudio.svelte:752](../../web/src/components/ContentStudio.svelte#L752),
  [ContentStudio.svelte:809](../../web/src/components/ContentStudio.svelte#L809),
  [ContentStudio.svelte:204](../../web/src/components/ContentStudio.svelte#L204)
- **B-049. Adding an NPC at a station with no cast pack can overwrite another station's cast file in
  the PR.** (web, studio; since [#1695](https://github.com/conclavio/rustmush/pull/1695)) Open Ceres
  Freeport, then Phobos Exchange, and add an NPC. The new Phobos cast is staged at
  `cast/ceres_freeport.json`, because the path is set on a successful read and never reset. Check does
  not correct it, so the PR replaces the Ceres cast. Eleven of 17 neighborhoods have no cast pack.
  Reproduced with the workspace model in node. Live publish is not affected, and the wrong path is
  visible in the PR drawer. **Fix:** Reset the cast path to the station's own default each time a
  station loads. Have `markChecked` take the server's repo path.
  [StationLayoutStudio.svelte:350](../../web/src/components/StationLayoutStudio.svelte#L350),
  [StationLayoutStudio.svelte:356](../../web/src/components/StationLayoutStudio.svelte#L356),
  [StationLayoutStudio.svelte:735](../../web/src/components/StationLayoutStudio.svelte#L735)
- **B-050. Adding an NPC before the cast has loaded, or after its read failed, replaces the whole
  cast with one NPC.** (web, studio; since [#1695](https://github.com/conclavio/rustmush/pull/1695))
  The Add and Edit form treats an unloaded cast as an empty one. If the read is slow, times out or
  fails, the NPC list still fills from the catalog and no error is shown. Saving one NPC then stages a
  cast that holds only that NPC, and publishing it would retire the others. A slow read can also land
  after the author has switched stations. Read only, not run. **Fix:** Track the load state per
  station and disable NPC writes until the read completes when the catalog lists a cast pack. Show
  read errors and drop replies for a station that is no longer open.
  [StationLayoutStudio.svelte:694](../../web/src/components/StationLayoutStudio.svelte#L694),
  [StationLayoutStudio.svelte:350](../../web/src/components/StationLayoutStudio.svelte#L350),
  [StationLayoutStudio.svelte:354](../../web/src/components/StationLayoutStudio.svelte#L354)
- **B-051. Editing an NPC in the Station tab moves them to whichever room is selected.** (web,
  studio; since [#1695](https://github.com/conclavio/rustmush/pull/1695)) Save always writes the
  selected room, also for an existing NPC. With Arrivals selected and all rooms listed, edit
  Matthias Kalu in the Registry and save: Kalu's room becomes Arrivals, and the status says only
  `Updated`. The write was reproduced in node. The change goes into the pack and the PR. `Publish Cast
  Pack` does not move an NPC already standing in the live world. **Fix:** Keep the NPC's existing room
  when editing. The list already has a separate room selector for moves.
  [StationLayoutStudio.svelte:712](../../web/src/components/StationLayoutStudio.svelte#L712),
  [StationLayoutStudio.svelte:2549](../../web/src/components/StationLayoutStudio.svelte#L2549),
  [station-layout-editor.ts:1621](../../web/src/lib/content/station-layout-editor.ts#L1621)
- **B-052. Editing a crew, passenger or quest NPC in the Station tab adds a second copy of them to
  the station's cast.** (web, studio; since [#1695](https://github.com/conclavio/rustmush/pull/1695))
  The NPC list includes NPCs owned by other packs, but Edit always writes to the station's cast pack.
  Editing Ilya Mendes at Ceres creates a second `npc.ilya_mendes` with a stock persona. Move and
  Remove on these NPCs do nothing and say nothing. Six shipped NPCs are exposed, five at Ceres and one
  at Stickney. The duplicate was reproduced in node. The list then holds the same key twice; its
  effect in Svelte was not run. **Fix:** Show NPCs owned by other packs as read only with a link to
  that pack. Key the lists on pack id plus entry id.
  [StationLayoutStudio.svelte:709](../../web/src/components/StationLayoutStudio.svelte#L709),
  [StationLayoutStudio.svelte:2520](../../web/src/components/StationLayoutStudio.svelte#L2520),
  [station-layout-editor.ts:1621](../../web/src/lib/content/station-layout-editor.ts#L1621)
- **B-053. Unity's `Cycle Role` button deletes an NPC's crew offer or passenger contract without
  saying so.** (Unity, studio; since [#1704](https://github.com/conclavio/rustmush/pull/1704)) Select
  Ilya Mendes in the Ceres crew pack and click `Cycle Role`. Their crew offer is removed, and the
  message says only that the role changed. Passenger Leila's contract and fares go the same way.
  Further clicks report a switch to crew but write no offer, because the terms are already gone and
  the NPC reads back as station. Only Undo recovers them. Run in the test harness against the shipped
  packs. **Fix:** Replace the cycle with a role picker that names the contract it will remove and asks
  first. Create a contract entry, or refuse, when moving to crew or passenger.
  [TacSimQuestNpcView.cs:498](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimQuestNpcView.cs#L498),
  [TacSimContentStudioModel.cs:1788](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModel.cs#L1788),
  [TacSimQuestNpcView.cs:713](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimQuestNpcView.cs#L713)
- **B-054. Station tab edits to an existing cast or lane pack skip the upstream drift check, so a PR
  can revert newer work.** (web, server, studio; since
  [#1698](https://github.com/conclavio/rustmush/pull/1698)) The Station tab stages the pack with no
  baseline, although it has just read the document. Preflight compares with the base branch only when
  a baseline is sent, so it reports the file clean. If main has a newer edit to that cast, the PR
  silently reverts it. The file is also counted as a new pack. The missing baseline was reproduced in
  node; the server path was read. **Fix:** Pass the document that was read as the baseline. In
  preflight, report a file that exists on the base branch when the request carries no baseline.
  [ContentStudio.svelte:629](../../web/src/components/ContentStudio.svelte#L629),
  [content_pr.rs:1147](../../crates/mush-net-web/src/content_pr.rs#L1147),
  [workspace-pr.ts:311](../../web/src/lib/content/workspace-pr.ts#L311)
- **B-055. Studio heal buttons add invented routes, passengers, crew and filler lines to unedited
  shipped packs.** (web, studio; since [#2067](https://github.com/conclavio/rustmush/pull/2067)) Run
  `Heal All Packs` over shipped content. The lane gains four trade routes plus stock and prices, the
  Ceres passenger and crew packs each gain an invented person, and five cast packs gain canned lines.
  The audits score design choices as defects, so even packs graded A or B are changed. The unedited
  lane also shows as blocked at 59%. Reproduced in node. Unity's model matched on two packs, but its
  heal has no button. **Fix:** Limit automatic heal to fixes for errors, and offer new content as
  separate actions with a preview. Test that healing every shipped pack changes nothing.
  [workspace-quality-rollup.ts:1055](../../web/src/lib/content/workspace-quality-rollup.ts#L1055),
  [corridor-network-audit.ts:842](../../web/src/lib/content/corridor-network-audit.ts#L842),
  [charter-contract-audit.ts:810](../../web/src/lib/content/charter-contract-audit.ts#L810)
- **B-056. The storefront heal rewrites shipped capital and prices, and the server refuses the
  healed port.** (studio, Unity; since [#1959](https://github.com/conclavio/rustmush/pull/1959))
  Healing Stickney makes its yard bid for `pd_box` and `torpedo`, which it already sells, and lifts
  its capital from 50,000 to 2,417,000 cr. The loader forbids that pairing. Healing Ceres lifts one
  org to 3,887,000 cr and propellant from 40 to 150 cr. A realm that has recorded those orgs refuses
  changed capital as drift; a fresh world would accept Ceres. The heals were run in node; the refusals
  were read. **Fix:** Never add a bid for a good the vendor asks. Add money as a new raise, leave
  `capital_major` alone, and report prices instead of moving them.
  [storefront-economics.ts:1203](../../web/src/lib/content/storefront-economics.ts#L1203),
  [storefront-economics.ts:1254](../../web/src/lib/content/storefront-economics.ts#L1254),
  [storefront-economics.ts:1730](../../web/src/lib/content/storefront-economics.ts#L1730)
- **B-057. Check accepts an arena that names an unknown unit, and Publish then stops half way
  through.** (studio, server; since [#1748](https://github.com/conclavio/rustmush/pull/1748)) Staff
  mistype the unit on an arena's fourth tank. Check passes. Publish then stops with an anomaly after
  placing the first three tanks, writes no roster, and uses up the version number. Check tests only
  that the unit name is not empty. The full catalog build that would catch it runs only for rules
  packs, and arenas are campaign packs. Checked by reading. **Fix:** Run the full catalog check for
  any pack that holds catalog kinds, whatever its manifest kind.
  [content_studio.rs:2616](../../crates/tacsim/src/content_studio.rs#L2616),
  [content_studio.rs:3305](../../crates/tacsim/src/content_studio.rs#L3305),
  [content.rs:619](../../crates/tacsim/src/content.rs#L619)

## 5. The other P2s, by area

### Trade desks and planners (49)

- **B-058. Inspecting a hull outside any bay merges its report into the last hull's card.** (web;
  since [#1807](https://github.com/conclavio/rustmush/pull/1807)) Inspect hull #88 in a workshop, then
  hull #99 in no bay. The card keeps #88's name, and its buttons still target #88. The header pattern
  does not match 'That hull is in no bay and no workshop.', so the second report is added to the
  first. If both hulls share a section name, the list throws and the panel freezes on the old hull.
  Both effects were reproduced in small test runs. **Fix:** Accept any `name (#id): reason` line that
  is followed by a Condition line as a new report header, and clear the old hull's state on it. Add a
  test with the server's real reasons. [economy.ts:4540](../../web/src/lib/tacsim/economy.ts#L4540),
  [economy.ts:4696](../../web/src/lib/tacsim/economy.ts#L4696),
  [TacsimPortModals.svelte:28425](../../web/src/components/TacsimPortModals.svelte#L28425)
- **B-059. A hull in a carrier bay is shown Strip, Scrap and Return Bale buttons that the server
  refuses.** (web, Unity; since [#1915](https://github.com/conclavio/rustmush/pull/1915)) Inspect a
  rig in the ship's own bay. The card offers Strip, Return Bale and, for the title holder, Scrap Hull.
  The server refuses them with 'Parts come off and hulls are broken up in a workshop; berth her
  first.' The carrier-bay header reads '(at 2x the workshop's time)', and the clients take any text
  with 'workshop' as a workshop. The same happens away from port. The web parser was run in node.
  **Fix:** Set the workshop flag only when the facility text starts with 'workshop'. Drop the
  away-from-port case from the strip advisor.
  [economy.ts:4818](../../web/src/lib/tacsim/economy.ts#L4818),
  [TacSimEconomyParsers.cs:3257](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L3257),
  [TacsimPortModals.svelte:28535](../../web/src/components/TacsimPortModals.svelte#L28535)
- **B-060. Players who list themselves for hire as crew never appear on the job board cards.** (web,
  Unity; since [#1354](https://github.com/conclavio/rustmush/pull/1354)) Open the job board while
  characters are listed for hire. The server returns the listings, but the clients draw no card and
  give no notice. A crew listing ends 'Take it: page <name>', and the row pattern in both clients
  accepts only text that starts with '+'. The raw text output still shows the line. Both patterns were
  run against the server's format. Crew hired through `+sortie/crew` use another branch. **Fix:**
  Accept the 'page <name>' form in both parsers and draw a card with a Page button that prefills a
  message. [economy.ts:1153](../../web/src/lib/tacsim/economy.ts#L1153),
  [TacSimEconomyParsers.cs:520](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L520),
  [wages.rs:80](../../crates/tacsim/src/detachment/crew/wages.rs#L80)
- **B-061. An organization name the client cannot encode is dropped, and the post goes out from the
  player's own account.** (web, Unity; since [#1918](https://github.com/conclavio/rustmush/pull/1918))
  Type an organization's full name, with a space, in 'As org' and post a listing or haul. The client
  drops `as=` without a word, so the player's own goods and account are used. Haul and escort also
  drop 'org:name' and '#12', which the server accepts. A private-buyer value with a space becomes a
  public listing, though new character names cannot contain spaces. The builders were run in node.
  **Fix:** When a filled option cannot be sent as one token, build no command and say why. Allow the
  'org:' prefix and '#id' in the haul and escort options.
  [economy.ts:868](../../web/src/lib/tacsim/economy.ts#L868),
  [economy.ts:3523](../../web/src/lib/tacsim/economy.ts#L3523),
  [TacSimEconomyParsers.cs:2072](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L2072)
- **B-062. Dray-P owners are told they fly a standard Dray and should buy the refit they already
  have.** (web, Unity; since [#2031](https://github.com/conclavio/rustmush/pull/2031)) Dock in a
  Dray-P and open the advisor. The bay planner says 'Standard Dray · Refit Prospector (-14t Hold)',
  and the interior and thruster cards show the Dray's 100 t hold and 30 mm/s. The server sends the
  class as 'Dray-P', but these cards compare it with 'dray_p'. The mining planner in the same panel
  reads it correctly. Only advice is wrong. The web builders were run in node with the server's class
  word. **Fix:** Resolve the hull once from the frame's unit id, `tacsim.unit.dray_p`, and use that in
  every card in both clients. Change the tests to use the server's class words.
  [economy.ts:28721](../../web/src/lib/tacsim/economy.ts#L28721),
  [economy.ts:32035](../../web/src/lib/tacsim/economy.ts#L32035),
  [economy.ts:32605](../../web/src/lib/tacsim/economy.ts#L32605)
- **B-063. Advisor 'plan' buttons send fixed destinations that the current port does not clear
  for.** (web, Unity; since [#2025](https://github.com/conclavio/rustmush/pull/2025)) At Luna, Titan
  or any Ceres extraction site, several cards send `+ship/plan stickney`. Six other cards send
  `+ship/plan ceres` from every port, including Ceres itself. The server plans only to the current
  port's own routes, so it refuses and lists the valid destinations. The web builders were run in
  node; the refusal was read in the server code. **Fix:** Choose the destination from the routes the
  port or chart frame carries, and hide the button when no wanted leg is cleared from here.
  [economy.ts:27272](../../web/src/lib/tacsim/economy.ts#L27272),
  [economy.ts:27477](../../web/src/lib/tacsim/economy.ts#L27477),
  [economy.ts:28658](../../web/src/lib/tacsim/economy.ts#L28658)
- **B-064. The 'Quote Corvette' button asks the yard for a hull that no yard builds.** (web, Unity;
  since [#2039](https://github.com/conclavio/rustmush/pull/2039)) Press 'Quote Corvette' on the
  spacecraft comparison card. It sends `+yard/quote corvette`, and the server always refuses. The yard
  matches recipe ids exactly, and no shipped industry recipe is a corvette. The design notes say
  capital hulls are not built. Tests in both clients assert the bad command. This was found by reading
  both sides; no server was run. **Fix:** Remove the button, or offer only hulls on the yard's menu.
  Add a test that checks each fixed quote command against the shipped recipe ids.
  [economy.ts:30368](../../web/src/lib/tacsim/economy.ts#L30368),
  [TacsimPortModals.svelte:15774](../../web/src/components/TacsimPortModals.svelte#L15774),
  [TacSimEconomyParsers.cs:24407](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L24407)
- **B-065. Craft-profit cards leave out the works fee, so break-even batches are shown as large
  savings.** (web, Unity; since [#1960](https://github.com/conclavio/rustmush/pull/1960)) The refining
  card shows 'Smelt Profit' for metals at +100 cr a batch; the Ceres works fee is 89 cr. A torpedo
  batch shown at +7,450 cr is about +42 cr after the fee. The hauler plant shows a gain but loses
  about 16,455 cr. The cards subtract only the inputs. `+works/quote` shows the fee before any order.
  The builders were run in node; fees were computed from content. **Fix:** Send the facility's fee per
  work unit in the port frame and subtract it in one shared helper. Until then, label these figures
  'before works fee' and drop the profit badges.
  [economy.ts:27667](../../web/src/lib/tacsim/economy.ts#L27667),
  [economy.ts:21122](../../web/src/lib/tacsim/economy.ts#L21122),
  [economy.ts:13600](../../web/src/lib/tacsim/economy.ts#L13600)
- **B-066. The recovery desk ignores all three refusal reasons and can keep saying the player is
  eligible.** (web, Unity; since [#1956](https://github.com/conclavio/rustmush/pull/1956)) Read
  recovery status while eligible, take a loaner, then read it again. The card shows the active loaner
  beside 'You are eligible (0 accessible operational assets).' The clients look for phrases the server
  never sends, so the lease, cooldown and assets refusals are all dropped. A player who is simply
  ineligible sees no reason on the card. The raw output still shows it. The web parser was run in
  node. **Fix:** Match the three sentences in the server's `RecoveryRefusal::public`, and reset
  eligibility on each new status summary line.
  [economy.ts:12597](../../web/src/lib/tacsim/economy.ts#L12597),
  [economy.ts:12816](../../web/src/lib/tacsim/economy.ts#L12816),
  [TacSimEconomyParsers.cs:10906](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L10906)
- **B-067. The refit planner matches the scout car's autocannon to the 105 mm mount and never
  matches a power plant.** (web, Unity; since
  [#1966](https://github.com/conclavio/rustmush/pull/1966)) On a scout car with a destroyed
  autocannon, the planner asks for `cannon_105` and offers to fit one from the hold. The bay refuses:
  'That part does not fit that slot.' The match is by substring, and 'cannon' is tried before
  'autocannon'. The slot id 'power', used on every shipped hull with a plant, matches nothing, so a
  dead power plant is never listed as needed. The web planner was run in node. **Fix:** Map exact slot
  ids to parts through the hull design's own parts list. At the least, test 'autocannon' first and
  match whole words. [economy.ts:14999](../../web/src/lib/tacsim/economy.ts#L14999),
  [economy.ts:14936](../../web/src/lib/tacsim/economy.ts#L14936),
  [TacSimEconomyParsers.cs:12814](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L12814)
- **B-068. The ore intake card judges every port by the Ceres buyers and tells miners their hold is
  blocked.** (web, Unity; since [#2005](https://github.com/conclavio/rustmush/pull/2005)) Dock at
  Kerwan with 86 t of metal ore. The card shows a red 'Overflow 86t (1 ore)' and compares it with
  '0/240t live bid intake'. Kerwan has no ore buyer at all; the 240 t cap belongs to a vendor at
  Ceres. The card reads a missing bid as a full intake and ignores the port. The web builder was run
  for this case, and the Unity builder showed the same fault at Stickney. **Fix:** Show the intake
  verdict only at the port whose buyers it describes. Elsewhere show the best known ore bid and where
  it is. [economy.ts:22684](../../web/src/lib/tacsim/economy.ts#L22684),
  [economy.ts:22640](../../web/src/lib/tacsim/economy.ts#L22640),
  [TacSimEconomyParsers.cs:19406](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L19406)
- **B-069. Works, Crew Roster and Open Works buttons in the cargo hold open the exchange book
  instead.** (web; since [#1355](https://github.com/conclavio/rustmush/pull/1355)) In Cargo & Hold,
  click 'Works & Shipyard', 'Crew Roster' or 'Open Works'. The command is sent, but the player lands
  on the exchange book and must click the right tab again. The button sets the tab, then the effect
  that runs when the dialog changes sets it back to 'book'. The header tabs had the same fault before
  this period. A small copy of the effect was run in Svelte 5. **Fix:** Open the trade dialog through
  one helper that takes the wanted tab, and reset to 'book' only when no tab was asked for. Assert the
  visible tab in the test.
  [TacsimPortModals.svelte:1352](../../web/src/components/TacsimPortModals.svelte#L1352),
  [TacsimPortModals.svelte:33372](../../web/src/components/TacsimPortModals.svelte#L33372),
  [TacsimPortModals.svelte:33383](../../web/src/components/TacsimPortModals.svelte#L33383)
- **B-070. Clicking an item in the cargo hold clears the player's category, search and sort.** (web;
  since [#1352](https://github.com/conclavio/rustmush/pull/1352)) Open the cargo hold from the scene
  deck, pick a category, type a search, then click a different item. The category returns to 'all',
  the search and sort are cleared, and a locker view switches back to the hold. The effect that resets
  the dialog also reads the selected item, so each new selection runs it again. A small copy of the
  effect was run in Svelte 5. **Fix:** Read the previous selection inside `untrack()`, or run the
  reset only when the dialog changes to the inventory.
  [TacsimPortModals.svelte:1359](../../web/src/components/TacsimPortModals.svelte#L1359),
  [TacsimPortModals.svelte:33275](../../web/src/components/TacsimPortModals.svelte#L33275),
  [TacsimPortModals.svelte:33798](../../web/src/components/TacsimPortModals.svelte#L33798)
- **B-071. 'Mend & Unjam' and 'Rebuild & Replace' are refused unless the hull needs both kinds of
  work.** (web; since [#1915](https://github.com/conclavio/rustmush/pull/1915)) A hull has one jammed
  mount and nothing to mend. 'Mend & Unjam' sends `=mend,unjam`, and the server refuses the whole
  order because one word matches no job. 'Rebuild & Replace' fails the same way, and 'Repair Armor' is
  offered with no armor work quoted. The buttons depend only on the damage flag. The job checkboxes
  and Full Service still work. This was read on both sides, not run. **Fix:** Build the word list from
  the kinds of job in the quote, and hide a button when none of its kinds is present.
  [TacsimPortModals.svelte:28829](../../web/src/components/TacsimPortModals.svelte#L28829),
  [TacsimPortModals.svelte:28837](../../web/src/components/TacsimPortModals.svelte#L28837),
  [TacsimPortModals.svelte:28822](../../web/src/components/TacsimPortModals.svelte#L28822)
- **B-072. The best-yield cards assume a port buys a whole batch, though it buys 4 and then 1 a
  day.** (web, Unity; since [#2026](https://github.com/conclavio/rustmush/pull/2026)) The card ranks
  the 10-gun coaxial MG batch first: '400cr BOM -> 15,000cr buyback'. The port buys 4 for 6,000 cr and
  then one more per IC day. The card multiplies the price by the full batch, never reads the bid
  quantity, and says 'cap 4/day per port'. The 10-gun batch is the case that matters; the 5-plant
  batch exceeds the cap by one. The builder was run in node. **Fix:** Cap the sold quantity at the
  live bid quantity and rank on that. Reword the note to 'buys up to 4, refills 1 per IC day'.
  [economy.ts:27666](../../web/src/lib/tacsim/economy.ts#L27666),
  [economy.ts:27710](../../web/src/lib/tacsim/economy.ts#L27710),
  [economy.ts:28297](../../web/src/lib/tacsim/economy.ts#L28297)
- **B-073. The shipyard card calls hulls affordable from a bill that omits the yard fee and fitted
  parts.** (web, Unity; since [#2025](https://github.com/conclavio/rustmush/pull/2025)) At Stickney
  with 90,000 cr, the card says 13 of 14 hulls are affordable and prices the Dray at 87,200 cr. The
  real bill adds a 30,000 cr power plant and a yard fee of about 24,460 cr. The card counts only
  alloys and industrial parts. `+yard/quote` gives the true bill before any order. The web builder was
  run in node; the fee was computed from the shipped content. **Fix:** Add the design's part lines and
  the yard fee to the figure. Until the frame carries them, label it 'raw materials only' and drop the
  affordable count. [economy.ts:27411](../../web/src/lib/tacsim/economy.ts#L27411),
  [economy.ts:27424](../../web/src/lib/tacsim/economy.ts#L27424),
  [economy.ts:27449](../../web/src/lib/tacsim/economy.ts#L27449)
- **B-074. The lease-or-build card says building a rig saves cash when it needs about three times
  the lease's cash.** (web, Unity; since [#2001](https://github.com/conclavio/rustmush/pull/2001)) The
  card prices a prospector rig at 2,800 cr to build against 6,400 cr to lease and says 'Build Frees
  3,600cr Dep'. The yard's bill also needs a power plant, a sight and a work fee, about 19,200 cr in
  all. The heavy recovery card uses the same short bill to say 'Tycho Pair Funded'. The Quote button
  beside the card gives the true bill. The web builders were run in node. **Fix:** Add each design's
  part list and the yard fee to the build cost, best sent by the server, which already computes the
  bill. Otherwise drop the verdict. [economy.ts:21758](../../web/src/lib/tacsim/economy.ts#L21758),
  [economy.ts:26428](../../web/src/lib/tacsim/economy.ts#L26428),
  [economy.ts:20961](../../web/src/lib/tacsim/economy.ts#L20961)
- **B-075. The fuel card says 'Cheap local propellant' and offers a buy at ports that sell none.**
  (web, Unity; since [#1998](https://github.com/conclavio/rustmush/pull/1998)) Dock at Ahuna with an
  empty tank. The card says 'Cheap local propellant (40cr/t)' and its button sends `+market/buy
  propellant 80`, though no vendor there sells fuel. With no local ask, the card takes 40 cr a tonne
  as the local price. Provisions have the same fault. With a full tank and short stores it advises
  'top up all 0t (0cr)'. The web builder was run in node. **Fix:** With no local ask, say that no fuel
  is sold here, offer no buy command and name the nearest port that sells it. Skip the fuel advice
  when the tank is full. [economy.ts:21396](../../web/src/lib/tacsim/economy.ts#L21396),
  [economy.ts:21437](../../web/src/lib/tacsim/economy.ts#L21437),
  [TacSimEconomyParsers.cs:18371](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L18371)
- **B-076. Relay and core cost cards price instrument boards at 100 cr instead of 900 cr when no ask
  is known.** (web, Unity; since [#2013](https://github.com/conclavio/rustmush/pull/2013)) With no
  board ask in view, the relay card says a pair costs 900 cr and pays back in 2 IC days. The relay
  manufacturing card in the same panel says 3,500 cr. Boards are missing from the reference table, so
  they fall back to 100 cr. The relay card also omits two boards the pair needs. The Class III die
  bill reads 1,600 cr, not 4,800 cr. The builders were run in node. **Fix:** Add instrument boards to
  the reference table and return no price for unknown goods. Count the pair recipe's two extra boards
  and remove the special cases in the sibling cards.
  [economy.ts:20924](../../web/src/lib/tacsim/economy.ts#L20924),
  [economy.ts:20833](../../web/src/lib/tacsim/economy.ts#L20833),
  [economy.ts:24617](../../web/src/lib/tacsim/economy.ts#L24617)
- **B-077. The bay card promises savings at Stickney on the price of parts, which is the same at
  every port.** (web, Unity; since [#2015](https://github.com/conclavio/rustmush/pull/2015)) At Ceres,
  a quote of 480 cr labor and a 2,500 cr part makes the card say 'Save 496.67cr @ Stickney'. The real
  saving is 80 cr. The card divides the whole quote by Ceres's 1.20 rate, but that rate applies to
  labor only. Rounds bought for magazines are inflated the same way. A quote with labor only is right.
  The web builder was run in node. **Fix:** Compare only the labor of the quoted jobs and leave parts
  and rounds out of the saving. [economy.ts:25229](../../web/src/lib/tacsim/economy.ts#L25229),
  [economy.ts:25216](../../web/src/lib/tacsim/economy.ts#L25216),
  [TacSimEconomyParsers.cs:21371](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L21371)
- **B-078. The work-order desk hides Deliver when output is waiting and offers it when the server
  refuses.** (web, Unity; since [#1940](https://github.com/conclavio/rustmush/pull/1940)) An order
  that shows 'AwaitingDelivery' has no Deliver button, only Cancel, which the server refuses in that
  state. Ready and Completed orders show Deliver, which is also refused. Completed and Failed orders
  still show Cancel, which does nothing. The clients guess state names such as 'delivered' and
  'expired' that the server does not have. The web parser was run in node. **Fix:** Offer Deliver only
  for Running and AwaitingDelivery, and treat Completed, Cancelled and Failed as finished. Test
  against the server's state names. [economy.ts:8667](../../web/src/lib/tacsim/economy.ts#L8667),
  [economy.ts:8666](../../web/src/lib/tacsim/economy.ts#L8666),
  [TacSimEconomyParsers.cs:7507](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L7507)
- **B-079. The desk never reads `+ship/mind` status for a ship that has a mind sealed aboard.**
  (web; since [#1945](https://github.com/conclavio/rustmush/pull/1945)) Query mind status with a mind
  aboard. The desk stays 'unknown', shows no name, license or class, and does not warn that a refit is
  blocked. The server sends two lines in one message, and the web pattern matches only a single line.
  The one-line receipt at sealing can still set the state. The message also appears in the log. Unity
  splits the lines first. The web parser was run in node. **Fix:** Split incoming system text on line
  breaks once, before the parsers run. Build the test text from the server's own message.
  [economy.ts:9357](../../web/src/lib/tacsim/economy.ts#L9357),
  [economy.ts:9309](../../web/src/lib/tacsim/economy.ts#L9309),
  [game.svelte.ts:762](../../web/src/lib/game.svelte.ts#L762)
- **B-080. Focus, Release and Cancel Handoff never appear on the station billet desk.** (web, Unity;
  since [#1952](https://github.com/conclavio/rustmush/pull/1952)) A pilot who holds a billet sees the
  row with no Focus or Release button. A station they are driving shows no Release Lease or Cancel
  Handoff. The parser needs `#<n>` in the unit label, but the server prints only the unit's name, so
  every command is empty. Reproduced in node for the web parser. The Unity parser has the same test
  and was read only. The typed station commands are the way round. **Fix:** Build the commands from
  the unit name, which the server accepts, or have the server print the unit's number beside the name.
  [economy.ts:11617](../../web/src/lib/tacsim/economy.ts#L11617),
  [economy.ts:11607](../../web/src/lib/tacsim/economy.ts#L11607),
  [commands.rs:2165](../../crates/mush-sim/src/commands.rs#L2165)
- **B-081. Desk lists keep decided approvals and old More buttons after a refresh.** (web; since
  [#1935](https://github.com/conclavio/rustmush/pull/1935)) Approvals 7 and 8 are listed, 7 is
  decided, and the refreshed list holds only 8. The desk still shows 7 with live buttons. A spent
  work-order More cursor also survives the last page. The folds only append to a rolling buffer and
  the parsers key rows over all of it. Both cases were reproduced in node. The server refuses an
  action on a stale row, so the harm is false information. **Fix:** When a list command is sent, drop
  that list's old rows and cursor before folding the reply. A structured feed for these desks would be
  better. [economy.ts:7691](../../web/src/lib/tacsim/economy.ts#L7691),
  [economy.ts:8652](../../web/src/lib/tacsim/economy.ts#L8652),
  [economy.ts:8718](../../web/src/lib/tacsim/economy.ts#L8718)
- **B-082. Plot on a contract bound for Freeport Commons selects Ceres Freeport instead.** (web;
  since [#1359](https://github.com/conclavio/rustmush/pull/1359)) A pilot with a haul to Freeport
  Commons clicks Plot. The button names the right port, but the sailing planner opens with Ceres
  Freeport selected. The contract parser maps any name containing "freeport" to Ceres. A second name
  table tests "commons" first, so the job board labels and ranks Rheasilvia Commons jobs as Freeport
  Commons. Both mappings were reproduced in node. **Fix:** Replace the substring tests with one
  exact-name table for all venues, shared by contracts, jobs and the planner.
  [economy.ts:3274](../../web/src/lib/tacsim/economy.ts#L3274),
  [economy.ts:3384](../../web/src/lib/tacsim/economy.ts#L3384),
  [TacsimPortModals.svelte:8334](../../web/src/components/TacsimPortModals.svelte#L8334)
- **B-083. Price-history and order-book advisor cards never match any shipped good to the live
  board.** (web, Unity; since [#1978](https://github.com/conclavio/rustmush/pull/1978)) After
  `+market/history tacsim:metals` the card finds no live price and no stowed metal, and its Depth and
  Refresh buttons ask for `tacsim:metal_concentrate`, which does not exist. The order-book card says
  Top of Book to a seller who is undercut. Both cards turn the printed name into a good id, and none
  of the 53 shipped names matches its code. Reproduced in node with the server's real heading. The
  ordinary board still works. **Fix:** Resolve names to codes through the goods table, or have the
  server send the code. Use the server's real strings in the tests.
  [economy.ts:17719](../../web/src/lib/tacsim/economy.ts#L17719),
  [economy.ts:18453](../../web/src/lib/tacsim/economy.ts#L18453),
  [history.rs:301](../../crates/mush-market/src/history.rs#L301)
- **B-084. The net-worth card can value a full hold at zero.** (web, Unity; since
  [#1994](https://github.com/conclavio/rustmush/pull/1994)) A pilot at Ceres with 100 t of metal
  concentrate and 25,000 cr in cash sees hold cargo 0 and "100% Liquid Cash". The card takes the
  larger of locker value and local-bid value, then subtracts the locker. Goods with no local bid count
  as nothing, and a valuable locker cancels the hold. Reproduced in node for web. The Unity code has
  the same sum and was read only. The card is informational. **Fix:** Value hold and locker quantities
  separately, with one valuation rule for both, and add them.
  [economy.ts:20207](../../web/src/lib/tacsim/economy.ts#L20207),
  [economy.ts:20211](../../web/src/lib/tacsim/economy.ts#L20211),
  [TacSimEconomyParsers.cs:17364](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L17364)
- **B-085. Cargo liquidation values price the whole stack at a bid that wants only part of it.**
  (web, Unity; since [#1969](https://github.com/conclavio/rustmush/pull/1969)) With 100 t of strategic
  ore against a bid for 12 t at 600 cr, the card shows a local value of 60,000 cr. The buyer will pay
  at most 7,200 cr, and the button beside it sells 12. The bid's quantity caps only the sell command,
  not the local, remote or refined value. The best-action choice uses the same totals. Reproduced in
  node for web; Unity was read only. **Fix:** Value only the quantity each bid wants, walking down the
  bids, and show the unsold remainder. [economy.ts:15744](../../web/src/lib/tacsim/economy.ts#L15744),
  [economy.ts:15759](../../web/src/lib/tacsim/economy.ts#L15759),
  [TacSimEconomyParsers.cs:13461](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L13461)
- **B-086. Yard readiness ignores a hull's parts and core, so a hull shows all materials stowed too
  early.** (web, Unity; since [#1962](https://github.com/conclavio/rustmush/pull/1962)) With 5 t each
  of alloys and fittings, the planner shows the Escort 100% stowed with nothing to buy. The server's
  bill also needs one part per slot and the core module. The client recipes list only bulk goods. The
  restored-hull price verdict uses the same short bill, so it can call a fair price Premium. Readiness
  was reproduced in node; the price effect is arithmetic only. `+yard/quote` prints the full bill.
  **Fix:** Drive hull bills from `+yard/quote` or an exported full bill. Until then, label the figure
  as bulk materials only and drop the price verdict.
  [economy.ts:349](../../web/src/lib/tacsim/economy.ts#L349),
  [economy.ts:14345](../../web/src/lib/tacsim/economy.ts#L14345),
  [economy.ts:17227](../../web/src/lib/tacsim/economy.ts#L17227)
- **B-087. The debt planner counts locker rent twice and says a solvent player is short.** (web,
  Unity; since [#1972](https://github.com/conclavio/rustmush/pull/1972)) A player who owes 200 cr of
  locker rent and holds 300 cr is told they owe 400 cr and are 100 cr short. The planner adds the
  locker's arrears to the `+debts` total, which already includes them. It happens only when the locker
  is open and debts are loaded. The net-worth card reuses the total. Reproduced in node for web; Unity
  was read only. The pay button still works. **Fix:** Use the locker's own arrears only when no debt
  list has been loaded. [economy.ts:16553](../../web/src/lib/tacsim/economy.ts#L16553),
  [TacSimEconomyParsers.cs:14150](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L14150),
  [retrieval.rs:1340](../../crates/tacsim/src/surface/retrieval.rs#L1340)
- **B-088. Over 200 advisor buttons hide their reply from scrollback, so a click looks dead.** (web)
  A player clicks Credit on an advisor card and nothing changes. The click goes out as a silent
  background query, so scrollback omits the reply. The parsed result is drawn only in another tab or
  modal, here Co-op. A copy sits in the modal log, below all the cards. Crew, Survey, Salvage and
  relay buttons take the same path. The classification and the credit fold were run in node; the
  layout was read. **Fix:** Keep the silent path for automatic refreshes only. Show the reply to a
  real click in scrollback, or keep the modal log in view.
  [TacsimPortModals.svelte:17955](../../web/src/components/TacsimPortModals.svelte#L17955),
  [TacsimPortModals.svelte:997](../../web/src/components/TacsimPortModals.svelte#L997),
  [game.svelte.ts:3738](../../web/src/lib/game.svelte.ts#L3738)
- **B-089. Withdraw All Undercut stops without a message after the first buy bid.** (web; since
  [#1883](https://github.com/conclavio/rustmush/pull/1883)) With three outbid bids, the player
  confirms Withdraw All Undercut. Bid 1 is withdrawn, but bids 2 and 3 stay and keep their escrow. The
  batch queue waits for `Queued.` after a withdrawal. Withdrawing a bid stages nothing, so that line
  never comes and a timeout drops the rest. The list is not refreshed. Reproduced in node with a
  shortened timeout. Withdrawing bids one at a time works. **Fix:** Treat the `Withdrew bid` reply as
  completion for that command, and report any commands that were dropped.
  [economy.ts:6716](../../web/src/lib/tacsim/economy.ts#L6716),
  [economy.ts:6814](../../web/src/lib/tacsim/economy.ts#L6814),
  [TacsimPortModals.svelte:1525](../../web/src/components/TacsimPortModals.svelte#L1525)
- **B-090. Ticking one recharge job in the bay orders every reload, and the All preset can be
  refused.** (web, Unity; since [#1915](https://github.com/conclavio/rustmush/pull/1915)) A recharge
  row sends the word `rearm`, which the server applies to every reload, so one tick also buys the
  munitions. If another reload row follows it, the All preset is refused, because that word adds no
  new job. This needs a unit with a beam and magazine-fed mounts: biped_mk2 and line_tank_laser in
  shipped content. The web tokens were run in node; the server side and Unity were read only. **Fix:**
  Send the target part id for recharge rows, as for every other row.
  [economy.ts:4867](../../web/src/lib/tacsim/economy.ts#L4867),
  [TacsimPortModals.svelte:28632](../../web/src/components/TacsimPortModals.svelte#L28632),
  [jobs.rs:268](../../crates/tacsim/src/port/bay_work/jobs.rs#L268)
- **B-091. The web bay desk never warns that a replacement part is out of stock.** (web; since
  [#1915](https://github.com/conclavio/rustmush/pull/1915)) The quote has a replace job whose part is
  not in stores. The panel shows no warning, and the order is refused. The pattern expects a line
  starting "No", but the server says "The workshop has no ... in its stores". The presets also ignore
  the rule of one store part an order, so a hull with two such replaces is refused. The missed warning
  was reproduced in node; the refusals were read. **Fix:** Match the server's sentence, and split or
  flag a selection with more than one replace from the stores.
  [economy.ts:4552](../../web/src/lib/tacsim/economy.ts#L4552),
  [economy.ts:4886](../../web/src/lib/tacsim/economy.ts#L4886),
  [TacsimPortModals.svelte:28638](../../web/src/components/TacsimPortModals.svelte#L28638)
- **B-092. Selling from the locker uses the hold's stock for Max, quantity and profit.** (web; since
  [#1918](https://github.com/conclavio/rustmush/pull/1918)) The locker holds 12 t, the hold is empty
  and the bid wants 40 t. Max offers 40 from the locker and the server refuses the sale. If the hold
  has 5 t and the locker 30 t, Max sells only 5. The quantity and profit helpers read the hold even
  when the sell source is the locker. The commands were reproduced in node. Nothing is lost, and the
  All button beside it works. **Fix:** Use one helper that reads the locker or the hold by sell
  source, and never fall back to the full bid quantity.
  [TacsimPortModals.svelte:5156](../../web/src/components/TacsimPortModals.svelte#L5156),
  [TacsimPortModals.svelte:5133](../../web/src/components/TacsimPortModals.svelte#L5133),
  [TacsimPortModals.svelte:7363](../../web/src/components/TacsimPortModals.svelte#L7363)
- **B-093. Rate, File and Update in the mind workshop use revision 1 unless the box is edited.**
  (web; since [#1954](https://github.com/conclavio/rustmush/pull/1954)) A player with a mind at
  revision 4 clicks File Revision, and the client sends `@mind/file <name>@1`. The revision box starts
  at 1, so the code that reads the current revision never runs until the box is emptied. File and
  Update succeed only if revision 1 was already rated. The box and the Rate button do show 1, but the
  File and Update labels do not. Read in code, not run. **Fix:** Start the box empty with the detected
  revision as its placeholder, and put the revision in the File and Update labels.
  [TacsimPortModals.svelte:1128](../../web/src/components/TacsimPortModals.svelte#L1128),
  [TacsimPortModals.svelte:1924](../../web/src/components/TacsimPortModals.svelte#L1924),
  [TacsimPortModals.svelte:11322](../../web/src/components/TacsimPortModals.svelte#L11322)
- **B-094. A salvage authorization typed as a duration is accepted already expired, or refused with
  no reason.** (web, server; since [#1926](https://github.com/conclavio/rustmush/pull/1926)) The web
  field says "Until sec (opt)", so a player types 86400 for one day. The server reads an absolute
  time. For a site block it stores a grant that has already expired and reports it sent. For a hull it
  refuses without a useful reason. The web sends the `go` form directly, which skips the preview. The
  server grammar is older; the web field is new. Read in code, not run. **Fix:** Ask for a duration
  and add the current time, or show the resulting date. On the server, refuse a past `until` with a
  clear reason.
  [TacsimPortModals.svelte:8645](../../web/src/components/TacsimPortModals.svelte#L8645),
  [claim.rs:2572](../../crates/tacsim/src/surface/claim.rs#L2572),
  [claim.rs:3457](../../crates/tacsim/src/surface/claim.rs#L3457)
- **B-095. Post Haul for an organization is blocked by the player's own locker and credits.**
  (Unity; since [#1933](https://github.com/conclavio/rustmush/pull/1933)) An officer with an empty
  personal locker fills As org to ship the organization's goods. Post Haul stays disabled, although
  the server would take the goods and fee from the organization. The button follows a check of the
  player's own locker and balance. The click handler skips that check for an organization, but the
  button cannot be clicked. The field also triggers no refresh. Read in code, not run. **Fix:** When
  As org is filled, skip the personal check, enable the button and name the organization's vault and
  account. Refresh when the field changes.
  [TacSimEconomyPanels.cs:10590](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L10590),
  [TacSimEconomyPanels.cs:3568](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L3568),
  [TacSimEconomyPanels.cs:11946](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L11946)
- **B-096. The Unity buy bid offers the ship hold as destination, which the server always refuses.**
  (Unity; since [#1918](https://github.com/conclavio/rustmush/pull/1918)) A player with a docked ship
  and no open Port Locker sees "Into: Hold" and an affordable escrow line, then the server refuses the
  bid. Bulk goods cannot be bid into a governed hold, and all twelve goods in the list are bulk. A
  player with an open locker meets this only by pressing the toggle. Nothing is escrowed. Read in
  client and server code, not run. **Fix:** Offer only the Port Locker for these goods, and disable
  the button with a hint to open one when there is none.
  [TacSimEconomyPanels.cs:6864](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L6864),
  [TacSimEconomyPanels.cs:6898](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L6898),
  [seller.rs:771](../../crates/mush-market/src/seller.rs#L771)
- **B-097. The Unity price-history strip compares local prices with another port's average.**
  (Unity; since [#1920](https://github.com/conclavio/rustmush/pull/1920)) A player at Ceres loads the
  metals history for Stickney. The strip divides the Ceres price by the Stickney average and shows the
  result as "vs 24w", so a normal price can look like a bargain. The code checks only that some
  history rows exist. It stores no venue, and the server's heading says "here" for a remote port too.
  Read in code, not run. **Fix:** Store the good and venue with the loaded history, compare only when
  both match the local board, and show the venue.
  [TacSimEconomyPanels.cs:10610](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L10610),
  [TacSimEconomyPanels.cs:11339](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L11339),
  [TacSimEconomyPanels.cs:11350](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L11350)
- **B-098. The Unity fleet card says Fleet Ready at 100% when the bay was never inspected.** (Unity;
  since [#1982](https://github.com/conclavio/rustmush/pull/1982)) The card reads 100% Fleet Ready
  before `+bay` has been run. After `+bay` shows damage, clicking any other command turns it back to
  ready, with nothing repaired. Each command clears the tab's lines, and the card is rebuilt from
  those lines. The score starts at 100 and never subtracts for a missing bay report. The inspected
  flag is stored but not shown. Read in code, not run. **Fix:** Keep the last parsed report of each
  kind with its age, and show "not inspected" instead of a score when it is missing.
  [TacSimEconomyParsers.cs:15775](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L15775),
  [TacSimEconomyParsers.cs:15742](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L15742),
  [TacSimHudController.cs:11312](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimHudController.cs#L11312)
- **B-099. The Unity Industry cards sit in a 150-pixel window that barely moves with the wheel.**
  (Unity; since [#1354](https://github.com/conclavio/rustmush/pull/1354)) With the advisor open, about
  600 cards share a window 150 pixels tall. The scroll view never sets its wheel speed, so one notch
  moves about one pixel. The layout also ignores the row heights and falls back to 100 pixels each,
  about 62,000 pixels in all. Dragging still works. The catalog panel uses the same helper. This was
  worked out from the layout code and Unity's defaults, not seen on screen. **Fix:** Let the layout
  control row height, set the scroll speed used by the other panels, and give the advisor cards a
  full-height view.
  [TacSimEconomyPanels.cs:13504](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L13504),
  [TacSimEconomyPanels.cs:13521](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L13521),
  [TacSimEconomyPanels.cs:29107](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L29107)
- **B-100. Unity salvage Retrieve and Authorize lose the typed values, so Confirm sends nothing.**
  (Unity; since [#1926](https://github.com/conclavio/rustmush/pull/1926)) A player types a hull, port
  and fee and clicks RETRIEVE. The preview goes out and the row is redrawn with empty boxes, so the
  confirm click sends nothing and says nothing. The rebuild destroys the cards before it reads the old
  text. Any other server line on the tab also wipes the boxes. The core offer row has the same fault.
  The typed command works. Read in code, not run. **Fix:** Read the text before clearing the cards, or
  keep the form outside the rebuilt area. Store the command at the first click and send that on
  confirm.
  [TacSimEconomyPanels.cs:14515](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L14515),
  [TacSimEconomyPanels.cs:14649](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L14649),
  [TacSimEconomyPanels.cs:14682](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L14682)
- **B-101. TAKE ASK on a shipyard order sends the works command, which the server refuses.** (Unity;
  since [#1913](https://github.com/conclavio/rustmush/pull/1913)) The server lists a yard part to the
  player privately and says to buy again. TAKE ASK then sends `+works/buy` in place of `+yard/buy`,
  and the server finds no such order. The card looks for the yard heading in the current reply, but
  the buy command has just cleared it. The two patterns were run on the server's sentence; the rest
  was read. The Buy Yard Bill box and PAY BILL still work. **Fix:** Remember which front the last buy
  or order command used, or look up the order in the last parsed list.
  [TacSimEconomyPanels.cs:17539](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L17539),
  [TacSimEconomyParsers.cs:1395](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L1395),
  [TacSimHudController.cs:11312](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimHudController.cs#L11312)
- **B-102. FUND ORG and REFIT stay armed after a redraw, so one later click commits.** (Unity; FUND ORG since
  [#1913](https://github.com/conclavio/rustmush/pull/1913), REFIT since
  [#1915](https://github.com/conclavio/rustmush/pull/1915)) A player clicks FUND ORG once and changes
  their mind. The catalog redraws with the normal label, but the button stays armed with no time
  limit. A single later click places a hull order paid by the organization's treasury, with no server
  preview. Changing industry category disarms FUND ORG but not REFIT. FUND ORG needs an officer at
  Stickney with an organization entered. Read in code, not run. **Fix:** Use the shared confirm button
  with its time limit, and have a redraw either disarm it or draw it armed.
  [TacSimEconomyPanels.cs:13480](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L13480),
  [TacSimEconomyPanels.cs:13331](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L13331),
  [TacSimEconomyPanels.cs:13353](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L13353)
- **B-103. The Unity Core Shop card quotes a core but has no button to order it.** (Unity; since
  [#1362](https://github.com/conclavio/rustmush/pull/1362)) A player clicks CLASS I and sees the price
  and hours, but the card has no order button. The server needs `+core/buy I go`. The only ORDER
  button is on the advisor cards, which are drawn only when the Smelt/Routes view is open, and it
  works there once a quote has been read. Typing the command also works. Read in code, not run.
  **Fix:** When a quote is parsed, show a confirm button in the shop card that sends `+core/buy
  <class> go`.
  [TacSimEconomyPanels.cs:17879](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L17879),
  [TacSimEconomyPanels.cs:17874](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L17874),
  [TacSimEconomyPanels.cs:19845](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L19845)
- **B-104. The Unity bay desk never warns that a replacement part is out of stock.** (Unity; since
  [#1915](https://github.com/conclavio/rustmush/pull/1915)) A hull needs a part the workshop does not
  stock. The server says so under the job, but the client shows no NO_PART note and the job looks
  ready to order. The order is then refused. The pattern expects a sentence starting "No", which the
  server never prints. "That workshop keeps no stores." is missed too. Reproduced by running the
  pattern on the server's sentence. The client tests use invented wording. **Fix:** Match the server's
  two sentences and build the test fixtures from the server's text. The web parser needs the same
  change.
  [TacSimEconomyParsers.cs:3156](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L3156),
  [TacSimEconomyParsers.cs:3338](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L3338),
  [TacSimEconomyPanels.cs:17673](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L17673)
- **B-105. The round-trip trade planner uses fixed flight times and fuel that do not match the
  drive.** (web, Unity; since [#1964](https://github.com/conclavio/rustmush/pull/1964)) Ceres to
  Stickney and back is shown as 24 days and 24 t of propellant. The server's formulas give a Dray
  about 6 to 10 days and 72 to 123 t. Fuel is understated and time overstated, so profit and ranking
  are wrong and a losing trip can look profitable. The client uses a fixed table. The web planner was
  run in node; the server figures were worked out from its formulas. **Fix:** Take days and burn from
  the server's own plan, show unknown when there is none, and remove the table.
  [economy.ts:14579](../../web/src/lib/tacsim/economy.ts#L14579),
  [economy.ts:14599](../../web/src/lib/tacsim/economy.ts#L14599),
  [TacSimEconomyParsers.cs:12464](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L12464)
- **B-106. The corridor trade advisor ignores hold volume and recommends cargo that does not fit.**
  (web, Unity; since [#1960](https://github.com/conclavio/rustmush/pull/1960)) With yard fittings on
  sale and an empty Dray, the advisor recommends 100 units and a 12,000 cr profit. Only 52 fit, for
  6,240 cr. It limits the quantity by mass, book depth and credits, but not volume, so bulky goods
  rise in the ranking. The round-trip planner beside it does apply volume. Reproduced in node for web.
  The Unity formula has the same gap. **Fix:** Use the round-trip planner's quantity limit in the
  advisor, with each good's real mass and volume.
  [economy.ts:13898](../../web/src/lib/tacsim/economy.ts#L13898),
  [economy.ts:14612](../../web/src/lib/tacsim/economy.ts#L14612),
  [TacSimEconomyParsers.cs:11937](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L11937)

### Rule cards (8)

- **B-107. Unity rebuilds the whole Industry tab on every incoming line, which drops bay selections
  and may stall the client.** (Unity; since [#1915](https://github.com/conclavio/rustmush/pull/1915), the
  rule cards since [#1960](https://github.com/conclavio/rustmush/pull/1960))
  While the Industry tab is active, each line that is not room speech destroys and recreates every
  card. A pose in the room therefore clears ticked bay work and an armed order cancel. With
  `Smelt/Routes` open (off by default), the rebuild includes over 600 cards, 510 of them constant rule cards, roughly
  4,900 objects by source count, so one `+works` reply repeats that about 30 times. Read only; the
  stall was not measured. **Fix:** Mark the tab dirty and rebuild at most once per frame, and only
  when parsed data changed. Build the constant cards once, and keep selections and armed confirms
  across rebuilds.
  [TacSimEconomyPanels.cs:14990](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L14990),
  [TacSimHudController.cs:11334](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimHudController.cs#L11334),
  [TacSimEconomyPanels.cs:11249](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L11249)
- **B-108. Kirkwood cards quote a transit duty that nobody levies on a fresh world, and get the
  amount wrong.** (web, Unity; since [#2025](https://github.com/conclavio/rustmush/pull/2025)) The
  interdiction card tells a pilot with an empty hold that the direct route saves 50 cr of duty. In
  shipped content the Co-op holds Kirkwood and only the Republic levies duty, so it is 0. Under
  Republic hold, 80 t of carbon feedstock would show 576 cr, not 400: the client uses its own price
  table. The web card was run in node, the server read. **Fix:** Show the duty only when the current
  holder's terms carry one, sent by the server. Value cargo at the catalog reference, skip consumables
  and show 0 for an empty hold. [economy.ts:27126](../../web/src/lib/tacsim/economy.ts#L27126),
  [economy.ts:27214](../../web/src/lib/tacsim/economy.ts#L27214),
  [economy.ts:37811](../../web/src/lib/tacsim/economy.ts#L37811)
- **B-109. Synodic reach cards say standing bids hold until expiry; the server can re-price house
  bids every IC week.** (web, Unity; since [#2093](https://github.com/conclavio/rustmush/pull/2093))
  The card says bids re-price only when re-posted on expiry. Since doc 48 EX.8 the port moves a
  standing house bid each IC week as its stock changes, by up to 5% a step. A pilot who flies days
  toward a quoted bid can be paid less. An open quote goes stale when its listing is re-priced;
  accepted sales keep their price. The card text was run in node, the server read. **Fix:** Describe
  the weekly stock step, the reach premium and the cap below the local ask, and say that standing bids
  move. Correct both cards on both clients.
  [economy.ts:36543](../../web/src/lib/tacsim/economy.ts#L36543),
  [economy.ts:33423](../../web/src/lib/tacsim/economy.ts#L33423),
  [TacSimEconomyParsers.cs:26808](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L26808)
- **B-110. Tow card states a 2.0x mass limit and 10 m reach; recovery rigs tow 3x or more and couple
  at 15 m.** (web, Unity; since [#2294](https://github.com/conclavio/rustmush/pull/2294)) The card
  gives library defaults as the rule. The leased tender and wrecker tow three times their mass, the
  Tycho crawler has an authored 400 t cap, and the tow command reaches 15 m. A player with a tender
  may leave a casualty at 2.5 times the rig's mass that the server would let them tow. The 2.0x figure
  is right for standard rigs. The card was run in node, the server read. **Fix:** State the limits by
  rig type and the 15 m reach, or drop the card and point to the `+tv` tow preview, which shows the
  real numbers. [economy.ts:55225](../../web/src/lib/tacsim/economy.ts#L55225),
  [economy.ts:55227](../../web/src/lib/tacsim/economy.ts#L55227),
  [TacSimEconomyParsers.cs:33478](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L33478)
- **B-111. Field engineering card gives the wrong reach and patch cost, and a power resupply that
  does not exist.** (web, Unity; since [#2294](https://github.com/conclavio/rustmush/pull/2294)) The
  card says a tender reaches 10 m, patches for 25 kg a point and resupplies charge. The shipped tender
  reaches 15 m. A stabilize order draws alloys and fittings by the damaged design's own mass, so 25 kg
  a point can fall short. Tenders hold no charge. Only the 10 kg unjam figure is right. The card was
  run in node, the server read. **Fix:** Give the 15 m reach, the 10 kg unjam and the design's own
  alloy and fitting draw, and say tenders rearm munitions only. Name the `+tv` unjam, stabilize and
  rearm acts. [economy.ts:55163](../../web/src/lib/tacsim/economy.ts#L55163),
  [economy.ts:55165](../../web/src/lib/tacsim/economy.ts#L55165),
  [TacSimEconomyParsers.cs:33456](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L33456)
- **B-112. Ore survey card calls a 10-year ceiling the standard claim term; a player's claim runs
  168 IC days.** (web, Unity; since [#2319](https://github.com/conclavio/rustmush/pull/2319)) The card
  quotes the most a non-staff filer may request in the industry library. The game's `+claim` runs 168
  IC days, seven real days, needs 50 t worked to renew, and allows two live claims per account, not
  eight. A player who trusts the card can lose a claim after a week, then may not restake that block
  for another 168 IC days. The card was run in node, the server read. **Fix:** Replace the figures
  with the `+claim` rules: 168 IC days, the renewal floor, two per account and the cooling term. Point
  a button at `+claim/list`. [economy.ts:58607](../../web/src/lib/tacsim/economy.ts#L58607),
  [TacSimEconomyParsers.cs:34718](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L34718),
  [tenure.rs:21](../../crates/tacsim/src/surface/tenure.rs#L21)
- **B-113. Extraction rights card says mining needs a live claim; commons and unclaimed open ground
  need none.** (web, Unity; since [#2289](https://github.com/conclavio/rustmush/pull/2289)) The card
  says extraction always needs a live claim, a license and ore left in the deposit. The rig mining
  that players use needs the license, but no claim on commons or on open ground nobody has claimed. A
  new miner may pay a stake and a term fee before drilling ground the server would let them work. The
  card was run in node, the server read. **Fix:** Describe the surface rule: a license always, and a
  claim only where the block is held or someone else has a live claim on it.
  [economy.ts:54513](../../web/src/lib/tacsim/economy.ts#L54513),
  [TacSimEconomyParsers.cs:33221](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L33221),
  [commands.rs:1718](../../crates/tacsim/src/surface/act/commands.rs#L1718)
- **B-114. Three bay cards describe the industry refit protocol, but their Bay and Bay Quote buttons
  run another system.** (web, Unity; since [#2287](https://github.com/conclavio/rustmush/pull/2287))
  One card promises a 300 s offer beside a `Bay Quote` button that sends `+bay/quote ship`. That
  command is a plain read and locks nothing. The other two cards describe part custody and component
  swaps from the same industry refit code. No player command submits those actions; in the TacSim
  crate only a test does. `+bay` prices by tariff and draws parts from the carrier's hold. Read only.
  **Fix:** Rewrite the three cards from the rules behind `+bay`, or remove them until the industry
  refit has a player command. [economy.ts:58677](../../web/src/lib/tacsim/economy.ts#L58677),
  [TacsimPortModals.svelte:25950](../../web/src/components/TacsimPortModals.svelte#L25950),
  [TacsimPortModals.svelte:24390](../../web/src/components/TacsimPortModals.svelte#L24390)

### Space, arena and replays (10)

- **B-115. Web and terminal pilots cannot fire on a neutral contact from the controls, although the
  server accepts the shot.** (web, terminal; since
  [#1614](https://github.com/conclavio/rustmush/pull/1614)) In an IC field a classified stranger reads
  `neutral` by default. With one locked, `g` and the mount keys do nothing and give no reason, and the
  web fire buttons are disabled. The guard is deliberate, but the server never refuses a shot by
  relation. Workarounds: type `FIRE ALL`, or have the party leader mark the party Hostile. The web
  relation test was run in node; the rest was read. **Fix:** Warn instead of blocking, or ask for a
  second press on a neutral or friendly lock. If a hard client block is wanted, print the reason on
  the key path and record the ruling beside Q-CF-9.
  [PictureView.svelte:364](../../web/src/components/PictureView.svelte#L364),
  [CockpitScreen.svelte:184](../../web/src/components/CockpitScreen.svelte#L184),
  [pixel.rs:2336](../../crates/mush-net-ssh/src/tui/pixel.rs#L2336)
- **B-116. The web customs banner vanishes while the ship is not cleared, stays after clearance, and
  appears for raiders.** (web; since [#1395](https://github.com/conclavio/rustmush/pull/1395)) The
  banner state is guessed from words in the server's lines. `not cleared` contains `cleared`, so a
  failed ruling or an uncollected fine hides the banner. `customs clearance granted` matches no
  resolved word, so the banner stays until the bubble closes. Any line with `interdict` counts as
  customs, so a raider ambush is labeled Customs Picket. The lower Submit and Run Picket buttons stay
  available. The parser was run in node. **Fix:** Publish the picket status in `space.cockpit` and
  drive the banner from it. Until then, match the `[PICKET]` tag, treat `not cleared` as active and
  `clearance granted` as resolved. [space-fire.ts:2492](../../web/src/lib/tacsim/space-fire.ts#L2492),
  [space-fire.ts:2523](../../web/src/lib/tacsim/space-fire.ts#L2523),
  [TacsimSceneDeck.svelte:3394](../../web/src/components/TacsimSceneDeck.svelte#L3394)
- **B-117. The web engagement scorecard counts point defense toggles as intercepts and an approach
  to a wreck as a hit.** (web; since [#1436](https://github.com/conclavio/rustmush/pull/1436)) Toggle
  point defense twice, then order an approach to a wreck. The scorecard reads `1 Hit · 2 PDC` and a
  kill marker flashes, although nothing was fired. The parser matches `pdc auto-intercept` and
  `disabled derelict` in ordinary order lines. A search found no server line for a real torpedo hit,
  slug hit or intercept, so these two counts are only ever wrong. Fired and Salvo counts are right.
  Run in node. **Fix:** Exclude mode toggles and approach orders from the pdc and impact kinds. Send
  the kernel's hit and intercept events as structured rows and count those.
  [space-fire.ts:4158](../../web/src/lib/tacsim/space-fire.ts#L4158),
  [space-fire.ts:2434](../../web/src/lib/tacsim/space-fire.ts#L2434),
  [space-fire.ts:2472](../../web/src/lib/tacsim/space-fire.ts#L2472). **Since CL.8c** the server sends the
  results as rows of `space.cockpit`, and the tallies count those and no line of text.
- **B-118. The web docking time readout stays at 60.0s left until the server aborts the approach.**
  (web; since [#1587](https://github.com/conclavio/rustmush/pull/1587)) The docking display subtracts
  `frames_stepped` from `max_frames`, but the docking feed never carries `frames_stepped`. The local
  stepper returns it beside the feed, and the web keeps only the feed. The pilot sees `60.0s left` in
  the normal color until the server's 60 second wall deadline ends the approach and spends 15 kg of
  propellant. A unit test expects the frozen 60. Run in node with three poses; the deadline was read.
  **Fix:** Publish the session's wall start or deadline in the docking feed and count down from it.
  Merging `frames_stepped` alone would still show nearly 60 s, because the web steps one frame per key
  press. [space-fire.ts:2658](../../web/src/lib/tacsim/space-fire.ts#L2658),
  [PictureView.svelte:229](../../web/src/components/PictureView.svelte#L229),
  [PictureView.svelte:1689](../../web/src/components/PictureView.svelte#L1689)
- **B-119. Copy AAR on a web replay pairs the final result with the score at the current scrub
  position.** (web; since [#1438](https://github.com/conclavio/rustmush/pull/1438)) A replay opens on
  its first keyframe. Click Copy AAR without scrubbing and the text gives the match's final outcome
  beside a score of no hits and no wrecks. The report uses the scorecard up to the cursor and gives no
  time. The strip on screen is correct. In node, the replay fixture gave `0/0 hits` and 0 wrecks at
  the start, and `1/2 hits` and 1 wreck at the end. **Fix:** Build the copied report from
  `computeReplayScorecard(doc, doc.end_ms)` and keep the on-screen strip at the cursor.
  [ReplayScreen.svelte:285](../../web/src/components/ReplayScreen.svelte#L285),
  [ReplayScreen.svelte:316](../../web/src/components/ReplayScreen.svelte#L316),
  [replay.ts:1157](../../web/src/lib/replay.ts#L1157)
- **B-120. Watch Replay on the web wreck debrief appears only while the match is running, when the
  server refuses it.** (web; since [#1396](https://github.com/conclavio/rustmush/pull/1396)) The
  debrief card shows while the pilot sits in a wreck, so the match has not ended. Watch Replay then
  answers `Match 12 is still running.` When the match ends, the server takes the seat back and the
  card goes away with its button. In an IC field, `SIM` is refused outside the simulator center.
  Replays stay reachable through `SIM HISTORY` and the lobby chips. Read only. **Fix:** Remove the
  button from the in-seat debrief. Offer it on the simulator lobby panel or on an after-match card
  once the match has ended.
  [CockpitScreen.svelte:1406](../../web/src/components/CockpitScreen.svelte#L1406),
  [CockpitScreen.svelte:466](../../web/src/components/CockpitScreen.svelte#L466),
  [replay.rs:1742](../../crates/tacsim/src/match_/replay.rs#L1742)
- **B-121. Rescan Target and Scan Unid on the web cockpit cannot refresh or identify a contact.**
  (web; since [#1421](https://github.com/conclavio/rustmush/pull/1421)) The Stale Target Plot alert
  offers `SCAN` as Rescan Target, but the server's `SCAN` only prints the reading it already holds, so
  the plot stays stale. The Scan Unid button picks contacts that are unclassified or have no reading.
  The server answers those with `X2 is not identified yet; there is nothing to read.` or a line
  telling the pilot to close the range. The picker was run in node; the server was read. **Fix:** Drop
  the scan action from both advisories. Tell the pilot to close the range, or offer a drive or heading
  order toward the contact's last cell.
  [groundCombatTactics.ts:1173](../../web/src/lib/tacsim/groundCombatTactics.ts#L1173),
  [groundCombatTactics.ts:1801](../../web/src/lib/tacsim/groundCombatTactics.ts#L1801),
  [CockpitScreen.svelte:2539](../../web/src/components/CockpitScreen.svelte#L2539)
- **B-122. The web objective readout says the unit is off the point while the server counts it as
  holding.** (web; since [#1405](https://github.com/conclavio/rustmush/pull/1405)) In a hold match the
  server counts any unit inside a square around the objective. The web tests a circle of the same
  radius. In the corners of the square, the panel and the gunner visor show a range and bearing
  instead of `On Point`, so a pilot may drive off a spot that counts. In node, a unit at 25,25 with
  the objective at 30,30 read `Obj K: 71m @ 045°`. **Fix:** Use `Math.max(Math.abs(dx), Math.abs(dy))
  <= radius_cells` for the on-point test and keep the straight-line distance for the range text.
  [groundCombatTactics.ts:1323](../../web/src/lib/tacsim/groundCombatTactics.ts#L1323),
  [state.rs:926](../../crates/tacsim/src/arena/state.rs#L926),
  [state.rs:903](../../crates/tacsim/src/arena/state.rs#L903)
- **B-123. Launching your own torpedo in Unity sounds the red alert and shows INCOMING TORPEDO.**
  (Unity; since [#1388](https://github.com/conclavio/rustmush/pull/1388)) Launch a torpedo with
  nothing inbound. The next holotank frame carries it as a friendly shot, the red alert klaxon plays,
  and the callout reads `INCOMING TORPEDO (1)`. An ally's launch does the same. The handler compares
  the count of all torpedo markers, outbound ones included. A separate incoming count exists and the
  overlays already use it. Read only. **Fix:** Compare and print `SpaceStage.IncomingTorpedoCount`
  instead of `LiveTorpedoCount`.
  [TacSimGameCoordinator.cs:6978](../../unity/Assets/_TacSim/Scripts/Runtime/Core/TacSimGameCoordinator.cs#L6978),
  [SpaceFlightController.cs:213](../../unity/Assets/_TacSim/Scripts/Runtime/Space/SpaceFlightController.cs#L213),
  [SpaceFlightController.cs:2999](../../unity/Assets/_TacSim/Scripts/Runtime/Space/SpaceFlightController.cs#L2999)
- **B-124. The Unity star chart autopilot button can name one belt and send the ship to another.**
  (Unity; since [#1730](https://github.com/conclavio/rustmush/pull/1730)) With the ship undocked and
  no port voyage, select a belt that is not first in the list, then click a planet or route. The
  button still names that belt. Clicking it flies to the first belt in the list and burns propellant.
  Selecting a body clears the belt choice without redrawing the button, and the click recomputes the
  target from the first row. The next trade or quest update corrects it. Read only. **Fix:** Refresh
  the sidebar and the autopilot button in `SelectBody`, and send the command that was captured when
  the label was drawn.
  [TacSimSolarSystemMap.cs:1335](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimSolarSystemMap.cs#L1335),
  [TacSimSolarSystemMap.cs:684](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimSolarSystemMap.cs#L684),
  [TacSimSolarSystemMap.cs:1180](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimSolarSystemMap.cs#L1180)

### Other desks, the HUD shell and tests (11)

- **B-125. World modal: `Check Fee & Apply` for the end-user registry usually never shows its
  `Confirm Registration` button.** (web; since
  [#1924](https://github.com/conclavio/rustmush/pull/1924)) The server prints the fee preview, but the
  modal does not arm the confirm step. The reply classifier matches `+enduser` in the `+core` branch
  first, so the later branch that feeds this desk is dead code. It works only within 6 seconds of the
  tab's own `+record` or `+jobs` query. Workaround: use the core desk card, or type `+enduser/apply
  go`. Checked by running the store code in node. **Fix:** Give `+enduser` one branch that feeds the
  core desk, the compliance desk and the account standing parser. Add a test that every parser family
  can be reached from its own verbs.
  [tacsim.svelte.ts:462](../../web/src/lib/stores/tacsim.svelte.ts#L462),
  [tacsim.svelte.ts:486](../../web/src/lib/stores/tacsim.svelte.ts#L486),
  [tacsim.svelte.ts:1573](../../web/src/lib/stores/tacsim.svelte.ts#L1573)
- **B-126. Unity: an avatar picked at login or by preset is reset to Trooper Female by the next
  server avatar frame.** (Unity; since [#1890](https://github.com/conclavio/rustmush/pull/1890)) The
  login picker and the preset buttons save the look only on the client. The server sends a null
  `self_avatar` for a character that never ran `+avatar/set`. Unity reads that null as a reset and
  deletes the saved look. The feed is requested again on every room view, which also overwrites
  unsaved edits. Workaround: press Save on the character sheet. The effect is cosmetic. Read only, not
  run. **Fix:** On a null in a keyframe, keep the local look and send it once with `+avatar/set`.
  Reset only after an explicit reset, and do not overwrite unsaved edits. Check the same null handling
  in the web store.
  [TacSimGameCoordinator.cs:6759](../../unity/Assets/_TacSim/Scripts/Runtime/Core/TacSimGameCoordinator.cs#L6759),
  [TacSimGameCoordinator.cs:3443](../../unity/Assets/_TacSim/Scripts/Runtime/Core/TacSimGameCoordinator.cs#L3443),
  [TacSimGameCoordinator.cs:706](../../unity/Assets/_TacSim/Scripts/Runtime/Core/TacSimGameCoordinator.cs#L706)
- **B-127. One click on `Smelt & Route Advisor` stalls the page and adds about 300,000 characters of
  text.** (web; since [#1960](https://github.com/conclavio/rustmush/pull/1960)) The panel is one block
  that mounts every advisor card at once: a few live trade cards and 510 static rules cards,
  with no search, paging or topics. In vitest with jsdom the click took 827 to 975 ms and the page
  grew to 7,693 nodes. Each trade update then took about 115 ms. Real browser times will differ. The
  desks below the panel are pushed far down. The panel is closed by default. **Fix:** Keep only the
  live trade cards in this panel. Move the static rules text to a searchable help page that mounts one
  topic at a time.
  [TacsimPortModals.svelte:12165](../../web/src/components/TacsimPortModals.svelte#L12165),
  [TacsimPortModals.svelte:9563](../../web/src/components/TacsimPortModals.svelte#L9563),
  [TacsimPortModals.svelte:3471](../../web/src/components/TacsimPortModals.svelte#L3471)
- **B-128. Any text line that mentions docking clears the web bridge's autopilot, free-flight, clamp
  and tally state.** (web; since [#1503](https://github.com/conclavio/rustmush/pull/1503)) In free
  flight, a notice that another of the player's ships docked, or a `+ship` list, resets the bridge
  display. The server state has not changed. The burn buttons then send the wrong command for free
  flight. The cause is a loose text match that never checks the ship name. Lines about the player's
  own ship that only mention docking also match. Checked by running the store code in node. **Fix:**
  Take these resets from the `port.trade` and space feeds, which name the hull. If text stays, match
  the exact server templates and compare the ship name.
  [tacsim.svelte.ts:1738](../../web/src/lib/stores/tacsim.svelte.ts#L1738),
  [tacsim.svelte.ts:1743](../../web/src/lib/stores/tacsim.svelte.ts#L1743),
  [voyage.rs:334](../../crates/tacsim/src/port/voyage.rs#L334)
- **B-129. World Affairs `Accept` on an operation haul or escort never accepts the job.** (web,
  Unity; since [#1367](https://github.com/conclavio/rustmush/pull/1367)) The button sends
  `+haul/accept 81` or `+escort/accept 82 with=#91` without the closing `go`. The server answers with
  a preview and forms no contract, however often the player clicks. Unity sends the same text, and
  unit tests in both clients expect the wrong form. This work is listed only during an Isidis
  operation. Workaround: use the job board, or type the command with `go`. The web builder was run in
  node; Unity was read only. **Fix:** Make the first click send the preview and the second click send
  the command with ` go`, in both clients. Correct the unit tests.
  [worldAffairs.ts:183](../../web/src/lib/tacsim/worldAffairs.ts#L183),
  [TacsimWorldModal.svelte:265](../../web/src/components/TacsimWorldModal.svelte#L265),
  [TacSimWorldAffairsParser.cs:263](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimWorldAffairsParser.cs#L263)
- **B-130. Quarry `+Plan` accepts scanned field names, and one of them makes the server refuse the
  whole plan.** (web; since [#1927](https://github.com/conclavio/rustmush/pull/1927)) The button is on
  every reading row, both sounded pockets (`C117`) and scanned fields (`C-NW`). Queue one of each and
  Run Plan puts `+tv/1 plan C117,C-NW go` in the composer. The server takes only blocks and pockets,
  so it answers with the usage line and files nothing. The existing address check is not used here.
  The queue also survives a change of rig or site. The command builder was run in node. **Fix:** Check
  addresses in `togglePlanTarget` and in the command builder, and hide `+Plan` on field rows. Clear
  the queue when the rig or site changes.
  [QuarryScreen.svelte:819](../../web/src/components/QuarryScreen.svelte#L819),
  [QuarryScreen.svelte:1845](../../web/src/components/QuarryScreen.svelte#L1845),
  [economy.ts:7322](../../web/src/lib/tacsim/economy.ts#L7322)
- **B-131. The web Squad, World and Avatar desks do not show most server refusals.** (web; since
  [#1366](https://github.com/conclavio/rustmush/pull/1366)) Try to kick a party member without being
  the leader. The desk does not change and shows no message, because the refusal is only in the
  scrollback behind the overlay. The strip that shows recent server lines is drawn only in the branch
  for the older port modals. A few replies that the desks parse, such as the law report and muster
  previews, do appear. Read only, not run. **Fix:** Move the recent server lines strip into a shared
  footer that every modal branch draws.
  [TacsimPortModals.svelte:34067](../../web/src/components/TacsimPortModals.svelte#L34067),
  [TacsimPortModals.svelte:5346](../../web/src/components/TacsimPortModals.svelte#L5346),
  [TacsimPortModals.svelte:5360](../../web/src/components/TacsimPortModals.svelte#L5360)
- **B-132. Unity `LOAD PLAN` shows no confirm state, so a second click files a buy and a departure
  without warning.** (Unity; since [#1920](https://github.com/conclavio/rustmush/pull/1920)) The first
  click on a trade spread arms the plan, but the label stays `LOAD PLAN`. A second click files the
  buy, depart and sell orders. The redraw is skipped because the listings signature does not include
  the armed plan. The armed state has no time limit and survives closing the window, so one click much
  later can also file the plan. Read only, not run. **Fix:** Add the armed plan to the listings
  signature, or clear the signature before the redraw. Disarm on tab change, on close and after a few
  seconds.
  [TacSimHudController.cs:9731](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimHudController.cs#L9731),
  [TacSimHudController.cs:8964](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimHudController.cs#L8964),
  [TacSimHudController.cs:8516](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimHudController.cs#L8516)
- **B-133. Unity one-click trade loops ignore where the filed sailing plan ends, so the buy can run
  at the wrong port.** (Unity; since [#1361](https://github.com/conclavio/rustmush/pull/1361)) Click
  Queue Top Loop twice while docked. The second loop's buy runs after the first loop's departure, at
  the other port, with the first port's price cap. The usual result is a held plan, not a bad
  purchase. `QUEUE LOOP`, `QUEUE ROUND-TRIP` and `LOAD PLAN` have the same gap. Only the backhaul
  button works out where the plan ends. Read only, not run. **Fix:** Route all five buttons through
  one helper that finds the plan's last port, then adds a departure leg or refuses with a message.
  [TacSimHudController.cs:10614](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimHudController.cs#L10614),
  [TacSimHudController.cs:8182](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimHudController.cs#L8182),
  [TacSimHudController.cs:8448](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimHudController.cs#L8448)
- **B-134. Unity shows the wrong auto-fire odds after a restart, because it reads the rule's
  threshold from the wrong place.** (Unity; since
  [#1462](https://github.com/conclavio/rustmush/pull/1462)) A pilot with a rule at 40 percent restarts
  the client. The button says `ODDS >= 60%`, the local default, and the next press sends 80 instead of
  60. The server nests the mount, target and threshold under `rule.condition`, but Unity reads them
  directly on `rule`, so they are always empty. The Unity test uses a flat rule that the server does
  not send. Read only, not run. **Fix:** Read the mount, target and `min_permille` (divided by 10)
  from `rule.condition`. Test against the shared `cockpit_frame.json` fixture.
  [OocArenaController.cs:2587](../../unity/Assets/_TacSim/Scripts/Runtime/Arena/OocArenaController.cs#L2587),
  [TacSimMissionOverlays.cs:10820](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimMissionOverlays.cs#L10820),
  [TacSimMissionOverlays.cs:10710](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimMissionOverlays.cs#L10710)
- **B-135. Every web visitor downloads the staff Content Studio and all advisor code before the
  login form appears.** (web, studio) The main script grew from about 1.33 MB to 6.89 MB in the review
  period. Nothing in the web client loads on demand, and neither the game server nor the Caddy file
  compresses it. The cost falls on the first visit and after each deploy, because the files are
  cached. Sizes come from a scratch bundler run, not the project's own build, so exact bytes will
  differ. **Fix:** Load the Content Studio and the advisor panel on demand. Turn on compression in
  Caddy, and add a bundle size limit to the CI web job. [App.svelte:5](../../web/src/App.svelte#L5),
  [vite.config.ts:29](../../web/vite.config.ts#L29), [Caddyfile:33](../../deploy/caddy/Caddyfile#L33)

### The terminal client (11)

- **B-136. The sailing queue line in the port drawer keeps deleted orders after the plan is listed
  again.** (terminal; since [#1722](https://github.com/conclavio/rustmush/pull/1722)) A plan has three
  orders. The player deletes order 2 and lists the plan again, and the drawer still says three legs.
  If order 1 was deleted, it is still named as the first leg. The parser resets only on lines that
  start with `Sailing plan` or `Orders for`, but the server's header reads `The <name>'s sailing plan
  (...)`. It also ignores the struck notice. Old rows last until they leave the drawer log. **Fix:**
  Reset on a line containing `'s sailing plan (` and drop the row on the struck notice. Build the test
  fixture from the server's real listing.
  [trade_desk.rs:1115](../../crates/mush-net-ssh/src/tui/trade_desk.rs#L1115),
  [port_walk.rs:9394](../../crates/mush-net-ssh/src/tui/port_walk.rs#L9394),
  [orders.rs:1140](../../crates/tacsim/src/port/orders.rs#L1140)
- **B-137. Outside a combat bubble the EMCON cycle key can only order Combat, the loudest posture.**
  (terminal, web, server; since [#1722](https://github.com/conclavio/rustmush/pull/1722)) A pilot in
  free flight presses `k` several times to go quiet. Every press sends `+helm/emcon combat`, and the
  panel still reads STD. The server's feed outside a bubble always says STD, so the next posture is
  always Combat. The order is stored and applied to the ship when a bubble opens. The web K key does
  the same. Typing `+helm/emcon ghost` works. The fixed STD is older; the cycle keys are new. **Fix:**
  Send the hull's standing posture order in the feed used outside a bubble. Until then the clients
  should cycle from the last posture they ordered.
  [commands.rs:1426](../../crates/tacsim/src/space/commands.rs#L1426),
  [pixel.rs:2079](../../crates/mush-net-ssh/src/tui/pixel.rs#L2079),
  [space_tactics.rs:889](../../crates/mush-net-ssh/src/tui/space_tactics.rs#L889)
- **B-138. Palette entries that promise several orders, such as Silent Running, fill in only the
  first one.** (terminal; since [#1872](https://github.com/conclavio/rustmush/pull/1872)) The pilot
  picks 'Doctrine: Silent Running', whose detail reads `+helm/emcon ghost ; +helm/thrust 0`, and
  presses Enter on the filled line. Only the EMCON order goes out, so the drive keeps burning. Battle
  Stations, Alpha Strike, Safe Volley, Evade Break and the Ambush and Assault stances also lose every
  order after the first. The change from sending to prefilling was deliberate, but the rest of the
  sequence is dropped without a message. **Fix:** Keep the whole sequence behind one confirmation and
  then send every order. Otherwise make each entry a single command and correct its label and detail.
  [app.rs:7646](../../crates/mush-net-ssh/src/tui/app.rs#L7646),
  [app.rs:7424](../../crates/mush-net-ssh/src/tui/app.rs#L7424),
  [app.rs:7414](../../crates/mush-net-ssh/src/tui/app.rs#L7414)
- **B-139. On a terminal without graphics, the palette's docking brake and dampener entries do not
  reach the docking session.** (terminal; since
  [#1722](https://github.com/conclavio/rustmush/pull/1722)) A pilot docking on a plain-text terminal
  picks 'Emergency Closure Brake!' and no brake order is sent. The entry replays the `f` key into
  whichever picture is current. Without Kitty or sixel graphics that stays the ground cockpit, so the
  client sends a stray `FIRE HOLD` or `FIRE FREE` instead. The dampener entry replays `x`, which only
  stops the ground throttle and helm. Typing `+helm/dock DOCK CLOSURE REVERSE` works. **Fix:** Call
  the docking session directly, or send the text orders the server already accepts. Test with a
  terminal that has no picture encoder. [app.rs:7732](../../crates/mush-net-ssh/src/tui/app.rs#L7732),
  [app.rs:7736](../../crates/mush-net-ssh/src/tui/app.rs#L7736),
  [app.rs:7248](../../crates/mush-net-ssh/src/tui/app.rs#L7248)
- **B-140. Four Squad & Ops desk rows are always refused by the server, and two of them run each
  time their tab opens.** (terminal; since [#1722](https://github.com/conclavio/rustmush/pull/1722))
  Opening the Log & Law tab sends a bare `+hull/box`, which needs a hull number, so the desk shows a
  usage line and never the black box. Opening Field & Rigs sends `+tv/bay`, which moves a person in or
  out of the bay and is not a status read. It usually answers 'Board your carrier first.' 'Intercept
  Status' and 'Release Intercept' send no traveler and get 'Intercept what?'. The other rows on these
  tabs work. **Fix:** Fill in the player's hull number, use `+tv` for rig status, and make both
  intercept rows prefill only. Check the desk's strings against the server's argument rules in a test.
  [squad_desk.rs:88](../../crates/mush-net-ssh/src/tui/squad_desk.rs#L88),
  [squad_desk.rs:92](../../crates/mush-net-ssh/src/tui/squad_desk.rs#L92),
  [squad_desk.rs:259](../../crates/mush-net-ssh/src/tui/squad_desk.rs#L259)
- **B-141. The quote chip shows the price of one unit as if it were the price of the whole quote.**
  (terminal; since [#1722](https://github.com/conclavio/rustmush/pull/1722)) A quote for 5 units at
  180.00cr, 900.00cr in all, makes a chip that reads 'Accept Quote #42 (180.00 cr)'. The confirm line
  repeats that figure, and confirming spends 900.00cr. The client takes the first price on the
  server's line, which gives quantity, unit price and then total. The label is right only for a single
  unit. The correct total is in the quote line in the scrollback. **Fix:** On a quote line, take the
  price after the equals sign, or read the total from the open quotes in the trade feed. Test with the
  server's real line. [chat_offers.rs:92](../../crates/mush-net-ssh/src/tui/chat_offers.rs#L92),
  [chat_offers.rs:583](../../crates/mush-net-ssh/src/tui/chat_offers.rs#L583),
  [commands.rs:753](../../crates/mush-market/src/commands.rs#L753)
- **B-142. The Sim drawer's replay key opens the oldest match in the history, not the latest.**
  (terminal; since [#1722](https://github.com/conclavio/rustmush/pull/1722)) In the simulator center
  the history lists matches 12, 11 and 3. The drawer then offers `e:replay #3`, and pressing `e` sends
  `SIM REPLAY 3`. The server sends the history one line per event, newest first. The client replaces
  its whole list on each line, so only the last one, the oldest match, is left. The key is right only
  when the history holds one match. Typing `SIM REPLAY 12` avoids the key. **Fix:** Clear the list on
  the history header line and append each row after it, or keep the highest match number.
  [port_walk.rs:3543](../../crates/mush-net-ssh/src/tui/port_walk.rs#L3543),
  [port_walk.rs:6816](../../crates/mush-net-ssh/src/tui/port_walk.rs#L6816),
  [port_walk.rs:10073](../../crates/mush-net-ssh/src/tui/port_walk.rs#L10073)
- **B-143. In an asteroid cluster the match and approach keys never send anything for a rock.**
  (terminal; since [#1722](https://github.com/conclavio/rustmush/pull/1722)) A prospector on the
  bridge canopy sees rocks A, B and C and presses `h` or `y`, which the key line advertises as match
  and approach. Nothing is sent and nothing is said. Both keys need a held lock from the feed's fire
  section. The server sends that section only inside a combat bubble, where a rock cannot be locked.
  Typing `+helm/match A` works. **Fix:** Take the rock from the mining data the server does send, or
  from the nearest rock, and let a key choose between rocks. Replace the invented feed in the unit
  test with the real shape. [pixel.rs:2097](../../crates/mush-net-ssh/src/tui/pixel.rs#L2097),
  [pixel.rs:2105](../../crates/mush-net-ssh/src/tui/pixel.rs#L2105),
  [space_tactics.rs:255](../../crates/mush-net-ssh/src/tui/space_tactics.rs#L255)
- **B-144. The terminal's replay scorecard credits one wreck to several units, or twice to one
  unit.** (terminal; since [#1722](https://github.com/conclavio/rustmush/pull/1722)) A unit hits with
  two mounts in one volley and destroys its target. The report gives it 2 kills beside 1 wreck, and
  any other unit that hit the target within a second also gets a kill. A shot fired more than a second
  before the wreck earns none. The client ignores the killer that the server now records. The web
  client uses it. The copied report uses the wrong score. **Fix:** Read the third element of each
  wreck row and credit exactly one killer per wreck. For older two-element rows, use the web client's
  fallback rule and test vectors. [replay.rs:536](../../crates/mush-net-ssh/src/tui/replay.rs#L536),
  [replay.rs:404](../../crates/mush-net-ssh/src/tui/replay.rs#L404),
  [replay.rs:761](../../crates/tacsim/src/match_/replay.rs#L761)
- **B-145. The terminal's space view treats a disabled ship as working while it still has some hull
  left.** (terminal; since [#1722](https://github.com/conclavio/rustmush/pull/1722)) A ship disabled
  at 43% hull gets no disabled banner. Its lock and fire keys still send orders, and the server
  answers 'This ship is disabled.' The client calls a ship wrecked only when its hull percentage is
  zero. The server sends a separate disabled flag for this case, which the web client reads and the
  terminal does not. Rarely, a working ship under 1% hull reads as wrecked. **Fix:** Decode the
  `disabled` and `hull_status` fields and use them first. Fall back to the hull percentage only when
  the flag is absent. [space_tactics.rs:358](../../crates/mush-net-ssh/src/tui/space_tactics.rs#L358),
  [space_tactics.rs:539](../../crates/mush-net-ssh/src/tui/space_tactics.rs#L539),
  [pixel.rs:2002](../../crates/mush-net-ssh/src/tui/pixel.rs#L2002)
- **B-146. The zoom keys do nothing visible on the holo-tank and in replays.** (terminal; since
  [#1722](https://github.com/conclavio/rustmush/pull/1722)) A player opens the holo-tank and presses
  `=`, which the key line advertises as zoom. The picture does not change, and the ground cockpit's
  overhead view is later found zoomed in. The key writes the zoom slot of the overhead camera, but the
  painter reads the slot of the current cockpit camera, which is first person by default. Replays have
  the same fault. **Fix:** Give the holo-tank and the replay their own zoom slots, and choose the slot
  by picture kind before camera. Test that `=` changes the zoom passed to the holo-tank.
  [pixel.rs:1632](../../crates/mush-net-ssh/src/tui/pixel.rs#L1632),
  [pixel.rs:1425](../../crates/mush-net-ssh/src/tui/pixel.rs#L1425),
  [pixel.rs:2747](../../crates/mush-net-ssh/src/tui/pixel.rs#L2747)

### Content Studio (67)

- **B-147. NPC Studio discards edits to a passenger's fare and deadline and to a crew member's fee
  and wage.** (web, Unity, studio; since [#1790](https://github.com/conclavio/rustmush/pull/1790))
  Staff change a passenger's fare from 30,000 to 90,000, and the pack still says 30,000 with no
  warning. The writer prefers `opening_fare_minor`, which is always set on a loaded passenger, while
  the form edits only `fare_minor`. Deadline, sign-on fee and daily wage have no field in the server's
  format, so the writer drops them. Reproduced in node on shipped packs. The Unity writer has the same
  preference. **Fix:** Bind the form to opening fare, maximum fare and funding. Remove the deadline,
  fee and wage inputs, and update the assist patch reader to the same fields.
  [npc-editor.ts:399](../../web/src/lib/content/npc-editor.ts#L399),
  [npc-editor.ts:378](../../web/src/lib/content/npc-editor.ts#L378),
  [NpcStudio.svelte:1344](../../web/src/components/NpcStudio.svelte#L1344)
- **B-148. Any edit to a technician crew NPC silently changes the hire duty to recovery.** (web,
  Unity, server, studio; since [#1790](https://github.com/conclavio/rustmush/pull/1790)) The game has
  four crew duties, but the editor knows only mining, combat and recovery. It filters out `technician`
  and falls back to `recovery` when nothing is left. The studio's own coverage seeder creates
  technician offers, so a persona edit on a seeded NPC rewrites the offer. Reproduced in node. No
  shipped pack has a technician offer yet. A mixed list loses only the technician duty. **Fix:** Add
  `technician` to the web and Unity duty lists and to the server's assist filter. Keep an unknown duty
  unchanged and report it. [npc-editor.ts:9](../../web/src/lib/content/npc-editor.ts#L9),
  [npc-editor.ts:155](../../web/src/lib/content/npc-editor.ts#L155),
  [npc-editor.ts:382](../../web/src/lib/content/npc-editor.ts#L382)
- **B-149. Editing a quest given by an NPC in its own pack rebinds it to Ceres Freeport, and the
  server refuses the pack.** (web, Unity, studio; since
  [#1689](https://github.com/conclavio/rustmush/pull/1689)) A missing `npc_pack` means the giver is in
  the same pack. Both editors read it as `neighborhood.ceres_freeport` and write that back on any
  edit. Two of the 17 shipped quests are affected: `quest.guide_01_coop_enroll`, given by Maren Halvorsen, and `quest.leila_second_reading`. The
  rewrite was reproduced for both clients; the refusal was read. The web fault is older than the
  review window and the Unity copy is new. On the web, picking the giver again can clear the wrong
  value. **Fix:** Read a missing `npc_pack` as this pack in both editors, and write the key only when
  it names another pack. Treat a missing prerequisite the same way, since the server's default is paid
  passage.
  [TacSimContentStudioModel.cs:2486](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModel.cs#L2486),
  [TacSimContentStudioModel.cs:2577](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModel.cs#L2577),
  [quest-editor.ts:252](../../web/src/lib/content/quest-editor.ts#L252)
- **B-150. Rebalance Givers and the quest healer assign givers the server cannot find, while
  reporting a better grade.** (web, Unity, studio; since
  [#1981](https://github.com/conclavio/rustmush/pull/1981)) Rebalance pairs the new giver with the
  pack of their room, not the pack that defines them. The healer changes the giver and leaves
  `npc_pack` naming the old one. Both move quests to Leila or Maren under a neighborhood that does not
  hold them. Reproduced in node: the grade rose from B to A. The server also refuses to move a
  published quest to another NPC; the refusals were read, not run. **Fix:** Resolve the giver and
  their pack together in one shared helper: room pack for cast NPCs, defining pack for the rest. Leave
  the over-limit case as a warning for the author.
  [quest-npc-graph.ts:668](../../web/src/lib/content/quest-npc-graph.ts#L668),
  [quest-integrity-audit.ts:1130](../../web/src/lib/content/quest-integrity-audit.ts#L1130),
  [quest-integrity-audit.ts:946](../../web/src/lib/content/quest-integrity-audit.ts#L946)
- **B-151. Benchmark opponents in the unit compare and duel tools do not match the shipped units
  they are named after.** (web, Unity, studio; since
  [#1891](https://github.com/conclavio/rustmush/pull/1891)) The typed armor and internals cover only
  the main hull or torso section. The shipped Line Tank shows 2320 armor and 670 internals against
  1050 and 200 for its own benchmark. Heat and several armaments are also wrong. Reproduced in node.
  Verdicts against the default Line Tank stayed correct, but some against the biped, heavy, Dray and
  corvette presets change. Workaround: pick the live catalog unit in the same list. **Fix:** Build
  benchmark opponents from the shipped unit packs with the extractor the edited unit uses, and delete
  the typed tables. [combat-duel-sim.ts:190](../../web/src/lib/content/combat-duel-sim.ts#L190),
  [unit-compare.ts:80](../../web/src/lib/content/unit-compare.ts#L80),
  [combat-duel-sim.ts:807](../../web/src/lib/content/combat-duel-sim.ts#L807)
- **B-152. Auto-Tidy Deck moves every room to the map origin, outside the station hull.** (web,
  Unity, studio; since [#1743](https://github.com/conclavio/rustmush/pull/1743)) The tool packs rooms
  from (0,0), while shipped hulls start near (110,100). On Ceres deck 1 it reports ten rooms arranged
  with zero overlaps, and the pack then has 15 blocking atlas errors. The full healer afterwards
  claims grade A with ten errors left. Reproduced in node on six major stations, using a port of the
  server's rules. The walkability healer also runs it when rooms overlap. The step can be undone.
  **Fix:** Pack inside the structure footprint and refuse when the rooms do not fit. Move each room's
  features and items with it, and set a distance on exits that no longer touch.
  [station-autolayout.ts:90](../../web/src/lib/content/station-autolayout.ts#L90),
  [station-walkability.ts:731](../../web/src/lib/content/station-walkability.ts#L731),
  [station-autolayout.ts:1216](../../web/src/lib/content/station-autolayout.ts#L1216)
- **B-153. Stamp Wing and Duplicate Room place new rooms outside the hull while the release gate
  stays at grade A.** (web, Unity, studio; since
  [#1743](https://github.com/conclavio/rustmush/pull/1743)) A wing starts 10 m past the last room,
  which on the shipped stations is at or beyond the hull edge. Nothing enlarges the hull or checks the
  room budget. All eight templates on three stations broke the atlas rules, and so did 25 of 25
  duplicated rooms. Three templates also link a public room to a restricted one with no lock.
  Reproduced in node against a port of the server's rules. **Fix:** Grow the footprints and room
  budget with the wing, or place it in free hull space and refuse when there is none. Put a staff lock
  on exits into restricted rooms.
  [station-autolayout.ts:154](../../web/src/lib/content/station-autolayout.ts#L154),
  [station-layout-editor.ts:1171](../../web/src/lib/content/station-layout-editor.ts#L1171),
  [station-release-gate.ts:540](../../web/src/lib/content/station-release-gate.ts#L540)
- **B-154. The station release gate says ready for packs that the atlas validator refuses.** (web,
  Unity, studio; since [#2062](https://github.com/conclavio/rustmush/pull/2062)) The gate needs only
  zero client errors and a score of 75. The client has no check for rooms outside the hull, room
  budget, unlocked entry to restricted rooms, exit mode, or a feature whose room is gone. Room overlap
  is only a warning, though the server treats it as an error. Tidied and stamped stations reported
  grade A with 3 to 15 atlas errors. Reproduced in node against a port of the server's rules. **Fix:**
  Take blocking findings from the server Check once it runs the atlas validator. Until then, add the
  missing rules and make overlap an error.
  [station-release-gate.ts:540](../../web/src/lib/content/station-release-gate.ts#L540),
  [station-release-gate.ts:377](../../web/src/lib/content/station-release-gate.ts#L377),
  [station-layout-editor.ts:688](../../web/src/lib/content/station-layout-editor.ts#L688)
- **B-155. Deleting a room leaves its counter and NPCs behind, and the studio neither reports nor
  shows the orphaned feature.** (web, Unity, studio; since
  [#1695](https://github.com/conclavio/rustmush/pull/1695)) Delete the Exchange Hall at Ceres: the
  room and its exits go, but `feature.counter_c07` still names the missing room. The client shows 0
  errors, while the atlas validator treats this as blocking. The orphan can be removed only in raw
  JSON. The full healer then recreates the hall outside the hull with a 103 m door and reports grade
  A. Reproduced in node. 25 of 65 rooms on the major stations have such a feature. **Fix:** Remove or
  reassign features and items with the room, and warn about NPCs and port roles bound to it. Add a
  client error for a feature whose room is missing.
  [station-layout-editor.ts:1353](../../web/src/lib/content/station-layout-editor.ts#L1353),
  [validate.rs:1469](../../crates/mush-atlas/src/validate.rs#L1469),
  [TacSimStationLayoutModel.cs:1173](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimStationLayoutModel.cs#L1173)
- **B-156. Auto-Rebalance Cast moves a major NPC out of the restricted Authority room and overstates
  its score.** (web, studio; since [#1941](https://github.com/conclavio/rustmush/pull/1941)) The
  planner ignores room access, NPC tier and which pack owns the NPC. On shipped Ceres it moves
  `npc.holm` from the restricted Authority chamber to the public Berth Gallery. It also plans a move
  for Ilya Mendes, who is in the crew pack, and that move is never applied. The status still claims
  70% to 95%; the recomputed score is 77%. Reproduced in node. Only Ceres plans any move today.
  **Fix:** Plan only over NPCs in the loaded cast pack, and never move anyone into or out of a
  restricted room. Ask before moving a major NPC, and recompute the score after applying.
  [station-occupancy.ts:392](../../web/src/lib/content/station-occupancy.ts#L392),
  [station-occupancy.ts:398](../../web/src/lib/content/station-occupancy.ts#L398),
  [station-occupancy.ts:576](../../web/src/lib/content/station-occupancy.ts#L576)
- **B-157. The region healer drops authored style text and water depth, and turns interstellar
  regions into surface ones.** (web, Unity, studio; since
  [#2098](https://github.com/conclavio/rustmush/pull/2098)) The healer rebuilds the theme and
  background from fixed fields, so the style guide, vocabulary, exemplars and `water_cm` are lost when
  it repairs them. Its kind list has `station`, which the server refuses, and lacks `interstellar`,
  which the server accepts. The workspace-wide fix also runs it. Reproduced in node on a made-up
  region; Unity has the same kind list. The 15 shipped region packs are not affected today. **Fix:**
  Copy the existing theme and background before filling missing fields. Use the server's kind list,
  and report an unknown kind instead of rewriting it.
  [region-biome-audit.ts:10](../../web/src/lib/content/region-biome-audit.ts#L10),
  [region-biome-audit.ts:533](../../web/src/lib/content/region-biome-audit.ts#L533),
  [region-biome-audit.ts:500](../../web/src/lib/content/region-biome-audit.ts#L500)
- **B-158. Moving a room to another deck leaves its stairs pointing at the old deck, with no
  warning.** (web, Unity, studio; since [#1695](https://github.com/conclavio/rustmush/pull/1695)) Move
  the Ceres Dockmaster office from deck 0 to deck 1. `exit.c03_c14` now joins two rooms on the same
  deck but is still a stair with a 6 m drop. Only the footprint and floor are updated. An exit that
  has its own coordinates is skipped by the client check and by the atlas gap rule, so nothing reports
  it. Reproduced in node. **Fix:** After a room move or deck change, recompute the position and height
  of its exits, or clear them and flag each one for review.
  [station-layout-editor.ts:1273](../../web/src/lib/content/station-layout-editor.ts#L1273),
  [StationLayoutStudio.svelte:2287](../../web/src/components/StationLayoutStudio.svelte#L2287),
  [validate.rs:1939](../../crates/mush-atlas/src/validate.rs#L1939)
- **B-159. Cross-pack Find and Replace renames a pack's own id, and Apply stays enabled on a Blocked
  verdict.** (web, Unity, studio; since [#2111](https://github.com/conclavio/rustmush/pull/2111))
  Replacing `occator_rim` with `occator_edge` is rated Safe. It rewrites the manifest id and a
  required pack id, while the file keeps its old name. Replacing `room` with `chamber` changes every
  room entry's kind and is rated Blocked, yet Apply still works, because the button tests only for
  code-bound names. The web records no undo step. The previews were reproduced in node. **Fix:** Leave
  manifest ids, requirement ids and entry kinds out of the replacement. Disable Apply on a Blocked
  verdict, and record an undo step for batch edits.
  [global-search.ts:918](../../web/src/lib/content/global-search.ts#L918),
  [global-search.ts:989](../../web/src/lib/content/global-search.ts#L989),
  [GlobalSearchModal.svelte:195](../../web/src/components/GlobalSearchModal.svelte#L195)
- **B-160. Cross-pack auto-sync gives a quest to an unrelated NPC and then reports the workspace
  clean.** (web, Unity, studio; since [#2087](https://github.com/conclavio/rustmush/pull/2087)) Rename
  `npc.oduya` in a staged cast while `first_steps` is staged. One click rewires that quest to
  `npc.akintola`, and consistency goes from 85% to 100%. The tool takes the first NPC in the same
  pack, or the first NPC of all. It tracks renamed rooms but not renamed NPCs. Reproduced in node. The
  suggested name is shown before the sync; afterwards only a count is shown. **Fix:** Sync
  automatically only when a rename is known. Otherwise list the candidates, ask the author to choose,
  and keep the finding open.
  [staged-catalog-overlay.ts:1006](../../web/src/lib/content/staged-catalog-overlay.ts#L1006),
  [staged-catalog-overlay.ts:636](../../web/src/lib/content/staged-catalog-overlay.ts#L636),
  [staged-catalog-overlay.ts:935](../../web/src/lib/content/staged-catalog-overlay.ts#L935)
- **B-161. The Edit Port shortcut opens an unrelated neighborhood instead of the pack that holds the
  port.** (web, Unity, studio; since [#2151](https://github.com/conclavio/rustmush/pull/2151)) At
  Ceres Freeport or Stickney Yards, `Edit Port` opens `neighborhood.ahuna_flank`, which does not
  contain the port. The shortcut takes the first pack of family `corridor` in name order, and the
  server gives that family to every atlas pack. The same wrong pack is chosen for every port.
  Reproduced in node over the shipped catalog. The Unity resolver has the same family test. **Fix:**
  Reuse `resolveLanePackId`, which matches the lane path or id prefix and never the family.
  [inworld-shortcuts.ts:263](../../web/src/lib/content/inworld-shortcuts.ts#L263),
  [content_studio.rs:845](../../crates/tacsim/src/content_studio.rs#L845),
  [global-search.ts:72](../../web/src/lib/content/global-search.ts#L72)
- **B-162. Reconcile Staged Drift adds a manifest to a standalone table, and the server then refuses
  the table.** (web, Unity, server, studio; since
  [#2141](https://github.com/conclavio/rustmush/pull/2141)) Publish `market/goods.json` and its staged
  copy at once shows as a release blocker, because a live table override is treated as a version
  collision. Reconcile then writes a `manifest` block into the table, which has none by design. The
  server takes that as a pack and refuses it. The client part was reproduced in node; the refusal was
  read. Revert works but discards every edit to the table. **Fix:** Handle table overrides apart from
  version drift and describe them as live differing from source. Bump only documents that already have
  a manifest. [integrity-audit.ts:434](../../web/src/lib/content/integrity-audit.ts#L434),
  [integrity-audit.ts:544](../../web/src/lib/content/integrity-audit.ts#L544),
  [content_studio.rs:1752](../../crates/tacsim/src/content_studio.rs#L1752)
- **B-163. A unit design named like a shipped unit or look overwrites that file in its PR.** (web,
  Unity, server; since [#1867](https://github.com/conclavio/rustmush/pull/1867)) Name a design `heavy`
  and the PR replaces the shared shipped look `looks/heavy.json` with one that lists only the design.
  `line tank` replaces `units/line_tank.json`. The export drops the design prefix from the file name,
  and the submit endpoint does not check whether a file already exists. The file names were reproduced
  in node; the server was read. A reviewer would see the overwrite in the PR diff. **Fix:** Keep a
  design prefix in the file name, or refuse a name that already exists. Have the PR endpoint report a
  file that exists on the base branch when it is sent as new.
  [unit-designer.ts:445](../../web/src/lib/designer/unit-designer.ts#L445),
  [unit-designer.ts:461](../../web/src/lib/designer/unit-designer.ts#L461),
  [content_pr.rs:1147](../../crates/mush-net-web/src/content_pr.rs#L1147)
- **B-164. Heal on a small new pack adds stock entries under ids that shipped packs already own, so
  the server refuses it.** (web, Unity, studio; since
  [#2027](https://github.com/conclavio/rustmush/pull/2027)) A pack with one new core,
  `tacsim.core.salvage`, grades B and offers Heal. Healing adds the shipped line and command cores
  under their own ids, and the grade becomes A. The server refuses one id declared by two packs.
  Plant, space mount and space fit packs have the same fault. The healing was reproduced in node; the
  refusal was read. Unity's core healer does the same. **Fix:** Remove stock entries from the healers,
  or offer them as a separate named action. Judge coverage against the whole catalog, not the open
  document.
  [ballistics-power-studio.ts:1402](../../web/src/lib/content/ballistics-power-studio.ts#L1402),
  [ballistics-power-studio.ts:1442](../../web/src/lib/content/ballistics-power-studio.ts#L1442),
  [space-mount-ballistics.ts:1150](../../web/src/lib/content/space-mount-ballistics.ts#L1150)
- **B-165. The studio multiplies heat per shot by burst size, so its healer cuts legal heat values
  on burst-fire guns.** (web, Unity, studio; since
  [#1794](https://github.com/conclavio/rustmush/pull/1794)) In the game a trigger pull adds the heat
  value once, whatever the burst size. The studio multiplies it by the burst. A three-round gun with
  heat 25 is reported at 75, over the 60 ceiling, and Heal rewrites 25 to 20. With a burst of 61 and
  heat 1 it writes 0. Reproduced in node; the kernel was read. No shipped burst gun makes heat, so
  only new ones are affected. **Fix:** Remove the burst factor from the audit, compare and duel models
  and from their Unity copies. Regenerate the golden vectors that pin it.
  [ground-weapon-audit.ts:223](../../web/src/lib/content/ground-weapon-audit.ts#L223),
  [ground-weapon-audit.ts:738](../../web/src/lib/content/ground-weapon-audit.ts#L738),
  [weapon-compare.ts:457](../../web/src/lib/content/weapon-compare.ts#L457)
- **B-166. Every gun role preset adds heat, which makes shipped units that mount the gun fail to
  load.** (web, Unity, studio; since [#1892](https://github.com/conclavio/rustmush/pull/1892)) Apply
  Main Tank Cannon to the shipped 105 mm cannon and its heat goes from 0 to 14, with no audit finding.
  The loader refuses a unit that mounts a heat-making gun without `heat_max`, and `line_tank`,
  `heavy_mk1` and `biped_mk1` have none. The beam preset also keeps the old shell ammunition. The
  preset was reproduced in node; the refusal was read. The server refuses the publish, so live content
  is safe. **Fix:** Set heat to 0 on the direct-fire presets and give the beam preset matching
  ammunition. Warn when a unit that mounts the gun has no `heat_max`.
  [weapon-compare.ts:21](../../web/src/lib/content/weapon-compare.ts#L21),
  [weapon-compare.ts:226](../../web/src/lib/content/weapon-compare.ts#L226),
  [mod.rs:408](../../crates/tacsim/src/definitions/mod.rs#L408)
- **B-167. The Doc 49 benchmark table in the gun compare panel does not match the shipped guns.**
  (web, Unity, studio; since [#1892](https://github.com/conclavio/rustmush/pull/1892)) Compare the
  shipped 105 mm cannon with its own benchmark: range 3000 m against 2000 m, 4 rounds a minute against
  6, and heat 0 against 84 a minute. The 30 mm autocannon and the coaxial machine gun are also wrong.
  The table was typed by hand and feeds the chart, the closest peer and the grade. Reproduced in node.
  The laser and missile figures compared do match. **Fix:** Load the benchmarks from the catalog, or
  generate the table from the shipped packs with a test that fails on drift.
  [weapon-compare.ts:93](../../web/src/lib/content/weapon-compare.ts#L93),
  [weapon-compare.ts:564](../../web/src/lib/content/weapon-compare.ts#L564),
  [cannon_105.json:34](../../crates/tacsim/content/weapons/cannon_105.json#L34)
- **B-168. The thermal tuner assumes too little cooling and offers to halve the shipped laser's
  heat.** (web, Unity, studio; since [#1965](https://github.com/conclavio/rustmush/pull/1965)) The
  tuner assumes 2 heat a second of cooling. The two shipped ground units with heat both have 3. For
  the shipped laser it shows a 66.7% duty cycle and offers to cut heat from 20 to 10. At the real rate
  the duty is about 75%, and 15 would sustain full fire. The laser's own note says occasional lockout
  is intended. Reproduced in node. **Fix:** Read the ceiling and cooling from the units that mount the
  gun. Show lockout as information, not as a fault with a one-click fix.
  [weapon-compare.ts:342](../../web/src/lib/content/weapon-compare.ts#L342),
  [ground-weapon-audit.ts:14](../../web/src/lib/content/ground-weapon-audit.ts#L14),
  [line_tank_laser.json:208](../../crates/tacsim/content/units/line_tank_laser.json#L208)
- **B-169. Editing or healing a resolution table silently resets its beam attenuation and cuts legal
  error weights to 5,000.** (studio, Unity; since
  [#1739](https://github.com/conclavio/rustmush/pull/1739)) The server's `error_terms` block has five
  weights. The studio knows four. Moving a slider, applying a preset or healing a faulty table
  rebuilds the block without `beam_attenuation`, which then falls back to 1000 with no message. The
  studio also clamps weights to 5,000, although the loader allows 10,000. The shipped table omits the
  field, so shipped content is safe today. In Unity the preset drops it too. Reproduced in node.
  **Fix:** Merge edits into the existing `error_terms`, add a beam attenuation control, and use 10,000
  as the limit.
  [ResolutionAmmoCorePlantStudio.svelte:143](../../web/src/components/ResolutionAmmoCorePlantStudio.svelte#L143),
  [ballistics-power-studio.ts:573](../../web/src/lib/content/ballistics-power-studio.ts#L573),
  [ballistics-power-studio.ts:808](../../web/src/lib/content/ballistics-power-studio.ts#L808)
- **B-170. The duel simulator never reads the gun packs, so new or edited guns are scored with
  made-up figures.** (studio, Unity; since [#1714](https://github.com/conclavio/rustmush/pull/1714))
  Mount a newly authored `cannon_120` on a line tank and open the duel tab. The card shows it by id
  with 4 raw damage a second, whatever the pack says. The figures come from a fixed table of five
  shipped entries, and any other id gets a generic 40 damage, 10 second, 2 km row. The simulator
  accepts overrides, but no caller passes them. Nothing marks the numbers as placeholders. Reproduced
  in node. **Fix:** Build the overrides from the staged and server armament and ammunition packs. Mark
  any entry with no data as not simulated.
  [combat-duel-sim.ts:199](../../web/src/lib/content/combat-duel-sim.ts#L199),
  [ShipUnitStudio.svelte:242](../../web/src/components/ShipUnitStudio.svelte#L242),
  [unit-compare.ts:284](../../web/src/lib/content/unit-compare.ts#L284)
- **B-171. The space fit audit gives 100% to laser slots that the loader refuses.** (studio, Unity;
  since [#1774](https://github.com/conclavio/rustmush/pull/1774)) The loader requires a laser slot to
  name its allowed modes and its starting mode, and refuses a magazine on it. The audit checks
  neither. Corvette lasers with no modes and a magazine of 5 score 100 with no findings. The healer
  also keeps the old magazine when it swaps an unknown mount for a laser. The server check catches it
  before publish. The audit was run in node; the refusal was read. **Fix:** Apply the loader's laser
  rules in the audit and the repair, and delete the magazine when a slot becomes a laser.
  [space-fit-audit.ts:90](../../web/src/lib/content/space-fit-audit.ts#L90),
  [space-fit-audit.ts:361](../../web/src/lib/content/space-fit-audit.ts#L361),
  [space-fit-audit.ts:1108](../../web/src/lib/content/space-fit-audit.ts#L1108)
- **B-172. Multi-pack audit panels see only the open and staged files, so they report shipped
  entries as missing.** (studio, Unity; since
  [#2238](https://github.com/conclavio/rustmush/pull/2238)) Stage the shipped `laser_mk1.json` and
  `he_105.json`. The ballistics suite grades D and says `tacsim.ammunition.laser_charge` is unknown,
  although it ships. With only the shipped fits, the ordnance matrix grades A (94) while linking 0 of
  34 slots. The input is the open document plus staged files, so every other pack counts as absent.
  The copied report carries the same false errors. Those two suites were run in node. The Unity panels
  pass only the open document. **Fix:** Add the server catalog's packs to the suite input, or label
  the panel as staged files only and report unresolved references as not checked.
  [CatalogStudio.svelte:235](../../web/src/components/CatalogStudio.svelte#L235),
  [CatalogStudio.svelte:272](../../web/src/components/CatalogStudio.svelte#L272),
  [CatalogStudio.svelte:309](../../web/src/components/CatalogStudio.svelte#L309)
- **B-173. Loadout presets strip a ship's relay socket and plant and overwrite its heat sink, yet
  the unit still shows ready.** (studio, Unity; since
  [#1894](https://github.com/conclavio/rustmush/pull/1894)) Apply `Line Brawler` to the Halcyon: its
  relay socket and capital plant are replaced by a ground rack and `vehicle_mk1`. On the Dray the
  hauler plant goes and heat falls from 1000/30 to 60/3. A line tank gains a 60/3 sink it never had.
  Replacing the rack is the preset's purpose, but ships are not excluded and the thermal tune always
  runs. The release gate says ready each time. Reproduced in node. **Fix:** Hide ground presets on
  ship and relay hulls. Run the thermal tune only when the rack makes heat, and never lower an
  authored sink without asking.
  [unit-ship-editor.ts:1378](../../web/src/lib/content/unit-ship-editor.ts#L1378),
  [unit-hardpoint-audit.ts:498](../../web/src/lib/content/unit-hardpoint-audit.ts#L498),
  [ShipUnitStudio.svelte:396](../../web/src/components/ShipUnitStudio.svelte#L396)
- **B-174. The unit release gate says `Ready for PR` on units the server loader refuses.** (studio,
  Unity; since [#2070](https://github.com/conclavio/rustmush/pull/2070)) Raise the Dray's berths from
  2 to 4 and the berths slot stays at 2. The gate lists one warning and still grades A, ready. Type 0
  into every armor facet and it is ready with one warning. A silhouette count that differs from the
  facet bands is a validator error, but the gate never runs that validator. The server refuses all
  three. The client side was reproduced in node; the refusals were read. **Fix:** Count the unit
  validator's errors in the gate, require armor of at least 1, treat a berth mismatch as an error, and
  update the berths slot with the berths.
  [unit-release-gate.ts:347](../../web/src/lib/content/unit-release-gate.ts#L347),
  [unit-ship-editor.ts:850](../../web/src/lib/content/unit-ship-editor.ts#L850),
  [unit-ship-editor.ts:1010](../../web/src/lib/content/unit-ship-editor.ts#L1010)
- **B-175. Healing a unit with no power plant installs one that lacks required fields, so the loader
  refuses the unit.** (studio, Unity; since [#1984](https://github.com/conclavio/rustmush/pull/1984))
  Remove the plant from a line tank and press the loadout heal. The added component has only `kind`
  and `plant`. The server also requires `capability`, `states` and `initial`, with no defaults, so the
  pack cannot load. The gate still says ready. The normal mount button writes all of the fields. The
  heal also always picks `vehicle_mk1`, whatever the unit's class. The heal was run in node; the
  refusal was read. **Fix:** Build the component through `addUnitComponent`, choose the plant by
  class, and have the audit flag a power role with missing fields.
  [unit-hardpoint-audit.ts:830](../../web/src/lib/content/unit-hardpoint-audit.ts#L830),
  [unit-ship-editor.ts:916](../../web/src/lib/content/unit-ship-editor.ts#L916),
  [unit.rs:520](../../crates/tacsim/src/definitions/unit.rs#L520)
- **B-176. Thermal sights mounted by the studio have no thermal channel, and dual-sight presets
  never use their second sight.** (studio, Unity; since
  [#1699](https://github.com/conclavio/rustmush/pull/1699)) The shipped thermal units carry a
  `thermal` block with powered and cold values. The studio mounts the sight without it, so the server
  reads no thermal signature. `Line Brawler` and `EW Recon` also list the visual sight first, and the
  server takes only the first sensor. Applying `EW Recon` to the thermal line tank therefore leaves it
  seeing by visual sight alone. The preset output was reproduced in node; the server side was read.
  **Fix:** Write the shipped thermal block when mounting that sight. Drop the second sight from the
  presets, or warn that only the first sensor is read.
  [unit-ship-editor.ts:908](../../web/src/lib/content/unit-ship-editor.ts#L908),
  [unit-ship-editor.ts:1301](../../web/src/lib/content/unit-ship-editor.ts#L1301),
  [unit-ship-editor.ts:1326](../../web/src/lib/content/unit-ship-editor.ts#L1326)
- **B-177. Choosing a duel opponent while offline can freeze the studio tab in an endless request
  loop.** (studio, web; since [#1887](https://github.com/conclavio/rustmush/pull/1887)) Pick a
  live-catalog opponent while the connection is down. The read fails at once and clears the loading
  flag, which runs the effect again. In a Svelte test of the same logic, timers never ran, so the tab
  would freeze and could not reconnect. With an error reply online it repeats once per round trip. It
  was not run in a browser. **Fix:** Remember failed ids and do not retry them until the selection
  changes. Read the loading flag untracked and show the error.
  [ShipUnitStudio.svelte:306](../../web/src/components/ShipUnitStudio.svelte#L306),
  [ShipUnitStudio.svelte:321](../../web/src/components/ShipUnitStudio.svelte#L321),
  [rpc.ts:32](../../web/src/lib/content/rpc.ts#L32)
- **B-178. The logistics rail shows twice the real provisions endurance, and its sizing tools stock
  too little food.** (studio, Unity; since [#1799](https://github.com/conclavio/rustmush/pull/1799))
  The Dray's rail line says 120 days of provisions while its interior tab says 60 for the same two
  berths. The rail audit uses 2 kg per crew-day; the goods table and the interior audit use 4 kg.
  Mission auto-size plans for 2 to 2.4 times the trip, so the locker holds about the bare trip with no
  reserve. The heal's crossing minimum is half what is needed. The endurance figures were run in node.
  **Fix:** Use one constant of 4 kg and 10 L, taken from the goods catalog, in both modules and in
  Unity. [ship-logistics-rail-audit.ts:8](../../web/src/lib/content/ship-logistics-rail-audit.ts#L8),
  [ship-logistics-rail-audit.ts:668](../../web/src/lib/content/ship-logistics-rail-audit.ts#L668),
  [ship-logistics-rail-audit.ts:1123](../../web/src/lib/content/ship-logistics-rail-audit.ts#L1123)
- **B-179. The studio treats units with no class as armor, so bipeds are scored and normalized as
  tanks.** (studio, Unity; since [#1699](https://github.com/conclavio/rustmush/pull/1699)) Open the
  shipped `biped_mk1`, which authors no class. The studio shows `armour` and calls it 70% overtuned.
  The class normalizer then cuts its armor from 4190 to 2320 and its internals from 900 to 670,
  changing 27 fields. The server reads a legged unit with no class as a walker; the studio always
  falls back to armor. Reproduced in node. **Fix:** Infer walker from legged mobility when the class
  is absent, in one helper shared by the model, the gate and the fleet audits.
  [unit-ship-editor.ts:212](../../web/src/lib/content/unit-ship-editor.ts#L212),
  [unit.rs:999](../../crates/tacsim/src/definitions/unit.rs#L999),
  [fleet-balance.ts:441](../../web/src/lib/content/fleet-balance.ts#L441)
- **B-180. The fleet coverage card scores the unmodified shipped fleet F (0%) because ground units
  have no dry mass.** (studio, Unity; since [#2157](https://github.com/conclavio/rustmush/pull/2157))
  Open any unit and the fleet tab. The shipped fleet reads F (0%) with 16 errors. Thirteen are
  zero-mass errors: ground units have no logistics block, so the server sends a mass of 0. Three are
  unarmed errors on units unarmed by design, such as the relay station. The card is informational and
  blocks nothing. Reproduced in node with catalog rows built by the server's rules. **Fix:** Apply the
  mass rule only to units with a logistics block, exempt station, drone and conduct units from the
  armament rule, and test against the shipped catalog.
  [fleet-balance.ts:736](../../web/src/lib/content/fleet-balance.ts#L736),
  [fleet-balance.ts:746](../../web/src/lib/content/fleet-balance.ts#L746),
  [content_studio.rs:2335](../../crates/tacsim/src/content_studio.rs#L2335)
- **B-181. The hull pack heal deletes recipes it does not recognize, including the hull for a newly
  staged unit.** (studio, Unity; since [#2003](https://github.com/conclavio/rustmush/pull/2003)) Stage
  a new unit and its hull recipe together, then heal. The heal checks only the live catalog, so it
  deletes the recipe as an orphan. It also deletes any other recipe that requires the yard, because
  the test counts those as hulls. New light hulls gain the heavy yard, since the light list is six
  fixed ids. The shipped pack with a full catalog heals to no change. Reproduced in node. **Fix:**
  Recognize a hull only by its hull kit output, report orphans instead of deleting them, include
  staged units, and keep the authored yard tier.
  [hull-layup-audit.ts:974](../../web/src/lib/content/hull-layup-audit.ts#L974),
  [hull-layup-audit.ts:108](../../web/src/lib/content/hull-layup-audit.ts#L108),
  [hull-layup-audit.ts:15](../../web/src/lib/content/hull-layup-audit.ts#L15)
- **B-182. Clone with auto-heal rewrites prose and references to other packs, then reports the clone
  ready to stage.** (studio, Unity; since [#2106](https://github.com/conclavio/rustmush/pull/2106))
  Auto-heal is on by default. It renames each colliding entry key, then replaces that key as a
  substring in every string of the document. Cloning the lane pack as `outpost` changed 346 strings,
  including references to neighborhoods that do not exist, and scored 100. Cloned recipes name goods
  such as `outpost_structural_alloys`. The source pack is not harmed, and the server check may still
  refuse the clone. Reproduced in node. **Fix:** Rename only entry keys and known reference fields, on
  exact match. Leave prose and outside ids alone, and check references against the catalog.
  [pack-cloner.ts:30](../../web/src/lib/content/pack-cloner.ts#L30),
  [pack-cloner.ts:823](../../web/src/lib/content/pack-cloner.ts#L823),
  [pack-cloner.ts:736](../../web/src/lib/content/pack-cloner.ts#L736)
- **B-183. The stacked PR wave script leaves out one of two required waves, the snapshots and the
  edited files.** (studio, Unity; since [#2236](https://github.com/conclavio/rustmush/pull/2236)) A
  wave that needs two earlier waves is branched from only the later one, so the other change is
  missing. The exported scripts only add, commit, push and open pull requests. They never write the
  edited files, and they omit the `-vN` snapshots. On a clean checkout they should stop at the first
  commit. The plan still says 3/3 executable. The export was run in node; the script was not run.
  **Fix:** Chain required waves in order. Have the script write every file, snapshots included, or
  state that the PR bundle must be applied first.
  [pr-readiness.ts:1888](../../web/src/lib/content/pr-readiness.ts#L1888),
  [pr-readiness.ts:2285](../../web/src/lib/content/pr-readiness.ts#L2285),
  [pr-readiness.ts:2318](../../web/src/lib/content/pr-readiness.ts#L2318)
- **B-184. The corridor `Auto-Stabilize Spreads` button cuts shipped water bids because Titan sells water
  cheaply.** (studio, Unity; since [#2128](https://github.com/conclavio/rustmush/pull/2128)) On the
  shipped lane the grade rises from 64 D to 94 A. In exchange the volatiles bids fall to 140 cr, from
  200 at Stickney, 195 at Luna and 190 at Deimos. The pass caps every bid against the lowest ask
  anywhere in the lane and never looks up a route. Titan has no direct route to Stickney. The result
  is valid content, so it can be published. Reproduced in node. **Fix:** Compare a bid only with asks
  at ports a route connects to it. Report the spread, and do not change shipped prices by default.
  [corridor-arbitrage.ts:1048](../../web/src/lib/content/corridor-arbitrage.ts#L1048),
  [CorridorStudio.svelte:498](../../web/src/components/CorridorStudio.svelte#L498),
  [TacSimCorridorArbitrageModel.cs:943](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimCorridorArbitrageModel.cs#L943)
- **B-185. Three of four storefront vendor presets stamp mills the loader refuses, and all four name
  missing objects.** (studio, Unity; since [#1907](https://github.com/conclavio/rustmush/pull/1907))
  At Ceres, stamp the water chandlery or the ore smelter. Both write a mill of kind `smelt`, which the
  server does not know, so the lane pack fails to parse. The alloy foundry writes a `refine` mill,
  which only the operator of the port's refinery may run. All four presets also name a counter and a
  clerk that nothing creates. The presets were run in node and compared with the server rules by
  reading. **Fix:** Use a valid mill kind and ratio, and offer the foundry only to the refinery
  operator. Create the counter and clerk with the vendor, or let the author pick existing ones.
  [storefront-economics.ts:738](../../web/src/lib/content/storefront-economics.ts#L738),
  [storefront-economics.ts:760](../../web/src/lib/content/storefront-economics.ts#L760),
  [storefront-economics.ts:788](../../web/src/lib/content/storefront-economics.ts#L788)
- **B-186. Mining-site ports are flagged as empty storefronts, and healing one makes the site
  illegal.** (studio, Unity; since [#2056](https://github.com/conclavio/rustmush/pull/2056)) Select
  `kerwan_port` or any of the other six shipped mining sites. The panel shows an
  `EMPTY_STOREFRONT_PORT` error and grades it 85 B. Press heal and it reads 100, but the port now has
  an org and a water chandlery. The server requires a site to have no orgs or vendors, so it refuses
  the lane pack. The heal was run in node on all seven; the refusal was read. **Fix:** Skip the
  storefront audit and hide the heal button when the port has a site block.
  [storefront-economics.ts:1387](../../web/src/lib/content/storefront-economics.ts#L1387),
  [CorridorStudio.svelte:883](../../web/src/components/CorridorStudio.svelte#L883),
  [def.rs:1739](../../crates/tacsim/src/port/def.rs#L1739)
- **B-187. The trade-leg and backhaul builders can write stock rows that stop the lane pack from
  parsing.** (studio, Unity; since [#1898](https://github.com/conclavio/rustmush/pull/1898)) Add a
  provisions leg from Ceres to Stickney. If the first vendor does not already stock the good, its new
  stock row has no `grade` or `issue`, and the server requires both. Prices keep two decimals, such as
  180.55, where the server wants whole credits. The builder always uses the first vendor, so a metals
  leg made one vendor both ask and bid metals. The legs were run in node; the parse failure was read.
  **Fix:** Write a grade and an issue, round prices to whole credits, let the author choose the
  vendor, and refuse a good that the vendor trades the other way.
  [corridor-voyage-sim.ts:644](../../web/src/lib/content/corridor-voyage-sim.ts#L644),
  [corridor-voyage-sim.ts:624](../../web/src/lib/content/corridor-voyage-sim.ts#L624),
  [corridor-voyage-sim.ts:868](../../web/src/lib/content/corridor-voyage-sim.ts#L868)
- **B-188. The voyage simulator uses the wrong trip times and reports every shipped trade route as a
  loss.** (studio, Unity; since [#1820](https://github.com/conclavio/rustmush/pull/1820)) On the
  shipped lane all seven legs show a net loss and the planner finds no loops. Ceres to Stickney reads
  11.02 days, while the arbitrage panel in the same studio says 3.4. The simulator adds up each leg's
  `base_s`, which the server uses only between places on one body. The hull presets also invent daily
  costs and give the Dray-P 0.65 of the Dray's time, though both have the same drive. Reproduced in
  node. **Fix:** Reuse the travel time calculation in `corridor-arbitrage.ts`, read hull figures from
  the unit files, and label any daily cost as an assumption.
  [corridor-voyage-sim.ts:194](../../web/src/lib/content/corridor-voyage-sim.ts#L194),
  [corridor-voyage-sim.ts:433](../../web/src/lib/content/corridor-voyage-sim.ts#L433),
  [corridor-voyage-sim.ts:16](../../web/src/lib/content/corridor-voyage-sim.ts#L16)
- **B-189. Outer bodies added, stamped, duplicated or edited in the studio fail the server's orbit
  check but show 100%.** (studio, Unity; since
  [#1750](https://github.com/conclavio/rustmush/pull/1750)) A body has summary orbit numbers and an
  elements table, and the server requires them to agree. Duplicating one moves only the summary phase
  by 15 degrees. Phase and period edits also change only the summary. New and preset bodies start 11
  to 24 permille off in distance, where 5 is allowed, and 2 to 3.2 degrees off, where 0.5 is allowed.
  The studio still scores 100. A node script applied the server's rule. **Fix:** Derive the summary
  from the elements after every edit, or rebuild a one-row table from the summary. Apply the server's
  tolerances in the readiness check.
  [outer-bodies-studio.ts:1007](../../web/src/lib/content/outer-bodies-studio.ts#L1007),
  [outer-bodies-studio.ts:1040](../../web/src/lib/content/outer-bodies-studio.ts#L1040),
  [outer-bodies-studio.ts:1146](../../web/src/lib/content/outer-bodies-studio.ts#L1146)
- **B-190. The charter heal adds return passengers at the wrong station, where they can never offer
  a fare.** (studio, Unity; since [#1953](https://github.com/conclavio/rustmush/pull/1953)) Heal the
  shipped `passengers/ceres.json` and it goes from 94 to 100. It gains a Return Traveler whose trip
  starts at Stickney but who stands in a Ceres room. Passengers offer a fare only at their own origin,
  so this one never does. The seeder copies the first NPC's room. It reads one pack at a time, so it
  misses the real return passenger in the Stickney pack. The heal was run in node. **Fix:** Place the
  traveler in a room at the origin port, and read all passenger packs before calling a route one-way.
  [charter-contract-audit.ts:743](../../web/src/lib/content/charter-contract-audit.ts#L743),
  [charter-contract-audit.ts:817](../../web/src/lib/content/charter-contract-audit.ts#L817),
  [board.rs:19](../../crates/tacsim/src/port/passenger/board.rs#L19)
- **B-191. The charter heal writes port ids where the game expects venues, so new crew and
  passengers never appear.** (studio, Unity; since
  [#2050](https://github.com/conclavio/rustmush/pull/2050)) Heal an empty crew or passenger pack with
  the live catalog loaded. Offers get port `ceres_port` instead of `ceres`, and the readiness score
  passes. The server matches crew and passengers on the venue, so nobody can be hired and no fare is
  offered. The healer prefers the catalog id over the venue. Only empty packs and unknown ports are
  affected. The heal was run in node; the match was read. **Fix:** Use the venue as the canonical
  value, and accept the id only as an alias to be converted.
  [charter-contract-audit.ts:942](../../web/src/lib/content/charter-contract-audit.ts#L942),
  [mod.rs:155](../../crates/tacsim/src/detachment/crew/mod.rs#L155),
  [board.rs:58](../../crates/tacsim/src/port/passenger/board.rs#L58)
- **B-192. Three starter mind templates and the triad wizard write scripts that fault on their first
  call in play.** (studio, Unity; since [#1906](https://github.com/conclavio/rustmush/pull/1906))
  Insert the flanker, heavy anchor or brawler kiter template. The studio shows no warnings. The script
  calls `best_hostile(v)`, but the server's function takes nine arguments, and other calls have the
  wrong arguments too. The server check confirms only that the script parses and has a two-argument
  `think`, so the unit gets no orders in play. Scripts are compiled in, so this needs a commit and a
  build. The analyzer was run; the fault was read. **Fix:** Rewrite the templates from a shipped
  doctrine, and add a Rust test that runs each through one think. Teach the analyzer the host function
  signatures. [mind-script-editor.ts:470](../../web/src/lib/content/mind-script-editor.ts#L470),
  [mind-script-editor.ts:504](../../web/src/lib/content/mind-script-editor.ts#L504),
  [studio-wizards.ts:2783](../../web/src/lib/content/studio-wizards.ts#L2783)
- **B-193. The quest heal swaps a correct thing to examine for the first one in the room.** (studio,
  Unity; since [#1822](https://github.com/conclavio/rustmush/pull/1822)) Heal
  `passengers/stickney.json`. Its checkpoint asks the player to examine the sample tap. The heal
  changes the target to `price_board` but leaves the instructions, so players are told one thing and
  credited for another. The audit compares `sample tap` with the catalog key `sample_tap` as raw text,
  while the game folds the two together. It happens when the station pack is latched, and one shipped
  quest is affected today. Reproduced in node. **Fix:** Fold case, spaces and underscores before
  comparing, as the game does. Never replace a detail that is already filled in.
  [quest-integrity-audit.ts:583](../../web/src/lib/content/quest-integrity-audit.ts#L583),
  [quest-integrity-audit.ts:294](../../web/src/lib/content/quest-integrity-audit.ts#L294),
  [attr.rs:466](../../crates/mush-core/src/attr.rs#L466)
- **B-194. The passenger charter quest template is refused as created, because its passenger is not
  a traveler.** (studio, Unity; since [#1897](https://github.com/conclavio/rustmush/pull/1897)) Create
  a quest from the Passenger Charter template and publish it unchanged. The server refuses it. The
  paid-passage step names `npc.akintola`, who is station cast, while the loader requires an authored
  traveler on that exact route. Changing the target to Nadia, who travels from Ceres to Stickney,
  repairs it. No other lane can be set in the form. The template was generated in node; the refusal
  was read. **Fix:** Pick a traveler and their route from the catalog when the template is applied,
  and disable the template when there is none.
  [quest-editor.ts:717](../../web/src/lib/content/quest-editor.ts#L717),
  [content.rs:392](../../crates/tacsim/src/quest/content.rs#L392),
  [TacSimContentStudioModel.cs:2383](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModel.cs#L2383)
- **B-195. The core class presets make every stock mind manifest unloadable.** (studio, Unity; since
  [#1922](https://github.com/conclavio/rustmush/pull/1922)) Open `minds/standard.json`, or any of the
  other five stock manifests, and press a Core Class Preset. The preset adds `functions`,
  `memory_keys` and `profiles`. The server's manifest has six fields and refuses unknown ones, so
  publish fails with a clear message. No bad file goes live, but the preset can never work on these
  files, and the bar is shown for all of them. The preset was run in node; the refusal was read.
  **Fix:** Detect the manifest's shape, and offer the presets only for the doctrine form that has
  those fields.
  [mind-envelope-studio.ts:1539](../../web/src/lib/content/mind-envelope-studio.ts#L1539),
  [MindEnvelopeStudio.svelte:542](../../web/src/components/MindEnvelopeStudio.svelte#L542),
  [content.rs:296](../../crates/tacsim/src/minds/content.rs#L296)
- **B-196. Changing a picket's doctrine leaves its old digest, still marked `SHA-256 Valid`, and no
  button fixes it.** (studio, Unity; since [#1738](https://github.com/conclavio/rustmush/pull/1738))
  Change the picket actor's doctrine. The card keeps the old digest, shows 100 and says `SHA-256
  Valid`, because the chip checks only the format. The server refuses the mismatch. The audit and heal
  can compute the digest, but the studio never passes them the doctrine text. The mind suite heal has
  the same gap. The refusal prints the right digest for raw JSON. The picket case was run in node; the
  mind case was read. **Fix:** Pass the sibling documents to the audits and recompute the digest when
  the doctrine or script changes. Show not checked when the text is absent.
  [EncounterStudio.svelte:98](../../web/src/components/EncounterStudio.svelte#L98),
  [EncounterStudio.svelte:1043](../../web/src/components/EncounterStudio.svelte#L1043),
  [encounter-studio.ts:1197](../../web/src/lib/content/encounter-studio.ts#L1197)
- **B-197. Adding, duplicating, renaming or deleting a proving scenario is always refused, yet the
  card says ready.** (studio, Unity; since [#1858](https://github.com/conclavio/rustmush/pull/1858))
  Add a scenario from a preset. The card shows grade A, 100 and ready, then the server refuses it with
  `runtime requires exactly 3 scenarios`. The runtime accepts only three, named `duel`, `muster` and
  `hold`. Duplicate, rename and delete break the same rule. The studio's audit does not know it, and
  its heal can add a fourth scenario when a mode is missing. The studio results were run in node; the
  refusal was read. **Fix:** Remove these controls while the set is fixed, or lift the rule in Rust.
  Add the count and name rule to the audit.
  [scenarios.rs:253](../../crates/tacsim/src/minds/bulk/scenarios.rs#L253),
  [encounter-studio.ts:1620](../../web/src/lib/content/encounter-studio.ts#L1620),
  [encounter-studio.ts:452](../../web/src/lib/content/encounter-studio.ts#L452)
- **B-198. Raider Auto-Tune and Heal rewrite the director schedules of raiders at unrelated sites.**
  (web, studio; since [#1951](https://github.com/conclavio/rustmush/pull/1951)) Staff add the Scout
  Probe wave preset to the shipped raiders and press Heal. The two shipped raiders change as well: the Skulks'
  cooldown drops from 43,200 to 28,800 seconds and their flight threshold from 3 to 2. The studio
  ranks every raider in one campaign, but the game runs one schedule per site, so raiders at different
  sites have no order. Heal alone leaves the shipped file unchanged. Auto-Tune always rewrites.
  Reproduced in node. **Fix:** Compare raiders only within one site, and never change a raider the
  author did not select. Show a diff before applying.
  [encounter-studio.ts:1961](../../web/src/lib/content/encounter-studio.ts#L1961),
  [encounter-studio.ts:2076](../../web/src/lib/content/encounter-studio.ts#L2076),
  [encounter-studio.ts:2095](../../web/src/lib/content/encounter-studio.ts#L2095)
- **B-199. Proving-conduct presets and case edits are refused by the server while the studio shows
  100/A.** (web, Unity, studio; since [#1921](https://github.com/conclavio/rustmush/pull/1921)) Apply
  the Heavy Escort or Contested Run preset. The suite scores 100/A and ready, then the server check
  refuses it. The Rust recipe fixes the run length, the seeds, the case list and both role lists. The
  presets and case controls change those fields, and the client audit does not know they are fixed.
  The scores were reproduced in node; the refusal was read from the Rust code. **Fix:** Make the
  pinned fields read-only and remove the two presets, or relax the Rust recipe. Add the pinned values
  to the client audit.
  [manifest.rs:39](../../crates/tacsim/src/minds/registry/conduct/manifest.rs#L39),
  [relay-conduct-studio.ts:1245](../../web/src/lib/content/relay-conduct-studio.ts#L1245),
  [relay-conduct-studio.ts:278](../../web/src/lib/content/relay-conduct-studio.ts#L278)
- **B-200. The New Tactical Arena wizard names ground that does not exist, so Check passes and
  Publish fails.** (web, studio; since [#2163](https://github.com/conclavio/rustmush/pull/2163)) Staff
  generate an arena, see Grade A 100% and a clean Check, then Publish. The apply fails because the
  atlas has no such region, and the pack stays latched with an anomaly. The wizard makes up a region
  and ground pack and neither creates them nor warns. The server's arena check only refuses during a
  match, so the gap is found during the apply. Wizard output reproduced in node; server side read.
  **Fix:** Base a new arena on an existing ground pack chosen from the catalog. Resolve the ground in
  the arena applier's `check` too, so Check refuses it.
  [studio-wizards.ts:1922](../../web/src/lib/content/studio-wizards.ts#L1922),
  [content.rs:680](../../crates/tacsim/src/content.rs#L680),
  [content.rs:548](../../crates/tacsim/src/content.rs#L548)
- **B-201. The New Cast Pack wizard always requires version 1 of the station, so casts for Ceres
  Freeport are refused.** (web, studio; since
  [#2197](https://github.com/conclavio/rustmush/pull/2197)) Choose Ceres Freeport or Stickney Yards in
  the New Cast Pack wizard. The preview says the pack is ready, but the server refuses it. The wizard
  writes version 1 of the station into `requires`, and both stations are at version 4. The server adds
  missing requirements but does not correct one that is already listed. The default choice is an
  unstaffed station at version 1, so the default run works. Wizard output reproduced in node. **Fix:**
  Leave `requires` empty for the server to fill, or take the station's version from the catalog.
  [studio-wizards.ts:2501](../../web/src/lib/content/studio-wizards.ts#L2501),
  [content_studio.rs:3366](../../crates/tacsim/src/content_studio.rs#L3366)
- **B-202. The wizard preview says Grade A and ready for new packs that the server refuses.** (web,
  studio; since [#2098](https://github.com/conclavio/rustmush/pull/2098)) All 21 archetypes of the
  corridor, quest, arena, encounter, cast, region and mind wizards preview as ready with 100/A,
  including packs the server structs refuse. The preview runs only client audits, which accept the
  same shapes the wizards write, and never asks the server. The Rust test that loads studio output
  covers none of these seven wizards. It hides the separate faults in those wizards. The preview was
  run in node. **Fix:** Run the server's `check` on the draft for the preview, and label the client
  score as advice until it answers. Add these wizards to the Rust loader test.
  [studio-wizards.ts:3153](../../web/src/lib/content/studio-wizards.ts#L3153),
  [studio-wizards.ts:3165](../../web/src/lib/content/studio-wizards.ts#L3165),
  [content_studio.rs:6454](../../crates/tacsim/src/content_studio.rs#L6454)
- **B-203. The station wizard places every new station on Ceres, over the Freeport, unless a region
  is added.** (web, Unity, studio; since [#1875](https://github.com/conclavio/rustmush/pull/1875))
  Create a station with the default settings. It is attached to the Ceres Freeport region and
  locality, on ground that overlaps the Freeport's own footprint, with no warning. The companion
  region box is off by default, and Unity's `New Wizard` button never sets it. The atlas compares
  sites within one neighborhood only, so nothing was found that refuses it. The effect is wrong atlas
  placement, not broken rooms. Web output reproduced in node. **Fix:** Turn the companion region on by
  default, or make the author pick a region and place the station on free ground in it.
  [studio-wizards.ts:93](../../web/src/lib/content/studio-wizards.ts#L93),
  [studio-wizards.ts:119](../../web/src/lib/content/studio-wizards.ts#L119),
  [StudioWizardModal.svelte:106](../../web/src/components/StudioWizardModal.svelte#L106)
- **B-204. Unity's `LLM Assist Draft` only renames the selected NPC, drops the rest of the draft and
  reports success.** (Unity, studio; since [#1689](https://github.com/conclavio/rustmush/pull/1689))
  Select an NPC, type a brief and click `LLM Assist Draft`. The name is replaced, but persona,
  background and speech style do not change, and the banner says the assist was applied. The server
  nests those fields under `profile`, and Unity reads them only at the top level. With no model
  provider, the name is always "Hana Vos". Undo restores the name. Quest assist works. Found by
  reading; not run in Unity. **Fix:** Read the name, room and tier from the top level and the text
  fields from `patch.profile`. Do not copy the web function, which expects another shape. Report
  success only when a field was applied.
  [TacSimContentStudioModal.cs:2623](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModal.cs#L2623),
  [TacSimContentStudioModal.cs:3422](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModal.cs#L3422),
  [TacSimContentStudioModal.cs:2607](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModal.cs#L2607)
- **B-205. Unity studio lists do not scroll, so staff cannot reach most documents or entries.**
  (Unity, studio; since [#1689](https://github.com/conclavio/rustmush/pull/1689)) Open the Components
  tab in the Unity studio. It has 61 documents, but only about 13 or 14 rows fit at 1080p. Later rows
  run under or outside other panels, and rows past 48 are never created. The lane document (71
  entries) has the same problem. The lists have no scroll view, mask or filter. The web studio is a
  workaround. The visible row count was computed from the layout, not seen. **Fix:** Put both lists in
  a masked scroll view with recycled rows, remove the 48-row cap and add a filter box.
  [TacSimContentStudioModal.cs:3503](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModal.cs#L3503),
  [TacSimContentStudioModal.cs:3624](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModal.cs#L3624),
  [TacSimContentStudioModal.cs:24](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModal.cs#L24)
- **B-207. Clicking a claim block in Unity's Corridor view writes tenure that the server refuses.**
  (Unity, studio; since [#1705](https://github.com/conclavio/rustmush/pull/1705)) Click a claim tile
  until it reads `held`. It has no holder, so Check refuses the document. Click a held block and it
  opens but keeps its holder, which is also refused. So is an open block with a filed paper that
  becomes commons. The click changes only the tenure word. Open to commons without a paper is valid.
  Run on the shipped lane; server rules read. **Fix:** Ask for a holder when a block becomes held,
  remove the holder when it stops being held, and clear or refuse a filed paper when it leaves open.
  [TacSimCorridorArbitrageModel.cs:409](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimCorridorArbitrageModel.cs#L409),
  [TacSimCorridorView.cs:163](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimCorridorView.cs#L163),
  [def.rs:1060](../../crates/tacsim/src/port/def.rs#L1060)
- **B-208. Unity's studio 3D preview draws behind the studio window and stays on after the studio
  closes.** (Unity, studio; since [#1873](https://github.com/conclavio/rustmush/pull/1873)) Turn on
  `3D: On` in the Unity studio. The preview camera draws full screen over the game, but the nearly
  opaque studio window covers the model. Close the studio with the preview on, and the preview camera
  keeps drawing over the live world until the author reopens the studio and turns it off. The camera
  has no render texture or viewport, and closing the window never disables it. Found by reading; not
  run in Unity. **Fix:** Render the preview to a texture shown inside the studio window, and disable
  the camera when the studio closes.
  [TacSimStudio3DPreviewBridge.cs:782](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimStudio3DPreviewBridge.cs#L782),
  [TacSimContentStudioModal.cs:3145](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModal.cs#L3145),
  [TacSimContentStudioModal.cs:425](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModal.cs#L425)
- **B-209. Unity's paper-doll editor can only paint one glyph, with no way to pick a brush, eraser
  or fill.** (Unity, studio; since [#1717](https://github.com/conclavio/rustmush/pull/1717)) Open a
  unit look and click a cell. It always becomes `F` or the legend's first glyph, whatever the author
  wanted, and the change is staged. No cell can be cleared. The view has setters for the brush and the
  tool, but only tests call them, and the toolbar has no palette or tool button. Editing the raw JSON
  is the workaround. Found by reading; not run in Unity. **Fix:** Add a legend palette with an erase
  swatch, and buttons for paint, fill and eyedropper.
  [TacSimLookStudioView.cs:145](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimLookStudioView.cs#L145),
  [TacSimLookStudioView.cs:150](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimLookStudioView.cs#L150),
  [TacSimLookStudioView.cs:95](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimLookStudioView.cs#L95)
- **B-210. In Unity, checking an unedited shipped pack stages it as a brand-new file with no
  baseline.** (Unity, studio; since [#1689](https://github.com/conclavio/rustmush/pull/1689)) Open a
  shipped pack and click `Check & Sign` before editing. The pack appears in the workspace and goes
  into the PR although nothing changed. After a later edit, the diff shows the whole file as added,
  and the PR carries no baseline hash for the drift check. Check creates the entry without a baseline,
  and later edits never fill it in. The web studio does not do this. Found by reading. **Fix:** Do not
  create workspace entries on Check, or pass the open document's baseline. Let a later edit fill in a
  missing baseline.
  [TacSimContentStudioModel.cs:894](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModel.cs#L894),
  [TacSimContentStudioModel.cs:856](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModel.cs#L856),
  [TacSimContentStudioModal.cs:2535](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModal.cs#L2535)
- **B-211. Unity's `New Wizard` on the Corridor tab refuses unless one of the two documents it needs
  is already staged.** (Unity, studio; since [#1860](https://github.com/conclavio/rustmush/pull/1860))
  Open the lane document on the Corridor tab and click `New Wizard`. It refuses because the station
  pack is not loaded. Loading that pack closes the lane, so the next click refuses for the lane
  instead. The wizard needs both, but looks only at staged files and the one open document. It works
  once one is staged and the other is open or staged. Found by reading; not run in Unity. **Fix:**
  Have the wizard request the documents it needs from the server, wait for the replies and then build
  the bundle.
  [TacSimContentStudioModal.cs:1914](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModal.cs#L1914),
  [TacSimContentStudioModal.cs:1043](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModal.cs#L1043),
  [TacSimContentStudioModal.cs:1020](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModal.cs#L1020)
- **B-212. Unity's `New Wizard` on the NPCs, Quests and Workspace tabs creates a station.** (Unity,
  studio; since [#1712](https://github.com/conclavio/rustmush/pull/1712)) On the Quests tab, click
  `New Wizard` and expect a quest pack. A new station pack is staged instead. Only the units, looks,
  components and corridor tabs have their own branch, and every other tab falls through to the station
  wizard. The quest, cast, corridor, arena, encounter, region and mind wizards exist, but no control reaches
  them. The button takes no input, so the names are fixed. Found by reading; not run in Unity.
  **Fix:** Map each tab to its own wizard with a small form for name and slug, and disable the button
  where no wizard exists.
  [TacSimContentStudioModal.cs:1927](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModal.cs#L1927),
  [TacSimContentStudioModal.cs:1878](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModal.cs#L1878),
  [TacSimContentStudioModal.cs:819](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModal.cs#L819)
- **B-213. Unity's `Form View` button hides the quest graph or corridor map for the rest of the
  session.** (Unity, studio; since [#1704](https://github.com/conclavio/rustmush/pull/1704)) Click
  `Form View` on the Quests or NPCs tab. The graph, action chips and dialogue preview disappear and do
  not come back until the client restarts. The `Form` button on the Corridor tab hides the map and
  claims view in the same way. Both buttons only ever hide the view, and changing tab, closing the
  studio or logging out does not reset it. The form editor still works. Found by reading. **Fix:**
  Make each button a toggle that stays visible in both modes.
  [TacSimContentStudioModal.cs:3385](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModal.cs#L3385),
  [TacSimContentStudioModal.cs:3403](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModal.cs#L3403),
  [TacSimContentStudioModal.cs:2007](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModal.cs#L2007)
- **B-214. Unity's studio has no control to revert or unstage a file, so stray edits go into the
  PR.** (Unity, studio; since [#1689](https://github.com/conclavio/rustmush/pull/1689)) An author
  clicks a paint cell by accident in one pack, then makes the edit they wanted in another. Every edit
  stages its file, and the PR sends the whole workspace. Undo helps only while that document is still
  open, because loading another clears the history. After that, only logging out or restarting removes
  it, and both lose all staged work. The functions that clear or prune files have no button. Found by
  reading. **Fix:** Add Revert and Unstage buttons for each file on the Workspace tab. Drop a staged
  file when it equals its baseline.
  [TacSimContentStudioModal.cs:2652](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModal.cs#L2652),
  [TacSimContentStudioModal.cs:2692](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModal.cs#L2692),
  [TacSimContentStudioModal.cs:2501](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModal.cs#L2501)

### Server (13)

- **B-215. Vent Coolant and Decoy look ready outside a combat bubble, but the server always refuses
  them there.** (web, Unity, server; since [#1924](https://github.com/conclavio/rustmush/pull/1924)) A
  pilot mines an unleased rock for five laser cycles. With Tactical expanded, the web deck shows
  Thermal Overload with a Vent Coolant button. The button sends `+helm/coolant`, and the server
  answers "No active space bubble for this ship." Decoy is refused the same way. The feed reports
  mining bloom as hull heat, and neither client checks for a bubble. The web evaluators were run in
  node; Unity and the server were read. **Fix:** Pass the bubble state into the engineering and alert
  evaluators in both clients, and disable the controls with a reason when there is no bubble. Label
  mining bloom separately, with no coolant action.
  [space-fire.ts:434](../../web/src/lib/tacsim/space-fire.ts#L434),
  [space-fire.ts:269](../../web/src/lib/tacsim/space-fire.ts#L269),
  [TacsimSceneDeck.svelte:1696](../../web/src/components/TacsimSceneDeck.svelte#L1696)
- **B-216. Content files holding whole-number floats always fail PR preflight as drift, and their
  kept old versions are refused.** (studio, web, Unity, server; since
  [#1812](https://github.com/conclavio/rustmush/pull/1812)) Staff edit the corridor pack and run
  preflight. It reports upstream drift although nothing changed, and that blocks the PR. With "Keep
  vN" on, the server refuses the whole submission. JavaScript turns `0.0` into `0`, so the baseline
  hash and the old digest no longer match. Several shipped files are affected, the lane pack among them. Workaround: skip preflight
  and untick "Keep vN". The web path was reproduced in node; Unity and the server were read. **Fix:**
  Have the server send the source text's hash with each document and take that back as the baseline.
  Build the old-version snapshot on the server from the base branch file.
  [workspace-pr.ts:209](../../web/src/lib/content/workspace-pr.ts#L209),
  [workspace-pr.ts:325](../../web/src/lib/content/workspace-pr.ts#L325),
  [content_pr.rs:1169](../../crates/mush-net-web/src/content_pr.rs#L1169)
- **B-217. An edited house mind envelope and its manifest cannot both pass Check, so the change
  cannot ship from the studio.** (studio, web, server; since
  [#1870](https://github.com/conclavio/rustmush/pull/1870)) Staff edit a house mind envelope and put
  the new file's digest in the manifest. Check refuses it. For a staged envelope the server hashes the
  shipped text. For a published one it hashes the JSON without the final newline that the committed
  file has. A digest copied from the error text passes Check, but the launch loader then refuses the
  files. The digests were computed separately; the server path was read. **Fix:** Hash the exact bytes
  a PR writes, sorted JSON plus one newline, in the server's sibling check. Send staged siblings with
  the Check request. [content_studio.rs:2821](../../crates/tacsim/src/content_studio.rs#L2821),
  [content_studio.rs:2938](../../crates/tacsim/src/content_studio.rs#L2938),
  [mind-envelope-studio.ts:1450](../../web/src/lib/content/mind-envelope-studio.ts#L1450)
- **B-218. Publish tells staff a table was "Hot-reloaded" when the running game never reads it.**
  (studio, server; since [#1738](https://github.com/conclavio/rustmush/pull/1738)) Staff lower a
  raider's hull count, publish, and read "Hot-reloaded standalone table". The next raider is
  unchanged. Only `market/goods.json` really reloads. Other tables go into a store that only the
  studio reads, and the game keeps its compiled copies. The message is older, but this period extended
  it to raiders, scenarios, relay service, looks, the workshop tariff and house minds. Checked by
  reading. **Fix:** For every table except goods, say that it is staged in the studio only and takes
  effect after commit and redeploy.
  [content_studio.rs:3668](../../crates/tacsim/src/content_studio.rs#L3668),
  [content_studio.rs:3652](../../crates/tacsim/src/content_studio.rs#L3652),
  [store.rs:373](../../crates/tacsim/src/store.rs#L373)
- **B-219. `+helm/repair` is free and instant, yet drive and radiator damage returns while other
  damage skips the repair bay.** (server, web, Unity; since
  [#1924](https://github.com/conclavio/rustmush/pull/1924)) A crew repairs a drive crit and reads that
  it is restored. If the drive has lost enough internals, the next hit brings the crit back. A drive
  or radiator crit carried into the bubble also returns in the next one. Point-defense and sensor
  crits stay cleared, so the bay never bills them. The repair only removes the bubble's entry, with no
  cost or delay. Lost internals and armor still persist. Checked by reading. **Fix:** Decide whether
  this is a temporary patch or a full repair. Then make check-in, check-out and the re-raise rule
  agree with that, and give the repair a time or parts cost.
  [bubble.rs:1995](../../crates/tacsim/src/space/bubble.rs#L1995),
  [bubble.rs:1254](../../crates/tacsim/src/space/bubble.rs#L1254),
  [custody.rs:736](../../crates/tacsim/src/space/custody.rs#L736)
- **B-220. Outside a combat bubble the cockpit reports a damaged ship as having no damaged
  subsystems.** (server, Unity, web; since [#1924](https://github.com/conclavio/rustmush/pull/1924)) A
  ship leaves a combat bubble with drive and sensor crits. Unity then shows a green "SYS NOMINAL", and
  the web strip shows no damage. The crew learns of the crits only when the next bubble opens. The
  cockpit feed used outside bubbles sends a fixed empty list, although the ship record it is built
  from holds the crits. Checked by reading. **Fix:** Send the ship's real crits in this feed. Gate the
  repair buttons on an active bubble at the same time, or the clients will offer repairs that the
  server refuses. [commands.rs:1427](../../crates/tacsim/src/space/commands.rs#L1427),
  [commands.rs:1349](../../crates/tacsim/src/space/commands.rs#L1349),
  [custody.rs:765](../../crates/tacsim/src/space/custody.rs#L765)
- **B-221. The small holotank on the cockpit canopy plots rocks and torpedoes in the wrong place
  around your ship.** (terminal; since [#1722](https://github.com/conclavio/rustmush/pull/1722)) In
  the shipped cluster fixture your ship is at x 3.8 km and a rock is at 1.2 km. The inset draws the
  rock on the wrong side of you. It fixes your ship at the center but plots everything else from raw
  coordinates. The main tank is correct, and so is free flight. The older version had the same offset
  but also drew your ship's true position. Checked by reading. **Fix:** Subtract your ship's position
  from each contact and torpedo before projecting it.
  [holotank.rs:675](../../crates/mush-pixel/src/holotank.rs#L675),
  [holotank.rs:668](../../crates/mush-pixel/src/holotank.rs#L668),
  [holotank.rs:604](../../crates/mush-pixel/src/holotank.rs#L604)
- **B-222. The `#` marker says "Available for crew" over an NPC who has already been hired.** (web,
  Unity, terminal, server; since [#2364](https://github.com/conclavio/rustmush/pull/2364)) One player
  hires Ilya Mendes in the Slack Line. Until Ilya boards, everyone in the room still sees "Available
  for crew". Clicking the marker sends `+sortie/crew`, which leaves Ilya out. The marker repeats every
  check the hiring list makes except the one for an existing contract. The server still refuses a
  second hire, so the harm is a false offer. Checked by reading. **Fix:** Use one shared eligibility
  check for the marker and the hiring list, including the contract lookup.
  [mod.rs:188](../../crates/tacsim/src/detachment/crew/mod.rs#L188),
  [mod.rs:167](../../crates/tacsim/src/detachment/crew/mod.rs#L167),
  [panel.rs:472](../../crates/tacsim/src/quest/panel.rs#L472)
- **B-223. Store, Load and Stow All are offered for ship parts and lot-held goods, and the server
  refuses the move.** (web, Unity, terminal, server; since
  [#1360](https://github.com/conclavio/rustmush/pull/1360)) A docked ship carries one design part. The
  locker pane offers to store it and sends `@inv/move`, which the server refuses. The hold and locker
  lists count pooled units and lots together, but the move command takes from the pool only. Parts are
  never pooled. For bulk goods held partly in lots, moving all of them fails too. Nothing is lost. The
  web planner was run in node; the refusal was traced by reading. **Fix:** Send the movable (pooled)
  quantity for each row and have the clients cap on it, or let `@inv/move` relocate whole lots.
  [ship.rs:2137](../../crates/tacsim/src/port/ship.rs#L2137),
  [pool.rs:626](../../crates/mush-inventory/src/pool.rs#L626),
  [trade.ts:5434](../../web/src/lib/tacsim/trade.ts#L5434)
- **B-224. With push enabled, a second studio PR under the same branch name fails with a 502
  error.** (studio, web, Unity, server; since
  [#1870](https://github.com/conclavio/rustmush/pull/1870)) Staff open a second PR with the default
  branch name while the first branch is still on origin. Git rejects the push and the server returns
  502. The name check looks only at local branches, and the server deletes its local branch after each
  push. Clicking again works, because the failed try leaves a local branch behind. This needs
  `content_studio_pr_push`, which is off by default. The git sequence was replayed against a bare
  origin. **Fix:** Always add the random suffix to the branch name, or check origin's branches as
  well. Add a test with push enabled.
  [content_pr.rs:660](../../crates/mush-net-web/src/content_pr.rs#L660),
  [content_pr.rs:748](../../crates/mush-net-web/src/content_pr.rs#L748),
  [WorkspacePrDrawer.svelte:321](../../web/src/components/WorkspacePrDrawer.svelte#L321)
- **B-225. When a studio push works but opening the PR fails, staff see a plain success or an error
  that hides the push.** (studio, web, server; since
  [#1698](https://github.com/conclavio/rustmush/pull/1698)) If `gh` is missing or refused, staff read
  "Committed 3 file(s) to branch" and nothing says that no PR was opened. The suggested next command
  pushes a local branch the server has already deleted, so it fails. If `gh` times out, staff see an
  error that does not mention the pushed branch. This needs `content_studio_pr_push`, which is off by
  default. The push error was reproduced; the `gh` paths were read. **Fix:** Return a PR error field
  and show it. After a successful push, suggest only the `gh pr create` step, and never report a `gh`
  failure as a total failure. [content_pr.rs:975](../../crates/mush-net-web/src/content_pr.rs#L975),
  [content_pr.rs:958](../../crates/mush-net-web/src/content_pr.rs#L958),
  [content_pr.rs:857](../../crates/mush-net-web/src/content_pr.rs#L857)
- **B-226. Publishing an arena reports success, but matches keep using the old zones, spots and tank
  cells.** (studio, server; since [#1748](https://github.com/conclavio/rustmush/pull/1748)) Staff move
  a key spot and a tank in an arena and publish. The studio says it was applied, and the stock tanks
  move. The next match still uses the old spots and zones, and the arena reset puts the tanks back.
  This publish path stores the pack but never rebuilds the definitions that matches read. The edit
  works after commit and redeploy. Checked by reading. **Fix:** In this publish branch, check and then
  call `TacsimStore::stage_pack`, as the ground editor does, for packs that hold catalog kinds.
  [content_studio.rs:3731](../../crates/tacsim/src/content_studio.rs#L3731),
  [store.rs:2126](../../crates/tacsim/src/store.rs#L2126),
  [store.rs:1921](../../crates/tacsim/src/store.rs#L1921)
- **B-227. A pack created and published in the studio never appears in the studio's own catalog.**
  (studio, server; since [#1712](https://github.com/conclavio/rustmush/pull/1712)) Staff create a
  station with the wizard and publish it. Another staff member opens the studio and cannot find it,
  because the catalog lists only the compiled-in documents. Reading a new unit or arena pack back by
  id also returns a `packs/` path instead of its real folder. The author's own staged copy keeps the
  right path. The catalog loop is older; the wizards that create such packs are new. Checked by
  reading. **Fix:** Add live packs that are not compiled in to the catalog, and work out the folder
  from the manifest and entry kinds.
  [content_studio.rs:1291](../../crates/tacsim/src/content_studio.rs#L1291),
  [content_studio.rs:1272](../../crates/tacsim/src/content_studio.rs#L1272),
  [content_studio.rs:1801](../../crates/tacsim/src/content_studio.rs#L1801)

## 6. P3, by area

### Trade desks and planners (54)

- **B-228. File Claim by place number sends a subject the server cannot read.** (web; since
  [#1942](https://github.com/conclavio/rustmush/pull/1942)) Staff who file on a place send `#42`, but
  the server accepts only `place:42`, and typing that disables the button. Deposit ids work.
  Reproduced in node. The Unity builder has the fault but no caller. **Fix:** Write `place:<n>` for a
  place number in both builders, accept the prefixed form, and show the option to staff only.
  [economy.ts:8912](../../web/src/lib/tacsim/economy.ts#L8912),
  [TacsimPortModals.svelte:1764](../../web/src/components/TacsimPortModals.svelte#L1764)
- **B-229. A stopped or cut batch of commands never says how many were not sent.** (web; since
  [#1874](https://github.com/conclavio/rustmush/pull/1874)) Switching modal clears a batch, and a
  broad refusal match can abort it. Neither caller reports the dropped commands, so a sailing plan can
  be half filed. Reproduced in node. The window is short. **Fix:** Report how many commands were not
  sent and why. Clear the queue when the modal closes, not when it changes.
  [TacsimPortModals.svelte:1505](../../web/src/components/TacsimPortModals.svelte#L1505),
  [TacsimPortModals.svelte:1500](../../web/src/components/TacsimPortModals.svelte#L1500)
- **B-230. Fallback goods sizes in both clients disagree with goods.json, so a haul can be wrongly
  shown as fitting the hold.** (web, Unity; since
  [#1886](https://github.com/conclavio/rustmush/pull/1886)) The fallback volumes are wrong for 11
  goods, such as torpedo (500 L, not 600 L). They apply only when the live goods entry is missing.
  Unity's munitions table has three undisplayed wrong sizes. **Fix:** Generate both tables from
  goods.json, or add a test that compares them. Show the fit as unknown when the live definition is
  missing. [economy.ts:1482](../../web/src/lib/tacsim/economy.ts#L1482),
  [economy.ts:1587](../../web/src/lib/tacsim/economy.ts#L1587)
- **B-231. Unity shows some percentages one point lower than the web client at exact halves.**
  (Unity) Several Unity builders call bare `Math.Round`, which rounds halves to even; the web rounds
  them up. A magazine at 125 of 200 rounds shows 62% in Unity and 63% on the web. Cosmetic only.
  **Fix:** Use the existing `TacSimTradeAndShipState.RoundHalfUp` helpers at these sites, and add a
  lint against bare `Math.Round` in the builders.
  [TacSimEconomyParsers.cs:3457](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L3457),
  [TacSimEconomyParsers.cs:11939](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L11939)
- **B-232. The workshop labor card quotes a 1.2x local rate at ports that have no workshop.** (web,
  Unity; since [#2052](https://github.com/conclavio/rustmush/pull/2052)) Every venue except Stickney
  gets the Ceres multiplier. At Luna or Isidis the card reads `Port 1.2x Labor (480 cr Refit vs 400 cr
  Stickney)`, but content gives a workshop only to Ceres and Stickney. **Fix:** Return a "no workshop
  here" status for venues without a workshop.
  [economy.ts:32164](../../web/src/lib/tacsim/economy.ts#L32164),
  [economy.ts:32188](../../web/src/lib/tacsim/economy.ts#L32188)
- **B-233. The relay coverage card says the Malapert trunk is live at extraction sites that no relay
  covers.** (web, Unity; since [#2054](https://github.com/conclavio/rustmush/pull/2054)) Coverage is
  computed as "not Titan and not Isidis", so Freeport Commons, Occator and Kerwan show `Fixed Malapert
  Trunk Live`. The shipped relay content lists no rooms at those sites. **Fix:** Use an allow-list of
  covered venues, or read coverage from the server.
  [economy.ts:32381](../../web/src/lib/tacsim/economy.ts#L32381),
  [TacSimEconomyParsers.cs:25187](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L25187)
- **B-234. Two reference cards show a goods count of 45 instead of 53, and an 11-day stores figure
  that should be 12.** (web, Unity; since [#2051](https://github.com/conclavio/rustmush/pull/2051))
  The goods card says `45 Goods`; goods.json has 53. The passenger card budgets `11d provisions`, but
  the server rounds the 11.02-day Ceres to Stickney leg up to 12 crew-days, a 10 cr difference.
  **Fix:** Derive the goods count from the feed or generated content, and use one crew-day helper that
  rounds up. [economy.ts:32122](../../web/src/lib/tacsim/economy.ts#L32122),
  [economy.ts:32108](../../web/src/lib/tacsim/economy.ts#L32108)
- **B-235. Chartered pilots see a wrong gain and break-even price on the bid versus ask card.**
  (web, Unity; since [#2001](https://github.com/conclavio/rustmush/pull/2001)) The card takes the
  Co-op share over its own reference table; the server uses the program's references. Metal ore is 70
  cr here and 35 cr there. The wrong net total is not displayed. **Fix:** Use the reference price the
  server sends per cargo line, apply the share only to goods in the program hull's hold, and add the
  10 cr listing floor. [economy.ts:21964](../../web/src/lib/tacsim/economy.ts#L21964),
  [economy.ts:21860](../../web/src/lib/tacsim/economy.ts#L21860)
- **B-236. The module craft card overstates profit by assuming a vendor buys the whole batch at
  once.** (web, Unity; since [#1998](https://github.com/conclavio/rustmush/pull/1998)) It values all
  10 ECM pods at the buyback price, but each vendor takes 4 at once, then 1 an IC day. It also invents
  a buyback for core modules. The batch still pays. **Fix:** Value only the live bid quantity at the
  bid, show the rest as days to sell, and remove the buyback for core modules.
  [economy.ts:21280](../../web/src/lib/tacsim/economy.ts#L21280),
  [economy.ts:21278](../../web/src/lib/tacsim/economy.ts#L21278)
- **B-237. The process mill card claims a 40 t a day intake for Stickney volatiles that content does
  not have.** (web, Unity; since [#2018](https://github.com/conclavio/rustmush/pull/2018)) The card
  says `40t/d intake`, but that bid takes 9,600 t and has no refresh. Fallback source prices for
  strategic and carbon ore are also too low, though those rows are never displayed. **Fix:** Show the
  bid's real intake, and use the vendors' actual asks as the fallback source prices.
  [economy.ts:25755](../../web/src/lib/tacsim/economy.ts#L25755),
  [economy.ts:25907](../../web/src/lib/tacsim/economy.ts#L25907)
- **B-238. The orbital mining card values an 86 t hold of strategic ore at a bid that takes only 12
  t.** (web, Unity; since [#2007](https://github.com/conclavio/rustmush/pull/2007)) The card promises
  `51,600cr / 86t hold`. Each strategic ore bid takes 12 t, then 2 t an IC day. An M-type rock also
  yields metal ore unless the player names the family. **Fix:** Cap the gross at the visible bid
  quantity, and include the ore family word in the mining advice.
  [economy.ts:23171](../../web/src/lib/tacsim/economy.ts#L23171),
  [economy.ts:23216](../../web/src/lib/tacsim/economy.ts#L23216)
- **B-239. The workshop schedule card ignores jammed parts and shows local prices where there is no
  workshop.** (web, Unity; since [#2022](https://github.com/conclavio/rustmush/pull/2022)) A jammed
  part counts as no damage here, while the tariff auditor bills 200 cr for the same part. Isidis,
  which has no workshop, still gets a `Workshop schedule (1.00x)` price list. **Fix:** Share one
  condition classifier that includes `jammed`, and add a no-workshop state.
  [economy.ts:26565](../../web/src/lib/tacsim/economy.ts#L26565),
  [economy.ts:26540](../../web/src/lib/tacsim/economy.ts#L26540)
- **B-240. The mining site card says claims are ready before the license is known, and misstates the
  pre-worked blocks.** (web, Unity; since [#2010](https://github.com/conclavio/rustmush/pull/2010))
  While the license state is unread, `Open Claims Ready` ignores the 2,500 cr license fee. The card
  also says only Commons blocks A to D are 40% worked; in content all sixteen are. **Fix:** Test
  affordability against the total with the license until a license is confirmed, and say that all
  Commons blocks are 40% worked. [economy.ts:24023](../../web/src/lib/tacsim/economy.ts#L24023),
  [economy.ts:24062](../../web/src/lib/tacsim/economy.ts#L24062)
- **B-241. The customs card drops its restricted-goods warning for strategic ore when the player
  holds any mining claim.** (web, Unity; since
  [#2004](https://github.com/conclavio/rustmush/pull/2004)) With an active license and one ice claim,
  the card treats strategic ore as papered. The server needs a live claim on a strategic rock in an
  orbital cluster, so it refuses the public sale. **Fix:** Match each claim's site and block against
  the strategic cluster rocks, or say that the papers are not verified.
  [economy.ts:22246](../../web/src/lib/tacsim/economy.ts#L22246),
  [TacSimEconomyParsers.cs:19126](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L19126)
- **B-242. The carrier journey desk cannot dry-run an authored route, and its Depart button cannot
  work for lane routes.** (web, Unity; since [#1954](https://github.com/conclavio/rustmush/pull/1954))
  Plan and Depart stay disabled until legs are typed, but the server refuses any place list on an
  authored route. Depart on a lane route is refused by design; ships leave through `+ship/undock`.
  **Fix:** Make legs optional for `@journey/plan`, and remove Depart or limit it to carriers that can
  use it. Fix the test that pins the refused form.
  [economy.ts:11849](../../web/src/lib/tacsim/economy.ts#L11849),
  [economy.ts:11861](../../web/src/lib/tacsim/economy.ts#L11861)
- **B-243. After Inspect Plan, the sortie draft box keeps an old revision and later draft commands
  are refused.** (web, Unity; since [#1952](https://github.com/conclavio/rustmush/pull/1952)) Inspect
  Plan fills the draft box with id and revision, and the box overrides the latest parsed revision.
  After one edit, Activate is refused until the player clears the box or inspects again. **Fix:**
  Store only the draft id and take the revision from the latest parsed row, or clear the box when an
  edit is sent.
  [TacsimPortModals.svelte:1889](../../web/src/components/TacsimPortModals.svelte#L1889),
  [TacsimPortModals.svelte:10708](../../web/src/components/TacsimPortModals.svelte#L10708)
- **B-244. The web doctrine library never shows its cards because each page arrives as one
  multi-line message.** (web; since [#1954](https://github.com/conclavio/rustmush/pull/1954)) The
  parser tests the whole message against single-line patterns, so no lesson card or `Read Card` button
  appears and the notice bar holds the entire page. Unity splits the lines first. **Fix:** Split
  incoming system messages on newlines before folding them, centrally in `observeSys`.
  [economy.ts:12362](../../web/src/lib/tacsim/economy.ts#L12362),
  [economy.ts:12402](../../web/src/lib/tacsim/economy.ts#L12402)
- **B-245. The sortie History button always gets a usage error about launching.** (web; since
  [#1952](https://github.com/conclavio/rustmush/pull/1952)) The button sends a bare `+sortie/history`,
  but the server requires a unit and flight number. Its refusal describes `+sortie/launch`, so the
  player is not told what is missing. **Fix:** Remove the bare button and offer history per slot from
  the hint that `+sortie/operation` prints.
  [economy.ts:11206](../../web/src/lib/tacsim/economy.ts#L11206),
  [TacsimPortModals.svelte:10598](../../web/src/components/TacsimPortModals.svelte#L10598)
- **B-246. The treasury desk hides the 20-row cut-off and the outcome of payments that need
  approval.** (web, Unity; since [#1935](https://github.com/conclavio/rustmush/pull/1935)) The notice
  pattern does not match the server's `(3 more)`, `Approval required: request #9` or `Approved request
  #9` lines. A partial list looks complete, and the desk shows no approval result. Scrollback has the
  text. **Fix:** Match the server's real strings, and show a truncated flag on each list.
  [economy.ts:7669](../../web/src/lib/tacsim/economy.ts#L7669),
  [TacSimEconomyParsers.cs:6382](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L6382)
- **B-247. Launching a rig with an organization but no mind sends a command the server rejects.**
  (web, Unity; since [#1927](https://github.com/conclavio/rustmush/pull/1927)) The builder produces
  `+tv/1 launch org=acme go`, and the server answers with usage because `org=` needs `mind=`. It also
  deletes spaces inside a mind name instead of rejecting them. **Fix:** Leave out `org=` unless a mind
  is set, reject spaces in the mind name, and share one builder for `+tv launch`.
  [economy.ts:7362](../../web/src/lib/tacsim/economy.ts#L7362),
  [QuarryScreen.svelte:2009](../../web/src/components/QuarryScreen.svelte#L2009)
- **B-248. Mind check results from different drafts and runs pile up with no label.** (web, Unity;
  since [#1954](https://github.com/conclavio/rustmush/pull/1954)) Each check report is added to the
  desk and none is cleared when a new check is queued. Old faults and new clean results for the same
  picture appear together with no draft name. **Fix:** Clear the reports on `Authoring job N queued.`
  and record which draft was checked. [economy.ts:12288](../../web/src/lib/tacsim/economy.ts#L12288),
  [TacSimEconomyParsers.cs:10628](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L10628)
- **B-249. Proving runs that were interrupted still offer a Cancel button.** (web, Unity; since
  [#1954](https://github.com/conclavio/rustmush/pull/1954)) The client's list of finished states lacks
  `Interrupted`, which the server treats as terminal, so the row offers `@mind/cancel 4` for a stopped
  run. A run already being canceled also keeps the button. **Fix:** Add `Interrupted` to the finished
  states, and hide Cancel for `CancelRequested`.
  [economy.ts:12329](../../web/src/lib/tacsim/economy.ts#L12329),
  [TacSimEconomyParsers.cs:10676](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L10676)
- **B-250. Skipping a sailing order leaves it listed as pending until the plan is read again.**
  (web; since [#1357](https://github.com/conclavio/rustmush/pull/1357)) The client ignores `Order N
  will be passed over.` and the Skip button does not re-read the plan. A typed `+ship/order clear`
  also hides an order still being carried out. **Fix:** Send `+ship/orders` after a skip, and keep the
  named order when the cleared line says that it stays.
  [economy.ts:2727](../../web/src/lib/tacsim/economy.ts#L2727),
  [TacsimPortModals.svelte:30618](../../web/src/components/TacsimPortModals.svelte#L30618)
- **B-251. The active contracts card offers Deliver Haul to the shipper, who cannot deliver.** (web,
  Unity, server; since [#1359](https://github.com/conclavio/rustmush/pull/1359)) `+haul` lists hauls
  the player posted, took or handles for an organization, with no role shown. Every aboard row gets a
  Deliver button, but the server accepts delivery only from the pilot. **Fix:** Print the player's
  role in the server row, and show Deliver only for the pilot.
  [economy.ts:3385](../../web/src/lib/tacsim/economy.ts#L3385),
  [TacSimEconomyParsers.cs:2849](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L2849)
- **B-252. Withdrawing one haul or escort removes unrelated contract cards.** (web; since
  [#1359](https://github.com/conclavio/rustmush/pull/1359)) The client drops every stored block that
  contains the withdrawn id's digits. `+haul` arrives as one block, so withdrawing haul 7 clears haul
  17 too. The cards return at the next `+haul`. **Fix:** Split blocks into rows, and drop only the row
  whose id matches exactly. [economy.ts:3314](../../web/src/lib/tacsim/economy.ts#L3314),
  [economy.ts:3319](../../web/src/lib/tacsim/economy.ts#L3319)
- **B-253. The personal market desk loses the player's own listings when the reply is longer than 48
  lines.** (web; since [#1359](https://github.com/conclavio/rustmush/pull/1359)) With 32 own listings
  and 14 organization listings, the 48-line buffer drops the `Your listings:` header. The parser then
  ignores every own row, so those cards and their withdraw buttons disappear. **Fix:** Raise the cap
  above the server's longest reply, or never drop a section header while its rows remain.
  [economy.ts:4054](../../web/src/lib/tacsim/economy.ts#L4054),
  [economy.ts:4021](../../web/src/lib/tacsim/economy.ts#L4021)
- **B-254. Market quotes that have gone stay on the web desk with a live Accept button.** (web;
  since [#1359](https://github.com/conclavio/rustmush/pull/1359)) `+market/orders` prints no header,
  so the client only appends rows. A quote that vanishes from the reply stays listed as open. By
  reading, ended crew contracts have the same fault. **Fix:** Have the server print a header line for
  each list, or clear the matching buffer when the client sends the query.
  [economy.ts:4053](../../web/src/lib/tacsim/economy.ts#L4053),
  [economy.ts:3160](../../web/src/lib/tacsim/economy.ts#L3160)
- **B-255. Pricing a second batch while an unsupplied order is open counts its materials twice.**
  (web, Unity; since [#1991](https://github.com/conclavio/rustmush/pull/1991)) The supply card adds
  the latest quote's bill to every waiting order's shortfall. Quote, order and board refresh work
  correctly; only a new quote for the same recipe afterward doubles the need. **Fix:** Skip the
  quote's bill when an open order has the same recipe and facility, or label the two needs separately.
  [economy.ts:19579](../../web/src/lib/tacsim/economy.ts#L19579),
  [economy.ts:19587](../../web/src/lib/tacsim/economy.ts#L19587)
- **B-256. Trade planners compare unit counts with free tonnes, as if every unit weighed one
  tonne.** (web, Unity; since [#1960](https://github.com/conclavio/rustmush/pull/1960)) With invented
  listings, the corridor card recommended 50 hauler power plants of 30 t each for a 100 t hold.
  Shipped house listings do not reach this; it needs player listings or new content. **Fix:** Carry
  unit mass and volume per good, and divide the free kilograms and liters by them.
  [economy.ts:13900](../../web/src/lib/tacsim/economy.ts#L13900),
  [economy.ts:14621](../../web/src/lib/tacsim/economy.ts#L14621)
- **B-257. Voyage preflight can ask for more stores than the locker holds, so it never clears.**
  (web, Unity; since [#1972](https://github.com/conclavio/rustmush/pull/1972)) The stores requirement
  is never compared with locker capacity. Luna to Titan with two aboard needs 128 crew-days against a
  120 maximum, so the card stays on `Top Up Supplies`. The overstated flight-day table contributes.
  **Fix:** Cap the quote at free capacity, and say when the trip exceeds the stores locker.
  [economy.ts:16427](../../web/src/lib/tacsim/economy.ts#L16427),
  [economy.ts:16454](../../web/src/lib/tacsim/economy.ts#L16454)
- **B-258. The cargo mix planner reserves the wrong hold volume for accepted haul jobs.** (web,
  Unity; since [#1974](https://github.com/conclavio/rustmush/pull/1974)) The planner subtracts
  reserved kilograms from free liters. A 20 t metals job takes 8,000 L but 20,000 L is removed; a 20 t
  volatiles job takes 28,000 L, so the mix may not fit. **Fix:** Work out the reserved volume from the
  job's good and pass it as a separate argument.
  [economy.ts:16745](../../web/src/lib/tacsim/economy.ts#L16745),
  [TacSimEconomyParsers.cs:14307](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L14307)
- **B-259. The port tariff card always says import duty is 0% at Isidis today, whoever holds the
  port.** (web, Unity; since [#2059](https://github.com/conclavio/rustmush/pull/2059)) The sentence is
  fixed text, but the server charges 5% on listed Belt goods while the Republic holds Isidis. The card
  does state that rate, so only "today" becomes false. **Fix:** Read the duty and the holder from the
  server, or drop the word "today". [economy.ts:32963](../../web/src/lib/tacsim/economy.ts#L32963),
  [TacsimPortModals.svelte:16533](../../web/src/components/TacsimPortModals.svelte#L16533)
- **B-260. Collect All Ready stops without collecting the rest when one order's escrow is empty.**
  (web, Unity; since [#1883](https://github.com/conclavio/rustmush/pull/1883)) The server's success
  line `Order 5 is closed; its escrow was empty.` matches the client's refusal pattern on the word
  "closed", so later collects are dropped. Empty escrows are unusual. Unity shares the pattern.
  **Fix:** Treat that line as completion of the current collect, and match refusals per verb instead
  of by single words. [economy.ts:6721](../../web/src/lib/tacsim/economy.ts#L6721),
  [TacsimPortModals.svelte:29353](../../web/src/components/TacsimPortModals.svelte#L29353)
- **B-261. Accept Escort on the stacked jobs card sends a literal `<hull>` placeholder.** (web,
  Unity; since [#1974](https://github.com/conclavio/rustmush/pull/1974)) The card sends
  `+escort/accept 12 with=<hull> go` without filling in the ship. The server cannot parse that, so the
  job is not accepted. The main job board does fill it in. **Fix:** Pass the command through
  `resolveJobCommandWithHull`, and disable the button when no hull is known.
  [TacsimPortModals.svelte:13088](../../web/src/components/TacsimPortModals.svelte#L13088),
  [economy.ts:16919](../../web/src/lib/tacsim/economy.ts#L16919)
- **B-262. "File Claim" on the salvage advisor card only previews the claim and files nothing.**
  (web; since [#1976](https://github.com/conclavio/rustmush/pull/1976)) The card sends `+salvage/claim
  #<hull>` without `go`. The server prints a preview that ends with the full command, but the card has
  no second step. **Fix:** Label the button "Preview Claim", or use the salvage desk's two-click
  confirm that sends `go`. [economy.ts:17206](../../web/src/lib/tacsim/economy.ts#L17206),
  [TacsimPortModals.svelte:13184](../../web/src/components/TacsimPortModals.svelte#L13184)
- **B-263. "Hide" on several port desks does nothing once the desk has data.** (web; since
  [#1918](https://github.com/conclavio/rustmush/pull/1918)) Each desk shows when its open flag is set
  or it has data, and Hide clears only the flag. The wreck, journey, recovery, campaign and lot desks
  are affected. **Fix:** Render on the open flag alone and set it when a query is sent, or keep a
  dismissed flag that new data clears.
  [TacsimPortModals.svelte:9602](../../web/src/components/TacsimPortModals.svelte#L9602),
  [TacsimPortModals.svelte:10982](../../web/src/components/TacsimPortModals.svelte#L10982)
- **B-264. Salvage buttons still read "Confirm" after a field is edited, but the next click only
  arms again.** (web; since [#1926](https://github.com/conclavio/rustmush/pull/1926)) The label tests
  only the action prefix, while the handler compares the whole command. After an edit, "Confirm
  Authorize" sends nothing and looks unchanged. It fails safe: one more click sends the command.
  **Fix:** Compare the label against the same full key that the handler uses.
  [TacsimPortModals.svelte:8662](../../web/src/components/TacsimPortModals.svelte#L8662),
  [TacsimPortModals.svelte:1307](../../web/src/components/TacsimPortModals.svelte#L1307)
- **B-265. Haulage and Survey buttons on the job board ignore the venue the player selected.** (web;
  since [#1920](https://github.com/conclavio/rustmush/pull/1920)) Both buttons send fixed commands for
  the local port. They appear only on the banner after the guided tour. The 24-Week History tab also
  drops its selected venue. **Fix:** Build all three commands with the formatters that take the
  selected venue.
  [TacsimPortModals.svelte:8035](../../web/src/components/TacsimPortModals.svelte#L8035),
  [TacsimPortModals.svelte:8045](../../web/src/components/TacsimPortModals.svelte#L8045)
- **B-266. Unity's Industry advisor cards keep old prices and listing ids after a trade update.**
  (Unity; since [#1960](https://github.com/conclavio/rustmush/pull/1960)) A `port.trade` update
  refreshes the strips but not the cards. They stay stale until the next server line or a tab switch.
  The server refuses a sale on an old listing. **Fix:** Mark the advisor cards dirty when the trade
  state is bound, and rebuild them at most once per frame.
  [TacSimHudController.cs:8004](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimHudController.cs#L8004),
  [TacSimEconomyPanels.cs:14990](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L14990)
- **B-267. Many Unity cards spend money or end a contract on one click where the toolbar asks for
  confirmation.** (Unity; since [#1358](https://github.com/conclavio/rustmush/pull/1358)) DISCHARGE,
  job accept, FULL SVC, PAY NOW and similar card buttons act at once. Job accept adds `go`, so it
  skips the server's preview and can post a bond. **Fix:** Route card buttons that move money, end a
  contract or add `go` through `CreateConfirmButton`.
  [TacSimEconomyPanels.cs:14816](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L14816),
  [TacSimEconomyPanels.cs:14975](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L14975)
- **B-268. Unity shows no COLLECT button on a canceled or failed works order whose materials wait in
  escrow.** (Unity; since [#1354](https://github.com/conclavio/rustmush/pull/1354)) If no hold is
  docked at cancellation, the server keeps the materials for `+works/collect`. The card offers COLLECT
  only on ready orders. The toolbar's collect box still works. **Fix:** Offer a "Collect returned
  goods" button on closed orders that still hold goods.
  [TacSimEconomyPanels.cs:18171](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L18171),
  [TacSimEconomyPanels.cs:18179](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L18179)
- **B-269. Unity prints wrong cargo volumes and transit days because of a bad number format.**
  (Unity, studio; since [#1974](https://github.com/conclavio/rustmush/pull/1974)) The format `0.1`
  prints a whole number and then a literal 1. So 23.4 m3 reads 231 m3, and 32.4 days reads 321d in the
  staff unit designer. Run in .NET. **Fix:** Use the format `0.0` at both sites.
  [TacSimEconomyPanels.cs:19539](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L19539),
  [TacSimUnitDesignerView.cs:703](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimUnitDesignerView.cs#L703)
- **B-270. Unity cards can attest only a contract's first condition and release only an asset's
  first encumbrance.** (Unity; since [#1935](https://github.com/conclavio/rustmush/pull/1935)) ATTEST
  and RELEASE send a fixed number 1, so later conditions and encumbrances have no button. The older
  Order # and Debt # boxes also default to 1. **Fix:** Offer one button per condition and per
  encumbrance. Leave the Order # and Debt # boxes empty until the player gives a number.
  [TacSimEconomyPanels.cs:14306](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L14306),
  [TacSimEconomyPanels.cs:14308](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L14308)
- **B-271. Unity's bay job triage says the player is short of credits before the balance has
  arrived.** (Unity; since [#1960](https://github.com/conclavio/rustmush/pull/1960)) The triage treats
  an unknown balance as 0 credits, so selected repairs read as short by their full cost. Only the
  label is wrong; ordering still works. **Fix:** Pass a balance-known flag, as other cards do, and
  leave out the affordability note until it is true.
  [TacSimEconomyPanels.cs:17655](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L17655),
  [TacSimEconomyPanels.cs:17672](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L17672)
- **B-272. In Unity, using one card's button removes the other cards in that list.** (Unity; since
  [#1354](https://github.com/conclavio/rustmush/pull/1354)) Each command clears the tab's echoed
  lines, and the cards are parsed only from those lines. After PAY NOW on one debt, the other debts
  are gone until the player runs `+debts` again. **Fix:** Keep parsed state for each desk and replace
  it only when a reply for that desk arrives.
  [TacSimHudController.cs:11312](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimHudController.cs#L11312),
  [TacSimEconomyPanels.cs:13798](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L13798)
- **B-273. Unity's sortie roster lists slots twice when an operation report is on screen.** (Unity;
  since [#1952](https://github.com/conclavio/rustmush/pull/1952)) The slot pattern accepts any text as
  the controller, so operation report lines join the roster with a status sentence as controller. The
  web accepts only a player or NPC. Run in .NET. **Fix:** Use the stricter player-or-NPC pattern that
  the other Unity sortie parser has, and stop adding slots after an operation header.
  [TacSimEconomyParsers.cs:9755](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L9755),
  [TacSimEconomyParsers.cs:10007](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L10007)
- **B-274. A very large number in Unity's departure time field throws an error and leaves the
  preview stale.** (Unity; since [#1933](https://github.com/conclavio/rustmush/pull/1933)) The parser
  calls `int.Parse` on any run of digits, so `+99999999999h` overflows while the player types. The web
  treats it as invalid. This is unlikely in play. **Fix:** Use `int.TryParse` in both functions and
  return false when it fails.
  [TacSimEconomyParsers.cs:2596](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L2596),
  [TacSimEconomyParsers.cs:2639](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L2639)
- **B-275. Unity's customs and mining cards never recognize a valid prospecting license.** (Unity;
  since [#2004](https://github.com/conclavio/rustmush/pull/2004)) The cards never read the `+license`
  reply, and they do not understand an active extraction license line. A licensed pilot with strategic
  ore still sees "Verify License + Claim". **Fix:** Pass the state from `ParseAccountStandingLines`
  first, as the web does, and read the status word at the end of the extraction license line.
  [TacSimEconomyPanels.cs:20510](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L20510),
  [TacSimEconomyPanels.cs:20655](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L20655)
- **B-276. With no ship, Unity still advises on cargo and fuel as if the player had a 100 t hold and
  80 t tank.** (Unity, web; since [#1974](https://github.com/conclavio/rustmush/pull/1974)) Unity
  reads the missing limits as unknown and uses defaults, then offers `+market/buy propellant 20`. The
  web's fuel card has a smaller form of this and offers 1 t. **Fix:** Return a "no ship" plan with no
  commands when the feed has no ship. Use default capacities only when a ship is present but its
  limits are missing.
  [TacSimEconomyParsers.cs:14294](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L14294),
  [TacSimEconomyParsers.cs:18349](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L18349)
- **B-277. Unity trade cards show the current port as a raw id such as `ceres_port`.** (Unity; since
  [#1964](https://github.com/conclavio/rustmush/pull/1964)) The server sends the display name in
  `port_name`, but Unity reads that field only for bulletin quotes and uses the port id as the name.
  The web shows "Ceres Freeport". Commands are not affected. **Fix:** Store `port_name` in the Unity
  trade state and use it for display.
  [TacSimEconomyParsers.cs:14921](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L14921),
  [TacSimEconomyParsers.cs:12527](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L12527)
- **B-278. Two Unity workshop labels print a decimal comma on machines with a German or similar
  locale.** (Unity; since [#2015](https://github.com/conclavio/rustmush/pull/2015)) Both labels format
  a decimal without the invariant culture, so "1.2x Yard" becomes "1,2x Yard". The yard label was run
  under a German locale; the labor label was confirmed by reading. **Fix:** Format both numbers with
  `CultureInfo.InvariantCulture`.
  [TacSimEconomyParsers.cs:25114](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L25114),
  [TacSimEconomyParsers.cs:21422](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L21422)
- **B-279. Unity and the web show different Isidis import duty when propellant is in both the hold
  and the tank.** (Unity, web; since [#2004](https://github.com/conclavio/rustmush/pull/2004)) The web
  adds tank fuel to the hold's propellant. Unity counts the tank only when the hold has none. One test
  frame gave 14 cr and 8 cr. **Fix:** Use one rule in both clients. Counting only cargo and locker
  lots is closest to what a player would sell.
  [TacSimEconomyParsers.cs:19021](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L19021),
  [economy.ts:22170](../../web/src/lib/tacsim/economy.ts#L22170)
- **B-280. The mining-site card says a claim is affordable without counting the 2,500 cr license.**
  (Unity, web; since [#2010](https://github.com/conclavio/rustmush/pull/2010)) A player with 2,000 cr
  and an unknown license state sees "Open Claims Ready", but claiming needs a license. The card
  computes the total with the license and does not use it. **Fix:** Compare cash with the total that
  includes the license unless the license is known to be valid, and say so when its state is unknown.
  [TacSimEconomyParsers.cs:20450](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L20450),
  [TacSimEconomyParsers.cs:20494](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L20494)
- **B-281. The hull resale card says "Ready to List" to a player who has no hull.** (Unity, web;
  since [#2010](https://github.com/conclavio/rustmush/pull/2010)) The three checks look only for
  blockers, so they all pass with no ship. The advice then names a placeholder hull in `+market/post
  #<hull> price=<n>`. Both clients were run and do the same. **Fix:** Add a first check that fails
  when no hull id is known.
  [TacSimEconomyParsers.cs:20609](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L20609),
  [TacSimEconomyParsers.cs:20512](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L20512)

### Rule cards (30)

- **B-282. Wreck salvage card's button lists hull claims with `+salvage`; stranded cargo is
  recovered with `@salvage`.** (web, Unity; since
  [#2288](https://github.com/conclavio/rustmush/pull/2288)) The card explains recovering stranded lots
  but never names `@salvage`. Its button returns the player's hull claims instead. `Scan Wrecks`
  buttons elsewhere in the same web view send the right one. Read only. **Fix:** Send
  `@salvage/status` from this card and name `@salvage/recover` in its note.
  [economy.ts:54450](../../web/src/lib/tacsim/economy.ts#L54450),
  [TacSimEconomyParsers.cs:33199](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L33199)
- **B-283. The three rule rows built for nearly every rules card are never shown in either client.**
  (web, Unity; since [#2061](https://github.com/conclavio/rustmush/pull/2061)) All 441 web rules cards
  display only a status line, a note and buttons. About 1,320 detail rows ship and are tested but
  never drawn, so false text in them goes unseen. Dead weight only. **Fix:** Delete the rows and the
  unread fields with their tests, or render them once they are correct.
  [economy.ts:38766](../../web/src/lib/tacsim/economy.ts#L38766),
  [TacsimPortModals.svelte:18594](../../web/src/components/TacsimPortModals.svelte#L18594)
- **B-284. Player trade cards describe engine internals that give the player nothing to act on.**
  (web, Unity; since [#2085](https://github.com/conclavio/rustmush/pull/2085)) The Industry view, open
  to every player, explains snapshot tombstones, rating probe layouts and evidence rings. No
  per-player data or secret leaks. Whether players should read these is an owner's decision, not a
  proven defect. **Fix:** Remove the storage, staff and enforcement cards from the player view. Get a
  ruling on the ungoverned seal card, whose words the server comments keep off player surfaces.
  [TacsimPortModals.svelte:9248](../../web/src/components/TacsimPortModals.svelte#L9248),
  [economy.ts:35799](../../web/src/lib/tacsim/economy.ts#L35799)
- **B-285. Match ledger card says there are 35 event kinds; the server has 38.** (web, Unity; since
  [#2139](https://github.com/conclavio/rustmush/pull/2139)) The count was copied from an out-of-date
  server comment and was already wrong when the card was written. Tests pin 35 on both clients.
  Nothing depends on it. **Fix:** Drop the count from the card and its tests, and correct the server
  comment. [economy.ts:41119](../../web/src/lib/tacsim/economy.ts#L41119),
  [TacSimEconomyParsers.cs:28444](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L28444)
- **B-286. Sailing orders card lists four order types and leaves out `await tv`, the wait for rigs
  to park.** (web, Unity; since [#2066](https://github.com/conclavio/rustmush/pull/2066)) The note
  says a plan takes buy, sell, depart and stop. A mining pilot may conclude it cannot wait for rigs,
  though `+ship/order await tv` works. The server's usage line does list it. **Fix:** Add `await tv`
  to the note and set the count to five in both clients and their tests.
  [economy.ts:33893](../../web/src/lib/tacsim/economy.ts#L33893),
  [economy.ts:33863](../../web/src/lib/tacsim/economy.ts#L33863)
- **B-287. Haul, escort, license and port law cards have no button for the command they explain.**
  (web, Unity; since [#2064](https://github.com/conclavio/rustmush/pull/2064)) The haul card offers
  `+market`, `+ship` and `+coop` but never `+haul`; the others are alike. Buttons for all four
  commands exist elsewhere in the same window, so this is a convenience gap. **Fix:** Make each card's
  first button its own command: bare `+haul`, `+escort`, `+license` or `+law`.
  [economy.ts:33479](../../web/src/lib/tacsim/economy.ts#L33479),
  [economy.ts:33558](../../web/src/lib/tacsim/economy.ts#L33558)
- **B-288. Retrieval contract card never mentions the bond a player loses if the job lapses.** (web,
  Unity; since [#2114](https://github.com/conclavio/rustmush/pull/2114)) The note says lapsed jobs
  pass cleanly to Tycho Mutual. A lapse forfeits at least 20% of the fee, and a bay-held hull closes
  the job instead. The accept preview states the bond. **Fix:** State the bond and its forfeit in the
  note, and delete the unshown row that says there is no charge.
  [economy.ts:38793](../../web/src/lib/tacsim/economy.ts#L38793),
  [economy.ts:38766](../../web/src/lib/tacsim/economy.ts#L38766)
- **B-289. Workshop card says scrapping checks the carrier's hold; it checks the yard's store.**
  (web, Unity, server; since [#2152](https://github.com/conclavio/rustmush/pull/2152)) Only stripping
  checks the carrier's hold. A player refused because the yard's store is full looks in the wrong
  place. The server's older refusal line makes the same mistake and blames the carrier's hold.
  **Fix:** Limit the hold claim to stripping, and give scrapping its own refusal text that names the
  yard's store. [economy.ts:42247](../../web/src/lib/tacsim/economy.ts#L42247),
  [TacSimEconomyParsers.cs:28846](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L28846)
- **B-290. Core resale card says both parties must share a room; two rooms of one venue also work.**
  (web, Unity; since [#2158](https://github.com/conclavio/rustmush/pull/2158)) The server lets a
  stored core change hands when both people stand in one room or in rooms of one venue. Following the
  card only costs an extra walk. **Fix:** Change the wording to one room or one venue.
  [economy.ts:42745](../../web/src/lib/tacsim/economy.ts#L42745),
  [economy.ts:42743](../../web/src/lib/tacsim/economy.ts#L42743)
- **B-291. Constant sky card describes a still sky, while the shipped config runs real orbital
  motion.** (web, Unity; since [#2193](https://github.com/conclavio/rustmush/pull/2193)) The card says
  the default rate is 0, which is only the compiled fallback. The example config and the deploy
  template both set real motion. The card never reads the live rate. **Fix:** Say that the live game
  runs real motion and that `+chart` shows current distances, or send the live rate from the server.
  [economy.ts:45663](../../web/src/lib/tacsim/economy.ts#L45663),
  [economy.ts:45665](../../web/src/lib/tacsim/economy.ts#L45665)
- **B-292. Docking cards say a hard bounce costs 15 armor; the server adds more damage with speed.**
  (web, Unity; since [#2060](https://github.com/conclavio/rustmush/pull/2060)) 15 is the minimum. The
  server adds 1 point per 50 mm/s above 800 mm/s. A reviewer's calculation puts a full-thrust contact
  at about 55 to 65 of the Dray's 120 front armor. **Fix:** State it as 15 plus 1 per 50 mm/s above
  800 mm/s in both cards on both clients, and fix the tests that pin 15.
  [economy.ts:46561](../../web/src/lib/tacsim/economy.ts#L46561),
  [economy.ts:33053](../../web/src/lib/tacsim/economy.ts#L33053)
- **B-293. Port families card says nine state families are registered; the server registers
  sixteen.** (web, Unity; since [#2210](https://github.com/conclavio/rustmush/pull/2210)) The figure
  was copied from an out-of-date server comment. The card describes server storage, so a player cannot
  use it either way. **Fix:** Delete the card and correct the server comment.
  [economy.ts:47067](../../web/src/lib/tacsim/economy.ts#L47067),
  [economy.ts:47065](../../web/src/lib/tacsim/economy.ts#L47065)
- **B-294. Registry chronicle card describes an unlawful-fire trigger that cannot happen in play
  yet.** (web, Unity; since [#2185](https://github.com/conclavio/rustmush/pull/2185)) The card says
  unlawful fire in a hull's black box is chronicled. The server has a reader for that, but nothing in
  play writes such a line. The ungoverned core half is correct. **Fix:** Drop the black box clause
  until something in play produces those lines.
  [economy.ts:44981](../../web/src/lib/tacsim/economy.ts#L44981),
  [TacSimEconomyParsers.cs:29817](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L29817)
- **B-295. Hull mass card quotes one yard labor price; the Ceres yard charges far less.** (web,
  Unity, studio; since [#2231](https://github.com/conclavio/rustmush/pull/2231)) The card gives 68.75
  cr a work unit plus 25%, about 85.94 cr. By the server's cost formula Ceres is about 50.28 cr and
  Stickney 84.93 cr. `+yard/quote` shows the true fee. **Fix:** Drop the price from the card or show
  the fee from a live quote. Mark the server constant as a reference value only.
  [economy.ts:49165](../../web/src/lib/tacsim/economy.ts#L49165),
  [TacSimEconomyParsers.cs:31321](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L31321)
- **B-296. Bay card says carrier bay work costs the workshop's labor fee; away from port it is
  free.** (web, Unity; since [#2241](https://github.com/conclavio/rustmush/pull/2241)) The card is
  right only when docked at a port with a workshop. Elsewhere nobody is paid, and `+bay/fit` can fit a
  part from the hold. The live `+bay` reply prints no fee. **Fix:** State both cases: docked, with the
  fee and double time, and away from port, with no fee, double time and parts from the hold.
  [economy.ts:50035](../../web/src/lib/tacsim/economy.ts#L50035),
  [TacSimEconomyParsers.cs:31636](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L31636)
- **B-297. Compiled content card says 11 extension tables are loaded; the server loads 22.** (web,
  Unity; since [#2234](https://github.com/conclavio/rustmush/pull/2234)) The count was copied from an
  out-of-date server comment and was wrong when the card was written. It has no effect on play.
  **Fix:** Remove the count from the card and correct the server comment.
  [economy.ts:49425](../../web/src/lib/tacsim/economy.ts#L49425),
  [TacSimEconomyParsers.cs:31413](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L31413)
- **B-298. Deliberation card describes a pre-call cost guard that only the test harness uses.**
  (web, Unity; since [#2250](https://github.com/conclavio/rustmush/pull/2250)) The worst-call guard
  and the unit-minute table are used only from test code. Live squad calls are still limited, but by
  the language model service's own budget. **Fix:** Remove the card from the player view, or say that
  live calls stop on the service budget.
  [economy.ts:50897](../../web/src/lib/tacsim/economy.ts#L50897),
  [TacSimEconomyParsers.cs:31950](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L31950)
- **B-299. Two firing cards give an incomplete list of the reasons a shot is refused.** (web, Unity;
  since [#2247](https://github.com/conclavio/rustmush/pull/2247)) The arena firing card and the ground
  fire card both name four: no lock, cycling, empty and power. The server also refuses a shot for
  overheating, and for an unknown unit, a wreck, a missing mount or an unlawful shot. **Fix:** List
  every refusal in order, or say that the four are examples.
  [economy.ts:50643](../../web/src/lib/tacsim/economy.ts#L50643),
  [economy.ts:50641](../../web/src/lib/tacsim/economy.ts#L50641)
- **B-300. Conduct trial card shows a 120 s cap beside 60 repetitions without saying it is per
  trial.** (web, Unity; since [#2347](https://github.com/conclavio/rustmush/pull/2347)) Each of the 60
  trials must simulate 120 s, so a full suite is at least 7,200 s. The heading reads as if the whole
  suite stops at two minutes. No play depends on it. **Fix:** Write 60 trials of 120 s each in the
  heading, status line, note and unshown row.
  [economy.ts:62323](../../web/src/lib/tacsim/economy.ts#L62323),
  [TacsimPortModals.svelte:27241](../../web/src/components/TacsimPortModals.svelte#L27241)
- **B-301. Housing, campaign and faction cards offer generic buttons instead of the commands that
  show their state.** (web, Unity; since [#2362](https://github.com/conclavio/rustmush/pull/2362)) The
  housing hooks card offers `+coop`, `+credit` and `+ship`, which say nothing about housing. `+home`,
  `+seat`, `+muster` and `+faction` exist but appear nowhere in this web window. The buttons do what
  their labels say. **Fix:** Point each card at the command that reads its subject, or drop the
  buttons. [TacsimPortModals.svelte:27987](../../web/src/components/TacsimPortModals.svelte#L27987),
  [TacsimPortModals.svelte:27963](../../web/src/components/TacsimPortModals.svelte#L27963)
- **B-302. Hidden seat-token rule row says the driver token comes from seat coordinates, but the
  server mints it with a nonce.** (web, Unity, server; since
  [#2341](https://github.com/conclavio/rustmush/pull/2341)) Only the seed comes from the coordinates.
  The server adds a process nonce so the token cannot be forged. Players never see the row. It copies
  an older, stale module header in `seat.rs`. **Fix:** Correct the `seat.rs` module header first, then
  correct or delete the row and rename its boolean in both clients.
  [economy.ts:61501](../../web/src/lib/tacsim/economy.ts#L61501),
  [seat.rs:18](../../crates/mush-campaign/src/seat.rs#L18)
- **B-303. Hidden mind-renewal rule row calls 28 IC days the minimum offer length, but it is the
  default and the maximum.** (web, Unity, server; since
  [#2326](https://github.com/conclavio/rustmush/pull/2326)) The server accepts any length from 1
  second to 28 IC days. The displayed note is true at the shipped default. The missing minimum
  predates this text and matters only if an operator sets less. **Fix:** Reword the row to say 28 IC
  days by default and at most. If the 28-day minimum for absent players should bind, raise the lower
  bound in both server checks. [economy.ts:59547](../../web/src/lib/tacsim/economy.ts#L59547),
  [renewal_twin.rs:56](../../crates/mush-economy/src/renewal_twin.rs#L56)
- **B-304. Relay admission card lists a 48-message producer cap without saying it covers only Mail
  and Channel.** (web, Unity; since [#2344](https://github.com/conclavio/rustmush/pull/2344)) The note
  names four pools and then a 48 cap. The server tests that cap only for Mail and Channel. Tactical
  traffic is bounded by the 32-per-actor cap and a shared 112 non-control total. **Fix:** Say 48 each
  for Mail and Channel, and that Tactical is limited by the per-actor cap and the 112 non-control
  total. [economy.ts:61925](../../web/src/lib/tacsim/economy.ts#L61925),
  [economy.ts:61894](../../web/src/lib/tacsim/economy.ts#L61894)
- **B-305. Org card says a delegation must strictly narrow its source, but the server accepts an
  equal scope and limit.** (web, Unity; since
  [#2357](https://github.com/conclavio/rustmush/pull/2357)) The displayed note says `strict delegation
  narrowing`. The server returns `DelegationWiden` only when the scope or limit is wider than the
  source. An officer can pass on a grant unchanged. Only the wording is wrong. **Fix:** Say that a
  delegation may equal its source but never widen it, in the note and the rule row of both clients.
  [economy.ts:63581](../../web/src/lib/tacsim/economy.ts#L63581),
  [economy.ts:63567](../../web/src/lib/tacsim/economy.ts#L63567)
- **B-306. Three rule cards misstate the ungoverning fee, the loaner cooldown waiver and the lowest
  relay class.** (web, Unity; since [#2327](https://github.com/conclavio/rustmush/pull/2327),
  [#2340](https://github.com/conclavio/rustmush/pull/2340),
  [#2346](https://github.com/conclavio/rustmush/pull/2346)) A deployment can set an ungoverning fee
  other than the quoted 10,000; shipped content matches it. The loaner card omits the cooldown waiver
  for covered losses. A hidden row says Deferred demotes; it does not. **Fix:** Say the ungoverning
  fee is set by the shop, add the covered-loss waiver, and say Deferred is the lowest class.
  [economy.ts:59715](../../web/src/lib/tacsim/economy.ts#L59715),
  [economy.ts:61431](../../web/src/lib/tacsim/economy.ts#L61431)
- **B-307. Workshop contraband card describes field stripping and an owner clearance that players
  cannot perform.** (web, Unity; since [#2296](https://github.com/conclavio/rustmush/pull/2296)) The
  card restates library code that play does not reach. Only tests call the clearance or use the field
  strip modes. No ruled player path produces a hot part yet, so harm is small. **Fix:** Describe only
  `+bay/strip` in a berthed workshop, or remove the card from both clients.
  [economy.ts:55489](../../web/src/lib/tacsim/economy.ts#L55489),
  [economy.ts:55474](../../web/src/lib/tacsim/economy.ts#L55474)
- **B-308. Salvage and field condition cards state a 256-entry black box and a 1,024-unit fence that
  live play does not use.** (web, Unity; since
  [#2295](https://github.com/conclavio/rustmush/pull/2295),
  [#2296](https://github.com/conclavio/rustmush/pull/2296)) Ground salvage retired the 256-entry tape.
  The durable black box holds 4,096 lines by default, then refuses more. No live code uses the
  1,024-unit ledger. The 48-hour contest window is correct at default settings. **Fix:** Drop the tape
  and ledger claims, or replace them with the durable black box limit.
  [economy.ts:55295](../../web/src/lib/tacsim/economy.ts#L55295),
  [economy.ts:55423](../../web/src/lib/tacsim/economy.ts#L55423)
- **B-309. Core die card tells every player that uncertified dies skip quotas and where they can be
  fitted.** (web, Unity; since [#2321](https://github.com/conclavio/rustmush/pull/2321)) The note
  always shows, whatever the player has met. The text is true, and only staff issue these dies. No
  design ruling found says to hide it, so this is a judgment about spoilers. **Fix:** Ask the owner
  whether this is a spoiler. If so, remove the heirloom and gray die sentence from both clients.
  [economy.ts:58819](../../web/src/lib/tacsim/economy.ts#L58819),
  [TacSimEconomyParsers.cs:34798](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyParsers.cs#L34798)
- **B-310. Offense ledger card lists three kinds of evidence and leaves out the one used for unpaid
  transit duty.** (web, Unity; since [#2212](https://github.com/conclavio/rustmush/pull/2212)) The
  note and status label say Site, Audit and Receipt. The server has a fourth kind, Duty, and records
  it for every unpaid-duty offense. The web and Unity tests pin the wrong count of 3. **Fix:** Say
  four kinds (Site, Audit, Receipt, Duty) in both clients, and update the count in both tests.
  [economy.ts:47385](../../web/src/lib/tacsim/economy.ts#L47385),
  [economy.ts:47379](../../web/src/lib/tacsim/economy.ts#L47379)
- **B-311. The lot-hold rule and the sensor-ingress rule each appear as two near-identical cards
  sharing one status id.** (web, Unity; since
  [#2325](https://github.com/conclavio/rustmush/pull/2325),
  [#2332](https://github.com/conclavio/rustmush/pull/2332)) Each rule was written up twice, so the
  player sees the same card twice in different words. The shared status id has no effect today,
  because nothing outside tests reads it. **Fix:** Merge each pair into one card in both clients. If
  both must stay, give them distinct ids.
  [economy.ts:60376](../../web/src/lib/tacsim/economy.ts#L60376),
  [economy.ts:54382](../../web/src/lib/tacsim/economy.ts#L54382)

### Space, arena and replays (18)

- **B-312. The replay shortcut labels an ordinary blue win as red, on web and terminal.** (web,
  terminal; since [#1588](https://github.com/conclavio/rustmush/pull/1588)) The badge looks for `red`
  before `blue`, and the server writes `blue won (red eliminated)`. The match id and the replay
  command are correct. Run in node. **Fix:** Match the start of the outcome text, `red won` or `blue
  won`, and test against real `SIM HISTORY` lines.
  [groundCombatTactics.ts:271](../../web/src/lib/tacsim/groundCombatTactics.ts#L271),
  [ground_tactics.rs:1287](../../crates/mush-net-ssh/src/tui/ground_tactics.rs#L1287)
- **B-313. The web minimap never switches to orbital radar by itself in a combat bubble.** (web;
  since [#1434](https://github.com/conclavio/rustmush/pull/1434)) The minimap gets its radar trigger
  from `showBridgeVisor`, but it is mounted only when that value is false. The player must press Radar
  by hand, and the reset of that choice never runs. Read only. **Fix:** Pass whether the ship is in an
  active space bubble instead of `showBridgeVisor`.
  [TacsimSceneDeck.svelte:5388](../../web/src/components/TacsimSceneDeck.svelte#L5388),
  [TacsimSceneDeck.svelte:5344](../../web/src/components/TacsimSceneDeck.svelte#L5344)
- **B-314. Next Target in a web mining cluster says Lock next but orders a burn that drops the
  velocity match.** (web; since [#1446](https://github.com/conclavio/rustmush/pull/1446)) For a rock
  the button sends `+helm/approach`, which costs 12 m/s and clears the match when no drones are out.
  It is enabled for Tactical and EW, who are refused, and disabled for Helm. **Fix:** Let cycling
  select a rock without ordering anything, or label it Approach next, gate it on the movement seat and
  confirm when a rock is matched.
  [TacsimSceneDeck.svelte:4443](../../web/src/components/TacsimSceneDeck.svelte#L4443),
  [space-fire.ts:1271](../../web/src/lib/tacsim/space-fire.ts#L1271)
- **B-315. Web heading and flank buttons stay enabled on an immobilized hull and are always
  refused.** (web; since [#1590](https://github.com/conclavio/rustmush/pull/1590)) With the tracks
  gone, Face Target and the flank buttons still look live and return `HEADING refused. Your tank
  cannot move.` Their guard omits the immobile flag that the speed controls check. Read only. **Fix:**
  Add `frame.immobile` to `steeringBlocked`, or use `motionBlocked` for the heading controls.
  [CockpitScreen.svelte:319](../../web/src/components/CockpitScreen.svelte#L319),
  [CockpitScreen.svelte:2027](../../web/src/components/CockpitScreen.svelte#L2027)
- **B-316. Squad order, Drive Hold and map spot buttons on the web never show as active.** (web;
  since [#1413](https://github.com/conclavio/rustmush/pull/1413)) The orders work, but the pressed
  state never appears. The server sends no standing order for a piloted hull, and the motor goal is a
  cell or null, never `hold` or a spot letter. **Fix:** Read the squad state from `frame.detachment`,
  compare spots by cell, and drop the Drive Hold highlight or have the server report the hold.
  [CockpitScreen.svelte:418](../../web/src/components/CockpitScreen.svelte#L418),
  [CockpitScreen.svelte:357](../../web/src/components/CockpitScreen.svelte#L357)
- **B-317. Hits on an already dead section are missing from the web combat event list and visor
  flash.** (web; since [#1378](https://github.com/conclavio/rustmush/pull/1378)) The server sends
  `struck_spent` for a hit on a dead section. The impact callout handles it, but the event list and
  the incoming flash check only `struck`. Run in node. **Fix:** Handle `struck_spent` in both
  functions, with its own wording in the event list.
  [groundCombatTactics.ts:955](../../web/src/lib/tacsim/groundCombatTactics.ts#L955),
  [groundCombatTactics.ts:2735](../../web/src/lib/tacsim/groundCombatTactics.ts#L2735)
- **B-318. From a range, a web lobby preset's AI fill is refused and the old fill stays.** (web;
  since [#1385](https://github.com/conclavio/rustmush/pull/1385)) The preset sends `sim ai 4` before
  `sim mode skirmish`. The server refuses a fill while the center is set to a range, but the panel
  shows 4. A second click fixes it. **Fix:** Send the mode line first, then the AI fill.
  [groundCombatTactics.ts:225](../../web/src/lib/tacsim/groundCombatTactics.ts#L225),
  [TacsimPortModals.svelte:32861](../../web/src/components/TacsimPortModals.svelte#L32861)
- **B-319. Web copy buttons say Copied even when nothing reached the clipboard.** (web; since
  [#1396](https://github.com/conclavio/rustmush/pull/1396)) On a plain HTTP address, or with clipboard
  permission denied, Copy AAR and the wreck debrief copy still report success. Both ignore a missing
  clipboard and swallow the error. Read only. **Fix:** Set the copied state only after a successful
  awaited write. Otherwise show the text so the player can copy it by hand.
  [ReplayScreen.svelte:291](../../web/src/components/ReplayScreen.svelte#L291),
  [CockpitScreen.svelte:494](../../web/src/components/CockpitScreen.svelte#L494)
- **B-320. Pressing ABORT in Unity while a docking tape is being verified aborts the next docking
  run.** (Unity; since [#1613](https://github.com/conclavio/rustmush/pull/1613)) The click sets a flag
  that is not read while the tape waits. Starting a session does not clear it, so the next run aborts
  at once. The wait is normally short. Read only. **Fix:** Clear the pending abort and dampener flags
  whenever a docking session starts or stops, and disable ABORT while a tape is being verified.
  [SpaceFlightController.cs:4758](../../unity/Assets/_TacSim/Scripts/Runtime/Space/SpaceFlightController.cs#L4758),
  [SpaceFlightController.cs:4506](../../unity/Assets/_TacSim/Scripts/Runtime/Space/SpaceFlightController.cs#L4506)
- **B-321. Approach in the Unity command palette on a matched rock burns propellant and drops the
  match.** (Unity; since [#1539](https://github.com/conclavio/rustmush/pull/1539)) The server charges
  12 m/s and clears the match even for the rock already matched. One Unity path checks for this. The
  palette row and the older 3D rock click do not. Read only. **Fix:** Have the server refuse an
  approach to the rock already matched, before the propellant debit. Also share one matched-rock check
  across the Unity paths.
  [TacSimCommandPalette.cs:790](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimCommandPalette.cs#L790),
  [TacSimGameCoordinator.cs:418](../../unity/Assets/_TacSim/Scripts/Runtime/Core/TacSimGameCoordinator.cs#L418)
- **B-322. Unity counts switching point defense on or off as an intercept in the combat tally.**
  (Unity; since [#1436](https://github.com/conclavio/rustmush/pull/1436)) The parser reads `PDC
  auto-intercept enabled.` and `disabled.` as intercepts. A search found no server line for a real
  intercept, so only toggles raise the count. Read in Unity; run on web. **Fix:** Classify the enabled
  and disabled lines as a mode change before the intercept match, in both clients, and add a test for
  each line.
  [TacSimSpaceCombatTactics.cs:381](../../unity/Assets/_TacSim/Scripts/Runtime/Space/TacSimSpaceCombatTactics.cs#L381),
  [TacSimSpaceCombatTactics.cs:1378](../../unity/Assets/_TacSim/Scripts/Runtime/Space/TacSimSpaceCombatTactics.cs#L1378)
- **B-323. The Unity star chart never says that QUEUE DEPART goes to the anchor port when a belt is
  selected.** (Unity; since [#1895](https://github.com/conclavio/rustmush/pull/1895)) The relabel to
  `ANCHOR PORT` runs only if the label starts with `DEPART`, but the label is `QUEUE DEPART`. The
  button still sends a port order for the belt's anchor. Read only. **Fix:** Remove the `StartsWith`
  test and add a test that selects a belt and reads the button label.
  [TacSimSolarSystemMap.cs:1586](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimSolarSystemMap.cs#L1586),
  [TacSimSolarSystemMap.cs:456](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimSolarSystemMap.cs#L456)
- **B-324. The Unity star chart can keep showing HULL WRECKED after the player goes ashore from a
  disabled ship.** (Unity; since [#1636](https://github.com/conclavio/rustmush/pull/1636)) Going
  ashore stops docking but does not clear the wrecked flag, and the server sends no cockpit frame to
  people off the ship. Read only; how a player leaves a disabled hull was not checked. **Fix:** Clear
  the hull state, or ask for `space.cockpit` again, when the player goes ashore. Also clear the hull
  flags in the inactive branch of `ApplyCockpitFeed`.
  [TacSimGameCoordinator.cs:5930](../../unity/Assets/_TacSim/Scripts/Runtime/Core/TacSimGameCoordinator.cs#L5930),
  [SpaceFlightController.cs:3834](../../unity/Assets/_TacSim/Scripts/Runtime/Space/SpaceFlightController.cs#L3834)
- **B-325. The Unity command palette lists space orders the server refuses in the ship's current
  state.** (Unity; since [#1539](https://github.com/conclavio/rustmush/pull/1539)) Point defense modes
  are listed outside a combat bubble and Decouple Inertial Flight inside one. The palette never checks
  for a bubble. The server refuses with a clear message. Read only. **Fix:** Show the `+tac/pdc` rows
  only in an active bubble and the decouple row only outside one.
  [TacSimCommandPalette.cs:960](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimCommandPalette.cs#L960),
  [TacSimCommandPalette.cs:962](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimCommandPalette.cs#L962)
- **B-326. The Pilot tab's avatar preview opens on the character's back, and the portrait zoom
  frames the back of the head.** (Unity; since
  [#1366](https://github.com/conclavio/rustmush/pull/1366)) The turntable starts at 180 degrees, but
  characters already face the camera at 0. The player must drag it or press the turn buttons to see
  the face they are editing. **Fix:** Start the turntable at yaw 0, and make `ResetPose` restore 0 as
  well.
  [TacSimAvatarPreviewStudio.cs:23](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimAvatarPreviewStudio.cs#L23),
  [TacSimAvatarPreviewStudio.cs:133](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimAvatarPreviewStudio.cs#L133)
- **B-327. The replay roster fits about 10 units, so in a 12v12 the other rows run over the event
  feed and off the card.** (Unity; since [#1895](https://github.com/conclavio/rustmush/pull/1895)) The
  row limit rose from 12 to 24, but the panel area did not grow and has no scroll or mask. One team's
  12 rows overflow too. Tab still cycles through every unit. **Fix:** Put the rows in a masked scroll
  view, or use two team columns with smaller rows.
  [TacSimReplayControlsHud.cs:40](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimReplayControlsHud.cs#L40),
  [TacSimReplayControlsHud.cs:324](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimReplayControlsHud.cs#L324)
- **B-328. In the arena, Space and G do nothing after a reload ends until the next cockpit frame
  arrives.** (Unity; since [#1555](https://github.com/conclavio/rustmush/pull/1555)) The client trusts
  the last frame's ready flag and never counts `ready_in_ms` down. It drops the key silently for up to
  about one arena pulse, though the server would accept `fire`. Pressing again later works. **Fix:**
  Record when each frame arrived and treat a mount as ready once `ready_in_ms` has elapsed. Show a
  short message when the key is blocked.
  [OocArenaController.cs:1068](../../unity/Assets/_TacSim/Scripts/Runtime/Arena/OocArenaController.cs#L1068),
  [OocArenaController.cs:1097](../../unity/Assets/_TacSim/Scripts/Runtime/Arena/OocArenaController.cs#L1097)
- **B-329. The Unity controls help says F8 opens Content Studio, but the key is Shift+F8.** (Unity;
  since [#1873](https://github.com/conclavio/rustmush/pull/1873)) Plain F8 runs the fourth quick macro
  and sends its command instead. The key moved to Shift+F8 but the help line did not. The same help
  window also lists F5 to F8 as macros. **Fix:** Change the help text to `[Shift+F8]`.
  [TacSimKeybindHelp.cs:97](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimKeybindHelp.cs#L97),
  [TacSimContentStudioModal.cs:397](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModal.cs#L397)

### Other desks, the HUD shell and tests (27)

- **B-330. The Builder desk cannot open a proposal whose author has a hyphen in their name.** (web;
  since [#1377](https://github.com/conclavio/rustmush/pull/1377)) `+build/show` on a proposal by
  Mary-Ann leaves the panel empty, so its questions and build controls never show. The header pattern
  bars hyphens from the author's name. Run in node. **Fix:** Split the header on the server's exact
  separator, an em dash with a space on each side, and allow hyphens inside fields.
  [worldgenBuilder.ts:127](../../web/src/lib/tacsim/worldgenBuilder.ts#L127),
  [proposal.rs:1914](../../crates/mush-worldgen/src/proposal.rs#L1914)
- **B-331. Some one-click trade loops skip the 16-order limit check and can file a buy without its
  sale.** (Unity, web; since [#1361](https://github.com/conclavio/rustmush/pull/1361)) With 14 or more
  unfinished orders filed, Unity `QUEUE LOOP` and `LOAD PLAN`, and web Load Plan, lose their last
  legs. The server prints the refusal, and the cargo stays owned. **Fix:** Add the free-slot check
  that the sibling buttons already have, and tell the player when a batch stops early.
  [TacSimHudController.cs:8194](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimHudController.cs#L8194),
  [TacSimHudController.cs:9743](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimHudController.cs#L9743)
- **B-332. The web friendly-fire banner never expires and blocks automatic field refreshes.** (web;
  since [#1376](https://github.com/conclavio/rustmush/pull/1376)) The server's offer ends after 600 IC
  seconds or the next command, but the client clears it only on a `+field/void` reply. Pressing the
  stale button or Refresh still works. Run in node. **Fix:** Record when the offer arrived. Clear it
  on the next command sent and when the window ends.
  [fieldAndRigs.ts:302](../../web/src/lib/tacsim/fieldAndRigs.ts#L302),
  [tacsim.svelte.ts:2150](../../web/src/lib/stores/tacsim.svelte.ts#L2150)
- **B-333. The sailing plan forecast counts the same cargo twice and ignores how much the port will
  buy.** (web; since [#1716](https://github.com/conclavio/rustmush/pull/1716)) With 20 t of metals,
  two `sell all` legs forecast about 11,200 cr instead of 5,600 cr. Selling 200 t forecasts about
  56,000 cr. It is only a label. Run in node. **Fix:** Track one simulated hold: buys add to it, and
  sales take the smallest of the order, the hold and the bid quantity.
  [trade.ts:6034](../../web/src/lib/tacsim/trade.ts#L6034),
  [trade.ts:6019](../../web/src/lib/tacsim/trade.ts#L6019)
- **B-334. The `Mill` advice on the orbital ore card ignores how much refined metal any port will
  buy.** (web; since [#1931](https://github.com/conclavio/rustmush/pull/1931)) With 100 t of ore and a
  metals bid for only 1 t, the card says `Mill +4200cr @ Works (10x metals)`. It also omits the Works
  fee. Advice text only. Run in node. **Fix:** Cap the milled output at the bid quantity, value both
  options by the same rule and subtract the Works fee.
  [trade.ts:5157](../../web/src/lib/tacsim/trade.ts#L5157),
  [trade.ts:5203](../../web/src/lib/tacsim/trade.ts#L5203)
- **B-335. The ground chart's best-site value ignores how much ore the port will buy.** (web; since
  [#1720](https://github.com/conclavio/rustmush/pull/1720)) A 70 cr bid for 3 t with a 100 t hold
  shows 7,000 cr for the site and 210 cr for the free hold. Credits per fuel tonne is inflated too.
  Run in node. **Fix:** Use the one capped estimate for both figures and for credits per fuel tonne.
  [trade.ts:6158](../../web/src/lib/tacsim/trade.ts#L6158),
  [trade.ts:3834](../../web/src/lib/tacsim/trade.ts#L3834)
- **B-336. Web sale previews labeled net leave out import duty.** (web, server; since
  [#1874](https://github.com/conclavio/rustmush/pull/1874)) No screen passes the duty rate, and
  `port.trade` does not send it. It has no effect today: only Republic control of Isidis would levy a
  duty, 5 percent on six goods. Read only. **Fix:** Send the port's duty rate in `port.trade` and pass
  it to the preview functions, or label the figure as before duty.
  [trade.ts:3415](../../web/src/lib/tacsim/trade.ts#L3415),
  [trade.ts:3339](../../web/src/lib/tacsim/trade.ts#L3339)
  **Mended (CL.34, 2026-12-24):** the web and Unity read `net_unit_minor` of the bid.
- **B-337. Web `Mark Hostile` opens a field with one click, and stays active inside a field where it
  means something else.** (web; since [#1376](https://github.com/conclavio/rustmush/pull/1376))
  Outside a field, the mark starts hostilities with no confirm step, unlike Open Fire beside it.
  Inside one, `+field/mark e=hostile` names party E, not a bearing, though that needs five parties.
  **Fix:** Disable the contact mark and fire controls inside a field, and give `Mark Hostile` the same
  two-click confirm as Open Fire.
  [TacsimSquadModal.svelte:1545](../../web/src/components/TacsimSquadModal.svelte#L1545),
  [fieldAndRigs.ts:92](../../web/src/lib/tacsim/fieldAndRigs.ts#L92)
- **B-338. The web chart's `Undock & Depart` defaults to the first listed route when the player has
  not picked one.** (web; since [#1355](https://github.com/conclavio/rustmush/pull/1355)) One click
  then files the voyage and burns for that port. The button also stays enabled when the drawer's fuel
  or stores check fails. The drawer heading does name the destination. Read only. **Fix:** Offer
  departure only after the player chooses a route, and ask for a second click when a preflight check
  fails. [ChartScreen.svelte:477](../../web/src/components/ChartScreen.svelte#L477),
  [ChartScreen.svelte:807](../../web/src/components/ChartScreen.svelte#L807)
- **B-339. Web World modal: the refresh after an action can be dropped, so the screen keeps the old
  state.** (web; since [#1824](https://github.com/conclavio/rustmush/pull/1824)) Click Next Turn
  within 2.5 seconds of opening the Scene tab and the turn order does not update. The follow-up query
  repeats a recent one, so the throttle drops it. Read only. **Fix:** Force the refresh when it
  follows a command or an explicit click, as the Squad modal does.
  [tacsim.svelte.ts:1016](../../web/src/lib/stores/tacsim.svelte.ts#L1016),
  [TacsimWorldModal.svelte:175](../../web/src/components/TacsimWorldModal.svelte#L175)
- **B-340. Passenger and crew markers hide the next guided step chip and the tour-complete badge in
  the web room band.** (web; since [#2364](https://github.com/conclavio/rustmush/pull/2364)) The chip
  shows only when the room has no markers. The server now also sends `$` and `#` service markers in
  that list. The quest tracker still shows the next step. Read only. **Fix:** Test for the absence of
  quest markers (turn in, available, in progress) instead of an empty list.
  [RoomBand.svelte:278](../../web/src/components/RoomBand.svelte#L278),
  [panel.rs:459](../../crates/tacsim/src/quest/panel.rs#L459)
- **B-341. After a player accepts a proxy seat, the web desk soon shows it as Taken instead of
  Dormant.** (web, server; since [#1372](https://github.com/conclavio/rustmush/pull/1372)) The seat
  list refresh 350 ms later rebuilds every row as not accepted by the player. The server says only
  `(taken)`. A seat that someone else holds also shows Activate. Read only. **Fix:** Have the server
  mark the caller's own seats in the list. Until then, carry the accepted flag over by seat and
  operation id. **Left:** Both clients carry the flag over, but forget it on a reload, because the
  server's list still does not say whose seat it is. So a taken seat keeps its Activate button.
  [travelSeatsOrders.ts:612](../../web/src/lib/tacsim/travelSeatsOrders.ts#L612),
  [TacsimSquadModal.svelte:244](../../web/src/components/TacsimSquadModal.svelte#L244)
- **B-342. Closing the web avatar dialog without saving leaves the unsaved look on the player's own
  screen.** (web; since [#1366](https://github.com/conclavio/rustmush/pull/1366)) The dialog edits the
  live avatar and local storage directly, so other players still see the old look. A later avatar
  frame with the player's own entry restores the server's version. Read only. **Fix:** Keep a separate
  draft in the dialog and restore the saved profile on close. Mark the look as synced only when the
  server's avatar feed confirms it.
  [tacsim.svelte.ts:2813](../../web/src/lib/stores/tacsim.svelte.ts#L2813),
  [TacsimAvatarModal.svelte:36](../../web/src/components/TacsimAvatarModal.svelte#L36)
- **B-343. Text typed for one site build proposal stays in the answer and feedback boxes of the next
  one.** (web; since [#1377](https://github.com/conclavio/rustmush/pull/1377)) Answers are keyed by
  question number only, and all proposals share one feedback draft. The old text is visible, but
  submitting it sends it to the wrong proposal. Read only. **Fix:** Key both drafts by proposal id.
  [TacsimWorldModal.svelte:135](../../web/src/components/TacsimWorldModal.svelte#L135),
  [TacsimWorldModal.svelte:144](../../web/src/components/TacsimWorldModal.svelte#L144)
- **B-344. The web desk still offers Pay after a fine is paid, and several one-click actions have no
  confirm.** (web; since [#1371](https://github.com/conclavio/rustmush/pull/1371)) Paying a fine does
  not refresh `+record`, so the row stays. Sell All, party remove and note Delete act on one click,
  while other risky actions ask twice. Read only. **Fix:** Refresh the record after a fine is paid.
  Use one shared two-click confirm for every irreversible or paid action.
  [TacsimWorldModal.svelte:198](../../web/src/components/TacsimWorldModal.svelte#L198),
  [TacsimWorldModal.svelte:633](../../web/src/components/TacsimWorldModal.svelte#L633)
- **B-345. The Mine button beside a survey reading mines where the rig stands, not at that
  reading.** (web; since [#1927](https://github.com/conclavio/rustmush/pull/1927)) Drive and +Plan use
  the row's target, but Mine only prefills `mine go`, and the server verb takes no address. The player
  can see the command before sending it. Read only. **Fix:** Show Mine only on the row for the pocket
  under the rig, or replace it with a one-stop plan for that reading.
  [QuarryScreen.svelte:1855](../../web/src/components/QuarryScreen.svelte#L1855),
  [QuarryScreen.svelte:1836](../../web/src/components/QuarryScreen.svelte#L1836)
- **B-346. Choosing the docking camera with no docking under way briefly disables room exits and
  route plotting.** (web; since [#1816](https://github.com/conclavio/rustmush/pull/1816)) The check
  treats the camera mode as proof of a docking session. The next space frame clears it, so the block
  is normally short. The check was run in node; the screens were read only. **Fix:** Decide docking
  from the docking data only, and disable the docking camera when there is no docking frame.
  [space-fire.ts:197](../../web/src/lib/tacsim/space-fire.ts#L197),
  [RoomBand.svelte:45](../../web/src/components/RoomBand.svelte#L45)
- **B-347. The Unity spread table can show a refining gain at a port that has no bid for the refined
  good.** (Unity; since [#1920](https://github.com/conclavio/rustmush/pull/1920)) When the sell port
  has no bid, the lookup returns the best bid at any port. The `Refine` hint does not name that other
  port. No command uses the figure. Read only. **Fix:** Return 0 when the named port has no bid, or
  return the port with the price and name it in the hint.
  [TacSimTradeAndShipState.cs:2332](../../unity/Assets/_TacSim/Scripts/Runtime/World/TacSimTradeAndShipState.cs#L2332),
  [TacSimTradeAndShipState.cs:2421](../../unity/Assets/_TacSim/Scripts/Runtime/World/TacSimTradeAndShipState.cs#L2421)
- **B-348. The Unity rig bay keeps showing relay cargo and unlisted rigs after they leave the bay.**
  (Unity; since [#1376](https://github.com/conclavio/rustmush/pull/1376)) A new `+tv` reply never
  clears old rows; only a session reset does. All unlisted rigs share slot 0, so two of them show as
  one. Numbered slots correct themselves. Read only. **Fix:** Clear the list on the first row of each
  bare `+tv` reply, and give each unlisted rig its own key.
  [TacSimFieldAndRigsParser.cs:569](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimFieldAndRigsParser.cs#L569),
  [TacSimFieldAndRigsParser.cs:475](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimFieldAndRigsParser.cs#L475)
- **B-349. Unity's muster LOCK button locks the last operation checked, not the one typed in the
  box.** (Unity; since [#1375](https://github.com/conclavio/rustmush/pull/1375)) Check operation 5,
  type 7, then click LOCK and CONFIRM: the client locks 5. The button says only CONFIRM, so the player
  cannot see which operation it means. Read only. **Fix:** Use the typed id when there is one, name
  the operation in the confirm label, and disarm when the id changes.
  [TacSimSocialAndMailModal.cs:1501](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimSocialAndMailModal.cs#L1501),
  [TacSimSocialAndMailModal.cs:1509](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimSocialAndMailModal.cs#L1509)
- **B-350. The charter auditor passes a crew NPC whose only command is `+crew`, which does not
  exist.** (web, Unity, server, studio; since
  [#1790](https://github.com/conclavio/rustmush/pull/1790)) Hiring is under `+sortie`. The studio's
  older default is `+crew`, which the server skips, so the NPC gets no hiring help card in its prompt.
  The web auditor was run in node. **Fix:** Remove `+crew` from the server catalog, the studio
  defaults and the template. Make both auditors require `+sortie` and replace `+crew` with it.
  [charter-contract-audit.ts:146](../../web/src/lib/content/charter-contract-audit.ts#L146),
  [charter-contract-audit.ts:360](../../web/src/lib/content/charter-contract-audit.ts#L360)
- **B-351. The terminal trade desk builds a `+ship/order strike` command that the server does not
  know, though nothing sends it.** (terminal; since
  [#1722](https://github.com/conclavio/rustmush/pull/1722)) The server word is `del`. No code reads
  the field, so players see no fault today. It would fail if a key were bound to it. Read only.
  **Fix:** Remove the two unused command fields, or change `strike` to `del`.
  [trade_desk.rs:1172](../../crates/mush-net-ssh/src/tui/trade_desk.rs#L1172),
  [trade_desk.rs:1098](../../crates/mush-net-ssh/src/tui/trade_desk.rs#L1098)
- **B-352. After a page reload, the web client forgets the player's bridge seat and enables controls
  the server will refuse.** (web, server; since
  [#1824](https://github.com/conclavio/rustmush/pull/1824)) The client looks for a seat in the cockpit
  feed, but the server never sends one. It learns the seat only from the assignment text. Solo
  captains see no change. Read only. **Fix:** Send the viewer's own station in `space.cockpit`, or
  remove the dead read. [tacsim.svelte.ts:1912](../../web/src/lib/stores/tacsim.svelte.ts#L1912),
  [space-fire.ts:223](../../web/src/lib/tacsim/space-fire.ts#L223)
- **B-353. Most economy test assertions repeat hand-copied constants, so a server rule change would
  not fail them.** (web, Unity, CI) Over 500 of 926 exported functions ignore their input. In a
  mutation run of `economy.test.ts` alone, 279 of 400 changes to input-dependent code survived. Other
  test files may catch some. **Fix:** Generate the rule constants from Rust into one file that both
  clients read. Delete the assertions that repeat literals, and test the parsers and command builders
  instead. [economy.test.ts:13352](../../web/src/lib/tacsim/economy.test.ts#L13352),
  [economy.ts:59018](../../web/src/lib/tacsim/economy.ts#L59018)
- **B-354. The shared golden files prove that web and Unity agree with each other, not that either
  matches the server.** (web, Unity, studio, CI; since
  [#1884](https://github.com/conclavio/rustmush/pull/1884)) No Rust test reads either file. A small
  Rust test pins only a few formula values, so a server formula change could leave both clients wrong
  with green tests. Checked by search. **Fix:** Add a Rust test that recomputes every golden case that
  has a server counterpart. Correct the fixture path in the two studio test headers.
  [twin-parity-golden.test.ts:484](../../web/src/lib/content/twin-parity-golden.test.ts#L484),
  [TacSimTwinParityGoldenTests.cs:22](../../unity/Assets/_TacSim/Scripts/Tests/TacSimTwinParityGoldenTests.cs#L22)
- **B-355. Unity's test on the real trade fixture checks only that the venue is not empty.** (Unity,
  CI; since [#1895](https://github.com/conclavio/rustmush/pull/1895)) Most other Unity trade tests use
  `credits_minor`, while the server sends `balance_minor`. A decoder fault on the real key could pass
  unseen. The balance text would still show. Read only. **Fix:** In that test, also assert the
  balance, ship class, stowage, listings, quotes and berth. Build other test frames from the same
  fixture.
  [TacSimReviewPR5Tests.cs:50](../../unity/Assets/_TacSim/Scripts/Tests/TacSimReviewPR5Tests.cs#L50),
  [TacSimTradeAndShipState.cs:6047](../../unity/Assets/_TacSim/Scripts/Runtime/World/TacSimTradeAndShipState.cs#L6047)
- **B-356. Unity's edit-mode tests should fail to compile in the editor, and CI hides it by building
  one assembly.** (Unity, CI; since [#1890](https://github.com/conclavio/rustmush/pull/1890)) Tests
  call `internal` members of another assembly with no access grant. A missing `UnityEngine.UI`
  reference probably broke the build earlier. The player build is unaffected. Read only; no editor was
  run. **Fix:** Add `InternalsVisibleTo` for the test assembly and the missing `UnityEngine.UI`
  reference. Split the CI project along the same assembly lines.
  [TacSimEditModeTests.cs:46488](../../unity/Assets/_TacSim/Scripts/Tests/TacSimEditModeTests.cs#L46488),
  [TacSimEditModeTests.cs:46495](../../unity/Assets/_TacSim/Scripts/Tests/TacSimEditModeTests.cs#L46495)

### The terminal client (20)

- **B-357. With mouse mode on, a click anywhere in a cockpit picture replaces the player's lock.**
  (terminal; since [#1722](https://github.com/conclavio/rustmush/pull/1722)) Clicking contact B, or
  empty space, locks whichever hostile the client ranks first. Only the click's row is used, and the
  current lock is ignored. Mouse mode is off by default. **Fix:** Map the click to a drawn contact and
  send nothing when none is under it. [app.rs:9771](../../crates/mush-net-ssh/src/tui/app.rs#L9771),
  [app.rs:9776](../../crates/mush-net-ssh/src/tui/app.rs#L9776)
- **B-358. The two-press purchase confirmation does not notice when the offer's terms change between
  presses.** (terminal; since [#1872](https://github.com/conclavio/rustmush/pull/1872)) If a new
  `+sortie/hire` offer from the same person arrives after the first press, it replaces the chip and
  the second press runs the new terms. The armed state remembers only the offer's key. **Fix:** Arm on
  the exact command and shown price, or disarm when an offer with that key is replaced by different
  contents. [app.rs:9497](../../crates/mush-net-ssh/src/tui/app.rs#L9497),
  [chat_offers.rs:125](../../crates/mush-net-ssh/src/tui/chat_offers.rs#L125)
- **B-359. Ctrl+Y can run an offer that is not on screen, and old offers never expire.** (terminal;
  since [#1722](https://github.com/conclavio/rustmush/pull/1722)) The offer bar is drawn only on
  screen 1 and in the station walk, but Ctrl+Y works on every screen. Boarding and quest offers go out
  on one press. Paid offers still ask first. **Fix:** Accept Ctrl+Y only when the offer bar was drawn
  in the last frame, and drop offers past their expiry.
  [app.rs:3841](../../crates/mush-net-ssh/src/tui/app.rs#L3841),
  [app.rs:8832](../../crates/mush-net-ssh/src/tui/app.rs#L8832)
- **B-360. Replies to a desk command can be missing from the scrollback for about two seconds after
  a desk opens.** (terminal; since [#1722](https://github.com/conclavio/rustmush/pull/1722)) A desk's
  background refresh hides most system lines for 2.2 seconds, including the reply to a command sent
  from that desk. The line still reaches the desk log. Pages and speech are not hidden. **Fix:** End
  the hiding window when a desk sends a real command, or match replies to the queries that asked for
  them. [app.rs:3132](../../crates/mush-net-ssh/src/tui/app.rs#L3132),
  [app.rs:9477](../../crates/mush-net-ssh/src/tui/app.rs#L9477)
- **B-361. Some global keys act behind an open desk, and F12, Ctrl+B and Ctrl+F do not close what
  they open.** (terminal; since [#1722](https://github.com/conclavio/rustmush/pull/1722)) With the
  world desk open, Ctrl+K opens the palette but the desk still takes the typed letters, so `q` closes
  the desk. F3 changes the hidden screen. Esc and `q` do close a desk. **Fix:** Check for an open desk
  before the global keys and pass only a named list through. Let each desk's opener key close it.
  [app.rs:4007](../../crates/mush-net-ssh/src/tui/app.rs#L4007),
  [app.rs:4111](../../crates/mush-net-ssh/src/tui/app.rs#L4111)
- **B-362. The mouse wheel does nothing over five kinds of picture, including the station walk.**
  (terminal; since [#1872](https://github.com/conclavio/rustmush/pull/1872)) With `/mouse on`, the
  wheel neither zooms nor scrolls over the station walk, chart, space cockpit, docking and doll
  pictures. The zoom call reports that it did nothing, and the handler ignores that. **Fix:** Scroll
  the text when the picture has no zoom, and connect the wheel to the station walk's own zoom.
  [app.rs:9700](../../crates/mush-net-ssh/src/tui/app.rs#L9700),
  [app.rs:9714](../../crates/mush-net-ssh/src/tui/app.rs#L9714)
- **B-363. The palette names the wrong keys for jumping between combat highlights in a replay.**
  (terminal; since [#1722](https://github.com/conclavio/rustmush/pull/1722)) The palette shows `]` and
  `[` for the next and previous highlight, but in a replay those keys seek ten seconds. The highlight
  keys are `n` and `N`, as the replay's own bottom line says. **Fix:** Change the two palette details
  to `n` and `N`, and correct the comment on the replay key handler.
  [app.rs:7473](../../crates/mush-net-ssh/src/tui/app.rs#L7473),
  [app.rs:7481](../../crates/mush-net-ssh/src/tui/app.rs#L7481)
- **B-364. F12, Ctrl+B and Ctrl+F do nothing while a replay, doll or chart picture is open.**
  (terminal; since [#1722](https://github.com/conclavio/rustmush/pull/1722)) The palette lists these
  as the keys for the world desk, squad desk and avatar editor, but these three pictures swallow them.
  The same actions work from the palette. **Fix:** Define one shared list of global keys and let every
  picture kind pass it through. [pixel.rs:1817](../../crates/mush-net-ssh/src/tui/pixel.rs#L1817),
  [pixel.rs:1828](../../crates/mush-net-ssh/src/tui/pixel.rs#L1828)
- **B-365. The `/mouse` command and the key that dismisses offers are listed nowhere a player can
  look.** (terminal; since [#1722](https://github.com/conclavio/rustmush/pull/1722)) The help overlay
  and the palette's command list both omit `/mouse` and Alt+Shift+X. The overlay also omits the desk
  keys, though the palette shows those. Two module comments name the wrong desk keys. **Fix:** Add
  `/mouse` to the local command list and one help line for the desk and offer keys. Correct the two
  module comments. [app.rs:512](../../crates/mush-net-ssh/src/tui/app.rs#L512),
  [app.rs:10784](../../crates/mush-net-ssh/src/tui/app.rs#L10784)
- **B-366. After the window shrinks below 120 columns, clicks still act on tabs and chips that are
  no longer drawn.** (terminal; since [#1872](https://github.com/conclavio/rustmush/pull/1872)) With
  mouse mode on, a click below the width floor can switch screens or run an unseen action slot or
  offer chip. The early return for narrow windows skips clearing the saved click areas. **Fix:** Clear
  the saved click areas at the top of the draw function, before any early return.
  [app.rs:8149](../../crates/mush-net-ssh/src/tui/app.rs#L8149),
  [app.rs:8195](../../crates/mush-net-ssh/src/tui/app.rs#L8195)
- **B-367. The space log keeps collecting unrelated lines after the player leaves the ship.**
  (terminal; since [#1872](https://github.com/conclavio/rustmush/pull/1872)) Once any space cockpit
  frame is held, even one saying `active: false`, ordinary lines with words such as 'warning' or
  'struck' enter the space log and its copied export. **Fix:** Base the check on the player's current
  seat or room, or treat a frame with `active: false` as not in space.
  [app.rs:3111](../../crates/mush-net-ssh/src/tui/app.rs#L3111),
  [commands.rs:879](../../crates/tacsim/src/space/commands.rs#L879)
- **B-368. The Arbitrage pane's filter for parts and kits never matches a real good id.** (terminal;
  since [#1872](https://github.com/conclavio/rustmush/pull/1872)) The filter expects names such as
  `repair_kit`, but real ids look like `tacsim.part.*`. A player's part listing could then produce a
  buy order the server refuses. No shipped listing does. **Fix:** Send each good's class in the trade
  feed and filter on it. Test with ids from the shipped goods file.
  [trade_desk.rs:99](../../crates/mush-net-ssh/src/tui/trade_desk.rs#L99),
  [trade_desk.rs:662](../../crates/mush-net-ssh/src/tui/trade_desk.rs#L662)
- **B-369. The quarry map colors each block by its farthest reading, and 'Best Pocket' can name the
  farthest one.** (terminal; since [#1722](https://github.com/conclavio/rustmush/pull/1722)) Readings
  arrive nearest first, and each later one overwrites the last. A fair reading nearby loses to a lean
  one farther off. With only Moderate readings, the hint names the farthest. **Fix:** Keep the best
  grade for each block letter, and set the Moderate hint only when none is set yet.
  [render.rs:5721](../../crates/mush-net-ssh/src/tui/render.rs#L5721),
  [trade_desk.rs:1303](../../crates/mush-net-ssh/src/tui/trade_desk.rs#L1303)
- **B-370. 'Apply for End-User Clearance' asks for confirmation but then only shows the fee
  preview.** (terminal; since [#1722](https://github.com/conclavio/rustmush/pull/1722)) After two
  presses the desk sends `+enduser/apply`, which the server treats as a preview. The player is not
  registered until they type `+enduser/apply go`, as the reply in the desk log says. **Fix:** Send the
  preview on the first press and `+enduser/apply go` on the confirming press.
  [world_desk.rs:174](../../crates/mush-net-ssh/src/tui/world_desk.rs#L174),
  [end_user.rs:195](../../crates/tacsim/src/launch/end_user.rs#L195)
- **B-371. The Arbitrage pane's header promises a buy, depart and sell loop but only the buy is
  queued.** (terminal; since [#1722](https://github.com/conclavio/rustmush/pull/1722)) The header says
  Enter queues the whole loop, but one buy order is sent. The confirm line shows that single command,
  and the log then says that only the buy leg was queued. **Fix:** Reword the header to say that it
  queues the buy order, or file all three legs under one confirmation.
  [port_walk.rs:9101](../../crates/mush-net-ssh/src/tui/port_walk.rs#L9101),
  [port_walk.rs:7130](../../crates/mush-net-ssh/src/tui/port_walk.rs#L7130)
- **B-372. The price history summary shows an old price as the latest when nobody posted one this
  week.** (terminal; since [#1722](https://github.com/conclavio/rustmush/pull/1722)) The server prints
  `none` for a side with no price. The client takes the first older row that has one, so last week's
  bid appears as the latest although nobody is buying. **Fix:** Take the latest prices from the newest
  row only, and show 'none' when it has none.
  [trade_desk.rs:1010](../../crates/mush-net-ssh/src/tui/trade_desk.rs#L1010),
  [trade_desk.rs:1022](../../crates/mush-net-ssh/src/tui/trade_desk.rs#L1022)
- **B-373. In the Hold/Locker and Arbitrage panes, Enter on the highlighted last row can do nothing
  after a refresh.** (terminal; since [#1722](https://github.com/conclavio/rustmush/pull/1722)) Moving
  out the last lot shortens the list. The highlight is drawn on the new last row, but the action still
  uses the old position and stops without a message. An arrow key recovers it. **Fix:** Clamp the
  cursor when a new trade frame arrives, or use the same clamped position in the actions.
  [port_walk.rs:7086](../../crates/mush-net-ssh/src/tui/port_walk.rs#L7086),
  [port_walk.rs:7102](../../crates/mush-net-ssh/src/tui/port_walk.rs#L7102)
- **B-374. Neutral ships are painted red like hostiles in the space panel, and a locked one carries
  no neutral tag.** (terminal; since [#1722](https://github.com/conclavio/rustmush/pull/1722)) A
  locked neutral merchant reads like a target while the fire keys are off without a message. The panel
  title also counts torpedoes, which its rows leave out. **Fix:** Add a neutral color and tag in both
  places, and count only the kinds of contact the rows show.
  [cockpit_text.rs:599](../../crates/mush-net-ssh/src/tui/cockpit_text.rs#L599),
  [space_tactics.rs:954](../../crates/mush-net-ssh/src/tui/space_tactics.rs#L954)
- **B-375. A turn still running overrides the evade key's heading, so the tank circles instead of
  breaking away.** (terminal; since [#1722](https://github.com/conclavio/rustmush/pull/1722)) `K`
  sends its heading without stopping the helm, which then sends its own heading within a quarter
  second. After `A` or `S`, `f` can repeat the same fire order until the next frame. **Fix:** Have `K`
  stop the helm and set its heading there, and route its speed through the throttle. Have `A` and `S`
  update the fire gate state. [pixel.rs:2435](../../crates/mush-net-ssh/src/tui/pixel.rs#L2435),
  [helm.rs:510](../../crates/mush-net-ssh/src/tui/helm.rs#L510)
- **B-376. Holding X while docking flips the dampeners on every key repeat.** (terminal; since
  [#1722](https://github.com/conclavio/rustmush/pull/1722)) Repeats now count as fresh presses, so the
  dampeners end in an arbitrary state. Each repeat also steps the approach one extra frame. This is
  new only on terminals that report repeats separately. **Fix:** Leave X out of the repeat mapping,
  and let the clock tick apply held thrust instead of stepping a frame for each repeat.
  [pixel.rs:2201](../../crates/mush-net-ssh/src/tui/pixel.rs#L2201),
  [pixel.rs:2264](../../crates/mush-net-ssh/src/tui/pixel.rs#L2264)

### Content Studio (43)

- **B-377. The studio's executive matrix reports a false envelope digest mismatch for every house
  mind.** (web, studio; since [#2216](https://github.com/conclavio/rustmush/pull/2216)) With a
  manifest and envelope both staged, the matrix rejects a correct digest because it hashes
  re-serialized JSON, not file bytes. Run on Unity's model; the web failure is inferred. **Fix:** Skip
  this check unless the raw file text is supplied, or leave it to the server, which already compares
  the real bytes. Stop the manifest sync from rewriting the digest without that text.
  [mind-envelope-studio.ts:1357](../../web/src/lib/content/mind-envelope-studio.ts#L1357),
  [workspace-quality-rollup.ts:2359](../../web/src/lib/content/workspace-quality-rollup.ts#L2359)
- **B-378. The studio's PR notes recommend three test commands whose targets do not exist.** (web,
  Unity, studio; since [#1768](https://github.com/conclavio/rustmush/pull/1768)) The notes name the
  tacsim test targets `content_packs`, `unit_catalog` and `minds`, which are not in the crate, so the
  commands cannot run. The parity tests hold the same names. Cargo was not run. **Fix:** Name the real
  targets, such as `domain_world` and `domain_economy`, and add a check that each recommended target
  exists. [pr-readiness.ts:841](../../web/src/lib/content/pr-readiness.ts#L841),
  [pr-readiness.ts:844](../../web/src/lib/content/pr-readiness.ts#L844)
- **B-379. The station port repair button creates a maintenance room the server cannot read, outside
  the hull.** (web, studio; since [#1992](https://github.com/conclavio/rustmush/pull/1992)) When the
  maintenance spine is missing, the repair writes unknown access `staff` and a cross-deck door with no
  position. The editor flags both, but not the out-of-hull placement. Reproduced in node. **Fix:**
  Write `restricted`, place the room inside the structure's footprint and create the door with the
  shared exit helper.
  [station-port-binding-audit.ts:317](../../web/src/lib/content/station-port-binding-audit.ts#L317),
  [station-port-binding-audit.ts:328](../../web/src/lib/content/station-port-binding-audit.ts#L328)
- **B-380. The station full healer deletes exits to limbo or with the pack's own prefix, which the
  server accepts.** (web, studio; since [#2062](https://github.com/conclavio/rustmush/pull/2062)) The
  healer deletes any exit whose ends it cannot match, and the summary shows only a count of fixes. No
  shipped station uses either form today. Reproduced in node. **Fix:** Resolve limbo and the pack's
  own prefix on both ends. List unresolved exits for the author; do not delete them.
  [station-release-gate.ts:738](../../web/src/lib/content/station-release-gate.ts#L738),
  [apply.rs:1636](../../crates/mush-atlas/src/apply.rs#L1636)
- **B-381. The region biome normalizer turns wall and door surfaces, which its own panel offers,
  into regolith.** (web, studio; since [#1742](https://github.com/conclavio/rustmush/pull/1742)) The
  studio's surface list leaves out `wall` and `door`, although the atlas defines both. The audit warns
  about them and the normalizer replaces them. Both are unlikely choices for a region background.
  Reproduced in node. **Fix:** Use one shared list of all the terrain classes for the panel, the audit
  and the normalizer.
  [station-prose-linter.ts:263](../../web/src/lib/content/station-prose-linter.ts#L263),
  [station-prose-linter.ts:481](../../web/src/lib/content/station-prose-linter.ts#L481)
- **B-382. Opening a staged pack while another is loading leaves Check, Publish and Download
  disabled.** (web, studio; since [#1873](https://github.com/conclavio/rustmush/pull/1873)) The staged
  branch returns without clearing the loading flag, and the earlier reply is then dropped as stale.
  Loading any unstaged pack clears it. The previous pack's status text also stays. Found by reading.
  **Fix:** Clear the loading flag, the cascade list and the status and error text in the staged
  branch. [ContentStudio.svelte:571](../../web/src/components/ContentStudio.svelte#L571),
  [ContentStudio.svelte:592](../../web/src/components/ContentStudio.svelte#L592)
- **B-383. After a live publish, `Download for Repo` saves the old content under the new version's
  snapshot name.** (web, studio; since [#1850](https://github.com/conclavio/rustmush/pull/1850)) The
  snapshot is named for the new live version but holds the baseline loaded before the publish. The PR
  path is mostly unaffected. The pairing was reproduced in node through the PR builder. **Fix:** Name
  the snapshot from the baseline document's own manifest version, and refuse if it is missing.
  [ContentStudio.svelte:922](../../web/src/components/ContentStudio.svelte#L922),
  [ContentStudio.svelte:896](../../web/src/components/ContentStudio.svelte#L896)
- **B-384. Editing a label while the entry list is filtered moves the inspector to a different
  entry.** (web, studio; since [#1702](https://github.com/conclavio/rustmush/pull/1702)) The open
  entry is looked up in the filtered list and falls back to the first match. When the new label stops
  matching, typing edits another entry's label. Goods do the same. Found by reading. **Fix:** Find the
  selected entry in the unfiltered list and use the filter only for the sidebar.
  [CatalogStudio.svelte:416](../../web/src/components/CatalogStudio.svelte#L416),
  [CatalogStudio.svelte:397](../../web/src/components/CatalogStudio.svelte#L397)
- **B-385. The staged overlay reports an unknown good in the shipped relay manufacture pack, which
  is valid.** (web, studio; since [#2087](https://github.com/conclavio/rustmush/pull/2087)) Staging
  the relay manufacture pack gives an error for `relay_pair` and lowers the score. The audit expects a
  market good, but this is the relay foundry's own output. Reproduced in node. **Fix:** Skip the goods
  check for the outputs of relay manufacture recipes, or take the known outputs from the server.
  [staged-catalog-overlay.ts:777](../../web/src/lib/content/staged-catalog-overlay.ts#L777),
  [relay_foundry.rs:31](../../crates/tacsim/src/relay_foundry.rs#L31)
- **B-386. Batch edits in the studio skip the undo history, so one Undo removes them with the edit
  before.** (web, studio; since [#1734](https://github.com/conclavio/rustmush/pull/1734)) Undo after a
  batch heal returns to before the last field edit; Redo restores it. Generating or reverting a pack
  can also leave old digest or refusals in the header. Found by reading. **Fix:** Route every document
  change through one function that records history and resets the header state.
  [ContentStudio.svelte:292](../../web/src/components/ContentStudio.svelte#L292),
  [ContentStudio.svelte:510](../../web/src/components/ContentStudio.svelte#L510)
- **B-387. Reconciling a version collision promises a historical snapshot but never turns it on.**
  (web, studio; since [#2141](https://github.com/conclavio/rustmush/pull/2141)) The planner marks each
  file to keep its old version, but the panel passes on only the id and document. The pull request
  then has no snapshot unless the author ticks the box by hand. **Fix:** Carry the flag through the
  batch update and call `workspace.setPreserveHistorical`.
  [IntegrityAuditPanel.svelte:65](../../web/src/components/IntegrityAuditPanel.svelte#L65),
  [integrity-audit.ts:552](../../web/src/lib/content/integrity-audit.ts#L552)
- **B-388. In-world quick-create buttons open a blank wizard instead of one for the named room or
  unit.** (web, studio; since [#2151](https://github.com/conclavio/rustmush/pull/2151)) A button such
  as 'Add Storefront in Visiting Berth Gallery' knows the station, room and port, but the click passes
  only the wizard type. The author must enter the place again. **Fix:** Pass the whole action to the
  wizard and use it as the initial values.
  [ContentStudio.svelte:1171](../../web/src/components/ContentStudio.svelte#L1171),
  [inworld-shortcuts.ts:395](../../web/src/lib/content/inworld-shortcuts.ts#L395)
- **B-389. The reference hit table in the studio shows better odds than the game gives.** (web,
  Unity, studio; since [#1805](https://github.com/conclavio/rustmush/pull/1805)) The table omits the
  gunnery error the game always adds. A line tank at 1.0 km shows 39.2%, but the game's rule gives
  30%. Scout, walker and drone widths also differ from the packs. **Fix:** Add the definition's own
  error terms at rest to each cone, and take target widths from the unit packs. Make the same change
  in the Unity copy of the table.
  [ballistics-power-studio.ts:478](../../web/src/lib/content/ballistics-power-studio.ts#L478),
  [catalog-editor.ts:292](../../web/src/lib/content/catalog-editor.ts#L292)
- **B-390. Rotary Endurance on the ship fit card is too long when a hull has several rotaries.**
  (web, Unity, studio; since [#1774](https://github.com/conclavio/rustmush/pull/1774)) The figure
  divides the rounds of all rotaries by one mount's rate of fire. The corvette's two rotaries each
  empty in 30 s when firing together, but the card says 60 s. **Fix:** Report the figure per mount,
  from that mount's own burst and cycle, in both clients.
  [space-fit-audit.ts:216](../../web/src/lib/content/space-fit-audit.ts#L216),
  [CatalogStudio.svelte:2519](../../web/src/components/CatalogStudio.svelte#L2519)
- **B-391. Duel win rates ignore overheating and empty magazines when they count kills.** (web,
  studio; since [#1955](https://github.com/conclavio/rustmush/pull/1955)) The outcome uses only the
  ideal time to kill. The laser tank overheats at 60 s, which should delay its kill, yet the 105.4 s
  kill counts as a full win. **Fix:** Lower the damage rate after lockout and give a dry attacker no
  kill, or label the verdict as an upper bound.
  [combat-duel-sim.ts:968](../../web/src/lib/content/combat-duel-sim.ts#L968),
  [combat-duel-sim.ts:975](../../web/src/lib/content/combat-duel-sim.ts#L975)
- **B-392. Ballistics and power healers rewrite values that the server accepts.** (web, Unity,
  studio; since [#2027](https://github.com/conclavio/rustmush/pull/2027)) Heal changes an unlisted
  penetration class to `he`, raises a plant under 50 kg to 300 kg, and adds missing plant states.
  Units must list exactly their plant's states, so added states can break them. **Fix:** Heal only
  what the loader refuses, and show the rest as advice.
  [ballistics-power-studio.ts:1342](../../web/src/lib/content/ballistics-power-studio.ts#L1342),
  [ballistics-power-studio.ts:595](../../web/src/lib/content/ballistics-power-studio.ts#L595)
- **B-393. Vulnerability heal can make a loadable unit unloadable by adding a facet band without a
  silhouette.** (web, Unity, studio; since [#1979](https://github.com/conclavio/rustmush/pull/1979)) A
  unit with four bands and four silhouettes gets a fifth band and no fifth silhouette. The gate rises
  to 100%, but the server needs equal counts. Every shipped unit already has all five bands. **Fix:**
  Do not treat a missing standard band as a defect, or add a matching silhouette in the same step.
  `updateFacetBandWeight` needs the same care when it creates a band.
  [unit-vulnerability.ts:1342](../../web/src/lib/content/unit-vulnerability.ts#L1342),
  [unit-vulnerability.ts:678](../../web/src/lib/content/unit-vulnerability.ts#L678)
- **B-394. The ship studio gives two different Ceres to Phobos times on one page.** (web, Unity,
  studio; since [#1699](https://github.com/conclavio/rustmush/pull/1699)) For the shipped Dray, the
  'Ceres-Phobos' chip says 4.5 days and the crossings table says 3.3 days. The chip uses a fixed
  distance of about 2.5 AU, and the table uses 1.30 AU. **Fix:** Take the chip's figure from the rail
  audit's `ceres_phobos` crossing. The Unity designer has the same fixed distance.
  [unit-ship-editor.ts:462](../../web/src/lib/content/unit-ship-editor.ts#L462),
  [ShipUnitStudio.svelte:517](../../web/src/components/ShipUnitStudio.svelte#L517)
- **B-395. Vulnerability heal rewrites valid hit weights only because they do not add up to 100.**
  (web, studio; since [#1979](https://github.com/conclavio/rustmush/pull/1979)) Weights are relative,
  and the server refuses only a zero total. Healing the shipped `conduct_carrier` changes two bands
  from 40/30/30/30 to 31/23/23/23, and makes two equal weights unequal in a third. **Fix:** Remove the
  'must equal 100' check from healing, and keep Normalize as a separate button.
  [unit-vulnerability.ts:1364](../../web/src/lib/content/unit-vulnerability.ts#L1364),
  [unit-vulnerability.ts:789](../../web/src/lib/content/unit-vulnerability.ts#L789)
- **B-396. Copied diff text from the web or Unity studio is not a patch git accepts.** (web, studio,
  Unity; since [#1698](https://github.com/conclavio/rustmush/pull/1698)) The hunk header counts only
  the changed lines, but the body also holds context lines. `git apply --check` answered 'corrupt
  patch' for the web text. The pull request sends whole files, so it is not affected. **Fix:** Start
  the hunk at the first context line, count context in both lengths, and diff against the file's
  original text. [workspace-pr.ts:438](../../web/src/lib/content/workspace-pr.ts#L438),
  [WorkspacePrDrawer.svelte:823](../../web/src/components/WorkspacePrDrawer.svelte#L823)
- **B-397. The release dossier labels live files as old snapshots, and passenger snapshots as live
  files.** (web, studio; since [#2115](https://github.com/conclavio/rustmush/pull/2115)) The dossier
  looks for a name ending in `-vN.json`. The live `industry/recipes-v2.json` matches, while passenger
  snapshots use `_vN` and do not. Only the label and the snapshot count are wrong. **Fix:** Set a flag
  on the payload entry when `buildStagedPrFiles` creates a snapshot, and stop reading it from the file
  name. [release-dossier.ts:68](../../web/src/lib/content/release-dossier.ts#L68),
  [release-dossier.ts:222](../../web/src/lib/content/release-dossier.ts#L222)
- **B-398. The storefront solvency test ignores capital raises, so organizations look poorer than
  they are.** (web, studio; since [#1756](https://github.com/conclavio/rustmush/pull/1756)) Occator
  holds 50,000 plus a 250,000 raise, but the panel counts only the 50,000. It reports insolvency on
  day 1 of the stress test instead of day 3. **Fix:** Add `raises` to the capital figure. Also accept
  a mill's `with` field as a list, which the server allows but no shipped mill uses.
  [storefront-economics.ts:109](../../web/src/lib/content/storefront-economics.ts#L109),
  [storefront-economics.ts:311](../../web/src/lib/content/storefront-economics.ts#L311)
- **B-399. The cast healer can cut NPC language model budgets to a few hundred tokens a day.** (web,
  studio; since [#1975](https://github.com/conclavio/rustmush/pull/1975)) Heal enforces an invented
  12,000-token cap per pack; the server default is 200,000 per NPC. No shipped pack reaches the cap.
  Heal also gives every NPC without a speech style the same one. **Fix:** Never write `daily_tokens`
  from a healer, and take the real default from the server for scoring.
  [cast-pack-audit.ts:328](../../web/src/lib/content/cast-pack-audit.ts#L328),
  [cast-pack-audit.ts:679](../../web/src/lib/content/cast-pack-audit.ts#L679)
- **B-400. The Aggressive and Defensive posture presets set some doctrine sliders the wrong way
  round.** (web, Unity, studio; since [#1906](https://github.com/conclavio/rustmush/pull/1906))
  Aggressive sets every slider to 75% of its range. For withdraw threshold, minimum shot quality and
  rounds held back, higher is more cautious. On `coprates_drill`, Aggressive withdraws earlier than
  the shipped Guard profile. **Fix:** Give each known slider a direction, and leave sliders with no
  known direction unchanged.
  [mind-envelope-studio.ts:795](../../web/src/lib/content/mind-envelope-studio.ts#L795),
  [MindEnvelopeStudio.svelte:271](../../web/src/components/MindEnvelopeStudio.svelte#L271)
- **B-401. Duplicated raiders keep the same organization, which the server refuses.** (web, Unity,
  studio; since [#1858](https://github.com/conclavio/rustmush/pull/1858)) Duplicate Party, or the same
  wave preset used twice, repeats the organization name. The studio still says the file is ready, then
  publish refuses it. The author can edit the name in the form. **Fix:** Make the organization unique
  on copy, and add uniqueness, blank and length checks to the audit.
  [encounter-studio.ts:296](../../web/src/lib/content/encounter-studio.ts#L296),
  [encounter-studio.ts:1459](../../web/src/lib/content/encounter-studio.ts#L1459)
- **B-402. The relay healer raises burst size to fix congestion that the game would not have.**
  (web, studio; since [#1914](https://github.com/conclavio/rustmush/pull/1914)) The estimate treats
  `standard_delay_s` as the gap between bursts. In the game it is only a wait before sending. With a
  delay of 600, Heal raised `burst_units` from 8 to 67. **Fix:** Compute throughput from pair capacity
  and burst, or remove the congestion step from the healer.
  [relay-conduct-studio.ts:1124](../../web/src/lib/content/relay-conduct-studio.ts#L1124),
  [relay-conduct-studio.ts:1654](../../web/src/lib/content/relay-conduct-studio.ts#L1654)
- **B-403. Encounter repair buttons change raiders that have nothing wrong with them.** (web, Unity,
  studio; since [#1806](https://github.com/conclavio/rustmush/pull/1806)) Align rewrites the raider's
  velocity even on the clean shipped picket file, from -20000 to -6200. Repair, when it fixes
  something else, also gives a staff-only raider an empty `director`, which the server refuses.
  **Fix:** Skip raiders with no director, and change the velocity only when the intercept check fails.
  [encounter-studio.ts:1330](../../web/src/lib/content/encounter-studio.ts#L1330),
  [encounter-studio.ts:839](../../web/src/lib/content/encounter-studio.ts#L839)
- **B-404. The quest audit shows false warnings on shipped quests and a coverage grade of F.** (web,
  Unity, studio; since [#1762](https://github.com/conclavio/rustmush/pull/1762)) The audit warns when
  a giver does not list the quest interface, but the server adds it. Coverage counts only open and
  staged packs. Even all seven shipped quest packs together score 34 percent. **Fix:** Drop the giver
  warning, and base coverage on the full catalog or label it 'open packs only'.
  [quest-integrity-audit.ts:205](../../web/src/lib/content/quest-integrity-audit.ts#L205),
  [QuestStudio.svelte:95](../../web/src/components/QuestStudio.svelte#L95)
- **B-405. The Look wizard keeps another unit's gun labels when the chosen unit is unarmed.** (web,
  studio; since [#1860](https://github.com/conclavio/rustmush/pull/1860)) Prefill replaces the mount
  list only when the unit has mounts, so the draft gets wrong badges and muzzles. Studio Check only
  parses the look and does not notice. The box is visible and editable. **Fix:** Always overwrite the
  mount and section text on prefill, allow an empty mount list, and run `check_look` in the server's
  look check. [StudioWizardModal.svelte:598](../../web/src/components/StudioWizardModal.svelte#L598),
  [studio-wizards.ts:1172](../../web/src/lib/content/studio-wizards.ts#L1172)
- **B-406. The arena studio accepts key spot names that the server refuses.** (web, studio; since
  [#1857](https://github.com/conclavio/rustmush/pull/1857)) `Ridge`, `Bunker` and `X1` read as contact
  designators, and `THE FORD` repeats `The Ford`. The studio adds them with no finding, and the
  server's Check then refuses the arena. **Fix:** Port the rules of `check_spot_name` into the add
  tool and the analyzer. [arena-studio.ts:888](../../web/src/lib/content/arena-studio.ts#L888),
  [arena-studio.ts:304](../../web/src/lib/content/arena-studio.ts#L304)
- **B-407. The + Hold Mode button adds a second hold that makes the arena invalid.** (web, studio;
  since [#1857](https://github.com/conclavio/rustmush/pull/1857)) The server allows one `hold` per
  arena, but the button stays enabled when one exists. The checks list shows the error, while the
  readiness card says 0 errors. **Fix:** Disable the button when a hold exists, and count the
  duplicate in `analyzeArenaReadiness`.
  [arena-studio.ts:1017](../../web/src/lib/content/arena-studio.ts#L1017),
  [ArenaStudio.svelte:443](../../web/src/components/ArenaStudio.svelte#L443)
- **B-408. Repair Sheet can erase sprite pixels, and livery buttons can swap a sheet's materials.**
  (web, studio; since [#1815](https://github.com/conclavio/rustmush/pull/1815)) Repair blanks every
  pixel whose palette material is not recognized. Standard Hull assigns materials by glyph letter, so
  custom palettes are scrambled. Undo restores both, and no shipped look has a sprite sheet. **Fix:**
  Keep unknown palette entries and ask for a material. Map liveries from the current material, and
  make a second click change nothing.
  [sprite-sheet-editor.ts:1430](../../web/src/lib/content/sprite-sheet-editor.ts#L1430),
  [sprite-sheet-editor.ts:209](../../web/src/lib/content/sprite-sheet-editor.ts#L209)
- **B-409. The registration snippet for a new look names a file path that does not exist.** (web,
  studio; since [#1838](https://github.com/conclavio/rustmush/pull/1838)) The snippet always adds the
  `content/` folder of the tacsim crate. Looks live in the mush-pixel crate and load from a list in
  `look.rs`, so the pasted line cannot compile. **Fix:** Make `newPackRegistrationSnippet` return the
  `look.rs` list entry when the path is a look.
  [store.ts:453](../../web/src/lib/content/store.ts#L453),
  [studio-wizards.ts:1221](../../web/src/lib/content/studio-wizards.ts#L1221)
- **B-410. Unity authors cannot run the preflight check for upstream changes.** (Unity, studio;
  since [#1873](https://github.com/conclavio/rustmush/pull/1873)) No control calls preflight, so the
  readiness panel always warns that it has not run. The unused code would also discard the conflict
  report, because the server sends `ok: false` for conflicts. **Fix:** Add a Preflight button beside
  Open PR, keep any result that has file reports, and test `HasConflicts` before `Ok`.
  [TacSimContentStudioModal.cs:2181](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModal.cs#L2181),
  [TacSimContentStudioModal.cs:2192](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModal.cs#L2192)
- **B-411. Unity writes 10.0 as 10, so its baseline hash would not match the server's.** (Unity,
  studio; since [#1873](https://github.com/conclavio/rustmush/pull/1873)) Preflight would report false
  upstream drift for the lane file, `sky/outer_bodies.json` and any other file that holds whole-number floats. This is latent,
  because no Unity control runs preflight today. **Fix:** Keep the original number text in `JsonNode`
  and write it back unchanged, or compare parsed values on the server.
  [TacSimJson.cs:401](../../unity/Assets/_TacSim/Scripts/Runtime/Core/TacSimJson.cs#L401),
  [TacSimContentPrCoordinator.cs:364](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentPrCoordinator.cs#L364)
- **B-412. Duplicating a quest in Unity would reset the objective's market and unit to defaults.**
  (Unity, studio; since [#1853](https://github.com/conclavio/rustmush/pull/1853)) The copy lists
  objective fields one by one and leaves out market and unit. A copy of `guide_07_sell_mined_ore`
  moved its sale from Stickney to Ceres. Only tests call this today. **Fix:** Clone the entry's JSON
  and change only its id and title.
  [TacSimContentStudioModel.cs:2099](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModel.cs#L2099),
  [TacSimQuestNpcView.cs:336](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimQuestNpcView.cs#L336)
- **B-413. The Unity studio can add a requirement with the wrong pack version.** (Unity, studio;
  since [#1848](https://github.com/conclavio/rustmush/pull/1848)) Except for three known packs, the
  version is always 1. `tacsim.quests.first_steps` is version 2, so Check would refuse that pin. No
  ordinary control was found that triggers it; raw JSON editing can. **Fix:** Take the version from
  the loaded catalog, or leave the pin out and let the server add it. The web function has the same
  rule.
  [TacSimContentStudioModel.cs:1472](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModel.cs#L1472),
  [TacSimContentStudioModel.cs:3411](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModel.cs#L3411)
- **B-414. Unity quick actions put Ceres Freeport rooms and people into any station's pack.**
  (Unity, studio; since [#1704](https://github.com/conclavio/rustmush/pull/1704)) The NPC, checkpoint
  and chained quest buttons use fixed Ceres ids. An NPC added to a Stickney pack is placed in a Ceres
  room, and the author gets no warning. **Fix:** Default the room and pack from the open document, and
  leave the quest giver empty until the author picks one.
  [TacSimQuestNpcView.cs:414](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimQuestNpcView.cs#L414),
  [TacSimQuestNpcView.cs:485](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimQuestNpcView.cs#L485)
- **B-415. The Unity offline bundle verifier always warns about the branch of its own bundles.**
  (Unity, studio; since [#2154](https://github.com/conclavio/rustmush/pull/2154)) The writer stores a
  bare name in `branch_slug`. The verifier reads `branch` and expects a `content-studio/` prefix, as
  web bundles have. Only tests call the verifier today. **Fix:** Write `branch` with the prefix, as
  the web bundle does, and add a test that exports a bundle and verifies it.
  [TacSimContentPrCoordinator.cs:1275](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentPrCoordinator.cs#L1275),
  [TacSimContentPrCoordinator.cs:533](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentPrCoordinator.cs#L533)
- **B-416. Unity's add input and add output buttons always add the same commodity to a recipe.**
  (Unity, studio; since [#1702](https://github.com/conclavio/rustmush/pull/1702)) The buttons take the
  first good in the catalog and do not check whether the recipe already lists it. Two clicks give two
  lines of the same good. Raw JSON editing can fix it. **Fix:** Choose the first good not already
  listed, and let the author pick the commodity.
  [TacSimComponentStudioView.cs:365](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimComponentStudioView.cs#L365),
  [TacSimComponentStudioModel.cs:422](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimComponentStudioModel.cs#L422)
- **B-417. The Unity content studio adds empty fields to every NPC it saves and keeps old station
  requirements.** (Unity, studio; since [#1689](https://github.com/conclavio/rustmush/pull/1689))
  Unity always writes fields like `watch` and `enabled: true`, which the web omits when empty or
  default. It never removes an old station from `requires`. The server accepts this, so the harm is
  diff noise. **Fix:** Omit empty and default values as the web does. Drop a station requirement when
  nothing in the pack still needs it.
  [TacSimContentStudioModel.cs:1683](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModel.cs#L1683),
  [TacSimContentStudioModel.cs:3393](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModel.cs#L3393)
- **B-418. Unity writes small decimals in exponent form, so its release dossier checksums differ
  from the web's.** (Unity, studio; since [#2115](https://github.com/conclavio/rustmush/pull/2115))
  Unity writes `6.2695E-05` where the web writes `0.000062695`. For the unedited Ceres to Phobos lane
  pack, 123 lines and the checksum differ. The values are equal. The formatter is older; the new
  dossier exposes it. **Fix:** Format floats as JavaScript does, with no exponent at magnitudes of
  1e-6 and above. Add a golden case with small decimals.
  [TacSimJson.cs:400](../../unity/Assets/_TacSim/Scripts/Runtime/Core/TacSimJson.cs#L400),
  [TacSimReleaseDossierModel.cs:180](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimReleaseDossierModel.cs#L180)
- **B-419. Unity's ground armament audit gives a clean score of 100 to an entry that has no
  definition.** (Unity, studio; since [#1794](https://github.com/conclavio/rustmush/pull/1794)) With
  `def` removed from the 30 mm autocannon entry, Unity reports grade A and ready for release. The web
  reports grade F and 5 errors. Unity returns an empty report before any check runs. **Fix:** Report a
  missing `def` as an error instead of returning early. Add malformed entries to the golden fixture,
  and check the sensor audit, which has the same early return.
  [TacSimGroundWeaponAuditModel.cs:74](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimGroundWeaponAuditModel.cs#L74),
  [ground-weapon-audit.ts:77](../../web/src/lib/content/ground-weapon-audit.ts#L77)

### Server (21)

- **B-420. Studio PR requests can hit a rate limit or connection age limit, with an unhelpful error
  or a lost reply.** (studio, web, server; since
  [#1698](https://github.com/conclavio/rustmush/pull/1698)) Six quick PR requests return a bare
  "Request failed (429)". Separately, a slow submission on an old connection can lose its reply
  although the PR opens. How often either happens was not measured. **Fix:** Give these routes their
  own limit and show the retry time. Return a job id the client can poll, so a dropped connection does
  not hide the result. [app.rs:115](../../crates/mush-net-web/src/app.rs#L115),
  [config.rs:152](../../crates/mush-net-web/src/config.rs#L152)
- **B-421. After a hot restart that changes the feed set, SSH players keep the old panel list until
  they reconnect.** (terminal, server; since [#1722](https://github.com/conclavio/rustmush/pull/1722))
  The connection copies the panel list only while its own is empty, so reopening `@tui` does not
  refresh it. New feeds stay marked as not published. Checked by reading. **Fix:** Take the current
  list each time `@tui` opens, whenever it is not empty, and correct the stale comments.
  [server.rs:2855](../../crates/mush-net-ssh/src/server.rs#L2855),
  [ssh_bridge.rs:849](../../crates/mush-gateway/src/ssh_bridge.rs#L849)
- **B-422. The first holotank frame shows a claimed rock as open and leaves out its reserves.**
  (server, web, Unity; since [#1931](https://github.com/conclavio/rustmush/pull/1931)) The pulled
  query cannot read claim records, so it falls back to "open" instead of unknown. The next space tick
  sends the right frame. Rocks with an authored holder are correct. **Fix:** Send null for the tenure
  and contest fields when claims cannot be read.
  [commands.rs:877](../../crates/tacsim/src/space/commands.rs#L877),
  [commands.rs:855](../../crates/tacsim/src/space/commands.rs#L855)
- **B-423. Pressing Decoy twice spends two canisters, and every new combat bubble refills the rack
  for free.** (server, web, Unity; since [#1924](https://github.com/conclavio/rustmush/pull/1924)) A
  second launch only restarts the same 15 seconds. The canister count is not saved with the other
  magazines. Both rules are older; the new `+tac/decoy` command exposes them. **Fix:** Refuse or
  confirm a launch while a decoy is active, and save the count in the magazine record.
  [bubble.rs:1968](../../crates/tacsim/src/space/bubble.rs#L1968),
  [commands.rs:5132](../../crates/tacsim/src/space/commands.rs#L5132)
- **B-424. Just after a restart, a traveler who is already booked can show the `$` "Seeking paid
  passage" marker.** (server, web, Unity, terminal; since
  [#2364](https://github.com/conclavio/rustmush/pull/2364)) The marker ignores bookings until they
  have loaded, while the job board hides every traveler in that state. The window lasts until the
  first passenger tick. **Fix:** Return no marker while the bookings are not ready.
  [board.rs:22](../../crates/tacsim/src/port/passenger/board.rs#L22),
  [board.rs:40](../../crates/tacsim/src/port/passenger/board.rs#L40)
- **B-425. A player who resets their avatar elsewhere and walks back in is still drawn with the old
  look.** (web, server; since [#1366](https://github.com/conclavio/rustmush/pull/1366)) The arrival
  broadcast is skipped for a player with no saved avatar, so people who stayed in the room keep the
  old entry until their next look or move. Cosmetic only. **Fix:** On arrival or connection, broadcast
  null when the player has no saved avatar. [avatar.rs:562](../../crates/tacsim/src/avatar.rs#L562),
  [avatar.rs:579](../../crates/tacsim/src/avatar.rs#L579)
- **B-426. Unsaved avatar edits in the web customizer are lost when the player's room view
  refreshes.** (web; since [#1366](https://github.com/conclavio/rustmush/pull/1366)) The modal edits
  the live avatar directly. A look, move or reconnect fetches the saved avatar and overwrites the
  edits. The terminal client protects an open draft. **Fix:** Keep a local draft in the modal and
  write the live avatar only on save.
  [TacsimAvatarModal.svelte:36](../../web/src/components/TacsimAvatarModal.svelte#L36),
  [tacsim.svelte.ts:2836](../../web/src/lib/stores/tacsim.svelte.ts#L2836)
- **B-427. Worlds that already hold the guided quest keep its old refit text, and the boot log says
  nothing.** (server; since [#2364](https://github.com/conclavio/rustmush/pull/2364)) The step text
  and digest changed, but the pack stayed at version 3. Boot reports only a higher version. The old
  text asks for more than is needed but still works. **Fix:** Raise the pack to version 4, and warn at
  boot when the version is equal but the digest differs.
  [guided_onboarding.json:4](../../crates/tacsim/content/quests/guided_onboarding.json#L4),
  [module.rs:210](../../crates/mush-content/src/module.rs#L210)
- **B-428. Mined or salvaged goods can show a purchase price after an earlier bought stack was sold
  out.** (server, web, Unity, terminal; since
  [#1350](https://github.com/conclavio/rustmush/pull/1350)) Selling out deletes the cost row. The
  fallback then reads the old purchase quotes and applies that price to the whole new stack, before
  the check that marks ore as mined. **Fix:** Keep an empty row after a sell-out so the fallback can
  tell "sold out" from "never tracked".
  [bulletin.rs:358](../../crates/tacsim/src/port/bulletin.rs#L358),
  [bulletin.rs:232](../../crates/tacsim/src/port/bulletin.rs#L232)
- **B-429. The daily market bulletin is rebuilt every 5 seconds, and can change mid-day, while any
  house good is sold out.** (server; since [#1350](https://github.com/conclavio/rustmush/pull/1350))
  The flag that ends first-day setup is worked out again at each publication. A bulletin published
  with a good out of stock stays in setup mode until restock. The extra work is bounded. **Fix:** Set
  the flag once and keep it, and run the bulletin before the port tick stamps its elapsed time.
  [bulletin.rs:570](../../crates/tacsim/src/port/bulletin.rs#L570),
  [bulletin.rs:629](../../crates/tacsim/src/port/bulletin.rs#L629)
- **B-430. Goods bought straight into works and yard orders leave dead rows in the capped cost
  ledger.** (server; since [#1350](https://github.com/conclavio/rustmush/pull/1350)) Nothing removes
  the row when an order closes. After roughly 700 such orders, live rows are pushed out. The whole
  ledger is also rewritten on every trade. **Fix:** Skip works escrow vaults when recording purchases,
  and drop a vault's rows when it closes.
  [proceeds.rs:484](../../crates/tacsim/src/port/proceeds.rs#L484),
  [bulletin.rs:203](../../crates/tacsim/src/port/bulletin.rs#L203)
- **B-431. A purchase that settles during crash recovery is never added to the cost ledger.**
  (server; since [#1350](https://github.com/conclavio/rustmush/pull/1350)) The boot path's shared test
  was not extended when purchase tracking was added. The shown cost is wrong only if the hold already
  has a row for that good. **Fix:** Include Draw and Hold lots in `needs_proceeds_notification`.
  [trade.rs:3580](../../crates/mush-market/src/trade.rs#L3580),
  [trade.rs:3597](../../crates/mush-market/src/trade.rs#L3597)
- **B-432. The port locker pane shows goods as missing when the server cannot read them.** (server,
  web, Unity, terminal; since [#1360](https://github.com/conclavio/rustmush/pull/1360)) A failed
  inventory read becomes zero, so the locker looks empty with no rent. The hold view returns nothing
  instead. This needs a refused read or corrupt data; only the display is wrong. **Fix:** Return no
  locker data, or mark it unreadable, on the first read error.
  [ship.rs:2137](../../crates/tacsim/src/port/ship.rs#L2137),
  [port_tick.rs:2763](../../crates/tacsim/src/port_tick.rs#L2763)
- **B-433. With push on, Content Studio preflight counts no open studio branches while its PRs are
  still open.** (web, server, studio; since [#1870](https://github.com/conclavio/rustmush/pull/1870))
  The list reads only local branches, and a successful push deletes the local branch. The list is
  advisory, and push is off by default. With push off, branches are listed but never pruned. **Fix:**
  Fetch with prune and list the `content-studio/*` branches on origin, leaving out those already
  merged into the base. [content_pr.rs:1027](../../crates/mush-net-web/src/content_pr.rs#L1027),
  [content_pr.rs:546](../../crates/mush-net-web/src/content_pr.rs#L546)
- **B-434. Content Studio preflight can report clean against an old base commit when `git fetch`
  fails.** (web, Unity, server, studio; since
  [#1870](https://github.com/conclavio/rustmush/pull/1870)) The fetch result is discarded and the last
  known `origin/<base>` is used. Neither the response nor the log mentions the failure. The base
  commit is shown, so an attentive person could notice. **Fix:** Return a stale-base flag with the
  fetch error, show it in the clients, and log a warning.
  [content_pr.rs:471](../../crates/mush-net-web/src/content_pr.rs#L471)
- **B-435. The Content Studio PR routes read a request body of up to 4 MiB before they check the
  token.** (server, studio; since [#1698](https://github.com/conclavio/rustmush/pull/1698)) The body
  is parsed before the token check, even when the feature is off. The routes also sit outside the 30
  second request timeout. Rate and connection limits keep the effect small. **Fix:** Check the token
  in a layer that runs before the body is read, and put a 30 second limit on the body read.
  [content_pr.rs:583](../../crates/mush-net-web/src/content_pr.rs#L583),
  [content_pr.rs:1231](../../crates/mush-net-web/src/content_pr.rs#L1231)
- **B-436. The Content Studio PR drawer labels the server checkout's own commit as the base branch's
  commit.** (web, server, studio; since [#1698](https://github.com/conclavio/rustmush/pull/1698)) The
  status route returns `HEAD` of the server's checkout, which this module never moves. Preflight and
  PR creation prefer `origin/<base>`, so the two can differ. The text is informational only. **Fix:**
  Resolve the commit from `origin/<base>`, with the local branch as the fallback.
  [content_pr.rs:538](../../crates/mush-net-web/src/content_pr.rs#L538),
  [WorkspacePrDrawer.svelte:670](../../web/src/components/WorkspacePrDrawer.svelte#L670)
- **B-437. A server stop during a Content Studio PR leaves a temporary checkout and a stale git
  worktree entry.** (server, studio; since [#1698](https://github.com/conclavio/rustmush/pull/1698))
  Cleanup runs in a detached task that shutdown does not wait for, and nothing sweeps leftovers. The
  cost is about 234 MiB of disk and possibly a stuck branch. Later submissions still work. **Fix:**
  Prune worktrees and remove leftover `rustmush-cs-pr-*` directories at startup, and correct the
  header comment that promises cleanup.
  [content_pr.rs:710](../../crates/mush-net-web/src/content_pr.rs#L710),
  [content_pr.rs:498](../../crates/mush-net-web/src/content_pr.rs#L498)
- **B-438. Content Studio Check passes some cab template, house manifest and picket cast files that
  the game refuses.** (server, studio) Check never applies cab templates, accepts a house manifest
  without `source_bytes`, and skips the picket digest when the script is missing. The first two fail
  at load; an unheld digest stops that actor sailing. **Fix:** Apply the candidate templates to the
  catalog during Check, require `source_bytes`, and refuse a picket doctrine whose script is not
  found. [content_studio.rs:3118](../../crates/tacsim/src/content_studio.rs#L3118),
  [content_studio.rs:2910](../../crates/tacsim/src/content_studio.rs#L2910)
- **B-439. After a live publish, the Content Studio drift list shows the live version as the shipped
  version.** (web, Unity, server, studio; since
  [#1708](https://github.com/conclavio/rustmush/pull/1708)) The shipped version is read from the live
  copy when one exists, so both numbers match. The row then says `digest_drift` where it should say
  `version_drift`. The pack is still flagged as drifted. **Fix:** Read the shipped version from the
  compiled-in pack bytes, where the shipped digest is already read.
  [content_studio.rs:1292](../../crates/tacsim/src/content_studio.rs#L1292),
  [content_studio.rs:1718](../../crates/tacsim/src/content_studio.rs#L1718)
- **B-440. The test that guards against false unit look warnings can never fail.** (CI; since
  [#1870](https://github.com/conclavio/rustmush/pull/1870)) The test reads `audit_findings`, a key the
  catalog never writes. The findings are under `audit.findings`. The missing key becomes an empty
  list, so the assertion always passes. Nothing at run time is affected. **Fix:** Read
  `/audit/findings` and fail the test when it is missing.
  [content_studio.rs:6436](../../crates/tacsim/src/content_studio.rs#L6436),
  [content_studio.rs:1565](../../crates/tacsim/src/content_studio.rs#L1565)

## 7. Older than the two weeks

The review met these 39 on the way. They are not new, so they are kept apart. The two P1s are in
batch 5 of §2 all the same, because the new one-click buttons make B-442 worse.

### B-441. In live arena combat in Unity, key 2 sends half throttle and all stop together, and key 4 can also switch emissions

*Unity; since [#1319](https://github.com/conclavio/rustmush/pull/1319)*

A player drives a tank in the arena with its power on. The help card says keys 1 to 4 set the
throttle. The same keys also press action bar slots 1 to 4 in the same frame:

- Key 2 sends the half throttle speed and also `speed 0`. Nothing in the project fixes which is sent
  last, so the tank may stop.
- Key 3 sets cruise and also sends an unasked `scan`.
- Key 4 sets full throttle and, on a hull with a jammer, also switches emissions.
- Key 1 is harmless, because STARTUP is disabled once power is on.

One key press should send one command. Two components read the number keys, and neither knows about
the other. The letter hotkeys have an arena exception; the number keys do not.

This was there before the review period.

Workaround: drive with W and S, stop with 0 or X, or type a speed command.

Checked: read only, not run in Unity.

**Fix.** Skip the number key loop in `TacSimHudController` while the arena is active, or move the
arena slots to free keys. Add a test that one key press sends one command.

**Where.**
[TacSimHudController.cs:5158](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimHudController.cs#L5158),
[OocArenaController.cs:3880](../../unity/Assets/_TacSim/Scripts/Runtime/Arena/OocArenaController.cs#L3880),
[TacSimMissionOverlays.cs:1784](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimMissionOverlays.cs#L1784),
[TacSimMissionOverlays.cs:8709](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimMissionOverlays.cs#L8709),
[TacSimKeybindHelp.cs:126](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimKeybindHelp.cs#L126)

### B-442. In Unity a clicked button keeps focus, so pressing Space to fire, or Enter, presses that button again

*Unity; before the period*

A player clicks a button on the helm or arena action bar, then presses Space to fire. The gun fires,
and the clicked button is pressed again. In the arena, W, A, S and D also move the focus between
buttons while driving, so Space may press a neighboring button. In the exchange, Enter or Space
after a purchase sends a second purchase, because BUY has no confirm step.

A key press should not repeat an earlier click. The interface uses Unity's standard input module
with default navigation. That keeps a clicked button selected and sends it the Submit action, which
this project binds to Return, Enter and Space. No script turns this off.

This was there before the review period. The one-click purchase buttons added since make it matter
more.

Workaround: click an empty part of the view first, which clears the focus.

Checked: the project code and the Unity UI package source were read. It was not run in Unity.

**Fix.** Set `EventSystem.sendNavigationEvents` to false in `EnsureEventSystem`, or set navigation
to None on every shared button. Add a play mode test that clicks a button, sends Submit and expects
one command.

**Where.**
[TacSimHudController.cs:1587](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimHudController.cs#L1587),
[TacSimHudController.cs:11601](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimHudController.cs#L11601),
[InputManager.asset:265](../../unity/ProjectSettings/InputManager.asset#L265),
[TacSimHudController.cs:5081](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimHudController.cs#L5081),
[TacSimHudController.cs:10060](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimHudController.cs#L10060)

### P2

- **B-443. Editing a quest that depends on another quest pack pins that pack at version 1, and the
  server refuses it.** (web, Unity, server, studio; since
  [#227](https://github.com/conclavio/rustmush/pull/227)) Change any text in `survey_work` and its
  requirement on `first_steps` goes from version 2 to 1. The editor rebuilds the list from a small
  fixed table that defaults to 1. The server needs an exact version, and its repair step skips packs
  already listed. The rewrite was reproduced in node; the refusal was read. New quests that chain to
  `first_steps` or `guided_onboarding` also hit it. Unity is wrong only when it adds a pin. **Fix:**
  Take versions from the catalog the server sends and keep existing pins that are still needed. Let
  the server correct a stale pin.
  [quest-editor.ts:301](../../web/src/lib/content/quest-editor.ts#L301),
  [content_studio.rs:3452](../../crates/tacsim/src/content_studio.rs#L3452),
  [pack.rs:678](../../crates/mush-content/src/pack.rs#L678)
- **B-444. Studio Check signs broken station layouts, and Publish can then stop part way and leave
  the live station half applied.** (server, studio; before the period) Studio Check never runs the
  atlas validator that `@atlas/pack apply` runs first. For station packs it checks only exit names and
  anchoring, and passes an exit it cannot decode. A stamped lift core uses the mode `lift`, which the
  server does not know, so Publish creates the rooms and then stops at the exit. Publish does report
  the anomaly. The gap is older than the review window. Read only, not run. **Fix:** Run
  `mush_atlas::validate` in `validate_and_sign` for neighborhood, region and site packs, and return
  every blocking finding as a refusal.
  [content_studio.rs:3346](../../crates/tacsim/src/content_studio.rs#L3346),
  [apply.rs:276](../../crates/mush-atlas/src/apply.rs#L276),
  [content_studio.rs:3706](../../crates/tacsim/src/content_studio.rs#L3706)
- **B-446. The quest editor saves a quest with no prerequisite field as open, which drops its
  paid-passage gate.** (studio, Unity; before the period) The server reads a missing `prerequisite` as
  paid passage and omits it when saving that value. The editor starts from `open`, so any edit writes
  `open`, and a player could take the quest without having carried the passenger. The shipped example,
  `quest.leila_second_reading`, also loses its giver pack in the same edit, so publish is refused
  first. The gate is lost only if the giver pack is named. The round trip was run in node. **Fix:**
  Read a missing field as paid passage. Write `open` explicitly and omit the paid-passage default.
  [quest-editor.ts:213](../../web/src/lib/content/quest-editor.ts#L213),
  [model.rs:49](../../crates/tacsim/src/quest/model.rs#L49),
  [TacSimContentStudioModel.cs:2464](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentStudioModel.cs#L2464)
- **B-447. Publishing a governed hardware price stops new integration and refit work until the
  server restarts.** (server, studio; since [#783](https://github.com/conclavio/rustmush/pull/783))
  Staff change one hardware price in the studio and publish. The reply says the pack was hot-reloaded,
  but the counter still quotes the shipped price. New integrate and refit work then finds no recipe.
  Publish replaces the loaded pack at the same version, while the recipe authority still holds the
  shipped pack and returns nothing when the two differ. This applies only where the governed hardware
  composition runs. Found by reading; not run. **Fix:** Validate the hardware pack but do not install
  it in the live store. Say in the summary that it takes effect at the next build.
  [content_studio.rs:3804](../../crates/tacsim/src/content_studio.rs#L3804),
  [recipes.rs:176](../../crates/tacsim/src/hardware/recipes.rs#L176),
  [composition.rs:480](../../crates/tacsim/src/hardware/composition.rs#L480)
- **B-448. A player whose retrieval job lapses is told "Nothing is charged" although their bond was
  forfeited.** (server; since [#767](https://github.com/conclavio/rustmush/pull/767)) A player accepts
  a 5,000 cr retrieval, escrows a 1,000 cr bond and misses the window. The bond goes to the poster,
  but the notice says nothing is charged. A second notice says the escrow was forfeit, so the two
  contradict. If the hull was already in a carrier's bay, the job closes, yet both parties are told
  Tycho Mutual has it. The text predates the bond. Read only. **Fix:** Use separate texts for the
  acceptor (naming the forfeited bond), for the poster, and for the case where the hull is held in a
  bay and the job is closed. [retrieval.rs:133](../../crates/tacsim/src/surface/retrieval.rs#L133),
  [retrieval.rs:965](../../crates/tacsim/src/surface/retrieval.rs#L965),
  [retrieval.rs:917](../../crates/tacsim/src/surface/retrieval.rs#L917)
- **B-449. Unity shows a contact with no reading as HEALTH: INTACT and paints an unclassified one as
  the opposing team.** (Unity; before the period) The server sends `health: null` until the scope has
  a reading and `party: null` until the contact is classified. Unity's JSON reader returns its
  fallback for null, so health becomes `intact` and party becomes the side opposite the player's own.
  The target card then prints `HEALTH: INTACT`, the 3D unit gets the opposing paint, and the opposing
  alive count goes up. The `UNKNOWN` fallback cannot appear for these contacts. Read only. **Fix:**
  Keep null as unknown for both fields. Use neutral paint, leave the contact out of the team counts,
  and print UNKNOWN until the server sends the word.
  [OocArenaController.cs:2892](../../unity/Assets/_TacSim/Scripts/Runtime/Arena/OocArenaController.cs#L2892),
  [OocArenaController.cs:2880](../../unity/Assets/_TacSim/Scripts/Runtime/Arena/OocArenaController.cs#L2880),
  [OocArenaController.cs:3440](../../unity/Assets/_TacSim/Scripts/Runtime/Arena/OocArenaController.cs#L3440)
- **B-450. Moving the web auto-fire odds slider or mount list arms auto-fire and cancels FIRE
  HOLD.** (web; before the period) A pilot on `FIRE HOLD` who drags the slider to choose a threshold
  for later gives the order to open fire. Every change calls the function that arms the rule, even
  when no rule is armed. It sends `FIRE FREE` first, then the `FIRE ... WHEN odds` line. The slider
  listens to both input and change, so one drag sends an order at each step. The newer preset chips do
  the same. Read only. **Fix:** While no rule is armed, only store the value. While armed, re-send on
  change and not on input, and never send `FIRE FREE` from a value control.
  [CockpitScreen.svelte:1043](../../web/src/components/CockpitScreen.svelte#L1043),
  [CockpitScreen.svelte:1073](../../web/src/components/CockpitScreen.svelte#L1073),
  [CockpitScreen.svelte:1067](../../web/src/components/CockpitScreen.svelte#L1067)
- **B-451. Lock Nearest fills in a command the server always refuses, on web and terminal.** (web,
  terminal; before the period) With no lock held, action-bar slot 3 fills in `lock nearest`, and the
  web status pill says `Press [3] Lock`. The pilot sends it and gets `No such contact.` The server
  accepts `nearest` only in a standing rule with `WHEN`. Without it, the word is looked up as a
  contact name. Auto-target and locking with Tab both work. Read only. **Fix:** Fill in the name of
  the nearest or best hostile contact, or make the server accept `LOCK nearest` without `WHEN`.
  [CockpitScreen.svelte:787](../../web/src/components/CockpitScreen.svelte#L787),
  [action_bar.rs:870](../../crates/mush-net-ssh/src/tui/action_bar.rs#L870),
  [sensors_spots.rs:339](../../crates/tacsim/src/match_/cockpit/sensors_spots.rs#L339)
- **B-452. The Unity own-armor readout shows turret and track values, so a stripped hull plate can
  read 100%.** (Unity; before the period) The client writes one front, left, right and rear value
  while walking every section, so the last section wins. The line tank lists hull, turret, then
  tracks, so front and rear show the turret and the sides show the tracks. With the hull front gone
  and the turret intact, the display says `F: 100%` and the armor-loss alert stays silent. A separate
  `WEAK FRONT` tag does appear, because it adds up all sections. Read only. **Fix:** Take the four
  values from the hull section, or use the lowest or summed armor per facing across sections.
  [OocArenaController.cs:3312](../../unity/Assets/_TacSim/Scripts/Runtime/Arena/OocArenaController.cs#L3312),
  [TacSimMissionOverlays.cs:9286](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimMissionOverlays.cs#L9286),
  [TacSimTacticalBrackets.cs:1156](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimTacticalBrackets.cs#L1156)
- **B-453. Text another player wrote can become a one-click `Buy Core` chip that pays with no price
  shown.** (web, Unity; before the period) A seller files a private core or hull offer at a high
  price, then sends the buyer text holding `+core/accept #99=go`. The buyer gets a `Buy Core #99` chip
  with no price or sender, and one click pays. The offer must be real. The web does not fence
  `+orders` text. Unity misses ticket comments and mail text after a `----` line. The web `+orders`
  case was run in node; Unity was read only. **Fix:** Build chips only from known server offer
  templates or a structured offer feed. Have the chip send the preview form without `=go`, and show
  the price. [tacsim.svelte.ts:1646](../../web/src/lib/stores/tacsim.svelte.ts#L1646),
  [chatOffers.ts:239](../../web/src/lib/tacsim/chatOffers.ts#L239),
  [TacSimGameCoordinator.cs:6505](../../unity/Assets/_TacSim/Scripts/Runtime/Core/TacSimGameCoordinator.cs#L6505)
- **B-454. Unity `ROVER STATUS` button always gets the `+tv` usage text, never the rig's status.**
  (Unity; before the period) The button on the character sheet sends `+tv/1 status`. The server's
  `+tv` grammar has no `status` word, so it answers with the usage text. The status read is the bare
  `+tv` or `+tv/1`. No state changes. Workaround: use the `Rig Status (+tv)` button elsewhere in
  Unity, or type `+tv`. Read only, not run. **Fix:** Send `+tv/{slot}` with no extra word. Extend the
  client verb contract test to check the first word after `+tv`.
  [TacSimCharacterSheet.cs:899](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimCharacterSheet.cs#L899),
  [tv.rs:1828](../../crates/tacsim/src/port/tv.rs#L1828),
  [tv.rs:1911](../../crates/tacsim/src/port/tv.rs#L1911)
- **B-455. Opening the web Sailing modal under way can end the voyage in the client.** (web; before
  the period) Opening the modal sends `+ship/orders`. When the next leg is a buy or sell at the
  destination, the server prints "Next due: order 2 when the Lark docks at Stickney." The client's
  loose match on `docks at` reads that as an arrival. It marks the ship docked, clears the voyage and
  closes the cruise view until the next trade frame. Server state is not affected. Checked by running
  the store code in node. **Fix:** Remove the `docks at` alternative from the pattern now. Then take
  dock and voyage changes from `port.trade` instead of text.
  [tacsim.svelte.ts:1738](../../web/src/lib/stores/tacsim.svelte.ts#L1738),
  [tacsim.svelte.ts:2136](../../web/src/lib/stores/tacsim.svelte.ts#L2136),
  [orders.rs:1231](../../crates/tacsim/src/port/orders.rs#L1231)
- **B-456. Unity: selling the ore before turn-in replaces the mining quest's finish buttons with
  `RECOVER RIG`.** (Unity; before the period) Finish the mining step, sell the ore at Ceres, then talk
  to Rosalind. Every quest button sends `+tv/1 recover go`, which the server refuses because the rig
  is already in the bay. The client takes an empty hold to mean that the rig is still out. The server
  needs only the mining receipt. Workaround: type `+quest/finish Rosalind`, or carry 1 t of carbon ore
  again. Read only, not run. **Fix:** Never let the rig check override a quest that can be finished or
  checked now. Read whether the rig is out from its live status, not from the hold.
  [TacSimQuestJournal.cs:1024](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimQuestJournal.cs#L1024),
  [TacSimQuestJournal.cs:3358](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimQuestJournal.cs#L3358),
  [TacSimQuestJournal.cs:3802](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimQuestJournal.cs#L3802)
- **B-457. Unity mail `READ` and `DEL` can act on a message in a different folder than the one
  shown.** (Unity; before the period) Click SENT, close the client and reconnect. The window opens on
  the inbox, but the server still has the sent folder selected. `DEL` on row 1 then moves sent message
  1 to trash, and `READ` opens the wrong message. The buttons send only a row number, and the server
  reads it in its own current folder. Workaround: click a folder tab first. Trash can be recovered.
  Read only, not run. **Fix:** Send `@mail/folder` for the shown folder when the Mail tab opens.
  Better, let the commands accept the stable message id.
  [TacSimSocialAndMailModal.cs:768](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimSocialAndMailModal.cs#L768),
  [TacSimSocialAndMailModal.cs:760](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimSocialAndMailModal.cs#L760),
  [TacSimSocialAndMailModal.cs:1840](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimSocialAndMailModal.cs#L1840)

### P3

- **B-458. `+works/deliver` and `+yard/deliver` can miss parts in a hold that carries more than 32
  lots.** (server; before the period) The lot scan stops at 32 lots of any commodity, then filters for
  the part. So `=all` can answer "That hold carries none of order N's short bill goods." Pooled goods
  are unaffected. **Fix:** Filter for the wanted commodities and clean parts during the scan, then
  apply the 32-lot cap to the move. [works.rs:779](../../crates/tacsim/src/port/works.rs#L779),
  [works.rs:1489](../../crates/tacsim/src/port/works.rs#L1489)
- **B-459. Editing a unit design during a check pairs the old signed rules with the new look and
  id.** (web, studio; since [#197](https://github.com/conclavio/rustmush/pull/197)) The reply is
  accepted without comparing it to the current draft, so download and PR are enabled for rules nobody
  checked. Each check also replaces a typed PR title and body. Found by reading. **Fix:** Remember the
  draft that was sent and drop the reply if the draft has changed. Fill the PR fields only while they
  are empty. [UnitDesignerStudio.svelte:211](../../web/src/components/UnitDesignerStudio.svelte#L211),
  [UnitDesignerStudio.svelte:274](../../web/src/components/UnitDesignerStudio.svelte#L274)
- **B-460. The ammunition form's penetration list leaves out two classes that shipped rounds use.**
  (web, studio; since [#228](https://github.com/conclavio/rustmush/pull/228)) The list offers `he`,
  `ap` and `beam`, but shipped rounds also use `ball` and `shaped`, which show blank. The panel below
  has the full list. No stock rule reads the class. Found by reading. **Fix:** Remove the first list,
  or share one option list between the two controls.
  [CatalogStudio.svelte:1288](../../web/src/components/CatalogStudio.svelte#L1288),
  [ResolutionAmmoCorePlantStudio.svelte:485](../../web/src/components/ResolutionAmmoCorePlantStudio.svelte#L485)
- **B-461. The quest form has no route fields for trade and paid passage steps.** (web, studio;
  before the period) A new step is fixed at Stickney to Ceres. The server refuses a passage step that
  does not match the traveler's route, so a Ceres to Stickney traveler needs raw JSON editing.
  **Fix:** Add origin and destination selects for both kinds, and fill them from the chosen traveler's
  terms. [QuestStudio.svelte:1118](../../web/src/components/QuestStudio.svelte#L1118),
  [QuestStudio.svelte:1029](../../web/src/components/QuestStudio.svelte#L1029)
- **B-462. Ceres hire NPCs are told that hiring has no wage charge, but hired crew are billed every
  IC day.** (server; before the period) The NPC knowledge text predates crew wages of 10 or 20 cr an
  IC day. An NPC may therefore misstate the cost. `+sortie/crew` prints the true wage before hiring.
  NPC speech was not tested. **Fix:** Replace the sentence in all three entries with the current wage
  terms. [ceres.json:35](../../crates/tacsim/content/crew/ceres.json#L35),
  [ceres.json:89](../../crates/tacsim/content/crew/ceres.json#L89)
- **B-463. The web replay and cockpit overwrite each other's HD setting with values the other
  misreads.** (web; before the period) Both use the key `rustmush.pictureHd`. The cockpit stores `on`
  or `off` and the replay stores `1` or `0`. Turning HD off in a replay brings the cockpit back in HD.
  Read only. **Fix:** Use one shared load and save helper with one set of values.
  [ReplayScreen.svelte:97](../../web/src/components/ReplayScreen.svelte#L97),
  [ReplayScreen.svelte:76](../../web/src/components/ReplayScreen.svelte#L76)
- **B-464. The Unity tactical overview offers BEAM on neutral ships, and the server refuses the
  shot.** (Unity; before the period) Overview rows at the helm carry no neutral flag, so every ship
  that is not an ally gets BEAM. On a neutral the server answers `Cannot fire on a non-hostile
  contact.` Read only. **Fix:** Pass the neutral flag to the row and show HAIL for neutral ships.
  [TacSimTacticalOverview.cs:908](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimTacticalOverview.cs#L908),
  [TacSimTacticalOverview.cs:522](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimTacticalOverview.cs#L522)
- **B-465. A command typed into the Unity palette can run an unrelated entry instead.** (Unity;
  before the period) Typed text is sent only when nothing matches, and letters in order anywhere in an
  entry count as a match. In a copied matcher, `north` hit Simulator Match History. The selected row
  is visible first. **Fix:** Limit the loose match to titles or word starts, and always offer a Send
  as typed row.
  [TacSimCommandPalette.cs:1772](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimCommandPalette.cs#L1772),
  [TacSimCommandPalette.cs:242](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimCommandPalette.cs#L242)
- **B-466. The Unity star chart rebuilds its list and repaints its texture on trade updates even
  while closed.** (Unity; before the period) Each trade state change recreates the sidebar rows and
  fills a 512 by 512 texture on the CPU, with no check that the chart is open. The frame cost was not
  measured. Read only. **Fix:** When the chart is closed, mark it dirty and return. Rebuild once when
  it opens.
  [TacSimSolarSystemMap.cs:572](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimSolarSystemMap.cs#L572),
  [TacSimSolarSystemMap.cs:418](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimSolarSystemMap.cs#L418)
- **B-467. A replay of the match just played shows the last live contacts frozen among the replay
  units.** (Unity; before the period) `ExitArena` leaves the live contact vehicles in the scene, and
  replay hides only the player's own vehicle. The same match keeps its terrain, so no rebuild clears
  them. **Fix:** Destroy the contact vehicles in `ExitArena`, or hide them when replay or observer
  mode starts.
  [OocArenaController.cs:3510](../../unity/Assets/_TacSim/Scripts/Runtime/Arena/OocArenaController.cs#L3510),
  [OocArenaController.cs:2297](../../unity/Assets/_TacSim/Scripts/Runtime/Arena/OocArenaController.cs#L2297)
- **B-468. Unity draws a gold capture zone at spot B in arena matches that have no objective.**
  (Unity; before the period) Skirmish, the default mode, has no hold objective. The live map never
  sets the hold spot, so it stays at a hard-coded B. A bare `order all advance` also goes to B.
  **Fix:** Take the hold spot from the cockpit frame's objective, and draw no hold ring when that
  objective is null. Remove the B default. **Left:** A replay of a hold match draws the zone of
  its arena, but staff who watch a running match see none, because `arena.observer` names neither the
  mode nor the objective.
  [TacSimTerrainDecoder.cs:116](../../unity/Assets/_TacSim/Scripts/Runtime/World/TacSimTerrainDecoder.cs#L116),
  [OocArenaController.cs:1773](../../unity/Assets/_TacSim/Scripts/Runtime/Arena/OocArenaController.cs#L1773)
- **B-469. Recover Rig buttons always address rig 1, whichever rig is out.** (web, Unity; before the
  period) Quest recovery buttons send `+tv/1 recover go`. A player who used rig 2 is refused. The
  quest itself tells players to use rig 1, so few meet this. Read only. It predates the review period.
  **Fix:** Take the slot from the deployed rig and build the label from it.
  [TacsimPortModals.svelte:5715](../../web/src/components/TacsimPortModals.svelte#L5715),
  [TacsimPortModals.svelte:7935](../../web/src/components/TacsimPortModals.svelte#L7935)
- **B-470. A quest update takes keyboard focus out of the Sailing form while the player is typing.**
  (web; before the period) The open effect focuses the modal and also reads the quest destination,
  which is a new object on each quest frame. So the effect runs again. Checked with a small Svelte
  copy. **Fix:** Focus the modal only when the active modal changes, and read the quest destination
  inside `untrack()`.
  [TacsimPortModals.svelte:1343](../../web/src/components/TacsimPortModals.svelte#L1343),
  [TacsimPortModals.svelte:1345](../../web/src/components/TacsimPortModals.svelte#L1345)
- **B-471. The simulator center shows drill buttons that the server always refuses there.** (web;
  before the period) The Async Drills row does not check whether the player is in a ship's simulator
  bay. A click closes the console and sends `SIM DRILL`, which the server answers only with a refusal.
  **Fix:** Show the drill row only in a ship's simulator bay, or disable it there with the server's
  explanation.
  [TacsimPortModals.svelte:32499](../../web/src/components/TacsimPortModals.svelte#L32499),
  [TacsimPortModals.svelte:32335](../../web/src/components/TacsimPortModals.svelte#L32335)
- **B-472. Unity's second confirm click rereads the form, so an edit made in between is committed
  without a preview.** (Unity; before the period) The armed state is keyed only by the button and
  lasts 8 seconds. If the player changes a haul fee and clicks again, the new fee is posted. The form
  does show that value. **Fix:** Keep the previewed command with the armed key and send that one, and
  disarm when an input it used changes.
  [TacSimEconomyPanels.cs:11304](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L11304),
  [TacSimEconomyPanels.cs:3565](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs#L3565)
- **B-473. Web and Unity offer part quantities of market lots that the server sells only whole.**
  (web, Unity; before the period) Both clients ignore `is_exact_lot`. Buying 10 of a 40-unit exact lot
  is refused with "That lot is sold whole: quote it at 40." Nothing is charged. It mainly affects
  player listings. **Fix:** Read `is_exact_lot` in both clients, lock the quantity to the full lot and
  label it as sold whole. The planners pass such a lot over, unless it is one
  unit. [trade.ts:1572](../../web/src/lib/tacsim/trade.ts#L1572),
  [trade.ts:1501](../../web/src/lib/tacsim/trade.ts#L1501)
- **B-474. The web command palette says `Funded bids ready` without looking at any bids.** (web;
  before the period) The payout estimate gets no market bulletins, so it uses fixed prices for
  Stickney and Ceres. The row still appears after the bids are filled. It only opens the trade modal.
  Read only. **Fix:** Pass the market bulletins at both calls, and use the funded bids wording only
  when a live bid matched. [game.svelte.ts:2841](../../web/src/lib/game.svelte.ts#L2841),
  [game.svelte.ts:2802](../../web/src/lib/game.svelte.ts#L2802)
- **B-475. Web market `Load more` can drop the first page when a refresh is already in flight.**
  (web; before the period) One flag marks the next trade frame as a further page. A refresh reply that
  lands first uses it up, so page 2 replaces page 1. The next refresh restores page 1. Run in node.
  **Fix:** Have the frame echo the requested `after` value, and use that to decide whether to append.
  [tacsim.svelte.ts:1819](../../web/src/lib/stores/tacsim.svelte.ts#L1819),
  [tacsim.svelte.ts:2114](../../web/src/lib/stores/tacsim.svelte.ts#L2114)
- **B-476. In Unity, a second server prompt replaces the first, and the first is never answered.**
  (Unity; before the period) Closing a prompt sends a cancel, but opening another over it only drops
  the reference. The lost request falls to its default when its timeout ends. Read only. **Fix:**
  Queue server requests, or send the cancel for the pending one before replacing it.
  [TacSimHudController.cs:11005](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimHudController.cs#L11005),
  [TacSimHudController.cs:11417](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimHudController.cs#L11417)
- **B-477. A destroyed Unity HUD stays subscribed to the trade state because teardown removes the
  wrong handler.** (Unity; before the period) Teardown removes `RefreshTradeTerminal`, which was never
  subscribed, and leaves the two bound handlers attached. It matters mostly in tests and rebuilds.
  Read only. **Fix:** Call `BindTradeState(null)` in `OnDestroy`, or unsubscribe both bound handlers
  there.
  [TacSimHudController.cs:1198](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimHudController.cs#L1198),
  [TacSimHudController.cs:6871](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimHudController.cs#L6871)
- **B-478. The history key on the terminal dice screen always fails, because `+roll/last` does not
  exist.** (terminal; before the period) The server's `+roll` has no switches. The contract test
  already lists this as a known dead end. The web roll builder has similar faults, but this game never
  opens that screen. Read only. **Fix:** Remove the history key or add `/last` on the server, then
  delete the allowlist row. Remove the unused web roll builder.
  [screen.rs:721](../../crates/mush-net-ssh/src/tui/screen.rs#L721),
  [roll.rs:75](../../crates/tacsim/src/sheet/roll.rs#L75)
- **B-479. Unity tells a player with a stranded rig to use `+tv/status`, which the server refuses.**
  (Unity; before the period) Rig status is plain `+tv` or `+tv/<n>`. The wrong hint shows on the
  character sheet and a mission overlay. Read only. **Fix:** Name `+tv/<n>` with the addressed rig's
  slot number.
  [SurfaceMiningController.cs:1099](../../unity/Assets/_TacSim/Scripts/Runtime/Surface/SurfaceMiningController.cs#L1099),
  [TacSimCharacterSheet.cs:1873](../../unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimCharacterSheet.cs#L1873)
- **B-480. Unity never shows a hold score or red and blue zone colors, because no server frame sends
  the score.** (Unity, server; before the period) The display is guarded, so nothing false appears.
  Several edit-mode tests feed in an invented `hold_score` and pass. Read only. **Fix:** Send a score
  in the cockpit objective block, or delete the reader and the tests that inject the field.
  [OocArenaController.cs:2613](../../unity/Assets/_TacSim/Scripts/Runtime/Arena/OocArenaController.cs#L2613),
  [OocArenaController.cs:4531](../../unity/Assets/_TacSim/Scripts/Runtime/Arena/OocArenaController.cs#L4531)

## 8. Checked and refuted

These nine were reported and did not survive a second reading. They are listed so that nobody reports
them again.

| Claim | Why it is not a bug |
|---|---|
| The outer-system card recommends hauling 100 t of propellant as cargo | The row is wrong, but no client draws it |
| The interdiction card gives closing speeds 1,000 times too high | The unit is wrong in data that no client draws |
| The support fleet card has wrong masses and tow ratings | The same: only tests read the table |
| The port audit card publishes the inspection odds | The odds are right, and no ruling hides them. Doc 53 asks the question |
| The space engagement card invents a 100,000 km bound | Doc 35 §6.1 gives the figure |
| `+bay ship` buttons are refused for a player who is not aboard | The server goes by who is entitled to the hull, not by who is standing in it |
| The trade window discloses the absent-player rules | Q-45-16 hides whether a given unit is flown by a mind. It does not hide the rules |
| Unity rule cards cut off their text | The rows come out taller than intended, not shorter |
| A full market bulletin pushes `port.trade` over its size cap | At its 512-row limit the frame still fits, with about 9 KB to spare |

## 9. What the review did not check

- **Nothing was run live.** No server, browser, SSH session or Unity editor was started. Timings of
  the web panels come from a test DOM without layout or paint.
- **Unity was mostly read.** Some of its model code was compiled and run outside the editor. No screen
  was.
- **No Rust test was built or run.** Refusals by the server were read from its types and checks.
- **The push path of the pull request coordinator** was read only. No test in the repository turns it
  on.
- **P3s got less attention.** Each was confirmed at its line, but few were reproduced.
- **Security was looked at only as part of each area.** This was not a penetration test.

## 10. Added the same day: the five panel feeds

Five typed feeds merged or opened after the review above: `port.industry` ([#2365](https://github.com/conclavio/rustmush/pull/2365)), `port.finance`
([#2366](https://github.com/conclavio/rustmush/pull/2366)), `port.fleet` ([#2367](https://github.com/conclavio/rustmush/pull/2367)), `port.operations` ([#2368](https://github.com/conclavio/rustmush/pull/2368)) and `port.network` ([#2370](https://github.com/conclavio/rustmush/pull/2370)).
They are what Q-53-2 asks for. They were reviewed the same way, at `42fa47325`, the head of #2370.

- **81 bugs: 3 P1, 40 P2 and 38 P3.** They come from 121 findings. A second reader checked each one
  and refuted none, though many were narrowed.
- **No client reads these feeds yet.** A wrong figure or flag harms nobody today. A leak is
  different: any signed-in player can send the query by hand.
- **#2370 was still open when this was written.** Links to `port_network_feed.rs` work once it
  merges. Its leaks are best mended before that, or in a pull request that lands with it.
- **What was run.** Temporary tests, since removed. Some built one frame from records made by hand.
  One booted a full test world and sent all five queries through its engine, as a new Co-op pilot
  and as a staff character. "Run live" in an entry means that test world: no server process and no
  client was started. They confirmed 11 entries, in whole or in part: B-481, B-482, B-483, B-488,
  B-491, B-495, B-501, B-511, B-523, B-524, B-539. The rest come from reading.
- **What is sound.** The feeds change nothing, a disabled world answers only that it is disabled,
  and most money figures that were compared with the commands agree. B-495, B-506 and B-528 are the
  exceptions. The faults are in who may see a row, in flags that copy only part of a command's test,
  and in lists that are cut without a word.

**The order to fix them.**

| Batch | What | Bugs |
|---|---|---|
| F1 | **Leaks in #2370, before it merges.** One filter on `dispatch_ref()` closes B-483 and most of B-515 | B-482, B-483, B-515, B-517, B-522, B-523, B-524, B-550 |
| F2 | **Leaks already on main** | B-481, B-497, B-503, B-507, B-543, B-545 |
| F3 | **One set of wire rules for all five,** before any client is written against them: ids, clocks, limits, unreadable records, and a test through the live path | B-491, B-498, B-511, B-552, B-553, B-554, B-556, B-557, B-559 |
| F4 | **The rest, feed by feed,** each before its first client reads it. The usual fix is to share the command's own test, as Q-53-1 rules | all others |

**Three need a word from the owner:** whether crew may see a captain's passengers (B-507), whether the strength
of a public hold is public (B-524), and whether everyone may know that a field is open on a site (B-544).

### 10.1 P1

#### B-481. A player who returned a leased rig can follow the next lessee's position, pocket, plan and scan log live

*server; since [#2368](https://github.com/conclavio/rustmush/pull/2368)*

A leases a rig, returns it, then queries `port.operations` with `include_returned_leases: true`.
When B leases the same rig, A's returned row carries B's live site, position, act, pocket, ore, plan
steps and last eight log lines, for as long as B works it. The counter hands out the lowest-numbered
free rig, so A can pass a rig to the next customer for the price of one lease.

The rig's record is keyed by the rig, not the lease, and the feed attaches it to every lease row
without checking the operator, the excursion or the lease status. Design decision D16 says no
surface shows another player's knowledge. The site map and `+tv` both check this.

The default query leaks less, in the other direction. Until B's first act, B sees the last lines
about A's rig, usually its return to A's named ship and what it unloaded. If somebody else hauled
the rig home, nothing rewrites the record. A's last readings and position then stay in it.

Workaround: none for B.

Reproduced in part: a temporary test gave two leases one rig record. The returned lease's row showed
the current lessee's data, and a new lease's row showed the old record. The points at which play
clears the record were checked by reading only.

**Fix.** Send telemetry only on a live lease, and only when the record's operator is the actor or
crew working for them. Send the log, run and plan only for the rig's open excursion. `log_for` in
the site map has that rule for the log. `projection_run` checks the operator but not the excursion,
and both refuse crew, so the run, the plan and crew rigs need the test added. Otherwise send null.

**Where.**
[port_operations_feed.rs:304](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_operations_feed.rs#L304),
[tick.rs:1593](../../crates/tacsim/src/surface/tick.rs#L1593),
[site_map.rs:2909](../../crates/tacsim/src/port/site_map.rs#L2909),
[tv.rs:3183](../../crates/tacsim/src/port/tv.rs#L3183),
[tv.rs:4191](../../crates/tacsim/src/port/tv.rs#L4191)

#### B-482. The sender of an order can read when it arrived, before any acknowledgement has traveled back

*server; since [#2370](https://github.com/conclavio/rustmush/pull/2370)*

Alice sends `+order Bob=...` over a long link and pulls `port.network`. Their row still says
`transmitted`, but `advanced_at` jumps at each relay hop and again when the server records that the
order reached Bob. This happens on every order, with default parameters. The time also gives away
how far off Bob is.

The state word leaks too. When a newer order from Alice arrives, the older one that Bob already held
becomes `superseded` at once. By default that row vanishes from Alice's list. An order that ends
early, for example because Bob is gone, turns `expired` or vanishes the same way.

`+orders` hides nearly all of this on purpose. Its rule is that a sender's view holds "not the
recipient's arrival state, supersession or remote hop progress". The feed changes only Delivered to
`transmitted` and sends the rest as stored. The PR promises that senders see `transmitted` until the
acknowledgement arrives, and its test checks only the state word.

There is no way round on the player's side.

Reproduced with temporary tests. On delivery `advanced_at` went from 0 to 500 while the row still
said `transmitted`, and an older order read `superseded`.

**Fix.** Share one projection with `render_party_envelope`: a sender sees Superseded and early
Expired as `transmitted` until the time limit passes. An order whose acknowledgement has already
arrived must stay `acknowledged`, with that arrival time, when a newer order replaces it. `+orders`
gets this wrong today, so fix it in the shared projection. Otherwise, send `advanced_at` to the
sender only for queued, acknowledged and timed-out rows, and work out `is_terminal` from the shown
state. Add a test that compares the whole row before and after delivery.

**Where.**
[port_network_feed.rs:329](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_network_feed.rs#L329),
[port_network_feed.rs:311](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_network_feed.rs#L311),
[commands.rs:210](../../crates/mush-propagation/src/commands.rs#L210),
[record.rs:859](../../crates/mush-propagation/src/record.rs#L859),
[pass.rs:628](../../crates/mush-propagation/src/pass.rs#L628)

#### B-483. Speaking once on an in-character channel shows the speaker, by name, who can hear it, hidden staff included

*server; since [#2370](https://github.com/conclavio/rustmush/pull/2370)*

A player says one line on an in-character channel and pulls `port.network` while the copies are in
transit. The server makes one envelope per listener, with the speaker as sender. The feed lists each
as an `outgoing` row with `recipient_id` and `recipient_name`, up to 32 rows.

The rows name every member who can hear the channel, and members flagged DARK are not left out.
Members who gagged the channel or who ignore the speaker get no copy, so a missing name tells the
speaker that too. The rows show membership and listening state, not who is connected.

The channel's member list refuses exactly this to players: "In-character channel UI does not report
remote presence or listening state." `+orders` skips these envelopes, and the feed never tests for
them.

Limit: the rows go once the channel takes in each copy. That is a long time across a relay and very
short locally.

There is no way round for the people listed.

Reproduced in part: a temporary test sent one channel copy, and the row named its listener. The
hidden and gagged cases were read only.

**Fix.** Skip every envelope whose `dispatch_ref()` is set, as `+orders` does. If channel traffic is
wanted later, send one row per line that names no recipient.

**Where.**
[port_network_feed.rs:287](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_network_feed.rs#L287),
[port_network_feed.rs:326](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_network_feed.rs#L326),
[commands.rs:657](../../crates/mush-propagation/src/commands.rs#L657),
[commands.rs:819](../../crates/mush-comsys/src/commands.rs#L819),
[transit.rs:278](../../crates/mush-comsys/src/transit.rs#L278)

### 10.2 P2

**Works and yards, `port.industry` (7)**

- **B-484. An organization's officer sees a colleague's order but is told they can neither deliver
  to it nor collect it.** ([#2365](https://github.com/conclavio/rustmush/pull/2365)) Alice books a
  hull at Stickney for their organization. Bob also acts for it and stands in the port. The feed
  lists the order to Bob, but `can_deliver` and `can_collect` are false in every phase.
  `+yard/deliver` and `+yard/collect` accept anyone who acts for the beneficiary, so both would
  work. The feed tests only for the requester. Only `/cancel` and `/buy` are the requester's alone.
  The row names neither the requester nor the organization, and no flag carries a reason. Way round:
  type the command with the order number. Bare `+yard` does not list a colleague's order. Checked by
  reading. **Fix:** Put the `requester or acts_for(beneficiary)` test in one read-only function in
  `works.rs`, and call it from `deliver`, `collect` and the feed. Keep the requester test for
  `can_cancel`. Send the requester's and beneficiary's names, and a short reason beside each false
  flag.
  [port_industry_feed.rs:366](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L366),
  [port_industry_feed.rs:368](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L368),
  [port_industry_feed.rs:236](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L236),
  [works.rs:1701](../../crates/tacsim/src/port/works.rs#L1701),
  [works.rs:1872](../../crates/tacsim/src/port/works.rs#L1872)

- **B-485. The feed says an order can be delivered to or collected when the player has nowhere to
  load from, and the server refuses.** ([#2365](https://github.com/conclavio/rustmush/pull/2365)) A
  player whose ship is away stands at the works with no open locker there. They have one order
  awaiting materials and one finished parts order. The feed sends `can_deliver` and `can_collect`
  true. Both commands refuse, and say where the ship is berthed or that it is under way. A ship
  cleared to sail is refused too. The commands need a docked hold or an open locker, and the feed
  tests neither. Also, for a short time after a parts order finishes, `can_collect` is true while
  the command answers "That order is still settling." No reason is sent with either flag. Checked by
  reading. **Fix:** Run `docked_hold`, which needs only `&World`, for these flags and send its
  refusal as the reason. Skip it for a house order's delivery and for a finished hull, which use no
  hold. Report a finished order as settling while its output is still a bulk lot or an untraced
  part.
  [port_industry_feed.rs:365](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L365),
  [port_industry_feed.rs:367](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L367),
  [works.rs:765](../../crates/tacsim/src/port/works.rs#L765),
  [works.rs:1717](../../crates/tacsim/src/port/works.rs#L1717),
  [works.rs:1895](../../crates/tacsim/src/port/works.rs#L1895)

- **B-486. The feed says a player may order at a works or yard that is up for sale, where every new
  order is refused.** ([#2365](https://github.com/conclavio/rustmush/pull/2365)) An owner lists
  their yard for sale. A customer's frame still says `may_order` true, with free slots and prices
  and no word of the sale. `+yard/order` answers "That facility is up for sale and takes no new
  order until the sale closes or is withdrawn." The flag copies only the first permission test. It
  also stays true for a player with 16 open orders, one who cannot cover the booking fee, staff with
  no credit account, and a quarantined facility. An operator's own order at its mothballed facility
  is refused as well. Quarantine does show in its own field. Checked by reading. **Fix:** Write one
  read-only order gate that `order`, `book` and the feed all call. It takes the sale, mothballed
  house order, 16-order cap and booking fee tests from `book`, the account test from `order`, and
  the quarantine test from `mush_industry::commands::draft`. Send its refusal as a short reason
  beside `may_order`.
  [port_industry_feed.rs:156](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L156),
  [works.rs:1376](../../crates/tacsim/src/port/works.rs#L1376),
  [works.rs:1386](../../crates/tacsim/src/port/works.rs#L1386),
  [works.rs:1372](../../crates/tacsim/src/port/works.rs#L1372),
  [store.rs:1360](../../crates/mush-industry/src/store.rs#L1360)

- **B-487. The open-order count includes colleagues' orders, so an officer can look over the
  16-order limit when they can still order.**
  ([#2365](https://github.com/conclavio/rustmush/pull/2365)) Alice has 3 open orders of their own
  and acts for an organization whose other members have booked 14 for it. The frame sends
  `open_contract_count` 17 beside `max_open_contracts` 16. A client that compares them would stop
  Alice ordering, but `+works/order` would accept the order. The server's limit counts only orders
  the player booked. The feed counts every order the player may see, and staff see every
  organization's orders. A client can count the rows marked `is_requester` instead, but the frame
  holds only the first 64 open orders. Checked by reading. **Fix:** Count only orders whose
  requester is the player for `open_contract_count`, with one helper shared with `book`. If the
  visible total is useful, send it as a separate field.
  [port_industry_feed.rs:603](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L603),
  [port_industry_feed.rs:650](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L650),
  [port_industry_feed.rs:236](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L236),
  [works.rs:1384](../../crates/tacsim/src/port/works.rs#L1384)

- **B-488. The feed offers up to 100 runs of every works recipe, but part recipes are refused past
  3, 6 or 32.** ([#2365](https://github.com/conclavio/rustmush/pull/2365)) At either works a player
  asks for 4 runs of `mount_mg`. The feed says `max_order_qty` 100, but `+works/order` answers "The
  works lays at most 32 parts an order; order fewer." `mount_mg`, `pod_ecm`, `pod_eccm`,
  `sight_thermal` and `sight_visual` make 10 parts a run, so their limit is 3. `plant_light` makes
  5, so its limit is 6. The ten recipes that make one part stop at 32. Bulk recipes such as metals
  and ammunition do allow 100. The feed sends one fixed number for the whole works. The refusal
  costs nothing. Run live: the frame at Ceres said 100 for all 28 works recipes. The refusals were
  read in the code and the recipe file. **Fix:** Add a function beside `parts_laid` that gives a
  recipe's largest order: 100, or 32 divided by its largest part output. Use it in `quote`, `order`
  and the feed.
  [port_industry_feed.rs:164](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L164),
  [port_industry_feed.rs:201](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L201),
  [works.rs:975](../../crates/tacsim/src/port/works.rs#L975),
  [works.rs:1263](../../crates/tacsim/src/port/works.rs#L1263),
  [act.rs:64](../../crates/tacsim/src/port/bay_work/act.rs#L64)

- **B-489. The feed's bay block can only describe a ship, so a rig under repair in a workshop
  never appears.** ([#2365](https://github.com/conclavio/rustmush/pull/2365)) A player berths a
  damaged rig in the Ceres workshop, orders repairs and opens the feed there. The bay block shows
  their docked ship instead, or nothing. The rig's order, time left, bale and berth are nowhere in
  the frame, and the query has no way to name a hull. The block picks the player's ship and then
  drops any hull that is not a ship. Rigs are the main users of workshop berths, so `berthed` stays
  null for a ship docked in the ordinary way. Way round: `+bay <rig>` in the same room shows all of
  it. Checked by reading. **Fix:** Add an optional hull to the query, allowed by the same rule as
  `may_inspect`, and list the rigs in the room or under the player's bay right. Make `may_inspect`
  and `right_of` callable from a read-only query so the command and the feed share them.
  [port_industry_feed.rs:429](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L429),
  [port_industry_feed.rs:435](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L435),
  [port_industry_feed.rs:53](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L53),
  [ship.rs:332](../../crates/tacsim/src/port/ship.rs#L332),
  [command.rs:237](../../crates/tacsim/src/port/bay_work/command.rs#L237)

- **B-490. A finished works order is shown as having received none of its materials.**
  ([#2365](https://github.com/conclavio/rustmush/pull/2365)) A player supplies the whole bill, the
  order finishes, and it waits to be collected. The feed sends rows such as required 40, delivered
  0, shortfall 40 beside "delivered, ready to collect". A client that draws the rows tells the
  player to bring everything again. The feed reads the escrow as it stands now in every phase, but
  finishing the order uses the materials up. `+works` reports a shortage only while the order awaits
  materials. Closed orders show the same zeros. A finished hull still shows its parts as delivered
  until it is collected, but not its materials. The phase and the deliver and collect flags are not
  affected. Checked by reading. **Fix:** Work out `delivered` and `shortfall` only while the work
  order is a draft, as `phase_word` does. For a running or finished order, send the line as fully
  delivered, or null for both. Keep the live reading for a canceled or failed order that is still
  open, and send null on closed orders. The test needs a real read context, because without one
  `delivered` is always 0.
  [port_industry_feed.rs:278](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L278),
  [port_industry_feed.rs:281](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L281),
  [provider.rs:4964](../../crates/mush-industry/src/provider.rs#L4964),
  [pool.rs:1336](../../crates/mush-inventory/src/pool.rs#L1336),
  [works.rs:1167](../../crates/tacsim/src/port/works.rs#L1167)

**Money and the market, `port.finance` (11)**

- **B-491. At Ceres and Stickney the price history and order book stop at 24 goods, so water ice
  is left out and nothing says rows were cut.**
  ([#2366](https://github.com/conclavio/rustmush/pull/2366)) A player at the Ceres market opens a
  finance panel that asks for every good. The shipped port prices 27 goods, and Stickney prices 29.
  Both lists run in code order and stop at 24. The price history always loses the last goods once
  prices have been recorded, and the order book loses them when more than 24 goods are listed. Ceres
  drops water ice, which a house sells there, and two part bids. Stickney drops torpedoes, water ice
  and three part bids. No total or flag says so. Asking for the good by code still works, but the
  client cannot know to ask. The debt, contract and account lists are cut as silently. Run live at
  Ceres: both lists held 24 goods and no water ice. The Stickney count comes from the shipped lane
  pack. **Fix:** Raise both caps above the largest shipped port, or page by good as `port.trade`
  does with `next_after`. Send a total or a truncated flag beside every capped list.
  [port_finance_feed.rs:395](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L395),
  [port_finance_feed.rs:497](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L497),
  [port_finance_feed.rs:58](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L58),
  [port_finance_feed.rs:60](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L60),
  [client_sync.rs:2267](../../crates/tacsim/src/client_sync.rs#L2267)

- **B-492. The best bid and the spread can come from a buyer who has no money.**
  ([#2366](https://github.com/conclavio/rustmush/pull/2366)) House A bids 500 cr for 100 t of
  metals, but its account is empty. House B bids 420 cr and can pay. The panel gives 500 cr as the
  best bid, takes the spread from it, and counts A's 100 t in the running total. A sale to A is
  refused with "That house cannot pay for that right now, so nothing was sold." The feed takes the
  first bid price without looking at its funded quantity. `+market/list` marks the same row "not
  buying". The only sign in the feed is `funded_qty: 0` on that price row, so a careful client can
  skip it. Checked by reading. **Fix:** Take the best bid, the spread and the running total from
  funded quantity only, and send the unfunded quantity as a separate field.
  [port_finance_feed.rs:535](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L535),
  [port_finance_feed.rs:522](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L522),
  [commands.rs:516](../../crates/mush-market/src/commands.rs#L516),
  [trade.rs:2787](../../crates/mush-market/src/trade.rs#L2787)

- **B-493. A buyer who can pay for one unit is shown as able to pay for the whole bid.**
  ([#2366](https://github.com/conclavio/rustmush/pull/2366)) A house has 600 cr free and bids 500 cr
  a tonne for 400 t. The panel says `funded_qty` is 400, but the house can buy 1 t. A pilot who
  hauls 100 t on that figure sells one. The listing summary's `funded` flag means only that the
  buyer can pay for one unit, and the feed then counts the bid's full quantity. Several bids by one
  house also draw on the same account, and each is counted in full. The server's own sale preview,
  `bid_take`, divides the available money by the price. Workaround: `+market/sell <listing>` shows
  what a bid would really take. Checked by reading. **Fix:** Work out the units a buyer can pay for
  as `bid_take` does, from available money or escrow divided by price and capped at the quantity.
  Share one account's money across all of its bids. **Left:** Each bid still counts the whole account,
  which is true for any one sale.
  [port_finance_feed.rs:488](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L488),
  [commands.rs:460](../../crates/mush-market/src/commands.rs#L460),
  [trade.rs:2635](../../crates/mush-market/src/trade.rs#L2635)

- **B-494. The order book mixes private offers and lots sold only whole into the public prices,
  with nothing to tell them apart.** ([#2366](https://github.com/conclavio/rustmush/pull/2366))
  Alice offers a good privately to Bob at 10 cr while the public price is 50 cr. Both of their
  panels show 10 cr as the port's best ask, and the spread is wrong. Staff get every hidden listing
  mixed in. A 40-unit lot sold only whole also sets the best ask, and a client that offers 10 units
  of it is refused. Different grades and the player's own listings share the same price rows. The
  feed adds up every listing the reader may see and drops the exact-lot, private, grade and supply
  fields that `port.trade` sends. `+market/depth` counts public listings only and is the same for
  everyone. Checked by reading. **Fix:** Count only listings that are public, have no `private_to`
  and pass `is_public_seller`, whoever asks. `MarketStore::projection` cannot be reused, because it
  leaves out bids. Keep whole lots out of the price rows, or mark them and their grade.
  [port_finance_feed.rs:464](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L464),
  [port_finance_feed.rs:485](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L485),
  [api.rs:1814](../../crates/mush-market/src/api.rs#L1814),
  [projection.rs:234](../../crates/mush-market/src/projection.rs#L234),
  [trade.rs:383](../../crates/mush-market/src/trade.rs#L383)

- **B-495. Every pilot on a Co-op charter is shown a 0.01 cr debt that never falls due and cannot be
  paid.** ([#2366](https://github.com/conclavio/rustmush/pull/2366)) A new pilot runs
  `+coop/enroll`. Their debt list then holds an active debt of 0.01 cr for as long as the charter
  lasts, while `+debts` says "You owe nothing." A client that puts a pay button on the row gets "You
  owe no debt" back. The amount is a placeholder rent that the charter's lease needs. It is set on a
  manual clock at the largest possible date, so it never falls due. A rig lease adds the same row
  (`port/tv.rs:4412`). The feed lists every debt that is not settled or canceled, and it sends
  nothing to mark this one. `+debts` lists only one-time debts that a player can pay.
  `@obligation/list` does show the placeholder. Run live: a newly enrolled pilot had the row, and
  `+debts` said that they owed nothing. **Fix:** Leave out debts that never fall due. Mark the rest
  as payable or not with the same rule as `+debts` (`owed` in `retrieval.rs`).
  [port_finance_feed.rs:288](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L288),
  [coop.rs:1820](../../crates/tacsim/src/port/coop.rs#L1820),
  [retrieval.rs:1347](../../crates/tacsim/src/surface/retrieval.rs#L1347),
  [buyout.rs:742](../../crates/tacsim/src/port/buyout.rs#L742)

- **B-496. An organization's debts and contracts are shown to its officer as if they were the
  officer's own.** ([#2366](https://github.com/conclavio/rustmush/pull/2366)) A faction officer who
  may spend the faction's money opens the panel. The faction owes 40,000 cr, and the row says only
  `role: debtor`, so it reads as the officer's personal debt. `+debts` lists personal debts only,
  and `+debts/pay` refuses this one. If the officer acts for both sides, money owed to one of them
  is also labeled debtor. The feed treats "this is me" and "I act for this organization" as the same
  answer and does not say which one matched. For a debt, a client can look up the paying account in
  the `accounts` list, which has `is_personal`. Contract rows offer no such clue. Checked by
  reading. **Fix:** Add `is_personal` and the organization's id and name to each debt and contract
  row. Put the player's own rows first, before the cap.
  [port_finance_feed.rs:276](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L276),
  [port_finance_feed.rs:300](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L300),
  [port_finance_feed.rs:339](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L339),
  [retrieval.rs:1481](../../crates/tacsim/src/surface/retrieval.rs#L1481)

- **B-497. The debt list gives each side the other side's account number, which the text commands
  hide.** ([#2366](https://github.com/conclavio/rustmush/pull/2366),
  [#2368](https://github.com/conclavio/rustmush/pull/2368)) A captain owes a fee to another player.
  The panel's data holds both account numbers, including the creditor's, which the captain has no
  right to see. An officer on the creditor's side gets the debtor's personal account number in the
  same way. `@obligation/list` and `@obligation/show` print "an account" instead, and a comment
  there records this same leak being fixed. Only a number leaks: reading the balance or spending
  from the account is still refused. Any signed-in player can send the query today. The mining
  claims in `port.operations` also give everyone the fee contract's number for claims that are not
  theirs. `+registry` does not print it, but that contract is public and `@contract/list` shows it
  to anyone, so this half is untidy, not a leak. Checked by reading. **Fix:** Send an account id
  only when `mush_economy::may_view_account` allows it, and null otherwise. Send `fee_contract_id`
  only on the player's own claims.
  [port_finance_feed.rs:312](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L312),
  [port_finance_feed.rs:313](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L313),
  [commands.rs:5365](../../crates/mush-economy/src/commands.rs#L5365),
  [commands.rs:576](../../crates/mush-economy/src/commands.rs#L576),
  [port_operations_feed.rs:408](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_operations_feed.rs#L408)

- **B-498. Contract and debt deadlines do not say which clock they use, so game dates and real dates
  look the same.** ([#2366](https://github.com/conclavio/rustmush/pull/2366)) A captain has a
  passenger contract, whose deadline is in game time, and an open market purchase, whose deadline is
  in real time. Both arrive as `deadline_at` with a bare number. The frame sends the game time and
  the real time but no rule for choosing, so one of the two countdowns is wrong by the whole gap
  between the calendars. Survey contracts use game time too, and the Co-op buyout uses real time. A
  debt's `grace_deadline_at` has the same gap, although every shipped debt that can enter grace uses
  game time. The server's deadline type always carries its clock, and the feed drops it.
  `@contract/show` and `@obligation/show` print it. Checked by reading. **Fix:** Send the clock
  beside each deadline, for example `{clock: "ic" | "utc" | "cadence" | "manual", at}`.
  `deadline_lapsed` in `client_sync.rs` shows how the server reads each one.
  [port_finance_feed.rs:359](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L359),
  [port_finance_feed.rs:166](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L166),
  [clock.rs:76](../../crates/mush-economy/src/clock.rs#L76),
  [economy.rs:267](../../crates/tacsim/src/port/passenger/economy.rs#L267),
  [trade.rs:1587](../../crates/mush-market/src/trade.rs#L1587)

- **B-499. After a Co-op buyout is filed or finished, the panel still says the pilot must save
  almost the full price again.** ([#2366](https://github.com/conclavio/rustmush/pull/2366)) A pilot
  with 125,000 cr pays a 120,000 cr buyout. While it is pending, and after the hull is theirs, the
  panel gives a buyout gap of 115,000 cr. A pilot whose charter was revoked also gets a gap, for a
  hull they cannot buy. The gap is always the price less the money available now, whatever the
  charter's status. A filed buyout's payment is held and a finished one's is spent, so neither
  counts as available. `+coop/buyout` refuses all three of those states before it looks at money,
  and `+coop/statement` prints no gap. A pilot with no open account is treated as having 0 cr, which
  is rare. A client can hide the gap by reading `status` in the same block. Checked by reading.
  **Fix:** Send the gap only while the enrollment is active and its lease is in force
  (`live_charter`). Send null otherwise, and null when no account can be read.
  [port_finance_feed.rs:239](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L239),
  [port_finance_feed.rs:214](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L214),
  [buyout.rs:355](../../crates/tacsim/src/port/buyout.rs#L355),
  [coop.rs:1364](../../crates/tacsim/src/port/coop.rs#L1364)

- **B-501. A staff character's finance and works panels fill with every organization's accounts,
  debts, contracts and orders.** ([#2366](https://github.com/conclavio/rustmush/pull/2366),
  [#2365](https://github.com/conclavio/rustmush/pull/2365)) A staff member who also plays opens the
  finance panel. Every organization's debt is listed with `role: debtor`, as if they owed it. The
  accounts stop at the 32 lowest ids and the debts at the 48 oldest, so their own can be pushed off.
  The works panel counts every organization's orders against a limit of 16 that applies to their own
  orders only. The feeds decide what is "mine" with `acts_for` and `may_view_account`, which say yes
  to staff for every organization. `+credit`, `+debts` and `+works` are personal. The staff member's
  main account is still sent in `credit`, and contracts are newest first, so new ones of their own
  still show. Run live: in a fresh test world a staff character's frame listed 30 accounts of
  organizations, and another pilot's debt. The works half was read only. **Fix:** Decide "mine" by
  the player, or by a capability they hold in the organization, as `principal_holders` does when it
  leaves staff out. Put the player's own rows first, before any cap. Add a separate staff view if
  one is wanted.
  [api.rs:914](../../crates/mush-economy/src/api.rs#L914),
  [port_finance_feed.rs:230](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L230),
  [port_finance_feed.rs:276](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L276),
  [port_industry_feed.rs:236](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L236),
  [notice.rs:366](../../crates/mush-economy/src/notice.rs#L366)

- **B-502. The debt list does not say who is owed, what for, when payment falls due or whether it
  repeats.** ([#2366](https://github.com/conclavio/rustmush/pull/2366)) A pilot has a daily berth
  charge and a one-time debt due within 28 game days. Both arrive as debtor, active and an amount,
  with two account numbers. Nothing says which one repeats, who is owed or when it is due. The
  server's record holds the creditor, the schedule, the cause and the missed total, and the feed
  drops them all. The one date it sends, `grace_deadline_at`, is never filled for a one-time debt,
  because those have no grace. A missed debt put back to active looks new, although the desk still
  refuses that pilot. `+debts` names the creditor and `@obligation/show` prints the due date, so a
  client must still read the text. Checked by reading. **Fix:** Add the debtor's and creditor's
  names (`principal_name`), a short cause word, the repeat period or null, the next due time with
  its clock, and the missed total. Add a payable flag from the `owed` rule behind `+debts/pay`.
  [port_finance_feed.rs:306](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L306),
  [obligation.rs:436](../../crates/mush-economy/src/obligation.rs#L436),
  [api.rs:3088](../../crates/mush-economy/src/api.rs#L3088),
  [retrieval.rs:1404](../../crates/tacsim/src/surface/retrieval.rs#L1404),
  [commands.rs:5294](../../crates/mush-economy/src/commands.rs#L5294)

**Ships, plans and crew, `port.fleet` (9)**

- **B-503. A ship's private sailing plan, with its price limits and log, is shown to her next
  captain and to her crew.** ([#2367](https://github.com/conclavio/rustmush/pull/2367)) Alice files
  a plan on a Co-op ship: sell metals at no less than 40 cr, then depart daily at 14:00. Alice's
  charter is recalled and Bob charters the same ship. Bob's `port.fleet` row carries Alice's object
  number, unfinished steps, price limits, the hold reason and the last eight log lines.
  `+ship/orders` tells Bob "No sailing plan is filed", because only the author may read a plan. A
  recall holds the plan and never deletes it, so it shows until Bob files a new one. A pilot who
  holds only `unit.deploy` on an organization's ship sees the officer's trade plan the same way. A
  crew member with a bridge station sees the captain's plan when they stand aboard or name the ship
  by `hull_id`. The feed asks only whether the reader may see the cargo. Checked by reading.
  **Fix:** Pass the actor into `build_orders_plan_json` and send the plan only when `doc.author` is
  the actor, as `orders_cmd` does. For anyone else send null, or a flag that another person's plan
  is filed, with the refusal `order_cmd` would give. If staff or officers should read it, make that
  a stated rule.
  [port_fleet_feed.rs:580](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_fleet_feed.rs#L580),
  [port_fleet_feed.rs:230](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_fleet_feed.rs#L230),
  [orders.rs:1113](../../crates/tacsim/src/port/orders.rs#L1113),
  [recall.rs:441](../../crates/tacsim/src/port/recall.rs#L441),
  [ship.rs:1742](../../crates/tacsim/src/port/ship.rs#L1742)

- **B-504. A player held captive sees no ships at all, although `+ship` still shows them theirs.**
  ([#2367](https://github.com/conclavio/rustmush/pull/2367)) Alice charters a ship with a sailing
  plan filed, and is captured in the field. Alice's fleet frame has an empty `hulls` list, as if the
  ship were lost. Asking for the ship by `hull_id` is refused the same way. `+ship` and
  `+ship/orders` still print the ship and the plan, because the command lets those two reads pass
  for a captive on purpose. The feed runs every hull through `may_view_stowage`, which refuses a
  captive before it looks at the charter or title. That rule exists to stop captives reading the
  captor's cargo. `active_hull_id` can still name the captor's ship, which is not in the list.
  Checked by reading. **Fix:** Give the feed its own gate. A captive keeps every hull that `helm_of`
  or `trade_hulls` gives them, and only the path through a bridge station is refused while
  `crew::held` is set. Leave `may_view_stowage` as it is for cargo.
  [port_fleet_feed.rs:500](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_fleet_feed.rs#L500),
  [port_fleet_feed.rs:485](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_fleet_feed.rs#L485),
  [ship.rs:1730](../../crates/tacsim/src/port/ship.rs#L1730),
  [ship.rs:789](../../crates/tacsim/src/port/ship.rs#L789)

- **B-505. The ship marked active can differ from the one that `+ship/order` and `+ship/undock`
  command.** ([#2367](https://github.com/conclavio/rustmush/pull/2367)) Alice charters ship A and
  owns ship B. Both are docked at Ceres and Alice stands aboard B. The feed marks B active, so a
  client draws the order form for B. `+ship`, `+ship/order` and `+ship/undock` take no ship name and
  always mean A, because a charter comes before a title. The order is refused with "You file the A's
  sailing plan aboard her, or in the port where she is docked", and undock with "You undock from
  aboard the A". If Alice stands in a port room instead and B has the lower object number, B is
  still marked active and the order is filed on A. No field names the ship the commands will use.
  Checked by reading. **Fix:** Send `helm_hull_id` and a `commanded` flag on each row, both from
  `helm_of`, and treat `is_active` as a display hint. Better, say on each row whether orders and
  undock apply, with a short reason (Q-53-1).
  [port_fleet_feed.rs:571](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_fleet_feed.rs#L571),
  [ship.rs:1678](../../crates/tacsim/src/port/ship.rs#L1678),
  [coop.rs:661](../../crates/tacsim/src/port/coop.rs#L661),
  [orders.rs:1583](../../crates/tacsim/src/port/orders.rs#L1583),
  [voyage.rs:3906](../../crates/tacsim/src/port/voyage.rs#L3906)

- **B-506. Berth arrears read 0 cr on a ship that has left the port, on an organization's ship,
  and for crew and staff.** ([#2367](https://github.com/conclavio/rustmush/pull/2367)) A captain's
  account runs dry at Ceres and unpaid berth days become a debt. They undock, or dock at Stickney,
  and the feed says `0 cr`, though the debt stands. The feed looks only under the port where the
  ship lies now, and sends a fixed 0 for a ship that is not docked. It also asks only for debts in
  the reader's own name. An organization's ship owes in the organization's name, so its officer
  reads 0 cr. So do crew and staff, whoever owes. `+debts` lists a captain's own berth debts from
  anywhere and can pay them. Organizations that the port exempts owe nothing, so 0 is right for
  them. Checked by reading. **Fix:** Find the debtor as `berths_wanted` does, the active charterer
  or else the title holder. Add up every berth debt of theirs that names this hull, as
  `collect_lien` does, and send a row for each port and a total. Send null when the reader may not
  see the debtor's debts.
  [port_fleet_feed.rs:554](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_fleet_feed.rs#L554),
  [port_fleet_feed.rs:562](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_fleet_feed.rs#L562),
  [berth.rs:238](../../crates/tacsim/src/port/berth.rs#L238),
  [berth.rs:381](../../crates/tacsim/src/port/berth.rs#L381),
  [retrieval.rs:1340](../../crates/tacsim/src/surface/retrieval.rs#L1340)

- **B-507. Crew, and a ship's next captain, can read another captain's passenger bookings and
  fares.** ([#2367](https://github.com/conclavio/rustmush/pull/2367)) Bob holds a bridge station on
  Alice's ship. When Bob stands aboard, or names the ship by `hull_id`, the `passengers` list has
  Alice's bookings with the fare, contract number and deadline. A captain who later charters the
  ship can ask for completed passengers and see what Alice's last travelers paid. `+passage` lists
  only the captain's own bookings, and tells anyone else who asks a traveler "I already have
  arrangements for this journey." The contract itself is visible to its parties only. The feed keeps
  a booking when the reader is its captain or when its ship is in their list. Only the latest
  booking of each traveler is kept, so this is not a full history. Checked by reading. **Fix:** Keep
  only bookings whose captain is the actor. If crew should know who is aboard, send them the name,
  destination and phase of live bookings, with no fare, contract or finished trips. The PR states
  the wider rule on purpose, so it needs a ruling.
  [port_fleet_feed.rs:587](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_fleet_feed.rs#L587),
  [commands.rs:425](../../crates/tacsim/src/port/passenger/commands.rs#L425),
  [commands.rs:353](../../crates/tacsim/src/port/passenger/commands.rs#L353),
  [economy.rs:271](../../crates/tacsim/src/port/passenger/economy.rs#L271)

- **B-508. Crew status can put a player at a port while they are riding a carrier in a running
  field.** ([#2367](https://github.com/conclavio/rustmush/pull/2367)) Alice was set down at Ceres
  last week, so the stored crew record says Ceres. Alice now rides a carrier in a live field.
  `+sortie/condition` says "aboard the carrier" and gives its number. The feed says location `port`,
  `ceres`. The command reads the place through `crew_location`, which puts a running field's own
  list of people aboard ahead of the stored record, unless the player is in custody. The feed reads
  the stored record directly. That record is not cleared when a player recovers, and boarding a
  carrier does not change it. Its place changes only at a later event, such as a check-in, a capture
  or an extraction. Way round: type `+sortie/condition`. Checked by reading. **Fix:** Take the place
  from `crew::crew_location(w, actor)`, and fall back to `rec.location` as `status_line` does.
  [port_fleet_feed.rs:379](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_fleet_feed.rs#L379),
  [crew.rs:520](../../crates/tacsim/src/field/crew.rs#L520),
  [crew.rs:2299](../../crates/tacsim/src/field/crew.rs#L2299)

- **B-509. The feed shows no extraction for captives and released passengers who may ask for one.**
  ([#2367](https://github.com/conclavio/rustmush/pull/2367)) Alice has been held past the captivity
  bound, so `+sortie/extract` is now the way out. The feed sends `extractable_unit_id` as null and
  does not say when the bound falls, so a client would hide or disable the button. A passenger
  released aboard someone else's ship gets the same null. The field copies `extractable()`, which
  covers only stranded and incapacitated characters. The command also accepts a captive past the
  bound and a released passenger, through `may_extract`. In reverse, a stranded pilot whose
  extraction is already coming still gets a unit id, and the command answers that it is on its way.
  The `extraction` block in the same frame does show that one. Way round: type the command. Checked
  by reading. **Fix:** Send `may_extract`, a short reason and the IC time of the captivity bound.
  Work them out in one helper beside `may_extract` in `field/crew.rs` that covers the gate, a
  pending extraction and the place, and have `extract_cmd` call it too.
  [port_fleet_feed.rs:468](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_fleet_feed.rs#L468),
  [crew.rs:299](../../crates/tacsim/src/field/crew.rs#L299),
  [crew.rs:421](../../crates/tacsim/src/field/crew.rs#L421),
  [crew.rs:399](../../crates/tacsim/src/field/crew.rs#L399),
  [crew.rs:1791](../../crates/tacsim/src/field/crew.rs#L1791)

- **B-510. A pilot allowed to fly an organization's ship is labeled crew, and she drops off their
  list when they board another ship.** ([#2367](https://github.com/conclavio/rustmush/pull/2367))
  Bob holds only `unit.deploy` on a House ship, so they may plan and undock her but not trade her
  hold. The feed gives Bob's standing as `crew`. When Bob takes a station on a friend's ship, the
  House ship leaves Bob's list. As a visitor there Bob sees no ships at all. She also drops off at a
  port where a ship they may trade from is docked. `+ship` still prints her from anywhere. The list
  is the active hull plus `trade_hulls`, which leaves out ships whose hold they may not trade. The
  hull from `helm_of` gets in only as the active hull, when Bob is aboard no ship and no ship they
  may trade from is docked where they stand. The standing word is worked out from the same trade
  list. Way round: ask for her by `hull_id`. Checked by reading. **Fix:** Add the hull from
  `helm_of` to the collected list. In `standing_for_hull`, read the `Standing` from `helm_of` before
  falling back to `crew`, which also mends `port.trade`. Send `may_trade_hold` as its own flag.
  [port_fleet_feed.rs:496](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_fleet_feed.rs#L496),
  [ship.rs:1653](../../crates/tacsim/src/port/ship.rs#L1653),
  [coop.rs:729](../../crates/tacsim/src/port/coop.rs#L729),
  [owned.rs:444](../../crates/tacsim/src/port/owned.rs#L444),
  [coop.rs:699](../../crates/tacsim/src/port/coop.rs#L699)

- **B-511. The fleet feed refuses the hull id that it sends out itself.**
  ([#2367](https://github.com/conclavio/rustmush/pull/2367)) A client reads a ship's `hull_id` as
  `"#901"` and asks for that ship with `{"hull_id":"#901"}`. The answer is "Invalid port fleet
  query." with no hint. Every object id in the frame is written as text with a leading `#`, but the
  query accepts only a bare number, and any type mismatch gives the same general refusal. The
  network feed takes and sends its faction and region ids as numbers, so the two feeds disagree. The
  feed's own test passes the number 42 and never sends back an id from a frame. Way round: strip the
  `#` and send a number. Run live: the id from a fresh frame was refused. **Fix:** Accept a number
  or a `#901` string with a small deserializer. `ObjId::from_str` reads the string form but requires
  the `#`, so handle the bare number separately. Test that an id from the frame works as a query.
  [port_fleet_feed.rs:66](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_fleet_feed.rs#L66),
  [port_fleet_feed.rs:565](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_fleet_feed.rs#L565),
  [client_sync.rs:1791](../../crates/tacsim/src/client_sync.rs#L1791),
  [obj.rs:44](../../crates/mush-core/src/obj.rs#L44)

**Rigs, claims, salvage and tickets, `port.operations` (3)**

- **B-512. A pilot who owns their rigs is told they have none.**
  ([#2368](https://github.com/conclavio/rustmush/pull/2368)) A player has a rig they own, built at a
  yard, in the bay of the ship they fly or out on a site. The feed's `rigs` list is empty. `+tv`
  shows the rig with its place, charge, hopper and act. The feed reads only stored lease records. An
  owned rig never has one: the server builds its row on each read, and `+tv` and the rig commands
  add those rows. A rig that somebody else leased into the player's ship is missing too, but the PR
  limits the list to the actor's own leases. Way round: `+tv`. Checked by reading. **Fix:** Add
  `owned::title_views_for(w, actor)` to the stored leases, as `leased_rigs` does. Mark each row
  leased or owned, so that clients do not draw the owned row's zero fee and endless term. Decide
  whether other lessees' rigs on the player's own ship belong in the list.
  [port_operations_feed.rs:343](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_operations_feed.rs#L343),
  [owned.rs:633](../../crates/tacsim/src/port/owned.rs#L633),
  [act.rs:448](../../crates/tacsim/src/surface/act.rs#L448),
  [tv.rs:1578](../../crates/tacsim/src/port/tv.rs#L1578)

- **B-513. A hull the player has under tow in space never appears in their salvage custody.**
  ([#2368](https://github.com/conclavio/rustmush/pull/2368)) A pilot hard-docks to a derelict in
  space, runs `+helm/tow`, and now holds custody of it. `+salvage` lists it. When somebody answers
  for the title, the tow files the claim at once, so the row shows a contract and a running contest
  window. The feed's `salvage.custody` is empty. The feed walks only the site records, but a space
  tow is kept in a separate book that `+salvage` reads as well. The PR says the list holds the hulls
  the actor holds. Way round: `+salvage`. Checked by reading. **Fix:** Build the list from
  `custody_rows`, the source `+salvage` uses, made to work from the feed's read context, then filter
  on the holder. Mark a space row as in space. Do not copy the command's fallback, which files it
  under the Freeport.
  [port_operations_feed.rs:546](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_operations_feed.rs#L546),
  [claim.rs:1898](../../crates/tacsim/src/surface/claim.rs#L1898),
  [commands.rs:7241](../../crates/tacsim/src/space/commands.rs#L7241),
  [commands.rs:7261](../../crates/tacsim/src/space/commands.rs#L7261)

- **B-514. A player whose own hull is claimed as salvage gets no sign of it in the feed, and the
  custodian cannot see when the contest window closes.**
  ([#2368](https://github.com/conclavio/rustmush/pull/2368)) B recovers A's wreck and files a claim.
  The hull becomes B's title unless the claim is defeated in time. `+salvage` shows A the row with
  their role, the contract, the real time left and the number of contests. It also shows it to the
  landholder, evidence holders and anyone told. A's feed has nothing, because it keeps only rows the
  actor holds. B sees "filed" and a contract number, with no window, paused flag or contest count.
  The PR states the holder-only scope, so this is a design gap. IC mail tells the title holder and
  the landholder when the claim is filed, and `+salvage` still lists it. Checked by reading.
  **Fix:** Add the claims the actor stands in, with their roles, by sharing the test in `list_cmd`.
  Give each filed row the window's end from `effective_window`, a paused flag and the contest count,
  and say that the clock is real seconds.
  [port_operations_feed.rs:546](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_operations_feed.rs#L546),
  [port_operations_feed.rs:449](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_operations_feed.rs#L449),
  [claim.rs:2626](../../crates/tacsim/src/surface/claim.rs#L2626),
  [claim.rs:2646](../../crates/tacsim/src/surface/claim.rs#L2646),
  [claim.rs:2689](../../crates/tacsim/src/surface/claim.rs#L2689)

**Relays, orders and factions, `port.network` (10)**

- **B-515. Mail and channel copies are listed among a player's orders with nothing to tell them
  apart, and they can push the real orders off the list.**
  ([#2370](https://github.com/conclavio/rustmush/pull/2370)) A letter on its way to a player can
  show as an incoming `delivered` row. If a client offers to acknowledge it, `+orders/ack` answers
  "No such traffic." The automatic receipt for a letter shows as an `outgoing` row that the
  addressee never sent. The feed sends no `kind`, so a client cannot sort these out. The list also
  stops at 32 rows without saying so. A squad leader with two orders that have arrived but are not
  acknowledged speaks on a full 32-member channel, and the copies push both orders off. `+orders`
  drops mail and channel traffic before its own cap of 32 and then prints how many rows it left out.
  The extra rows last only while the traffic is in transit. Checked by reading. **Fix:** Filter out
  envelopes with a `dispatch_ref()` before the cap, as `+orders` does. Add a `kind` field and a
  count of the rows left out.
  [port_network_feed.rs:346](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_network_feed.rs#L346),
  [port_network_feed.rs:319](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_network_feed.rs#L319),
  [commands.rs:657](../../crates/mush-propagation/src/commands.rs#L657),
  [commands.rs:743](../../crates/mush-propagation/src/commands.rs#L743),
  [transit.rs:151](../../crates/mush-mail/src/transit.rs#L151)

- **B-516. An order drops off the recipient's list once their acknowledgement reaches the sender,
  although they are still under it.** ([#2370](https://github.com/conclavio/rustmush/pull/2370)) Bob
  receives an order and types `+orders/ack`. When the acknowledgement reaches the sender, the order
  becomes Acknowledged. The feed calls that finished for Bob and drops the row by default, so a
  panel shows no order at all. The rules still count an acknowledged order as standing, and
  `+orders` lists it and prints a "Standing order" line. Asking with `include_terminal_envelopes`
  brings the row back, but marked as finished. Orders that a newer one replaced cannot be fetched at
  all, while `+orders` shows them. Checked by reading. **Fix:** For the recipient, keep Acknowledged
  rows as live while the order stands, and add a `standing` flag from `pass::standing_orders`.
  Include Superseded rows when finished rows are asked for.
  [port_network_feed.rs:294](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_network_feed.rs#L294),
  [port_network_feed.rs:300](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_network_feed.rs#L300),
  [pass.rs:666](../../crates/mush-propagation/src/pass.rs#L666),
  [commands.rs:673](../../crates/mush-propagation/src/commands.rs#L673)

- **B-517. The feed names the sender of an order where `+orders` says "an unidentified sender".**
  ([#2370](https://github.com/conclavio/rustmush/pull/2370)) Someone in the same room gives Bob an
  order and then leaves. Bob can no longer address them, because they are in another place and are
  not one of Bob's units. `+orders` now shows the order as "from an unidentified sender". The feed
  gives `issuer_name` and `issuer_id` for the same order. The command passes every sender through
  `attribution`, which gives a name only when `may_address` allows it, and the fallback is
  documented as "Never a name, never a dbref". The feed looks up the name with no check. The test
  runs when the list is read, so an ordinary move by either person is enough. Checked by reading.
  **Fix:** Export the `may_address` and `attribution` rule from `mush-propagation` in a form that
  takes `&World`, and use it here. When it refuses, send null for both the name and the id.
  [port_network_feed.rs:324](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_network_feed.rs#L324),
  [port_network_feed.rs:323](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_network_feed.rs#L323),
  [commands.rs:443](../../crates/mush-propagation/src/commands.rs#L443),
  [commands.rs:399](../../crates/mush-propagation/src/commands.rs#L399),
  [commands.rs:235](../../crates/mush-propagation/src/commands.rs#L235)

- **B-518. The feed shows that an order arrived but not what it says.**
  ([#2370](https://github.com/conclavio/rustmush/pull/2370)) Bob opens a panel built on the feed
  with one delivered order. It can show who sent it, its revision number and its time, but not what
  Bob was told to do. The row has no order text and no contact for a report, and the frame has no
  list of standing orders. `+orders` prints the text to both the sender and the recipient, and
  prints each standing order with its text. The PR says the feed ends scraping of `+order`, but a
  client must still read the printed output for the one thing that matters. Workaround: use
  `+orders`. Checked by reading. **Fix:** Send the order text to the sender always, and to the
  recipient on the rows they may already see. Add the contact id for reports and a standing flag
  from `pass::standing_orders`.
  [port_network_feed.rs:319](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_network_feed.rs#L319),
  [commands.rs:230](../../crates/mush-propagation/src/commands.rs#L230),
  [commands.rs:182](../../crates/mush-propagation/src/commands.rs#L182),
  [commands.rs:700](../../crates/mush-propagation/src/commands.rs#L700)

- **B-519. A faction's officers are not shown their own faction's covert holdings, so a region
  they hold looks unclaimed.** ([#2370](https://github.com/conclavio/rustmush/pull/2370)) A faction
  holds a region covertly. One of its officers runs `+territory` or `+faction <name>` and sees the
  hold. In the feed the same region has an empty `control` list, which a client would draw as
  unclaimed. Both commands keep a record when `visibility_passes` allows it or when the viewer is an
  officer of the holder. The feed uses `visibility_passes` alone, and that returns false for a
  covert record to everyone but staff. The PR's own test asserts the wrong rule: its Alice is level
  2, which is officer level by default, and it expects the covert hold to be missing. Workaround:
  `+territory`. Checked by reading. **Fix:** Add `|| state.is_officer(actor, rec.faction)` to the
  test in `build_control_json`, and correct the unit test so that an officer sees the covert hold
  and an ordinary member does not.
  [port_network_feed.rs:428](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_network_feed.rs#L428),
  [port_network_feed.rs:790](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_network_feed.rs#L790),
  [commands.rs:1642](../../crates/mush-faction/src/commands.rs#L1642),
  [commands.rs:1572](../../crates/mush-faction/src/commands.rs#L1572),
  [data.rs:644](../../crates/mush-faction/src/data.rs#L644)

- **B-520. A relay link reads as usable while the player's service on it is suspended.**
  ([#2370](https://github.com/conclavio/rustmush/pull/2370)) A player whose relay service is
  suspended pulls the feed. This can follow an operator's restriction, missed subscription payments,
  or a permanent sanction for destroying a relay. Every public link still says `can_use: true`, but
  the router keeps their traffic off the suspended links. `can_use` tests only the right of
  carriage, and that is true for everyone on a public link. The router's `allowed_as` also requires
  that service is not suspended. The feed sends no service status, class or reason, so a client
  cannot tell. A throttled player also cannot see their lower class. `+relay` prints the class and
  service status for each link, and `+relay/status` gives the reasons. Checked by reading. **Fix:**
  Set `can_use` to false when `service::status_as` returns Suspended. Send the service status, the
  player's class and a short reason for each link, from the same calls that `board` makes. Add the
  schedule's aging figure, which `+relay` also prints.
  [port_network_feed.rs:185](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_network_feed.rs#L185),
  [access.rs:148](../../crates/mush-propagation/src/access.rs#L148),
  [service.rs:568](../../crates/mush-propagation/src/service.rs#L568),
  [service.rs:689](../../crates/mush-propagation/src/service.rs#L689)

- **B-521. When a player's right to speak for an organization lapses, the feed says they speak
  personally, but every send is refused.**
  ([#2370](https://github.com/conclavio/rustmush/pull/2370)) A player chose `+relay/represent org:4`
  and later loses the `relay.speak` right. The feed sends `representation: null` and `can_use: true`
  on the public links, which reads as ordinary personal service. In fact `+order`, mail and
  in-character channel lines are all refused with "Communication representation is no longer
  authorized; select personal or obtain relay.speak authority." The feed turns that error into "no
  organization" and drops it. `+relay/represent` still names the stored organization, and
  `+relay/status` returns the error. Workaround: `+relay/represent personal`. This applies when
  relay routing is on, as it is in the shipped setup. Checked by reading. **Fix:** Match on the
  result of `access::selected`. On an error, send the stored organization id with `valid: false` and
  the refusal text, and set `can_use` to false on every link.
  [port_network_feed.rs:204](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_network_feed.rs#L204),
  [access.rs:72](../../crates/mush-propagation/src/access.rs#L72),
  [commands.rs:517](../../crates/mush-propagation/src/commands.rs#L517),
  [communication.rs:31](../../crates/mush-core/src/communication.rs#L31)

- **B-522. A player given use of a private relay link, but not the right to know of it, is told
  its name.** ([#2370](https://github.com/conclavio/rustmush/pull/2370)) An operator runs
  `+relay/access independent/#<Bob>=use`, so Bob's traffic may cross the link without Bob being told
  it exists. The feed leaves the link out of `pairs`, but its `private_grants` list shows
  `independent` with the right `use`. The grants loop checks only that the grant names Bob, or an
  organization Bob currently represents, and never asks whether they may discover the link. The help
  says that a private link without discovery rights gives the same reply as an unknown one, and a
  server test holds `+relay/schedule` to that. The PR says such links are completely omitted. A
  grant for a link that is no longer installed is listed as well. Checked by reading. **Fix:** Skip
  a grant when its link is not in the registry or when `access::discoverable` refuses it to the
  player. Both checks are needed, because a leftover discover grant still passes the second.
  [port_network_feed.rs:236](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_network_feed.rs#L236),
  [port_network_feed.rs:245](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_network_feed.rs#L245),
  [access.rs:136](../../crates/mush-propagation/src/access.rs#L136),
  [relay_registry.rs:5876](../../crates/mush-server/tests/split_boundary/relay_registry.rs#L5876)

- **B-523. Any player can see which end of a relay link is unpowered, unstaffed or damaged, and
  which room it stands in.** ([#2370](https://github.com/conclavio/rustmush/pull/2370)) One end of a
  public relay link loses power. `+relay` tells a player only that the link is Degraded, with its
  class, service and schedule. The feed also says which end it is, whether it is enabled, powered,
  staffed, damaged or destroyed, its node id, its operator and the object number of its room. For a
  ship-mounted link opened to public carriage, that room is aboard the ship. Today only the staff
  command `@relay` prints these, and it refuses everyone but simulation staff before it reads the
  name. The feed also sends the registry revision, which goes up when a hidden private link is
  installed, so a watcher can tell that something changed. The PR promises only per-link state. Run
  live: an ordinary pilot's frame held these flags, node ids and room numbers for public links.
  **Fix:** Send players the link state and, if wanted, a label for each end. Send the condition
  flags, node ids, room and registry revision only to staff or to holders of `relay.inspect` on that
  link.
  [port_network_feed.rs:168](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_network_feed.rs#L168),
  [port_network_feed.rs:171](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_network_feed.rs#L171),
  [port_network_feed.rs:261](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_network_feed.rs#L261),
  [relay.rs:388](../../crates/mush-sim/src/relay.rs#L388),
  [service.rs:696](../../crates/mush-propagation/src/service.rs#L696)

- **B-524. Every player's faction rows carry staff-only facts: the organization behind a faction and
  the strength of each hold.** ([#2370](https://github.com/conclavio/rustmush/pull/2370)) Staff bind
  a public faction to a hidden organization with `@faction/org`. Every player's frame then carries
  that organization's number in `org_id`, so they learn that a backer exists and which id it has.
  `+faction` never mentions a backer, and its money lines show nothing at all to a viewer without
  the right, by design. Each public hold also carries its `strength`, which `+territory` and
  `+faction` leave out. Only staff `@faction/show` prints either figure. A relay operator's name is
  sent without a hidden check too, though that matters only if staff mark an operator hidden. The
  same file does check hidden organizations for stances. Run live for `strength`, which an ordinary
  pilot's frame held. The hidden organization was read only. **Fix:** Send `org_id` and `strength`
  only to staff, unless the owner rules that strength is public. For relay operators, use the rule
  in `render_principal` in `mush-economy`: a hidden organization shows only to staff, members and
  grantees.
  [port_network_feed.rs:394](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_network_feed.rs#L394),
  [port_network_feed.rs:448](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_network_feed.rs#L448),
  [port_network_feed.rs:170](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_network_feed.rs#L170),
  [commands.rs:1102](../../crates/mush-faction/src/commands.rs#L1102),
  [commands.rs:1148](../../crates/mush-faction/src/commands.rs#L1148)

### 10.3 P3

**Works and yards, `port.industry` (7)**

- **B-525. The feed marks a fee as risen on orders already running, finished or closed, where a
  rise changes nothing.** ([#2365](https://github.com/conclavio/rustmush/pull/2365)) A player's
  order is running when the facility's owner raises the margin. From then on the order shows
  `fee_risen` true, and so does every finished or closed order there that was booked at a lower fee.
  A client could read this as a warning that the works will cancel the order. It will not: the
  server makes that test only while the order is a draft, before it takes the fee. An order booked
  with no fee also reads as risen once the facility has one. Checked by reading. **Fix:** Send
  `fee_risen` only while the order is open and its work order is a draft, and false or null
  otherwise. In that phase also send the live fee, because a fee that has fallen is charged at the
  lower figure.
  [port_industry_feed.rs:270](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L270),
  [works.rs:2610](../../crates/tacsim/src/port/works.rs#L2610),
  [works.rs:423](../../crates/tacsim/src/port/works.rs#L423)

- **B-526. A canceled or failed order is shown with all its work done, and a collected order keeps
  a running storage countdown.** ([#2365](https://github.com/conclavio/rustmush/pull/2365)) A player
  asks for closed orders. One that was canceled before any work started comes back as "canceled"
  with 48 of 48 work units, so a progress bar reads 100%. While the same order was still open and
  waiting to return its bill, it read 0. The feed reports full progress for every closed order,
  whatever closed it. Separately, a collected order still counts down its free storage until 28 IC
  days after it was finished, although nothing is stored. Both show only when closed orders are
  asked for. Checked by reading. **Fix:** Report full progress only for collected and seized orders.
  For canceled and failed ones, use the work order's schedule if it can be read, or null. Send the
  storage countdown only while the order is open and is not a house order.
  [port_industry_feed.rs:296](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L296),
  [port_industry_feed.rs:342](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L342),
  [port_industry_feed.rs:356](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L356)

- **B-527. The feed offers Cancel while an order is still being drafted, and withholds it while a
  delivery settles, though the server does the opposite.**
  ([#2365](https://github.com/conclavio/rustmush/pull/2365)) Just after booking, the feed says
  "booked" and `can_cancel` true. The command answers "That order is still being drafted; try again
  shortly." While a delivery settles, the feed says `can_cancel` false, but `+works/cancel` never
  checks for that and accepts. An order whose work record cannot be read also shows as "booked" with
  `can_cancel` true, and the command answers "You have no such order here." The first two last only
  a short time, and trying again works. Checked by reading. **Fix:** Give the feed a drafting phase
  and an unknown phase, both with `can_cancel` false. Then share one read-only cancel gate between
  `cancel` and the feed, and decide there whether a settling delivery blocks a cancel.
  [port_industry_feed.rs:353](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L353),
  [port_industry_feed.rs:373](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L373),
  [port_industry_feed.rs:376](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L376),
  [works.rs:2348](../../crates/tacsim/src/port/works.rs#L2348),
  [works.rs:2351](../../crates/tacsim/src/port/works.rs#L2351)

- **B-528. Repair lines for work in a carrier's bay show half the real time, and a labor cost that
  is not charged away from port.** ([#2365](https://github.com/conclavio/rustmush/pull/2365)) A
  small ship is under repair in a carrier's bay. The times on the feed's job lines add up to half
  the order's own start-to-finish time, because a carrier's bay takes twice as long and the feed
  copies the workshop's figure. Away from port the lines also list a labor cost, although the
  order's fee is 0 and `+bay` prints "no fee". The block is called `active_order`, but it keeps the
  last finished or canceled order, with its status. An ordinary docked ship is always in the
  workshop class, so few ships show this today. Rigs would, once B-489 is fixed. Checked by reading.
  **Fix:** Send each line's time through `BayQuote::secs` with the order's class, as `+bay` does.
  Send null money, or a fee-charged flag, when the order has no contract. Rename the block
  `last_order`, or send it only while the order is open.
  [port_industry_feed.rs:480](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L480),
  [port_industry_feed.rs:478](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L478),
  [port_industry_feed.rs:461](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L461),
  [jobs.rs:244](../../crates/tacsim/src/port/bay_work/jobs.rs#L244),
  [command.rs:476](../../crates/tacsim/src/port/bay_work/command.rs#L476)

- **B-529. The feed's damage summary is empty for a ship that has lost armor or has jammed or
  destroyed parts.** ([#2365](https://github.com/conclavio/rustmush/pull/2365)) A ship comes home
  with armor shot off and a jammed mount, but its internal structure is whole. The feed's bay block
  sends `damage_summary` null, which a client would draw as undamaged. `+bay ship` on the same ship
  lists the armor and unjam jobs with prices. The feed borrows the damage line from `+ship`, which
  reads only each section's internals. The frame has no quote and no needs-repair flag to correct
  it. Way round: `+bay`. Checked by reading. **Fix:** Send a needs-repair flag from
  `needs_repair_here`, and the jobs from `quote_here`. Both already take only `&World`. If the
  summary stays as it is, rename it `structure_damage`.
  [port_industry_feed.rs:441](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L441),
  [ship.rs:840](../../crates/tacsim/src/port/ship.rs#L840),
  [mod.rs:894](../../crates/tacsim/src/port/bay_work/mod.rs#L894),
  [mod.rs:919](../../crates/tacsim/src/port/bay_work/mod.rs#L919)

- **B-530. The feed leaves the port id empty at the eleven ports with no works or yard, although
  it names the port.** ([#2365](https://github.com/conclavio/rustmush/pull/2365)) A player stands at
  Aitken Highport on Luna. The frame has the venue and the port's name, but `port_id` is null. A
  client that keys on `port_id` would treat the player as not in a port. The feed takes the id only
  from a works or yard in the port. Of the thirteen ports in the shipped lane file, only Ceres and
  Stickney have them. `venue` still identifies the port. Checked by reading the code and the lane
  file. **Fix:** Take `port_id` from the port whose rooms hold the player, the same lookup that
  gives `venue`. Then send `shop_bale` only where the port has a workshop, because
  `TacsimStore::shop_bale` returns an empty bale for any port id.
  [port_industry_feed.rs:582](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L582),
  [port_industry_feed.rs:644](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L644),
  [market.rs:534](../../crates/tacsim/src/port/market.rs#L534),
  [store.rs:886](../../crates/tacsim/src/store.rs#L886)

- **B-531. The feed prices one run only, so a client that multiplies it shows a wrong fee and
  wrong days for a batch.** ([#2365](https://github.com/conclavio/rustmush/pull/2365)) One run of
  metals is sent as 1 IC day and 89 cr. For 10 runs a client that multiplies gets 10 IC days and 890
  cr, but `+works/quote metals 10` says 1 IC day and 882 cr. The server multiplies the work first
  and then rounds up. The feed rounds for one run and does not send the facility's margin, so the
  batch fee cannot be worked out exactly. It also sends `daily_cost`, the operator's running cost,
  which the PR calls a daily fee rate. No customer pays it. Way round: `+works/quote`. The fees were
  recomputed from the shipped terms; the rest was read. **Fix:** Take an optional recipe and
  quantity in the query and answer with the figures `quote` works out, through one shared function.
  Label `daily_cost` as the operator's running cost, or drop it.
  [port_industry_feed.rs:169](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L169),
  [port_industry_feed.rs:200](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L200),
  [port_industry_feed.rs:224](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L224),
  [works.rs:1231](../../crates/tacsim/src/port/works.rs#L1231),
  [cost.rs:142](../../crates/mush-industry/src/cost.rs#L142)

**Money and the market, `port.finance` (7)**

- **B-500. The latest price in the history can be weeks old, and nothing says that nobody posts it
  now.** ([#2366](https://github.com/conclavio/rustmush/pull/2366)) A house stopped bidding for a
  good three game weeks ago, but its selling price is still recorded each week. The panel's
  `latest_bid_minor` gives the old bid, and `bid_delta_minor` ends at the same old point.
  `+market/history` prints "bid none" for those weeks. The server looks back to the last week that
  has a bid and returns that week's number, and the feed throws the number away. It also sends
  neither the current week number nor the length of a week, so a client cannot date any row. The
  weekly rows are in the same block, so a careful client can see that the newest one has no bid.
  Checked by reading. **Fix:** Send null when the newest row has no price on that side, or send the
  week of each latest price. Also send the current period and its length from `period_of` and
  `PERIOD_IC_SECS`.
  [port_finance_feed.rs:420](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L420),
  [port_finance_feed.rs:365](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L365),
  [history.rs:135](../../crates/mush-market/src/history.rs#L135),
  [price.rs:793](../../crates/tacsim/src/port/price.rs#L793)

- **B-532. The Co-op status says active for a charter that is disputed or no longer in force.**
  ([#2366](https://github.com/conclavio/rustmush/pull/2366)) A pilot's lease is disputed, or it has
  ended and the enrollment record has not caught up. The panel says `active`, while
  `+coop/statement` says "Charter: not in force." and `+coop/buyout` refuses. The feed copies the
  status in the enrollment record, but the rule is that the lease decides. An enrollment that cannot
  be read, and an alt of an account that is already enrolled, both get `coop: null`, the same as a
  pilot who never joined. `+coop` tells all three apart. A client can match `lease_contract_id` to
  the contract list, which does show a disputed lease. Checked by reading. **Fix:** Add `in_force`,
  true when `live_charter` returns a contract that matches the enrollment's lease, as
  `statement_lines` does. Send a separate state for books that cannot be read.
  [port_finance_feed.rs:244](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L244),
  [port_finance_feed.rs:584](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L584),
  [coop.rs:1363](../../crates/tacsim/src/port/coop.rs#L1363),
  [buyout.rs:363](../../crates/tacsim/src/port/buyout.rs#L363)

- **B-533. A contract set to staff visibility disappears from the panels of the people who signed
  it.** ([#2366](https://github.com/conclavio/rustmush/pull/2366)) An issuer sets a draft contract
  to staff visibility and offers it. Two players accept, and their money is held. Neither of them
  sees the contract in the panel, but `@contract/list` still lists it for both of them and
  `@contract/show` gives them the full terms. The feed drops staff-only contracts for every reader
  who is not staff before it checks who the parties are. The rule that owns this,
  `may_view_contract`, lets any party see their own contract. The pull request describes the
  exclusion as intended, so it is a deliberate choice that conflicts with that rule. It should be
  rare. Checked by reading. **Fix:** Drop the extra staff test and keep the party test. A party
  always passes `may_view_contract`, so nothing new is shown to anyone else.
  [port_finance_feed.rs:333](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L333),
  [contract_live.rs:151](../../crates/mush-economy/src/contract_live.rs#L151),
  [contract_live.rs:5048](../../crates/mush-economy/src/contract_live.rs#L5048),
  [contract_live.rs:1689](../../crates/mush-economy/src/contract_live.rs#L1689)

- **B-534. Asking for a good by the name that the text commands use returns an empty market
  instead of an error.** ([#2366](https://github.com/conclavio/rustmush/pull/2366)) A client asks
  for `tacsim:metals`, the form that `+market/history` and `+market/depth` require. The query
  succeeds with no price history and no order book, which reads as a good that nobody trades. A
  misspelled code does the same. The feed compares the word with the bare code only, and its check
  covers length and control characters, not whether the good exists. The lists are also empty when
  the player is not at a market, although `venue` is null then. A client that reuses the bare codes
  from the feed's own rows is not affected. Checked by reading. **Fix:** Accept the `ruleset:code`
  form as well, and refuse a good that the catalog does not know.
  [port_finance_feed.rs:93](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L93),
  [port_finance_feed.rs:391](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L391),
  [port_finance_feed.rs:469](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L469),
  [history.rs:288](../../crates/mush-market/src/history.rs#L288)

- **B-535. Aboard ship the finance panel has no prices for any port, although the text commands
  answer for a named market from anywhere.**
  ([#2366](https://github.com/conclavio/rustmush/pull/2366)) A captain under way to Stickney opens
  the finance panel to compare prices, and both market lists are empty. Sitting aboard a docked ship
  gives the same result. `+market/history` and `+market/depth` both take `market=<venue>` and answer
  from the same seat. The feed takes the market only from the room the player stands in, and it
  refuses an unknown field, so a client cannot name one. The pull request says that the lists are
  for the player's own venue, so the scope is deliberate. The frame does send `venue: null`, so a
  client can tell why the lists are empty. Checked by reading. **Fix:** Keep the feed to the
  player's own venue. Q-53-10 rules that the daily bulletin is the only remote view of another
  port's prices, and `port.trade` already sends it as `market_bulletins`. Point the client there.
  Ask the owner before adding a `venue` parameter for the weekly history.
  [port_finance_feed.rs:68](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L68),
  [port_finance_feed.rs:381](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L381),
  [client_sync.rs:2050](../../crates/tacsim/src/client_sync.rs#L2050),
  [history.rs:285](../../crates/mush-market/src/history.rs#L285),
  [commands.rs:590](../../crates/mush-market/src/commands.rs#L590)

- **B-536. The contract list does not say whether the player has accepted, who the other side is
  or how much money is involved.** ([#2366](https://github.com/conclavio/rustmush/pull/2366)) Two
  offered contracts each show 1 of 2 acceptances. One waits for the player, and the other waits for
  the other side. The rows look the same, and neither names a party or an amount, so a client cannot
  tell which one needs an Accept button. `@contract/show` prints the parties, who has accepted and
  what each one pays. The count can also be out of date on a draft. Amending a contract keeps the
  author's acceptance, and a later edit changes the terms. The text page then stops counting that
  acceptance, but the feed still does until the contract is offered again. Checked by reading.
  **Fix:** Add the party names, `accepted_by_you`, and what the player pays and receives. Count only
  acceptances whose `consent_hash` matches the current terms, as `@contract/show` does.
  [port_finance_feed.rs:354](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L354),
  [contract_live.rs:5129](../../crates/mush-economy/src/contract_live.rs#L5129),
  [contract_live.rs:5159](../../crates/mush-economy/src/contract_live.rs#L5159),
  [contract_live.rs:4252](../../crates/mush-economy/src/contract_live.rs#L4252)

- **B-537. After an outage or a clock freeze, some contract deadlines in the panel are earlier than
  the real ones.** ([#2366](https://github.com/conclavio/rustmush/pull/2366)) Two players have an
  open contract with a real-time deadline when the game is frozen for six hours. On resume the
  server adds the six hours and tells the parties the new closing time. The panel still sends the
  original time, so a client says that the contract has expired while it is still open. The server
  keeps the extra time in a separate field and leaves the signed terms alone, and the feed reads the
  signed terms. `@contract/show` prints the extended time. Only real-time contracts that were open
  at the freeze are affected, such as player contracts and salvage claims. Ordinary market purchases
  get the extra time too. Managed contracts, such as mind purchases, do not. Checked by reading.
  **Fix:** Send `effective_deadline()` in place of `consent.deadline`, with its clock beside it.
  [port_finance_feed.rs:359](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L359),
  [contract.rs:1396](../../crates/mush-economy/src/contract.rs#L1396),
  [contract_live.rs:6915](../../crates/mush-economy/src/contract_live.rs#L6915),
  [contract_live.rs:5222](../../crates/mush-economy/src/contract_live.rs#L5222)

**Ships, plans and crew, `port.fleet` (6)**

- **B-538. A passenger whose fare is not yet reserved, or not yet paid, looks the same as one who
  is ready or paid.** ([#2367](https://github.com/conclavio/rustmush/pull/2367)) Alice accepts a
  traveler. Until the traveler's side accepts and the fare is held, the feed says `booked`, just as
  it does afterward. A client that offers Board then gets "The passage must be booked and its fare
  reserved before boarding." After arrival, `delivered` does not say whether the fare was paid.
  `+passage` tells all four states apart with `economy::active` and `economy::settled`, and the feed
  drops both facts. The wait is normally short, and a later try succeeds with nothing lost. Checked
  by reading. **Fix:** Add `fare_reserved` from `economy::active` and `paid` from
  `economy::settled`. Add whether the captain may board or cancel now, with a reason, taken from the
  checks in `movement::board` and `movement::cancel`.
  [port_fleet_feed.rs:367](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_fleet_feed.rs#L367),
  [commands.rs:355](../../crates/tacsim/src/port/passenger/commands.rs#L355),
  [commands.rs:358](../../crates/tacsim/src/port/passenger/commands.rs#L358),
  [movement.rs:224](../../crates/tacsim/src/port/passenger/movement.rs#L224)

- **B-539. Every ship in the list says "Aboard the ..." even when the player is ashore.**
  ([#2367](https://github.com/conclavio/rustmush/pull/2367)) Alice stands in a bar at Ceres and owns
  two ships docked at Stickney. Both rows carry a `status_line` such as "Aboard the Kestrel
  (FPC-D-0007), docked at Stickney Yards." Alice is aboard neither. The text is the line that a room
  inside the ship shows on `look`, and every form of it starts with "Aboard the". `+ship` uses a
  different line, which starts with the ship's name and class. The row has no field that says
  whether the player is aboard. Only the wording is wrong. Run live: a pilot standing in the port
  gallery got this line. **Fix:** Use `ship_line`, the line `+ship` prints, which is private to
  `port/ship.rs` today. Add an `aboard` flag from `voyage::aboard`.
  [port_fleet_feed.rs:577](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_fleet_feed.rs#L577),
  [ship.rs:107](../../crates/tacsim/src/port/ship.rs#L107),
  [ship.rs:660](../../crates/tacsim/src/port/ship.rs#L660),
  [ship.rs:698](../../crates/tacsim/src/port/ship.rs#L698)

- **B-540. A ship in free flight is still shown on passage to her old destination, with a leg and an
  arrival time.** ([#2367](https://github.com/conclavio/rustmush/pull/2367)) Alice uses
  `+helm/decouple` partway through a passage to Stickney. The feed still sends `voyage.passage` with
  status `under_way`, Stickney as the destination, the leg and an ETA. The `status_line` says the
  same. The ship has left the lane, and her journey is only paused, so the ETA keeps moving back.
  Decoupling marks the journey `Promoted`, and `is_under_way` counts that state as moving, so
  `passage_of` reads it as a normal passage. No field says free flight. `docked` false is also all
  the feed says for a ship with no known position, because `UnderWay` and `Elsewhere` share one
  branch. Checked by reading. **Fix:** Send one `berth` word for each hull: docked, settled, under
  way, free flight or elsewhere. Read the free-flight book first, then `berth_of`. While she is in
  free flight, send `voyage.passage` as null or mark it paused.
  [port_fleet_feed.rs:169](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_fleet_feed.rs#L169),
  [port_fleet_feed.rs:562](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_fleet_feed.rs#L562),
  [ship.rs:422](../../crates/tacsim/src/port/ship.rs#L422),
  [voyage.rs:747](../../crates/tacsim/src/port/voyage.rs#L747),
  [journey.rs:142](../../crates/mush-sim/src/journey.rs#L142)

- **B-541. The sailing plan leaves out when the next departure is due and the port where each
  order runs.** ([#2367](https://github.com/conclavio/rustmush/pull/2367)) A ship is under way and
  her next order is `depart stickney at=daily 14:00`. `+ship/orders` prints the order, its
  destination and the due time after "Next due". The feed sends `departs_at_utc` null, the same as
  for a plan with no departure. That field comes from the status line's helper, which answers only
  for a docked ship with a running plan and a time still ahead. `+ship/orders` also names the port
  for orders that will run elsewhere, and the feed gives none. A client must walk the plan itself,
  which B-133 shows clients getting wrong. Each step's raw rule is sent. Checked by reading.
  **Fix:** Add the due time from `depart_due` to the next step, and the port for each step from
  `ports_of_orders`. Send the "Next due" answer as fields, with its state, from the logic in
  `next_due`.
  [port_fleet_feed.rs:314](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_fleet_feed.rs#L314),
  [orders.rs:1067](../../crates/tacsim/src/port/orders.rs#L1067),
  [orders.rs:1046](../../crates/tacsim/src/port/orders.rs#L1046),
  [orders.rs:995](../../crates/tacsim/src/port/orders.rs#L995),
  [orders.rs:1191](../../crates/tacsim/src/port/orders.rs#L1191)

- **B-542. Asking for one ship gives an empty list with no reason when refused, and still lists
  passengers of other ships.** ([#2367](https://github.com/conclavio/rustmush/pull/2367)) A client
  asks for ship 42 just after the charter ended. It gets `enabled` true and an empty `hulls` list,
  which looks the same as having no ships. If the captain has a booking on another ship, that
  booking is still in `passengers`, because the filter ignores `hull_id` for the captain's own
  bookings. Without `hull_id`, the list stops at 16 ships and leaves out the highest-numbered ones.
  The passenger list stops at 32. Neither gives a count or a flag, although the sailing plan does
  send its total. A ship whose record cannot be found is skipped in silence. Checked by reading.
  **Fix:** Send the requested hull's id with a short refusal reason. Add a total and a truncated
  flag for ships and passengers. When `hull_id` is given, limit passengers to that ship.
  [port_fleet_feed.rs:485](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_fleet_feed.rs#L485),
  [port_fleet_feed.rs:497](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_fleet_feed.rs#L497),
  [port_fleet_feed.rs:548](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_fleet_feed.rs#L548),
  [port_fleet_feed.rs:587](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_fleet_feed.rs#L587),
  [port_fleet_feed.rs:592](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_fleet_feed.rs#L592)

- **B-543. A docked ship is still shown as having departed for the port where she already lies.**
  ([#2367](https://github.com/conclavio/rustmush/pull/2367)) A ship flies from Ceres to Stickney and
  docks. The feed keeps sending `voyage.departed` with the route, fuel, crew days and pilot. It
  stays until a later clearance lapses or is stood down, or she launches again. A client that draws
  the block shows a trip in progress. A new captain of the ship also sees the last pilot's object
  number and trip. The record means "the passage the hull last left under", and arrival does not
  clear it. The server's own reader, `org_flyer`, ignores it while the ship is docked, and the feed
  has no such test. Way round: `voyage.passage` is null once she docks. Checked by reading. **Fix:**
  Send `departed` only while the ship is not docked, as `org_flyer` does. Otherwise send null, or
  rename it `last_passage` and send the pilot's id only to that pilot.
  [port_fleet_feed.rs:207](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_fleet_feed.rs#L207),
  [voyage.rs:138](../../crates/tacsim/src/port/voyage.rs#L138),
  [owned.rs:484](../../crates/tacsim/src/port/owned.rs#L484),
  [voyage.rs:4028](../../crates/tacsim/src/port/voyage.rs#L4028)

**Rigs, claims, salvage and tickets, `port.operations` (6)**

- **B-544. The feed tells every player which mining sites have a fight open now, and since when,
  wherever they are.** ([#2368](https://github.com/conclavio/rustmush/pull/2368)) A player docked at
  Ceres, with no ship, rig or claim on any site, queries the feed. `salvage.promoted_sites` lists
  every site with an open field, the field's number and the IC second it opened. By polling it they
  learn of each new fight. Doc 32 (Q-CF-7) calls an open field a fact that everyone on the site
  observes, and the opening line goes only to people there and to players with a stake in the field.
  The fact is not secret today: `+salvage/ask <site>/<block>` tells anyone, anywhere, that a field
  is open on the site they name. The feed adds the opening time, the number and all sites at once.
  The PR lists `promoted_sites` on purpose. Checked by reading. **Fix:** Ask the owner whether an
  open field is public. If it is not, send the row only to a player with a hull or rig on the site
  or a place in the field, and put the same check in `block_named` and in `named`, which gives the
  same line for a hull in custody.
  [port_operations_feed.rs:554](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_operations_feed.rs#L554),
  [claim.rs:3175](../../crates/tacsim/src/surface/claim.rs#L3175),
  [claim.rs:3292](../../crates/tacsim/src/surface/claim.rs#L3292),
  [mod.rs:372](../../crates/tacsim/src/field/mod.rs#L372)

- **B-545. In a fight, the feed follows the leader named at admission, and shows a captive the unit
  list of their captor's party.** ([#2368](https://github.com/conclavio/rustmush/pull/2368)) An
  operation's leader is replaced during a field. The new leader, if neither a pilot nor aboard a
  carrier, gets an empty `active_fields`, while `+field` shows them the field. The replaced leader
  keeps the party's unit list. `+field` reads the operation's current roster; the feed reads the
  leader stored at admission. The feed also accepts anyone aboard a carrier when it was admitted. A
  captive held there gets the party letter and the name, id and arrival flag of each unit in it.
  `+field` never accepts "aboard", and prints only the field's number, the site, the party letter
  and the party count. The PR lists the aboard case on purpose, but says nothing of captives. Both
  cases are rare. Checked by reading. **Fix:** Find the party as `+field` does, with
  `parties::led_now`, made to work from the feed's read context, and then the pilot. Keep the aboard
  case for crew, but refuse anyone `crew::held` names.
  [port_operations_feed.rs:621](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_operations_feed.rs#L621),
  [port_operations_feed.rs:628](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_operations_feed.rs#L628),
  [commands.rs:225](../../crates/tacsim/src/field/commands.rs#L225),
  [parties.rs:443](../../crates/tacsim/src/field/parties.rs#L443),
  [crew.rs:379](../../crates/tacsim/src/field/crew.rs#L379)

- **B-546. Asking the feed for a site by its name or location id returns empty claims and salvage
  instead of an error.** ([#2368](https://github.com/conclavio/rustmush/pull/2368)) A client sends
  `{"site": "Occator Rim"}` or `{"site": "occator_rim"}`. The reply is a normal frame with no
  claims, custody or known salvage. It reads as if no block there were claimed, although content
  gives that site 4 held blocks and 12 papers. Only the port id, `occator_port`, works, and a typo
  gives the same false empty. `+registry` accepts the name, the location id or the port id, and
  refuses anything else. The feed's own test passes `occator_rim` and checks only that the call
  succeeds. The rows carry the port id, so a client that reuses an id from the feed is safe. Checked
  by reading. **Fix:** Resolve the parameter with `chart::site_named`, and return an error when it
  finds nothing. Make the test call `query_with_context` and check for a row.
  [port_operations_feed.rs:479](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_operations_feed.rs#L479),
  [port_operations_feed.rs:831](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_operations_feed.rs#L831),
  [chart.rs:1094](../../crates/tacsim/src/surface/chart.rs#L1094),
  [claims.rs:2347](../../crates/tacsim/src/port/claims.rs#L2347),
  [ceres_phobos.json:3327](../../crates/tacsim/content/lane/ceres_phobos.json#L3327)

- **B-547. A rig whose lease staff have ended is still drawn as an active lease with days left.**
  ([#2368](https://github.com/conclavio/rustmush/pull/2368)) Staff end the economy lease on a
  player's rig while the rig's own record still says active. The feed reports status active, not
  past term, with time remaining. `+tv` says the lease has ended and to hand the rig back, and a
  launch is refused. `+tv` checks the economy lease before the record's status; the feed reads only
  the record. Separately, a rig several terms past its end shows one term's fee and no sum owed,
  while `+tv` prints the full amount. The fee itself is right. The wrong status is rare, since it
  needs a staff act. Way round: `+tv`. Checked by reading. **Fix:** Add a lease-live flag from
  `tv::rig_lease_live`. For a rig past its term, add the terms due and the amount owed from
  `owed_of`.
  [port_operations_feed.rs:298](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_operations_feed.rs#L298),
  [port_operations_feed.rs:317](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_operations_feed.rs#L317),
  [tv.rs:3014](../../crates/tacsim/src/port/tv.rs#L3014),
  [tv.rs:1629](../../crates/tacsim/src/port/tv.rs#L1629),
  [tv.rs:3355](../../crates/tacsim/src/port/tv.rs#L3355)

- **B-548. Clients must still read printed text for rig charge and hopper, tonnes worked, a
  claim's contest window and the license price.**
  ([#2368](https://github.com/conclavio/rustmush/pull/2368)) A claim holder near the end of a term
  sees the end date, but not whether they have worked the tonnes a renewal needs. A rival cannot see
  whether a block can still be contested. A rig row has no charge, hopper load, posture or queued
  unload. A player without a license sees no fee, no term and no reason they may be barred from
  buying one. `+registry`, `+tv` and `+license` print these figures, and `+license/buy` gives the
  refusal. The PR says the feed ends the scraping of those commands, and for these it does not. The
  values it does send are not wrong. Checked by reading. **Fix:** Add worked, floor, first reading
  and contest end to claims, reusing `worked_and_floor`. Add charge, hopper load and capacity,
  posture and queued unload to rigs. Add fee, term and may-buy with a reason to the license.
  Otherwise correct the PR's claim and list what is missing.
  [port_operations_feed.rs:394](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_operations_feed.rs#L394),
  [port_operations_feed.rs:284](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_operations_feed.rs#L284),
  [port_operations_feed.rs:215](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_operations_feed.rs#L215),
  [claims.rs:180](../../crates/tacsim/src/port/claims.rs#L180),
  [licence.rs:794](../../crates/tacsim/src/port/licence.rs#L794)

- **B-549. A mining claim that has lapsed is still listed under its old holder, and still counts
  as their own.** ([#2368](https://github.com/conclavio/rustmush/pull/2368)) A prospector releases a
  block, or their claim ends unpaid. The feed goes on sending the block with them as holder and
  `is_own` true, and `own_claims_only` returns it too. `+registry` treats the block as unclaimed,
  and `+claim/list` leaves it out. A client that draws the holder shows a free block as taken, and
  its count against the claim limit is too high. The row does say `live: false` and gives the lapse
  time, so a careful client can work it out. It lasts until somebody stakes the block again. Blocks
  with no claim or paper are left out, so open ground and commons look the same. Checked by reading.
  **Fix:** Send a null claim when `lapsed_ic` is set, as `+registry` does, and leave such blocks out
  of `own_claims_only`. Give every block a state: open, commons, held or claimed.
  [port_operations_feed.rs:386](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_operations_feed.rs#L386),
  [port_operations_feed.rs:600](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_operations_feed.rs#L600),
  [claims.rs:2383](../../crates/tacsim/src/port/claims.rs#L2383),
  [claims.rs:2300](../../crates/tacsim/src/port/claims.rs#L2300),
  [claims.rs:2801](../../crates/tacsim/src/port/claims.rs#L2801)

**Relays, orders and factions, `port.network` (2)**

- **B-550. A suspended member of a hidden organization still sees its current stances in the
  feed.** ([#2370](https://github.com/conclavio/rustmush/pull/2370)) A hidden organization suspends
  a member and then declares a stance toward a public faction. `+faction <name>` leaves that row out
  for the suspended person. The feed lists it with the organization's name, the stance and the date.
  The feed accepts any membership record, and suspension keeps the record. The command's
  `side_listed` requires an active membership, and a faction test checks that a suspended member
  gets the same reply as for an unknown name. So the feed brings back a fault that was already
  fixed. The harm is small, because the person already knew the organization and its name. Checked
  by reading. **Fix:** Make `side_listed` in `mush-faction` public and call it here, instead of
  keeping a second copy of the rule.
  [port_network_feed.rs:490](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_network_feed.rs#L490),
  [stance_commands.rs:69](../../crates/mush-faction/src/stance_commands.rs#L69),
  [faction.rs:1099](../../crates/mush-faction/tests/faction.rs#L1099)

- **B-551. Staff who hold only the faction power get the player view, and no staff view marks
  which factions are hidden.** ([#2370](https://github.com/conclavio/rustmush/pull/2370)) A staff
  member has the `FACTION_ADMIN` power but is below Royalty. `+factions` and `+territory` show them
  hidden factions and covert holds. The feed shows them neither, because it tests only for the
  Royalty role, while the commands' `is_admin` accepts the power or the role. A Royalty viewer does
  get hidden factions in the feed, but with nothing to mark them, so they may name one in public by
  mistake. `+factions` adds "[HIDDEN]" for staff. The first fault shows too little and not too much,
  and both touch staff only. Checked by reading. **Fix:** Make the faction crate's `is_admin` public
  and use it for `is_staff` here. Send a `hidden` field on faction rows to staff.
  [port_network_feed.rs:537](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_network_feed.rs#L537),
  [port_network_feed.rs:389](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_network_feed.rs#L389),
  [commands.rs:46](../../crates/mush-faction/src/commands.rs#L46),
  [commands.rs:1435](../../crates/mush-faction/src/commands.rs#L1435)

**All five feeds (10)**

- **B-552. When the server cannot read a stored record, the feeds say nothing is there: 0 delivered,
  every slot free, no passengers, no claims.**
  ([#2365](https://github.com/conclavio/rustmush/pull/2365),
  [#2367](https://github.com/conclavio/rustmush/pull/2367),
  [#2368](https://github.com/conclavio/rustmush/pull/2368)) A captain has delivered goods to a works
  order, and the escrow record then fails to read. `port.industry` says 0 delivered, shows the whole
  bill short and can offer Deliver again. The rule in `read_pool_in` is that a failed read is never
  0, but the feed turns it into 0. A failed slot read becomes every slot free. `+works` has both
  faults too. `port.fleet` sends no passengers when the manifest does not read, though undocking is
  then refused. `port.operations` leaves out unreadable claims and rig leases, where `+registry` and
  `+tv` say that they cannot be read. It leaves out unreadable site records too, as the text
  commands do. A missing record is rightly empty or free. This needs a damaged record. Checked by
  reading. **Fix:** Keep the error. Send null for delivered, shortfall and free slots, and turn the
  `can_*` flags off with a reason. Mark passengers, claims, sites and rigs `record_unreadable`, as
  the feeds already do for voyages and rig telemetry; `tv_lease_unreadable_for` answers it for rigs,
  and `passenger::store::list` has the checks for the manifest.
  [port_industry_feed.rs:279](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L279),
  [works.rs:636](../../crates/tacsim/src/port/works.rs#L636),
  [port_fleet_feed.rs:331](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_fleet_feed.rs#L331),
  [port_operations_feed.rs:590](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_operations_feed.rs#L590),
  [port_operations_feed.rs:344](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_operations_feed.rs#L344)

- **B-553. Long lists in all five feeds are cut at a limit without saying so, and the rows dropped
  can be the ones that matter most.** ([#2365](https://github.com/conclavio/rustmush/pull/2365),
  [#2366](https://github.com/conclavio/rustmush/pull/2366),
  [#2367](https://github.com/conclavio/rustmush/pull/2367),
  [#2368](https://github.com/conclavio/rustmush/pull/2368),
  [#2370](https://github.com/conclavio/rustmush/pull/2370)) A staff member has 40 open tickets
  assigned. `port.operations` sends the 32 touched last and does not say that the eight longest
  untouched are missing. Most capped lists in the five feeds are cut like this, with no total or
  flag. `port.industry` does count open orders, but keeps the oldest 64, so a person's own newest
  can go. `port.finance` stops at 32 accounts in store order. With returned leases included, 16 old
  ones from the same or a lower bay slot push out the rig in use. Claims at Urvara Reach are dropped
  once four other sites fill 64 rows, and lapsed claims count. The `site` and `own_claims_only`
  parameters avoid that one. Ordinary players seldom reach these limits. Checked by reading.
  **Fix:** Send one shared shape for each capped list: the rows, a total and a truncated flag. Put
  live rows and the actor's own first, and leave lapsed claims out by default. Give tickets their
  opener and assignee names, as `+jobs` does.
  [port_operations_feed.rs:690](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_operations_feed.rs#L690),
  [port_industry_feed.rs:607](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L607),
  [port_finance_feed.rs:225](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_finance_feed.rs#L225),
  [port_operations_feed.rs:350](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_operations_feed.rs#L350),
  [port_operations_feed.rs:583](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_operations_feed.rs#L583)

- **B-554. When a frame passes 128 KiB the player gets one line of refusal and no data, and 8 to 16
  long tickets are enough to do it.** ([#2365](https://github.com/conclavio/rustmush/pull/2365),
  [#2366](https://github.com/conclavio/rustmush/pull/2366),
  [#2368](https://github.com/conclavio/rustmush/pull/2368),
  [#2370](https://github.com/conclavio/rustmush/pull/2370)) A player has 16 open requests with very
  long text, or a staff member has many long tickets assigned. The `port.operations` query answers
  only "Port operations payload too large.", so the license, rigs, claims and salvage are gone too.
  Each ticket carries its whole last comment, up to 16 KiB, and eight of those fill the frame. A
  typed line stops at 8,192 characters, so in plain English it takes about 16. No parameter leaves
  open tickets out, so the panel fails until some close. The size check refuses the whole frame and
  trims nothing first. About eight to sixteen full-length faction charters, which only staff can
  write, do the same to `port.network`. By estimate, full lists could also pass the limit in
  `port.finance` and `port.industry`. Checked by reading; the finance estimate comes from sample
  rows. **Fix:** Send a short preview of the last comment and of each charter, cut at a character
  boundary, with a flag. When a frame is still over the limit, drop its largest list, mark it
  truncated and send the rest. Let a client ask for one section.
  [port_operations_feed.rs:668](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_operations_feed.rs#L668),
  [port_operations_feed.rs:131](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_operations_feed.rs#L131),
  [port_network_feed.rs:393](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_network_feed.rs#L393),
  [client_sync.rs:1800](../../crates/tacsim/src/client_sync.rs#L1800),
  [data.rs:31](../../crates/mush-jobs/src/data.rs#L31)

- **B-555. Each pull of the fleet, industry and finance feeds walks every past contract or order, so
  the feeds cost more as the world ages.**
  ([#2365](https://github.com/conclavio/rustmush/pull/2365),
  [#2366](https://github.com/conclavio/rustmush/pull/2366),
  [#2367](https://github.com/conclavio/rustmush/pull/2367)) A captain keeps the fleet desk open in a
  world with months of trade behind it. Nothing is pushed, so the client must pull again and again.
  Each further hull they hold title to costs about five walks over every contract that ever moved
  value, because `live_charter` reads settled contracts too. At the 16-hull cap that is more than 80
  walks a pull. `port.industry` copies every works order ever booked, then keeps the actor's few.
  `port.finance` walks every account and contract. The world task does this work. The only limit is
  the typed-line allowance of 10 a second. `port.trade` and the text commands already do the same
  scans on a smaller scale. The cost was counted from the code, not timed on an old world. On a
  fresh one every frame took under 4 ms. **Fix:** Make the economy's `live_contracts` index public
  and use it in `live_charter`. Work out the actor's hulls and charter once a pull and pass them
  down. Read works orders by reference through an index by requester and by beneficiary, use
  `accounts_of` for the actor's own accounts, and give panel pulls their own smaller allowance.
  [coop.rs:610](../../crates/tacsim/src/port/coop.rs#L610),
  [port_fleet_feed.rs:500](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_fleet_feed.rs#L500),
  [port_fleet_feed.rs:550](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_fleet_feed.rs#L550),
  [port_industry_feed.rs:597](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L597),
  [store.rs:869](../../crates/tacsim/src/store.rs#L869)

- **B-556. The five feeds spell ids, times and money in several ways, and some fields do not say
  which one they use.** ([#2365](https://github.com/conclavio/rustmush/pull/2365),
  [#2366](https://github.com/conclavio/rustmush/pull/2366),
  [#2367](https://github.com/conclavio/rustmush/pull/2367),
  [#2368](https://github.com/conclavio/rustmush/pull/2368),
  [#2370](https://github.com/conclavio/rustmush/pull/2370)) A client author writes one reader for
  ids, one for times and one for money, and gets wrong joins, dates or prices in some panels. A
  person is `#12` in most fields, `obj:12` in claims and a bare 12 in a sailing step's crew. An
  organization is a number, `org:7` or `o7`. `issued_at` is game time in `port.network`, but
  `opened_at` and `enrolled_at` are real time. Price limits in sailing steps are whole credits, and
  other money is in minor units. A port is `port_id`, `port` or `port_entry`.
  `storage_grace_remaining_secs` counts game seconds without saying so, so its 28 days pass in 28
  real hours at the live clock. Each value is right; only the labels mislead. Checked by reading.
  **Fix:** Write one page of wire rules before the first client reads a feed, and make all five
  follow it: one id form, `_ic` or `_utc` on every time, `_minor` on money, and one name for a port.
  Rename the storage field to end in `_ic_secs`, and send when the first charge falls, which is one
  game day after it reaches 0.
  [port_operations_feed.rs:374](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_operations_feed.rs#L374),
  [port_network_feed.rs:328](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_network_feed.rs#L328),
  [port_network_feed.rs:484](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_network_feed.rs#L484),
  [port_fleet_feed.rs:261](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_fleet_feed.rs#L261),
  [port_industry_feed.rs:411](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L411)

- **B-557. No test runs the industry, fleet or operations feed the way the live server does, and
  most of the who-may-see-what rules in all five are untested.**
  ([#2365](https://github.com/conclavio/rustmush/pull/2365),
  [#2366](https://github.com/conclavio/rustmush/pull/2366),
  [#2367](https://github.com/conclavio/rustmush/pull/2367),
  [#2368](https://github.com/conclavio/rustmush/pull/2368),
  [#2370](https://github.com/conclavio/rustmush/pull/2370)) A later change breaks how one of these
  three feeds reads its stored records. Every player then sees 0 delivered, all slots free, or no
  passengers, claims or salvage, and every test still passes. The engine always calls
  `query_with_context`. The tests call `query`, or build the frame with no context, where those
  figures are fixed. `port.finance` and `port.network` do run the live path, but no test there fills
  accounts, debts, contracts, order depth or relay grants. Two tests check that a log is cut to
  eight lines, but none checks a `can_*` flag, a cap on a main list, the byte limit, a private
  listing, a staff contract, or who may see a hull or passenger. Outside the feed files, the only
  test that mentions them is a name list in `boot_parity.rs`. This is a test gap, not a present
  fault. Checked by reading. **Fix:** For each feed, send `Inbound::Query` through a rig, as the
  `port.trade` fixture test does, with a booked order, a passenger, a claimed block, accounts and
  listings in place. Start with what another player must not see: staff contracts, private listings,
  another captain's hull by `hull_id`, and bay details for a passenger.
  [engine.rs:4994](../../crates/mush-core/src/engine.rs#L4994),
  [port_industry_feed.rs:917](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L917),
  [port_fleet_feed.rs:720](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_fleet_feed.rs#L720),
  [port_operations_feed.rs:931](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_operations_feed.rs#L931),
  [coop.rs:2974](../../crates/tacsim/tests/domain_economy/coop.rs#L2974)

- **B-558. Four of the new feed tests check less than they claim, and two of them would pass with
  the feature broken.** ([#2365](https://github.com/conclavio/rustmush/pull/2365),
  [#2367](https://github.com/conclavio/rustmush/pull/2367),
  [#2368](https://github.com/conclavio/rustmush/pull/2368),
  [#2370](https://github.com/conclavio/rustmush/pull/2370)) Someone removes the check that hides
  private relay links from `port.network`. The test `hides_undiscoverable_private_relay_pairs` still
  passes, because it never installs its registry or builds a frame. The crew test checks Alice's
  record only when `crew_status` is not null, so a feed that always sent null would pass. It never
  checks the countdown in its name. The tickets test says that it filters closed jobs, but closes
  none. An industry test builds a repair record for a hull and checks nothing about it. No envelope
  test covers the arrival time, or expired and superseded orders. The checks that Bob cannot see
  Alice's crew record or ticket do work. Checked by reading. **Fix:** Install the registry with a
  stub relay service, and assert on the pairs in the whole frame. Remove the null guard and check
  `remaining_ic_secs`. Close a ticket and query both ways. Assert on the bay, or delete that setup.
  [port_network_feed.rs:908](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_network_feed.rs#L908),
  [port_network_feed.rs:215](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_network_feed.rs#L215),
  [port_fleet_feed.rs:722](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_fleet_feed.rs#L722),
  [port_operations_feed.rs:1077](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_operations_feed.rs#L1077),
  [port_industry_feed.rs:913](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L913)

- **B-559. A client author has no sample frame, type or help page for any of the five feeds.**
  ([#2365](https://github.com/conclavio/rustmush/pull/2365),
  [#2366](https://github.com/conclavio/rustmush/pull/2366),
  [#2367](https://github.com/conclavio/rustmush/pull/2367),
  [#2368](https://github.com/conclavio/rustmush/pull/2368),
  [#2370](https://github.com/conclavio/rustmush/pull/2370)) Each of the three clients would have to
  write its decoder from the Rust source and invent its own sample frames. That is how the web and
  terminal decoders for `port.trade` came to read keys that the server never sent (doc 48d, C-19 and
  C-20). `port.trade` now has a shared sample file, and a test holds it to a live frame. The new
  feeds have none. Their names appear nowhere in the help, the interface docs or the web sources.
  The frames are untyped JSON, so no TypeScript type can be exported. This is groundwork to do
  before the first client moves, not a fault in what the feeds send. Checked by reading and
  searching. **Fix:** Add a sample file for each feed, written from an engine query and held by a
  test, as `port_trade_frame_matches_the_clients_shared_fixture` does with `TACSIM_BLESS=1`. Prefer
  typed structs with a TypeScript export over `json!` values.
  [coop.rs:2974](../../crates/tacsim/tests/domain_economy/coop.rs#L2974),
  [boot_parity.rs:327](../../crates/mush-server/tests/split_boundary/boot_parity.rs#L327),
  [port_industry_feed.rs:640](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L640),
  [48d-gemini-final-review.md:198](../../docs/design/48d-gemini-final-review.md#L198)

- **B-560. The helper that reads a character's own notes was added with the operations feed, but
  nothing calls it.** ([#2368](https://github.com/conclavio/rustmush/pull/2368)) The pull request
  for `port.operations` adds `public_notes_for` to the jobs module as a read helper. A search of the
  crates finds only its definition and its export. The feed has no notes section, so a player's
  notes are not in it and they still use `+notes`. The pull request does not list `+notes` among the
  commands that the feed replaces, so no promised section is missing. The helper itself is correct:
  it stops at the first staff-only note or the next owner. This is unused public code. Checked by
  reading and searching. **Fix:** Add a `notes` section to `port.operations` that calls the helper
  and sends category, text and approval, or remove the helper and its export.
  [api.rs:321](../../crates/mush-jobs/src/api.rs#L321),
  [lib.rs:70](../../crates/mush-jobs/src/lib.rs#L70)

- **B-561. The works code now holds two copies of the free-slot count and of the facility lookup,
  and two wordings of an order's phase.** ([#2365](https://github.com/conclavio/rustmush/pull/2365))
  Someone later fixes the slot count or the facility lookup behind `+works`, and the industry panel
  goes on showing the old answer. `slots_free_in` has the same body as `slots_free` and differs only
  in the context it takes. `facility_at_room` repeats the loop in `here`. Both pairs agree today.
  The phase wording already differs: `+works` says "booked, short 6 metals" where the feed says
  "booked, awaiting materials", and the two spell the canceled state differently. No information is
  lost, because the feed's bill rows carry the shortfall. This is upkeep risk only. Checked by
  reading. **Fix:** Have `here` call `facility_at_room` and turn None into its refusal. Give the
  slot count one body that takes the two reads as arguments. Return one phase value that both
  `phase_word` and the feed turn into text.
  [works.rs:609](../../crates/tacsim/src/port/works.rs#L609),
  [works.rs:641](../../crates/tacsim/src/port/works.rs#L641),
  [works.rs:675](../../crates/tacsim/src/port/works.rs#L675),
  [works.rs:710](../../crates/tacsim/src/port/works.rs#L710),
  [port_industry_feed.rs:310](https://github.com/conclavio/rustmush/blob/42fa47325e50b6ed7fc4f02119f9dccbc4dc0f05/crates/tacsim/src/port_industry_feed.rs#L310)

- **B-562. Aboard a ship at any port but Ceres, the star chart shows the sky and the routes of
  Ceres.** (server; found 2026-12-22 while B-338 was mended) A captain stands aboard their ship,
  docked at Stickney, and opens the chart. The `sky.chart` frame has Ceres Freeport as its vantage. Its
  routes lead to Stickney and leave out Ceres, so the clients offer a departure to the port where the
  ship lies. `vantage_for_world` asks only for the room: in a port's own room it gives that port, and in
  any other room, a ship's compartment too, the lane's first station. The head of `chart_panel.rs` and
  doc 19 §5 promise the docked ship's port first. At Ceres the answer is right by chance. `+chart` from
  the helm is not affected. Checked by reading. **Fix:** Ask for the port of the ship that the player
  is aboard and that is docked, by the function that `+ship` uses, before the fallback. Test the frame
  aboard at Stickney, and once more under way.
  [chart.rs:416](../../crates/tacsim/src/port/chart.rs#L416),
  [chart_panel.rs:449](../../crates/tacsim/src/port/chart_panel.rs#L449)

## 11. Reported by players, 2026-12-21

Players sent twelve reports from inside the Unity client, on the build of `2f8cec7a2`, the revision of this review.
The gateway keeps them under `bug-reports` in its data folder. Each was checked against `origin/main` at `76051dced`,
with its picture, and a second reader tried to refute each finding. Nothing was run in Unity or on a server. What was
only judged from the picture is said so.

- **One was fixed already:** the bridge's tank drew a route from Ceres for a ship at Stickney (B-562).
- **One was half fixed:** a promise of 1 t of fuel to Ceres came from the same wrong chart. What is left of it is B-574.
- **The rest are new:** 14 entries, 5 of them P2. Four of the reports are wishes more than faults, and their entries
  say so.

| Where they are mended | Bugs |
|---|---|
| The Unity scene | B-563, B-567, B-571, B-572, B-573; then B-570 |
| Quests and people | B-564, B-565, B-566, B-568; then B-569 with CL.14 |
| The terminal | B-576 |
| After the units that hold the same files | B-575 after CL.21 and CL.7; B-574 with CL.7 and CL.34 |

### P2

- **B-568. A quest's "Next" line tells a player who has just done a step to do it, and a side quest wears the count of
  the tour.** (all clients) A captain carries a passenger to Stickney and is paid. The tracker still says "Next: Bring
  Nadia to Stickney and settle the fare". The server had counted the trip. It must be recorded with `+quest/check`,
  back in the giver's room at Ceres, and nothing says so. `next_step` is the title of the first unrecorded objective,
  met or not, and the refusal of `+quest/check` has the same slip: "Go to {title} first." In Unity the header of any
  tracked quest also carries the tour's count, so a side quest reads "TOUR 3/7". **Fix:** Take the next step from the
  first objective that is neither recorded nor met. When all are met, name the place where the next `+quest/check`
  works: the person who takes in a tour step, or the room of the first unrecorded objective. Name the room and the port
  in the refusal. Show the tour's count only on a step of the tour. The web and the terminal search `next_step` for the
  name of a port, so run their quest tests with a met objective.
  [panel.rs:607](../../crates/tacsim/src/quest/panel.rs#L607),
  [commands.rs:616](../../crates/tacsim/src/quest/commands.rs#L616), `TacSimQuestJournal.cs` (`PinnedCategory`)

- **B-569. A traveler with a green `$` over their head says that they have nothing for a captain, and their card calls
  them a quest.** (all clients) A captain asks Leila for work. She answers twice "No optional quest is available for you
  here right now." Asked about Ceres, she wants passage there. The mark is right. She also speaks for the quest service,
  which refuses with that sentence and never asks whether the same person wants passage. Unity's card treats every mark
  that is not a hand-in or an offer as a quest under way: "[?] Active: Seeking paid passage", with a QUEST button. The
  web's `npcHasQuest` and the terminal's label do the same. **Fix:** When no quest is open, let the service say what
  else this person has: "I have no errand for you, but I am looking for passage to Ceres Freeport", with
  `+passage/offer`. The mark and the sentence ask one check. A passenger and a person for hire get `[$]` on their card
  and no QUEST button.
  [commands.rs:21](../../crates/tacsim/src/quest/commands.rs#L21), `TacSimGameCoordinator.cs:1833`,
  `TacsimPortModals.svelte` (`npcHasQuest`), `port_walk.rs` (`format_npc_interact_label`)

- **B-574. Every fuel figure on a card is for an empty ship, so a captain who tops up by it is short.** (web, Unity) A
  freighter with 45 t of cargo at Stickney has 42 t of fuel. The cards ask for about 50 t to Ceres, and `+ship/plan`
  for 59 t. The cards take the burn from the sky chart, and the chart plans an empty hull. The player who reported it saw
  worse, 1 t for the same trip. That came from the chart of the wrong port (B-562) and is fixed. **Fix:** CL.7 answers
  for the ship at its own load, for a captain ashore too, because fuel is bought there. CL.34 moves every reader of the
  chart's burn to it, and not only the two that its table named. Until then the cards that do not say "empty hull" say
  it, and point at `+ship/plan`.
  [chart.rs](../../crates/tacsim/src/port/chart.rs), `TacSimQuestJournal.cs:1170`, `:2715`,
  `TacSimHudController.cs:2398`, `QuestTrackerPanel.svelte:174`, `QuestDialogModal.svelte:130`
  **Mended 2026-12-24 (CL.34):** every card of the web, Unity and the terminal reads `port.passage`. Only the chart screens
  keep the figure for an empty hull, and say so.

- **B-575. At a port, nobody tells a captain who is short of fuel that a lower throttle would do.** (server) The plan
  needs 59 t and the tank has 42 t. At about half throttle 42 t is enough, for two more days under way. `+ship/plan` has
  a line for this, but at a port it reckons with a full tank and says nothing when a full tank would do. `+ship/undock`
  refuses and names no way out. The player believed that they were stuck until the planets moved, with no money left for
  fuel. **Fix:** When the tank or the locker is short and the line for a full tank has nothing to say, print the one for
  the stock aboard, which exists for mining sites. Print it with the refusal of `+ship/undock` too. `throttle_that_fits`
  of `port.passage` counts what is aboard. Q-19-13 asks for this line, and the code left it out at a port.
  [voyage.rs](../../crates/tacsim/src/port/voyage.rs) (`plan_block`, `throttle_hint`, `prepare_departure`),
  [ships.md:90](../help/ships.md#L90)

- **B-576. The terminal promises a green "PRE-FLIGHT OK" for any fuel above zero.** (terminal; found beside the reports)
  "[PRE-FLIGHT OK] Fuel 3t | Provisions 10d -> Ceres Freeport" is green when both figures are above zero. The web and
  Unity stopped saying it with B-027. **Fix:** One function for the badge: `[RUN +SHIP/PLAN]` when nothing is known to be
  missing, `[CHECK BEFORE UNDOCK]` as today. CL.34 then puts the server's verdict in its place.
  **Mended (CL.34, 2026-12-24):** the badge is the server's verdict, and green only when `can_depart` says yes.
  [quests.rs:1956](../../crates/mush-net-ssh/src/tui/quests.rs#L1956),
  [quests.rs:2346](../../crates/mush-net-ssh/src/tui/quests.rs#L2346), `port_walk.rs`, `app.rs`

### P3

- **B-563. The ceiling beams of a lower room flicker through the floor above.** (Unity; the web in part) A blue-gray bar
  lies along the wall of the Arrivals hall at Ceres and breaks up as the camera moves. The beams and walls of a room end
  at exactly the height of the floor above, so the two surfaces fight for each pixel. It happens over 15 rooms in five
  ports. **Fix:** Where a floor lies above, end the beams and walls 5 cm lower, inside the slab. The same on the web for
  its walls. `StationWorldController.cs:700`, `stage3d.ts:2770`

- **B-564. No desk shows that a quest needs it.** (Unity; a wish) The first step of the tour sends the player to the
  enrollment desk. Only the person who takes the step in has a mark. The yellow ring at the desk is the one that every
  desk gets when a player walks up. **Fix:** Hang a gold `◆` over the desk of the room while the bar shows its `[Q]`
  button, from the same answer. Not `!` or `?`, which stand for offers and hand-ins. `TacSimHudController.cs:6473`,
  `StationWorldController.cs:1814`

- **B-565. The quest's button in a talk window has the color of every other button, and stays after the purchase.**
  (Unity) `[QUEST BUY]` is teal like `[SHOP]`, though the bar below has a color for quest acts. The buttons are made once,
  so the window offers the same 30 provisions again after they are bought, and one press buys them. **Fix:** Give
  actions with a quest tag the quest color, and take a quest buy or sell button away once it is pressed.
  `TacSimHudController.cs` (`ShowDetailModal`), `TacSimGameCoordinator.cs:4204`

- **B-566. A passenger tells the player to type `+passage/offer`, and no client has a button for it.** (all clients; a
  wish) **Fix:** A person with a passage mark gets "[$] Ask for a fare" in the talk window, which sends the command with
  the id from the mark. A quote books and spends nothing, so one press may send it. In Unity the quote that comes back
  must count as this person's, so that its Accept button shows in the window. `TacSimHudController.cs:11241`,
  `RoomBand.svelte:245`, `port_walk.rs:824`

- **B-567. The drive flame of a ship is a plain blue cylinder.** (Unity; milder on the web) It is a stand-in, and its
  transparency has no effect. The flame of the bought pack that should lie over it uses a shader that this renderer does
  not draw. **Fix:** A small generated cone, wide at the nozzles, with a texture that fades to black, which is invisible
  in an additive blend. The bought flame can come later. `SpaceFlightController.cs:1097`

- **B-570. The Yard Observation Gallery has no windows, and Mars is a lectern with a paragraph.** (Unity, web) The room's
  text promises ports from floor to ceiling over the crater, with Mars above. Glass is built only for rooms whose id
  contains `berth_gallery`. The first three details of any room become a console, be it a poster or a planet. **Fix:**
  The atlas has a feature `window` that no pack uses and no client reads. Give the gallery two, build the glass where
  they lie, and put stars, cradles and Mars behind it. Details at the glass become labels. The packs that name the
  version of this one get new versions with it. `StationWorldController.cs:704`, `:797`, `stage3d.ts:2624`, `:2733`,
  [neighborhood.stickney_yards.json](../../crates/tacsim/content/atlas/neighborhood.stickney_yards.json)

- **B-571. The text of a thing that a player inspects stands there twice.** (Unity, web) The window opens with the
  pack's text, and the server's answer to `look`, the same words, is added below. **Fix:** Leave out an answer that
  equals the text already shown. `TacSimHudController.cs` (`AppendModalResponseLine`), `TacsimSceneDeck.svelte:240`

- **B-572. The desks at the two seats of the bridge stand sideways.** (Unity) The front of the console model is its side,
  and the bridge turns it as if it were its face. The station code corrects for this, the bridge does not. The control
  consoles of the reactor and the power units in open rooms use the same model. **Fix:** Place all of them with the
  station's function. `ShipInteriorController.cs:752`, `:1324`, `StationWorldController.cs:1022`, `:3524`

- **B-573. The bridge's tank draws no route that ends on a moon.** (Unity) A captain at Stickney plans a passage to
  Ceres and sees no line, because the tank knows only bodies without a parent, and Stickney lies on Phobos. **Fix:** Take
  the place of the parent when a body has none of its own. Then exactly one line shows, from Mars to Ceres.
  `ShipInteriorController.cs:3114`

## 12. What became of each entry

Written 2026-12-25. Every one of the 574 entries of this page was looked up in the code of that day, and those that seemed
open were looked up twice. None is open. 526 are fixed. 48 are gone with the screen, card or tool that had them. An entry stands
at the pull request that ended it; where several had a part, at the one that mattered most.

| Pull request | Fixed | Gone |
|---|---|---|
| #2372 | B-356 |  |
| #2373 | B-482, B-483, B-515, B-517, B-522 to B-524, B-550 |  |
| #2375 | B-481, B-497, B-503, B-507, B-543, B-545 |  |
| #2376 | B-013, B-014, B-044, B-046 to B-050, B-054, B-383, B-411 |  |
| #2377 | B-136, B-138 to B-140, B-142 to B-146, B-221, B-351 |  |
| #2378 | B-005, B-007, B-115, B-117, B-119 to B-122, B-450, B-451 |  |
| #2379 | B-006, B-123, B-134, B-441, B-442, B-449, B-452 |  |
| #2380 | B-016, B-018, B-020, B-022, B-023, B-200 to B-203 | B-019, B-021 |
| #2381 | B-322 |  |
| #2382 | B-024, B-219 |  |
| #2383 | B-151, B-164 to B-171, B-392 |  |
| #2384 | B-051 to B-053, B-152 to B-156, B-158 to B-161 |  |
| #2385 | B-001, B-002, B-026 to B-028, B-141, B-358, B-453 |  |
| #2386 | B-010, B-172 to B-181, B-393, B-395 |  |
| #2387 | B-187, B-189, B-192, B-196 to B-199, B-207, B-401, B-403 | B-188, B-195, B-400 |
| #2388 | B-147 to B-149, B-183, B-194, B-204, B-412, B-446 |  |
| #2389 | B-025, B-029 to B-032, B-035 to B-037, B-039, B-128, B-132, B-133, B-264, B-455, B-472 |  |
| #2390 | B-205, B-208 to B-214 |  |
| #2391 | B-040, B-041, B-222, B-428, B-430, B-448 |  |
| #2392 | B-116, B-137, B-215, B-220 |  |
| #2393 | B-491, B-498, B-511, B-530, B-552 to B-554, B-556, B-557, B-559 |  |
| #2394 | B-009, B-055, B-182, B-185, B-186, B-193 | B-011, B-012, B-056, B-150, B-157, B-184, B-190, B-191 |
| #2395 | B-003, B-004, B-008, B-091, B-100 to B-104 |  |
| #2397 | B-033, B-034, B-038, B-124 to B-127, B-129 to B-131, B-426, B-454, B-456, B-457, B-479 |  |
| #2398 | B-107, B-108 | B-109 to B-114, B-259, B-282 to B-284, B-286 to B-288, B-290 to B-292, B-294, B-296, B-298 to B-301, B-303 to B-305, B-307 to B-311 |
| #2399 | B-504 to B-506, B-508 to B-510 |  |
| #2400 | B-312, B-313, B-315 to B-317, B-320, B-324, B-325, B-327 to B-329, B-346, B-463 to B-465, B-467, B-480 |  |
| #2401 | B-359 to B-376, B-421 |  |
| #2402 | B-135 |  |
| #2403 | B-042, B-043, B-061, B-072, B-084, B-085, B-087, B-092, B-095, B-096, B-223 |  |
| #2404 | B-323, B-330, B-337 to B-340, B-343 to B-345, B-349, B-355, B-466, B-474 to B-477 |  |
| #2405 | B-484 to B-490, B-501 |  |
| #2406 | B-058, B-059, B-062, B-064 to B-067, B-071, B-073, B-074, B-078, B-086, B-090 |  |
| #2407 | B-015, B-017, B-045, B-057, B-162, B-163, B-216 to B-218, B-224 to B-227, B-413, B-439, B-443, B-444, B-447 |  |
| #2408 | B-377 to B-382, B-384, B-386 to B-388, B-397, B-405, B-408 to B-410, B-414, B-415, B-418, B-459 |  |
| #2409 | B-492 to B-496, B-499, B-502 |  |
| #2411 | B-295, B-326, B-350, B-385, B-389 to B-391, B-394, B-398, B-399, B-402, B-404, B-406, B-407, B-416, B-419, B-460, B-461 |  |
| #2412 | B-512 to B-514, B-516, B-518 to B-521 |  |
| #2413 | B-060, B-068 to B-070, B-075 to B-077, B-079 to B-083, B-088, B-089, B-093, B-097 to B-099, B-105, B-106, B-256, B-470 |  |
| #2415 | B-118 |  |
| #2417 | B-285, B-293, B-297, B-302, B-422, B-424, B-425, B-427, B-429, B-431, B-432, B-440, B-458, B-462, B-560, B-562 |  |
| #2418 | B-314, B-318, B-319, B-342, B-417, B-471, B-478 |  |
| #2420 | B-229 to B-242, B-245 to B-250, B-252 to B-255, B-258, B-260 to B-263, B-265 to B-271, B-274 to B-281, B-306, B-333 to B-335, B-347, B-348 |  |
| #2424 | B-538 to B-542 |  |
| #2425 | B-433 to B-438 |  |
| #2428 | B-551 |  |
| #2429 |  | B-228, B-243, B-273 |
| #2431 | B-352 |  |
| #2434 | B-500, B-532 to B-537 |  |
| #2438 | B-563 to B-568, B-571 to B-573, B-576 |  |
| #2439 | B-353 |  |
| #2440 | B-528, B-529, B-546 to B-549, B-555, B-558 |  |
| #2444 | B-570 |  |
| #2447 | B-357 |  |
| #2449 | B-569 |  |
| #2450 | B-423 |  |
| #2452 | B-272 |  |
| #2455 | B-525 to B-527, B-531, B-544, B-561 |  |
| #2456 | B-332 |  |
| #2458 | B-575 |  |
| #2461 | B-341 |  |
| #2462 | B-354, B-396 | B-420 |
| #2468 | B-257, B-331, B-336, B-574 |  |
| #2477 | B-251, B-469, B-473 | B-244 |
| #2482 | B-321 |  |
| #2487 | B-063, B-094, B-289, B-468 |  |
