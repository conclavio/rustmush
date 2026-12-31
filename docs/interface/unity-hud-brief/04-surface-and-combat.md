# The ground and the simulator: facts for boards 14 to 17

Part of [the brief](README.md). Sample values come from recorded frames of the server or from the content, read at `2198fab05` on 2026-12-29 and checked a second time. Names in `code` are fields of the feeds in [08-panel-feeds.md](../08-panel-feeds.md).

**One rule for time:** the player reads real time first and time of the game in brackets. One day of the game is one real hour.

**Reading notes for all boards**
- "Recorded" = a value in a saved server frame. "Content" = the shipped data file. "Server text" = a fixed sentence in the code or help page. "Test data" = a value from a client test, not from a server.
- Real time is game time divided by 24. 720 IC s is 30 real seconds.

## Board 14. Rig at the trial site (Ahuna Flank)

**What it is for**
The mining screen where a sounding gives an echo instead of a grade. The rig takes one core at a time, and the drill then asks: go deeper or leave. The player sees it on Ahuna Flank while the server runs the trial (`site.echoes` is true). The tour mines there.

**Must show**
- Site and ore family: "Ahuna Flank", metals (`site.site`, `site.family_word`). Four families: metals, volatiles, carbon, strategic (`site.families`).
- Echo table in place of the grade table (`site.readings[]`, up to 12 nearest). Recorded rows:
  - M21, odd echo, no match, 1100 m SW
  - M37, faint heavy echo, deep, 1100 m SW
  - N195, strong metallic echo, shallow, 1140 m SW
  - N241, strong metallic echo, drilled to 5 t, 1260 m SW
- Echo parts (`hint.strength`, `hint.group`, `hint.depth`, `hint.drilled_t`): faint, strong or odd; metallic, heavy, briny or dark; shallow, middle or deep. The words leave out "middle". An odd echo has no group and no depth.
- Map marks: `!` strong, `;` faint, `*` odd (`legend`, `site.under`). Today's client also colors the echo by group.
- **Core card**, the main card. Question (`rigs[].ask.text`): "About the same below, if the core holds: 82 in 100 come up crushed." Also the pocket N241 (`ask.addr`), heat "hot" (`ask.heat`) and 82 (`ask.crush_pct`).
- Last core (`site.log[]`): "Rig 1 cored N241: SEALED CRATE, 3 cases penny copper, 5 star iron, 1 rust cake, 1 t metal ore, about 642 cr. About the same below."
- Find (`rigs[].find`): title "SEALED CRATE", lines "The seal is wax, with a thumb pressed in it where a stamp should be." and "The address says only: YOU WILL KNOW."
- Hopper: 5 of 12 t, worth 855 cr (`hopper_kg`, `hopper_capacity_kg`, `hopper_worth_cr`). Contents, dearest first (`contents[]`): 1 sealed crate 500, 3 t metal ore 210, 6 cases penny copper 102, 10 cases star iron 40, 3 cases rust cake 3.
- A mark on a prize mineral and on a find (`prize`, `is_find`). Content prizes: sky silver 300 cr a case, iridium shot 1500, ice opal 350, black diamond 500.
- Battery 90% (`charge_pct`). Hold room 81 t (`site.hold.room_t`).

**Acts**
- Core -> `+tv/1 mine <family> go`. One core of 2 or 3 t, 720 IC s (30 real seconds). Needs 3 t of room.
- Go deeper, 82% -> sends exactly `ask.yes`, here `+tv/1 mine metals at=N241:5 go`. One press today. Keep the risk on the button.
- Go deeper is **off** when `ask.yes` is null. Server text: "The hopper has less than 3 t of room: bring the rig in first" or "Someone else has drilled here since."
- Drive to a row -> `+tv/1 drive N195 go`.
- Sound, Sound quietly, Recover -> as on other sites.
- Plan (plain ore) -> works, but server text says: "A plan digs plain ore. It crushes what it passes."

**States to draw**
- The question is open, with a find and a mixed hopper (the recorded case).
- Coring now: bar "Coring, 0:20 left" (`doing`). No question while the rig works.
- No clear sign: "No clear sign from below. 53 in 100 full cores come up crushed here." The button reads "Go deeper, up to 53%".
- Something hard: "Something hard rings on the bit." with "a find never is" crushed.
- Core crushed. Server text pattern: "crushed. It was {grade} ground: {lost}, ground to {cheapest}." No recorded sample found.
- Odd echo explained: "A slab of black rock. That was your echo." or "The ground turns bright under the bit. That was your echo."
- Hopper too full for one more core.
- Nothing sounded: "You have no readings of metals in view." (`site.no_readings`)
- Someone else drilled here since.
- First question ever. The server adds: "You may also leave: the ore counts for your job. At Ceres, Matthias Kalu at the Registry & Co-op Desk buys the cases."

**Limits**
- No grade and no tonnes for a pocket, and no "Fair, 2 t". `grade` is null here. Do not promise what a hole holds.
- Heat steps are fixed content: cool at 0 t (0%), warm from 2 t (53%), hot from 5 t (82%), very hot from 8 t (92%). Show only the server's own number.
- There is no "leave" order. The player leaves by doing anything else, so a Leave button can only close the card on this client.
- The question waits 28 IC days (28 real hours) and comes back at login. No countdown pressure.
- Worth is a reference value at Ceres. Minerals and finds sell to Matthias Kalu, plain ore at the Exchange Hall.
- `site.readings[]` holds one family and at most 12 rows, so no true count on the other tabs.
- In the whole-site view, distances are from the pad. In the drive view they are from the rig. Say which on the table.
- Keys taken today: 1 Scan, 2 Sound, 3 Core, 4 Stake, 5 Unload, 6 Recover, 7 Return to port or ground chart (the badge stands on both at once), 8 Return to bay, Tab ore family, G ground chart, W A S D drive.

**Open question** Does Go deeper need a second press? Recommendation: no. It spends no money, the risk is on the button, and the good runs come from taking several cores in a row.

## Board 15. Rig states

**What it is for**
The same rig screen in every state but "driving or drilling a normal pocket". The player meets these from the moment the ship lands until the last rig is home.

**Must show**
- Rig in the bay: "Rig 1: in the bay, charge 100 %, hopper empty." (recorded, `rigs[].line`), hold 86 t free, site Ahuna Flank.
- Where each rig is (`state` in `tv.status`): bay, out, held or parked.
- What it does now (`doing.kind`): launch, drive, scan, sound, mine, recover, unload, dump. Client words: "Going down the ramp", "Driving", "Coming back to the bay", "Unloading into the hold".
- Rig chips for several rigs: number, mark "OWP-TV-01", charge 90%, hopper 5/12 t, place, alert dot (`site.rigs[]`).
- Run: "Rig 1, cycle 1 of 4: 2 t metal ore; hopper 2 of 12 t." (recorded). Fields `run.addr`, `run.ore`, `run.k`, `run.cycles`, `run.stop`.
- Plan: number, step of steps, next step, deadline (`plan.no`, `step`, `steps`, `next`, `deadline_ic`). Recorded in `port.operations`: plan 1, live, step 1 of 1, next "mine B181".
- Posture "return" (`posture`, recorded). Choices: return, guard, hold. It is what the rig does with nobody at its controls.
- People near: "Presence: N 200-500 m." (`site.presence_line`)
- Things on the ground. Recorded in a field cockpit frame: "a crate with 2 of metal ore, run-of-mine", 30 m E; "a wreck", 20 m NW, remembered. On this screen the list is `site.ground[]`.

**Acts**
- Launch -> `+tv/1 launch go`. 300 IC s, about 13 real seconds. Scan, Sound and Drive from the bay go down the ramp first, as one act.
- Recover -> `+tv/1 recover go`. Drives home from anywhere on the site, climbs in, then unloads by itself.
- Unload -> `+tv/1 unload go`. Only in the bay. 600 IC s.
- Dump hopper -> `+tv/1 dump go`. **Second press.** Server text: "it cannot be taken back". Put the load and its worth on the confirm.
- Stop run -> `+tv/1 mine stop`. The cycle in flight finishes and keeps its ore. Off while a plan works.
- Clear plan -> `+tv/1 plan clear`. Ends it after the step in flight. On an ended plan it removes the record.
- Tow -> `+tv/1 tow go`. Release -> `+tv/1 release go`. Load -> `+tv/1 load go`, only beside a carrier's ramp. Pick up crate -> `+tv/1 pickup go`.
- Scrap -> `+tv/1 scrap go`. **Second press.**
- While a rig drills, Scan and Sound stay on. Drive, Recover, Unload and Dump are off. Keep the button's name and put the reason under it.

**States to draw**
- In the bay, ready to launch. Launch takes the place of Recover.
- Hopper full on the ground, 12 of 12 t: Recover is the main button.
- Coming home, then unloading. Between the two: "Unloads its hopper into the hold next." (`queued`)
- Plan running: it holds the rig, and every order but Clear plan is off.
- Plan ended, with its reason: worked out, hold full, out of time, under claim, lease, stranded, cleared, a field opened.
- Two rigs: one shown, the other with an alert (low battery or full). One button for the most urgent rig, as today: recover low battery, recover full, unload, launch.
- Battery low (the client warns at 25%).
- Battery too low to get home: state parked. "Rig 1 cannot reach the stern ramp on its charge; it is parked where it stands on Ahuna Flank. Staff can bring it in."
- Casualty in reach, then in tow. In tow the rig only drives, loads or releases.
- Hold full: no cycle starts, and a plan parks.
- Charge unknown (`charge_pct` null): the server writes "?".
- A field is called off (`active_fields.void_offer`): what it changes in standing, and until when.
- A combat field is open: "Field 1 is being fought on Ahuna Flank. Surface work there waits until it settles."
- No rig aboard.

**Limits**
- No order stops a rover on its way. Do not draw Stop beside Drive.
- A field saying "this rig has something in tow" was not found in `site.map`, `tv.status` or `port.operations`. It is told in text only. The tow state needs a server field first.
- Today's card has Tow, Load, Pickup and Scrap but no Release. The design must add it.
- A Dray-P carries two rigs. Numbers can reach 3, because a rig that you own and leave behind keeps its number. Leave room for four chips.
- Orders work only from aboard the carrier or that rig's cab.
- Leased types beside the prospecting rig: escort, tender, wrecker (`rigs.lease_offers[]`). An escort is flown from its own cab, not from this screen.
- The reserve is a server rule: an act that leaves under 5% after the trip home is refused. Recover is exempt.

**Open question** Where do Tow, Load, Release, Pick up and Scrap live? Recommendation: one "On the ground here" card that appears only when something is in reach, in place of the run card.

## Board 16a. Combat: startup, alerts, fire control, target card, drive orders, mind and rules

**What it is for**
The controls that the first combat board left out. Startup is seen at the start of every match: nothing else works until power is up.

**Must show**
- Power "online" (`power`). The client also reads off, offline and starting.
- One alert line for the worst thing, with its one button. Alerts in today's client: reactor cold, reactor starting, overheated, heat critical (from 85%), immobilized, path blocked, sensors jammed, hold fire, target wrecked, friendly locked, neutral locked, stale plot, hull critical, ammo dry, low ammo.
- Heat 40 of 100 (`heat.heat`, `heat.max`). Speed 43 of 54 kph, reverse 27 (`speed_kph`, `max_speed_kph`, `reverse_kph`).
- Guns: cannon ready, 14 of 20 rounds; machine gun ready in 0.9 s, 380 of 500.
- Hold or free fire: free in the recorded frame (a true or false flag at the top level).
- **Target card**: BA (`lock_designator`), 440 m (`lock_range_m`), 62 for the main gun (`lock_percent`), side facing "left" (`aspect`), "crippled" (`health`), not moving, plot 1 s old (`age_s`), parts by color (`condition.bands`).
- Rules (`rules[].text`). Slot 1: "cannon fires at your identified lock when its chance to hit is at least 60% and the target shows its side or rear and cannon keeps 8 round(s)".
- Mind: Standard Doctrine, Class I on a Class II core, profiles Sniper (active) and Line, posture return (`mind`, `posture`).
- Named places on the proving ground: A The Ford, B The Crossroads, C North Barn, E East Compound, F The Bluff (`arena.map` `spots[]`).

**Acts**
- Startup -> `STARTUP` (key Z). Takes a few seconds, then "Power online."
- Hold fire / Free fire -> `FIRE HOLD` / `FIRE FREE` (key F). Holds back armed rules only. A pressed Fire still goes out.
- Vent -> hold fire, then speed 0. Two orders, no vent verb.
- On the target: Fire, Volley, Scan, Face, Drive to, Next.
- Drive to a place -> `DRIVE The Ford`, `DRIVE HOLD`, `DRIVE OFF`. Any steering takes the helm back.
- More: Break, Evade, Flank left, Flank right, Angle, Ambush, Assault. The client makes these from plain orders. Ambush = jammer off, hold fire, stop. Assault = jammer on, free fire.
- Jammer -> `EMCON on` / `off` (key M). Off without a pod (`ecm` null).
- Mind profile -> `MIND PROFILE Line`. Once in ten seconds.
- Clear a rule -> `MIND RULE 1 OFF`.
- Firing at a neutral: **second press**. At a friend or a wreck the buttons do not fire.

**States to draw**
- Cold start: Startup is the one bright button, all else off.
- Power coming up.
- Normal, with a hostile locked.
- Hold fire with a hostile locked and rules waiting.
- Overheated, with Vent.
- Lock is a wreck, a friend, a neutral or an old plot. A refused shot has one line of reason beside the button.
- No lock. Contact not told apart (X3): no odds, no parts.
- Immobile but still able to shoot. Out of ammunition.
- Rules drawer: empty, one rule, all slots full.

**Limits**
- Letters are not A to E. The proving ground has A, B, C, E and F, with no D. Draw the letters that the feed sends.
- Ruled keys: guns on 1 to 3, throttle on W and S. Taken as well: A D turn, X and 0 stop, Space fire, G volley, F hold or free, Shift+F auto-fire, L auto-lock, Tab next, N scan, M jammer, Z startup, V and Q camera and optics, Y and Shift+N answers, F5 to F8 macros.
- Rule slots depend on the core: one with no core, two at Class I, four at Class II, six at Class III.
- The server never says who shot you.

**Open question** Is Startup automatic when the player takes the seat? Recommendation: keep the press but make it the only button. A cold machine is harder to see for a thermal sight, so staying cold is a real choice.

## Board 16b. Combat: squad orders and waiting orders

**What it is for**
A card to command the machines of the player's side, and to answer an order from a detachment leader. Shown only when the player has a squad, or when an order waits.

**Must show**
- Squad name (server text: `red-1`, up to four machines) and its last order.
- For a practice detachment (`detachment`): leader slot, up to six slots with callsign, pilot and "player" or "automated", and the order to me. Test data: slot 1 RA automated, slot 2 RB Aster, "Order from Aster: hold", "Response: not acknowledged".
- The server's answer. Server text: "Ordered red-1 to screen 090°: it holds where it stands, faces 090° and fires on what comes inside its arc without giving chase."

**Acts**
- Engage -> `ORDER ALL ENGAGE BA`. Without a lock: `ORDER ALL ENGAGE`.
- Advance to a place -> `ORDER ALL ADVANCE The Ford`.
- Hold, Screen (my heading), Withdraw, Support (me, or the locked friend).
- Release -> back to their own minds, at once.
- Hold fire: a tick that adds `HOLD FIRE` to any order but Release.
- Wilco (Y) and Negative (Shift+N) -> answers to the waiting order (`wilco_command`, `negative_command`).
- Order one slot -> starts a command line from `order_prefill`. The player completes it.

**States to draw**
- An order waits for my answer. This is the loudest state.
- Leader with a squad, nothing ordered.
- Order given, with the squad's answer.
- Not the leader: may order only the machine in the paired pod.
- Order ran out: "Squad red-1: your hold order has run out; back on their minds."
- Refused: "No such squad.", "You have no squad to order.", the limit of four squads, the limit of twelve orders a minute.
- Detachment data cannot be read: commands off.

**Limits**
- Outside a detachment the cockpit frame has no list of squads, no standing order and no "you lead" flag. `order` is null on a hull that a person flies. The card can show only the last answer, which is text.
- An order lasts ten minutes. Four squads at once, twelve orders a minute.
- A Wilco promises nothing. It takes no control and does not show that the order was carried out.
- An order to a player is advice. Do not draw it as a command that moves them.
- No recorded frame with a detachment was found.
- F1 to F6 give slot orders in the browser and the terminal. In Unity F5 to F8 are macros, so draw no F keys here.

**Open question** Show a time left on a squad order? Recommendation: not now. The feed has no value for it, and a clock run by the client would be wrong after a reload.

## Board 16c. Combat: seat lost, end of match, replay, spectating

**What it is for**
What the player sees when the machine is destroyed, when the line drops and comes back, when the match ends, and when a finished match is watched again.

**Must show**
- Destroyed (`wreck`). Server text: "Your tank is destroyed. The match runs on without you: wait it out, EXIT to the team room, or SIM ABORT to call it off."
- Score: "2/3 shots hit (66%), 0 kills" (`score.text`, recorded).
- Back in the seat (`catchup`, fixture wording): "Back aboard RA after 2 m 14 s away." Position (64, 97) then, (70, 101) now. New BA and X3, lost X2. Left track destroyed, hull armor 230 then, 90 now. Spent: cannon 3, machine gun 40.
- Result in the center (`outcome_text`): "blue won (blue held the key spot)", match 21, hold (`simulator_history.matches[]`).
- Ship drill: the banner in play (`ship_sim`: drill title, target time, my best, pace label, voyage arrival), and `last_debrief` after it.
- Replay: "Replay of match 7 at 0:05" (`title`), units RA RB BA BB, "Red: 6/11 shots hit (54%), 2 kills", "Blue: 1/4 shots hit (25%), 0 kills", "Top Gun: RA, 5/9 shots hit (55%), 1 kill" (`score_text`).

**Acts**
- Leave the pod -> `EXIT`. One press today. **Second press proposed** while the match runs: in the center it is final, and in a drill the run is not scored.
- Keep watching -> closes the card only.
- Watch replay -> `SIM REPLAY 21`. Off with the server's reason (`replay_blocked_text`), or while the match runs.
- Copy report -> copies `score_text.report`.
- Board again -> `BOARD`, after a lost line, from the pod or team room.
- Fly again, Next drill -> `SIM DRILL <id>`, ship only.
- Replay: play or pause, back or forward 10 s, previous or next shot, previous or next wreck, start, end, speed, unit, camera, Close.

**States to draw**
- Destroyed, match still running.
- Match over: won, lost, draw, time out, conceded, aborted.
- Drill over: score, medal, rank.
- Line lost, then back, with the catch-up card.
- Its mind flies the machine while I watch: "its mind has the controls; MIND BACK takes them again". Simulator only. The tank comes back standing still.
- Replay playing, paused, at the end.
- Replay with parts missing (`truncated`, `cut`): say so.
- Replay refused: "The server restarted during match 41; there is no replay of it."

**Limits**
- The arena frame has no field for the result. In the center the card must ask `simulator_history` when the match ends. In a ship it uses `last_debrief`.
- "Red alive" and "Blue alive" in today's client count only machines in sight. Word it so, or leave it out.
- A ship's bay keeps no replay and no report. Hide the replay button there.
- **Players cannot watch a running match.** The live view is for staff only, at most eight. Draw no Spectate button for players.
- Replay positions are recorded every 5 s. Between them the picture is drawn, not recorded.
- A player may be away five minutes before the mind takes the machine.
- Replay keys taken: Space, arrows, `[` `]`, W, R, G, 0, 1 to 6, Tab, minus and plus, V, Q, Esc.

**Open question** Should the "match over" card open by itself? Recommendation: yes for the pilots of that match, at the side, so that the field stays in view.

## Board 17a. Simulator setup: the simulator center

**What it is for**
The setup screen in the out-of-character center, where two sides of up to six fight. Same shell as the ship's bay, but only here can the player set AI class and minds and play 6 v 6.

**Must show**
- State (`match_state`): idle, selection, boarding, running, stopping, ended, aborted or void.
- Two sides of six pods: pilot, unit, seated or not (`slots[]`: `team`, `index`, `pilot_name`, `unit`, `seated`). Empty pods read "a machine".
- My side, pod and unit (`my_team`, `my_slot`, `my_unit`), with callsign RA for red pod 1.
- Size: how many a side with machines (`ai_fill`), 1 to 6.
- Units in today's lobby: line tank, laser tank, heavy, biped Mk1, biped Mk2, scout. The server can field eleven. The others are drone, target and three line tanks (thermal, jammer, counter-jammer).
- Mode: skirmish; hold ("keep The Crossroads (B) uncontested for 120 s"); range with n targets.
- AI class cap 0, I, II or III, with the operator's maximum. Server text: "Red's AI class cap is now II (chosen II, operator maximum III)."
- Mind for the side's machines and mind for my own machine: Line, Sentry, Sniper, Skirmisher, Hunter, Rearguard. A Class II core such as the line tank's holds up to two.
- Where I stand: lobby, red room, blue room or pod (`room`, `in_pod`).

**Acts**
- Claim red / blue -> `SIM TEAM red`. Give up slot -> `SIM LEAVE`.
- Unit -> `SIM UNIT heavy_mk1`. Size -> `SIM AI 6`. Mode -> `SIM MODE hold`. Range -> `SIM RANGE 2`.
- AI class -> `SIM AI CLASS II`. Machine mind -> `SIM AI MIND Standard PROFILE Hunter`. My mind -> `SIM MIND Standard PROFILE Sniper, Line`.
- Open pods -> `SIM START`. Then Walk to my room, then Board -> `BOARD`.
- Concede (the lead of the side only) and Abort (any pilot in it) -> **second press**. Only while a match runs.
- Return to the story -> `+ic`.
- Off, with reason: size, mode and class for anyone who does not lead the side; all choices after selection closes; every AI setting on a range.

**States to draw**
- Nobody has claimed: three quick setups (1 v 1, 4 v 4, 6 v 6 hold).
- I lead my side, all choices open.
- I follow: my unit and my mind only.
- Boarding: the next step is "walk to your room and board".
- Match running: my side in full, the other side by pod, callsign and pilot only.
- Match over: result, and "claim a side for a rematch".
- Range: the other side shows targets and cannot be claimed.
- Machines switched off on this server: "AI fill is off on this server."
- A choice refused because the side's computing share is spent.

**Limits**
- For the center the feed does **not** have the mode, the AI class, either mind, who leads, or the last debrief. The server tells them only as text. Mark them as needing a small server change, or show them as "last answer".
- No recorded frame of the center was found. Feed names here come from the server code.
- Drills cannot be flown here. The center shows only their rankings.
- Machines always fly the tank of their pod. The unit choice is for the player alone, so draw no unit picker for them.
- One slot per account, one drone per side. A side needs at least one gun.
- Aboard a ship: no class and no minds. Up to 3 a side in a two-pod bay, 4 in a four-pod bay, never 6. A range has one to that many targets, although today's button always sends 3.

**Open question** Send mode, class, minds and lead in the feed before this board is built? Recommendation: yes. Without it, a player who joins later sees wrong or empty choices.

## Board 17b. Simulator tabs: Drills, Leaderboard, History, Debrief

**What it is for**
The four tabs beside Setup. Drills are short scored runs in the ship's own simulator, made for long flights. The other tabs show how they and past matches went.

**Must show**

Drills (`tournaments[]`, content):

| Drill | Format | Mode | Target time |
|---|---|---|---|
| Belt Gunnery Qualification | 1 v 3, still targets | skirmish | 3:00 |
| Scout Screen Skirmish | 1 v 2, live scouts | skirmish | 4:00 |
| Hold the Ford | 2 v 2, with a wingman | hold | 5:00 |
| Prospector Biped Duel | 1 v 1 | skirmish | 4:00 |

- With each: my best score, rank and medal (`my_best_score`, `my_best_rank`, `my_best_medal`).

Leaderboard (`leaderboard[]`, top 10 of each drill):
- Rank, pilot, ship, ship class, score, medal, time, kills, hits of shots, hull left, outcome, short check code, relay delay. Test data: 1, Ada, Phoenix, Dray, 9850, 1:05, delay 222 IC s.
- Medals for a win: Ace from 10,500, Gold 9,000, Silver 7,500, else Bronze. A draw or a loss gets Bronze from 4,500 and nothing below.

History (`simulator_history`):
- In a ship, the last 10 runs. Recorded: "Drill: Belt Gunnery Qualification", win, 1 m 35 s, 6416; "Custom Skirmish", aborted, 12 s, not scored.
- In the center, the last 20 matches. Recorded: 21, "blue won (blue held the key spot)", hold, 1 v 1, you flew; 41, "aborted (the server restarted)", no replay.

Debrief (`last_debrief`, the ship's last scored drill):
- Drill title, outcome, score, medal, points to the next medal, time, kills, hits of shots, hull left, rank, new best or not, previous best, check code, next drill. No recorded frame found. By the medal table, the recorded 6416 win is Bronze, 1,084 short of Silver.

**Acts**
- Fly -> `SIM DRILL gunnery`. Seats the player at once. Off in the center, while a match runs, or with a wrecked hull.
- Filter by drill; show all ships, this ship, or my best. Client only.
- Replay -> `SIM REPLAY 21`. Center only. Off with the server's reason.
- Refresh -> asks for the history again.
- Fly again, Next drill -> from the debrief.
- Copy result -> clipboard. Share -> fills the chat line and sends nothing.
- Full report (center) -> `SIM REPORT 21`. Comes as text in the log.

**States to draw**
- Drills: none flown yet; some with medals; one suggested as next.
- Leaderboard: no runs yet; me in the table; me outside the top 10.
- History: rows with and without a replay; empty ("No completed runs logged yet."); loading; not at a simulator (the section is null).
- Debrief: new best; not a best; lost; nothing flown yet.
- Under way: the score waits for the relay, with its delay.

**Limits**
- The feed holds one debrief only, and only of a drill. A custom run has a label, an outcome and a time.
- In the center there is no debrief in the feed. The report there is text.
- History sends no news. Open or Refresh must ask again.
- The Format column has no field. Read it from the first word of `summary` ("1v3").
- An aborted or left drill is not scored.
- The server keeps 20 per drill and sends 10. My rank can be 11 to 20 with my row not in the list.
- Everybody shoots at the same skill in a drill, whatever the character's sheet says. Say so once.

**Open question** In the center, does the Debrief tab stay? Recommendation: hide it there and put "Full report" on each History row that the player flew.
