# 07 — The Unity client

**Written 2026-12-21, from the code at `b0340b3b4`.** The Unity client is the 3D client. It shows the
same game as the web client and the TUI, with stations the player walks through, a bridge, and a
cockpit. It has no rules of its own and no offline mode: the server decides everything, and the client
draws what the server sends.

This page says what the client is and how to work on it. What a player types is in
[the help](../help/), and the keys are in the client's own F1 window. The survey behind the figures here
is [doc 53, §3.11 and §3.12](../design/53-clients-and-studio-retrospective.md#311-the-unity-studio-and-the-web-to-unity-mirror).

| | |
|---|---|
| Source | `unity/Assets/_TacSim/`; the scripts are under `Scripts/Runtime`, `Scripts/Editor` and `Scripts/Tests` |
| Engine | Unity `6000.6.7f1`, Universal Render Pipeline |
| Set-up notes | [`unity/Assets/_TacSim/README.md`](../../unity/Assets/_TacSim/README.md) |
| CI | the `unity` job in `.github/workflows/ci.yml` |

## How it connects

The client is an ordinary player connection. It uses the web server's doors, and it needs no port or
protocol of its own.

1. **Log in.** `MushAuthClient` posts to `/api/auth/login` or `/api/auth/register` and gets a token and
   the list of characters. A release build refuses to log in over plain HTTP unless the server is on
   the same machine.
2. **Open the socket.** `MushWsClient` opens `/ws?char=<key>` with the subprotocol
   `rustmush.v1.<token>`, and sends its capabilities.
3. **Fetch the content.** `TacSimContentSync` asks the `tacsim.content` feed for the packs it lacks,
   checks each by its SHA-256, and caches them. The feed sends only what a player may see. A
   standalone build carries a set of fallback packs for a first run.
4. **Play.** The panels read the server's feeds. The buttons send the same commands a player types.

**When the line drops**, the client reconnects with `resume=<last sequence>` and the server sends what
was missed. It waits 0.5, 1, 2, 5 and then 15 seconds between tries. Close code 4401 ends the session,
and 4429 makes it wait a minute.

**The server address** comes from `--server <url>` on the command line, or from the login screen.

## Windows and desks

`TacSimHudController.cs` owns the HUD, the command line and most of the keys. Each window is one class
in `Scripts/Runtime/UI`.

| Key | Window | Class |
|---|---|---|
| Ctrl+K | command palette | `TacSimCommandPalette` |
| C | pilot, ship and unit sheet | `TacSimCharacterSheet` |
| I | cargo and inventory | `TacSimInventoryModal` |
| M | solar chart and sailing plan | `TacSimSolarSystemMap` |
| G | ground survey chart | `TacSimGroundChartModal` |
| N | directory of rooms, people and operations | `TacSimOpsDirectory` |
| J | quests, passages, surveys and claims | `TacSimQuestJournal` |
| O | who is on, mail, channels, squad | `TacSimSocialAndMailModal` |
| L | scenes, contacts, factions, territory | `TacSimSceneAndIntelModal` |
| F1 or ? | keys, and four command macros for F5 to F8 | `TacSimKeybindHelp` |
| F9, F11 | hide the HUD; full screen | `TacSimDisplayOptions` |
| F10 | mind market, holdings, workshop and live trace | `TacSimMindTerminal` |
| F12 | report a bug, with a screenshot | `TacSimBugReportModal` |
| Shift+F8 | Content Studio, for staff | `TacSimContentStudioModal` |
| PageUp, PageDown | scroll the chat, as the mouse wheel does | `TacSimCommsLog` |

**The panel bar** (`TacSimPanelBar`) stands at the top right, also while a window is open. It has the state of the
connection, a word for each window with the cap of its key, a Bug button and the menu. A key has its cap only where it
does that on the screen where the player is, and `IsKeyLive` is the one place that says so. The picture tool and the
tests press these buttons by their names in the scene, such as `Nav_Sheet` and `Menu_Quit`.

**One rule for the windows** (`TacSimWindowStack`): the one that was opened last lies on top, whoever opened it, and Esc
closes the one on top. A key or a word on the bar opens its window, brings it to the front when another lies over it, and
closes it when it is on top. The options close when another window opens. The canvases have fixed orders: the HUD 20, the bar
21, the minds 22 (15 while another window lies over them), the studio 23, the menu 24. The sign-in and the list of
characters have a Quit button of their own, with one press.

**Esc** leaves the input line, then closes the window on top, then ends a walk or drops the target, and only then opens
the menu (`TacSimEscMenu`). The menu pauses nothing. "Change character" and "Quit" take a second press, send `QUIT`, and
wait two seconds at most for the server's goodbye. Closing the window of the client is no such clean way out: the server
then keeps the character in the world for some minutes, as after a lost connection.

**The tabs of the log** go by the type of a line (`TacSimLogLine`) and never by its words. LOCAL has the room and what is
said in it, COMMS has pages, channels and mail, COMBAT has the fight and the controls, and SYS has the commands and what the
server answers to them. The words of the player stand with those of the other: a page that they send is in COMMS, and a
whisper in LOCAL. The server repeats both with the tag `system`, so the client finds them by the line that it sent.
- **A command that the player types in LOCAL, COMMS or COMBAT opens the tab ALL**, since they would see neither the command
  nor its answer there. That ends a search in the log too. A line of speech (say, pose, page, whisper, a channel) leaves the
  tab alone, and so does a button.
- **The question before a second press opens ALL in the same way**, and so does the reason why an offer beside the log is
  shut.
- **`+`, `/`, `@` and Enter write in the log**, but not while the options, the bug report or the studio cover it. In the
  frame of such a key the cockpit takes none: `@` is also on the 2 key, and `+` on the `=` key.

The trade terminal (`TacSimEconomyPanels`) opens from a desk in the station or from the palette. Its
tabs are the exchange, price history, jobs, industry and the sailing plan.

**The palette can also send what you type.** The row `Send as typed` is always in sight. It is the
first row, and so the one that Enter runs, when no entry holds your words.

**Some letter keys are taken while you are at the controls**, so their windows do not open on them:
- at the helm in space, G, O and J, and F1, which fires the lasers (`?` still shows the keys);
- in the arena, G, M, N and L;
- while docking by hand, all eight letters in the table.

The panel bar and the menu show no cap for such a key there. A window that is already open still closes on its key, except G while docking.

**At a counter E opens the desk and F talks to who stands behind it** (`TacSimDeskTalk`). When that person has a
quest for the player, E talks to them, and their window has a button for the desk.

**The keys of the bridge** do the same on all three clients. The table is in [the help on
space](../help/space.md), under "The keys of the bridge". The file
`web/src/lib/fixtures/space/bridge_keys.json` holds it for the tests: `TacSimBridgeKeyTests.cs` here,
`bridgeKeys.test.ts` on the web and `tui/pixel/bridge_keys.rs` in the terminal press every key of it.

**The stages.** The scene follows where the character is.

| Stage | Class |
|---|---|
| A station or a ship's interior, on foot | `StationWorldController`, `ShipInteriorController` |
| The bridge: flight, mining and space combat | `SpaceFlightController` |
| Docking by hand, at 60 steps a second | `DockingKinematics60Hz` |
| A rover on the surface | `SurfaceMiningController` |
| The simulator's cockpit, and its replays | `OocArenaController`, `TacSimReplayControlsHud` |

**A button that says WALK walks there.** The character goes through the doors, around what stands in the rooms, and
the server follows as it does when the player walks (`TacSimFootWalk`). A movement key, Esc or a window that opens
ends the walk. NAV and 3D TRAIL only draw the trail.

**How the desks get their data.** Most panels read [a feed](08-panel-feeds.md). The windows on O and L read
nothing else. What a player only reads there, such as the clocks or the chronicle, is shown in the server's
words, and nothing is taken from it.

Nothing here takes a value or a command from the text of a line, and no reply is kept out of the log. The offers near the chat come from
[`panel.offers`](08-panel-feeds.md#what-is-offered-to-the-player-paneloffers). A wording can change without a
change to this client, and [a gate](../../crates/mush-contract-tests/tests/ci_policy/client_text_readers.rs) keeps it
so.

**Docking is a second copy.** The TUI and the web use the Rust docking code. Unity runs its own C# copy
and sends the keys it pressed. The server replays them with the Rust code, so a difference between the
two shows up as a refused docking.

## Content Studio

Staff edit game content here or in [the web client](../design/34-content-studio.md). Both stay: the
owner ruled that the Unity client keeps a full studio beside the web one (Q-53-26).

- **Open it** with Shift+F8 or from the palette. The server checks for staff on every request, so the
  window alone gives nobody any rights.
- **It has eight tabs:** stations, NPCs, quests, units, looks, components, the corridor and the
  workspace.
- **It uses the web's service.** Catalog, read, check, publish and assist are the same
  `content_studio` operations. The server signs every pack. Its answer to a publish says which of
  [four outcomes](../design/34-content-studio.md) it had.
- **To get the files out**, press Apply on the Workspace tab. The window copies the whole set to the
  clipboard, for the program that [opens the pull request](../ops.md#content-pull-requests). Copy its
  answer, and Read Answer shows it beside the files. There is no download button.
- **Both lists on the left scroll** and hold every row. The box above a list keeps the rows that contain
  what you type.
- **`New Wizard` opens a small form** for the wizard of the open tab. Give a name. The slug, which names
  the file and the ids, is made from the name if you leave it blank. A slug that is taken is refused. The
  Corridor tab can also make a region, and Components an arena or a mind: `Kind` changes between them.
  The other values are fixed, and you change them in the draft. The Workspace tab has no wizard.
- **`Check & Sign` on a pack without edits** checks it and stages nothing. The exception is a pack that
  was published live and never merged. Its live text differs from the repository's, so it is staged.
- **`Check & Sign All`** on the Workspace tab signs every staged file. It repeats until the packs that
  require each other are all signed, or one is refused.
- **`Preflight`** on the Workspace tab compares the staged files with the base branch, with the token of
  the form. It says which files changed there since your edits began, and changes nothing. Its answer
  goes when a staged file changes, also when a check signs it.
- **To take one file out**, select it on the Workspace tab. `Revert File` puts the baseline text back,
  and Undo brings the edits back until you open another file. `Unstage File` drops the file for good.
  Both ask for a second press. A file that is back at its baseline leaves the workspace by itself. The
  files that a check staged only because they require this one leave with it. One that you also edited
  stays, and must be signed again.
- **`Tools`** opens a panel over the editor with everything that has no button of its own. The list is that of
  the open tab, file and entry. Pick a tool, fill its boxes and press `Run`. `Next` beside a box goes through
  what it can take.
  - The result is shown below, and `Copy Result` copies all of it.
  - A repair, and a tool that changes many files, lists its changes first. The second press applies them, and one
    Undo takes them back. The tools for the whole workspace, such as `Heal All`, `Sync References`, `Prepare
    Pull Request` and `Find and Replace`, are on the Workspace tab.
  - `Search`, `Who Uses It`, `Open Unit`, `Open This Port` and the like are on every tab. `Clone Pack` is on
    every tab but the Workspace.
  - The first tool for the people or the shops of a station reads the cast and the trade lane. Press `Run` again
    when they are read. Undo takes these changes back too. To change a person or a shop, fill only the boxes that
    you want to change. `Spread the Cast` first lists who would move.
  - `New Shop with Clerk` adds to three files at once. It refuses a slug that is taken, as `New Wizard` does.
    Undo does not take it back.
- **A design of the world's registry** starts on the Units tab with `New Design from This Unit`. `Publish Live`
  sends it with its look, and the game fields it after the next restart. This client has no picture module, so it
  does not check the look against its units, as the web does. The server checks the look by itself first.
- **`3D`** shows a preview at the lower left on the Stations and Units tabs. It goes off when you open
  another tab, close the studio or lose the session.
- **`Form View`** (`Form` on the Corridor tab) hides the graph or the map, and `Graph View` or
  `Map View` brings it back.
- **The Looks tab** has buttons to paint, fill and pick a glyph, and a swatch for each glyph of the
  legend. `Erase` clears cells.
- **A picket's doctrine pins** are compared with the staged scripts, and `Heal` puts the right digest in.
  A pin whose script is not staged reads "digest not checked".

**Every public method of the studio is reached from the window.** `TacSimStudioReachTests` follows the calls in the
compiled client and fails for a method that only tests call. Give such a method a control, or delete it.

**What it lacks beside the web:**
- the ground of an arena. The Components tab edits the arena's own file; drafts of the ground are made on the web;
- a repair for guns, ship fits, space mounts and a unit's loadout. The web's put a stock name in place of one that
  the server does not know, or move a part whose section they do not know. They come here when that is mended;
- the check of a look against its units by the game's picture module.

The corridor and encounter wizards are off on both clients, because the server refuses what they make.

An edit keeps each field of a file that the editor does not know. `TacSimStudioToolsTests` puts such a field into
every shipped file and runs every tool over it.

Most `*Model.cs` files are hand-written copies of a module in `web/src/lib/content`, named in the file's
header. A change to one needs the same change in the other.

## Building it

**In the editor:**
1. Open `unity/` in Unity Hub.
2. Optional: `TacSim -> 1. Import Vertical Slice Assets` reads the commercial models from the folder in
   `TACSIM_3D_ASSETS`. These models are never committed. Without them the client draws plain shapes.
3. `TacSim -> 2. Build Vertical Slice Scene` makes the scene. The scene is not in git.
4. Press Play and log in to a server.

**A player to hand out:** `scripts/release-unity-client.ps1` runs the tests, builds, and zips the result
with a manifest. The targets are Windows, Linux and macOS, and Windows is the default. The menu's
`TacSim -> 3. Build Standalone Player` builds the Windows one only. Both stop if the commercial models
are missing; `-AllowGraybox` lets the script build without them. The build needs the Unity editor, so it
is made on a developer's machine and never in CI. `scripts/redeploy.sh` builds and uploads it together
with a deploy of the servers.

**Where players get it.** The server lists the archives in `[web].client_downloads_dir` at
`GET /api/client-downloads`. The web login page links to them, and the client uses the same list to
offer an update.

## Tests

```sh
dotnet test unity/CI~/TacSim.CI.csproj --configuration Release
```

This needs the .NET 8 SDK and not Unity. It compiles the runtime, editor and test scripts as three
assemblies, as Unity does. Each one sees only what its own `.asmdef` names. The engine is a set of
hand-written stand-ins under `unity/CI~/Stubs`. Then it runs about 2,100 tests.

What ties the client to the server:
- **Recorded frames.** Rust tests write some of the server's frames to fixture files, and fail when the
  shape changes. The client's tests read the same files.
- **Commands.** `client_verbs.rs` in `mush-contract-tests` checks that each command written in the
  runtime scripts is one the server has. It checks the verb and its switches, not the arguments.

What ties it to the web client: `crates/tacsim/tests/support/studio_twin_parity.json` and
`web/src/lib/fixtures/trade_twin_parity.json` hold both clients to the same numbers. A Rust test works each section
of the two out by the server's rules. `studio_advice_parity.json`, in the same folder as the second, holds the
advice of the studio that no rule of the server decides. There both clients can be wrong together.

The trade planners take the server's own figures from `web/src/lib/tacsim/reference.json`, which the web reads
too: goods, recipes, hulls, the ports' posted prices, routes and constants. `TacSimReference.cs` reads it, in the
editor from the repository and in a player from the copy that the builder puts among the fallback packs. After a
change to a pack or a constant that is in it, the test `client_reference` in `crates/tacsim` fails until the file
is written again:

```sh
TACSIM_BLESS=1 cargo test -p tacsim --lib client_reference
```

`trade_twin_parity.json` is held to the server's rules by the same test module.

The studio's gun tools read their figures from a copy of the shipped gun, ammunition, space mount and
unit packs, in `TacSimShippedGunPacks.cs`. After a change to those packs, run
`node scripts/unity-gun-packs.mjs`. `TacSimGunCatalogTests` fails until then. Over that copy the studio
lays the server's gun, ammunition and mount packs, which it reads after each catalog, and then the staged
packs. While one of the server's packs is unread, no reference is called dangling, and the healers leave
all of them alone. If a read fails, the banner says so, and Refresh reads the packs again.

## What is not checked

No automatic check covers any of these. Look at them by hand in the editor before you rely on them.

- **The screen.** Nothing draws a frame, so layout, materials, cameras and the studio's 3D preview are
  unproven.
- **Keys and the mouse** in a running client.
- **The editor's own compile.** The stand-in build skips every block under `UNITY_5_3_OR_NEWER`,
  `UNITY_EDITOR` or `DEVELOPMENT_BUILD`, so only the editor finds an error in one.
- **A standalone build**, and its speed.
- **The studio's output.** Rust loads sample files written by the web studio, and none written by this
  one.
- **Play against a live server.** No test connects this client to one.
