# The helm: facts for boards 18 to 24

Part of [the brief](README.md). Sample values come from recorded frames of the server or from the content, read at `2198fab05` on 2026-12-29 and checked a second time. Names in `code` are fields of the feeds in [08-panel-feeds.md](../08-panel-feeds.md).

**One rule for time:** the player reads real time first and time of the game in brackets. One day of the game is one real hour.

**Read first: facts for all seven boards**
- One feed drives the helm: `space.cockpit`. Its `mode` is one of `docked` (also on a pad), `passage`, `free_flight`, `cluster`, `bubble` (an encounter), `adrift` (a wreck). The board follows the mode. The player picks no mode.
- `orders[]` has one row for each order that makes sense now. No row: draw no button. `can_give: false`: draw the button off, with the sentence from `order_refusals`. `can_give: null`: draw it off with "The server did not say whether you can."
- Acts marked "second press" ask on the button itself. The wait lasts 8 seconds. The sentence shown is the server list's own, for example "takes her out now, and nobody can call her back".

**Bridge keys already taken (web, terminal and Unity share them)**

| Keys | At the helm | While docking by hand |
|---|---|---|
| Space, F1 | fire the lasers | - |
| T, F2 | launch torpedoes | - |
| F, F3 | fire the railguns | F: close slower |
| G | fire everything that is ready | - |
| R | scan | close faster |
| P | point defense: auto or manual | - |
| K | next emissions posture | - |
| X | cut the thrust | dampeners on or off |
| U | leave the corridor for free flight | - |
| O / B | point her along / against her course | - |
| J | point her at the lock | - |
| H | match speed with the rock or the lock | - |
| Y | approach the rock or a locked derelict, or intercept the lock | - |
| Tab, Shift+Tab | lock the next / previous contact | - |
| V, Z, =, - | next view, zoom step, zoom in, zoom out | - |
| , or A; . or D | turn the holotank left / right | A, D: slide left / right |
| W, S | throttle up / down while she is flown by hand, in an encounter or in free flight; nothing on a passage, on autopilot, beside a rock, or while guidance steers her at the lock | slide up / down |
| Arrows | no order, on purpose | turn her nose |
| Q, E | no order, on purpose | roll left / right |
| C | no order, on purpose (in Unity it opens the character window) | - |
| Backspace | - | break off the docking |

- Unity also has: 1-9 for the numbered action bar, F5-F8 for the player's macros, F9 hide HUD, F11 full screen, F12 report a bug, `?` the key list, Ctrl+K the command palette, Enter for chat.
- M, C, I, N and L open their windows at the helm. G, O and J do not, because they steer or fire. So print no key cap on Journal and Social there. While docking, none of those windows opens by key.

---

## Board 18. On the pad and at a berth
**What it is for** The captain sits at the helm and the ship is not flying. She is docked at a port, or settled on the pad of a mining site. The board says where she is, what she still needs, and what to do next. The tour passes the pad, so every new player sees it.

**Must show**
- Where she is: "Docked at Ceres Freeport" or "Settled on the pad at Ahuna Flank" (`port.trade ship.berth_state` is `docked` or `settled`, with `port_name`).
- The ship: Salt Moth, class Dray; on a site the class is Dray-P (`ship.hull_name`, `ship.class`).
- Hold: 3 of 100 t, metal concentrate (`ship.stowage.items[].total_mass_kg` 3000, `cargo_limit_kg` 100000).
- Tank: 0 of 80 t. Provisions: 0 of 120 days (`tank_kg`, `tank_limit_kg`, `stores_days`, `stores_limit_days`).
- The next trip, ready: Passenger Moth, Stickney Yards to Ceres Freeport, "Fuel 108/52 t · Provisions 146/10 d", 4.1 IC days, about 4h 03m real (`port.passage` `tank_t`, `tank_needed_t`, `stores_crew_days`, `crew_days`, `total_ic_secs` 350778).
- The next trip, not ready: Dry Heron to Ahuna Flank, tank 0 of 2 t needed, "2 t short", provisions "2 d short" (`tank_short_t`, `stores_short_crew_days`). A site counts the way home too (`home_leg`).
- On a pad only: "Rig 1: (146, 178), charge 95 %, hopper empty." and "Hold: 86 t of room unreserved." (`site.map` `rigs[].line`, `hold.line`).
- On a pad only: "ON A PAD: LOCK SEALED" and "You are on the pad at Ahuna Flank. The crew stays aboard. Work the rig from the vehicle bay."
- On a pad with a mining quest: one next step, one press. Labels in the client: Launch and Scan, Scan Site, Sound Pockets, Drive On and Scan, Drive On and Sound, Drive to (ore), Mine (ore), Recover Rig, Fly Home, Fly Home for a Rig.

**Acts**
- Next pad step (the label above) -> gives that rig order. While a rig works there is no button, only the rig's line.
- Go to Vehicle Bay -> walks there.
- Sailing Plan -> opens the sailing window.
- Depart / Undock -> leaves now. Second press. Off with the server's reason, such as "You undock from aboard the Dry Heron."
- Step Ashore -> at a berth only, never on a pad.
- Resupply Ashore -> at a berth, when tank or provisions are short.
- Stand Up -> leaves the helm. Bridge Holo -> changes the view.

**States to draw**
- On the pad, a rig is waiting: one large next step.
- On the pad, a rig is at work: its line counts, nothing to press.
- On the pad, the work is done: Recover Rig, then Fly Home.
- At a berth, ready to leave. At a berth, fuel or provisions short.
- On the pad with no rig: "No rig aboard. Lease one in the Exchange Hall at Ceres."
- At a berth, no destination chosen yet.

**Limits**
- Nobody walks out on a pad. Draw no airlock act there.
- Fly Home sends a plan for the way home; the departure is its own act.
- No shop at a pad. Fuel cannot be bought there from this board.
- Keys: only the shared bridge keys and the 1-9 action bar.

**Open question** Does the pad panel replace the voyage panel, or sit above it? Recommendation: the same panel with a "pad" state, so the captain always looks in one place.

---

## Board 20. Customs picket: hailed, submit or run, pending
**What it is for** A customs ship stops the player on the Kirkwood approach and hails. The player must slow down and submit, or run. Any trader on that lane can meet it, so this board comes before the fight board.

**Must show**
- The hail: "Republic Customs Corvette: Heave-to under 10 m/s ... and run +helm/submit for Freeport Registry manifest & claim inspection." `picket.hailed` is true.
- The banner words in the client: "Customs hails: heave to under 10 m/s and submit for inspection."
- Speed against the corvette, against the 10 m/s limit. It can be worked out from the two speeds in `space.holotank contacts[]`. No recorded frame of a customs stop exists, so a sample speed was not found.
- Distance to the corvette, against the 35 km line. Past it, going uncleared counts as a run. She starts about 6 km away.
- What each answer costs, before the press. Submit: lawful cargo is cleared. Strategic ore without a license and a claim is fined 500 cr a tonne, at least 1,000 cr, and the player keeps the ore. If the account cannot pay, that ore is taken.
- Run: the corvette turns hostile, and it costs 10 points of standing with the power that holds the approach. From neutral, one run is enough for the Freeport to refuse the player's strategic ore at Ceres and to bar a prospecting license.
- A transit duty can be added on a laden ship. The reply names it.
- `picket.pending`: null, "submit" or "run".

**Acts**
- Cut Thrust -> `+helm/thrust 0`, key X. It stops the burn. It does not remove speed that is already there.
- Brake -> burns against her course; the way to get under 10 m/s.
- Submit -> `+helm/submit`. Off with its reason: "Must heave-to under 10.0 m/s relative speed ... (current relative speed N m/s)."
- Run -> `+helm/run`. Second press.
- Both answers are off while pending: "Republic Customs is still recording its last ruling on this ship; wait for it."

**States to draw**
- Hailed, too fast: Submit off with the reason, Brake as the main act.
- Hailed, slow enough: Submit is the main act.
- Submit pending: "Inspection ordered: hold your heave-to for the ruling."
- Cleared: "customs clearance granted", then "The customs picket no longer holds the ship."
- Fined and cleared. Ore taken and cleared. A fine that cannot be collected: not cleared, submit again.
- Run pending: "Run ordered: the corvette is logging it." Then the corvette is hostile and board 21 takes over.
- The ruling failed: "nothing is settled and she is not cleared. Heave to and run +helm/submit again."

**Limits**
- Two steps always: the order, then the ruling a moment later. Do not show "cleared" on the press.
- A raider can wait in the same place. If the ship's sensors do not hold it, the board must not hint at it.
- An interdictor is another ship and no customs. It has no Submit and no Run (`picket.hailed` stays false). Slow down under 10 m/s against it and it stands down.
- A player without the movement channel sees both answers off, with the reason.
- No key exists for Submit or Run. Do not invent one.

**Open question** Should the callout list the ore customs would object to before the player answers? No feed field for it was found. Recommendation: show the rule in words now, and ask for a server field later.

---

## Board 21. An encounter in space
**What it is for** Another ship meets hers at a waypoint. The passage waits and an encounter opens on the real clock, one second for one second. Each of the six bridge stations sees and may do a part.

**Must show**
- Contacts: "Interdictor Picket", hostile, locked, 17.3 km (`contacts[]`, `fire.lock.range_m` 17273). Relations in recorded frames: own, friend, neutral, hostile, derelict.
- The lock: name, distance, and which band of her hull faces the player: rear (`fire.lock.facet`; five bands: front, left, right, rear, top).
- Torpedo alarm: TORP-1 and TORP-2, hostile, 5 seconds away (`contacts[].tti_s`).
- Mounts (`fire.mounts[]`): laser_dorsal, laser, offense, ready, 20 a pulse; laser_ventral the same; pdc_dorsal and pdc_ventral, point defense, 2,000 rounds, ready. **This is the main picture**: a Dray or Dray-P has 2 lasers, 2 point-defense mounts and 4 decoys, and no torpedoes and no spinal gun, so T and F are off with "she carries none". A corvette is the second picture (test data: spinal gun 4 of 8 rounds, torpedo tubes 8 of 8).
- What holds a mount back: ready, seconds left, empty, down, too hot, past reach.
- The ship: hull 91% (`hull_pct`), heat 0% (`heat_permille`), reaction mass 3,000 kg (`propellant_kg`), decoys 4 (`decoys_remaining`), posture COMBAT (`emcon`), point defense MAN (`pdc_mode`), speed 25 m/s (`speed_mps`).
- Damaged systems: radiator and drive (`damaged_subsystems`), with seconds left on a patch (`patches[]`).
- The shot log, up to 12 rows, in its own words: "Interdictor Picket launched 2 torpedoes at your ship." "A railgun round hit your ship in the drive section." (`combat[].text`)
- The player's seat: tactical (`bridge.seat`).

**Acts**
- Fire lasers (Space), torpedoes (T), railguns (F), everything ready (G). Off with a reason: "No torpedo left her tubes: she carries none."
- One laser at a time: switch between offense and defense. Point defense auto or manual (P). Torpedoes per salvo: 1, 2 or 4.
- Scan (R), next contact (Tab), clear the lock, hail.
- Point at the lock (J), along her course (O), against it (B), match speed (H), intercept (Y), roll by 90 degrees, thrust ahead, brake, cut (X), dodge port, starboard, up, down.
- Repair: a patch takes 30 real seconds, one system at a time. Coolant: spends 250 kg of reaction mass and lowers heat by 45%. Decoy: draws torpedoes for 15 seconds, one at a time.
- Posture: ghost, passive, standard, combat (K). Two presets: Battle and Silent.
- Take or leave a seat.
- None of these asks for a second press today.

**States to draw**
- Torpedoes coming in: seconds, with point defense, decoy and dodge beside the count.
- A hostile is locked and the mounts are ready.
- Contacts, but no lock.
- A seat that may not steer (recorded): the steering block is off with "Your bridge station (tactical) does not control the movement channel."
- Everybody aboard lost the link: the drive is cut for five minutes, then a backup mind has the helm. On her way to a belt or a body, or at one, she waits there instead. It may submit to customs and pay the fine. The player comes back to a changed ship.
- Damage and a patch in hand. Too hot. Magazine empty.
- An interdictor hails: slow down under 10 m/s and she stands down, once. Fire on her afterwards and she is hostile for good.
- The other ship is disabled: approach, then dock by hand.
- The player's ship is disabled: board 19, wreck.

**Limits**
- Seats and what they control: command, all; helm, movement; tactical, sensors and guns; ew, sensors; engineering, damage control; flight ops, drones. Only the captain or command assigns seats.
- No chance to hit exists, so show none. The log never says that a round missed. A crew that is hit by a railgun is not told who fired.
- No Decouple in an encounter. Repair holds only until the fight ends.
- Of another ship, the crew reads only that she was hit.
- The frames write "offence" and "point_defence"; print US spelling.

**Ruled** W and S step the throttle (0, 35, 70, 100%) while she is flown by hand, and do nothing while the autopilot flies her or guidance steers her at the lock. Print W and S on the throttle, and Space, T and F on the mount rows. 1 to 9 stay the action bar.

---

## Board 22. Docking by hand with its five gates
**What it is for** The player flies the last two meters to a docking collar by hand. In practice this is for a disabled ship after a fight, so that it can be towed. A ship on a normal passage docks by herself.

**Must show**
- The target: "Stickney Yards", a station, in the recorded frame (`target_label`, `target_kind`). For a wreck the kind is `ship`.
- Time: 60 seconds left (`seconds_left`).
- Gates green: 0 of 5 (`gates_green`), each with its live value beside its limit:

| Gate | Limit | Recorded start |
|---|---|---|
| LAT, off the line | 250 mm each way, sliding 300 mm/s or less | -420 mm and -420 mm (`dx_mm`, `dy_mm`) |
| ATT, nose | 2 degrees, turning 0.5 degrees a second or less | 2.9 and 2.5 degrees (`pitch_mdeg`, `yaw_mdeg`) |
| ROLL | 3 degrees, same turning limit | 4.1 degrees (`roll_mdeg`) |
| CLOS, closing speed | 100 to 800 mm/s | 0 mm/s (`vz_mmps`) |
| RNG, range | 500 mm or less | 2,100 mm (`dz_mm`) |

- One line that says what to fix now. The client's words: "BRAKE CLOSURE [F]", "CENTER LATERAL [W/A/S/D]", "ALIGN ATTITUDE [ARROWS]", "LEVEL ROLL [Q/E]", "ADD CLOSURE [R]", "READY FOR CAPTURE!".
- A cross-hair picture: offset, tilt and roll in one view. The numbers support it.
- Whether the dampeners are on (`dampeners` true).

**Acts**
- Brake (F) -> closes slower. Dampeners (X) -> on or off. Assist -> on or off, no key; it starts off.
- Abort (Backspace) -> ends the attempt.
- Slide, turn, roll and close with the held keys from the table at the top.
- After a clamp on a wreck: Tow (board 24).

**States to draw**
- Start: no gate green, 60 seconds.
- Closing too fast: "OVER-SPEED CLOSURE - BRAKE [F]"; near the collar "COLLAR SCRAPE RISK - BRAKE [F]".
- All five green: capture ready.
- Clamped, on a wreck: one minute to attach the line, or the collar lets go.
- Bounced: "Hard collar bounce", and the front armor loses 15 points, more when faster.
- Time over: the approach breaks off. The player may start again.
- The run is flown and the server checks it: nothing left to press.

**Limits**
- All five must be true at the same moment. A gate can turn back to amber.
- It opens only within 500 m and at 15 m/s or less. It is refused while a hostile ship still works, or while a torpedo flies.
- From a passage to a port, those limits hold only for about the last real second (my reading of the check). Do not offer "Dock by hand" as a normal way to arrive, even though the `+helm/dock` row says yes.
- The player's own drive is off meanwhile. Every other ship keeps flying.
- The window keys do not work here. The picture must not need them.

**Open question** Which target should the main picture show? Recommendation: a wreck. Show the station as a small second picture.

---

## Board 23. Belt mining
**What it is for** The ship floats beside three rocks in an orbital cluster. The player looks at the rocks, matches speed with one, and cuts ore into the hold. It is the space twin of the rig on a mining site.

**Must show**
- The place: Pallas Inclined Belt, zone frontier (`mining.cluster_label`, `mining.zone`).
- A table of three rocks (`space.holotank contacts[]`, kind `rock`):

| Rock | Type | Can hold | Reserve | Held by | Away |
|---|---|---|---|---|---|
| A | S-TYPE | metals | not known yet | pallas_syndicate | 2.6 km |
| B | M-TYPE | metals, strategic elements | not known yet | pallas_syndicate | 4.9 km |
| C | S-TYPE | metals | not known yet | no holder read yet | 3.2 km |

- Reserve is null until the player pings or matches that rock (`reserves_t`, `pinged`). A recorded frame with a known reserve was not found.
- Holder words: open, commons, held, yours (`tenure_kind`, `tenure_holder`, `tenure_expires_ic`, `contestable`). Null means "not read yet".
- Matched rock and the rock being approached (`matched_rock`, `approaching_rock`, both null in the frame).
- The laser: rock, ore, tonnes, when it is done (`mining.laser` with `rock`, `family`, `yield_t`, `due_ic`). A cycle is 60 IC seconds and 4 t.
- Drones: 0 of 4 out, 4 free (`active_drones`, `max_drones`, `free_drone_slots`). A drone carries 4 t and is gone about a minute.
- Hold: room for 86 t in all (`hold_capacity_t`).
- Mining bloom 0% (`bloom_permille`). It is its own bar, not the ship's heat, and coolant does not lower it.
- The license, with its reason when missing.

**Acts**
- Ping -> reads one rock or all. Approach (Y) -> closes to 600 m. Match (H) -> within 2,000 m.
- Mining Laser -> one cycle, with a choice of ore when the rock has two.
- Drones, 1 to 4 -> only from 250 m or farther; Approach again backs off to 600 m.
- Stake -> a 168-day claim on an open, pinged rock. It asks for no second press today.
- Contest -> second press. Only when `contestable` is true.
- Buy a license, 2500.00cr -> second press. When it is missing: "Mining needs a prospecting license: +license/buy takes the Freeport Registry's, from anywhere."
- Autopilot to a port -> second press; it takes fuel and provisions at once.

**States to draw**
- Arrived, nothing pinged (the recorded frame).
- No license: Stake, Contest, Laser and Drones off with one shared reason.
- Closing in: "CLOSING TO 2000m COLLAR", then "IN COLLAR (≤2000m) · MATCH VELOCITY".
- Matched: "VELOCITY MATCHED · READY TO EXTRACT".
- Laser running, drones out: Approach is off, and so is Match on another rock.
- Rock worked out. Hold full. Drone home empty.

**Limits**
- The laser and the drones need a Dray-P (`is_prospector`). Ceres Halo is common ground: nobody can stake it.
- One laser cycle at a time. Leaving with drones out loses them.
- Today's labels BEST ASSAY and "Best Return" must go: no run is marked best. Show the facts and let the captain choose.
- Do not print `pallas_syndicate` raw; the design needs a readable name.

**Open question** Should Stake ask for a second press? No fee for it was found, but it files a real claim. Recommendation: yes, like staking on the ground.

---

## Board 24. Free flight and towing
**What it is for** The ship has left the corridor and flies on her own speed. The player gets here by Decouple, mostly to change course or to bring in a wreck. It is rare and can strand a ship.

**Must show**
- "In free flight" (`berth_state` is `free_flight`, `mode` is `free_flight`).
- Her heading and her course as two marks: `yaw_deg`, `pitch_deg`, and `prograde_bearing_deg`, `prograde_pitch_deg`. A heading tape is honest here. It is false on a passage and at a cluster.
- Speed, throttle, reaction mass and what speed change is left (`speed_mps`, `thrust_permille`, `propellant_kg`, `delta_v_mps`).
- Guidance mode (`bridge.guidance`): manual, prograde, retrograde, radial in, radial out, normal, anti-normal, intercept, match.
- Where she flies by herself (`bridge.autopilot`), or "nobody steers: she coasts".
- After decoupling: how many tonnes of the fuel for the old passage count toward the next one. The reply says it, and `+helm/status` repeats it; it is no field of `space.cockpit`.
- The tow: name of the wreck (`tow.name`), or the wreck in the collar (`clamp.name`). Both are null in every recorded frame. The feed document's example name is "Drifter".
- No recorded frame of free flight exists. The other samples were not found.

**Acts**
- Autopilot to a port or belt -> second press: "sets out on the passage, and takes its fuel and stores now". The way out of this state, so make it the main act.
- Guidance: Prograde, Retrograde, Intercept, Match. Off without a lock.
- Short burns: ahead, brake, port, starboard, up, down. The buttons ask for 5 m/s² over 10 IC seconds.
- Throttle 0, 35, 70, 100%, one step up or down with W and S. Off, without a key cap, while the autopilot flies her. Hail a port.
- Decouple itself (key U, on a passage) -> second press: "takes her off her passage, and the course must be set again".
- Tow (from a clamp) -> attaches the line and files the salvage claim. Release -> second press: "lets the tow go".

**States to draw**
- Just decoupled, coasting, with Autopilot as the main act.
- Flying by herself to a port.
- Under tow: the wreck's name, and that she now weighs more.
- Guidance on: prograde or match.
- The warning before a bad decouple: "She cannot stop at any port from here: ... She would drift." It needs the longer order, `+helm/decouple go`.
- Low on reaction mass: a burn into the return reserve is refused.

**Limits**
- No "return to the corridor" exists. No "hold station" exists: `+helm/station` gives out bridge seats.
- **The throttle holds until it is changed**, as in an encounter. It ends by itself before it goes into the fuel for the way home, and the bridge gets one line: "The throttle is at 0: she has come to her return reserve, which takes her to Stickney Yards." Draw that state. The short burns (ahead, brake, port and so on) still end by themselves.
- She burns along the way that she was turned when the throttle was set. Turning her does not turn the burn. W burns ahead. S eases off the burn she makes, whichever way it goes, so it does not turn a brake round.
- Steering in small steps does not bring a ship to a port in practice. Autopilot does.
- A tow takes a wreck of at most twice the ship's own dry mass. A clamp without a line lets go after a minute.
- Releasing a wreck before a port ends the player's custody and withdraws the claim.

**Open question** How visible should Decouple be on a quiet passage? Recommendation: in the Ops fold, never beside the arrival time, with both warnings kept.

---

## Board 19. The voyage panel: coast, arrival, held, wreck
**What it is for** One panel that follows a voyage from clearance to berth. On a long haul it is on screen for hours, so it must be calm and exact. Distance is the gameplay: the full time is always shown.

**Must show**
- The line, in the words all three clients share: "Under way for Stickney Yards · leg 1 of 2 · arrives in 04:08:00" (calculated: 4.1 days of the game are about 4 h 8 min) (`port.trade ship.voyage`: `destination`, `leg`, `legs`, `eta_real_seconds`).
- The drive line: "Burn, drive off in 1h 08m", "Coast, brakes in 2h 46m", "Brake". Without a coast: "Burn, turns in 48m".
- A bar cut into phases (`voyage.phases[]`, `kind` and `until_ic_secs`). Shared samples, at 24 game seconds a real second:

| Voyage | Phases, as shares of the bar | Real time |
|---|---|---|
| 8 h with a coast | burn 15%, coast 69%, brake 15% (ends 105988, 585212, 691200) | 1h 13m, 5h 32m, 1h 13m |
| Bare flight | burn 50%, brake 50% (140351, 280702) | 3h 15m in all |
| Two legs | burn 10%, brake 10%, burn 30%, coast 20%, brake 30% (40000, 80000, 200000, 280000, 400000) | 4h 37m in all |

- A thriftier 8-hour trip, Ceres to Stickney on 9 t, coasts for 636314 of 691200 IC seconds: 92% of the way. The burn must stay visible at 4% of the bar.
- The legs: "Leg 1 to Kirkwood: passed", "Leg 2 to Pallas Gate: arrives in 01:40" (`port.fleet voyage.legs[]`).
- Speed and throttle (`speed_mps`, `thrust_permille`). Speed grows to the middle of a leg and is 0 on a hop on one body. A recorded passage speed was not found.
- Posture, hull, heat, decoys.
- An alert line for an encounter: "Contact: the ship is in an encounter."

**Acts**
- Under way: Market Prep -> opens the exchange, to plan the next trade. Walk to Sim Bay. Orbital View / Bridge View. Posture. Ops -> opens the rest, with Decouple (second press).
- Arrived: Step Ashore, Cargo / Bids.
- Held and wrecked: no act that moves the ship.

**States to draw**
- Coasting on a long haul: drive off, the brake point marked, hours left. This is the main picture.
- Burning. Braking for the last time. A two-leg route.
- Cleared: "Cleared for Stickney Yards".
- Due: "due now". Never a time below zero.
- Arrived: "ARRIVED · Docked at (port)", with what is aboard to sell. On a site: "Settled on the pad at Ahuna Flank", then board 18.
- Held: "Held at Ceres Freeport, cleared for Stickney Yards" and "The Salt Moth's clearance for Stickney Yards is held: the passage cannot begin yet. Staff have been told." (`is_held`, `voyage.pending.held_text`; the second line is the server's template with sample names put in).
- Wreck: "HULL WRECKED", mode `adrift`; "Her passage stopped: carrier hull disabled into an open-epoch derelict"; "She goes no further until she is towed in or staff place her."; "Damage: drive destroyed, hull 250/600."; leg 1 passed, leg 2 not reached.
- No plan of her own (`phases` null): time only, no phase marks. No time told: "arrival time unknown".

**Limits**
- No pause, no speed-up, no turning back, no change of throttle on a passage. No Hold Station.
- No heading and no heading tape: on a passage `yaw_deg` is the bearing of a planet, not her course.
- Show no Dock button here: the arrival is automatic (see board 22).
- After an encounter the arrival moves back. Say so; do not hide it.
- A player without a station sees the voyage but not guidance or autopilot.

**Open question** Which clock leads on a long haul: time left or the hour of arrival? Recommendation: both, with time left larger and the hour on the player's own clock beside it. The server's words use UTC; the client already prints the player's own hour with UTC in brackets.
