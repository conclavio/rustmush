<script lang="ts">
  // Visual Unit Look, Interactive 24x16 Damage Paper-Doll Painter, Baked Model
  // Catalog Picker, and Unit Coverage Inspector (Content Studio PR 13).
  import type { JsonValue } from "$lib/proto";
  import type { CatalogData, ModelCatalogEntry } from "$lib/content/store";
  import SpriteSheetEditor from "./SpriteSheetEditor.svelte";
  import {
    analyzeDollCoverage,
    applyUnitLookToDoc,
    auditCatalogLookCoverage,
    auditLookUnitBinding,
    buildArchetypeDoll,
    buildStarterDoll,
    buildUnitFittedDoll,
    computeUnitLookCoverage,
    countDollGlyphs,
    DOLL_ARCHETYPE_STAMPS,
    DOLL_MAX_H,
    DOLL_MAX_W,
    type DollArchetypeStampId,
    dollCellColor,
    type DollLegendEntry,
    type DollViewKind,
    flipDollHorizontal,
    floodFillDoll,
    mirrorLeftToRightDoll,
    paintDollCell,
    parseUnitLook,
    pruneUnusedLegend,
    resizeDollGrid,
    sampleDollGlyph,
    shiftDollGrid,
    syncLookToBoundUnits,
    type UnitLookModel,
    validateUnitLook,
  } from "$lib/content/look-editor";
  import {
    analyzeLookVisualReadiness,
    auditLookSilhouette,
    autoCenterLookFrames,
    healLookVisualQuality,
    syncLookSizeToModel,
  } from "$lib/content/look-silhouette-audit";

  let {
    documentJson,
    catalog,
    onChange,
    onStatus,
  }: {
    documentJson: JsonValue | null;
    catalog: CatalogData;
    onChange: (nextDoc: JsonValue) => void;
    onStatus?: (msg: string) => void;
  } = $props();

  let activeSubMode = $state<"doll" | "sprites">("doll");
  let dollTool = $state<"paint" | "fill" | "eyedropper">("paint");
  let selectedStampId = $state<DollArchetypeStampId>("freighter_hull");
  let activeGlyph = $state<string>("F");
  let mirrorSymmetry = $state<boolean>(true);
  let damagePreviewPct = $state<number>(0);
  let isPainting = $state<boolean>(false);
  let modelFilter = $state<string>("");
  let newLegendGlyph = $state<string>("A");
  let newLegendSection = $state<string>("hull");
  let newLegendFacet = $state<string>("");
  let newWeaponKey = $state<string>("");
  let newWeaponShort = $state<string>("");
  let customUnitId = $state<string>("");

  const look = $derived<UnitLookModel | null>(parseUnitLook(documentJson));
  const issues = $derived(look ? validateUnitLook(look, catalog.models) : []);
  const errorCount = $derived(issues.filter((i) => i.severity === "error").length);
  const glyphCounts = $derived(look?.doll ? countDollGlyphs(look.doll) : {});
  const dollCoverage = $derived(analyzeDollCoverage(look?.doll ?? null));
  const coverage = $derived(computeUnitLookCoverage(catalog));
  const catalogLookCoverage = $derived(auditCatalogLookCoverage(catalog));
  const silhouetteAudit = $derived(
    documentJson ? auditLookSilhouette(documentJson, catalog.models) : null,
  );
  const visualReadiness = $derived(
    documentJson ? analyzeLookVisualReadiness(documentJson, catalog.models) : null,
  );
  const unitBindingAudit = $derived(
    look ? auditLookUnitBinding(look, catalog.units) : null,
  );

  const filteredModels = $derived<ModelCatalogEntry[]>(
    catalog.models.filter((m) => {
      const q = modelFilter.trim().toLowerCase();
      if (!q) return true;
      return (
        m.id.toLowerCase().includes(q) ||
        m.asset_pack.toLowerCase().includes(q)
      );
    }),
  );

  const selectedModelMeta = $derived<ModelCatalogEntry | null>(
    look?.model ? (catalog.models.find((m) => m.id === look.model) ?? null) : null,
  );

  $effect(() => {
    if (look?.doll && look.doll.legend.length > 0) {
      if (activeGlyph !== "." && !look.doll.legend.some((e) => e.glyph === activeGlyph)) {
        activeGlyph = look.doll.legend[0]!.glyph;
      }
    }
  });

  function commit(next: UnitLookModel, message?: string): void {
    onChange(applyUnitLookToDoc(documentJson, next));
    if (message) onStatus?.(message);
  }

  function handlePaintCell(x: number, y: number): void {
    if (!look?.doll) return;
    const nextDoll = paintDollCell(look.doll, x, y, activeGlyph, mirrorSymmetry);
    commit({ ...look, doll: nextDoll });
  }

  function handleDollCellDown(x: number, y: number, event: MouseEvent): void {
    if (!look?.doll) return;
    if (dollTool === "eyedropper" || event.altKey) {
      const picked = sampleDollGlyph(look.doll, x, y);
      activeGlyph = picked;
      dollTool = "paint";
      onStatus?.(`Sampled paper-doll glyph '${picked}' at (${x}, ${y}).`);
      return;
    }
    if (dollTool === "fill") {
      const nextDoll = floodFillDoll(look.doll, x, y, activeGlyph, mirrorSymmetry);
      if (nextDoll !== look.doll) {
        commit({ ...look, doll: nextDoll }, `Flood-filled paper-doll at (${x}, ${y}) with '${activeGlyph}'.`);
      }
      return;
    }
    isPainting = true;
    handlePaintCell(x, y);
  }

  function handleShiftDoll(dx: number, dy: number): void {
    if (!look?.doll) return;
    commit({ ...look, doll: shiftDollGrid(look.doll, dx, dy) }, `Shifted paper-doll by (${dx}, ${dy}).`);
  }

  function handleFlipDollHorizontal(): void {
    if (!look?.doll) return;
    commit({ ...look, doll: flipDollHorizontal(look.doll) }, "Flipped paper-doll horizontally.");
  }

  function handleMirrorLeftToRight(): void {
    if (!look?.doll) return;
    commit(
      { ...look, doll: mirrorLeftToRightDoll(look.doll) },
      "Mirrored paper-doll left half onto right half with semantic facet pairs.",
    );
  }

  function handleApplyArchetypeStamp(): void {
    if (!look) return;
    const stamped = buildArchetypeDoll(selectedStampId);
    activeGlyph = stamped.legend[0]?.glyph ?? "F";
    commit({ ...look, doll: stamped }, `Stamped ${selectedStampId} paper-doll archetype.`);
  }

  function handleResize(nextW: number, nextH: number): void {
    if (!look?.doll) return;
    commit({ ...look, doll: resizeDollGrid(look.doll, nextW, nextH) });
  }

  function handleStarterTemplate(kind: DollViewKind): void {
    if (!look) return;
    const starter = buildStarterDoll(kind);
    activeGlyph = starter.legend[0]?.glyph ?? "F";
    commit({ ...look, doll: starter }, `Applied ${kind} starter paper-doll template.`);
  }

  function handlePruneLegend(): void {
    if (!look?.doll) return;
    const pruned = pruneUnusedLegend(look.doll);
    commit({ ...look, doll: pruned }, "Pruned unused legend glyphs.");
  }

  function handleAddLegend(): void {
    if (!look?.doll) return;
    const glyph = newLegendGlyph.trim().slice(0, 1);
    const section = newLegendSection.trim();
    if (!glyph || glyph === "." || !section) return;
    if (look.doll.legend.some((e) => e.glyph === glyph)) return;
    const nextEntry: DollLegendEntry = {
      glyph,
      section,
      facet: newLegendFacet.trim() ? newLegendFacet.trim() : null,
    };
    activeGlyph = glyph;
    commit({
      ...look,
      doll: { ...look.doll, legend: [...look.doll.legend, nextEntry] },
    });
    newLegendGlyph = "";
    newLegendFacet = "";
  }

  function handleRemoveLegend(glyph: string): void {
    if (!look?.doll) return;
    const nextRows = look.doll.rows.map((r) => r.split(glyph).join("."));
    const nextLegend = look.doll.legend.filter((e) => e.glyph !== glyph);
    commit({ ...look, doll: { ...look.doll, rows: nextRows, legend: nextLegend } });
  }

  function handleToggleUnit(unitId: string): void {
    if (!look) return;
    const has = look.units.includes(unitId);
    const nextUnits = has
      ? look.units.filter((u) => u !== unitId)
      : [...look.units, unitId];
    commit({ ...look, units: nextUnits });
  }

  function handleAddCustomUnit(): void {
    if (!look) return;
    const uid = customUnitId.trim();
    if (!uid || look.units.includes(uid)) return;
    commit({ ...look, units: [...look.units, uid] });
    customUnitId = "";
  }

  function handleApplyModel(m: ModelCatalogEntry, matchSize: boolean): void {
    if (!look) return;
    commit(
      {
        ...look,
        model: m.id,
        sizeWidthCm: matchSize ? m.size_cm[0] : look.sizeWidthCm,
        sizeHeightCm: matchSize ? m.size_cm[1] : look.sizeHeightCm,
      },
      `Assigned baked model ${m.id}${matchSize ? " and matched dimensions" : ""}.`,
    );
  }

  function handleClearModel(): void {
    if (!look || !look.model) return;
    commit({ ...look, model: "" }, "Detached baked 3D model from unit look.");
  }

  function handleFitDollToBoundUnits(): void {
    if (!look) return;
    const bound = catalog.units.filter((u) => look.units.includes(u.unit_id));
    const sections = Array.from(
      new Set(bound.flatMap((u) => u.sections ?? []).filter((s) => s.trim().length > 0)),
    );
    if (sections.length === 0) return;
    const viewKind: DollViewKind = bound.some((u) => u.class === "walker")
      ? "upright"
      : (look.doll?.view ?? "top");
    const fitted = buildUnitFittedDoll(sections, viewKind);
    activeGlyph = fitted.legend[0]?.glyph ?? "F";
    commit(
      { ...look, doll: fitted },
      `Auto-fitted ${viewKind} paper-doll to ${sections.length} bound unit section(s).`,
    );
  }

  function handleAddWeaponLabel(): void {
    if (!look) return;
    const k = newWeaponKey.trim();
    const v = newWeaponShort.trim();
    if (!k || !v) return;
    commit({ ...look, weapons: { ...look.weapons, [k]: v } });
    newWeaponKey = "";
    newWeaponShort = "";
  }

  function handleRemoveWeaponLabel(key: string): void {
    if (!look) return;
    const nextWeapons = { ...look.weapons };
    delete nextWeapons[key];
    commit({ ...look, weapons: nextWeapons });
  }

  function legendIndexFor(ch: string): number {
    if (!look?.doll) return -1;
    return look.doll.legend.findIndex((e) => e.glyph === ch);
  }

  function legendTitleFor(ch: string): string {
    if (ch === "." || ch === " ") return "Empty cell";
    const entry = look?.doll?.legend.find((e) => e.glyph === ch);
    if (!entry) return `Unmapped glyph '${ch}'`;
    return `${entry.glyph}: ${entry.section}${entry.facet ? "." + entry.facet : ""}`;
  }
</script>

<svelte:window onmouseup={() => (isPainting = false)} />

{#if !look}
  <div class="look-empty">
    Select a unit look document (<code>crates/mush-pixel/looks/*.json</code>) from the Document picker above to edit its paper-doll grid, dimensions, baked 3D model, and unit bindings.
  </div>
{:else}
  <div class="look-studio">
    <div class="look-summary-bar">
      <div class="meta-fields">
        <label>
          <span>Label</span>
          <input
            type="text"
            value={look.label}
            oninput={(e) => commit({ ...look, label: (e.currentTarget as HTMLInputElement).value })}
          />
        </label>
        <label class="short-field">
          <span>Badge</span>
          <input
            type="text"
            maxlength="6"
            value={look.short}
            oninput={(e) => commit({ ...look, short: (e.currentTarget as HTMLInputElement).value })}
          />
        </label>
        <label class="num-field">
          <span>Width (cm)</span>
          <input
            type="number"
            min="1"
            max="100000"
            value={look.sizeWidthCm}
            oninput={(e) =>
              commit({ ...look, sizeWidthCm: Number((e.currentTarget as HTMLInputElement).value) || 100 })}
          />
        </label>
        <label class="num-field">
          <span>Height (cm)</span>
          <input
            type="number"
            min="1"
            max="100000"
            value={look.sizeHeightCm}
            oninput={(e) =>
              commit({ ...look, sizeHeightCm: Number((e.currentTarget as HTMLInputElement).value) || 100 })}
          />
        </label>
        <span class="scale-readout">
          {(look.sizeWidthCm / 100).toFixed(2)}m × {(look.sizeHeightCm / 100).toFixed(2)}m
        </span>
      </div>
      <div class="status-pills">
        <span class="pill-chip" class:err={errorCount > 0}>
          {errorCount === 0 ? "Look Valid" : `${errorCount} Validation Error(s)`}
        </span>
        <span class="pill-chip">Units: {look.units.length}</span>
        {#if look.model}
          <span class="pill-chip model-chip">Model: {look.model}</span>
        {/if}
        <span class="pill-chip">Sprites: {look.hasSprites ? "Custom" : "Model"}</span>
      </div>
    </div>

    <div class="look-mode-tabs" role="tablist" aria-label="Look studio mode">
      <button
        type="button"
        role="tab"
        aria-selected={activeSubMode === "doll"}
        class="mode-tab"
        class:active={activeSubMode === "doll"}
        onclick={() => (activeSubMode = "doll")}
      >
        Paper-Doll &amp; Models
      </button>
      <button
        type="button"
        role="tab"
        aria-selected={activeSubMode === "sprites"}
        class="mode-tab"
        class:active={activeSubMode === "sprites"}
        onclick={() => (activeSubMode = "sprites")}
      >
        Sprite Sheet &amp; Animation
      </button>
    </div>

    {#if issues.length > 0}
      <div class="issue-list" role="status">
        {#each issues as iss, idx (idx)}
          <div class="issue-row" class:error={iss.severity === "error"}>
            <strong>{iss.severity === "error" ? "Error:" : "Note:"}</strong>
            {iss.message}
          </div>
        {/each}
      </div>
    {/if}

    {#if silhouetteAudit}
      <div class="issue-list" data-testid="look-silhouette-audit">
        {#if visualReadiness}
          <div class="panel-head" data-testid="look-visual-readiness-bar">
            <span>
              <strong>
                Visual Readiness Grade {visualReadiness.grade} ({visualReadiness.readinessScore}%)
              </strong>
              · {visualReadiness.readyForRelease ? "Release Ready" : visualReadiness.nextPriorityAction}
              {#if visualReadiness.missingRequiredFacings.length > 0}
                · Missing facings: {visualReadiness.missingRequiredFacings.join(", ")}
              {/if}
            </span>
            {#if documentJson && visualReadiness.autoFixableCount > 0}
              <button
                type="button"
                data-testid="look-heal-visual-btn"
                onclick={() => {
                  if (!documentJson) return;
                  const res = healLookVisualQuality(documentJson, catalog.models);
                  if (res.changed) {
                    onChange(res.doc);
                    onStatus?.(res.summary);
                  }
                }}
              >
                Heal Look Visuals ({visualReadiness.autoFixableCount})
              </button>
            {/if}
          </div>
        {/if}
        <div class="panel-head">
          <strong>
            Silhouette &amp; Palette Readability: {silhouetteAudit.readabilityScore}%
            {#if silhouetteAudit.hasDoll}
              · Doll Fill {silhouetteAudit.dollFillPct}% · Symmetry {silhouetteAudit.dollSymmetryPct}%
            {/if}
            {#if silhouetteAudit.hasSprites}
              · Contrast ΔL {silhouetteAudit.luminanceSpan} · Team Livery {silhouetteAudit.teamPixelSharePct}%
            {/if}
          </strong>
          {#if documentJson && silhouetteAudit.findings.some((f) => f.code === "OFF_CENTER_DOLL" || f.code === "OFF_CENTER_SPRITE")}
            <button
              type="button"
              onclick={() => {
                if (!documentJson) return;
                const { doc: centered, fixedCount } = autoCenterLookFrames(documentJson);
                if (fixedCount > 0) {
                  onChange(centered);
                  onStatus?.(`Auto-centered ${fixedCount} frame(s).`);
                }
              }}
            >
              Auto-Center Frames
            </button>
          {/if}
          {#if documentJson && silhouetteAudit.findings.some((f) => f.code === "MODEL_SIZE_MISMATCH")}
            <button
              type="button"
              onclick={() => {
                if (!documentJson) return;
                const { doc: snapped, changed } = syncLookSizeToModel(documentJson, catalog.models);
                if (changed) {
                  onChange(snapped);
                  onStatus?.("Snapped look size_cm to assigned baked model dimensions.");
                }
              }}
            >
              Match Model Size
            </button>
          {/if}
        </div>
        {#each silhouetteAudit.findings as f, idx (`${f.code}-${idx}`)}
          <div class="issue-row" class:error={f.severity === "error"}>
            <strong>[{f.code}]</strong> {f.message}
          </div>
        {/each}
      </div>
    {/if}

    {#if unitBindingAudit && catalog.units.length > 0}
      <div class="issue-list" data-testid="look-unit-binding-audit">
        <div class="panel-head">
          <strong>
            Unit Section &amp; Weapon Binding: {unitBindingAudit.bindingScore}%
            · Bound Units {unitBindingAudit.boundUnitsMatched}/{unitBindingAudit.totalBoundUnits}
            · Sections Covered {unitBindingAudit.coveredSections.length}/{unitBindingAudit.coveredSections.length + unitBindingAudit.missingSections.length}
          </strong>
          {#if look && unitBindingAudit.findings.length > 0 && unitBindingAudit.boundUnitsMatched > 0}
            <button
              type="button"
              onclick={() => {
                if (!look) return;
                const { look: synced, fixedCount } = syncLookToBoundUnits(look, catalog.units);
                if (fixedCount > 0) {
                  commit(synced, `Synced paper-doll legend & weapon badges to bound unit(s) (${fixedCount} fix(es)).`);
                }
              }}
            >
              Sync Doll &amp; Weapons to Unit
            </button>
          {/if}
        </div>
        {#each unitBindingAudit.findings as bf, idx (`${bf.code}-${idx}`)}
          <div class="issue-row" class:error={bf.severity === "error"}>
            <strong>[{bf.code}]</strong> {bf.message}
          </div>
        {/each}
      </div>
    {/if}

    {#if activeSubMode === "sprites"}
      {@const boundUnitWeaponSlots = Array.from(
        new Set(
          catalog.units
            .filter((u) => look.units.includes(u.unit_id))
            .flatMap((u) => u.weapon_slots ?? []),
        ),
      )}
      <SpriteSheetEditor
        {documentJson}
        defaultWeaponId={boundUnitWeaponSlots[0] ?? Object.keys(look.weapons)[0] ?? "cannon"}
        boundWeaponSlots={boundUnitWeaponSlots}
        {onChange}
        {onStatus}
      />
    {:else}
    <div class="look-grid">
      <section class="panel doll-panel">
        <header class="panel-head">
          <h4>Damage Paper-Doll Pixel Painter</h4>
          <div class="head-controls">
            <select
              class="stamp-select"
              aria-label="Paper-doll archetype stamp"
              bind:value={selectedStampId}
            >
              {#each DOLL_ARCHETYPE_STAMPS as st (st.id)}
                <option value={st.id}>{st.label}</option>
              {/each}
            </select>
            <button type="button" onclick={handleApplyArchetypeStamp}>Stamp Archetype</button>
            <button type="button" onclick={() => handleStarterTemplate("top")}>
              Top Chassis Template
            </button>
            <button type="button" onclick={() => handleStarterTemplate("upright")}>
              Upright Walker Template
            </button>
            {#if look.doll}
              <button type="button" onclick={handlePruneLegend}>Prune Unused Legend</button>
            {/if}
          </div>
        </header>

        {#if !look.doll}
          <p class="muted">
            This look currently has no damage paper-doll. Choose a template above to create a 2D section/facet damage grid.
          </p>
        {:else}
          <div class="doll-toolbar">
            <label>
              <span>View:</span>
              <select
                value={look.doll.view}
                onchange={(e) => {
                  if (!look.doll) return;
                  const v = (e.currentTarget as HTMLSelectElement).value as DollViewKind;
                  commit({ ...look, doll: { ...look.doll, view: v } });
                }}
              >
                <option value="top">top (vehicle from above)</option>
                <option value="upright">upright (standing walker)</option>
              </select>
            </label>
            <label>
              <span>W:</span>
              <input
                type="number"
                min="1"
                max={DOLL_MAX_W}
                value={look.doll.width}
                onchange={(e) =>
                  handleResize(
                    Number((e.currentTarget as HTMLInputElement).value) || look.doll!.width,
                    look.doll!.height,
                  )}
              />
            </label>
            <label>
              <span>H:</span>
              <input
                type="number"
                min="1"
                max={DOLL_MAX_H}
                value={look.doll.height}
                onchange={(e) =>
                  handleResize(
                    look.doll!.width,
                    Number((e.currentTarget as HTMLInputElement).value) || look.doll!.height,
                  )}
              />
            </label>
            <label class="toggle-lbl">
              <input type="checkbox" bind:checked={mirrorSymmetry} />
              <span>Mirror X</span>
            </label>
            <div class="tool-pills" aria-label="Paper-doll painter tools">
              <button
                type="button"
                class:active-tool={dollTool === "paint"}
                onclick={() => (dollTool = "paint")}
              >
                Paint
              </button>
              <button
                type="button"
                class:active-tool={dollTool === "fill"}
                onclick={() => (dollTool = "fill")}
              >
                Fill
              </button>
              <button
                type="button"
                class:active-tool={dollTool === "eyedropper"}
                onclick={() => (dollTool = "eyedropper")}
                title="Sample glyph from grid (or Alt+Click)"
              >
                Eyedropper
              </button>
              <button type="button" title="Shift doll left 1 cell" onclick={() => handleShiftDoll(-1, 0)}>←</button>
              <button type="button" title="Shift doll right 1 cell" onclick={() => handleShiftDoll(1, 0)}>→</button>
              <button type="button" title="Shift doll up 1 cell" onclick={() => handleShiftDoll(0, -1)}>↑</button>
              <button type="button" title="Shift doll down 1 cell" onclick={() => handleShiftDoll(0, 1)}>↓</button>
              <button type="button" onclick={handleFlipDollHorizontal}>Flip H</button>
              <button
                type="button"
                title="Mirror left half to right half with semantic left/right facet pairs"
                onclick={handleMirrorLeftToRight}
              >
                Mirror L→R
              </button>
            </div>
            <label class="dmg-slider">
              <span>Damage Preview: {damagePreviewPct}%</span>
              <input type="range" min="0" max="100" step="10" bind:value={damagePreviewPct} />
            </label>
          </div>

          <div class="brush-bar" aria-label="Paper-doll section brush palette">
            <button
              type="button"
              class="brush-btn"
              class:selected={activeGlyph === "."}
              onclick={() => (activeGlyph = ".")}
            >
              <span class="swatch empty">.</span>
              <span>Eraser</span>
            </button>
            {#each look.doll.legend as entry, idx (entry.glyph)}
              <button
                type="button"
                class="brush-btn"
                class:selected={activeGlyph === entry.glyph}
                onclick={() => (activeGlyph = entry.glyph)}
              >
                <span class="swatch" style:background={dollCellColor(idx, 0)}>
                  {entry.glyph}
                </span>
                <span>
                  {entry.section}{entry.facet ? `.${entry.facet}` : ""}
                  <small>({glyphCounts[entry.glyph] ?? 0})</small>
                </span>
              </button>
            {/each}
          </div>

          <div
            class="doll-canvas"
            role="grid"
            aria-label="Damage paper-doll cell grid"
            style:--cols={look.doll.width}
          >
            {#each look.doll.rows as row, y (y)}
              {#each [...row] as ch, x (`${y}-${x}`)}
                {@const lIdx = legendIndexFor(ch)}
                {@const bg =
                  ch === "." || ch === " "
                    ? "rgba(255,255,255,0.03)"
                    : lIdx >= 0
                      ? dollCellColor(lIdx, damagePreviewPct)
                      : "#8b2635"}
                <button
                  type="button"
                  class="doll-cell"
                  title={`(${x}, ${y}) ${legendTitleFor(ch)}`}
                  style:background={bg}
                  onmousedown={(e) => handleDollCellDown(x, y, e)}
                  onmouseenter={() => {
                    if (isPainting && dollTool === "paint") handlePaintCell(x, y);
                  }}
                >
                  {ch === "." ? "" : ch}
                </button>
              {/each}
            {/each}
          </div>

          <div class="coverage-heatmap" data-testid="doll-coverage-heatmap">
            <div class="cov-head">
              <strong>
                Facet Coverage: {dollCoverage.fillPct}% ({dollCoverage.totalFilledCells}/{dollCoverage.totalGridCells} cells)
              </strong>
              <span class="cov-sym" class:asym={dollCoverage.semanticSymmetryPct < 100}>
                Semantic Symmetry: {dollCoverage.semanticSymmetryPct}%
                {#if dollCoverage.asymmetricCells > 0}
                  ({dollCoverage.asymmetricCells} asymmetric)
                {/if}
              </span>
            </div>
            {#if dollCoverage.sections.length > 0}
              <div class="cov-bar" role="presentation">
                {#each dollCoverage.sections as sec (sec.glyph)}
                  {@const lIdx = legendIndexFor(sec.glyph)}
                  <div
                    class="cov-seg"
                    style:width={`${Math.max(2, sec.sharePct)}%`}
                    style:background={lIdx >= 0 ? dollCellColor(lIdx, 0) : "#8b2635"}
                    title={`${sec.glyph}: ${sec.section}${sec.facet ? "." + sec.facet : ""} (${sec.cells} cells, ${sec.sharePct}%)`}
                  ></div>
                {/each}
              </div>
              <div class="cov-pills">
                {#each dollCoverage.sections as sec (sec.glyph)}
                  <button
                    type="button"
                    class="cov-pill"
                    class:active-pill={activeGlyph === sec.glyph}
                    onclick={() => (activeGlyph = sec.glyph)}
                  >
                    <code>{sec.glyph}</code> {sec.section}{sec.facet ? `.${sec.facet}` : ""} · {sec.sharePct}%
                  </button>
                {/each}
              </div>
            {/if}
          </div>

          <div class="legend-editor">
            <h5>Legend Entries</h5>
            <div class="legend-add-row">
              <input
                type="text"
                maxlength="1"
                placeholder="Char"
                class="char-in"
                bind:value={newLegendGlyph}
              />
              <input
                type="text"
                placeholder="section (e.g. turret)"
                bind:value={newLegendSection}
              />
              <input
                type="text"
                placeholder="facet (optional: front/rear)"
                bind:value={newLegendFacet}
              />
              <button type="button" onclick={handleAddLegend}>Add Glyph</button>
            </div>
            <div class="legend-chips">
              {#each look.doll.legend as entry (entry.glyph)}
                <span class="legend-pill">
                  <code>{entry.glyph}</code> → {entry.section}{entry.facet ? `.${entry.facet}` : ""}
                  <button
                    type="button"
                    class="x-btn"
                    title={`Remove glyph ${entry.glyph}`}
                    onclick={() => handleRemoveLegend(entry.glyph)}
                  >
                    ×
                  </button>
                </span>
              {/each}
            </div>
          </div>
        {/if}
      </section>

      <section class="panel side-panel">
        <div class="sub-block">
          <div class="panel-head">
            <h4>Baked 3D Model Catalog ({catalog.models.length})</h4>
            {#if look.model}
              <button type="button" onclick={handleClearModel}>Clear Model</button>
            {/if}
          </div>
          <div class="silhouette-box">
            <svg viewBox="0 0 180 90" class="silhouette-svg" aria-label="Unit silhouette dimensions">
              <rect x="8" y="76" width="164" height="2" fill="#3a455a" />
              {#if selectedModelMeta}
                {@const maxDim = Math.max(
                  look.sizeWidthCm,
                  look.sizeHeightCm,
                  selectedModelMeta.size_cm[0],
                  selectedModelMeta.size_cm[1],
                  100,
                )}
                {@const wPx = Math.max(14, (look.sizeWidthCm / maxDim) * 110)}
                {@const hPx = Math.max(10, (look.sizeHeightCm / maxDim) * 58)}
                <rect
                  x={(180 - wPx) / 2}
                  y={76 - hPx}
                  width={wPx}
                  height={hPx}
                  rx="3"
                  fill="rgba(88, 166, 255, 0.24)"
                  stroke="#58a6ff"
                  stroke-width="1.5"
                />
                <text x="90" y="14" text-anchor="middle" fill="#c9d1d9" font-size="9">
                  {selectedModelMeta.id} ({Math.round(selectedModelMeta.bytes / 1024)} KiB)
                </text>
              {:else}
                <text x="90" y="45" text-anchor="middle" fill="#8b949e" font-size="9">
                  {look.model ? `Model "${look.model}" not in catalog` : "No baked model bound"}
                </text>
              {/if}
            </svg>
          </div>
          <input
            type="text"
            class="filter-in"
            placeholder="Filter baked models by id or asset pack…"
            bind:value={modelFilter}
          />
          <div class="model-list">
            {#each filteredModels.slice(0, 18) as m (m.id)}
              <div class="model-row" class:active={look.model === m.id}>
                <div class="model-info">
                  <strong>{m.id}</strong>
                  <small>{m.size_cm[0]}×{m.size_cm[1]} cm · {m.asset_pack}</small>
                </div>
                <div class="model-actions">
                  <button type="button" onclick={() => handleApplyModel(m, false)}>Bind</button>
                  <button type="button" onclick={() => handleApplyModel(m, true)}>
                    Bind + Size
                  </button>
                </div>
              </div>
            {/each}
          </div>
        </div>

        <div class="sub-block">
          <div class="panel-head">
            <h4>Unit Bindings &amp; Coverage</h4>
            {#if catalog.units.some((u) => look.units.includes(u.unit_id) && (u.sections?.length ?? 0) > 0)}
              <button type="button" onclick={handleFitDollToBoundUnits}>Auto-Fit Doll</button>
            {/if}
          </div>
          <div class="coverage-heatmap" data-testid="catalog-look-coverage-bar">
            <div class="cov-head">
              <strong>{catalogLookCoverage.summary}</strong>
              {#if catalogLookCoverage.scaffoldTargets.length > 0}
                <span class="cov-sym asym">
                  {catalogLookCoverage.scaffoldTargets.length} scaffold(s) needed
                </span>
              {/if}
            </div>
          </div>
          <div class="unit-add-row">
            <input
              type="text"
              placeholder="Custom unit id (e.g. tacsim.unit.custom_tank)"
              bind:value={customUnitId}
            />
            <button type="button" onclick={handleAddCustomUnit}>Bind Unit</button>
          </div>
          <div class="unit-checklist">
            {#each coverage as row (row.unitId)}
              {@const checked = look.units.includes(row.unitId)}
              <label class="unit-row" class:uncovered={!row.coveredByLookId && !row.isShip}>
                <input
                  type="checkbox"
                  {checked}
                  onchange={() => handleToggleUnit(row.unitId)}
                />
                <span class="unit-name">{row.label}</span>
                <code class="unit-id">{row.unitId}</code>
                {#if !checked && row.coveredByLookId}
                  <small class="cov-tag">other look</small>
                {:else if !checked && !row.isShip}
                  <small class="warn-tag">no look</small>
                {/if}
              </label>
            {/each}
          </div>
        </div>

        <div class="sub-block">
          <h4>Weapon Panel Short Labels</h4>
          <div class="weapon-add-row">
            <input type="text" placeholder="component id (e.g. cannon)" bind:value={newWeaponKey} />
            <input type="text" placeholder="label (e.g. 105)" bind:value={newWeaponShort} />
            <button type="button" onclick={handleAddWeaponLabel}>Add</button>
          </div>
          <div class="legend-chips">
            {#each Object.entries(look.weapons) as [wKey, wShort] (wKey)}
              <span class="legend-pill">
                <code>{wKey}</code> → <strong>{wShort}</strong>
                <button type="button" class="x-btn" onclick={() => handleRemoveWeaponLabel(wKey)}>
                  ×
                </button>
              </span>
            {/each}
          </div>
        </div>
      </section>
    </div>
    {/if}
  </div>
{/if}

<style>
  .look-empty {
    padding: 1rem;
    color: var(--muted, #8b949e);
    background: rgba(255, 255, 255, 0.02);
    border: 1px dashed var(--border, #2a2f3a);
    border-radius: 6px;
  }

  .look-studio {
    display: flex;
    flex-direction: column;
    gap: 0.65rem;
  }

  .look-summary-bar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 0.5rem;
    padding: 0.5rem 0.65rem;
    background: rgba(255, 255, 255, 0.03);
    border: 1px solid var(--border, #2a2f3a);
    border-radius: 6px;
  }

  .meta-fields {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.5rem;
  }

  .meta-fields label {
    display: flex;
    align-items: center;
    gap: 0.3rem;
  }

  .meta-fields input {
    background: #0d1117;
    color: #e6edf3;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 0.2rem 0.4rem;
    font: inherit;
  }

  .short-field input {
    width: 4rem;
  }

  .num-field input {
    width: 5.2rem;
  }

  .scale-readout {
    color: #79c0ff;
    font-family: monospace;
  }

  .status-pills {
    display: flex;
    gap: 0.35rem;
    flex-wrap: wrap;
  }

  .pill-chip {
    padding: 0.15rem 0.5rem;
    border-radius: 999px;
    background: rgba(63, 185, 80, 0.14);
    border: 1px solid rgba(63, 185, 80, 0.4);
    color: #7ee787;
    font-size: 11px;
  }

  .pill-chip.err {
    background: rgba(248, 81, 73, 0.14);
    border-color: rgba(248, 81, 73, 0.45);
    color: #ff7b72;
  }

  .pill-chip.model-chip {
    background: rgba(88, 166, 255, 0.14);
    border-color: rgba(88, 166, 255, 0.4);
    color: #79c0ff;
  }

  .issue-list {
    display: flex;
    flex-direction: column;
    gap: 0.25rem;
    padding: 0.45rem 0.65rem;
    border: 1px solid rgba(248, 81, 73, 0.4);
    background: rgba(248, 81, 73, 0.08);
    border-radius: 6px;
  }

  .issue-row {
    font-size: 11px;
    color: #d29922;
  }

  .issue-row.error {
    color: #ff7b72;
  }

  .look-grid {
    display: grid;
    grid-template-columns: minmax(320px, 1.35fr) minmax(260px, 1fr);
    gap: 0.65rem;
  }

  .panel {
    display: flex;
    flex-direction: column;
    gap: 0.55rem;
    padding: 0.6rem;
    border: 1px solid var(--border, #2a2f3a);
    border-radius: 6px;
    background: rgba(13, 17, 23, 0.55);
  }

  .panel-head {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 0.4rem;
  }

  .panel-head h4,
  .sub-block h4,
  .legend-editor h5 {
    margin: 0;
    font-size: 12px;
    color: #e6edf3;
  }

  .head-controls {
    display: flex;
    gap: 0.3rem;
    flex-wrap: wrap;
  }

  .doll-toolbar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.55rem;
  }

  .doll-toolbar label {
    display: flex;
    align-items: center;
    gap: 0.25rem;
  }

  .doll-toolbar input[type="number"] {
    width: 3.4rem;
    background: #0d1117;
    color: #e6edf3;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 0.15rem 0.3rem;
  }

  .doll-toolbar select {
    background: #0d1117;
    color: #e6edf3;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 0.15rem 0.3rem;
  }

  .toggle-lbl,
  .dmg-slider {
    font-size: 11px;
    color: #c9d1d9;
  }

  .brush-bar {
    display: flex;
    flex-wrap: wrap;
    gap: 0.3rem;
  }

  .brush-btn {
    display: inline-flex;
    align-items: center;
    gap: 0.3rem;
    padding: 0.2rem 0.45rem;
    border-radius: 4px;
    border: 1px solid #30363d;
    background: #161b22;
    color: #c9d1d9;
    cursor: pointer;
    font: inherit;
  }

  .brush-btn.selected {
    border-color: #58a6ff;
    background: rgba(88, 166, 255, 0.16);
  }

  .swatch {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    width: 16px;
    height: 16px;
    border-radius: 3px;
    font-family: monospace;
    font-weight: 700;
    color: #0d1117;
  }

  .swatch.empty {
    background: #21262d;
    color: #8b949e;
  }

  .doll-canvas {
    display: grid;
    grid-template-columns: repeat(var(--cols, 12), minmax(16px, 22px));
    gap: 2px;
    padding: 0.5rem;
    background: #090c10;
    border: 1px solid #30363d;
    border-radius: 6px;
    overflow-x: auto;
    user-select: none;
  }

  .doll-cell {
    width: 100%;
    aspect-ratio: 1 / 1;
    border: 1px solid rgba(255, 255, 255, 0.08);
    border-radius: 2px;
    padding: 0;
    font-family: monospace;
    font-size: 11px;
    font-weight: 700;
    color: #0d1117;
    cursor: crosshair;
  }

  .legend-editor {
    display: flex;
    flex-direction: column;
    gap: 0.4rem;
    padding-top: 0.35rem;
    border-top: 1px solid #21262d;
  }

  .legend-add-row,
  .unit-add-row,
  .weapon-add-row {
    display: flex;
    gap: 0.3rem;
    flex-wrap: wrap;
  }

  .legend-add-row input,
  .unit-add-row input,
  .weapon-add-row input,
  .filter-in {
    background: #0d1117;
    color: #e6edf3;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 0.2rem 0.4rem;
    font: inherit;
    flex: 1;
    min-width: 70px;
  }

  .char-in {
    max-width: 3.4rem;
    flex: 0 0 auto;
    text-align: center;
  }

  .legend-chips {
    display: flex;
    flex-wrap: wrap;
    gap: 0.3rem;
  }

  .legend-pill {
    display: inline-flex;
    align-items: center;
    gap: 0.25rem;
    padding: 0.15rem 0.4rem;
    border-radius: 4px;
    background: rgba(255, 255, 255, 0.05);
    border: 1px solid #30363d;
    font-size: 11px;
  }

  .x-btn {
    border: none;
    background: transparent;
    color: #ff7b72;
    cursor: pointer;
    font-weight: 700;
    padding: 0 0.15rem;
  }

  .side-panel {
    gap: 0.75rem;
  }

  .sub-block {
    display: flex;
    flex-direction: column;
    gap: 0.35rem;
  }

  .silhouette-box {
    background: #090c10;
    border: 1px solid #21262d;
    border-radius: 5px;
    padding: 0.25rem;
  }

  .silhouette-svg {
    width: 100%;
    height: 82px;
    display: block;
  }

  .model-list {
    display: flex;
    flex-direction: column;
    gap: 0.25rem;
    max-height: 170px;
    overflow-y: auto;
  }

  .model-row {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.4rem;
    padding: 0.3rem 0.45rem;
    border: 1px solid #21262d;
    border-radius: 4px;
    background: rgba(255, 255, 255, 0.02);
  }

  .model-row.active {
    border-color: #58a6ff;
    background: rgba(88, 166, 255, 0.1);
  }

  .model-info {
    display: flex;
    flex-direction: column;
    min-width: 0;
  }

  .model-info small {
    color: #8b949e;
    font-size: 10px;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .model-actions {
    display: flex;
    gap: 0.25rem;
    flex-shrink: 0;
  }

  .unit-checklist {
    display: flex;
    flex-direction: column;
    gap: 0.2rem;
    max-height: 155px;
    overflow-y: auto;
  }

  .unit-row {
    display: flex;
    align-items: center;
    gap: 0.35rem;
    padding: 0.18rem 0.35rem;
    border-radius: 4px;
    background: rgba(255, 255, 255, 0.02);
  }

  .unit-row.uncovered {
    border-left: 2px solid #d29922;
  }

  .unit-name {
    font-weight: 600;
  }

  .unit-id {
    color: #8b949e;
    font-size: 10px;
    margin-left: auto;
  }

  .cov-tag {
    color: #79c0ff;
    font-size: 10px;
  }

  .warn-tag {
    color: #d29922;
    font-size: 10px;
  }

  .muted {
    color: var(--muted, #8b949e);
    margin: 0;
  }

  .look-mode-tabs {
    display: flex;
    gap: 0.4rem;
  }

  .mode-tab {
    background: #161b22;
    color: #c9d1d9;
    border: 1px solid #30363d;
    border-radius: 5px;
    padding: 0.28rem 0.65rem;
    font: inherit;
    font-size: 0.82rem;
    cursor: pointer;
  }

  .mode-tab.active {
    background: rgba(88, 166, 255, 0.2);
    border-color: #58a6ff;
    color: #ffffff;
  }

  .tool-pills {
    display: flex;
    align-items: center;
    gap: 0.25rem;
    flex-wrap: wrap;
  }

  .tool-pills button.active-tool {
    background: rgba(88, 166, 255, 0.22);
    border-color: #58a6ff;
    color: #ffffff;
  }

  .stamp-select {
    background: #161b22;
    color: #c9d1d9;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 3px 6px;
    font-size: 11px;
  }

  .coverage-heatmap {
    display: flex;
    flex-direction: column;
    gap: 5px;
    padding: 7px 8px;
    background: #0d1117;
    border: 1px solid #30363d;
    border-radius: 6px;
    font-size: 11px;
  }

  .cov-head {
    display: flex;
    flex-wrap: wrap;
    justify-content: space-between;
    align-items: center;
    gap: 6px;
  }

  .cov-sym {
    color: #7ee787;
    font-weight: 600;
  }

  .cov-sym.asym {
    color: #f0b72f;
  }

  .cov-bar {
    display: flex;
    width: 100%;
    height: 8px;
    border-radius: 4px;
    overflow: hidden;
    background: #161b22;
  }

  .cov-seg {
    height: 100%;
  }

  .cov-pills {
    display: flex;
    flex-wrap: wrap;
    gap: 4px;
  }

  .cov-pill {
    background: #161b22;
    color: #c9d1d9;
    border: 1px solid #30363d;
    border-radius: 999px;
    padding: 2px 7px;
    font-size: 10px;
    cursor: pointer;
  }

  .cov-pill.active-pill {
    border-color: #58a6ff;
    color: #ffffff;
  }
</style>
