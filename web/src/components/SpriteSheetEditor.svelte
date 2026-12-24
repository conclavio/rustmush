<script lang="ts">
  // Interactive Pixel Sprite Sheet Editor & Live Animation Player for
  // `crates/mush-pixel/looks/*.json` (`sprites` object, Content Studio PR 20).
  import type { JsonValue } from "$lib/proto";
  import {
    ALL_FACINGS,
    MOVING_MAX_FRAMES,
    MOVING_MIN_FRAMES,
    SPRITE_LIVERY_SCHEMES,
    SPRITE_MAX,
    TEAM_SWATCHES,
    type SpriteFacing,
    type SpriteFrameTarget,
    type SpriteSheetModel,
    type SpriteStarterKind,
    type TeamSwatchId,
    addMovingFrame,
    analyzeSpriteContrast,
    applySpriteMaterialLivery,
    applySpriteSheetToDoc,
    auditSpriteFacingConsistency,
    auditSpriteMuzzlesAgainstUnits,
    autoAnimateStaticFacings,
    buildStarterSpriteSheet,
    copyStillToMovingFrame,
    enhanceSpriteContrast,
    flipSpriteFrameHorizontal,
    floodFillSpriteFrame,
    getSpriteFrameRows,
    mirrorSpriteFacing,
    oppositeHorizontalFacing,
    paintSpritePixel,
    parseSpriteSheet,
    removeMovingFrame,
    removeSpriteMuzzle,
    repairSpriteSheet,
    resizeSpriteSheet,
    resolveMaterialColor,
    resolvePlaybackFrame,
    setSpriteAnchor,
    setSpriteMuzzle,
    shiftSpriteFrame,
    syncSpriteMuzzlesToUnits,
    upgradeToEightFacings,
    validateSpriteSheet,
  } from "$lib/content/sprite-sheet-editor";
  import HealButton from "./HealButton.svelte";

  let {
    documentJson,
    defaultWeaponId = "cannon",
    boundWeaponSlots = [],
    onChange,
    onStatus,
  }: {
    documentJson: JsonValue | null;
    defaultWeaponId?: string;
    boundWeaponSlots?: string[];
    onChange: (nextDoc: JsonValue) => void;
    onStatus?: (msg: string) => void;
  } = $props();

  let selectedFacing = $state<SpriteFacing>("front");
  let frameMode = $state<"still" | "moving" | "wreck">("still");
  let movingIndex = $state<number>(0);
  let toolMode = $state<"paint" | "fill" | "eyedropper" | "anchor" | "muzzle">("paint");
  let activeGlyph = $state<string>("t");
  let mirrorX = $state<boolean>(false);
  let isPainting = $state<boolean>(false);
  let teamSwatch = $state<TeamSwatchId>("cobalt");
  let muzzleWeapon = $state<string>("");

  let playMode = $state<"still" | "moving" | "wreck">("moving");
  let isPlaying = $state<boolean>(false);
  let animStep = $state<number>(0);
  let playbackRate = $state<number>(6);

  const sheet = $derived<SpriteSheetModel | null>(parseSpriteSheet(documentJson));
  const issues = $derived(sheet ? validateSpriteSheet(sheet) : []);
  const errorCount = $derived(issues.filter((i) => i.severity === "error").length);
  const muzzleAudit = $derived(
    sheet && boundWeaponSlots.length > 0
      ? auditSpriteMuzzlesAgainstUnits(sheet, boundWeaponSlots)
      : null,
  );
  const contrastReport = $derived(sheet ? analyzeSpriteContrast(sheet) : null);
  const consistencyAudit = $derived(sheet ? auditSpriteFacingConsistency(sheet) : null);

  const definedFacings = $derived<SpriteFacing[]>(
    sheet ? ALL_FACINGS.filter((f) => Boolean(sheet.facings[f])) : [],
  );

  const effectiveWeaponId = $derived(muzzleWeapon.trim() || defaultWeaponId || "cannon");

  const activeFacingModel = $derived(sheet?.facings[selectedFacing] ?? null);

  const activeTarget = $derived.by<SpriteFrameTarget>(() => {
    if (frameMode === "wreck") {
      if (activeFacingModel?.wreck) {
        return { kind: "facing_wreck", facing: selectedFacing };
      }
      return { kind: "sheet_wreck", index: 0 };
    }
    if (frameMode === "moving") {
      const count = activeFacingModel?.moving.length ?? 1;
      const idx = Math.max(0, Math.min(count - 1, movingIndex));
      return { kind: "moving", facing: selectedFacing, index: idx };
    }
    return { kind: "still", facing: selectedFacing };
  });

  const activeRows = $derived<string[] | null>(
    sheet ? getSpriteFrameRows(sheet, activeTarget) : null,
  );

  const paletteByGlyph = $derived.by(() => {
    const map = new Map<string, string>();
    if (!sheet) return map;
    for (const entry of sheet.palette) {
      map.set(entry.glyph, resolveMaterialColor(entry.material, teamSwatch));
    }
    return map;
  });

  const previewFrame = $derived(
    sheet ? resolvePlaybackFrame(sheet, selectedFacing, playMode, animStep) : null,
  );

  $effect(() => {
    if (sheet && !sheet.facings[selectedFacing] && definedFacings.length > 0) {
      selectedFacing = definedFacings[0]!;
    }
  });

  $effect(() => {
    if (sheet && sheet.palette.length > 0) {
      if (activeGlyph !== "." && !sheet.palette.some((p) => p.glyph === activeGlyph)) {
        activeGlyph = sheet.palette[0]!.glyph;
      }
    }
  });

  $effect(() => {
    if (!isPlaying || !sheet) return;
    const intervalMs = Math.max(80, Math.round(1000 / Math.max(1, playbackRate)));
    const handle = window.setInterval(() => {
      animStep = (animStep + 1) % 120;
    }, intervalMs);
    return () => window.clearInterval(handle);
  });

  function commit(next: SpriteSheetModel | null, msg?: string): void {
    onChange(applySpriteSheetToDoc(documentJson, next));
    if (msg) onStatus?.(msg);
  }

  function handleCreateStarter(kind: SpriteStarterKind): void {
    const starter = buildStarterSpriteSheet(kind, effectiveWeaponId);
    selectedFacing = "front";
    frameMode = "still";
    movingIndex = 0;
    commit(starter, `Created ${kind} starter sprite sheet (16x14).`);
  }

  function handleCellAction(x: number, y: number, altKey = false): void {
    if (!sheet) return;
    if (toolMode === "eyedropper" || altKey) {
      const row = activeRows?.[y] ?? "";
      const picked = x >= 0 && x < row.length ? row[x]! : ".";
      activeGlyph = picked;
      toolMode = "paint";
      onStatus?.(`Sampled sprite glyph '${picked}' at (${x}, ${y}).`);
      return;
    }
    if (toolMode === "anchor") {
      commit(setSpriteAnchor(sheet, x, y), `Moved ground anchor to (${x}, ${y}).`);
      return;
    }
    if (toolMode === "muzzle") {
      commit(
        setSpriteMuzzle(sheet, selectedFacing, effectiveWeaponId, x, y),
        `Placed muzzle "${effectiveWeaponId}" at (${x}, ${y}) on ${selectedFacing}.`,
      );
      return;
    }
    if (toolMode === "fill") {
      commit(
        floodFillSpriteFrame(sheet, activeTarget, x, y, activeGlyph, mirrorX),
        `Flood-filled region at (${x}, ${y}) with '${activeGlyph}'.`,
      );
      return;
    }
    commit(paintSpritePixel(sheet, activeTarget, x, y, activeGlyph, mirrorX));
  }

  function muzzleAt(x: number, y: number): string | null {
    if (!activeFacingModel || frameMode === "wreck") return null;
    for (const [wKey, [mx, my]] of Object.entries(activeFacingModel.muzzles)) {
      if (mx === x && my === y) return wKey;
    }
    return null;
  }
</script>

<svelte:window onmouseup={() => (isPainting = false)} />

<div class="sprite-studio">
  <header class="sprite-header">
    <div>
      <h4>Sprite Sheet Pixel Editor &amp; Animation Player</h4>
      <p class="hint">
        Author closed-palette 11-material pixel sheets (`mush-pixel` D-22-7 / D-22-9), ground anchors, and per-facing weapon muzzles.
      </p>
    </div>
    <div class="starter-btns">
      <button type="button" onclick={() => handleCreateStarter("vehicle")}>Vehicle Sheet</button>
      <button type="button" onclick={() => handleCreateStarter("walker")}>Walker Sheet</button>
      <button type="button" onclick={() => handleCreateStarter("drone")}>Drone Sheet</button>
      <button type="button" onclick={() => handleCreateStarter("corvette")}>Corvette Sheet</button>
      <button type="button" onclick={() => handleCreateStarter("freighter")}>Freighter Sheet</button>
      <button type="button" onclick={() => handleCreateStarter("turret")}>Turret Sheet</button>
      {#if sheet}
        <button type="button" class="danger-btn" onclick={() => commit(null, "Removed hand-drawn sprites.")}>
          Remove Sprites
        </button>
      {/if}
    </div>
  </header>

  {#if !sheet}
    <div class="empty-sheet">
      This look currently renders from its baked 3D model without a custom hand-drawn sprite sheet. Pick a starter sheet template above to author pixel art directly.
    </div>
  {:else}
    {#if issues.length > 0}
      <div class="issue-box" role="status">
        <div class="toolbar-row">
          <strong>{errorCount} Sheet Validation Issue(s)</strong>
          {#if documentJson}
            <HealButton
              doc={documentJson}
              heal={() => applySpriteSheetToDoc(documentJson, repairSpriteSheet(sheet).sheet)}
              onAccept={() => {
                const { sheet: fixed, fixedCount } = repairSpriteSheet(sheet);
                commit(fixed, `Repaired ${fixedCount} sprite sheet issue(s).`);
              }}
            >
              Repair Sheet
            </HealButton>
          {/if}
        </div>
        {#each issues as iss, idx (idx)}
          <div class="issue-line">
            <strong>{iss.severity === "error" ? "Error:" : "Note:"}</strong>
            {iss.message}
          </div>
        {/each}
      </div>
    {/if}

    <div class="sprite-layout">
      <section class="editor-col">
        <div class="toolbar-row">
          <div class="facing-pills" role="tablist" aria-label="Sprite facings">
            {#each definedFacings as f (f)}
              <button
                type="button"
                role="tab"
                aria-selected={selectedFacing === f}
                class="pill"
                class:active={selectedFacing === f}
                onclick={() => {
                  selectedFacing = f;
                  movingIndex = 0;
                }}
              >
                {f}
              </button>
            {/each}
          </div>
          {#if definedFacings.length < 8}
            <button
              type="button"
              onclick={() => commit(upgradeToEightFacings(sheet), "Upgraded sprite sheet to all 8 facings.")}
            >
              Upgrade to 8 Facings
            </button>
          {/if}
          <span class="status-badge" class:err={errorCount > 0}>
            {errorCount === 0 ? "Sheet Valid" : `${errorCount} Sheet Error(s)`}
          </span>
          {#if contrastReport}
            <span class="status-badge" class:err={contrastReport.contrastScore < 70} data-testid="sprite-contrast-bar">
              Contrast {contrastReport.contrastScore}% · Span {contrastReport.luminanceSpan} · Team {contrastReport.teamPixelPct}%
            </span>
            {#if contrastReport.contrastScore < 100}
              <button
                type="button"
                onclick={() => {
                  const res = enhanceSpriteContrast(sheet);
                  if (res.modifiedPixels > 0) {
                    commit(res.sheet, `Enhanced sprite contrast (${res.modifiedPixels} pixels updated).`);
                  }
                }}
              >
                Boost Contrast
              </button>
            {/if}
          {/if}
          {#if consistencyAudit}
            <span
              class="status-badge"
              class:err={consistencyAudit.consistencyScore < 85}
              data-testid="sprite-consistency-bar"
            >
              8-Facing {consistencyAudit.consistencyScore}% · {consistencyAudit.authoredFacingCount}/8 · Drift {consistencyAudit.scaleDriftPct}%
            </span>
            {#if consistencyAudit.staticAnimationFacings.length > 0}
              <button
                type="button"
                onclick={() => {
                  const res = autoAnimateStaticFacings(sheet);
                  if (res.animatedFacingsCount > 0) {
                    commit(
                      res.sheet,
                      `Auto-animated ${res.animatedFacingsCount} static facing(s) (${res.modifiedPixels} pixels updated).`,
                    );
                  }
                }}
              >
                Animate Static Frames
              </button>
            {/if}
          {/if}
        </div>

        <div class="toolbar-row" data-testid="sprite-livery-presets" aria-label="Material livery schemes">
          <span class="hint">Livery:</span>
          {#each SPRITE_LIVERY_SCHEMES as scheme (scheme.id)}
            <button
              type="button"
              title={scheme.summary}
              onclick={() => {
                const res = applySpriteMaterialLivery(sheet, scheme.id);
                if (res.changedEntries > 0) {
                  commit(
                    res.sheet,
                    `Applied ${scheme.shortLabel} livery (${res.changedEntries} palette binding(s) updated).`,
                  );
                } else {
                  onStatus?.(`${scheme.shortLabel} livery already active.`);
                }
              }}
            >
              {scheme.shortLabel}
            </button>
          {/each}
        </div>

        <div class="toolbar-row">
          <div class="pose-pills" aria-label="Pose selector">
            <button
              type="button"
              class="pill"
              class:active={frameMode === "still"}
              onclick={() => (frameMode = "still")}
            >
              Still
            </button>
            {#if activeFacingModel}
              {#each activeFacingModel.moving as _, idx (idx)}
                <button
                  type="button"
                  class="pill"
                  class:active={frameMode === "moving" && movingIndex === idx}
                  onclick={() => {
                    frameMode = "moving";
                    movingIndex = idx;
                  }}
                >
                  Move #{idx + 1}
                </button>
              {/each}
              {#if activeFacingModel.moving.length < MOVING_MAX_FRAMES}
                <button
                  type="button"
                  onclick={() => {
                    const next = addMovingFrame(sheet, selectedFacing);
                    frameMode = "moving";
                    movingIndex = (next.facings[selectedFacing]?.moving.length ?? 1) - 1;
                    commit(next, `Added moving frame on ${selectedFacing}.`);
                  }}
                >
                  + Frame
                </button>
              {/if}
              {#if activeFacingModel.moving.length > MOVING_MIN_FRAMES && frameMode === "moving"}
                <button
                  type="button"
                  onclick={() => {
                    const next = removeMovingFrame(sheet, selectedFacing, movingIndex);
                    movingIndex = Math.max(0, movingIndex - 1);
                    commit(next, `Removed moving frame from ${selectedFacing}.`);
                  }}
                >
                  - Frame
                </button>
              {/if}
            {/if}
            <button
              type="button"
              class="pill"
              class:active={frameMode === "wreck"}
              onclick={() => (frameMode = "wreck")}
            >
              Wreck
            </button>
          </div>
        </div>

        <div class="toolbar-row">
          <div class="tool-group">
            <button
              type="button"
              class="pill"
              class:active={toolMode === "paint"}
              onclick={() => (toolMode = "paint")}
            >
              Paint
            </button>
            <button
              type="button"
              class="pill"
              class:active={toolMode === "fill"}
              onclick={() => (toolMode = "fill")}
            >
              Fill
            </button>
            <button
              type="button"
              class="pill"
              class:active={toolMode === "eyedropper"}
              onclick={() => (toolMode = "eyedropper")}
              title="Sample material glyph from canvas (or Alt+Click)"
            >
              Eyedropper
            </button>
            <button
              type="button"
              class="pill"
              class:active={toolMode === "anchor"}
              onclick={() => (toolMode = "anchor")}
            >
              Set Anchor ({sheet.anchor[0]},{sheet.anchor[1]})
            </button>
            <button
              type="button"
              class="pill"
              class:active={toolMode === "muzzle"}
              onclick={() => (toolMode = "muzzle")}
            >
              Place Muzzle
            </button>
          </div>
          {#if toolMode === "muzzle"}
            <input
              type="text"
              class="muzzle-input"
              placeholder="weapon id"
              value={effectiveWeaponId}
              oninput={(e) => (muzzleWeapon = (e.currentTarget as HTMLInputElement).value)}
            />
          {/if}
          <label class="inline-check">
            <input type="checkbox" bind:checked={mirrorX} />
            <span>Mirror X</span>
          </label>
          <label class="dim-input">
            <span>W</span>
            <input
              type="number"
              min="4"
              max={SPRITE_MAX}
              value={sheet.width}
              onchange={(e) =>
                commit(
                  resizeSpriteSheet(
                    sheet,
                    Number((e.currentTarget as HTMLInputElement).value) || sheet.width,
                    sheet.height,
                  ),
                )}
            />
          </label>
          <label class="dim-input">
            <span>H</span>
            <input
              type="number"
              min="4"
              max={SPRITE_MAX}
              value={sheet.height}
              onchange={(e) =>
                commit(
                  resizeSpriteSheet(
                    sheet,
                    sheet.width,
                    Number((e.currentTarget as HTMLInputElement).value) || sheet.height,
                  ),
                )}
            />
          </label>
        </div>

        <div class="toolbar-row" aria-label="Frame transform tools">
          <span class="hint">Frame:</span>
          <button
            type="button"
            title="Shift frame left 1px"
            onclick={() => commit(shiftSpriteFrame(sheet, activeTarget, -1, 0), "Shifted frame left 1px.")}
          >
            ←
          </button>
          <button
            type="button"
            title="Shift frame right 1px"
            onclick={() => commit(shiftSpriteFrame(sheet, activeTarget, 1, 0), "Shifted frame right 1px.")}
          >
            →
          </button>
          <button
            type="button"
            title="Shift frame up 1px"
            onclick={() => commit(shiftSpriteFrame(sheet, activeTarget, 0, -1), "Shifted frame up 1px.")}
          >
            ↑
          </button>
          <button
            type="button"
            title="Shift frame down 1px"
            onclick={() => commit(shiftSpriteFrame(sheet, activeTarget, 0, 1), "Shifted frame down 1px.")}
          >
            ↓
          </button>
          <button
            type="button"
            onclick={() => commit(flipSpriteFrameHorizontal(sheet, activeTarget), "Flipped frame horizontally.")}
          >
            Flip H
          </button>
          {#if frameMode === "moving"}
            <button
              type="button"
              onclick={() =>
                commit(
                  copyStillToMovingFrame(sheet, selectedFacing, movingIndex),
                  `Copied still frame into Move #${movingIndex + 1}.`,
                )}
            >
              Copy Still
            </button>
          {/if}
          {#if oppositeHorizontalFacing(selectedFacing)}
            {@const oppFacing = oppositeHorizontalFacing(selectedFacing)!}
            <button
              type="button"
              title={`Horizontally mirror ${selectedFacing} still, moving frames, and muzzles onto ${oppFacing}`}
              onclick={() =>
                commit(
                  mirrorSpriteFacing(sheet, selectedFacing, oppFacing),
                  `Mirrored ${selectedFacing} facing onto ${oppFacing}.`,
                )}
            >
              Mirror → {oppFacing}
            </button>
          {/if}
        </div>

        <div class="palette-strip" aria-label="Material brush palette">
          <button
            type="button"
            class="brush-chip"
            class:selected={activeGlyph === "."}
            onclick={() => {
              toolMode = "paint";
              activeGlyph = ".";
            }}
          >
            <span class="swatch empty">.</span>
            <span>Erase</span>
          </button>
          {#each sheet.palette as entry (entry.glyph)}
            <button
              type="button"
              class="brush-chip"
              class:selected={activeGlyph === entry.glyph && toolMode === "paint"}
              onclick={() => {
                toolMode = "paint";
                activeGlyph = entry.glyph;
              }}
            >
              <span
                class="swatch"
                style:background={resolveMaterialColor(entry.material, teamSwatch)}
              >
                {entry.glyph}
              </span>
              <span>{entry.material}</span>
            </button>
          {/each}
        </div>

        {#if activeRows}
          <div
            class="pixel-grid"
            role="grid"
            aria-label="Sprite pixel canvas"
            style:--cols={sheet.width}
          >
            {#each activeRows as row, y (y)}
              {#each [...row] as ch, x (`${y}-${x}`)}
                {@const isAnchor = sheet.anchor[0] === x && sheet.anchor[1] === y}
                {@const muzzleKey = muzzleAt(x, y)}
                {@const fill = ch === "." ? "rgba(255,255,255,0.03)" : (paletteByGlyph.get(ch) ?? "#b42334")}
                <button
                  type="button"
                  class="px-cell"
                  class:anchor-cell={isAnchor}
                  class:muzzle-cell={Boolean(muzzleKey)}
                  title={`(${x}, ${y}) ${ch === "." ? "empty" : ch}${isAnchor ? " [anchor]" : ""}${muzzleKey ? ` [muzzle:${muzzleKey}]` : ""}`}
                  style:background={fill}
                  onmousedown={(e) => {
                    isPainting = toolMode === "paint" && !e.altKey;
                    handleCellAction(x, y, e.altKey);
                  }}
                  onmouseenter={() => {
                    if (isPainting && toolMode === "paint") handleCellAction(x, y);
                  }}
                >
                  {#if muzzleKey}
                    M
                  {:else if isAnchor}
                    A
                  {/if}
                </button>
              {/each}
            {/each}
          </div>
        {/if}
      </section>

      <aside class="preview-col">
        <h5>Live Animation Preview</h5>
        <div class="team-bar" aria-label="Team color preview">
          {#each TEAM_SWATCHES as sw (sw.id)}
            <button
              type="button"
              class="team-btn"
              class:active={teamSwatch === sw.id}
              onclick={() => (teamSwatch = sw.id)}
            >
              <span class="team-dot" style:background={sw.mid}></span>
              {sw.label}
            </button>
          {/each}
        </div>

        <div class="preview-stage">
          {#if previewFrame}
            <svg
              viewBox={`0 0 ${sheet.width} ${sheet.height}`}
              class="preview-svg"
              aria-label="Animated sprite preview"
            >
              {#each previewFrame.rows as row, y (y)}
                {#each [...row] as ch, x (`p-${y}-${x}`)}
                  {#if ch !== "."}
                    <rect
                      {x}
                      {y}
                      width="1"
                      height="1"
                      fill={paletteByGlyph.get(ch) ?? "#f85149"}
                    />
                  {/if}
                {/each}
              {/each}
              <line
                x1={sheet.anchor[0] + 0.5}
                y1={Math.max(0, sheet.anchor[1] - 0.5)}
                x2={sheet.anchor[0] + 0.5}
                y2={Math.min(sheet.height, sheet.anchor[1] + 1.5)}
                stroke="#3fb950"
                stroke-width="0.25"
              />
            </svg>
          {/if}
        </div>

        <div class="play-controls">
          <div class="pose-pills">
            <button
              type="button"
              class="pill"
              class:active={playMode === "still"}
              onclick={() => (playMode = "still")}
            >
              Still
            </button>
            <button
              type="button"
              class="pill"
              class:active={playMode === "moving"}
              onclick={() => (playMode = "moving")}
            >
              Moving
            </button>
            <button
              type="button"
              class="pill"
              class:active={playMode === "wreck"}
              onclick={() => (playMode = "wreck")}
            >
              Wreck
            </button>
          </div>
          <div class="play-actions">
            <button type="button" onclick={() => (isPlaying = !isPlaying)}>
              {isPlaying ? "Pause" : "Play"}
            </button>
            <button type="button" onclick={() => (animStep = (animStep + 1) % 120)}>
              Step Frame
            </button>
            <span class="rate-meta">Step {animStep}</span>
          </div>
          <label class="rate-slider">
            <span>Playback Rate: {playbackRate} frames/s</span>
            <input type="range" min="2" max="12" step="1" bind:value={playbackRate} />
          </label>
        </div>

        {#if activeFacingModel}
          <div class="muzzle-list">
            <h6>Facing Muzzles ({selectedFacing})</h6>
            {#if muzzleAudit && muzzleAudit.findings.length > 0}
              <div class="issue-box" data-testid="sprite-muzzle-audit">
                <div class="toolbar-row">
                  <span>Muzzle Sync: {muzzleAudit.score}% ({muzzleAudit.findings.length} mismatch)</span>
                  {#if documentJson}
                    <HealButton
                      doc={documentJson}
                      heal={() => applySpriteSheetToDoc(documentJson, syncSpriteMuzzlesToUnits(sheet, boundWeaponSlots).sheet)}
                      onAccept={() => {
                        const { sheet: synced, fixedCount } = syncSpriteMuzzlesToUnits(sheet, boundWeaponSlots);
                        commit(synced, `Synced ${fixedCount} sprite muzzle pin(s) to bound unit weapons.`);
                      }}
                    >
                      Sync Muzzles
                    </HealButton>
                  {/if}
                </div>
              </div>
            {/if}
            {#if Object.keys(activeFacingModel.muzzles).length === 0}
              <p class="hint">No muzzle pins on this facing.</p>
            {:else}
              {#each Object.entries(activeFacingModel.muzzles) as [wKey, [mx, my]] (wKey)}
                <div class="muzzle-row">
                  <code>{wKey}</code>
                  <span>({mx}, {my})</span>
                  <button
                    type="button"
                    class="x-btn"
                    onclick={() => commit(removeSpriteMuzzle(sheet, selectedFacing, wKey))}
                  >
                    ×
                  </button>
                </div>
              {/each}
            {/if}
          </div>
        {/if}
      </aside>
    </div>
  {/if}
</div>

<style>
  .sprite-studio {
    display: flex;
    flex-direction: column;
    gap: 0.65rem;
    padding: 0.65rem;
    background: rgba(255, 255, 255, 0.02);
    border: 1px solid var(--border, #2a2f3a);
    border-radius: 6px;
  }

  .sprite-header {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 0.5rem;
  }

  .sprite-header h4,
  .preview-col h5,
  .muzzle-list h6 {
    margin: 0;
  }

  .hint {
    margin: 0.15rem 0 0;
    font-size: 0.8rem;
    color: var(--muted, #8b949e);
  }

  .starter-btns,
  .toolbar-row,
  .facing-pills,
  .pose-pills,
  .tool-group,
  .play-actions,
  .team-bar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.35rem;
  }

  .sprite-studio button {
    background: #161b22;
    color: #e6edf3;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 0.22rem 0.5rem;
    font: inherit;
    font-size: 0.8rem;
    cursor: pointer;
  }

  .sprite-studio button.active,
  .sprite-studio button.selected {
    border-color: #58a6ff;
    background: rgba(88, 166, 255, 0.2);
  }

  .danger-btn {
    border-color: #f85149 !important;
    color: #ffa198 !important;
  }

  .empty-sheet {
    padding: 0.9rem;
    border: 1px dashed #30363d;
    border-radius: 6px;
    color: var(--muted, #8b949e);
  }

  .issue-box {
    padding: 0.45rem 0.6rem;
    border: 1px solid #f85149;
    background: rgba(248, 81, 73, 0.12);
    border-radius: 4px;
    font-size: 0.82rem;
  }

  .status-badge {
    margin-left: auto;
    padding: 0.15rem 0.45rem;
    border-radius: 999px;
    background: rgba(63, 185, 80, 0.18);
    color: #7ee787;
    font-size: 0.78rem;
  }

  .status-badge.err {
    background: rgba(248, 81, 73, 0.2);
    color: #ffa198;
  }

  .sprite-layout {
    display: grid;
    grid-template-columns: minmax(0, 1.7fr) minmax(220px, 0.9fr);
    gap: 0.75rem;
    align-items: start;
  }

  .editor-col,
  .preview-col {
    display: flex;
    flex-direction: column;
    gap: 0.5rem;
  }

  .inline-check,
  .dim-input {
    display: inline-flex;
    align-items: center;
    gap: 0.25rem;
    font-size: 0.8rem;
  }

  .dim-input input,
  .muzzle-input {
    width: 3.6rem;
    background: #0d1117;
    color: #e6edf3;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 0.15rem 0.3rem;
    font: inherit;
  }

  .muzzle-input {
    width: 7.5rem;
  }

  .palette-strip {
    display: flex;
    flex-wrap: wrap;
    gap: 0.28rem;
  }

  .brush-chip {
    display: inline-flex;
    align-items: center;
    gap: 0.3rem;
    padding: 0.15rem 0.4rem !important;
  }

  .swatch {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    width: 1.05rem;
    height: 1.05rem;
    border-radius: 3px;
    font-family: monospace;
    font-size: 0.72rem;
    color: #0d1117;
    font-weight: 700;
    border: 1px solid rgba(255, 255, 255, 0.22);
  }

  .swatch.empty {
    background: transparent;
    color: #8b949e;
  }

  .pixel-grid {
    display: grid;
    grid-template-columns: repeat(var(--cols), minmax(14px, 24px));
    gap: 1px;
    padding: 0.4rem;
    background: #090d13;
    border: 1px solid #30363d;
    border-radius: 6px;
    overflow: auto;
    user-select: none;
  }

  .px-cell {
    aspect-ratio: 1 / 1;
    padding: 0 !important;
    border: 1px solid rgba(255, 255, 255, 0.06) !important;
    border-radius: 2px !important;
    font-size: 0.64rem !important;
    font-weight: 700;
    color: #ffffff !important;
    text-shadow: 0 0 2px #000;
  }

  .px-cell.anchor-cell {
    box-shadow: inset 0 0 0 2px #3fb950;
  }

  .px-cell.muzzle-cell {
    box-shadow: inset 0 0 0 2px #f85149;
  }

  .preview-col {
    padding: 0.55rem;
    background: #0d1117;
    border: 1px solid #30363d;
    border-radius: 6px;
  }

  .team-btn {
    display: inline-flex;
    align-items: center;
    gap: 0.25rem;
    font-size: 0.75rem !important;
  }

  .team-dot {
    width: 0.65rem;
    height: 0.65rem;
    border-radius: 50%;
  }

  .preview-stage {
    display: flex;
    align-items: center;
    justify-content: center;
    min-height: 170px;
    background: radial-gradient(circle at center, #141c28, #080b10);
    border: 1px solid #263040;
    border-radius: 6px;
    padding: 0.5rem;
  }

  .preview-svg {
    width: 150px;
    height: 150px;
    image-rendering: pixelated;
    shape-rendering: crispEdges;
  }

  .play-controls {
    display: flex;
    flex-direction: column;
    gap: 0.4rem;
  }

  .rate-meta {
    font-family: monospace;
    font-size: 0.75rem;
    color: #8b949e;
  }

  .rate-slider {
    display: flex;
    flex-direction: column;
    gap: 0.15rem;
    font-size: 0.78rem;
  }

  .muzzle-list {
    display: flex;
    flex-direction: column;
    gap: 0.25rem;
    border-top: 1px solid #21262d;
    padding-top: 0.45rem;
  }

  .muzzle-row {
    display: flex;
    align-items: center;
    gap: 0.4rem;
    font-size: 0.78rem;
  }

  .x-btn {
    margin-left: auto;
    padding: 0.05rem 0.35rem !important;
  }

  @media (max-width: 900px) {
    .sprite-layout {
      grid-template-columns: 1fr;
    }
  }
</style>
