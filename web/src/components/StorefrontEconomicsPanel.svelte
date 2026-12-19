<script lang="ts">
  // Visual Station Storefront P&L, Bid/Ask Spread Exploit Guard, Capital Coverage,
  // and Ore Mill Daily Throughput Telemetry inside CorridorStudio (PR 33).
  import type { GoodCatalogEntry } from "../lib/content/store";
  import {
    analyzePortStorefrontEconomics,
    repairPortInvertedSpreads,
    repairPortStorefrontIssues,
  } from "../lib/content/storefront-economics";

  let {
    portDef,
    goods = [],
    onPatchDef,
  }: {
    portDef: Record<string, unknown>;
    goods?: ReadonlyArray<Pick<GoodCatalogEntry, "id" | "reference_major">>;
    onPatchDef: (nextDef: Record<string, unknown>) => void;
  } = $props();

  const report = $derived(analyzePortStorefrontEconomics(portDef, goods));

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
</script>

{#if report.vendors.length > 0}
  <div class="sf-econ" aria-label="Storefront economics and mill throughput">
    <div class="sf-head">
      <strong>
        Storefront Economics &amp; Mill Yield ({report.vendors.length} storefront{report.vendors.length === 1 ? "" : "s"})
      </strong>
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
    </div>

    <div class="sf-cards">
      {#each report.vendors as v (v.vendorIndex)}
        <div class="v-card" class:warn-border={v.warnings.length > 0}>
          <div class="v-top">
            <strong>{v.org}</strong>
            <span class="muted">
              Cap {v.orgCapitalCr.toLocaleString()} cr ({v.capitalCoveragePct}% cover)
            </span>
          </div>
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
  </div>
{/if}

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
  .v-top,
  .mill-line {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 6px;
  }
  .pill {
    padding: 2px 6px;
    border-radius: 4px;
    background: rgba(30, 41, 59, 0.88);
    border: 1px solid rgba(148, 163, 184, 0.25);
    color: #e2e8f0;
  }
  .pill.ok {
    border-color: rgba(52, 211, 153, 0.5);
    color: #a7f3d0;
  }
  .pill.err {
    border-color: rgba(248, 113, 113, 0.55);
    color: #fecaca;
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
