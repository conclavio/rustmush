# 10 — Looks for the design round

What the pictures of the screens ([09](09-screens.md)) show and what is left for the design round: how dense a window is,
what comes first, and what two people would solve in two ways. Each point has the id of its screen. What was plainly
broken is mended already.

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
