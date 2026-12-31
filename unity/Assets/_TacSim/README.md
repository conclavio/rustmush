# TacSim 3D Client — Unity `6000.6.7f1` URP

Authoritative pure-online Unity 6 Universal Render Pipeline (URP) 3D client for `rustmush` / `tacsim`. Connects directly to `mushd` / `mush-gateway` over HTTPS (`/api/auth/*`) and WebSocket (`/ws?char=<key>&resume=<last_seq>` with `Sec-WebSocket-Protocol: rustmush.v1.<token>`).

## Capabilities Across Slices 1–3 & OOC Simulator Arena

- **Dynamic SHA-256 Content Pack Sync:** Fetches and caches player-safe projected JSON packs (`neighborhood.*`, `cast.*`, `units/*`, `goods`, `arenas/*`, `atlas/*`) over the authenticated `tacsim.content` WebSocket feed (paced within session rate limits) under `Application.persistentDataPath/TacSimContentCache/<host>`, with `IPreprocessBuildWithReport` fallback packs for standalone builds.
- **Resilient WebSocket Transport:** Sends `ClientCommand::Caps`, tracks `seq` with exponential-backoff auto-reconnect (`?resume=<last_seq>`), handles `4401`/`4429`/`1012` close codes, validates canonical `ViewEnvelope` `base_sequence` cursors, renders `RichText` spans/colors/`CommandLink`s, and synchronizes live `Composing` typing bubbles.
- **Multi-Port 3D Stations & Ship Interiors:** Walkable 3-deck Ceres Freeport, Stickney Yards, Aitken Highport, and OOC Simulator Centre (`ooc` -> `simulator`), plus 6/7-compartment `Dray`, `Dray-P Prospector`, and `Corvette` interiors with continuous doorway hysteresis and shortest-path BFS exit dispatch.
- **Diegetic Desks, Port Exchange & Sailing Plans:** Contextual `[E]` NPC conversations, Co-op chartering with custom ship naming, Prospector refits, correlated Commodity Exchange (`port.trade` feed + pagination, with For sale, Wanted, In hold and Spreads), and Corridor Sailing Plan builder (`+ship/plan`, `+ship/order`).
- **Orbital Flight, Zero-G Mining, 60 Hz 6-DOF Docking & Surface Rovers:** Bridge Holo-Tank (`space.holotank`), orbital flight/mining/fire-control (`space.cockpit`), client-side 60 Hz 6-DOF Bow Collar alignment with RLE verification tape (`space.docking`), and 3D planetary quarry rovers (`site.map`, `tv.status`).
- **Live 6v6 Red vs Blue OOC Simulator Arena:** Diegetic Simulator Selector Console GUI in `room.simulator_lobby` (`sim team`, `sim unit`, `sim ai`, `sim mode`, `sim start`) + pod boarding (`board`) into live `arena.cockpit` and `arena.map` (`zigzag-leb128-delta` elevation heightfields).

## Quick Start in Unity `6000.6.7f1`

1. Open the `unity/` folder in **Unity Hub** (`6000.6.7f1`).
2. *(Optional — Local Commercial 3D Packs)* Click **`TacSim -> 1. Import Vertical Slice Assets (Ida Faber + Station + Ships)`** from the top menu bar:
   - Prompts for your local commercial `.unitypackage` vault directory (or reads the `TACSIM_3D_ASSETS` environment variable), upgrades materials to `Universal Render Pipeline/Lit`, refreshes `TacSimHumanoid.controller`, and populates `Resources/TacSimAssetCatalog.asset`.
   - **Git Hygiene:** `.gitignore` excludes `unity/Assets/*` outside `unity/Assets/_TacSim/`, blocks `.unitypackage`/`.fbx` binaries everywhere under `unity/`, and ignores locally generated `Resources/` and `Scenes/` bindings so commercial assets never enter git. Without commercial packs installed, all stations, ships, vehicles, and avatars automatically use built-in procedural URP meshes.
3. Click **`Window -> TextMeshPro -> Import TMP Essential Resources`** once in each fresh checkout. All 3D text needs these files: name plates, quest marks, wall signs and door labels. They go to `Assets/TextMesh Pro`, which git ignores.
4. Click **`TacSim -> 2. Build Vertical Slice Scene`** to generate and open `Assets/_TacSim/Scenes/VerticalSlice1.unity`.
5. Press **Play**, enter your `mushd` server URL (e.g. `https://dev1.conclav.io` or `http://127.0.0.1:8080`), choose an avatar rig, and click **Login to mushd** or **Register Account**.

## Typefaces

The interface is written in IBM Plex, from IBM's own release. Its files are in `Fonts/Resources/Plex`, with their license beside them: the SIL Open Font License 1.1 (`OFL.txt`). It is in `Resources` too, because the license asks that it goes with each copy of the fonts, so each built client has it. Do not change the files: the license keeps the name "Plex" for the originals.

Every text gets its face from `TacSimFonts.cs`. A weight is a file of its own, so set no `FontStyle.Bold` on a text: call `TacSimFonts.Dress`. A sign that Plex lacks, such as a star, comes from a font of the system. For a `<b>` inside a sentence the engine needs `IBMPlexSans-Regular.ttf.meta`, which names the bold file; without it the letters look smeared.

## Building a player

`TacSim -> 3. Build Standalone Player` builds from the editor. `scripts/release-unity-client.ps1` builds, packs and can upload; close the editor first. When the checkout has no TextMeshPro resources, the script first imports them, in an editor run of its own. A build stops with a message in the cases below.

| The message says | What to do |
|---|---|
| The asset packs are not imported | Do step 2 above, or pass `-AllowGraybox` for a client with built-in shapes only. |
| `TMP Settings` or its default font is missing | Do step 3 above, or delete `Assets/TextMesh Pro` and run the script. |
| The shader of some materials is missing, with a list of them | Do step 2 above again: the import unpacks the shaders of the packs, but an older one left them out. Or pass `-AllowMissingShaders` (`TACSIM_ALLOW_MISSING_SHADERS=1`). The player then draws these materials plain, without their textures. |
| The build would lack a shader variant | Delete `Assets/_TacSim/Scenes/ShaderKeepAlive` and build again. |

## Controls

| Context | Input | Action |
|---|---|---|
| **3rd-Person Station / Ship** | `WASD` + `Shift` | Camera-relative walk / sprint across doorways & stairs |
| **Camera Orbit** | `Right Mouse Drag` / `Scroll` | Orbit camera / adjust zoom |
| **Talk Across a Desk** | `F` | Talk to a person, also to who stands behind the desk that `E` opens. When they have a quest for you, `E` opens its page, which has a button for the desk |
| **Diegetic Interact** | `E` or `Left Click` | Talk to NPCs, use Co-op / Exchange / Simulator Console desks, cycle Airlock, board Sim Pod, or take Bridge Helm |
| **60 Hz 6-DOF Bow Docking** | `WASD`, `R/F`, `Arrows`, `Q/E` | Lateral RCS, Closure pulse, Pitch/Yaw/Roll trim (`X` Dampeners, `G` Guidance Assist, `Backspace` Abort) |
| **Surface Rover & Sim Arena** | `WASD`, `LMB`, `Space`, `RMB` | Sticky cruise throttle & hull steering, click-to-lock/drive, fire weapons, turret/cupola camera |
