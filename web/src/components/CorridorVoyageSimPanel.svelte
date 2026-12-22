<script lang="ts">
  // The quick trade leg under the `Trade Arbitrage` table of CorridorStudio.
  import type { JsonValue } from "../lib/proto";
  import type { GoodCatalogEntry } from "../lib/content/store";
  import { listTradeLegPorts, upsertCorridorTradeLeg } from "../lib/content/corridor-voyage-sim";

  let {
    documentJson,
    goods = [],
    onApplyDoc,
  }: {
    documentJson: JsonValue | null;
    goods?: ReadonlyArray<Pick<GoodCatalogEntry, "id" | "label">>;
    onApplyDoc?: (nextDoc: JsonValue) => void;
  } = $props();

  let legBuyPort = $state("");
  let legSellPort = $state("");
  let legBuyVendor = $state("");
  let legSellVendor = $state("");
  let legGoodId = $state("");
  let legAskCr = $state(100);
  let legBidCr = $state(160);
  let legStatus = $state("");

  const ports = $derived(listTradeLegPorts(documentJson));
  const buyPort = $derived(ports.find((p) => p.id === legBuyPort) ?? ports[0]);
  const sellPort = $derived(
    ports.find((p) => p.id === legSellPort) ?? ports.find((p) => p.id !== buyPort?.id),
  );
  const buyVendor = $derived(
    buyPort?.vendorOrgs.find((org) => org === legBuyVendor) ?? buyPort?.vendorOrgs[0] ?? "",
  );
  const sellVendor = $derived(
    sellPort?.vendorOrgs.find((org) => org === legSellVendor) ?? sellPort?.vendorOrgs[0] ?? "",
  );
  const goodId = $derived(legGoodId || goods[0]?.id || "metals");

  function handleApplyTradeLeg(): void {
    if (!documentJson || !onApplyDoc || !buyPort || !sellPort) return;
    const res = upsertCorridorTradeLeg(documentJson, {
      buyPortId: buyPort.id,
      sellPortId: sellPort.id,
      buyVendorOrg: buyVendor,
      sellVendorOrg: sellVendor,
      goodId,
      askCr: legAskCr,
      bidCr: legBidCr,
    });
    if (!res.applied) {
      legStatus = res.reason ?? "Could not update trade leg.";
      return;
    }
    legStatus = `Set ${goodId}: ${buyPort.venue} asks ${Math.round(legAskCr)} cr, ${sellPort.venue} bids ${Math.round(legBidCr)} cr.`;
    onApplyDoc(res.doc);
  }
</script>

{#snippet picker(label: string, value: string, options: Array<[string, string]>, pick: (v: string) => void)}
  <select aria-label={label} {value} onchange={(e) => pick(e.currentTarget.value)}>
    {#each options as [id, text] (id)}
      <option value={id}>{text}</option>
    {/each}
  </select>
{/snippet}

{#if onApplyDoc && buyPort && sellPort}
  <div class="leg-builder" data-testid="quick-trade-leg-builder">
    <strong>Quick Trade Leg:</strong>
    {@render picker("Trade leg buy port", buyPort.id, ports.map((p) => [p.id, `Buy @ ${p.venue}`]), (v) => (legBuyPort = v))}
    {@render picker("Trade leg selling vendor", buyVendor, buyPort.vendorOrgs.map((o) => [o, o || "vendor"]), (v) => (legBuyVendor = v))}
    {@render picker("Trade leg sell port", sellPort.id, ports.map((p) => [p.id, `Sell @ ${p.venue}`]), (v) => (legSellPort = v))}
    {@render picker("Trade leg buying vendor", sellVendor, sellPort.vendorOrgs.map((o) => [o, o || "vendor"]), (v) => (legSellVendor = v))}
    {@render picker("Trade leg commodity", goodId, goods.length === 0 ? [["metals", "metals"]] : goods.map((g) => [g.id, g.label || g.id]), (v) => (legGoodId = v))}
    <label class="price-input">
      <span>Ask</span>
      <input type="number" min="1" step="1" aria-label="Trade leg ask price" bind:value={legAskCr} />
    </label>
    <label class="price-input">
      <span>Bid</span>
      <input type="number" min="1" step="1" aria-label="Trade leg bid price" bind:value={legBidCr} />
    </label>
    <button type="button" class="apply-leg-btn" onclick={handleApplyTradeLeg}>Apply Trade Leg</button>
    {#if legStatus}
      <span class="muted" role="status">{legStatus}</span>
    {/if}
  </div>
{/if}

<style>
  .leg-builder {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 8px;
    margin-top: 8px;
    padding: 5px 7px;
    border-radius: 4px;
    background: rgba(2, 6, 23, 0.55);
    border: 1px solid rgba(148, 163, 184, 0.18);
    font-size: 11px;
  }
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
  .muted {
    color: #94a3b8;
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
