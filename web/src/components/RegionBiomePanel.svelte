<script lang="ts">
  // Visual Region Biome, Terrain Relief, and Theme Prose Rules Studio
  // (Content Studio PR 26).
  import type { JsonValue } from "$lib/proto";
  import type { StagedWorkspaceFile } from "$lib/content/workspace-pr";
  import {
    type RegionAtlasPackInput,
    auditCatalogRegionAtlas,
    isRegionBiomePackDoc,
  } from "$lib/content/region-biome-audit";
  import {
    analyzeRegionBiome,
    auditRegionBiome,
    findBannedTermsInText,
    normalizeRegionBiomeBounds,
    patchRegionBackground,
    patchRegionTheme,
  } from "$lib/content/station-prose-linter";

  let {
    def,
    doc = null,
    stagedFiles = [],
    onChangeDef,
  }: {
    def: Record<string, unknown>;
    doc?: JsonValue | null;
    stagedFiles?: readonly StagedWorkspaceFile[];
    onChangeDef: (nextDef: Record<string, unknown>) => void;
  } = $props();

  let newBannedTerm = $state<string>("");
  let sampleProse = $state<string>("");
  let atlasCopyNote = $state<string>("");

  const region = $derived(analyzeRegionBiome(def));
  const audit = $derived(auditRegionBiome(def));
  const sampleHits = $derived(findBannedTermsInText(sampleProse, region.bannedTerms));

  function firstRegionEntryId(raw: JsonValue | null | undefined): string {
    if (!raw || typeof raw !== "object" || Array.isArray(raw)) return "";
    const entries = (raw as Record<string, unknown>).entries;
    if (!entries || typeof entries !== "object" || Array.isArray(entries)) return "";
    const keys = Object.keys(entries as Record<string, unknown>)
      .filter((k) => {
        const e = (entries as Record<string, unknown>)[k];
        return Boolean(e) && typeof e === "object" && !Array.isArray(e) && (e as Record<string, unknown>).kind === "region";
      })
      .sort();
    return keys[0] ?? "";
  }

  const atlasReport = $derived.by(() => {
    const packs: RegionAtlasPackInput[] = [];
    const activeDoc: JsonValue =
      doc && isRegionBiomePackDoc(doc)
        ? doc
        : ({
            entries: {
              "region.active": {
                kind: "region",
                def: def as JsonValue,
              },
            },
          } as JsonValue);
    const activeRegionId = firstRegionEntryId(activeDoc);
    packs.push({ packId: activeRegionId || "region.active", doc: activeDoc });

    let skippedActiveSelf = false;
    for (const sf of stagedFiles) {
      if (!sf.currentDoc || !isRegionBiomePackDoc(sf.currentDoc)) continue;
      const sfRegionId = firstRegionEntryId(sf.currentDoc);
      if (!skippedActiveSelf && activeRegionId && sfRegionId === activeRegionId) {
        skippedActiveSelf = true;
        continue;
      }
      packs.push({
        packId: sf.repoPath || sf.id || sfRegionId || "region.staged",
        doc: sf.currentDoc,
      });
    }
    return auditCatalogRegionAtlas(packs);
  });

  async function copyAtlasMatrixMarkdown(): Promise<void> {
    if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
      try {
        await navigator.clipboard.writeText(atlasReport.markdownReport);
        atlasCopyNote = "Copied Atlas Matrix (.md)";
        return;
      } catch {
        // fall through
      }
    }
    atlasCopyNote = "Generated Atlas Matrix (.md)";
  }

  function handleNormalizeBounds(): void {
    const res = normalizeRegionBiomeBounds(def);
    if (res.fixedCount > 0) {
      onChangeDef(res.def);
    }
  }

  function addBanned(): void {
    const clean = newBannedTerm.trim();
    if (!clean || region.bannedTerms.includes(clean)) return;
    onChangeDef(patchRegionTheme(def, { banned: [...region.bannedTerms, clean] }));
    newBannedTerm = "";
  }

  function removeBanned(term: string): void {
    onChangeDef(
      patchRegionTheme(def, { banned: region.bannedTerms.filter((t) => t !== term) }),
    );
  }
</script>

<div class="region-studio">
  <div class="region-head">
    <strong>Region Biome &amp; Theme Studio — {region.name} ({region.kind})</strong>
    <span class="region-pill">
      Extent: {region.widthM} × {region.heightM}m ({audit.gridCols}×{audit.gridRows} cells) · Res: {region.groundResolutionCm} cm · Datum: {region.datumM} m
    </span>
  </div>

  <div class="biome-audit" class:warn={audit.findings.length > 0} data-testid="region-biome-audit">
    <div class="region-head">
      <span>
        Biome &amp; Theme Health: <strong>{audit.biomeScore}%</strong>
        ({audit.errorCount} errors, {audit.warningCount} warnings · Relief grade: {audit.reliefGradePct}% · Body: {region.body || "unset"})
      </span>
      {#if audit.findings.length > 0}
        <button type="button" class="fix-btn" onclick={handleNormalizeBounds}>
          Normalize Biome &amp; Theme Bounds
        </button>
      {/if}
    </div>
    {#if audit.findings.length > 0}
      <ul class="audit-list">
        {#each audit.findings as f, idx (idx)}
          <li class:err={f.severity === "error"}>[{f.code}] {f.message}</li>
        {/each}
      </ul>
    {/if}
  </div>

  <div class="biome-audit" class:warn={atlasReport.errorCount > 0 || atlasReport.warningCount > 0} data-testid="region-atlas-matrix-bar">
    <div class="region-head">
      <span>
        Region Atlas: <strong>Grade {atlasReport.grade} ({atlasReport.atlasScore}%)</strong>
        ({atlasReport.totalPacks} pack(s) · {atlasReport.distinctBodies.length} body(ies) · {atlasReport.distinctSurfaces.length} surface(s) · {atlasReport.totalLocalities} locality(ies) · {atlasReport.totalAreaKm2} km²)
      </span>
      <button
        type="button"
        class="fix-btn"
        data-testid="copy-region-atlas-md-btn"
        onclick={copyAtlasMatrixMarkdown}
      >
        Copy Atlas Matrix (.md)
      </button>
    </div>
    {#if atlasCopyNote}
      <div class="region-pill" data-testid="region-atlas-copy-note">{atlasCopyNote}</div>
    {/if}
  </div>

  <svg viewBox="0 0 320 110" class="region-svg" aria-label="Region biome terrain profile">
    <rect x="12" y="14" width="296" height="82" rx="4" fill="#0d1520" stroke="#30363d" />
    <path
      d={`M 12 72 Q 86 ${72 - Math.min(34, region.reliefCm / 4)} 160 72 T 308 72 L 308 96 L 12 96 Z`}
      fill="rgba(88, 166, 255, 0.16)"
      stroke="#58a6ff"
      stroke-width="1.5"
    />
    <text x="20" y="30" fill="#c9d1d9" font-size="9.5">
      Surface: {region.surface} · Relief: {region.reliefCm} cm / period {region.reliefPeriodCm} cm · Seed #{region.seed}
    </text>
    <text x="20" y="44" fill="#8b949e" font-size="8.5">
      Bounds [{region.extent[0][0]}, {region.extent[0][1]}] -> [{region.extent[1][0]}, {region.extent[1][1]}]
    </text>
  </svg>

  <div class="region-grid">
    <label class="r-field">
      <span>Surface Biome</span>
      <select
        value={region.surface}
        onchange={(e) =>
          onChangeDef(
            patchRegionBackground(def, { surface: (e.currentTarget as HTMLSelectElement).value }),
          )}
      >
        <option value="regolith">regolith</option>
        <option value="rock">rock</option>
        <option value="ice">ice</option>
        <option value="sand">sand</option>
        <option value="ground">ground</option>
        <option value="rubble">rubble</option>
        <option value="paved">paved</option>
        <option value="road">road</option>
        <option value="floor">floor</option>
        <option value="platform">platform</option>
        <option value="grass">grass</option>
        <option value="woods_light">woods_light</option>
        <option value="woods_heavy">woods_heavy</option>
        <option value="water">water</option>
        <option value="water_deep">water_deep</option>
        <option value="wall">wall</option>
        <option value="door">door</option>
        <option value="void">void</option>
      </select>
    </label>
    <label class="r-field">
      <span>Relief Amplitude (cm)</span>
      <input
        type="number"
        min="0"
        step="10"
        value={region.reliefCm}
        oninput={(e) =>
          onChangeDef(
            patchRegionBackground(def, {
              relief_cm: Math.max(0, Number((e.currentTarget as HTMLInputElement).value) || 0),
            }),
          )}
      />
    </label>
    <label class="r-field">
      <span>Relief Period (cm)</span>
      <input
        type="number"
        min="100"
        step="100"
        value={region.reliefPeriodCm}
        oninput={(e) =>
          onChangeDef(
            patchRegionBackground(def, {
              relief_period_cm: Math.max(100, Number((e.currentTarget as HTMLInputElement).value) || 100),
            }),
          )}
      />
    </label>
    <label class="r-field">
      <span>Terrain Seed</span>
      <input
        type="number"
        value={region.seed}
        oninput={(e) =>
          onChangeDef(
            patchRegionBackground(def, {
              seed: Number((e.currentTarget as HTMLInputElement).value) || 1,
            }),
          )}
      />
    </label>
  </div>

  <div class="theme-box">
    <div class="region-head">
      <strong>Theme Style Rules ({region.themeName})</strong>
      <span class="muted">Target length: {region.descLength}</span>
    </div>
    <label class="r-field">
      <span>Narrative &amp; Perspective Rules</span>
      <input
        type="text"
        value={region.povRules}
        oninput={(e) =>
          onChangeDef(
            patchRegionTheme(def, { pov_rules: (e.currentTarget as HTMLInputElement).value }),
          )}
      />
    </label>
    <div class="banned-row">
      <input
        type="text"
        placeholder="Add banned cliché term..."
        bind:value={newBannedTerm}
      />
      <button type="button" onclick={addBanned}>Add Banned Term</button>
    </div>
    <div class="chip-list">
      {#each region.bannedTerms as term (term)}
        <span class="ban-chip">
          {term}
          <button type="button" class="x-btn" onclick={() => removeBanned(term)}>×</button>
        </span>
      {/each}
    </div>
    <label class="r-field">
      <span>Live Theme Prose Sandbox</span>
      <input
        type="text"
        placeholder="Type sample room prose to verify against banned rules..."
        bind:value={sampleProse}
      />
    </label>
    {#if sampleProse.trim()}
      <div class="sandbox-verdict" class:hit={sampleHits.length > 0}>
        {#if sampleHits.length > 0}
          Banned term(s) matched: {sampleHits.join(", ")}
        {:else}
          Clean prose — passes {region.themeName} rules.
        {/if}
      </div>
    {/if}
  </div>
</div>

<style>
  .region-studio {
    background: #0d1117;
    border: 1px solid #2b3240;
    border-radius: 6px;
    padding: 8px;
    display: flex;
    flex-direction: column;
    gap: 8px;
  }
  .region-head {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 6px;
  }
  .region-pill {
    padding: 2px 7px;
    border-radius: 999px;
    background: rgba(88, 166, 255, 0.16);
    color: #79c0ff;
    font-size: 11px;
  }
  .region-svg {
    width: 100%;
    max-height: 120px;
    background: #080b10;
    border-radius: 5px;
  }
  .region-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(130px, 1fr));
    gap: 6px;
  }
  .r-field {
    display: flex;
    flex-direction: column;
    gap: 2px;
    font-size: 11px;
    color: #c9d1d9;
  }
  .r-field input,
  .r-field select,
  .banned-row input {
    background: #090c10;
    color: #e6edf3;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 4px 6px;
    font: inherit;
  }
  .theme-box {
    border-top: 1px solid #21262d;
    padding-top: 6px;
    display: flex;
    flex-direction: column;
    gap: 6px;
  }
  .banned-row,
  .chip-list {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 5px;
  }
  .region-studio button {
    background: #161b22;
    color: #e6edf3;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 3px 7px;
    font: inherit;
    font-size: 11px;
    cursor: pointer;
  }
  .ban-chip {
    display: inline-flex;
    align-items: center;
    gap: 4px;
    padding: 2px 6px;
    border-radius: 999px;
    background: rgba(248, 81, 73, 0.16);
    color: #ffa198;
    font-size: 11px;
  }
  .x-btn {
    padding: 0 4px !important;
    border: none !important;
    background: transparent !important;
  }
  .sandbox-verdict {
    font-size: 11px;
    color: #7ee787;
  }
  .sandbox-verdict.hit {
    color: #ff7b72;
  }
  .muted {
    color: #8b949e;
    font-size: 11px;
  }
  .biome-audit {
    padding: 6px 8px;
    border-radius: 5px;
    background: rgba(63, 185, 80, 0.08);
    border: 1px solid rgba(63, 185, 80, 0.3);
    font-size: 11px;
    color: #c9d1d9;
    display: flex;
    flex-direction: column;
    gap: 4px;
  }
  .biome-audit.warn {
    background: rgba(210, 153, 34, 0.1);
    border-color: rgba(210, 153, 34, 0.45);
  }
  .audit-list {
    margin: 0;
    padding-left: 16px;
    display: flex;
    flex-direction: column;
    gap: 2px;
  }
  .audit-list li.err {
    color: #ff7b72;
  }
  .fix-btn {
    background: rgba(56, 139, 253, 0.18) !important;
    border-color: rgba(88, 166, 255, 0.55) !important;
    color: #79c0ff !important;
    font-weight: 600;
  }
</style>
