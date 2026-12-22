<script lang="ts">
  // Cut CS.4 & CS.5b — Corridor (`lane/ceres_phobos.json`) & Relays (`relays/luna_ceres.json`,
  // `relays/manufacture-v1.json`) Studio (doc 34 §5.2, D-34-6).
  import { SUITE_SCOPE_NOTE } from "$lib/content/shipped-guns";
  import type { JsonValue } from "$lib/proto";
  import type { CatalogData } from "$lib/content/store";
  import {
    type CorridorEntrySummary,
    type CorridorFilter,
    type PortOrgDraft,
    type PortSiteDraft,
    type PortVendorDraft,
    type RelayNodeDraft,
    type RelayPairDraft,
    type RelayRecipeDraft,
    type StationFeatureDraft,
    type StationRoomDraft,
    addPortOrg,
    addPortVendor,
    duplicatePortOrg,
    duplicatePortVendor,
    extractCorridorEntries,
    extractPortOrgs,
    extractPortSite,
    extractPortVendors,
    extractRelayNodes,
    extractRelayPairs,
    extractRelayRecipe,
    extractStationFeature,
    extractStationRoom,
    removePortOrg,
    removePortVendor,
    removeRoomDetail,
    updateCorridorEntryDef,
    updatePortOrg,
    updatePortSiteBlock,
    updatePortSiteMeta,
    updatePortVendor,
    updateRelayNode,
    updateRelayPair,
    updateRelayRecipe,
    updateStationFeature,
    updateStationRoom,
    upsertRoomDetail,
  } from "$lib/content/corridor-editor";
  import {
    auditCorridorArbitrageStability,
    buildCorridorMapLayout,
    computeClaimBlockHeat,
    computeCorridorArbitrage,
    stabilizeCorridorArbitrage,
  } from "$lib/content/corridor-arbitrage";
  import {
    analyzeCorridorServiceReadiness,
    auditCorridorNetwork,
    healCorridorNetworkServices,
    symmetrizeAsymmetricRoutes,
  } from "$lib/content/corridor-network-audit";
  import {
    type RelayHardwareEcosystemPackInput,
    analyzeRelayNetwork,
    auditCatalogRelayHardwareEcosystem,
    hardenRelayRedundancy,
    isRelayHardwareEcosystemPackDoc,
    simulateRelayFailover,
  } from "$lib/content/hardware-relay-studio";
  import {
    analyzeRelayCoverageReadiness,
    auditRelayCoverage,
    healRelayNetworkCoverage,
    syncRelayStationCoverage,
  } from "$lib/content/relay-coverage-audit";
  import type { StagedWorkspaceFile } from "$lib/content/workspace-pr";
  import RegionBiomePanel from "./RegionBiomePanel.svelte";
  import OuterBodiesStudio from "./OuterBodiesStudio.svelte";
  import StorefrontEconomicsPanel from "./StorefrontEconomicsPanel.svelte";
  import CorridorVoyageSimPanel from "./CorridorVoyageSimPanel.svelte";

  let {
    documentJson,
    catalog = null,
    stagedFiles = [],
    onChange,
  }: {
    documentJson: JsonValue | null;
    catalog?: CatalogData | null;
    stagedFiles?: readonly StagedWorkspaceFile[];
    onChange: (nextDoc: JsonValue) => void;
  } = $props();

  let filter = $state<CorridorFilter>("all");
  let searchQuery = $state("");
  let selectedId = $state<string | null>(null);
  let visualTab = $state<"map" | "arbitrage" | "network" | "hidden">("map");
  let simulatedFailedRelayNode = $state<string | null>(null);

  const entries = $derived<CorridorEntrySummary[]>(
    extractCorridorEntries(documentJson),
  );
  const kindCounts = $derived.by(() => {
    const counts: Record<string, number> = {
      port: 0,
      route: 0,
      location: 0,
      room: 0,
      feature: 0,
      body: 0,
      relay: 0,
      region: 0,
    };
    for (const e of entries) {
      counts[e.kind] = (counts[e.kind] ?? 0) + 1;
    }
    return counts;
  });
  const hasCorridorNetwork = $derived(
    entries.some((e) => e.kind === "port" || e.kind === "route"),
  );
  const corridorMap = $derived(
    hasCorridorNetwork ? buildCorridorMapLayout(documentJson, 620, 260) : null,
  );
  const arbitrageRows = $derived(
    hasCorridorNetwork
      ? computeCorridorArbitrage(documentJson, catalog?.goods ?? [])
      : [],
  );
  const arbitrageStability = $derived(
    hasCorridorNetwork
      ? auditCorridorArbitrageStability(documentJson, catalog?.goods ?? [])
      : null,
  );
  const networkAudit = $derived(
    hasCorridorNetwork ? auditCorridorNetwork(documentJson) : null,
  );
  const serviceReadiness = $derived(
    hasCorridorNetwork ? analyzeCorridorServiceReadiness(documentJson) : null,
  );

  const filteredEntries = $derived<CorridorEntrySummary[]>(
    entries.filter((e) => {
      if (filter !== "all" && e.kind !== filter) return false;
      const q = searchQuery.trim().toLowerCase();
      if (!q) return true;
      return (
        e.id.toLowerCase().includes(q) ||
        e.label.toLowerCase().includes(q) ||
        e.subtitle.toLowerCase().includes(q) ||
        e.kind.toLowerCase().includes(q)
      );
    }),
  );

  $effect(() => {
    const first = filteredEntries[0];
    if (
      first &&
      (!selectedId || !filteredEntries.some((e) => e.id === selectedId))
    ) {
      selectedId = first.id;
    } else if (filteredEntries.length === 0) {
      selectedId = null;
    }
  });

  const activeEntry = $derived<CorridorEntrySummary | null>(
    entries.find((e) => e.id === selectedId) ?? null,
  );

  const portOrgs = $derived<PortOrgDraft[]>(
    activeEntry?.kind === "port" ? extractPortOrgs(activeEntry.def) : [],
  );

  const portVendors = $derived<PortVendorDraft[]>(
    activeEntry?.kind === "port" ? extractPortVendors(activeEntry.def) : [],
  );

  const portSite = $derived<PortSiteDraft | null>(
    activeEntry?.kind === "port" ? extractPortSite(activeEntry.def) : null,
  );

  const relayNodes = $derived<RelayNodeDraft[]>(
    activeEntry?.kind === "relay" ? extractRelayNodes(activeEntry.def) : [],
  );

  const relayPairs = $derived<RelayPairDraft[]>(
    activeEntry?.kind === "relay" ? extractRelayPairs(activeEntry.def) : [],
  );

  const relayRecipe = $derived<RelayRecipeDraft | null>(
    activeEntry?.kind === "relay" ? extractRelayRecipe(activeEntry.def) : null,
  );

  const stationRoom = $derived<StationRoomDraft | null>(
    activeEntry?.kind === "room" ? extractStationRoom(activeEntry.def) : null,
  );

  const stationFeature = $derived<StationFeatureDraft | null>(
    activeEntry?.kind === "feature"
      ? extractStationFeature(activeEntry.def)
      : null,
  );

  let newDetailKeyword = $state("");
  let newDetailProse = $state("");
  let relayEcoCopyNote = $state("");

  const catalogRelayHardwareEcosystem = $derived.by(() => {
    const packs: RelayHardwareEcosystemPackInput[] = [];
    let activeManifestId = "";
    if (documentJson && isRelayHardwareEcosystemPackDoc(documentJson)) {
      const m = (documentJson as Record<string, unknown>).manifest;
      if (m && typeof m === "object" && !Array.isArray(m)) {
        activeManifestId = String((m as Record<string, unknown>).id ?? "").trim();
      }
      packs.push({ packId: activeManifestId || "active_relay", doc: documentJson });
    }
    let skippedSelf = false;
    for (const sf of stagedFiles) {
      if (!sf.currentDoc) continue;
      if (sf.currentDoc === documentJson) continue;
      if (!skippedSelf && activeManifestId && sf.id === activeManifestId && isRelayHardwareEcosystemPackDoc(sf.currentDoc)) {
        skippedSelf = true;
        continue;
      }
      packs.push({ packId: sf.repoPath || sf.id, doc: sf.currentDoc });
    }
    return packs.length > 0 ? auditCatalogRelayHardwareEcosystem(packs, catalog?.goods ?? []) : null;
  });

  async function copyRelayEcosystemMarkdown(): Promise<void> {
    if (!catalogRelayHardwareEcosystem) return;
    if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
      try {
        await navigator.clipboard.writeText(`${catalogRelayHardwareEcosystem.markdownReport}\n\n${SUITE_SCOPE_NOTE}`);
        relayEcoCopyNote = "Copied Ecosystem Matrix (.md)";
        return;
      } catch {
        // fall through
      }
    }
    relayEcoCopyNote = "Generated Ecosystem Matrix (.md)";
  }

  const catalogGoods = $derived<string[]>(
    catalog?.goods && catalog.goods.length > 0
      ? catalog.goods.map((g) => g.id)
      : [
          "metals",
          "volatiles",
          "propellant",
          "provisions",
          "structural_alloys",
          "industrial_parts",
          "instrument_boards",
          "carbon_feedstock",
          "metal_ore",
          "ice_ore",
          "carbon_ore",
          "strategic_ore",
        ],
  );

  const signatoryOptions = $derived<Array<{ value: string; label: string }>>(
    (catalog?.npcs ?? []).map((n) => {
      const areaPrefix = n.room_pack.startsWith("neighborhood.")
        ? n.room_pack
        : n.pack_id.replace("tacsim.cast.", "neighborhood.");
      const val = `${areaPrefix}.${n.entry_id}`;
      return {
        value: val,
        label: `${n.name} (${val})`,
      };
    }),
  );

  function commitDef(nextDef: Record<string, unknown>): void {
    if (!documentJson || !activeEntry || activeEntry.readOnly) return;
    onChange(updateCorridorEntryDef(documentJson, activeEntry.id, nextDef));
  }

  function patchField(key: string, value: unknown): void {
    if (!activeEntry || activeEntry.readOnly) return;
    commitDef({
      ...activeEntry.def,
      [key]: value,
    });
  }

  function patchSubJson(key: string, rawText: string): void {
    if (!activeEntry || activeEntry.readOnly) return;
    try {
      const parsed = JSON.parse(rawText);
      patchField(key, parsed);
    } catch {
      // Wait for valid JSON before patching
    }
  }
</script>

<div class="corridor-studio">
  <div class="corridor-filter-bar">
    {#each [
      ["all", `All (${entries.length})`],
      ["port", `Ports (${kindCounts.port})`],
      ["route", `Routes (${kindCounts.route})`],
      ["location", `Locations (${kindCounts.location})`],
      ["room", `Station Rooms (${kindCounts.room})`],
      ["feature", `Station Features (${kindCounts.feature ?? 0})`],
      ...((kindCounts.region ?? 0) > 0 ? [["region", `Regions (${kindCounts.region ?? 0})`]] : []),
      ["body", `Ephemeris Bodies (${kindCounts.body ?? 0}, read-only)`],
      ["relay", `Relays & Manufacture (${kindCounts.relay})`],
    ] as [id, label] (id)}
      <button
        type="button"
        class="filter-pill"
        class:active={filter === id}
        onclick={() => (filter = id as CorridorFilter)}
      >
        {label}
      </button>
    {/each}
    {#if hasCorridorNetwork}
      <span class="vis-divider"></span>
      <button
        type="button"
        class="filter-pill"
        class:active={visualTab === "map"}
        onclick={() => (visualTab = "map")}
      >
        Orbital Map
      </button>
      <button
        type="button"
        class="filter-pill"
        class:active={visualTab === "arbitrage"}
        onclick={() => (visualTab = "arbitrage")}
      >
        Trade Arbitrage ({arbitrageRows.length})
      </button>
      <button
        type="button"
        class="filter-pill"
        class:active={visualTab === "network"}
        onclick={() => (visualTab = "network")}
      >
        Network Audit ({networkAudit?.findings.length ?? 0})
      </button>
      <button
        type="button"
        class="filter-pill"
        class:active={visualTab === "hidden"}
        onclick={() => (visualTab = "hidden")}
      >
        Hide Visuals
      </button>
    {/if}
  </div>

  {#if hasCorridorNetwork && visualTab === "map" && corridorMap}
    <div class="visual-deck">
      <div class="section-head">
        <strong>
          Solar Corridor Orbital Map ({corridorMap.nodes.length} stations &amp; sites · {corridorMap.edges.length} routes)
        </strong>
        <span class="vis-hint">Click any port node or route arc to inspect and edit</span>
      </div>
      <div class="map-scroll">
        <svg
          class="corridor-map-svg"
          viewBox={`0 0 ${corridorMap.width} ${corridorMap.height}`}
          role="img"
          aria-label="Solar corridor orbital port and route map"
        >
          <circle cx={corridorMap.centerX} cy={corridorMap.centerY} r="7" fill="#f0c674" />
          <text
            x={corridorMap.centerX + 10}
            y={corridorMap.centerY + 3}
            fill="#f0c674"
            font-size="9"
          >
            Sol
          </text>
          {#each corridorMap.rings as ring (ring.label)}
            <ellipse
              cx={corridorMap.centerX}
              cy={corridorMap.centerY}
              rx={Math.round(ring.radiusPx * 1.48)}
              ry={Math.round(ring.radiusPx * 0.88)}
              fill="none"
              stroke="#21262d"
              stroke-dasharray="3 4"
            />
          {/each}

          {#each corridorMap.edges as edge (edge.id)}
            {@const activeRoute = selectedId === edge.routeId}
            <g
              class="map-clickable"
              role="button"
              tabindex="0"
              aria-label={`Select route ${edge.routeId}`}
              onclick={() => {
                filter = "all";
                selectedId = edge.routeId;
              }}
              onkeydown={(e) => {
                if (e.key === "Enter" || e.key === " ") {
                  e.preventDefault();
                  filter = "all";
                  selectedId = edge.routeId;
                }
              }}
            >
              <path
                d={edge.path}
                fill="none"
                stroke={activeRoute
                  ? "#79c0ff"
                  : edge.maxHazard >= 4
                    ? "#d29922"
                    : "#388bfd"}
                stroke-opacity={activeRoute ? "0.95" : "0.48"}
                stroke-width={activeRoute ? "2.4" : "1.3"}
              />
              {#if activeRoute}
                <text x={edge.midX} y={edge.midY - 4} fill="#e6edf3" font-size="9" text-anchor="middle">
                  {edge.durationDays}d
                </text>
              {/if}
            </g>
          {/each}

          {#each corridorMap.nodes as node (node.id)}
            {@const targetId = node.portId ?? node.id}
            {@const isSel = selectedId === targetId}
            <g
              class="map-clickable"
              role="button"
              tabindex="0"
              aria-label={`Select corridor node ${node.label}`}
              onclick={() => {
                filter = "all";
                selectedId = targetId;
              }}
              onkeydown={(e) => {
                if (e.key === "Enter" || e.key === " ") {
                  e.preventDefault();
                  filter = "all";
                  selectedId = targetId;
                }
              }}
            >
              <circle
                cx={node.x}
                cy={node.y}
                r={isSel ? 7 : node.isHub ? 5.5 : 4.5}
                fill={node.isMiningSite ? "#3fb950" : node.isHub ? "#58a6ff" : "#8b949e"}
                stroke={isSel ? "#ffffff" : "#0d1117"}
                stroke-width={isSel ? "2" : "1"}
              />
              <text
                x={node.x + 8}
                y={node.y + 3}
                fill={isSel ? "#ffffff" : "#c9d1d9"}
                font-size="9.5"
                font-weight={node.isHub ? "600" : "400"}
              >
                {node.label}
              </text>
            </g>
          {/each}
        </svg>
      </div>
    </div>
  {:else if hasCorridorNetwork && visualTab === "arbitrage"}
    <div class="visual-deck">
      <div class="section-head">
        <strong>Cross-Port Trade Arbitrage Spread Matrix ({arbitrageRows.length} priced commodities)</strong>
        <span class="vis-hint">Live spreads across port vendor asks &amp; bids (Dray / Dray-P full hold)</span>
      </div>
      {#if arbitrageStability}
        <div
          class="arb-stability-card"
          class:is-blocked={!arbitrageStability.ready}
          data-testid="corridor-arbitrage-stability"
        >
          <div class="arb-stability-head">
            <span class="arb-grade-pill">
              Grade {arbitrageStability.grade} ({arbitrageStability.score}%)
            </span>
            <span class="arb-stability-summary">{arbitrageStability.summary}</span>
            {#if arbitrageStability.autoFixableCount > 0 && documentJson}
              <button
                type="button"
                class="mini-btn"
                data-testid="corridor-stabilize-arbitrage-btn"
                onclick={() => {
                  if (!documentJson) return;
                  const res = stabilizeCorridorArbitrage(
                    documentJson,
                    catalog?.goods ?? [],
                  );
                  if (res.changed) onChange(res.doc);
                }}
              >
                Auto-Stabilize Spreads ({arbitrageStability.autoFixableCount})
              </button>
            {/if}
          </div>
          {#if arbitrageStability.findings.length > 0}
            <ul class="arb-stability-findings">
              {#each arbitrageStability.findings.slice(0, 5) as finding, idx (`${finding.code}-${finding.portId}-${finding.goodId}-${idx}`)}
                <li class:is-err={finding.severity === "error"}>
                  <strong>{finding.code}</strong>: {finding.message}
                </li>
              {/each}
            </ul>
          {/if}
        </div>
      {/if}
      {#if arbitrageRows.length === 0}
        <div class="vis-hint">No overlapping vendor asks and bids found in this pack.</div>
      {:else}
        <div class="arb-table-wrap">
          <table class="arb-table" aria-label="Cross-port trade arbitrage matrix">
            <thead>
              <tr>
                <th>Commodity</th>
                <th>Best Buy (Ask)</th>
                <th>Best Sell (Bid)</th>
                <th>Spread / Unit</th>
                <th>Full Hold Profit</th>
                <th>Profit / Day</th>
              </tr>
            </thead>
            <tbody>
              {#each arbitrageRows as row (row.goodId)}
                <tr class:loop-warn={row.isSamePortLoop}>
                  <td>
                    <strong>{row.goodLabel}</strong>
                    {#if row.isSamePortLoop}
                      <span class="loop-pill">Same-Port Loop</span>
                    {/if}
                  </td>
                  <td>
                    <button
                      type="button"
                      class="link-btn"
                      onclick={() => {
                        filter = "port";
                        selectedId = row.buyPortId;
                      }}
                    >
                      {row.buyVenue} ({row.askPriceCr} cr)
                    </button>
                  </td>
                  <td>
                    <button
                      type="button"
                      class="link-btn"
                      onclick={() => {
                        filter = "port";
                        selectedId = row.sellPortId;
                      }}
                    >
                      {row.sellVenue} ({row.bidPriceCr} cr)
                    </button>
                  </td>
                  <td class:pos={row.unitMarginCr > 0} class:neg={row.unitMarginCr <= 0}>
                    {row.unitMarginCr >= 0 ? "+" : ""}{row.unitMarginCr} cr ({row.marginPct}%)
                  </td>
                  <td class:pos={row.fullHoldProfitCr > 0} class:neg={row.fullHoldProfitCr <= 0}>
                    {row.fullHoldProfitCr >= 0 ? "+" : ""}{row.fullHoldProfitCr.toLocaleString()} cr ({row.holdCapacityUnits} {row.holdShipLabel})
                  </td>
                  <td>
                    {#if row.profitPerDayCr !== null && row.routeDays !== null}
                      {row.profitPerDayCr.toLocaleString()} cr/d ({row.routeDays}d)
                    {:else}
                      —
                    {/if}
                  </td>
                </tr>
              {/each}
            </tbody>
          </table>
        </div>
        <CorridorVoyageSimPanel
          {documentJson}
          goods={catalog?.goods ?? []}
          onApplyDoc={onChange}
        />
      {/if}
    </div>
  {:else if hasCorridorNetwork && visualTab === "network" && networkAudit}
    <div class="visual-deck" data-testid="corridor-network-audit">
      <div class="section-head">
        <strong>
          Corridor Connectivity &amp; Market Liquidity Audit ({networkAudit.reachablePortCount}/{networkAudit.portCount} reachable · {networkAudit.totalCorridorCapitalCr.toLocaleString()} cr org capital)
        </strong>
        {#if serviceReadiness?.needsHealing && documentJson}
          <button
            type="button"
            class="mini-btn"
            data-testid="corridor-heal-services-btn"
            onclick={() => {
              if (!documentJson) return;
              const res = healCorridorNetworkServices(documentJson);
              if (res.healed) onChange(res.doc);
            }}
          >
            Heal Services &amp; Return Routes
          </button>
        {/if}
        {#if networkAudit.asymmetricPairs.length > 0 && documentJson}
          <button
            type="button"
            class="mini-btn"
            onclick={() => {
              if (!documentJson) return;
              const { doc: repaired, fixedCount } = symmetrizeAsymmetricRoutes(documentJson);
              if (fixedCount > 0) onChange(repaired);
            }}
          >
            Symmetrize Asymmetric Routes ({networkAudit.asymmetricPairs.length})
          </button>
        {/if}
      </div>
      {#if serviceReadiness}
        <div class="vis-hint" data-testid="corridor-service-readiness">
          Service Readiness: Grade {serviceReadiness.readinessGrade} ({serviceReadiness.readinessScore}%) · Fuel {serviceReadiness.fuelCoveragePct}% · Provisions {serviceReadiness.provisionsCoveragePct}% · Return Symmetry {serviceReadiness.routeSymmetryPct}% ({serviceReadiness.oneWayLegs.length} one-way leg{serviceReadiness.oneWayLegs.length === 1 ? "" : "s"}, {serviceReadiness.thinCapitalHubs.length} thin hub{serviceReadiness.thinCapitalHubs.length === 1 ? "" : "s"})
        </div>
      {/if}
      <div class="vis-hint">
        Anchor: {networkAudit.anchorLocationId ?? "none"} · {networkAudit.stronglyConnected ? "Strongly connected" : "Graph gaps detected"} · {networkAudit.totalVendors} vendors ({networkAudit.totalAsks} asks / {networkAudit.totalBids} bids) · {networkAudit.errorCount} errors, {networkAudit.warnCount} warnings
      </div>
      {#if networkAudit.ports.length > 0}
        <div class="arb-table-wrap">
          <table class="arb-table" aria-label="Corridor port connectivity and liquidity table">
            <thead>
              <tr>
                <th>Port</th>
                <th>Routes (In/Out)</th>
                <th>Graph</th>
                <th>Org Capital</th>
                <th>Supplies</th>
              </tr>
            </thead>
            <tbody>
              {#each networkAudit.ports as p (p.portId)}
                <tr class:loop-warn={!p.reachableFromAnchor || !p.canReturnToAnchor}>
                  <td>
                    <button
                      type="button"
                      class="link-btn"
                      onclick={() => {
                        filter = "port";
                        selectedId = p.portId;
                      }}
                    >
                      {p.venue}
                    </button>
                  </td>
                  <td>{p.inboundRoutes} / {p.outboundRoutes}</td>
                  <td>
                    {#if p.reachableFromAnchor && p.canReturnToAnchor}
                      <span class="pos">Connected</span>
                    {:else if p.reachableFromAnchor}
                      <span class="neg">One-Way</span>
                    {:else}
                      <span class="neg">Isolated</span>
                    {/if}
                  </td>
                  <td>{p.isMiningSite ? "Mining Site" : `${p.totalCapitalCr.toLocaleString()} cr`}</td>
                  <td>
                    {#if p.isMiningSite}
                      —
                    {:else}
                      {p.sellsPropellant ? "Fuel" : "No Fuel"} · {p.sellsProvisions ? "Food" : "No Food"}
                    {/if}
                  </td>
                </tr>
              {/each}
            </tbody>
          </table>
        </div>
      {/if}
      {#if networkAudit.findings.length > 0}
        <div class="relay-warn-list">
          {#each networkAudit.findings as f, idx (`${f.code}-${f.entryId}-${idx}`)}
            <div class="relay-warn-row">
              <button
                type="button"
                class="link-btn"
                onclick={() => {
                  filter = "all";
                  selectedId = f.entryId;
                }}
              >
                [{f.code}]
              </button>
              <span> {f.message}</span>
            </div>
          {/each}
        </div>
      {:else}
        <div class="pos">All ports strongly connected, balanced routes, and healthy hub liquidity.</div>
      {/if}
    </div>
  {/if}

  <div class="corridor-columns">
    <div class="entry-list">
      <input
        type="text"
        class="corridor-search"
        aria-label="Filter corridor entries"
        placeholder="Filter entries by id, label, or kind..."
        bind:value={searchQuery}
      />
      {#each filteredEntries as entry (entry.id)}
        <button
          type="button"
          class="entry-card"
          class:active={entry.id === selectedId}
          onclick={() => (selectedId = entry.id)}
        >
          <div class="row-top">
            <strong>{entry.label}</strong>
            <span class="kind-chip">{entry.kind}</span>
          </div>
          <div class="row-sub">
            <code>{entry.id}</code> · {entry.subtitle}
          </div>
        </button>
      {/each}
    </div>

    {#if activeEntry}
      <div class="entry-inspector">
        <div class="inspector-head">
          <h4>
            {activeEntry.label} (<code>{activeEntry.id}</code>)
          </h4>
          {#if activeEntry.readOnly}
            <span class="ro-badge">Read-Only (JPL Horizons ephemeris)</span>
          {/if}
        </div>

        {#if activeEntry.kind === "body" && documentJson}
          <OuterBodiesStudio
            doc={documentJson}
            activeBodyId={activeEntry.id}
            onSelectBody={(id) => (selectedId = id)}
            onChange={(nextDoc) => onChange(nextDoc)}
          />
        {:else if activeEntry.kind === "port"}
          <div class="field-grid">
            <label>
              <span>Venue Name</span>
              <input
                type="text"
                value={String(activeEntry.def.venue ?? "")}
                oninput={(e) => patchField("venue", (e.currentTarget as HTMLInputElement).value)}
              />
            </label>
            <label>
              <span>Location Ref</span>
              <input
                type="text"
                value={String(activeEntry.def.location ?? "")}
                oninput={(e) => patchField("location", (e.currentTarget as HTMLInputElement).value)}
              />
            </label>
            <label>
              <span>Neighborhood Area Ref</span>
              <input
                type="text"
                value={String(activeEntry.def.area ?? "")}
                oninput={(e) => patchField("area", (e.currentTarget as HTMLInputElement).value)}
              />
            </label>
          </div>

          <!-- Structured Port Organizations Builder -->
          <div class="builder-section">
            <div class="section-head">
              <strong>Organizations ({portOrgs.length})</strong>
              <button
                type="button"
                class="mini-btn"
                onclick={() => commitDef(addPortOrg(activeEntry.def))}
              >
                + Add Org
              </button>
            </div>
            {#each portOrgs as org, idx (idx)}
              <div class="sub-card">
                <div class="field-grid">
                  <label>
                    <span>Org ID</span>
                    <input
                      type="text"
                      value={org.id}
                      oninput={(e) =>
                        commitDef(
                          updatePortOrg(activeEntry.def, idx, {
                            id: (e.currentTarget as HTMLInputElement).value,
                          }),
                        )}
                    />
                  </label>
                  <label>
                    <span>Display Name</span>
                    <input
                      type="text"
                      value={org.name}
                      oninput={(e) =>
                        commitDef(
                          updatePortOrg(activeEntry.def, idx, {
                            name: (e.currentTarget as HTMLInputElement).value,
                          }),
                        )}
                    />
                  </label>
                  <label>
                    <span>Capital (Major Cr)</span>
                    <input
                      type="number"
                      value={org.capital_major}
                      oninput={(e) =>
                        commitDef(
                          updatePortOrg(activeEntry.def, idx, {
                            capital_major: Number((e.currentTarget as HTMLInputElement).value),
                          }),
                        )}
                    />
                  </label>
                  <label>
                    <span>Faction</span>
                    <input
                      type="text"
                      value={org.faction}
                      oninput={(e) =>
                        commitDef(
                          updatePortOrg(activeEntry.def, idx, {
                            faction: (e.currentTarget as HTMLInputElement).value,
                          }),
                        )}
                    />
                  </label>
                </div>
                <div class="card-action-row">
                  <button
                    type="button"
                    class="mini-btn"
                    onclick={() => commitDef(duplicatePortOrg(activeEntry.def, idx))}
                  >
                    Duplicate Org
                  </button>
                  <button
                    type="button"
                    class="mini-btn danger"
                    onclick={() => commitDef(removePortOrg(activeEntry.def, idx))}
                  >
                    Remove Org
                  </button>
                </div>
              </div>
            {/each}
          </div>

          <!-- Structured Port Vendors Builder -->
          <div class="builder-section">
            <div class="section-head">
              <strong>Vendors ({portVendors.length})</strong>
              <button
                type="button"
                class="mini-btn"
                onclick={() => commitDef(addPortVendor(activeEntry.def, activeEntry.id))}
              >
                + Add Vendor
              </button>
            </div>
            <StorefrontEconomicsPanel
              portDef={activeEntry.def}
              portId={activeEntry.id}
              goods={catalog?.goods ?? []}
              onPatchDef={(nextDef) => commitDef(nextDef)}
            />
            {#each portVendors as vendor, vIdx (vIdx)}
              <div class="sub-card">
                <div class="field-grid">
                  <label>
                    <span>Vendor Org</span>
                    <input
                      type="text"
                      value={vendor.org}
                      oninput={(e) =>
                        commitDef(
                          updatePortVendor(activeEntry.def, vIdx, {
                            ...vendor,
                            org: (e.currentTarget as HTMLInputElement).value,
                          }),
                        )}
                    />
                  </label>
                  <label>
                    <span>Signatory NPC</span>
                    <select
                      value={vendor.signatory}
                      onchange={(e) =>
                        commitDef(
                          updatePortVendor(activeEntry.def, vIdx, {
                            ...vendor,
                            signatory: (e.currentTarget as HTMLSelectElement).value,
                          }),
                        )}
                    >
                      <option value={vendor.signatory}>
                        {vendor.signatory || "(select signatory NPC)"}
                      </option>
                      {#each signatoryOptions as opt (opt.value)}
                        <option value={opt.value}>{opt.label}</option>
                      {/each}
                    </select>
                  </label>
                  <label>
                    <span>Storefront Item Ref</span>
                    <input
                      type="text"
                      value={vendor.storefront}
                      oninput={(e) =>
                        commitDef(
                          updatePortVendor(activeEntry.def, vIdx, {
                            ...vendor,
                            storefront: (e.currentTarget as HTMLInputElement).value,
                          }),
                        )}
                    />
                  </label>
                  <label>
                    <span>Clerk Agent</span>
                    <input
                      type="text"
                      value={vendor.agent}
                      oninput={(e) =>
                        commitDef(
                          updatePortVendor(activeEntry.def, vIdx, {
                            ...vendor,
                            agent: (e.currentTarget as HTMLInputElement).value,
                          }),
                        )}
                    />
                  </label>
                </div>

                <!-- Vendor Stock -->
                <div class="table-block">
                  <div class="section-head">
                    <span>Stock ({vendor.stock.length})</span>
                    <button
                      type="button"
                      class="mini-btn"
                      onclick={() =>
                        commitDef(
                          updatePortVendor(activeEntry.def, vIdx, {
                            ...vendor,
                            stock: [
                              ...vendor.stock,
                              { good: "metals", qty: 500, grade: 50, issue: 1 },
                            ],
                          }),
                        )}
                    >
                      + Stock
                    </button>
                  </div>
                  {#each vendor.stock as st, sIdx (sIdx)}
                    <div class="inline-row">
                      <select
                        value={st.good}
                        onchange={(e) => {
                          const nextStock = [...vendor.stock];
                          nextStock[sIdx] = {
                            ...st,
                            good: (e.currentTarget as HTMLSelectElement).value,
                          };
                          commitDef(
                            updatePortVendor(activeEntry.def, vIdx, {
                              ...vendor,
                              stock: nextStock,
                            }),
                          );
                        }}
                      >
                        {#each catalogGoods as g (g)}
                          <option value={g}>{g}</option>
                        {/each}
                      </select>
                      <input
                        type="number"
                        title="Quantity"
                        value={st.qty}
                        oninput={(e) => {
                          const nextStock = [...vendor.stock];
                          nextStock[sIdx] = {
                            ...st,
                            qty: Number((e.currentTarget as HTMLInputElement).value),
                          };
                          commitDef(
                            updatePortVendor(activeEntry.def, vIdx, {
                              ...vendor,
                              stock: nextStock,
                            }),
                          );
                        }}
                      />
                      <button
                        type="button"
                        class="mini-btn danger"
                        onclick={() => {
                          const nextStock = vendor.stock.filter((_, i) => i !== sIdx);
                          commitDef(
                            updatePortVendor(activeEntry.def, vIdx, {
                              ...vendor,
                              stock: nextStock,
                            }),
                          );
                        }}
                      >
                        ×
                      </button>
                    </div>
                  {/each}
                </div>

                <!-- Vendor Asks & Bids -->
                <div class="table-block">
                  <div class="section-head">
                    <span>Asks ({vendor.asks.length}) &amp; Bids ({vendor.bids.length})</span>
                    <div>
                      <button
                        type="button"
                        class="mini-btn"
                        onclick={() =>
                          commitDef(
                            updatePortVendor(activeEntry.def, vIdx, {
                              ...vendor,
                              asks: [
                                ...vendor.asks,
                                { good: "metals", price_major: 100, boards: ["exchange"] },
                              ],
                            }),
                          )}
                      >
                        + Ask
                      </button>
                      <button
                        type="button"
                        class="mini-btn"
                        onclick={() =>
                          commitDef(
                            updatePortVendor(activeEntry.def, vIdx, {
                              ...vendor,
                              bids: [
                                ...vendor.bids,
                                {
                                  good: "metal_ore",
                                  price_major: 50,
                                  intake: 100,
                                  boards: ["exchange"],
                                },
                              ],
                            }),
                          )}
                      >
                        + Bid
                      </button>
                    </div>
                  </div>
                  {#each vendor.asks as ask, aIdx (aIdx)}
                    <div class="inline-row">
                      <span class="tag-chip">ASK</span>
                      <select
                        value={ask.good}
                        onchange={(e) => {
                          const nextAsks = [...vendor.asks];
                          nextAsks[aIdx] = {
                            ...ask,
                            good: (e.currentTarget as HTMLSelectElement).value,
                          };
                          commitDef(
                            updatePortVendor(activeEntry.def, vIdx, {
                              ...vendor,
                              asks: nextAsks,
                            }),
                          );
                        }}
                      >
                        {#each catalogGoods as g (g)}
                          <option value={g}>{g}</option>
                        {/each}
                      </select>
                      <input
                        type="number"
                        title="Price (Major Cr)"
                        value={ask.price_major}
                        oninput={(e) => {
                          const nextAsks = [...vendor.asks];
                          nextAsks[aIdx] = {
                            ...ask,
                            price_major: Number((e.currentTarget as HTMLInputElement).value),
                          };
                          commitDef(
                            updatePortVendor(activeEntry.def, vIdx, {
                              ...vendor,
                              asks: nextAsks,
                            }),
                          );
                        }}
                      />
                      <button
                        type="button"
                        class="mini-btn danger"
                        aria-label={`Remove ask ${ask.good}`}
                        onclick={() => {
                          const nextAsks = vendor.asks.filter((_, i) => i !== aIdx);
                          commitDef(
                            updatePortVendor(activeEntry.def, vIdx, {
                              ...vendor,
                              asks: nextAsks,
                            }),
                          );
                        }}
                      >
                        ×
                      </button>
                    </div>
                  {/each}
                  {#each vendor.bids as bid, bIdx (bIdx)}
                    <div class="inline-row">
                      <span class="tag-chip">BID</span>
                      <select
                        value={bid.good}
                        onchange={(e) => {
                          const nextBids = [...vendor.bids];
                          nextBids[bIdx] = {
                            ...bid,
                            good: (e.currentTarget as HTMLSelectElement).value,
                          };
                          commitDef(
                            updatePortVendor(activeEntry.def, vIdx, {
                              ...vendor,
                              bids: nextBids,
                            }),
                          );
                        }}
                      >
                        {#each catalogGoods as g (g)}
                          <option value={g}>{g}</option>
                        {/each}
                      </select>
                      <input
                        type="number"
                        title="Price (Major Cr)"
                        value={bid.price_major}
                        oninput={(e) => {
                          const nextBids = [...vendor.bids];
                          nextBids[bIdx] = {
                            ...bid,
                            price_major: Number((e.currentTarget as HTMLInputElement).value),
                          };
                          commitDef(
                            updatePortVendor(activeEntry.def, vIdx, {
                              ...vendor,
                              bids: nextBids,
                            }),
                          );
                        }}
                      />
                      <input
                        type="number"
                        title="Intake Cap"
                        value={bid.intake}
                        oninput={(e) => {
                          const nextBids = [...vendor.bids];
                          nextBids[bIdx] = {
                            ...bid,
                            intake: Number((e.currentTarget as HTMLInputElement).value),
                          };
                          commitDef(
                            updatePortVendor(activeEntry.def, vIdx, {
                              ...vendor,
                              bids: nextBids,
                            }),
                          );
                        }}
                      />
                      <button
                        type="button"
                        class="mini-btn danger"
                        aria-label={`Remove bid ${bid.good}`}
                        onclick={() => {
                          const nextBids = vendor.bids.filter((_, i) => i !== bIdx);
                          commitDef(
                            updatePortVendor(activeEntry.def, vIdx, {
                              ...vendor,
                              bids: nextBids,
                            }),
                          );
                        }}
                      >
                        ×
                      </button>
                    </div>
                  {/each}
                </div>

                <!-- Vendor Mill Recipes -->
                <div class="table-block">
                  <div class="section-head">
                    <span>Mill Conversion Recipes ({vendor.mill.length})</span>
                    <button
                      type="button"
                      class="mini-btn"
                      onclick={() =>
                        commitDef(
                          updatePortVendor(activeEntry.def, vIdx, {
                            ...vendor,
                            mill: [
                              ...vendor.mill,
                              {
                                ore: "metal_ore",
                                into: "metals",
                                ratio_ore: 5,
                                ratio_product: 2,
                                batch_t: 20,
                                per_ic_day_t: 40,
                              },
                            ],
                          }),
                        )}
                    >
                      + Mill
                    </button>
                  </div>
                  {#each vendor.mill as ml, mIdx (mIdx)}
                    <div class="inline-row">
                      <select
                        aria-label="Mill input ore"
                        value={ml.ore}
                        onchange={(e) => {
                          const nextMill = [...vendor.mill];
                          nextMill[mIdx] = {
                            ...ml,
                            ore: (e.currentTarget as HTMLSelectElement).value,
                          };
                          commitDef(
                            updatePortVendor(activeEntry.def, vIdx, {
                              ...vendor,
                              mill: nextMill,
                            }),
                          );
                        }}
                      >
                        {#each catalogGoods as g (g)}
                          <option value={g}>{g}</option>
                        {/each}
                      </select>
                      <span>→</span>
                      <select
                        aria-label="Mill output product"
                        value={ml.into}
                        onchange={(e) => {
                          const nextMill = [...vendor.mill];
                          nextMill[mIdx] = {
                            ...ml,
                            into: (e.currentTarget as HTMLSelectElement).value,
                          };
                          commitDef(
                            updatePortVendor(activeEntry.def, vIdx, {
                              ...vendor,
                              mill: nextMill,
                            }),
                          );
                        }}
                      >
                        {#each catalogGoods as g (g)}
                          <option value={g}>{g}</option>
                        {/each}
                      </select>
                      <span>{ml.ratio_ore}:{ml.ratio_product}</span>
                      <input
                        type="number"
                        title="Daily Cap (t)"
                        value={ml.per_ic_day_t}
                        oninput={(e) => {
                          const nextMill = [...vendor.mill];
                          nextMill[mIdx] = {
                            ...ml,
                            per_ic_day_t: Number((e.currentTarget as HTMLInputElement).value),
                          };
                          commitDef(
                            updatePortVendor(activeEntry.def, vIdx, {
                              ...vendor,
                              mill: nextMill,
                            }),
                          );
                        }}
                      />
                      <button
                        type="button"
                        class="mini-btn danger"
                        aria-label={`Remove mill ${ml.ore}`}
                        onclick={() => {
                          const nextMill = vendor.mill.filter((_, i) => i !== mIdx);
                          commitDef(
                            updatePortVendor(activeEntry.def, vIdx, {
                              ...vendor,
                              mill: nextMill,
                            }),
                          );
                        }}
                      >
                        ×
                      </button>
                    </div>
                  {/each}
                </div>

                <div class="card-action-row">
                  <button
                    type="button"
                    class="mini-btn"
                    onclick={() => commitDef(duplicatePortVendor(activeEntry.def, vIdx))}
                  >
                    Duplicate Vendor
                  </button>
                  <button
                    type="button"
                    class="mini-btn danger"
                    onclick={() => commitDef(removePortVendor(activeEntry.def, vIdx))}
                  >
                    Remove Vendor
                  </button>
                </div>
              </div>
            {/each}
          </div>

          <!-- Structured Mining Site & Claim Blocks A-P Builder -->
          {#if portSite}
            <div class="builder-section">
              <div class="section-head">
                <strong>Mining Site &amp; Claim Blocks A–P ({portSite.name || activeEntry.id})</strong>
              </div>
              <div class="field-grid">
                <label>
                  <span>Site Name</span>
                  <input
                    type="text"
                    value={portSite.name}
                    oninput={(e) =>
                      commitDef(
                        updatePortSiteMeta(activeEntry.def, {
                          name: (e.currentTarget as HTMLInputElement).value,
                        }),
                      )}
                  />
                </label>
                <label>
                  <span>Issuer Org</span>
                  <input
                    type="text"
                    value={portSite.issuer}
                    oninput={(e) =>
                      commitDef(
                        updatePortSiteMeta(activeEntry.def, {
                          issuer: (e.currentTarget as HTMLInputElement).value,
                        }),
                      )}
                  />
                </label>
                <label>
                  <span>Default Tenure</span>
                  <select
                    value={portSite.defaultTenure}
                    onchange={(e) =>
                      commitDef(
                        updatePortSiteMeta(activeEntry.def, {
                          defaultTenure: (e.currentTarget as HTMLSelectElement).value,
                        }),
                      )}
                  >
                    <option value="open">open</option>
                    <option value="commons">commons</option>
                    <option value="held">held</option>
                  </select>
                </label>
              </div>

              <div class="block-grid" aria-label="Mining site claim blocks heatmap">
                {#each portSite.blocks as blk (blk.id)}
                  {@const heat = computeClaimBlockHeat(blk)}
                  <div
                    class="block-cell"
                    style={`background: ${heat.fillColor}; border-color: ${heat.borderColor};`}
                  >
                    <div class="row-top">
                      <strong>Block {blk.id}</strong>
                      <select
                        value={blk.tenure}
                        onchange={(e) =>
                          commitDef(
                            updatePortSiteBlock(activeEntry.def, blk.id, {
                              tenure: (e.currentTarget as HTMLSelectElement).value,
                            }),
                          )}
                      >
                        <option value="open">open</option>
                        <option value="commons">commons</option>
                        <option value="held">held</option>
                      </select>
                    </div>
                    <input
                      type="text"
                      placeholder="Holder org"
                      value={blk.holder}
                      oninput={(e) =>
                        commitDef(
                          updatePortSiteBlock(activeEntry.def, blk.id, {
                            holder: (e.currentTarget as HTMLInputElement).value,
                          }),
                        )}
                    />
                    <div class="worked-bar-row">
                      <div class="worked-track">
                        <div class="worked-fill" style={`width: ${heat.workedPct}%`}></div>
                      </div>
                      <span class="worked-lbl">{heat.workedPct}% worked</span>
                    </div>
                  </div>
                {/each}
              </div>
            </div>
          {/if}

          <details class="raw-drawer">
            <summary>Advanced Port Sub-JSON (rooms, program, vehicles)</summary>
            <label class="sub-editor">
              <span>Port Room Role Bindings (<code>rooms</code>)</span>
              <textarea
                rows="4"
                value={JSON.stringify(activeEntry.def.rooms ?? {}, null, 2)}
                onchange={(e) => patchSubJson("rooms", (e.currentTarget as HTMLTextAreaElement).value)}
              ></textarea>
            </label>
          </details>
        {:else if activeEntry.kind === "route"}
          <div class="field-grid">
            <label>
              <span>Origin Location</span>
              <input
                type="text"
                value={String(activeEntry.def.origin ?? activeEntry.def.from ?? "")}
                oninput={(e) =>
                  patchField(
                    activeEntry.def.from !== undefined ? "from" : "origin",
                    (e.currentTarget as HTMLInputElement).value,
                  )}
              />
            </label>
            <label>
              <span>Destination Location</span>
              <input
                type="text"
                value={String(activeEntry.def.destination ?? activeEntry.def.to ?? "")}
                oninput={(e) =>
                  patchField(
                    activeEntry.def.to !== undefined ? "to" : "destination",
                    (e.currentTarget as HTMLInputElement).value,
                  )}
              />
            </label>
            <label>
              <span>Duration (seconds)</span>
              <input
                type="number"
                value={Number(activeEntry.def.duration_seconds ?? 0)}
                oninput={(e) =>
                  patchField("duration_seconds", Number((e.currentTarget as HTMLInputElement).value))}
              />
            </label>
          </div>
          <label class="sub-editor">
            <span>Legs / Waypoints JSON</span>
            <textarea
              rows="5"
              value={JSON.stringify(activeEntry.def.legs ?? activeEntry.def.waypoints ?? [], null, 2)}
              onchange={(e) =>
                patchSubJson(
                  activeEntry.def.legs !== undefined ? "legs" : "waypoints",
                  (e.currentTarget as HTMLTextAreaElement).value,
                )}
            ></textarea>
          </label>
        {:else if activeEntry.kind === "location"}
          <div class="field-grid">
            <label>
              <span>Role (<code>station | body | extraction</code>)</span>
              <input
                type="text"
                value={String(activeEntry.def.role ?? "")}
                oninput={(e) => patchField("role", (e.currentTarget as HTMLInputElement).value)}
              />
            </label>
            <label>
              <span>Region / Body</span>
              <input
                type="text"
                value={String(activeEntry.def.region ?? activeEntry.def.body ?? "")}
                oninput={(e) =>
                  patchField(
                    activeEntry.def.body !== undefined ? "body" : "region",
                    (e.currentTarget as HTMLInputElement).value,
                  )}
              />
            </label>
          </div>
        {:else if activeEntry.kind === "room" && stationRoom}
          <div class="field-grid">
            <label>
              <span>Room Name</span>
              <input
                type="text"
                value={stationRoom.name}
                oninput={(e) =>
                  commitDef(
                    updateStationRoom(activeEntry.def, {
                      name: (e.currentTarget as HTMLInputElement).value,
                    }),
                  )}
              />
            </label>
            <label>
              <span>Room Kind (<code>indoor | outdoor</code>)</span>
              <select
                value={stationRoom.kind}
                onchange={(e) =>
                  commitDef(
                    updateStationRoom(activeEntry.def, {
                      kind: (e.currentTarget as HTMLSelectElement).value,
                    }),
                  )}
              >
                <option value="indoor">indoor</option>
                <option value="outdoor">outdoor</option>
              </select>
            </label>
            <label>
              <span>Site Ref</span>
              <input
                type="text"
                value={stationRoom.site}
                oninput={(e) =>
                  commitDef(
                    updateStationRoom(activeEntry.def, {
                      site: (e.currentTarget as HTMLInputElement).value,
                    }),
                  )}
              />
            </label>
            <label>
              <span>Markers (comma-separated, e.g. <code>port.dock</code>)</span>
              <input
                type="text"
                value={stationRoom.markers.join(", ")}
                onchange={(e) =>
                  commitDef(
                    updateStationRoom(activeEntry.def, {
                      markers: (e.currentTarget as HTMLInputElement).value
                        .split(",")
                        .map((s) => s.trim())
                        .filter(Boolean),
                    }),
                  )}
              />
            </label>
          </div>
          <label class="sub-editor">
            <span>Short Description (<code>short_desc</code>)</span>
            <input
              type="text"
              value={stationRoom.short_desc}
              oninput={(e) =>
                commitDef(
                  updateStationRoom(activeEntry.def, {
                    short_desc: (e.currentTarget as HTMLInputElement).value,
                  }),
                )}
            />
          </label>
          <label class="sub-editor">
            <span>Room Prose Description (<code>desc</code>)</span>
            <textarea
              rows="4"
              value={stationRoom.desc}
              oninput={(e) =>
                commitDef(
                  updateStationRoom(activeEntry.def, {
                    desc: (e.currentTarget as HTMLTextAreaElement).value,
                  }),
                )}
            ></textarea>
          </label>

          <!-- Observation Details (`atlas:detail:<kw>`) Builder -->
          <div class="builder-section">
            <div class="section-head">
              <strong>
                Observation Details ({stationRoom.details.length}) — <code>atlas:detail:&lt;kw&gt;</code>
              </strong>
              <span class="hint">
                Targetable by <code>look &lt;keyword&gt;</code> and Quest Studio <code>observed</code> objectives
              </span>
            </div>

            {#each stationRoom.details as detail (detail.keyword)}
              <div class="sub-card">
                <div class="sub-card-head">
                  <code>atlas:detail:{detail.keyword}</code>
                  <button
                    type="button"
                    class="danger-btn"
                    onclick={() => commitDef(removeRoomDetail(activeEntry.def, detail.keyword))}
                  >
                    Remove
                  </button>
                </div>
                <div class="field-grid">
                  <label>
                    <span>Detail Keyword</span>
                    <input
                      type="text"
                      value={detail.keyword}
                      onchange={(e) =>
                        commitDef(
                          upsertRoomDetail(
                            activeEntry.def,
                            (e.currentTarget as HTMLInputElement).value,
                            detail.prose,
                            detail.keyword,
                          ),
                        )}
                    />
                  </label>
                </div>
                <label class="sub-editor">
                  <span>Inspection Prose</span>
                  <textarea
                    rows="3"
                    value={detail.prose}
                    oninput={(e) =>
                      commitDef(
                        upsertRoomDetail(
                          activeEntry.def,
                          detail.keyword,
                          (e.currentTarget as HTMLTextAreaElement).value,
                        ),
                      )}
                  ></textarea>
                </label>
              </div>
            {/each}

            <div class="sub-card">
              <div class="sub-card-head">
                <strong>Add New Observation Detail Keyword</strong>
              </div>
              <div class="field-grid">
                <label>
                  <span>Keyword (e.g. <code>maintenance hatch</code>)</span>
                  <input
                    type="text"
                    bind:value={newDetailKeyword}
                    placeholder="keyword"
                  />
                </label>
              </div>
              <label class="sub-editor">
                <span>Inspection Prose</span>
                <textarea
                  rows="2"
                  bind:value={newDetailProse}
                  placeholder="What the player sees when inspecting this detail..."
                ></textarea>
              </label>
              <button
                type="button"
                class="mini-btn"
                disabled={!newDetailKeyword.trim() || !newDetailProse.trim()}
                onclick={() => {
                  commitDef(
                    upsertRoomDetail(
                      activeEntry.def,
                      newDetailKeyword.trim(),
                      newDetailProse.trim(),
                    ),
                  );
                  newDetailKeyword = "";
                  newDetailProse = "";
                }}
              >
                + Add Detail (`atlas:detail:{newDetailKeyword.trim() || "..."}`)
              </button>
            </div>
          </div>
        {:else if activeEntry.kind === "feature" && stationFeature}
          <div class="field-grid">
            <label>
              <span>Feature Name</span>
              <input
                type="text"
                value={stationFeature.name}
                oninput={(e) =>
                  commitDef(
                    updateStationFeature(activeEntry.def, {
                      name: (e.currentTarget as HTMLInputElement).value,
                    }),
                  )}
              />
            </label>
            <label>
              <span>Feature Kind</span>
              <input
                type="text"
                value={stationFeature.kind}
                oninput={(e) =>
                  commitDef(
                    updateStationFeature(activeEntry.def, {
                      kind: (e.currentTarget as HTMLInputElement).value,
                    }),
                  )}
              />
            </label>
            <label>
              <span>Site Ref</span>
              <input
                type="text"
                value={stationFeature.site}
                oninput={(e) =>
                  commitDef(
                    updateStationFeature(activeEntry.def, {
                      site: (e.currentTarget as HTMLInputElement).value,
                    }),
                  )}
              />
            </label>
          </div>
          <label class="sub-editor">
            <span>Feature Description (optional)</span>
            <textarea
              rows="3"
              value={stationFeature.desc}
              oninput={(e) =>
                commitDef(
                  updateStationFeature(activeEntry.def, {
                    desc: (e.currentTarget as HTMLTextAreaElement).value,
                  }),
                )}
            ></textarea>
          </label>
        {:else}
          <!-- Relays (`network` nodes & pairs, `private_pair` manufacture recipe, or `sol` region) -->
          {#if catalogRelayHardwareEcosystem && catalogRelayHardwareEcosystem.totalEcosystemPacks > 0 && (relayNodes.length > 0 || relayPairs.length > 0 || relayRecipe)}
            <div class="builder-section relay-topo-box" data-testid="catalog-relay-hardware-ecosystem-bar">
              <div class="section-head">
                <strong>
                  Relay &amp; Hardware Ecosystem: Grade {catalogRelayHardwareEcosystem.grade} ({catalogRelayHardwareEcosystem.ecosystemScore}%)
                </strong>
                <span class="hint">
                  {catalogRelayHardwareEcosystem.readyPackCount}/{catalogRelayHardwareEcosystem.totalEcosystemPacks} packs · {catalogRelayHardwareEcosystem.activeRelayNodeCount} nodes / {catalogRelayHardwareEcosystem.activeRelayPairCount} pairs ({catalogRelayHardwareEcosystem.activeTotalBandwidth} u/s) · {catalogRelayHardwareEcosystem.billingGovernmentCount} govs · {catalogRelayHardwareEcosystem.totalMonthlyHardwareDies} dies/mo · {SUITE_SCOPE_NOTE}
                </span>
                <button
                  type="button"
                  class="mini-btn"
                  data-testid="copy-relay-hardware-ecosystem-md-btn"
                  onclick={copyRelayEcosystemMarkdown}
                >
                  Copy Ecosystem Matrix (.md)
                </button>
                {#if relayEcoCopyNote}
                  <span class="hint" data-testid="relay-hardware-ecosystem-copy-note">{relayEcoCopyNote}</span>
                {/if}
              </div>
            </div>
          {/if}
          {#if relayNodes.length > 0 || relayPairs.length > 0}
            {@const relayReport = analyzeRelayNetwork(activeEntry.def, 520, 220)}
            {@const relayFailover = simulateRelayFailover(
              activeEntry.def,
              simulatedFailedRelayNode,
            )}
            <div class="builder-section relay-topo-box">
              <div class="section-head">
                <strong>
                  Entanglement Relay Topology — {relayReport.operatorName}
                </strong>
                <span class="hint">
                  Total Capacity: {relayReport.totalBandwidth} u/s · Covered Rooms: {relayReport.totalCoveredRooms} across {relayReport.distinctStations} stations
                </span>
              </div>
              <svg
                viewBox="0 0 520 220"
                class="relay-topo-svg"
                aria-label="Entanglement relay network topology"
              >
                {#each relayReport.links as lnk (lnk.id)}
                  {@const linkSevered =
                    Boolean(simulatedFailedRelayNode) &&
                    (lnk.nodeA === simulatedFailedRelayNode ||
                      lnk.nodeB === simulatedFailedRelayNode)}
                  <line
                    x1={lnk.x1}
                    y1={lnk.y1}
                    x2={lnk.x2}
                    y2={lnk.y2}
                    stroke={lnk.brokenEndpoint || linkSevered
                      ? "#f85149"
                      : lnk.classPolicy === "priority"
                        ? "#d29922"
                        : "#58a6ff"}
                    stroke-width={Math.max(1.5, Math.min(6, lnk.capacityUnitsPerIcSecond * 0.4))}
                    stroke-dasharray={lnk.brokenEndpoint || linkSevered ? "4 3" : undefined}
                    opacity={linkSevered ? "0.35" : "0.85"}
                  />
                  <text
                    x={(lnk.x1 + lnk.x2) / 2}
                    y={(lnk.y1 + lnk.y2) / 2 - 4}
                    text-anchor="middle"
                    fill="#9ecbff"
                    font-size="9"
                  >
                    {lnk.id} ({lnk.capacityUnitsPerIcSecond} u/s)
                  </text>
                {/each}
                {#each relayReport.nodes as nd (nd.id)}
                  {@const isSimulatedOutage = simulatedFailedRelayNode === nd.id}
                  <circle
                    cx={nd.x}
                    cy={nd.y}
                    r={nd.radius}
                    fill={isSimulatedOutage || nd.isIsolated
                      ? "#4d2328"
                      : nd.isHub
                        ? "#1f4f7a"
                        : "#1c3329"}
                    stroke={isSimulatedOutage || nd.isIsolated
                      ? "#f85149"
                      : nd.isHub
                        ? "#79c0ff"
                        : "#3fb950"}
                    stroke-width={isSimulatedOutage || nd.isHub ? "2.4" : "1.6"}
                    stroke-dasharray={isSimulatedOutage ? "3 2" : undefined}
                  />
                  <text
                    x={nd.x}
                    y={nd.y + 3}
                    text-anchor="middle"
                    fill="#ffffff"
                    font-size="9"
                    font-weight="700"
                  >
                    {nd.id}
                  </text>
                  <text
                    x={nd.x}
                    y={nd.y + nd.radius + 11}
                    text-anchor="middle"
                    fill="#8b949e"
                    font-size="8.5"
                  >
                    {nd.coveredRoomCount} rooms · {nd.totalBandwidth} u/s
                  </text>
                {/each}
              </svg>
              {#if relayReport.warnings.length > 0}
                <div class="relay-warn-list">
                  {#each relayReport.warnings as w, idx (idx)}
                    <div class="relay-warn-row">Note: {w}</div>
                  {/each}
                </div>
              {/if}
            </div>

            <div class="builder-section relay-topo-box" data-testid="relay-failover-sim">
              <div class="section-head">
                <strong>
                  Relay Failover Resilience: {relayFailover.resilienceScore}% ({relayFailover.grade})
                  {#if relayFailover.worstCaseNodeId}
                    · Worst SPOF: {relayFailover.worstCaseNodeId} ({relayFailover.worstPairRetentionPct}% pairs, {relayFailover.worstBandwidthRetentionPct}% bw)
                  {/if}
                </strong>
                {#if relayFailover.resilienceScore < 75 || relayReport.articulationNodes.length > 0}
                  <button
                    type="button"
                    class="mini-btn"
                    onclick={() => {
                      const { def: hardened, addedPairs } = hardenRelayRedundancy(activeEntry.def);
                      if (addedPairs > 0) commitDef(hardened);
                    }}
                  >
                    Harden Redundancy Ring
                  </button>
                {/if}
              </div>
              {#if relayFailover.scenarios.length > 0}
                <div class="corridor-filter-bar" role="group" aria-label="Simulate relay node outage">
                  <button
                    type="button"
                    class="filter-pill"
                    class:active={simulatedFailedRelayNode === null}
                    onclick={() => (simulatedFailedRelayNode = null)}
                  >
                    Worst ({relayFailover.worstCaseNodeId})
                  </button>
                  {#each relayFailover.scenarios as sc (sc.failedNodeId)}
                    <button
                      type="button"
                      class="filter-pill"
                      class:active={simulatedFailedRelayNode === sc.failedNodeId}
                      onclick={() => (simulatedFailedRelayNode = sc.failedNodeId)}
                    >
                      Cut {sc.failedNodeId} ({sc.pairRetentionPct}%)
                    </button>
                  {/each}
                </div>
              {/if}
              {#if relayFailover.selectedScenario}
                {@const sel = relayFailover.selectedScenario}
                <div class="hint" data-testid="relay-failover-detail">
                  Simulated loss of <code>{sel.failedNodeId}</code>:
                  {sel.survivingReachablePairs}/{sel.maxRemainingPairs} pairs reachable ({sel.pairRetentionPct}%) ·
                  {sel.survivingBandwidth}/{relayFailover.baselineBandwidth} u/s retained ({sel.bandwidthRetentionPct}%) ·
                  {sel.isolatedSurvivors} isolated survivor{sel.isolatedSurvivors === 1 ? "" : "s"}
                  {sel.partitionsNetwork ? "· Network partitioned" : "· Mesh intact"}
                </div>
              {/if}
            </div>

            {@const coverageReadiness = analyzeRelayCoverageReadiness(
              activeEntry.def,
              catalog?.stations ?? [],
            )}
            {@const coverageAudit = coverageReadiness.audit}
            <div class="builder-section relay-topo-box" data-testid="relay-coverage-audit">
              <div class="section-head">
                <strong>
                  Station Relay Coverage Parity: {coverageAudit.coverageScore}% · {coverageAudit.totalCoverageRefs} room refs ({coverageAudit.auditedStationCount} audited station{coverageAudit.auditedStationCount === 1 ? "" : "s"}, {coverageAudit.uncoveredRoomCount} dead-zone{coverageAudit.uncoveredRoomCount === 1 ? "" : "s"}, {coverageAudit.orphanRefCount} orphan)
                </strong>
                <div class="btn-row">
                  {#if coverageReadiness.needsHealing}
                    <button
                      type="button"
                      class="mini-btn"
                      data-testid="relay-heal-coverage-btn"
                      onclick={() => {
                        const res = healRelayNetworkCoverage(
                          activeEntry.def,
                          catalog?.stations ?? [],
                        );
                        if (res.healed) commitDef(res.def as Record<string, unknown>);
                      }}
                    >
                      Heal Relay Coverage
                    </button>
                  {/if}
                  {#if coverageAudit.findings.length > 0}
                    <button
                      type="button"
                      class="mini-btn"
                      onclick={() => {
                        const { def: synced, fixedCount } = syncRelayStationCoverage(
                          activeEntry.def,
                          catalog?.stations ?? [],
                        );
                        if (fixedCount > 0) commitDef(synced as Record<string, unknown>);
                      }}
                    >
                      Sync Station Relay Coverage
                    </button>
                  {/if}
                </div>
              </div>
              <div class="hint" data-testid="relay-coverage-readiness-bar">
                Readiness {coverageReadiness.readinessGrade} ({coverageReadiness.readinessScore}%) ·
                Catalog Stations {coverageReadiness.coveredStationCount}/{coverageReadiness.totalCatalogStations} ({coverageReadiness.stationCoveragePct}%) ·
                Rooms {coverageReadiness.coveredAuditedRooms}/{coverageReadiness.totalAuditedRooms} ({coverageReadiness.roomCoveragePct}%)
                {#if coverageReadiness.orphanPlaceNodeIds.length > 0}
                  · Orphan Hosts: {coverageReadiness.orphanPlaceNodeIds.join(", ")}
                {/if}
                {#if coverageReadiness.multiNodeStationPackIds.length > 0}
                  · Split Stations: {coverageReadiness.multiNodeStationPackIds.join(", ")}
                {/if}
                {#if coverageReadiness.darkStationPackIds.length > 0}
                  · Dark Stations: {coverageReadiness.darkStationPackIds.join(", ")}
                {/if}
              </div>
              {#if coverageAudit.stations.length > 0}
                <div class="relay-warn-list">
                  {#each coverageAudit.stations as st (st.stationPackId)}
                    <div class="hint">
                      {st.stationPackId} ({st.nodeId}): {st.coveredCount}/{st.totalRooms} rooms ({st.coveragePct}%)
                    </div>
                  {/each}
                </div>
              {/if}
              {#if coverageAudit.findings.length > 0}
                <div class="relay-warn-list">
                  {#each coverageAudit.findings.slice(0, 10) as cf, cIdx (`${cf.code}-${cf.nodeId}-${cf.roomId}-${cIdx}`)}
                    <div class="relay-warn-row">[{cf.code}] {cf.message}</div>
                  {/each}
                </div>
              {/if}
            </div>

            <div class="builder-section">
              <div class="section-head">
                <strong>Relay Nodes ({relayNodes.length})</strong>
              </div>
              {#each relayNodes as node (node.id)}
                <div class="sub-card">
                  <div class="field-grid">
                    <label>
                      <span>Node ID (<code>{node.id}</code>) Label</span>
                      <input
                        type="text"
                        value={node.label}
                        oninput={(e) =>
                          commitDef(
                            updateRelayNode(activeEntry.def, node.id, {
                              label: (e.currentTarget as HTMLInputElement).value,
                            }),
                          )}
                      />
                    </label>
                    <label>
                      <span>Place Pack</span>
                      <input
                        type="text"
                        value={node.placePack}
                        oninput={(e) =>
                          commitDef(
                            updateRelayNode(activeEntry.def, node.id, {
                              placePack: (e.currentTarget as HTMLInputElement).value,
                            }),
                          )}
                      />
                    </label>
                    <label>
                      <span>Place Room Entry</span>
                      <input
                        type="text"
                        value={node.placeEntry}
                        oninput={(e) =>
                          commitDef(
                            updateRelayNode(activeEntry.def, node.id, {
                              placeEntry: (e.currentTarget as HTMLInputElement).value,
                            }),
                          )}
                      />
                    </label>
                  </div>
                </div>
              {/each}
            </div>

            <div class="builder-section">
              <div class="section-head">
                <strong>Entangled Relay Pairs ({relayPairs.length})</strong>
              </div>
              {#each relayPairs as pair (pair.id)}
                <div class="sub-card">
                  <div class="field-grid">
                    <label>
                      <span>Pair <code>{pair.id}</code> Capacity (u/IC s)</span>
                      <input
                        type="number"
                        value={pair.capacityUnitsPerIcSecond}
                        oninput={(e) =>
                          commitDef(
                            updateRelayPair(activeEntry.def, pair.id, {
                              capacityUnitsPerIcSecond: Number(
                                (e.currentTarget as HTMLInputElement).value,
                              ),
                            }),
                          )}
                      />
                    </label>
                    <label>
                      <span>Endpoint Node A</span>
                      <input
                        type="text"
                        value={pair.nodeA}
                        oninput={(e) =>
                          commitDef(
                            updateRelayPair(activeEntry.def, pair.id, {
                              nodeA: (e.currentTarget as HTMLInputElement).value,
                            }),
                          )}
                      />
                    </label>
                    <label>
                      <span>Endpoint Node B</span>
                      <input
                        type="text"
                        value={pair.nodeB}
                        oninput={(e) =>
                          commitDef(
                            updateRelayPair(activeEntry.def, pair.id, {
                              nodeB: (e.currentTarget as HTMLInputElement).value,
                            }),
                          )}
                      />
                    </label>
                  </div>
                </div>
              {/each}
            </div>
          {:else if relayRecipe}
            <div class="builder-section">
              <div class="section-head">
                <strong>Manufacture Recipe (<code>{activeEntry.id}</code>)</strong>
              </div>
              <div class="field-grid">
                <label>
                  <span>Recipe Label</span>
                  <input
                    type="text"
                    value={relayRecipe.label}
                    oninput={(e) =>
                      commitDef(
                        updateRelayRecipe(activeEntry.def, {
                          label: (e.currentTarget as HTMLInputElement).value,
                        }),
                      )}
                  />
                </label>
                <label>
                  <span>Work Units</span>
                  <input
                    type="number"
                    value={relayRecipe.workUnits}
                    oninput={(e) =>
                      commitDef(
                        updateRelayRecipe(activeEntry.def, {
                          workUnits: Number((e.currentTarget as HTMLInputElement).value),
                        }),
                      )}
                  />
                </label>
              </div>
            </div>
          {:else if activeEntry.def.background && typeof activeEntry.def.background === "object"}
            <RegionBiomePanel
              def={activeEntry.def}
              doc={documentJson}
              {stagedFiles}
              onChangeDef={(nextDef) => commitDef(nextDef)}
            />
          {:else}
            <label class="sub-editor">
              <span>Entry Definition (<code>{activeEntry.id}</code>)</span>
              <textarea
                rows="8"
                value={JSON.stringify(activeEntry.def, null, 2)}
                onchange={(e) => {
                  if (!documentJson) return;
                  try {
                    const parsed = JSON.parse((e.currentTarget as HTMLTextAreaElement).value);
                    onChange(updateCorridorEntryDef(documentJson, activeEntry.id, parsed));
                  } catch {
                    // Wait for valid JSON
                  }
                }}
              ></textarea>
            </label>
          {/if}
        {/if}
      </div>
    {/if}
  </div>
</div>

<style>
  .corridor-studio {
    display: flex;
    flex-direction: column;
    border-bottom: 1px solid var(--border, #2a2f3a);
    max-height: 70%;
    min-height: 320px;
  }

  .corridor-filter-bar {
    display: flex;
    gap: 0.35rem;
    padding: 0.45rem 0.65rem;
    border-bottom: 1px solid var(--border, #2a2f3a);
    flex-wrap: wrap;
  }

  .filter-pill {
    font-size: 11px;
    padding: 0.16rem 0.55rem;
    border-radius: 999px;
    background: rgba(255, 255, 255, 0.04);
    border: 1px solid var(--border, #2a2f3a);
    color: var(--muted, #8892b0);
    cursor: pointer;
  }

  .filter-pill.active {
    color: var(--accent, #88c0d0);
    border-color: var(--accent, #88c0d0);
    background: rgba(136, 192, 208, 0.12);
  }

  .corridor-columns {
    display: grid;
    grid-template-columns: 270px 1fr;
    flex: 1;
    min-height: 0;
  }

  .entry-list {
    border-right: 1px solid var(--border, #2a2f3a);
    overflow-y: auto;
    padding: 0.45rem;
    display: flex;
    flex-direction: column;
    gap: 0.35rem;
  }

  .entry-card {
    text-align: left;
    padding: 0.45rem 0.55rem;
    border-radius: 4px;
    background: rgba(255, 255, 255, 0.02);
    border: 1px solid var(--border, #2a2f3a);
    color: inherit;
    cursor: pointer;
    display: flex;
    flex-direction: column;
    gap: 0.2rem;
  }

  .entry-card.active {
    border-color: var(--accent, #88c0d0);
    background: rgba(136, 192, 208, 0.1);
  }

  .row-top {
    display: flex;
    justify-content: space-between;
    align-items: center;
    gap: 0.35rem;
  }

  .row-sub {
    font-size: 11px;
    color: var(--muted, #8892b0);
  }

  .kind-chip,
  .tag-chip {
    font-size: 10px;
    padding: 0.08rem 0.35rem;
    border-radius: 3px;
    background: rgba(136, 192, 208, 0.14);
    color: var(--accent, #88c0d0);
  }

  .entry-inspector {
    padding: 0.65rem;
    overflow-y: auto;
    display: flex;
    flex-direction: column;
    gap: 0.65rem;
  }

  .inspector-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.5rem;
  }

  .inspector-head h4 {
    margin: 0;
  }

  .ro-badge {
    font-size: 11px;
    padding: 0.12rem 0.45rem;
    border-radius: 3px;
    background: rgba(235, 203, 139, 0.16);
    color: #ebcb8b;
  }

  .field-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(150px, 1fr));
    gap: 0.45rem;
  }

  .field-grid label,
  .sub-editor {
    display: flex;
    flex-direction: column;
    gap: 0.2rem;
    font-size: 11px;
  }

  .builder-section {
    display: flex;
    flex-direction: column;
    gap: 0.45rem;
    padding: 0.5rem;
    border: 1px solid var(--border, #2a2f3a);
    border-radius: 4px;
    background: rgba(255, 255, 255, 0.015);
  }

  .section-head {
    display: flex;
    justify-content: space-between;
    align-items: center;
    gap: 0.4rem;
  }

  .sub-card {
    padding: 0.45rem;
    border: 1px solid var(--border, #2a2f3a);
    border-radius: 4px;
    background: rgba(0, 0, 0, 0.2);
    display: flex;
    flex-direction: column;
    gap: 0.4rem;
  }

  .table-block {
    display: flex;
    flex-direction: column;
    gap: 0.25rem;
  }

  .inline-row {
    display: flex;
    align-items: center;
    gap: 0.35rem;
  }

  .block-grid {
    display: grid;
    grid-template-columns: repeat(4, 1fr);
    gap: 0.35rem;
  }

  .block-cell {
    padding: 0.35rem;
    border: 1px solid var(--border, #2a2f3a);
    border-radius: 3px;
    display: flex;
    flex-direction: column;
    gap: 0.25rem;
  }

  input,
  select,
  textarea {
    background: var(--bg, #0f1218);
    color: inherit;
    border: 1px solid var(--border, #2a2f3a);
    border-radius: 3px;
    padding: 0.25rem 0.4rem;
    font-family: monospace;
    font-size: 11px;
  }

  .mini-btn {
    font-size: 11px;
    padding: 0.14rem 0.45rem;
    border-radius: 3px;
    background: rgba(136, 192, 208, 0.12);
    border: 1px solid var(--accent, #88c0d0);
    color: var(--accent, #88c0d0);
    cursor: pointer;
    align-self: flex-start;
  }

  .mini-btn.danger {
    background: rgba(191, 97, 106, 0.14);
    border-color: #bf616a;
    color: #bf616a;
  }

  .card-action-row {
    display: flex;
    align-items: center;
    gap: 6px;
    flex-wrap: wrap;
  }

  .corridor-search {
    width: 100%;
    box-sizing: border-box;
    margin-bottom: 4px;
  }

  .raw-drawer {
    font-size: 11px;
    color: var(--muted, #8892b0);
  }

  .vis-divider {
    width: 1px;
    height: 18px;
    background: var(--border, #2a2f3a);
    margin: 0 2px;
  }

  .visual-deck {
    background: #11161f;
    border: 1px solid var(--border, #2a2f3a);
    border-radius: 6px;
    padding: 8px;
    display: flex;
    flex-direction: column;
    gap: 6px;
  }

  .vis-hint {
    font-size: 10px;
    color: #8b949e;
  }

  .map-scroll {
    overflow: auto;
    background: #080c12;
    border: 1px solid #21262d;
    border-radius: 4px;
  }

  .corridor-map-svg {
    width: 100%;
    max-height: 260px;
    display: block;
  }

  .map-clickable {
    cursor: pointer;
  }

  .arb-table-wrap {
    max-height: 220px;
    overflow: auto;
  }

  .arb-table {
    width: 100%;
    border-collapse: collapse;
    font-size: 11px;
  }

  .arb-table th,
  .arb-table td {
    text-align: left;
    padding: 4px 6px;
    border-bottom: 1px solid #21262d;
  }

  .arb-table th {
    color: #8b949e;
    font-weight: 600;
  }

  .arb-table tr.loop-warn {
    background: rgba(248, 81, 73, 0.14);
  }

  .loop-pill {
    margin-left: 6px;
    font-size: 9.5px;
    padding: 1px 5px;
    border-radius: 999px;
    background: #6e2b2b;
    color: #ff7b72;
  }

  .link-btn {
    background: transparent;
    border: none;
    color: #79c0ff;
    padding: 0;
    font-size: 11px;
    cursor: pointer;
    text-decoration: underline;
  }

  .pos {
    color: #56d364;
    font-variant-numeric: tabular-nums;
  }

  .neg {
    color: #ff7b72;
    font-variant-numeric: tabular-nums;
  }

  .worked-bar-row {
    display: flex;
    align-items: center;
    gap: 5px;
  }

  .worked-track {
    flex: 1;
    height: 5px;
    background: rgba(0, 0, 0, 0.45);
    border-radius: 999px;
    overflow: hidden;
  }

  .worked-fill {
    height: 100%;
    background: #d29922;
  }

  .worked-lbl {
    font-size: 9.5px;
    color: #c9d1d9;
  }

  .relay-topo-svg {
    width: 100%;
    max-height: 230px;
    background: #090c11;
    border: 1px solid #21262d;
    border-radius: 5px;
    display: block;
  }

  .relay-warn-list {
    display: flex;
    flex-direction: column;
    gap: 2px;
    margin-top: 4px;
  }

  .relay-warn-row {
    font-size: 11px;
    color: #d29922;
  }

  .arb-stability-card {
    background: rgba(63, 185, 80, 0.08);
    border: 1px solid rgba(63, 185, 80, 0.35);
    border-radius: 6px;
    padding: 8px 10px;
    margin-bottom: 8px;
    display: flex;
    flex-direction: column;
    gap: 6px;
  }

  .arb-stability-card.is-blocked {
    background: rgba(248, 81, 73, 0.08);
    border-color: rgba(248, 81, 73, 0.4);
  }

  .arb-stability-head {
    display: flex;
    align-items: center;
    gap: 8px;
    flex-wrap: wrap;
  }

  .arb-grade-pill {
    font-size: 11px;
    font-weight: 700;
    padding: 2px 7px;
    border-radius: 999px;
    background: rgba(56, 139, 253, 0.18);
    color: #79c0ff;
  }

  .arb-stability-card.is-blocked .arb-grade-pill {
    background: rgba(248, 81, 73, 0.22);
    color: #ffa198;
  }

  .arb-stability-summary {
    font-size: 11.5px;
    color: #c9d1d9;
    flex: 1;
  }

  .arb-stability-findings {
    margin: 0;
    padding-left: 18px;
    display: flex;
    flex-direction: column;
    gap: 2px;
    font-size: 11px;
    color: #d29922;
  }

  .arb-stability-findings li.is-err {
    color: #ff7b72;
  }
</style>
