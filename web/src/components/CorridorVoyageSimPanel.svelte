<script lang="ts">
  // Interactive Freighter Voyage Profit, Propellant Operating Cost, Hazard Risk &
  // Dominant Trade Outlier Simulator inside CorridorStudio (Content Studio PR 36).
  import type { JsonValue } from "../lib/proto";
  import type { GoodCatalogEntry } from "../lib/content/store";
  import {
    buildFleetTradeAssignmentMatrix,
    FREIGHTER_HULL_PRESETS,
    planCorridorTradeLoops,
    seedBackhaulReturnLeg,
    simulateCorridorVoyages,
    upsertCorridorTradeLeg,
  } from "../lib/content/corridor-voyage-sim";

  let {
    documentJson,
    goods = [],
    onApplyDoc,
  }: {
    documentJson: JsonValue | null;
    goods?: ReadonlyArray<
      Pick<GoodCatalogEntry, "id" | "label" | "measures"> & { stowage?: string }
    >;
    onApplyDoc?: (nextDoc: JsonValue) => void;
  } = $props();

  let selectedHullId = $state("dray");
  let holdFillPct = $state(100);
  let fuelCostMultiplier = $state(1.0);
  let legBuyPort = $state("");
  let legSellPort = $state("");
  let legGoodId = $state("");
  let legAskCr = $state(100);
  let legBidCr = $state(160);
  let legStatus = $state("");

  const portOptions = $derived.by(() => {
    const out: Array<{ id: string; venue: string }> = [];
    if (documentJson && typeof documentJson === "object" && !Array.isArray(documentJson)) {
      const entries = (documentJson as Record<string, unknown>).entries;
      if (entries && typeof entries === "object" && !Array.isArray(entries)) {
        for (const [id, raw] of Object.entries(entries as Record<string, unknown>)) {
          if (!raw || typeof raw !== "object" || Array.isArray(raw)) continue;
          const rec = raw as Record<string, unknown>;
          if (rec.kind !== "port") continue;
          const def = rec.def as Record<string, unknown> | undefined;
          const vendors = Array.isArray(def?.vendors) ? def!.vendors : [];
          if (vendors.length === 0) continue;
          out.push({ id, venue: String(def?.venue ?? id) });
        }
      }
    }
    return out.sort((a, b) => a.id.localeCompare(b.id));
  });

  const resolvedBuyPort = $derived(legBuyPort || portOptions[0]?.id || "");
  const resolvedSellPort = $derived(
    legSellPort || portOptions.find((p) => p.id !== resolvedBuyPort)?.id || "",
  );
  const resolvedGoodId = $derived(legGoodId || goods[0]?.id || "metals");

  const report = $derived(
    simulateCorridorVoyages(documentJson, goods, selectedHullId, {
      holdFillPct,
      fuelCostMultiplier,
    }),
  );
  const loopReport = $derived(planCorridorTradeLoops(report));
  const fleetMatrix = $derived(
    buildFleetTradeAssignmentMatrix(documentJson, goods, {
      holdFillPct,
      fuelCostMultiplier,
    }),
  );

  function handleSeedTopBackhaul(): void {
    if (!documentJson || !onApplyDoc || loopReport.deadheadRoutes.length === 0) return;
    const top = loopReport.deadheadRoutes[0]!;
    const res = seedBackhaulReturnLeg(documentJson, top, resolvedGoodId, 180, 35);
    if (!res.applied) return;
    legStatus = `Seeded return backhaul ${resolvedGoodId}: ${top.leg.sellVenue} (${res.askCr} cr) → ${top.leg.buyVenue} (${res.bidCr} cr).`;
    onApplyDoc(res.doc);
  }

  function handleApplyTradeLeg(): void {
    if (!documentJson || !onApplyDoc) return;
    const res = upsertCorridorTradeLeg(documentJson, {
      buyPortId: resolvedBuyPort,
      sellPortId: resolvedSellPort,
      goodId: resolvedGoodId,
      askCr: legAskCr,
      bidCr: legBidCr,
    });
    if (!res.applied) {
      legStatus = res.reason ?? "Could not update trade leg.";
      return;
    }
    legStatus = `Balanced ${resolvedGoodId}: ${resolvedBuyPort} (${legAskCr} cr) → ${resolvedSellPort} (${legBidCr} cr).`;
    onApplyDoc(res.doc);
  }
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
        <span class="chip" data-testid="voyage-profitable-chip">
          {report.profitableLegCount}/{report.legs.length} profitable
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

    <div class="sensitivity-bar" data-testid="voyage-sensitivity-controls">
      <label class="sens-slider">
        <span>Hold Fill: <strong>{report.holdFillPct}%</strong></span>
        <input
          type="range"
          min="10"
          max="100"
          step="5"
          aria-label="Hold fill percentage"
          bind:value={holdFillPct}
        />
      </label>
      <label class="sens-slider">
        <span>Fuel / Op Cost: <strong>{report.fuelCostMultiplier.toFixed(2)}x</strong></span>
        <input
          type="range"
          min="0.5"
          max="2.5"
          step="0.25"
          aria-label="Fuel cost multiplier"
          bind:value={fuelCostMultiplier}
        />
      </label>
    </div>

    {#if onApplyDoc && portOptions.length >= 2}
      <div class="leg-builder" data-testid="quick-trade-leg-builder">
        <strong>Quick Trade Leg:</strong>
        <select
          aria-label="Trade leg buy port"
          value={resolvedBuyPort}
          onchange={(e) => (legBuyPort = (e.currentTarget as HTMLSelectElement).value)}
        >
          {#each portOptions as p (p.id)}
            <option value={p.id}>Buy @ {p.venue}</option>
          {/each}
        </select>
        <select
          aria-label="Trade leg sell port"
          value={resolvedSellPort}
          onchange={(e) => (legSellPort = (e.currentTarget as HTMLSelectElement).value)}
        >
          {#each portOptions as p (p.id)}
            <option value={p.id}>Sell @ {p.venue}</option>
          {/each}
        </select>
        <select
          aria-label="Trade leg commodity"
          value={resolvedGoodId}
          onchange={(e) => (legGoodId = (e.currentTarget as HTMLSelectElement).value)}
        >
          {#if goods.length === 0}
            <option value="metals">metals</option>
          {:else}
            {#each goods as g (g.id)}
              <option value={g.id}>{g.label || g.id}</option>
            {/each}
          {/if}
        </select>
        <label class="price-input">
          <span>Ask</span>
          <input type="number" min="1" aria-label="Trade leg ask price" bind:value={legAskCr} />
        </label>
        <label class="price-input">
          <span>Bid</span>
          <input type="number" min="1" aria-label="Trade leg bid price" bind:value={legBidCr} />
        </label>
        <button type="button" class="apply-leg-btn" onclick={handleApplyTradeLeg}>
          Apply Trade Leg
        </button>
        {#if legStatus}
          <span class="muted">{legStatus}</span>
        {/if}
      </div>
    {/if}

    {#if report.warnings.length > 0}
      <div class="voyage-warns" role="status">
        {#each report.warnings as w, idx (idx)}
          <div>{w}</div>
        {/each}
      </div>
    {/if}

    <div class="loop-strip" data-testid="corridor-trade-loops">
      <div class="voyage-controls">
        <strong>Multi-Hop Trade Loops</strong>
        <span class="chip" class:ok={loopReport.twoWayBalanceScore >= 80} class:warn={loopReport.twoWayBalanceScore < 80}>
          2-Way Balance: {loopReport.twoWayBalanceScore}%
        </span>
        <span class="chip">{loopReport.roundTripCount} Round-Trip</span>
        <span class="chip">{loopReport.triangularLoopCount} Triangular</span>
        {#if loopReport.deadheadRoutes.length > 0}
          <span class="chip warn">{loopReport.deadheadRoutes.length} Deadhead</span>
        {/if}
        {#if onApplyDoc && loopReport.deadheadRoutes.length > 0}
          <button type="button" class="apply-leg-btn" onclick={handleSeedTopBackhaul}>
            Seed Return Backhaul
          </button>
        {/if}
      </div>
      {#if loopReport.bestLoop}
        <div class="muted">
          Best Loop ({loopReport.bestLoop.kind === "triangular" ? "3-hop" : "2-hop"}):
          {[...loopReport.bestLoop.portVenues, loopReport.bestLoop.portVenues[0]].join(" → ")}
          · {loopReport.bestLoop.totalDays}d · +{loopReport.bestLoop.totalNetProfitCr.toLocaleString()} cr
          ({loopReport.bestLoop.loopNetPerDayCr.toLocaleString()} cr/d · risk-adj {loopReport.bestLoop.riskAdjustedPerDayCr.toLocaleString()} cr/d)
        </div>
      {/if}
    </div>

    <div class="loop-strip" data-testid="fleet-convoy-matrix">
      <div class="voyage-controls">
        <strong>Fleet Convoy Mix</strong>
        <span
          class="chip"
          class:ok={fleetMatrix.hullDiversityScore >= 75}
          class:warn={fleetMatrix.hullDiversityScore < 75}
        >
          Grade {fleetMatrix.grade} ({fleetMatrix.hullDiversityScore}%)
        </span>
        <span class="chip">
          Combined: <strong>{fleetMatrix.combinedConvoyDailyNetCr.toLocaleString()} cr/d</strong>
        </span>
        {#each fleetMatrix.hullRows as hr (hr.hullId)}
          <button
            type="button"
            class="chip"
            class:ok={!hr.obsolete && selectedHullId === hr.hullId}
            class:warn={hr.obsolete}
            data-testid={`fleet-hull-chip-${hr.hullId}`}
            onclick={() => (selectedHullId = hr.hullId)}
          >
            {hr.hullId}: {hr.wonLegCount} won ({hr.bestLegRiskAdjPerDayCr.toLocaleString()} cr/d)
          </button>
        {/each}
      </div>
    </div>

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
            <th>Return</th>
            <th>Break-Even</th>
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
              <td class:pos={leg.roiPct > 0} class:neg={leg.roiPct <= 0}>
                {leg.roiPct >= 0 ? "+" : ""}{leg.roiPct.toFixed(1)}%
              </td>
              <td>
                {leg.breakEvenFillPct !== null ? `${leg.breakEvenFillPct}%` : "N/A"}
              </td>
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
  .sensitivity-bar,
  .leg-builder {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 8px;
    padding: 5px 7px;
    border-radius: 4px;
    background: rgba(2, 6, 23, 0.55);
    border: 1px solid rgba(148, 163, 184, 0.18);
  }
  .sens-slider,
  .price-input {
    display: flex;
    align-items: center;
    gap: 5px;
    color: #cbd5e1;
  }
  .leg-builder select,
  .price-input input {
    background: rgba(15, 23, 42, 0.95);
    border: 1px solid rgba(148, 163, 184, 0.35);
    color: #f8fafc;
    border-radius: 4px;
    padding: 2px 5px;
    font-size: 11px;
  }
  .price-input input {
    width: 64px;
  }
  .apply-leg-btn {
    background: rgba(16, 185, 129, 0.22);
    border: 1px solid #10b981;
    color: #a7f3d0;
    border-radius: 4px;
    padding: 2px 8px;
    font-size: 11px;
    cursor: pointer;
  }
</style>
