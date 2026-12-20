<script lang="ts">
  // Visual Station Storefront P&L, Bid/Ask Spread Exploit Guard, Capital Coverage,
  // Ore Mill Daily Throughput, Vendor Archetype Presets, and 30d Solvency Stress Telemetry.
  import type { GoodCatalogEntry } from "../lib/content/store";
  import {
    STOREFRONT_VENDOR_PRESETS,
    analyzePortStorefrontReadiness,
    healPortStorefrontFull,
    repairPortInvertedSpreads,
    repairPortStorefrontIssues,
    stabilizePortSolvency,
    stampStorefrontVendorPreset,
    type StorefrontVendorPresetId,
  } from "../lib/content/storefront-economics";

  let {
    portDef,
    portId = "",
    goods = [],
    onPatchDef,
  }: {
    portDef: Record<string, unknown>;
    portId?: string;
    goods?: ReadonlyArray<Pick<GoodCatalogEntry, "id" | "reference_major">>;
    onPatchDef: (nextDef: Record<string, unknown>) => void;
  } = $props();

  let selectedPreset = $state<StorefrontVendorPresetId>("water_chandlery");
  let stressFillPct = $state<number>(50);

  const readiness = $derived(
    analyzePortStorefrontReadiness(portDef, goods, 30, stressFillPct),
  );
  const report = $derived(readiness.economics);
  const solvency = $derived(readiness.solvency);
  const solvencyByVendorIndex = $derived(
    new Map(solvency.vendors.map((vs) => [vs.vendorIndex, vs])),
  );

  function handleHealFull() {
    const res = healPortStorefrontFull(portDef, goods, portId, 30, stressFillPct);
    if (res.changed) {
      onPatchDef(res.nextDef);
    }
  }

  function handleFixSpreads() {
    const { nextDef, fixedCount } = repairPortInvertedSpreads(portDef, 10);
    if (fixedCount > 0) {
      onPatchDef(nextDef);
    }
  }

  function handleHealAll() {
    const { nextDef, totalFixed } = repairPortStorefrontIssues(portDef, goods, 10, 100);
    if (totalFixed > 0) {
      onPatchDef(nextDef);
    }
  }

  function handleStampPreset() {
    const { nextDef } = stampStorefrontVendorPreset(portDef, selectedPreset, portId);
    onPatchDef(nextDef);
  }

  function handleStabilizeSolvency() {
    const res = stabilizePortSolvency(portDef, goods, 30, stressFillPct, 20);
    if (res.vendorsStabilized > 0) {
      onPatchDef(res.nextDef);
    }
  }
</script>

<div class="sf-econ" aria-label="Storefront economics and mill throughput">
  <div class="sf-head">
    <strong>
      Storefront Economics &amp; Mill Yield ({report.vendors.length} storefront{report.vendors.length === 1 ? "" : "s"})
    </strong>
    <div class="preset-bar">
      <select
        class="preset-select"
        aria-label="Storefront vendor archetype preset"
        bind:value={selectedPreset}
      >
        {#each STOREFRONT_VENDOR_PRESETS as preset (preset.id)}
          <option value={preset.id}>{preset.label}</option>
        {/each}
      </select>
      <button type="button" class="stamp-btn" onclick={handleStampPreset}>
        + Stamp Storefront
      </button>
    </div>
  </div>

  <div class="stress-bar" data-testid="storefront-readiness-bar">
    <div class="stress-metrics">
      <span
        class="pill"
        class:ok={readiness.readyForRelease}
        class:warn={!readiness.readyForRelease && readiness.readinessScore >= 60}
        class:err={readiness.readinessScore < 60}
      >
        Storefront Readiness: <strong>Grade {readiness.grade} ({readiness.readinessScore}%)</strong>
      </span>
      <span class="muted">
        {readiness.totalErrors} err / {readiness.totalWarnings} warn · {readiness.nextPriorityAction}
      </span>
      {#if readiness.autoFixableCount > 0}
        <button
          type="button"
          class="fix-btn heal"
          data-testid="storefront-heal-full-btn"
          onclick={handleHealFull}
        >
          Heal Port Economy ({readiness.autoFixableCount})
        </button>
      {/if}
    </div>
  </div>

  {#if report.vendors.length > 0}
    <div class="sf-pills">
      <span class="pill">
        Stock Value: <strong>{report.totalStockValuationCr.toLocaleString()} cr</strong>
      </span>
      <span class="pill">
        Bid Liability: <strong>{report.totalBidLiabilityCr.toLocaleString()} cr</strong>
      </span>
      <span class="pill" class:ok={report.totalDailyMillProfitCr > 0}>
        Mill Profit: <strong>{report.totalDailyMillProfitCr >= 0 ? "+" : ""}{report.totalDailyMillProfitCr.toLocaleString()} cr/day</strong>
      </span>
      {#if report.samePortArbitrageGoods.length > 0}
        <span class="pill err">
          Exploit Loop: {report.samePortArbitrageGoods.join(", ")}
        </span>
        <button type="button" class="fix-btn" onclick={handleFixSpreads}>
          Fix Inverted Spreads
        </button>
      {:else}
        <span class="pill ok">Spreads Clean</span>
      {/if}
      {#if report.samePortArbitrageGoods.length > 0 || report.totalUnstockedAsks > 0 || report.totalUnpricedQuotes > 0}
        <button type="button" class="fix-btn heal" onclick={handleHealAll}>
          Heal Storefronts
        </button>
      {/if}
    </div>

    <div class="stress-bar" aria-label="30-day port solvency stress test">
      <div class="stress-metrics">
        <span
          class="pill"
          class:ok={solvency.solvencyHealthScore >= 90}
          class:warn={solvency.solvencyHealthScore >= 60 && solvency.solvencyHealthScore < 90}
          class:err={solvency.solvencyHealthScore < 60}
        >
          30d Solvency: <strong>{solvency.solvencyHealthScore}%</strong>
        </span>
        <span class="pill">
          Net Cashflow: <strong>{solvency.totalNetDailyCashflowCr >= 0 ? "+" : ""}{solvency.totalNetDailyCashflowCr.toLocaleString()} cr/day</strong>
        </span>
        <span class="muted">
          {solvency.healthyVendorCount} healthy · {solvency.stockoutVendorCount} stockout · {solvency.insolventVendorCount} insolvent
        </span>
        {#if solvency.insolventVendorCount > 0 || solvency.stockoutVendorCount > 0}
          <button type="button" class="fix-btn heal" onclick={handleStabilizeSolvency}>
            Stabilize Solvency
          </button>
        {/if}
      </div>
      <div class="stress-load" role="group" aria-label="Demand load intensity">
        <span class="muted">Traffic:</span>
        {#each [25, 50, 100] as pct (pct)}
          <button
            type="button"
            class="load-btn"
            class:active={stressFillPct === pct}
            onclick={() => (stressFillPct = pct)}
          >
            {pct}%
          </button>
        {/each}
      </div>
    </div>

    <div class="sf-cards">
      {#each report.vendors as v (v.vendorIndex)}
        {@const vs = solvencyByVendorIndex.get(v.vendorIndex)}
        <div
          class="v-card"
          class:warn-border={v.warnings.length > 0 || vs?.status === "insolvent"}
        >
          <div class="v-top">
            <strong>{v.org}</strong>
            <span class="muted">
              Cap {v.orgCapitalCr.toLocaleString()} cr ({v.capitalCoveragePct}% cover)
            </span>
          </div>
          {#if vs}
            <div class="solvency-line" class:insolvent={vs.status === "insolvent"} class:stockout={vs.status === "stockout"}>
              <span>
                30d @ {stressFillPct}%: {vs.netDailyCashflowCr >= 0 ? "+" : ""}{vs.netDailyCashflowCr.toLocaleString()} cr/d · end {vs.projectedEndingCapitalCr.toLocaleString()} cr
              </span>
              {#if vs.daysToInsolvency !== null}
                <span class="tag err">Insolvent d{vs.daysToInsolvency}</span>
              {:else if vs.stockoutGoods.length > 0}
                <span class="tag warn">
                  Stockout: {vs.stockoutGoods.map((s) => `${s.good} d${s.stockoutDay}`).join(", ")}
                </span>
              {:else}
                <span class="tag ok">Solvent</span>
              {/if}
            </div>
          {/if}
          {#if v.mills.length > 0}
            <div class="mill-rows">
              {#each v.mills as m, mIdx (mIdx)}
                <div class="mill-line" class:neg={!m.profitable}>
                  <span>
                    Mill ({m.kind}): <strong>{m.ore}{#if m.withGood} + {m.withGood}{/if} → {m.into}</strong> ({m.ratioOre}:{m.ratioProduct}, {m.yieldPct}%)
                  </span>
                  <span>{m.dailyOutputT} t/day · {m.dailyProfitCr >= 0 ? "+" : ""}{m.dailyProfitCr} cr/day</span>
                </div>
              {/each}
            </div>
          {/if}
          {#if v.warnings.length > 0}
            <ul class="warn-list">
              {#each v.warnings as w, wIdx (wIdx)}
                <li>{w}</li>
              {/each}
            </ul>
          {/if}
        </div>
      {/each}
    </div>
  {:else}
    <div class="muted">
      No vendor storefronts configured yet. Stamp a canonical storefront archetype above to add a pre-balanced org, stock, bids/asks, and mill.
    </div>
  {/if}
</div>

<style>
  .sf-econ {
    padding: 8px;
    border-radius: 6px;
    background: rgba(15, 23, 42, 0.82);
    border: 1px solid rgba(148, 163, 184, 0.25);
    display: flex;
    flex-direction: column;
    gap: 6px;
    font-size: 11px;
  }
  .sf-head,
  .sf-pills,
  .preset-bar,
  .stress-bar,
  .stress-metrics,
  .stress-load,
  .v-top,
  .solvency-line,
  .mill-line {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 6px;
  }
  .preset-bar,
  .stress-metrics,
  .stress-load {
    justify-content: flex-start;
  }
  .preset-select {
    background: rgba(15, 23, 42, 0.95);
    border: 1px solid rgba(148, 163, 184, 0.35);
    color: #e2e8f0;
    border-radius: 4px;
    padding: 2px 6px;
    font-size: 11px;
  }
  .stamp-btn {
    background: rgba(14, 165, 233, 0.22);
    border: 1px solid #38bdf8;
    color: #bae6fd;
    border-radius: 4px;
    padding: 2px 8px;
    font-size: 11px;
    cursor: pointer;
  }
  .stress-bar {
    padding: 4px 6px;
    border-radius: 4px;
    background: rgba(2, 6, 23, 0.55);
    border: 1px solid rgba(148, 163, 184, 0.18);
  }
  .load-btn {
    background: rgba(30, 41, 59, 0.85);
    border: 1px solid rgba(148, 163, 184, 0.3);
    color: #cbd5e1;
    border-radius: 3px;
    padding: 1px 6px;
    font-size: 10px;
    cursor: pointer;
  }
  .load-btn.active {
    background: rgba(56, 189, 248, 0.25);
    border-color: #38bdf8;
    color: #e0f2fe;
  }
  .pill {
    padding: 2px 6px;
    border-radius: 4px;
    background: rgba(30, 41, 59, 0.88);
    border: 1px solid rgba(148, 163, 184, 0.25);
    color: #e2e8f0;
  }
  .pill.ok,
  .tag.ok {
    border-color: rgba(52, 211, 153, 0.5);
    color: #a7f3d0;
  }
  .pill.warn,
  .tag.warn {
    border-color: rgba(245, 158, 11, 0.55);
    color: #fde68a;
  }
  .pill.err,
  .tag.err {
    border-color: rgba(248, 113, 113, 0.55);
    color: #fecaca;
  }
  .tag {
    padding: 1px 5px;
    border-radius: 3px;
    border: 1px solid rgba(148, 163, 184, 0.25);
    font-size: 10px;
  }
  .fix-btn {
    background: rgba(245, 158, 11, 0.24);
    border: 1px solid #f59e0b;
    color: #fde68a;
    border-radius: 4px;
    padding: 2px 8px;
    font-size: 11px;
    cursor: pointer;
  }
  .sf-cards {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(220px, 1fr));
    gap: 6px;
  }
  .v-card {
    padding: 6px;
    border-radius: 5px;
    background: rgba(2, 6, 23, 0.65);
    border: 1px solid rgba(148, 163, 184, 0.2);
    display: flex;
    flex-direction: column;
    gap: 4px;
  }
  .v-card.warn-border {
    border-color: rgba(248, 113, 113, 0.5);
  }
  .solvency-line {
    color: #cbd5e1;
    font-size: 10px;
  }
  .solvency-line.stockout {
    color: #fde68a;
  }
  .solvency-line.insolvent {
    color: #fecaca;
  }
  .mill-rows {
    display: flex;
    flex-direction: column;
    gap: 2px;
  }
  .mill-line {
    color: #a7f3d0;
  }
  .mill-line.neg {
    color: #fca5a5;
  }
  .warn-list {
    margin: 0;
    padding-left: 14px;
    color: #fecaca;
  }
  .muted {
    color: #94a3b8;
  }
</style>
