<script lang="ts">
  // Interactive Freighter Voyage Profit, Propellant Operating Cost, Hazard Risk &
  // Dominant Trade Outlier Simulator inside CorridorStudio (Content Studio PR 36).
  import type { JsonValue } from "../lib/proto";
  import type { GoodCatalogEntry } from "../lib/content/store";
  import {
    FREIGHTER_HULL_PRESETS,
    simulateCorridorVoyages,
  } from "../lib/content/corridor-voyage-sim";

  let {
    documentJson,
    goods = [],
  }: {
    documentJson: JsonValue | null;
    goods?: ReadonlyArray<
      Pick<GoodCatalogEntry, "id" | "label" | "measures"> & { stowage?: string }
    >;
  } = $props();

  let selectedHullId = $state("dray");

  const report = $derived(
    simulateCorridorVoyages(documentJson, goods, selectedHullId),
  );
</script>

{#if report.legs.length > 0}
  <div class="voyage-box" aria-label="Freighter voyage profit and hazard simulator">
    <div class="voyage-head">
      <strong>
        Freighter Voyage Economics &amp; Outlier Audit ({report.legs.length} profitable legs)
      </strong>
      <div class="voyage-controls">
        <label class="hull-pick">
          <span>Hull:</span>
          <select bind:value={selectedHullId} aria-label="Voyage simulator hull preset">
            {#each FREIGHTER_HULL_PRESETS as h (h.id)}
              <option value={h.id}>{h.label}</option>
            {/each}
          </select>
        </label>
        <span class="chip">
          Median: <strong>{report.medianNetPerDayCr.toLocaleString()} cr/d</strong>
        </span>
        {#if report.incompatibleLegCount > 0}
          <span class="chip warn">{report.incompatibleLegCount} hold mismatch</span>
        {/if}
        {#if report.outlierCount > 0}
          <span class="chip warn">{report.outlierCount} outlier(s)</span>
        {:else}
          <span class="chip ok">Economy Balanced</span>
        {/if}
      </div>
    </div>

    {#if report.warnings.length > 0}
      <div class="voyage-warns" role="status">
        {#each report.warnings as w, idx (idx)}
          <div>{w}</div>
        {/each}
      </div>
    {/if}

    <div class="voyage-table-wrap">
      <table class="voyage-table">
        <thead>
          <tr>
            <th>Commodity</th>
            <th>Route (Hops / Days)</th>
            <th>Hold Load</th>
            <th>Op Cost</th>
            <th>Net Profit</th>
            <th>Net / Day</th>
            <th>Risk-Adj / Day</th>
          </tr>
        </thead>
        <tbody>
          {#each report.legs.slice(0, 10) as leg (leg.goodId)}
            <tr class:outlier={leg.isDominantOutlier || leg.stowageIncompatible}>
              <td>
                <strong>{leg.goodLabel}</strong>
                {#if leg.stowageIncompatible}
                  <span class="mini-tag warn">Hold mismatch</span>
                {/if}
                {#if leg.thinMarket}
                  <span class="mini-tag">Thin bid ({leg.sellBidIntake}u)</span>
                {/if}
              </td>
              <td>
                {leg.buyVenue} → {leg.sellVenue} ({leg.hopCount}h · {leg.effectiveDays}d · haz {leg.cumulativeHazard}{#if leg.cumulativeInterdiction > 0} · int {leg.cumulativeInterdiction}{/if}{#if leg.usedReverseFallback} · 1-way est.{/if})
              </td>
              <td>{leg.unitsLoaded} u</td>
              <td class="muted">-{leg.operatingCostCr.toLocaleString()} cr</td>
              <td class:pos={leg.netProfitCr > 0} class:neg={leg.netProfitCr <= 0}>
                {leg.netProfitCr >= 0 ? "+" : ""}{leg.netProfitCr.toLocaleString()} cr
              </td>
              <td><strong>{leg.netProfitPerDayCr.toLocaleString()} cr/d</strong></td>
              <td>{leg.riskAdjustedPerDayCr.toLocaleString()} cr/d</td>
            </tr>
          {/each}
        </tbody>
      </table>
    </div>
  </div>
{/if}

<style>
  .voyage-box {
    margin-top: 8px;
    padding: 8px;
    border-radius: 6px;
    background: rgba(15, 23, 42, 0.85);
    border: 1px solid rgba(148, 163, 184, 0.24);
    display: flex;
    flex-direction: column;
    gap: 6px;
    font-size: 11px;
  }
  .voyage-head,
  .voyage-controls {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 6px;
  }
  .hull-pick {
    display: flex;
    align-items: center;
    gap: 4px;
  }
  .hull-pick select {
    background: rgba(2, 6, 23, 0.9);
    border: 1px solid rgba(148, 163, 184, 0.35);
    color: #f8fafc;
    border-radius: 4px;
    padding: 2px 6px;
    font-size: 11px;
  }
  .chip {
    padding: 2px 6px;
    border-radius: 4px;
    background: rgba(30, 41, 59, 0.88);
    border: 1px solid rgba(148, 163, 184, 0.28);
    color: #e2e8f0;
  }
  .chip.ok {
    border-color: rgba(52, 211, 153, 0.5);
    color: #a7f3d0;
  }
  .chip.warn {
    border-color: rgba(251, 191, 36, 0.55);
    color: #fde68a;
  }
  .voyage-warns {
    padding: 5px 8px;
    border-radius: 4px;
    background: rgba(120, 53, 15, 0.28);
    border: 1px solid rgba(251, 191, 36, 0.4);
    color: #fde68a;
  }
  .voyage-table-wrap {
    overflow-x: auto;
  }
  .voyage-table {
    width: 100%;
    border-collapse: collapse;
    font-size: 11px;
  }
  .voyage-table th,
  .voyage-table td {
    text-align: left;
    padding: 4px 6px;
    border-bottom: 1px solid rgba(148, 163, 184, 0.14);
  }
  .voyage-table tr.outlier td {
    background: rgba(245, 158, 11, 0.12);
  }
  .pos {
    color: #6ee7b7;
  }
  .neg {
    color: #fca5a5;
  }
  .muted {
    color: #94a3b8;
  }
  .mini-tag {
    display: inline-block;
    margin-left: 4px;
    padding: 0 4px;
    border-radius: 3px;
    font-size: 9px;
    background: rgba(51, 65, 85, 0.85);
    color: #cbd5e1;
  }
  .mini-tag.warn {
    background: rgba(180, 83, 9, 0.35);
    color: #fde68a;
  }
</style>
