# The other windows: facts for boards 25 to 33

Part of [the brief](README.md). Sample values come from recorded frames of the server or from the content, read at `2198fab05` on 2026-12-29 and checked a second time. Names in `code` are fields of the feeds in [08-panel-feeds.md](../08-panel-feeds.md).

**One rule for time:** the player reads real time first and time of the game in brackets. One day of the game is one real hour.

Notes for all nine boards:
- **Second press** is one shared pattern. The button turns into its own confirm for 8 seconds, then goes back. Only one button waits at a time.
- Lists come from feeds. Each needs the states loading, refused with a reason, empty, and "may be out of date".
- A button that is off shows the server's reason (`..._blocked_text`).
- Samples marked (P) come from `web/screens/parts.json`, the made-up data of the picture tool. All other samples come from the fixtures in `web/src/lib/fixtures`.
- The Content Studio (8 Unity ids, `studio-*`) is staff only: it takes the new look and no new layout.

## Board 25. Mail, people and channels
**Needs:** the terminal shell with tabs, plus one list-and-reader layout for Mail and Channels. Today they are three of eight tabs in one window: PILOTS, MAIL, CHANNELS (then PARTY, LOG/LAW, QUARTERS, TRAVEL, ORDERS).
**Unity ids:** `mail-inbox`, `mail-sent`, `mail-compose`, `channels-list`, `who-list`
**What it is for** Reading and writing in-character mail, talking on channels, seeing who is on. The player opens it with O or from the unread notice.
**Must show**
- Folders with counts (`folders`): inbox 3, 2 unread; sent 2; archive 0 (P). Quota `quota`: 3 of 300.
- Letter rows (`entries`): "Your berth runs out on Friday", from Bob, status `urgent`; "Ore", from Carol, `unread` (P).
- Open letter (`message`): from Alice, to Bob and Carol, "Re: Lunch", "At noon, by the gate." The sender also sees `delivery_text`: "#3: delivered; #4: delivered".
- Channels (`comsys.channels`): Public, 3 unread, logged; Newbie; Traders. Line: Carol, "Since this morning. Mind the patrol at Kirkwood." (P)
- People (`who`): Ann, "Loading ore for Ceres", idle 0; Dee, "Away until the evening", idle about 2 hours (P).

**Acts**
- Read, Delete (one press), Purge trash -> empties the trash for good (second press), Send.
- Page, Mail, Invite -> from a person's row.
- Join, Gag / Ungag, Recall, Members, Send -> on a channel.

**States to draw** inbox with an open letter; writing a letter; empty folder; a channel with unread lines; a gagged channel; no channels joined; nobody else on.
**Limits** No Reply or Forward button exists in Unity; the feed has `reply_to` and the letter shows it. The subject may not contain "/". O steers the ship at the helm.
**Open question** Add a Reply button that fills in the recipient and "Re:"? Recommended: yes, as a plain fill of the boxes. True threading was not checked.

## Board 26. Squad and party
**Needs:** the terminal shell with tabs. One card pattern (title, facts, buttons) serves all of them. Today's tabs: PARTY, LOG/LAW, QUARTERS, TRAVEL, ORDERS.
**Unity ids:** `squad-party`, `squad-party-confirm`, `squad-party-empty`, `squad-quarters`, `squad-relay`, `squad-travel`, `squad-seats`, `squad-law`
**What it is for** Everything the player does with other people: parties, shared homes, seats in an operation, orders between captains.
**Must show**
- Party (`party.parties`): "Wrecking Crew", `forming`, leader Ann, member Bob with role "face", Cid invited. A second party, "Night Shift", is `locked` to a job.
- Invitations (`party.invitations`): "Long Haul" from Eve, with the time left (`expires_utc`).
- Homes (`home.homes`): "Loft", tenants Pat and Rex, 0 of 16 guests; "The Flat", `eviction_pending`; "Attic", under review.
- Journey and watch (`atlas.travel`): watching "Water Tower", holding "Studio Tour Bus".
- Seats (`campaign.seats`): "Ace", pilot of "Tank", `driving`, order "hold the refinery". Muster (`campaign.muster`): 3 slots, 1 vacant.
- Orders (`port.network.envelopes`): "Load the passengers first.", `delivered`. Relay pair `luna_ceres`, `throttled`, "an unpaid berth".
- Log/Law: sale receipts (`law_receipts`), such as 2 strategic ore from Smuggler at Ceres Freeport; the player's notes; the ship's flight recorder.

**Acts**
- Form party, Invite, Set role, Uninvite, Accept, Decline.
- Leave, Disband, Remove a member (second press each).
- Admit, Send away; Move out (second press; it can end the home for everybody).
- Watch, End watch, Intercept, Hold vehicle.
- Accept seat, Activate (second press when the player drives another seat, which is given up for good); Leave seat, Lock roster (second press each). Issue an order, Acknowledge.
- Save note (one press). File report, Delete note (second press each).

**States to draw** in a party you lead; a party you only belong to; no party; an invitation that is off: "That party is full (8 members)."; a waiting second press on Disband.
**Limits** There are no live positions or health of party members in this window's feeds. A locked party cannot change its roster.
**Open question** Eight tabs is a lot. Recommended: two windows, "Social" (board 25) and "Squad" (PARTY, ORDERS, TRAVEL, QUARTERS). LOG/LAW moves to World affairs, beside RECORD.

## Board 27. World affairs, scenes, factions, claims
**Needs:** the terminal shell with tabs. The scene tab wants a layout of its own (turn list, state, acts). Today's tabs: RP SCENE, CONTACTS, FACTIONS, CHRONICLE, RECORD, INTEL & NPC, FIELD & RIGS, BUILD.
**Unity ids:** `world-factions`, `world-factions-dossier`, `world-territory`, `world-isidis`, `world-compliance`, `world-ticket`, `world-scene`, `world-intel`, `world-site-builder`, `world-site-proposal`, `trade-contacts`, `squad-field`
**What it is for** The state of the world and the player's standing in it, and role-play scenes with turns. L opens it. A banner over the 3D view also opens it while a scene runs.
**Must show**
- Scene (`scenes`): "Timestop in The Tap Room", round 1, turn 2, current actor Ann, facilitator Nick. Consent to rewind: 2 agree, 1 disagrees.
- Factions (`port.network.factions`, 15 rows): "Dock Guild", neutral, 6, member. Dossier: title "Agent", receipt +6 "A haul delivered.".
- Isidis operation (`isidis_operation`): holder Freeport; two clocks, "The Concession Review" 6 of 6 and "Hold the Concession" 3 of 6; the stake as a sentence.
- Record: end-user register (`end_user`), "unlisted", fee 2500.00cr. Ticket 1, "Rig lamp", `open`, with its thread.
- Intel (`intel`): "came in from the Concourse", Trent, The Bar, with who saw it.
- Claims (`port.operations.claims`): 1 of 2 held; block C at Ahuna Flank, worked 0 of 50 t; renewal 2000.00cr.

**Acts**
- Start timestop, Next turn, Pause / Resume, Rewind. Leave scene, End scene (second press).
- Register, Pay a fine, Clear mine (second press each). File request, Reply.
- Mark hostile, Open fire -> each opens a field (second press).
- Claim: Renew, Release, Contest, Stake (second press each).
- Site builder: Propose, Answer, Send feedback; Build and Withdraw (second press each).

**States to draw** your turn; somebody else's turn; paused, also after a server restart; no scene; a faction dossier; a claim that cannot be renewed yet, with the server's line.
**Limits** Who voted what goes only to the facilitator and staff; others see counts. The chronicle, the faction clocks and the legal record arrive as text to read, not as rows.
**Open question** Where do claims live? Today they are only in the Ground chart, under CLAIMS. Recommended: the Ground chart is their one home, with a link here and on the rig screen. Rigs move to the rig screens.

## Board 28. Minds: market, workshop, bench, sealing
**Needs:** the terminal shell with tabs. The workshop needs its own layout: library, code editor, results. Today's tabs: MIND MARKET, HOLDINGS & SHIP SEAL, RHAI WORKSHOP, LIVE MIND TRACE. The bench ("Mind Bench") and a second berth form ("Ship Mind") sit in the Works window.
**Unity ids:** `mind-market`, `mind-market-closed`, `mind-buy`, `mind-workshop`, `mind-workshop-draft`, `mind-trace`, `trade-bench`, `trade-mind-berth`
**What it is for** Buying, writing, testing and sealing the script that flies a ship or unit when no person does. It opens with F10 and will open from the Esc menu.
**Must show**
- Listing (`mind.market.rows`): "Drift Kestrel", class II, form `open`, 1250cr, `terms_line` "One seat for 30 IC days plus 7 days of Grace; the license can be resold.", `split_line` with the shares.
- Your quote (`own.quotes`): 1250cr, 240 seconds left. Purchase waiting in escrow (`own.waiting`).
- Holdings (`mind.holdings`): license 41 "Kestrel Line", `grace`, 4 days left, renewal offered; filed mind 7 "Drift Kestrel".
- Workshop: "night watch" and "ore runner" (P). Check result: "contact ahead", 812 operations, no fault (P).
- Bench (`mind.bulk`): run 9, `complete`, 30 games; run 11, `running`. Report: "Win rate 19 of 30: 95% Wilson 45.5 to 78.1%." (P)
- Berth: "No mind is sealed aboard the Passenger Moth. If you lose your link, the house default takes her home."

**Acts**
- Quote, Refresh. Pay quote, Pay renewal, Refund, Decline, Withdraw, List, Offer, Accept, Fork (second press each).
- New copy, Check 6 pictures, Save revision, Rate. File, Update, File a claim (second press each).
- Bench: start a run, Report. Cancel, Forget (second press).
- Seal, Unseal (second press each).

**States to draw** market open with a quote running out; "The mind market is not open here."; an unsaved draft; a check with a fault; Seal off, with the reason "The Passenger Moth carries no core; her drive ROM flies a filed plan and decides nothing."
**Limits** The filing fee is not known: "the server does not say how much that is". Source is at most 32 KiB. The rule "minds only in the simulator center" is about simulator matches; sealing a ship at her berth is a separate thing and stays.
**Open question** Bring the bench and the berth into this window as tabs? Recommended: yes, with five tabs: Market, Holdings, Workshop, Bench, Ship. The live trace becomes part of Workshop.

## Board 29. Options with its comfort settings, and key help
**Needs:** a small layout of its own (a centered card with tabs), which the sign-in screen also opens. Today's tabs: DISPLAY & SCALE, AUDIO MIXER, CAMERA & HUD. Key help is a second window with four cards and the macros.
**Unity ids:** `options-display`, `options-audio`, `options-camera`, `main-key-help`
**What it is for** Client settings, and the list of keys for where the player is.
**Must show**
- Display: window mode, resolution with a custom size, quality, UI scale (slider 75 to 200%; presets 100, 125, 135, 150, 175, 200).
- Sound: mute; master, ambient, and effects volume; test sounds.
- Camera: orbit and zoom speed (50 to 200%), field of view (55, 62, 72, 80 degrees), invert Y.
- Comfort: camera shake (100%, 50%, off), auto-pan, 3D rings, 3D popups.
- HUD density: Standard, Compact, Cinematic (F9).
- Keys in four groups: windows; walking; space flight and docking; rover, arena and replay. Four macros, F5 to F8, each a label and a command such as `+ship`.

**Acts** Apply & save, Use custom, Reset mixer, Reset camera & HUD. Macros: Save, Run, and three presets.
**States to draw** each tab; key help for walking and for combat; a UI scale that the window is too small for.
**Limits** Not found in the client: rebinding keys, a color-blind mode, a text size apart from UI scale, a reduced-motion switch. Do not draw them as working. Keys change with the new combat ruling: today 1 to 4 are the throttle, and in future 1 to 3 are the guns.
**Open question** The canvas may never fall below 1600x900 units, so high scales do not fit small windows. Recommended: show such a step as off, with "needs a larger window". Also give comfort its own tab.

## Board 30. Sign-in and character choice, session ended, reconnect
**Needs:** a layout of its own, full screen, outside the HUD. Reconnect is only a banner inside the shared frame.
**Unity ids:** `login`, `login-refused`, `login-register`, `characters`, `main-disconnected`. Reconnect has no id yet.
**What it is for** The first screen, and where the player lands when the server ends the session.
**Must show**
- Server address (default `https://dev1.conclav.io`), account, password, character name (only needed for a new account).
- Avatar choice of six: Trooper (M), Trooper (F), Street Fighter (M), Street Fighter (F), Astra, Celeste.
- Character list, one button for each: Ann, Bix, Corva (sample of the picture tool).
- One status line. Client build number. Update banner with progress.

**Acts** Log in. Register account. Enter world as (name). Back to login. Update now, Later. Display / Options.
**States to draw**
- Signing in ("Loading server pack cache...", then attaching).
- Refused: "invalid account or password".
- Register without a character name.
- Session ended: "Somebody signed in with this character elsewhere."
- Reconnecting, inside the HUD: today only a badge. The client tries after 0.5, 1, 2, 5, then every 15 seconds, or after 60 seconds when the server asks for a pause.
- Disconnected: a command typed then is not sent, and only a log line says so.

**Limits** The password box is cleared after each try. An account with one character skips the list. Not found: password reset, making a second character, a character preview with details.
**Open question** "Change character" is planned for the Esc menu, but no such act exists today. Recommended: draw it as a return to the character list, with a confirm. It needs client work.

## Board 31. Nav directory of rooms, people and operations
**Needs:** the terminal shell with tabs, as plain lists. Today's tabs: DECK DIRECTORY (3D TRAIL), ROOM CAST & PRESENCE, ACTIVE OPS & ORDERS.
**Unity ids:** `directory-decks`, `directory-people`, `directory-operations`
**What it is for** Finding a room or a person and walking there. N opens it.
**Must show**
- Rooms from the station pack: Exchange Hall, Freeport Concourse, Registry & Co-op Desk, The Slack Line. Each with floor, kind, "here" or its distance in rooms, and the quest mark. The quest room comes first.
- Aboard a ship: her compartments, in the same way.
- People in the room (`contents`, `tacsim.marks`): Yusra "Ma" Petrossian, quest available; Nadia Okafor-Sato, "Seeking paid passage to Stickney Yards"; Ilya Mendes, for hire; other players.
- Operations: tracked quest and its next step, the active trail, the sailing plan.

**Acts** Trail -> draws a path on the floor. Walk -> walks there; any movement key ends it. Target, Look, Talk (opens the quest talk when there is one; otherwise it starts a line in the chat). Who online.
**States to draw** station rooms with one quest room; ship decks; people with several marks; an empty room; a running trail (banner with Walk / Stop).
**Limits** Rooms that cannot be reached are left out of the list. N scans in arena combat, so it is no window key there. Draw no key caps on exits. During a fight this window changes to sectors and contacts today.
**Open question** Drop the third tab, since the Journal will hold quests, charters and filed plans? Recommended: yes. Drop the fight variants too, as the fight screens show the contacts.

## Board 32. Ground survey chart
**Needs:** a layout of its own: map at the left, site list and site card at the right. It is a sibling of the Solar chart, so use the same frame.
**Unity ids:** `quarry-ground`, `quarry-claims`
**What it is for** Choosing where to mine on a body, and minding claims. It opens with G, from the Map window, or from the Esc menu.
**Must show**
- Survey map (`body.ground`): 56 by 28 cells, four ore families, legend barren / lean / fair / rich, sites by letter, "you" marker.
- Sites (`ground.sites`, 6 in the recorded frame): Ahuna Flank, 10.5 S 316.2 E, "16 open", "metals fair, volatiles rich, carbon feedstock lean, strategic elements barren", "Your readings: none."; Freeport Commons, "16 commons".
- Passage: about 4 real minutes with a full hold, burn 1 t (`passage_ic_secs` 5610). The server text says "passage 1 h 33 min", which is time of the game.
- About the site (`about`): kind, a sentence, and why to go.
- Claims: block C at Ahuna Flank, worked 0 of 50 t; stake 4000.00cr, renewal 2000.00cr; other holders, such as Occator Water & Propellant.
- Quest mark on the site the quest names. Port bids for the ore of the chosen family.

**Acts** Family tabs. Filters: All, Open, Rich, My claims. Plan passage, Open sailing plan. Undock to site (second press; nobody can call her back). Queue depart, Renew, Release, Contest, Stake (second press each).
**States to draw** a site picked with no readings; with your own readings; the claims pane; lapsing or not renewable; a dark site; no answer yet.
**Limits** The frame has one passage figure for each site: at her own load or with a full hold (`passage_loaded` says which). Never show an empty-ship figure. Commons blocks cannot be staked.
**Open question** Today's chart has "PLAN BEST", "BEST WASH" and a [BEST] tag. The ruling says that no run is marked best. Recommended: remove all three. Keep "by yield" only as a sort that the player picks.

## Board 33. Vehicle bay window
**Needs:** no layout of its own. It is the generic detail window: title, short text, a column of buttons. Draw it as one state of that board, with two rig rows.
**Unity ids:** none. `screens.json` has `vehicle-bay` for the web only; for Unity it says "part of quarry-site here".
**What it is for** The player walks up to a rig in the bay of a Dray-P and presses E. From here they send the rig out.
**Must show**
- Two slots (`port.operations.rigs.bay`): slot 1, OWP-TV-01, yours; slot 2, empty.
- For each rig: charge 100% (`charge_pct`), hopper 0 of 12 t (`hopper_kg`, `hopper_capacity_kg`), posture `return`, lease time left, and what it is doing now with its time left.
- Where the ship is: on the pad at Ahuna Flank, or at a berth.
- The quest's next act, when it is about this rig.

**Acts**
- On a pad: Launch down stern ramp (one press; it takes 300 IC seconds). Recover rig.
- At a berth: Buy license, 2500.00cr (second press). Lease rig is off here, with the reason "Occator's rigs are leased at the Exchange Hall in Ceres Freeport." and a route there.
- Ground chart. Return to hold.
- Board cab, off with its reason: "Unit must be in the selected carrier's actual vehicle bay."

**States to draw** on a pad with a rig ready; a rig out, or busy; at a berth with an empty bay; ore aboard and the quest ready to hand in.
**Limits** Launch works only on a landing pad. A lease needs a license and a berth at Ceres Freeport. The ship lifts only with every rig in the bay and every hopper empty. Today the window does not list charge, hopper or slot 2; the data is in the feed.
**Open question** Merge it with the "DRAY-P RIG BAY" list of the World window (FIELD & RIGS)? Recommended: yes. One rig row serves both, and that tab goes away.
