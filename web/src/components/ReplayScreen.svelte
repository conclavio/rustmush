<script lang="ts">
  // The replay screen (16b cut I.2; 16c N9, Q37): a finished match on screen 0,
  // both sides, scrubbed at the arena's own clock — the second layout of the
  // cockpit's digit, mounted by `Game.svelte` while a replay is open and no
  // seat is held.
  //
  // It renders ONLY the replay store: the document the client holds, the
  // ground it was fought on, and where the viewer is in it. There is no lookup
  // into any other store — not who, not presence, not the unit feed — so no
  // name, object number or pilot can reach this screen that the document did
  // not carry, and the document carries none (Q37: every tank by the callsign
  // the arena gave it). Every string comes out of `replayView`, and the canvas
  // draws `composeReplayWindow` — both pure, both pinned by vitest against the
  // committed fixtures (`fixtures/replay/`).
  //
  // **Interpolation is the renderer's drawing, and the screen says so**: off a
  // keyframe, `frameAt` moves every unit in a straight line and turns it along
  // the shorter arc, and the label under the canvas reads `Between keyframes 19
  // and 20: drawn, not recorded.`
  //
  // The keys (`,` `.` `u` `x` `p`) are the cockpit's second table, dispatched
  // by the shell (`GameApp.localAction`); the scrubber, play and the units'
  // buttons below drive the same store.
  //
  // **The live picture (16b cut I.4; 16c N10)** is the same screen in LIVE
  // mode (`app.replay.live`): a staffer's `@arena/watch` picture, pushed at
  // most once an arena second and held by the store as a one-keyframe
  // document, drawn by the same `composeReplayWindow` and worded by
  // `liveView` — no scrubber and no play (nothing steps it), the label `Live:
  // the arena's own positions, at most once an arena second.`, a status pane
  // in place of the shots and the wrecks, and every unit's object number on
  // purpose (a staff surface; the picture carries it).
  import type { GameApp } from "$lib/game.svelte";
  import {
    COCKPIT_VIEW_CELLS,
    labelPlan,
    markerOwners,
    terrainCacheKey,
    WAITING_FOR_THE_MAP,
    type ArenaMap,
    type ComposedWindow,
    type Marker,
  } from "$lib/cockpit";
  import {
    composeReplayWindow,
    computeReplayScorecard,
    findAdjacentReplayHighlightMs,
    findAdjacentReplayWreckMs,
    formatReplayAfterActionReport,
    formatReplayFocusUnitBadge,
    frameAt,
    listReplayShotRows,
    listReplayWreckRows,
    liveView,
    replayView,
    WAITING_FOR_THE_REPLAY,
    type ReplayShotFilter,
  } from "$lib/replay";
  import {
    FRAME_H,
    FRAME_H_HD,
    FRAME_W,
    FRAME_W_HD,
    LocalReplayPicture,
    localCapable,
    pixelModule,
    type ReplayCameraMode,
  } from "$lib/pixel/local";
  import { TERRAIN_COLOURS } from "$lib/stores/map.svelte";

  const HD_STORAGE_KEY = "rustmush.pictureHd";

  function loadHdPref(): boolean {
    try {
      return typeof localStorage !== "undefined" && localStorage.getItem(HD_STORAGE_KEY) === "1";
    } catch {
      return false;
    }
  }

  let { app }: { app: GameApp } = $props();

  let camera = $state<ReplayCameraMode>("overview");
  let zoomPermille = $state(1000);
  let lookMdeg = $state(0);
  let hdMode = $state<boolean>(loadHdPref());
  let localReplay = $state<LocalReplayPicture | null>(null);

  const activeW = $derived(hdMode ? FRAME_W_HD : FRAME_W);
  const activeH = $derived(hdMode ? FRAME_H_HD : FRAME_H);

  function toggleHd(): void {
    hdMode = !hdMode;
    try {
      if (typeof localStorage !== "undefined") {
        localStorage.setItem(HD_STORAGE_KEY, hdMode ? "1" : "0");
      }
    } catch {
      // Ignore storage quota / privacy errors.
    }
    localReplay?.forget();
  }

  function zoomIn(): void {
    zoomPermille = Math.min(2000, zoomPermille + 250);
    localReplay?.forget();
  }

  function zoomOut(): void {
    zoomPermille = Math.max(500, zoomPermille - 250);
    localReplay?.forget();
  }

  function zoomReset(): void {
    zoomPermille = 1000;
    localReplay?.forget();
  }

  function onCanvasWheel(ev: WheelEvent): void {
    if (camera !== "iso25d") return;
    ev.preventDefault();
    if (ev.deltaY < 0) {
      zoomIn();
    } else if (ev.deltaY > 0) {
      zoomOut();
    }
  }

  $effect(() => {
    if (!localCapable()) return;
    let cancelled = false;
    void pixelModule()
      .then((m) => {
        if (!cancelled) {
          localReplay = new LocalReplayPicture(m);
        }
      })
      .catch(() => {
        // Fallback 2D canvas drawing handles environments without WASM.
      });
    return () => {
      cancelled = true;
    };
  });

  function cycleCamera(): void {
    camera =
      camera === "overview"
        ? "iso25d"
        : camera === "iso25d"
          ? "first_person"
          : "overview";
    localReplay?.forget();
  }

  function stepFocusUnit(delta: -1 | 1): void {
    const count = doc?.roster.length ?? 0;
    if (count <= 1) return;
    app.replay.focus = (((app.replay.focus + delta) % count) + count) % count;
    localReplay?.forget();
  }

  function onWindowKeydown(ev: KeyboardEvent): void {
    if (ev.defaultPrevented || ev.isComposing) return;
    const tgt = ev.target as HTMLElement | null;
    const tag = tgt?.tagName;
    if (tag === "INPUT" || tag === "TEXTAREA" || tag === "SELECT" || tgt?.isContentEditable) return;
    if (ev.ctrlKey || ev.altKey || ev.metaKey) return;
    if (
      typeof document !== "undefined" &&
      document.querySelector('[role="dialog"], .tac-backdrop') !== null
    ) {
      return;
    }
    if (doc === null) return;
    const hasTimeline = !live && doc.end_ms > 0;
    if (ev.key === "Tab" && doc.roster.length > 1) {
      ev.preventDefault();
      stepFocusUnit(ev.shiftKey ? -1 : 1);
    } else if (ev.key === "v" || ev.key === "V") {
      ev.preventDefault();
      cycleCamera();
    } else if ((ev.key === "z" || ev.key === "+" || ev.key === "=") && camera === "iso25d") {
      ev.preventDefault();
      zoomIn();
    } else if ((ev.key === "Z" || ev.key === "-" || ev.key === "_") && camera === "iso25d") {
      ev.preventDefault();
      zoomOut();
    } else if (ev.key === "q" && camera === "first_person") {
      ev.preventDefault();
      lookMdeg = ((lookMdeg - 15_000 + 540_000) % 360_000) - 180_000;
      localReplay?.forget();
    } else if (ev.key === "e" && camera === "first_person") {
      ev.preventDefault();
      lookMdeg = ((lookMdeg + 15_000 + 540_000) % 360_000) - 180_000;
      localReplay?.forget();
    } else if (ev.key === "c" && camera === "first_person") {
      ev.preventDefault();
      lookMdeg = 0;
      localReplay?.forget();
    } else if (ev.key === "[" && hasTimeline) {
      ev.preventDefault();
      app.replay.stepHighlight(-1);
    } else if (ev.key === "]" && hasTimeline) {
      ev.preventDefault();
      app.replay.stepHighlight(1);
    } else if (ev.key === "w" && hasTimeline) {
      ev.preventDefault();
      app.replay.stepWreck(1);
    } else if (ev.key === "W" && hasTimeline) {
      ev.preventDefault();
      app.replay.stepWreck(-1);
    } else if (ev.key === " " && hasTimeline) {
      ev.preventDefault();
      togglePlay();
    } else if (ev.key === "r" && hasTimeline) {
      ev.preventDefault();
      app.replay.seek(0);
    } else if ((ev.key === "0" || ev.key === "Home") && hasTimeline) {
      ev.preventDefault();
      app.replay.playing = false;
      app.replay.seek(0);
    } else if ((ev.key === "End" || (ev.key === "R" && ev.shiftKey)) && hasTimeline && doc !== null) {
      ev.preventDefault();
      app.replay.playing = false;
      app.replay.seek(doc.end_ms);
    } else if (ev.key === "ArrowLeft" && hasTimeline) {
      ev.preventDefault();
      jumpDeltaMs(ev.shiftKey ? -1_000 : -5_000);
    } else if (ev.key === "ArrowRight" && hasTimeline) {
      ev.preventDefault();
      jumpDeltaMs(ev.shiftKey ? 1_000 : 5_000);
    } else if ((ev.key === "<" || ev.key === ">") && hasTimeline) {
      ev.preventDefault();
      const idx = SPEED_PRESETS.indexOf(playbackSpeed as (typeof SPEED_PRESETS)[number]);
      const base = idx >= 0 ? idx : 1;
      const next =
        ev.key === ">"
          ? Math.min(SPEED_PRESETS.length - 1, base + 1)
          : Math.max(0, base - 1);
      playbackSpeed = SPEED_PRESETS[next] ?? 1;
    } else if ((ev.key === "g" || ev.key === "G") && !live && topGunFocusIdx !== null) {
      ev.preventDefault();
      if (topGunFocusIdx !== app.replay.focus) {
        app.replay.focus = topGunFocusIdx;
        localReplay?.forget();
      }
    } else if (ev.key >= "1" && ev.key <= "6" && doc !== null) {
      const idx = Number(ev.key) - 1;
      if (idx >= 0 && idx < doc.roster.length) {
        ev.preventDefault();
        app.replay.focus = idx;
        localReplay?.forget();
      }
    }
  }

  /** What a replay's markers are painted in: red, blue, a wreck's grey, and a
   * named spot in the cockpit's own sand tone. */
  const MARKER_COLOURS: Record<Marker["kind"], string> = {
    red: "#e05a5a",
    blue: "#4f7fd1",
    wreck: "#777",
    spot: "#d8c8a0",
    you: "#f2c94c",
    unknown: "#b9a23a",
    friendly: "#4fa86a",
    hostile: "#e05a5a",
    // Doc 32 cut CF.4: a cockpit kind a replay never composes.
    campaign: "#c8b88a",
  };

  /** Play steps the cursor by `PLAY_STEP_MS * playbackSpeed` every `PLAY_STEP_MS` ms. */
  const PLAY_STEP_MS = 100;
  const SPEED_PRESETS = [0.5, 1, 2, 4] as const;

  let canvas: HTMLCanvasElement | undefined = $state();
  let playbackSpeed = $state<number>(1);
  let teamFilter = $state<"all" | "red" | "blue">("all");
  let shotFilter = $state<ReplayShotFilter>("all");
  let showReplayKeys = $state(false);
  let copiedAar = $state(false);

  async function copyReplayAar(): Promise<void> {
    if (!doc || !scorecard) return;
    const summary = formatReplayAfterActionReport(doc, scorecard);
    try {
      await navigator.clipboard?.writeText(summary);
    } catch {
      // Clipboard may be unavailable in restricted contexts; still surface feedback cleanly.
    }
    copiedAar = true;
    setTimeout(() => {
      copiedAar = false;
    }, 1800);
  }

  const doc = $derived(app.replay.doc);
  const ground = $derived(app.replay.holdsTheGround ? app.replay.map : null);
  const frame = $derived(doc === null ? null : frameAt(doc, app.replay.cursorMs));
  const win = $derived<ComposedWindow | null>(
    doc !== null && frame !== null && ground !== null
      ? composeReplayWindow(ground, doc, frame, app.replay.focus, COCKPIT_VIEW_CELLS, COCKPIT_VIEW_CELLS)
      : null,
  );
  // 16b cut I.4: a live picture is worded by `liveView` from the picture itself.
  const live = $derived(app.replay.live);
  const observer = $derived(app.replay.observer);
  const view = $derived(
    live && observer !== null
      ? liveView(observer, win)
      : doc !== null && frame !== null
        ? replayView(doc, frame, win, app.replay.cursorMs)
        : null,
  );
  const scorecard = $derived(
    !live && doc !== null ? computeReplayScorecard(doc, app.replay.cursorMs) : null,
  );
  const liveTeamTally = $derived.by(() => {
    if (!live || observer === null) return null;
    let redAlive = 0;
    let blueAlive = 0;
    for (const u of observer.units) {
      if (u.flags.includes("w")) continue;
      if (u.team === "red") redAlive += 1;
      else if (u.team === "blue") blueAlive += 1;
    }
    return { redAlive, blueAlive };
  });
  const liveFocusUnitSummary = $derived.by(() => {
    if (!live || observer === null) return null;
    const u = observer.units[app.replay.focus];
    if (!u) return null;
    const kind = u.flags.includes("m") ? "AI" : "PILOT";
    const status = u.flags.includes("w")
      ? "WRECK"
      : u.flags.includes("s")
        ? "STARTING"
        : u.flags.includes("h")
          ? "HELD"
          : u.flags.includes("p")
            ? "ONLINE"
            : "COLD";
    return `Focus: ${u.callsign} (#${u.id} ${kind} · ${status})`;
  });
  const focusUnitBadge = $derived(
    !live && doc !== null && scorecard !== null
      ? formatReplayFocusUnitBadge(doc, scorecard, app.replay.focus, app.replay.cursorMs)
      : null,
  );
  const topGunFocusIdx = $derived.by(() => {
    if (live || doc === null || !scorecard?.topGun) return null;
    const idx = doc.roster.findIndex((r) => r.callsign === scorecard.topGun!.callsign);
    return idx >= 0 ? idx : null;
  });
  const focusCallsign = $derived(doc?.roster[app.replay.focus]?.callsign ?? null);
  const prevHighlightMs = $derived(
    !live && doc !== null && doc.end_ms > 0
      ? findAdjacentReplayHighlightMs(doc, app.replay.cursorMs, -1)
      : null,
  );
  const nextHighlightMs = $derived(
    !live && doc !== null && doc.end_ms > 0
      ? findAdjacentReplayHighlightMs(doc, app.replay.cursorMs, 1)
      : null,
  );
  const prevWreckMs = $derived(
    !live && doc !== null && doc.end_ms > 0
      ? findAdjacentReplayWreckMs(doc, app.replay.cursorMs, -1)
      : null,
  );
  const nextWreckMs = $derived(
    !live && doc !== null && doc.end_ms > 0
      ? findAdjacentReplayWreckMs(doc, app.replay.cursorMs, 1)
      : null,
  );
  const shotRows = $derived(
    !live && doc !== null ? listReplayShotRows(doc, app.replay.cursorMs, shotFilter, app.replay.focus) : [],
  );
  const shotFilterCounts = $derived.by(() => {
    if (live || doc === null) return { all: 0, hits: 0, focus: 0 };
    return {
      all: listReplayShotRows(doc, app.replay.cursorMs, "all", app.replay.focus).length,
      hits: listReplayShotRows(doc, app.replay.cursorMs, "hits", app.replay.focus).length,
      focus: listReplayShotRows(doc, app.replay.cursorMs, "focus", app.replay.focus).length,
    };
  });
  const unitTeamCounts = $derived.by(() => {
    const units = view?.units ?? [];
    let red = 0;
    let blue = 0;
    for (const u of units) {
      if (u.side === "red") red += 1;
      else if (u.side === "blue") blue += 1;
    }
    return { all: units.length, red, blue } as const;
  });
  const teamLeadBadge = $derived.by(() => {
    if (!scorecard) return null;
    const diff = scorecard.redAlive - scorecard.blueAlive;
    if (diff > 0) return { tone: "red", label: `Red +${diff}` };
    if (diff < 0) return { tone: "blue", label: `Blue +${Math.abs(diff)}` };
    return { tone: "even", label: "Tied" };
  });
  const replayProgressLabel = $derived.by(() => {
    if (live || doc === null || doc.end_ms <= 0) return null;
    const pct = Math.max(0, Math.min(100, Math.round((app.replay.cursorMs / doc.end_ms) * 100)));
    const remSec = Math.max(0, Math.ceil((doc.end_ms - app.replay.cursorMs) / 1000));
    const rm = Math.floor(remSec / 60);
    const rs = remSec % 60;
    return `${pct}% · -${rm}:${String(rs).padStart(2, "0")}`;
  });
  const replayKeyframeLabel = $derived.by(() => {
    if (live || doc === null || doc.keyframes.length === 0) return null;
    let activeIdx = 1;
    for (let i = 0; i < doc.keyframes.length; i += 1) {
      if (doc.keyframes[i]!.t_ms <= app.replay.cursorMs) {
        activeIdx = i + 1;
      } else {
        break;
      }
    }
    return `KF ${activeIdx}/${doc.keyframes.length}`;
  });
  const wreckRows = $derived(
    !live && doc !== null ? listReplayWreckRows(doc, app.replay.cursorMs, app.replay.focus) : [],
  );

  function seekToReplayEvent(tMs: number, focusUnitIdx?: number): void {
    app.replay.playing = false;
    app.replay.seek(tMs);
    if (
      focusUnitIdx !== undefined &&
      doc !== null &&
      focusUnitIdx >= 0 &&
      focusUnitIdx < doc.roster.length
    ) {
      app.replay.focus = focusUnitIdx;
      localReplay?.forget();
    }
  }

  /** Clicking a unit dot on the 2D overview replay canvas focuses that unit directly. */
  function onCanvasClick(ev: MouseEvent): void {
    if (camera !== "overview") return;
    const w = win;
    const c = canvas;
    const d = doc;
    const px = cellPx;
    if (!w || !c || !d || px <= 0) return;
    const rect = c.getBoundingClientRect();
    const scaleX = rect.width > 0 ? c.width / rect.width : 1;
    const scaleY = rect.height > 0 ? c.height / rect.height : 1;
    const mx = (ev.clientX - rect.left) * scaleX;
    const my = (ev.clientY - rect.top) * scaleY;
    const maxDist = Math.max(8, px * 1.8);
    let best: Marker | null = null;
    let bestDistSq = maxDist * maxDist;
    for (const marker of w.markers) {
      if (marker.kind === "spot" || marker.kind === "campaign") continue;
      const cx = marker.x * px + px / 2;
      const cy = (w.h - 1 - marker.y) * px + px / 2;
      const d2 = (mx - cx) * (mx - cx) + (my - cy) * (my - cy);
      if (d2 <= bestDistSq) {
        bestDistSq = d2;
        best = marker;
      }
    }
    if (best !== null) {
      const idx = d.roster.findIndex((r) => r.callsign === best!.designator);
      if (idx >= 0) {
        app.replay.focus = idx;
        localReplay?.forget();
      }
    }
  }

  const CANVAS_MAX = 560;
  const cellPx = $derived(
    win === null ? 0 : Math.max(2, Math.min(12, Math.floor(CANVAS_MAX / Math.max(win.w, win.h, 1)))),
  );

  // Play at `playbackSpeed`× arena time, stopping cleanly at the end.
  $effect(() => {
    if (!app.replay.playing) return;
    const stepMs = Math.max(25, Math.round(PLAY_STEP_MS * playbackSpeed));
    const timer = setInterval(() => {
      const next = app.replay.cursorMs + stepMs;
      app.replay.seek(next);
      if (next >= app.replay.endMs) {
        app.replay.playing = false;
      }
    }, PLAY_STEP_MS);
    return () => clearInterval(timer);
  });

  function cyclePlaybackSpeed(): void {
    if (app.replay.endMs <= 0) return;
    const idx = SPEED_PRESETS.indexOf(playbackSpeed as (typeof SPEED_PRESETS)[number]);
    playbackSpeed = SPEED_PRESETS[(idx + 1) % SPEED_PRESETS.length] ?? 1;
  }

  function jumpDeltaMs(deltaMs: number): void {
    if (app.replay.endMs <= 0) return;
    const target = Math.max(0, Math.min(app.replay.endMs, app.replay.cursorMs + deltaMs));
    app.replay.seek(target);
  }

  function togglePlay(): void {
    if (app.replay.endMs <= 0) {
      app.replay.playing = false;
      return;
    }
    if (app.replay.playing) {
      app.replay.playing = false;
      return;
    }
    if (app.replay.cursorMs >= app.replay.endMs) {
      app.replay.seek(0);
    }
    app.replay.playing = true;
  }

  function onScrub(ev: Event): void {
    if (app.replay.endMs <= 0) return;
    const value = Number((ev.currentTarget as HTMLInputElement).value);
    app.replay.seek(Number.isFinite(value) ? value : 0);
  }

  // The terrain cache, as the cockpit's: painted once per window and map.
  let terrainCanvas: HTMLCanvasElement | null = null;
  let terrainKey = "";
  let terrainGround: ArenaMap | null = null;

  $effect(() => {
    const w = win;
    const c = canvas;
    const g = ground;
    const d = doc;
    const mode = camera;
    const z = zoomPermille;
    const look = lookMdeg;
    const wPx = activeW;
    const hPx = activeH;
    const cursorMs = app.replay.cursorMs;
    const focusIdx = app.replay.focus;
    if (!w || !c || !g || !d) return;
    const ctx = c.getContext("2d");
    if (!ctx) return;

    if (mode !== "overview") {
      c.width = wPx;
      c.height = hPx;
      if (localReplay !== null && typeof ctx.putImageData === "function") {
        localReplay.forget();
        if (localReplay.draw(d, g, d.match, cursorMs, focusIdx, mode, z, look, wPx, hPx)) {
          ctx.putImageData(localReplay.image(), 0, 0);
          return;
        }
      }
      // 2D follow-cam fallback when WASM is unavailable (e.g., jsdom tests).
      ctx.clearRect(0, 0, c.width, c.height);
      ctx.fillStyle = mode === "first_person" ? "#1c2434" : "#121820";
      ctx.fillRect(0, 0, c.width, c.height);
      ctx.fillStyle = "#e6edf3";
      ctx.font = "14px ui-monospace, monospace";
      ctx.fillText(
        `${mode === "iso25d" ? "TACTICAL FOLLOW" : "COCKPIT FOLLOW"} ${focusCallsign ?? ""}`,
        16,
        28,
      );
      return;
    }

    const px = cellPx;
    c.width = w.w * px;
    c.height = w.h * px;
    ctx.clearRect(0, 0, c.width, c.height);
    const key = terrainCacheKey(w, px);
    if (terrainCanvas === null || key !== terrainKey || g !== terrainGround) {
      const off = terrainCanvas ?? document.createElement("canvas");
      off.width = c.width;
      off.height = c.height;
      const tctx = off.getContext("2d");
      if (!tctx) return;
      tctx.clearRect(0, 0, off.width, off.height);
      for (let row = 0; row < w.h; row += 1) {
        const line = w.terrain[row] ?? "";
        for (let col = 0; col < w.w; col += 1) {
          const colour = TERRAIN_COLOURS[line.charAt(col)] ?? "transparent";
          if (colour === "transparent") continue;
          tctx.fillStyle = colour;
          tctx.fillRect(col * px, row * px, px, px);
        }
      }
      terrainCanvas = off;
      terrainKey = key;
      terrainGround = g;
    }
    ctx.drawImage(terrainCanvas, 0, 0);
    // The focus is labelled at every zoom (it takes the lock's place in the
    // plan); every other label as the cockpit's rule places it.
    const labels = labelPlan(w.markers, focusCallsign, px);
    const owns = markerOwners(w.markers);
    for (const [i, marker] of w.markers.entries()) {
      const cx = marker.x * px + px / 2;
      // `marker.y` counts from the SOUTH; the canvas paints north-up.
      const cy = (w.h - 1 - marker.y) * px + px / 2;
      const colour = MARKER_COLOURS[marker.kind];
      if (marker.kind === "spot") {
        if (owns[i] !== true) continue;
        const side = Math.max(4, px * 0.9);
        ctx.lineWidth = 1;
        ctx.strokeStyle = colour;
        ctx.strokeRect(cx - side / 2, cy - side / 2, side, side);
      } else {
        ctx.fillStyle = colour;
        ctx.beginPath();
        ctx.arc(cx, cy, Math.max(2, px * 0.45), 0, Math.PI * 2);
        ctx.fill();
        if (marker.designator === focusCallsign) {
          ctx.lineWidth = Math.max(1, px * 0.2);
          ctx.strokeStyle = "#fff8dc";
          ctx.beginPath();
          ctx.arc(cx, cy, Math.max(4, px * 0.85), 0, Math.PI * 2);
          ctx.stroke();
        }
      }
      if (labels[i] === true) {
        ctx.fillStyle = colour;
        ctx.textBaseline = "middle";
        ctx.font = `${Math.max(8, px)}px ui-monospace, monospace`;
        ctx.fillText(marker.designator, cx + px * 0.8, cy);
      }
    }
  });
</script>

<!-- Capture, so the replay's own keys (its `+` zoom above all, 2026-11-24) are
     spent here before the shell's window handler would open the box with them. -->
<svelte:window onkeydowncapture={onWindowKeydown} />

<div class="replay">
  {#if doc === null || view === null}
    <p class="muted pad">{WAITING_FOR_THE_REPLAY}</p>
  {:else}
    <section class="mapbox" aria-label="replay map">
      <header class="map-head">
        <strong class="head">{view.header}</strong>
        <div class="view-bar" role="group" aria-label="replay camera">
          <button
            type="button"
            class="view-btn"
            class:active={camera === "overview"}
            aria-pressed={camera === "overview"}
            onclick={() => (camera = "overview")}>overview</button
          >
          <button
            type="button"
            class="view-btn"
            class:active={camera === "iso25d"}
            aria-pressed={camera === "iso25d"}
            onclick={() => (camera = "iso25d")}>tactical</button
          >
          <button
            type="button"
            class="view-btn"
            class:active={camera === "first_person"}
            aria-pressed={camera === "first_person"}
            onclick={() => (camera = "first_person")}>cockpit</button
          >
          {#if doc.roster.length > 1}
            <button
              type="button"
              class="ctrl-btn"
              aria-label="previous focus unit"
              title="Follow previous unit (Shift+Tab)"
              onclick={() => stepFocusUnit(-1)}>prev unit</button
            >
            <button
              type="button"
              class="ctrl-btn"
              aria-label="next focus unit"
              title="Follow next unit (Tab)"
              onclick={() => stepFocusUnit(1)}>next unit</button
            >
          {/if}
          {#if camera !== "overview"}
            <button
              type="button"
              class="ctrl-btn"
              class:active={hdMode}
              aria-pressed={hdMode}
              title="Toggle 1280×720 HD / 640×480 standard resolution"
              onclick={toggleHd}>{hdMode ? "1280p" : "640p"}</button
            >
          {/if}
          {#if camera === "iso25d"}
            <button
              type="button"
              class="ctrl-btn"
              aria-label="zoom out"
              disabled={zoomPermille <= 500}
              onclick={zoomOut}>−</button
            >
            <button
              type="button"
              class="ctrl-btn"
              aria-label="reset zoom"
              disabled={zoomPermille === 1000}
              onclick={zoomReset}>{Math.round(zoomPermille / 10)}%</button
            >
            <button
              type="button"
              class="ctrl-btn"
              aria-label="zoom in"
              disabled={zoomPermille >= 2000}
              onclick={zoomIn}>+</button
            >
          {/if}
          {#if camera === "first_person" && lookMdeg !== 0}
            <button
              type="button"
              class="ctrl-btn"
              aria-label="recentre look"
              onclick={() => {
                lookMdeg = 0;
                localReplay?.forget();
              }}>look {Math.round(lookMdeg / 1000)}°</button
            >
          {/if}
        </div>
      </header>
      {#if win === null}
        <p class="muted">{WAITING_FOR_THE_MAP}</p>
      {:else}
        <div class="canvas-wrap">
          <canvas
            bind:this={canvas}
            aria-label="replay window"
            onclick={onCanvasClick}
            onwheel={onCanvasWheel}
            style="width: {camera === 'overview' ? win.w * cellPx : activeW}px; height: {camera === 'overview' ? win.h * cellPx : activeH}px"
          ></canvas>
        </div>
      {/if}
      <p class="label">{view.label}</p>
      {#if live}
        <p class="clock">
          {view.clock}{#if liveTeamTally && observer}
            {@const liveDiff = liveTeamTally.redAlive - liveTeamTally.blueAlive}
            <span class="sc-live-tally" aria-label="live observer team tally"
              > · Red {liveTeamTally.redAlive} vs Blue {liveTeamTally.blueAlive} · In flight: {observer.in_flight} · {liveDiff > 0 ? `Red +${liveDiff}` : liveDiff < 0 ? `Blue +${Math.abs(liveDiff)}` : "Tied"}</span
            >
          {/if}{#if liveFocusUnitSummary}
            <span class="sc-focus" aria-label="live observer focused unit"> · {liveFocusUnitSummary}</span>
          {/if}
          <button
            type="button"
            class="ctrl-btn"
            class:active={showReplayKeys}
            aria-expanded={showReplayKeys}
            onclick={() => (showReplayKeys = !showReplayKeys)}>Keys ?</button
          >
        </p>
        {#if showReplayKeys}
          <div class="replay-keys-strip" aria-label="live observer keyboard shortcuts">
            <span><kbd>v</kbd> Camera</span>
            <span><kbd>Tab</kbd> Next Unit</span>
            <span><kbd>1–6</kbd> Unit</span>
            <span><kbd>z</kbd>/<kbd>Z</kbd> Iso Zoom</span>
            <span><kbd>q</kbd>/<kbd>e</kbd>/<kbd>c</kbd> FP Look</span>
          </div>
        {/if}
      {:else}
        <div class="scrub">
          <button
            type="button"
            class="ctrl-btn"
            aria-label="restart replay"
            title="Jump to start"
            disabled={app.replay.cursorMs <= 0}
            onclick={() => app.replay.seek(0)}>0:00</button
          >
          <button
            type="button"
            class="ctrl-btn"
            aria-label="rewind ten seconds"
            disabled={app.replay.cursorMs <= 0}
            onclick={() => jumpDeltaMs(-10_000)}>-10s</button
          >
          <button
            type="button"
            class="play"
            aria-pressed={app.replay.playing}
            aria-label={app.replay.playing ? "pause" : "play"}
            disabled={doc.end_ms <= 0}
            onclick={togglePlay}>{app.replay.playing ? "pause" : "play"}</button
          >
          <button
            type="button"
            class="ctrl-btn"
            class:active={playbackSpeed !== 1 && doc.end_ms > 0}
            aria-pressed={playbackSpeed !== 1 && doc.end_ms > 0}
            aria-label="playback speed"
            title="Cycle playback speed (0.5x, 1x, 2x, 4x)"
            disabled={doc.end_ms <= 0}
            onclick={cyclePlaybackSpeed}>{playbackSpeed}x</button
          >
          <button
            type="button"
            class="ctrl-btn"
            aria-label="forward ten seconds"
            disabled={app.replay.cursorMs >= doc.end_ms}
            onclick={() => jumpDeltaMs(10_000)}>+10s</button
          >
          <button
            type="button"
            class="ctrl-btn"
            aria-label="jump to end of replay"
            title="Jump to end"
            disabled={app.replay.cursorMs >= doc.end_ms}
            onclick={() => {
              app.replay.playing = false;
              app.replay.seek(doc.end_ms);
            }}>End</button
          >
          <button
            type="button"
            class="ctrl-btn"
            aria-label="previous wreck"
            title="Jump to previous wreck (W)"
            disabled={prevWreckMs === null}
            onclick={() => app.replay.stepWreck(-1)}>prev wreck</button
          >
          <button
            type="button"
            class="ctrl-btn"
            aria-label="previous combat highlight"
            title="Jump to previous hit or wreck ([)"
            disabled={prevHighlightMs === null}
            onclick={() => app.replay.stepHighlight(-1)}>prev hit</button
          >
          <input
            type="range"
            aria-label="arena time"
            min="0"
            max={doc.end_ms}
            step="100"
            disabled={doc.end_ms <= 0}
            value={app.replay.cursorMs}
            oninput={onScrub}
          />
          <button
            type="button"
            class="ctrl-btn"
            aria-label="next combat highlight"
            title="Jump to next hit or wreck (])"
            disabled={nextHighlightMs === null}
            onclick={() => app.replay.stepHighlight(1)}>next hit</button
          >
          <button
            type="button"
            class="ctrl-btn"
            aria-label="next wreck"
            title="Jump to next wreck (w)"
            disabled={nextWreckMs === null}
            onclick={() => app.replay.stepWreck(1)}>next wreck</button
          >
          <button
            type="button"
            class="ctrl-btn"
            class:active={showReplayKeys}
            aria-expanded={showReplayKeys}
            onclick={() => (showReplayKeys = !showReplayKeys)}>Keys ?</button
          >
          <span class="clock">{view.clock}</span>
          {#if replayProgressLabel}
            <span class="clock-progress" aria-label="replay playback progress">{replayProgressLabel}</span>
          {/if}
          {#if replayKeyframeLabel}
            <span class="clock-progress clock-kf" aria-label="replay keyframe index">{replayKeyframeLabel}</span>
          {/if}
        </div>
        {#if showReplayKeys}
          <div class="replay-keys-strip" aria-label="replay keyboard shortcuts">
            <span><kbd>Space</kbd> Play/Pause</span>
            <span><kbd>[</kbd>/<kbd>]</kbd> Prev/Next Hit</span>
            <span><kbd>w</kbd>/<kbd>W</kbd> Next/Prev Wreck</span>
            <span><kbd>Left</kbd>/<kbd>Right</kbd> ±5s (Shift ±1s)</span>
            <span><kbd>0</kbd>/<kbd>Home</kbd> Start · <kbd>Shift+R</kbd>/<kbd>End</kbd> End</span>
            <span><kbd>&lt;</kbd>/<kbd>&gt;</kbd> Speed</span>
            <span><kbd>g</kbd> Top Gun</span>
            <span><kbd>r</kbd> Restart</span>
            <span><kbd>v</kbd> Camera</span>
            <span><kbd>Tab</kbd> Next Unit</span>
            <span><kbd>1–6</kbd> Unit</span>
            <span><kbd>z</kbd>/<kbd>Z</kbd> Iso Zoom</span>
            <span><kbd>q</kbd>/<kbd>e</kbd>/<kbd>c</kbd> FP Look</span>
          </div>
        {/if}
        {#if scorecard && doc.end_ms > 0 && scorecard.pins.length > 0}
          <div class="pin-track" aria-label="combat timeline markers">
            {#each scorecard.pins as pin, pIdx (pIdx)}
              {@const pinActive = Math.abs(app.replay.cursorMs - pin.tMs) <= 250}
              <button
                type="button"
                class="timeline-pin"
                class:wreck={pin.kind === "wreck"}
                class:active={pinActive}
                aria-current={pinActive ? "step" : undefined}
                style="left: {pin.fracPct}%"
                aria-label={`Jump to ${pin.label}`}
                title={pin.label}
                onclick={() => seekToReplayEvent(pin.tMs)}
              ></button>
            {/each}
          </div>
        {/if}
        {#if scorecard}
          <div class="scorecard-strip" aria-label="replay combat scorecard">
            <span class="sc-red"
              >Red {scorecard.redAlive}/{scorecard.redTotal} ({scorecard.redAccuracyPct}% acc)</span
            >
            <span class="sc-blue"
              >Blue {scorecard.blueAlive}/{scorecard.blueTotal} ({scorecard.blueAccuracyPct}% acc)</span
            >
            {#if teamLeadBadge}
              <span class="sc-lead" data-lead={teamLeadBadge.tone} aria-label="replay team lead"
                >{teamLeadBadge.label}</span
              >
            {/if}
            <span class="sc-meta"
              >{scorecard.totalShots} shots · {scorecard.totalHits} hits ({scorecard.overallAccuracyPct}%) · {scorecard.totalWrecks} wrecks</span
            >
            {#if scorecard.topGun}
              <button
                type="button"
                class="sc-topgun"
                class:following={topGunFocusIdx !== null && topGunFocusIdx === app.replay.focus}
                aria-pressed={topGunFocusIdx !== null && topGunFocusIdx === app.replay.focus}
                disabled={topGunFocusIdx !== null && topGunFocusIdx === app.replay.focus}
                aria-label="focus top gun unit"
                title={topGunFocusIdx !== null && topGunFocusIdx === app.replay.focus
                  ? "Already following Top Gun unit"
                  : "Follow Top Gun unit (g)"}
                onclick={() => {
                  if (topGunFocusIdx !== null) {
                    app.replay.focus = topGunFocusIdx;
                    localReplay?.forget();
                  }
                }}>Top Gun: {scorecard.topGun.callsign} ({scorecard.topGun.hits}H / {scorecard.topGun.kills}K)</button
              >
            {/if}
            {#if focusUnitBadge}
              <span class="sc-focus" aria-label="focused replay unit stats">{focusUnitBadge}</span>
            {/if}
            <button
              type="button"
              class="ctrl-btn sc-copy-aar"
              class:active={copiedAar}
              aria-pressed={copiedAar}
              aria-label="copy replay after action report"
              title="Copy match after-action report to clipboard"
              onclick={copyReplayAar}>{copiedAar ? "Copied AAR" : "Copy AAR"}</button
            >
          </div>
        {/if}
      {/if}
      {#if view.legend.length > 0}
        <p class="legendline">{view.legend}</p>
      {/if}
    </section>

    <div class="panes">
      <section class="pane" aria-label="units">
        <div class="units-head">
          <h4 class="pt">units</h4>
          <div class="team-filter" role="group" aria-label="unit team filter">
            {#each ["all", "red", "blue"] as const as side (side)}
              <button
                type="button"
                class="ctrl-btn"
                class:active={teamFilter === side}
                aria-pressed={teamFilter === side}
                disabled={side !== "all" && unitTeamCounts[side] === 0 && teamFilter !== side}
                aria-label={`Filter ${side} units`}
                onclick={() => (teamFilter = side)}
                >{side} ({unitTeamCounts[side]})</button
              >
            {/each}
          </div>
        </div>
        {#each view.units as row, i (i)}
          {#if teamFilter === "all" || row.side === teamFilter}
            {@const uStat = scorecard?.unitStats[i]}
            <p class="line">
              <button
                type="button"
                class="unit"
                class:focus={i === app.replay.focus}
                aria-pressed={i === app.replay.focus}
                onclick={() => {
                  app.replay.focus = i;
                  localReplay?.forget();
                }}>{row.callsign}</button
              >
              <span class="side" data-side={row.side}>{row.side}</span>
              {#if uStat && uStat.shots > 0}
                <span class="ustat">{uStat.hits}H/{uStat.shots}S{uStat.kills > 0 ? ` ${uStat.kills}K` : ""}</span>
              {/if}
              <span class="where">{row.where}</span>
            </p>
          {/if}
        {/each}
      </section>

      {#if live}
        <section class="pane" aria-label="status">
          <h4 class="pt">status</h4>
          {#each view.status as line, i (i)}
            <p class="line">{line}</p>
          {/each}
        </section>
        {:else}
        <section class="pane" aria-label="shots">
          <div class="units-head">
            <h4 class="pt">shots</h4>
            <div class="team-filter" role="group" aria-label="shot outcome filter">
              {#each ["all", "hits", "focus"] as const as mode (mode)}
                <button
                  type="button"
                  class="ctrl-btn"
                  class:active={shotFilter === mode}
                  aria-pressed={shotFilter === mode}
                  aria-label={`Filter ${mode} shots`}
                  onclick={() => (shotFilter = mode)}>{mode} ({shotFilterCounts[mode]})</button
                >
              {/each}
            </div>
          </div>
          {#each shotRows as row, i (i)}
            <button
              type="button"
              class="line event-seek-btn"
              class:hit={row.outcome === "hit"}
              title="Jump replay cursor to this shot and focus shooter"
              onclick={() => seekToReplayEvent(row.tMs, row.shooterIndex)}>{row.text}</button
            >
          {/each}
          {#if shotRows.length === 0}
            <p class="muted">
              {shotFilter === "hits"
                ? "No hits yet."
                : shotFilter === "focus"
                  ? "No shots for focused unit yet."
                  : "No shots yet."}
            </p>
          {/if}
        </section>

        <section class="pane" aria-label="wrecks">
          <h4 class="pt">wrecks</h4>
          {#each wreckRows as row, i (i)}
            <button
              type="button"
              class="line event-seek-btn wreck"
              title="Jump replay cursor to this wreck and focus unit"
              onclick={() => seekToReplayEvent(row.tMs, row.rosterIndex)}>{row.text}</button
            >
          {/each}
          {#if wreckRows.length === 0}
            <p class="muted">No wrecks yet.</p>
          {/if}
        </section>
      {/if}
    </div>

    {#each view.truncation as line, i (i)}
      <p class="cut">{line}</p>
    {/each}
  {/if}
</div>

<style>
  .replay {
    height: 100%;
    overflow-y: auto;
    padding: 0.6rem 0.75rem;
    display: flex;
    flex-direction: column;
    gap: 0.6rem;
  }

  .mapbox {
    border: 1px solid var(--border);
    border-radius: 6px;
    background: var(--bg-panel);
    padding: 0.4rem 0.6rem;
  }

  .mapbox header {
    font-family: var(--font-mono);
    font-size: 0.85rem;
  }

  .map-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.6rem;
    flex-wrap: wrap;
  }

  .view-bar {
    display: inline-flex;
    gap: 0.25rem;
  }

  .view-btn,
  .ctrl-btn {
    background: none;
    border: 1px solid var(--border);
    border-radius: 4px;
    color: var(--fg-muted);
    cursor: pointer;
    font-family: var(--font-mono);
    font-size: 0.72rem;
    padding: 0.05rem 0.45rem;
  }

  .view-btn.active,
  .ctrl-btn.active {
    border-color: var(--accent);
    color: var(--accent);
    font-weight: 600;
  }

  .replay-keys-strip {
    display: flex;
    flex-wrap: wrap;
    gap: 0.35rem 0.7rem;
    margin: 0.15rem 0 0.25rem;
    padding: 0.28rem 0.5rem;
    border-radius: 5px;
    border: 1px solid var(--border);
    background: rgba(15, 23, 42, 0.45);
    font-family: var(--font-mono);
    font-size: 0.7rem;
    color: var(--fg-muted);
  }

  .replay-keys-strip kbd {
    display: inline-block;
    padding: 0.02rem 0.26rem;
    border-radius: 3px;
    border: 1px solid var(--border);
    color: var(--fg);
    font-family: var(--font-mono);
    font-size: 0.66rem;
  }

  .canvas-wrap {
    overflow: auto;
    max-height: 52vh;
    margin: 0.3rem 0;
  }

  .pin-track {
    position: relative;
    height: 12px;
    margin: 0.15rem 0 0.25rem;
    border-radius: 4px;
    background: rgba(148, 163, 184, 0.12);
  }

  .timeline-pin {
    position: absolute;
    top: 1px;
    width: 6px;
    height: 10px;
    transform: translateX(-50%);
    border: none;
    border-radius: 2px;
    background: #fbbf24;
    cursor: pointer;
    padding: 0;
  }

  .timeline-pin.wreck {
    background: #f87171;
    width: 8px;
  }

  .timeline-pin.active {
    outline: 2px solid #fff8dc;
    outline-offset: 1px;
    z-index: 2;
  }

  .scorecard-strip {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.4rem 0.75rem;
    padding: 0.25rem 0.45rem;
    margin-bottom: 0.2rem;
    border: 1px solid var(--border);
    border-radius: 5px;
    background: rgba(15, 23, 42, 0.55);
    font-family: var(--font-mono);
    font-size: 0.74rem;
  }

  .sc-red {
    color: #f87171;
    font-weight: 600;
  }

  .sc-blue {
    color: #60a5fa;
    font-weight: 600;
  }

  .sc-meta {
    color: var(--fg-muted);
  }

  .sc-topgun {
    background: rgba(250, 204, 21, 0.1);
    border: 1px solid rgba(250, 204, 21, 0.35);
    border-radius: 4px;
    padding: 0.04rem 0.4rem;
    color: #fde047;
    font: inherit;
    font-weight: 600;
    cursor: pointer;
  }

  .sc-topgun.following {
    background: rgba(250, 204, 21, 0.24);
    border-color: rgba(250, 204, 21, 0.78);
    color: #fef9c3;
  }

  .sc-focus {
    color: #7dd3fc;
    font-weight: 600;
  }

  .sc-copy-aar {
    margin-left: auto;
  }

  .units-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.35rem;
  }

  .team-filter {
    display: inline-flex;
    gap: 0.2rem;
  }

  .ustat {
    color: #93c5fd;
    margin-right: 0.35rem;
    font-size: 0.72rem;
  }

  canvas {
    image-rendering: pixelated;
    display: block;
    background: var(--bg);
  }

  .label,
  .legendline,
  .cut {
    margin: 0;
    font-family: var(--font-mono);
    font-size: 0.78rem;
    color: var(--fg-muted);
  }

  .scrub {
    display: flex;
    align-items: center;
    gap: 0.5rem;
    margin: 0.3rem 0;
  }

  .scrub input {
    flex: 1;
  }

  .play {
    background: none;
    border: 1px solid var(--border);
    border-radius: 4px;
    color: var(--fg-muted);
    cursor: pointer;
    font: inherit;
    font-size: 0.8rem;
    padding: 0.05rem 0.5rem;
  }

  .clock {
    font-family: var(--font-mono);
    font-size: 0.8rem;
    color: var(--fg-muted);
  }

  .clock-progress {
    font-family: var(--font-mono);
    font-size: 0.72rem;
    color: #93c5fd;
    white-space: nowrap;
  }

  .panes {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(16rem, 1fr));
    gap: 0.6rem;
    align-items: start;
  }

  .pane {
    display: flex;
    flex-direction: column;
    gap: 0.15rem;
    padding: 0.5rem 0.65rem;
    border: 1px solid var(--border);
    border-radius: 6px;
    background: var(--bg-panel);
    min-width: 0;
    overflow-x: auto;
  }

  .pt {
    margin: 0 0 0.1rem;
    font-size: 0.72rem;
    letter-spacing: 0.08em;
    text-transform: uppercase;
    color: var(--fg-muted);
    font-weight: 600;
  }

  .line {
    margin: 0;
    font-family: var(--font-mono);
    font-size: 0.82rem;
    white-space: pre;
  }

  .event-seek-btn {
    background: none;
    border: none;
    padding: 0.04rem 0.2rem;
    border-radius: 3px;
    color: var(--fg);
    text-align: left;
    cursor: pointer;
  }

  .event-seek-btn:hover {
    background: rgba(148, 163, 184, 0.14);
  }

  .event-seek-btn.hit {
    color: #fde68a;
  }

  .event-seek-btn.wreck {
    color: #fca5a5;
  }

  .unit {
    background: none;
    border: none;
    border-bottom: 1px dotted var(--border);
    color: var(--accent);
    cursor: pointer;
    font-family: var(--font-mono);
    font-size: 0.82rem;
    padding: 0;
    min-width: 2.5rem;
    text-align: left;
  }

  .unit.focus {
    font-weight: 700;
  }

  .side {
    display: inline-block;
    min-width: 3rem;
  }

  .side[data-side="red"] {
    color: #e05a5a;
  }

  .side[data-side="blue"] {
    color: #4f7fd1;
  }

  .where {
    color: var(--fg-muted);
  }

  .muted {
    color: var(--fg-muted);
    font-size: 0.85rem;
    margin: 0;
  }

  .pad {
    padding: 0.8rem;
  }

  .sc-lead {
    padding: 0.05rem 0.35rem;
    border-radius: 3px;
    font-weight: 700;
    background: rgba(148, 163, 184, 0.16);
    color: #cbd5e1;
  }

  .sc-lead[data-lead="red"] {
    background: rgba(224, 90, 90, 0.22);
    color: #fca5a5;
  }

  .sc-lead[data-lead="blue"] {
    background: rgba(79, 127, 209, 0.22);
    color: #93c5fd;
  }
</style>
