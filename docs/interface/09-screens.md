# 09 — Pictures of every screen

One command takes a picture of each window of the clients and makes a page that shows them side by side. It is for a
design round: look at all of them, change something, take them again, and see what changed.

```bash
node scripts/screens/run.mjs
```

It needs no game server, no login and no network. Each client opens its windows on its recorded server, which answers
from the sample frames in `web/src/lib/fixtures/port/`. The clock of the client stands at a fixed time, so two runs on one
machine give the same pictures.

| Client | Pictures |
|---|---|
| Web | built |
| Terminal | built |
| Unity | built |

**No picture goes into git or into CI.** They are large and are taken anew often. Git ignores `screens/` at the root.

## Running it

| Option | What it does |
|---|---|
| `--client web,terminal,unity` | Only these clients. Without it, each client that can run on this machine |
| `--only <id or group>` | One screen (`trade-bay`), or a whole group (`trade`, `"co-op and treasury"`). The other pictures stay |
| `--out <dir>` | Where the pictures go. `screens/` when it is left out |
| `--compare <dir>` | The folder of an earlier run. The page shows before beside after, and marks what changed |

To see what a change does:

```bash
node scripts/screens/run.mjs --out screens/before
# change something
node scripts/screens/run.mjs --out screens/after --compare screens/before
```

Then open `screens/after/index.html`. It works from disk. A click on a picture opens it whole.

A screen that fails does not stop the others. Its reason is in the output, on the page and in `index.json`. The exit
code is 0 when all went well, 1 when a picture failed or a client that you named cannot run, and 2 for a wrong option.

**The terminal needs** cargo, `npm ci` in `web/` and Playwright's Chromium. A test of `mush-net-ssh` draws the client into
cells, and the browser makes pictures of them. The first run builds that crate, which takes some minutes. After that all
its screens take about half a minute.

**Unity needs** the editor of the version in `unity/ProjectSettings/ProjectVersion.txt`, with a license, where the Unity Hub
puts it. The variable `UNITY_EDITOR` can name another place. The project must not be open. The editor opens with a window,
since without one it draws no Game view, plays the client by itself and closes. Leave the window alone meanwhile. The
first run in a folder imports the whole project first. With the editor open already, press `TacSim -> Take Pictures`: it
takes all of them to `screens/unity/`, and the next run of the script for another client puts them on the page.

It shows the bought models when they are imported in that folder, and gray boxes when they are not. The script says which.

**The web needs** `npm ci` in `web/`, the generated files (`npm run wasm`) and Playwright's Chromium
(`npx playwright install chromium`). The script says which of them is missing. All 134 screens take about four minutes.

**Compare runs of one machine only.** Another system has other fonts, and then every picture differs. Chromium does not
draw each edge alike when it draws a very long pane, so now and then a `-full` picture is marked for a few pixels.

## What is in the folder

- `<client>/<id>@<size>.png` is the window as the player sees it. The web has 1600x1000 and 1280x800. The terminal
  has 120x36, the smallest that it supports, and 160x50, in columns and rows. Unity has 1600x900, the smallest window
  and the size of the design boards, and 2560x1080. Its scale follows the window, whatever Windows is set to.
- `<client>/<id>-full@<size>.png` is the largest pane that scrolls, or that is cut off, at its whole length. One that is
  longer than 10,000 pixels goes on in `-full-2`. Unity has none.
- `<client>/index.json` says what was taken, and what failed and why.
- `index.html` is the page.

## The list

[`screens.json`](screens.json) is the list for all three clients. Each row has an `id`, a `title`, a `group` and
`clients`. A client has `true`, or a short reason why it has no such picture. The `id` is `<window>-<tab>`, with the state
after it when it is not the usual one: `trade-exchange`, `trade-exchange-empty`. A client that shows the same thing
elsewhere keeps the id. When it is only a part of another screen, the reason is `part of <id> here`.

A test on each client holds its pictures to the list. The web's is `web/screens/captures.test.ts`, and the terminal's is in
`crates/mush-net-ssh/src/tui/screens.rs`. Unity's is `unity/Assets/_TacSim/Scripts/Tests/ScreenTests.cs`: CI opens each of
its screens there and checks that the window, its tab and its words are on the screen. CI has no editor and takes no picture.
What a screen destroyed equals null there and takes no words, as in the editor.

## Adding a screen of the web

1. Add its row to `screens.json`.
2. Add a capture with the same id in `web/screens/captures/`. It has up to four parts:
   - `room`: where the player stands. The exchange at Ceres when it is left out, and `null` before the sign-in.
   - `before`: what the recorded server is to answer. It runs in the page before the client is drawn. `take` puts the
     sections of another sample into a feed.
   - `go`: how to get there, with the `hand` that presses, types and scrolls.
   - `soon`: for a state that lasts some seconds, such as a button that waits for its second press.
3. Run it with `--only <id>`, and look at the picture.

`web/screens/pageServer.ts` is the recorded server in a browser. It has its answers from the same class as the tests,
`web/src/lib/fixtures/recordedAnswers.ts`. What no sample has, such as the mail or who is on, is in `parts.json` and
`parts.ts`, and is made up. The terminal shows what is in `parts.json` too. A window that still reads the lines of a typed
command has them from `PRINTED` in `parts.ts`. Let such a capture end with `show` on what the lines fill, so that it fails
when they do not come. The page is built for each run into a folder of its own. It is no part of the client, and a test
holds that nothing in the production build reaches it.

## Adding a screen of the terminal

1. Add its row to `screens.json`.
2. Add a capture with the same id in `crates/mush-net-ssh/src/tui/screens/captures.rs`: the keys that a player presses, and
   a few words that the last key brings. The picture fails when they are not on the screen, and also when they were
   there before the last key: then they do not tell whether that key still works. `before` changes what the
   recorded server answers, `room` says where the player stands, and `at` names the sample whose clock the client goes by.
3. Run it with `--client terminal --only <id>`, and look at the picture.

**The colors** with a name, such as yellow, are those of Windows Terminal. Another terminal has its own. The font is the
first of Cascadia Mono, Consolas, Menlo and DejaVu Sans Mono that the machine has.

**Pixel graphics are not in the pictures.** A terminal such as kitty draws the station, the cockpit, the armor, a replay,
the sky and space as a picture over the cells. There the picture has a dashed frame, with the text of the client around
it: `main-3d-station`, `cockpit-picture`, `unit-doll`, `replay-picture`, `chart-orbits`, `space-tactical`, `space-bridge`
and `space-docking`.

## Adding a screen of Unity

1. Add its row to `screens.json`.
2. Add a picture with the same id in `unity/Assets/_TacSim/Scripts/CatalogRunner/ScreenPictures.cs`:
   - `Room` and `Before` are as on the web.
   - `Go` has the ways of the player, one after another: `Press` and `Type` go by the words on the screen, and `Use` is the
     key E on a thing or a person of the room.
   - `At` is the window with its tab, as `ScreenStage.Open` says it. `Words` are what the last way brings.
   - `Settle` is for a screen that goes away by itself, such as a toast: fewer frames before the picture.
   - `Top` are words that go to the top of their pane, when the pane is longer than the window.
3. Run `dotnet test unity/CI~/TacSim.CI.csproj --filter ScreenTests`. It needs no editor.
4. Run it with `--client unity --only <id>`, and look at the picture.

The editor puts a new client into an empty scene for each picture, with the lights and the camera of the standalone build.
Its settings are the defaults: the run neither reads nor changes those of the person at the computer. Nothing goes over the
network, not even the look for a new version.
