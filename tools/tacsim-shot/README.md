# `tacsim-shot` — Windows TacSim 3D Screenshot & Client Panel Collector

Windows-only utility for collecting ordered, full client-area screenshots of **TacSim 3D** (`RustMUSH_TacSim.exe`) during UI/UX design sessions.

Each screenshot is automatically named from the in-game location and active UI screen, ordered sequentially in tutorial/capture order (`001_...png`, `002_...png`, ...), and has the client's complete live HUD, modal, panel-feed, room, quest, trade/ship, and CV/OCR layout state embedded directly inside the PNG file as standard RFC 2083 named **`iTXt`** metadata chunks.

## Quick Start

From the repository root:

```powershell
# Launch the Studio UI (live filmstrip, panel metadata inspector, session switcher, hotkey editor)
.\scripts\tacsim-shot.ps1

# Launch straight into a named design session
.\scripts\tacsim-shot.ps1 --session tutorial-pass-1

# Run tray-only headless daemon (no main window)
.\scripts\tacsim-shot.ps1 --headless --hotkey F4

# Capture one screenshot immediately and exit
.\scripts\tacsim-shot.ps1 --once

# Inspect embedded PNG metadata chunks on any captured screenshot
$session = "$HOME\Pictures\tacsim_shots\tutorial-pass-1"
.\scripts\tacsim-shot.ps1 --inspect $session\001_port-watch-arrivals_welcome-tour.png
.\scripts\tacsim-shot.ps1 --inspect $session\001_port-watch-arrivals_welcome-tour.png --chunk tacsim.panels

# Extract all embedded PNG chunks into standalone .json files
.\scripts\tacsim-shot.ps1 --extract $session\001_port-watch-arrivals_welcome-tour.png
```

## Studio UI Features

- **Sessions**: Group screenshots and videos into named design sessions (subfolders of the root folder), create new sessions with a design goal/description, and switch sessions cleanly from the top toolbar.
- **Visual Diff & 3-Client Parity (`⇄ Compare`)**: Compare any two sessions or commits with an interactive **Swipe Slider**, synced **Side-by-Side** zoom/pan, **Pixel Diff Heatmap** with changed-region boxes and similarity score, and a recursive **`tacsim.hud` / `tacsim.panels` JSON diff** — plus a **3-Client Parity Board** showing Unity 3D, Web, and Terminal side-by-side alongside a live panel-feed and field parity matrix (`--compare <sessA> <sessB>`, `--parity <s1,s2,...>`).
- **Non-Destructive Markup, Calipers & WCAG Contrast (`Markup` tab + Canvas Toolbar)**: Drop numbered redline pins (`①`, `②`, `③`) tagged by severity (`Clutter`, `Hierarchy`, `Bug`, `Copy`, `Idea`), draw arrows, boxes, dimmed spotlights, and pixelated redact rectangles — stored non-destructively in a standard PNG **`tacsim.annotations`** `iTXt` chunk so raw pixels remain pristine (`Copy Marked` / `Export Annotated PNG...` bakes markup onto a copy). Includes a **Pixel Ruler** (`ΔX`, `ΔY`, diagonal px, `%` viewport), toggleable **Safe-Area (`16:9` / `21:9`) & 32px Grids**, and a **WCAG 2.1 Contrast Eyedropper** (`AA` / `AAA` pass/fail badges).
- **Automated Session QA Audit (`✓ Audit` + `Issues only` filter)**: Lints an entire session in one click against 8 quality & regression checks — broken/stale visible `portFeeds` (`Loading` / `NoAnswer` / `Refused` / `old`), capture diagnostic warnings, gameplay HUD viewport coverage budget, tiny or edge-clipped OCR text boxes, local OCR text WCAG contrast ratio, consecutive duplicate frames, and missing `docs/interface/screens.json` catalog screens — with Health Score (`0–100`), click-to-jump, Markdown/JSON export, and CLI (`--audit --session <name>`).
- **Storyboard Flow Map, Design Critique Packs & Session Curation (`▤ Board`, `📦 Pack`, Multi-Select)**:
  - **Storyboard (`▤ Board`)**: Visual card grid grouped by Sequence Flow, Location/Room, Stage, or Triage Status with modal/room transition arrows and collision-safe sequence reordering (`001_`, `002_` filenames + PNG `tacsim.meta` updated atomically).
  - **Design Critique Pack (`📦 Pack` / `--export-pack <dir-or-zip>`)**: Bundles `DESIGN_BRIEF.md`, a deduplicated `panel-schemas.json` client data contract summary across all screens, QA audit findings, raw PNGs, and baked annotated PNGs into a folder or `.zip`.
  - **Bulk Curation & GitHub Markdown**: Multi-select filmstrip items to bulk-assign triage statuses (`NeedsRedesign`, `InProgress`, `Bug`, `Approved`, `Archived`), move/copy shots between sessions, reorder sequences, or copy a pre-formatted GitHub Issue / PR comment block (`Copy as GitHub Issue Markdown`).
- **Hands-Free Auto-Snap & Rolling Instant-Replay Buffer (`⚡ Auto-Snap`, `↺ Replay`)**:
  - **Auto-Capture on State Transition (`⚡ Auto-Snap`)**: Polls live read-only Unity Mono state (or `w11term` SSH `tui snapshot`) off the UI thread and automatically captures a full 5-chunk PNG whenever the player enters a new room, opens/closes a modal, or switches tabs — with configurable debounce settling so animations finish cleanly.
  - **Rolling Instant-Replay Buffer (`↺ Replay` / `Ctrl+Alt+F4`)**: Continuously keeps the last 10–30 seconds of the target window in a lightweight JPEG ring buffer (~15–25 MB RAM) alongside 1-second state-timeline snapshots, flushing straight to an H.264 `.mp4` + timeline-enriched `.tacsim.json` sidecar on hotkey press.
- **In-Studio Video Scrubber, Trim, Keyframe Extraction & GIF Export (`✂ Trim / GIF`)**: Built directly on native Windows Media Foundation (`IMFSourceReader`, zero `ffmpeg` dependency) — scrub frame-by-frame with `StateTimeline` transition ticks, set `[`/`]` trim points to save a trimmed `.mp4`, extract any keyframe straight into the session as a full 5-chunk PNG shot carrying the nearest timeline HUD/panel state, or export a looping animated `.gif` sized for GitHub PRs (`--export-gif <mp4> <out.gif>`).
- **Fixture-Based Screen Catalog Capture (`▤ Catalog...`)**: Reads `docs/interface/screens.json` directly from your repository/worktree and supports **4 fixture-backed catalog runners**:
  - **Unity Standalone Catalog Player** (`TacSimCatalogRunner.exe`, ~2s boot, zero Editor lock, baked 3D models, 1-click headless `Build Player` / `--build-catalog-player`, excluded from production `RustMUSH_TacSim.exe` builds)
  - **Unity Editor** (launches Editor or triggers an already-open Editor live via IPC)
  - **Web Client** (`scripts/screens/web-studio.mjs` via Playwright with automatic local Microsoft Edge headless fallback + read-only Svelte `GameApp` state export via `window.__tacsimShotSnapshot`)
  - **Terminal Client** (runs `mush-net-ssh` TUI screen fixtures and renders exact terminal cells natively in C# with Windows Terminal palette & `Cascadia Mono`/`Consolas` font — zero browser required!)
  - Select all screens, whole groups, or individual screens, pick client-appropriate sizes (`1600×900` / `2560×1080` for Unity, `1600×1000` / `1280×800` for Web, `160×50` / `120×36` for Terminal), and watch each screenshot stream straight into the Studio filmstrip with WinRT OCR/CV overlays and all 5 RFC 2083 PNG `iTXt` metadata chunks (`tacsim.schema`, `tacsim.meta`, `tacsim.hud`, `tacsim.panels`, `tacsim.vision`). Also available on the CLI via `--catalog --runner <auto|standalone|editor|web|terminal> [--only <group-or-id>] [--sizes ...]`.
- **Multi-Client Manual Capture (`Unity`, `w11term`, `Edge`, `Auto`)**:
  - Switch the Strip 2 target dropdown between **Unity (TacSim 3D)**, **w11term (Terminal)**, **Edge (Web)**, or **Auto (Active App)** so your global capture hotkey (`F4`), region selector, and video recorder work across all three RustMUSH clients!
  - **`w11term` Direct Named-Pipe + SSH Side-Channel Capture**: Discovers running [`conclavio/w11term`](https://github.com/conclavio/w11term) instances (`%LOCALAPPDATA%\w11term\instances\<pid>.json`), calls `\\.\pipe\w11term-<pid>` for immutable Direct2D/DirectWrite pane PNGs (with Kitty/Sixel pixel graphics, zero titlebar/chrome, works even on background/covered panes) + `get-text` + `inspect` + `rustmush-tui-snapshot` (which opens a silent secondary SSH channel on the pane's authenticated connection to run `exec "tui snapshot"` against `mush-net-ssh` without disrupting the primary terminal), and embeds live TUI HUD/modal/panel/port-feed state alongside terminal text and parser metadata inside all 5 PNG `iTXt` chunks (also via `--capture-w11term [--pane <id>]`).
  - **Microsoft Edge Web Bridge & 1-Click Bookmarklet (`🔗 Edge Bridge`)**: Runs a loopback-only HTTP server (`http://127.0.0.1:47832`, CORS + Chromium Private Network Access enabled). Drag the **📸 TacSim Shot** bookmarklet from `http://127.0.0.1:47832/bookmarklet` onto Edge's Favorites Bar; clicking it on any RustMUSH web tab extracts live Svelte HUD & panel feeds via `window.__tacsimShotSnapshot()` (strictly omitting auth tokens/passwords/secrets), strips Edge browser chrome using viewport metrics, captures native-DPI pixels, embeds all 5 PNG `iTXt` chunks, and drops it live into your active Studio session.
- **Worktree Assets & Build Tools (`⚙ Assets & Build`)**: One-click **`Import Unity Assets`** (unpacks models, textures, and URP shaders into the worktree via `AssetPackImporter.ImportAllBatch`, auto-detecting `%APPDATA%\Unity\Asset Store-5.x`) and **`Build Server & Unity Clients`** (compiles Rust `mushd`, `RustMUSH_TacSim.exe`, and `TacSimCatalogRunner.exe` with live streaming console logs; also via `--import-assets` / `--build-all`).
- **Rectangle Region Selection**: Click **`▭ Select Region`** to open a 1:1 overlay directly over the TacSim 3D client area. Select a subsection by dragging top-left to bottom-right or clicking top-left then clicking bottom-right, then choose **Capture Shot**, **Record Video**, or **Use Region Only** (click **✕ Full** to return to full-window mode).
- **Video Capture (Full-Window & Selected Region)**: Click **`● Record`** (or press `Ctrl+Shift+F4`) to record smooth real-time H.264 `.mp4` videos via GPU-accelerated **Windows.Graphics.Capture (D3D11)** + native **Windows Media Foundation** (with automatic GDI fallback and zero external dependencies) of either the full TacSim client window or the active selected rectangle, with a click-through red border drawn outside the capture area, poster thumbnail, and `.tacsim.json` client-panel metadata sidecar.
- **Clipboard Integration**: Toggle **`Auto-copy last image to clipboard`** directly on the Studio window to copy every newly captured screenshot onto the clipboard automatically, or right-click any item in the filmstrip (`Copy to Clipboard` / `Ctrl+C`) right beside `Reveal in File Explorer`.
- **Live Filmstrip**: Watch screenshots and videos appear in tutorial order as you press your global hotkey while playing (`Follow latest` toggle, instant search filter, thumbnails, video duration & region badges, modal & panel badges, right-click copy/delete/reveal/export). Delete and undo move the file (and video sidecar/poster) to the folder `undone` of the session.
- **Preview & Overlays**: High-res preview with `Fit` / `1:1 Zoom` (drag-pan), 1-click video playback, plus toggles to render **OCR text boxes** and **CV-detected UI panel regions** right over the screenshot.
- **Metadata & Client Panel Inspector**: Browse all embedded PNG `iTXt` chunks or video sidecar metadata (`Overview`, `Client Panels` browser with filter & copy, `HUD State`, `Vision & OCR`, and `PNG Chunks`) and save custom **Titles & Design Notes** right back into the PNG's `tacsim.meta` chunk or video sidecar. A text that you typed but did not save is saved when another shot comes into view.
- **Options & Hotkeys**: Interactive hotkey recorder boxes that live-rebind global capture (`F4`), record/stop video (`Ctrl+Shift+F4`), and undo (`Ctrl+Shift+Back`) hotkeys immediately without restarting, plus video FPS and auto-copy options persisted in `tacsim-shot.config.json` in the root folder. The hotkeys work only while the game or the studio is in front; other programs keep their keys.
- **Command-line switches** such as `--no-memory`, `--record-hotkey`, `--fps`, and `--auto-copy` hold for one run. Only `--hotkey` is kept.

## Where the Captures Are

- The root folder is `%USERPROFILE%\Pictures\tacsim_shots`. Another folder that you choose in the options is remembered in `%LOCALAPPDATA%\tacsim-shot\settings.json`. `--out <dir>` wins over both, for one run.
- Older versions kept the sessions in `tacsim_shots` of the git checkout, where a cleanup of the worktree deletes them. At the first start from such a checkout the tool copies them to the new root, compares each file, and goes on in the same session. The old folder stays as it is. A session with a name that is already taken gets a number at the end. When the copy fails, the tool goes on in the old folder and tries again at the next start.
- One studio or daemon runs for each root folder. A second start brings the first window to the front. `--once` works beside it.
- **To restore an undone or deleted shot**, move its PNG from `undone` back into the session folder and open the session again, or run `--rebuild-index --session <name>`. Title and note come back from the PNG. If its number was used again meanwhile, the shot goes to the end of the list. The `.json` beside it is its old manifest entry, for reference.
- A damaged `manifest.json` is kept as `manifest.json.bad-<time>`, and the list is rebuilt from the PNG files.

## How It Works

1. **Full Client-Area Window Capture (`Capture/WindowCapture.cs`)**
   - Per-Monitor V2 DPI aware so 150%/200% Windows scaling still captures native game pixels (e.g. `2560x1440`) without window borders or titlebars.
   - Uses `PrintWindow(..., PW_RENDERFULLCONTENT)` with a `ScreenBitBlt` fallback for exclusive fullscreen. The fallback copies the screen, so it is used only while the game is in front, and the shot carries a warning.
2. **Read-Only Live Memory Interrogation (`Memory/MonoMemoryReader.cs`, `Memory/TacSimStateExtractor.cs`)**
   - Opens `RustMUSH_TacSim.exe` with **`PROCESS_VM_READ | PROCESS_QUERY_INFORMATION` only** — zero game code changes, zero diagnostic ports, zero DLL injection.
   - Dynamically discovers Mono runtime offsets from `mono-2.0-bdwgc.dll` exports and resolves C# fields by name from live `MonoClassField` metadata.
   - Extracts live HUD chrome, all 18+ modal/overlay states & active tabs, `MushWsClient._panelFeeds` (all server panel JSON payloads), `_advertisedPanels`, `MushRoomView`, `MushQuestsPanel`, and `TacSimTradeAndShipState`.
   - Extracts the sections of the port feeds from the client's `PortFeedStore`: the data of the trade desks, the mail reader, the scenes and more. The client never puts these into `_panelFeeds`.
   - Extracts what comes in no panel frame: the offers, the sailing plan that is about to be filed, the question of the server, who is online and the mind workshop. The session token is never read. The characters of the login screen are only in the OCR lines, because the client keeps them in no named field while that screen is open.
   - Says in `diagnostics.warnings` what it could not read: a field that this client does not have, a read that failed, or a state that changed meanwhile. The overview shows the warnings, and the badge of the shot is amber.
3. **Offline Computer Vision + Windows OCR (`Vision/ScreenVisionAnalyzer.cs`)**
   - Runs Windows built-in WinRT OCR (`Windows.Media.Ocr`) on the full frame plus 2x-upscaled crops of the upper-left location header and bottom context strip.
   - Performs pixel-grid CV detection of dark-slate UI panel regions, UI coverage ratio, and visual modal backdrops.
   - Serves both as screen-space layout telemetry for design tools and as a full fallback if memory interrogation is unavailable or disabled (`--no-memory`).
4. **Embedded PNG `iTXt` Named Chunks (`Png/PngMetadataCodec.cs`)**
   - Every captured `.png` remains a 100% standard PNG readable by any viewer/browser/design app, with the following named UTF-8 `iTXt` chunks placed before `IEND`:

| Chunk Keyword | Compression | Contents |
| --- | --- | --- |
| `tacsim.schema` | Raw UTF-8 | Schema version (`1`) and list of chunks embedded in this PNG |
| `tacsim.meta` | Raw UTF-8 | Sequence number, inferred title/slug, location, room ID, stage, open modals, active tabs, tags, window/DPI/build info, diagnostics |
| `tacsim.hud` | `iTXt` zlib | Live HUD chrome text, banners, quick-action slots, room NPCs, all modal/tab states, recent chat log |
| `tacsim.panels` | `iTXt` zlib | `connection`, `advertisedPanels`, all `panelFeeds` (`MushWsClient._panelFeeds`), `portFeeds`, `portFeedAnswers`, `roomView`, `questsPanel`, `tradeAndShipState`, `offers`, `planDraft`, `serverRequest`, `social`, `mindWorkshop` |
| `tacsim.vision` | `iTXt` zlib | WinRT OCR lines with pixel + normalized bounding boxes, HUD zones, CV-detected UI panel boxes, UI coverage ratio |
| `tacsim.annotations` | Raw UTF-8 | Non-destructive vector canvas markup (numbered redline pins, severity, arrows, boxes, spotlights, redact rects) |

**`portFeeds`** has one row for each section that the client holds: `feed`, `section`, `params`, `shown` (how many windows show it), `state` (`Loading`, `NoAnswer`, `Refused`, `NotHere` or `Data`), `old`, `trouble` and `data`. The rows that a window shows come first. `answer` is the key of the header of the answer in `portFeedAnswers`, with `now_utc`, the port and the balance.

**Marks in the data**: a null is a value that the client does not know. Where the tool stopped, it writes `<depth>`, `<cycle>`, `<unread: type>` or `<+N more>`. An object that was cut has the count under the key `<more>`. The parts of a C# tuple are `item1`, `item2` and so on, because the runtime does not keep their names.

**Newer clients**: the tool looks fields up by name. `tests/ClientSourceTests.cs` compares its names with the client's source in this checkout, or in the `Scripts/Runtime` folder that `TACSIM_CLIENT_SOURCE` names.

### Reading Embedded Chunks from External Design Tools

In Python (Pillow):

```python
import json
from PIL import Image

img = Image.open("tutorial-pass-1/001_port-watch-arrivals_welcome-tour.png")
meta = json.loads(img.info["tacsim.meta"])
panels = json.loads(img.info["tacsim.panels"])
hud = json.loads(img.info["tacsim.hud"])
vision = json.loads(img.info["tacsim.vision"])
```

Or use `tacsim-shot --inspect <file.png> --chunk tacsim.panels` / `--extract <file.png>`, or open the auto-generated `index.html` gallery in the output directory and drop any PNG into the inspector.
