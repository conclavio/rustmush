<script lang="ts">
  // The sky chart screen (doc 19 cut A.3b; doc 19 §5): the `sky.chart` panel
  // drawn as a picture — the Sun at the centre, every body's orbit as a ring
  // at the server's own logarithmic radial scale, the bodies as discs with
  // their letters, the listed routes as lines from the port the chart is read
  // from, that port ringed, and (doc 21 cut G.5c) rings of 3, 6, 12 and 24
  // light-minutes about it, as the terminal's picture draws them — with the sky table, the passages and the window
  // beside it, and the server's flat character map under a toggle, so the
  // picture a web player sees and the map a TUI or line player sees are two
  // renders of ONE frame.
  //
  // Every string printed here comes out of `$lib/chart`'s pure helpers, which
  // vitest pins; nothing here decides a figure.
  import type { GameApp } from "$lib/game.svelte";
  import { secondPress } from "$lib/tacsim/secondPress.svelte";
  import { SENT, sentWords } from "$lib/tacsim/sentWords.svelte";
  import {
    bodyLines,
    bodyPoints,
    chartHeading,
    formatSignalDelaySummary,
    LAG_RING_MINUTES,
    lagRing,
    orbitRadius,
    routeLines,
    routePolyline,
    scaleCaption,
    summarizeRouteWindowSavings,
    windowLines,
    type ChartPoint,
    type ChartRoute,
  } from "$lib/chart";
  import { expandRows } from "$lib/stores/map.svelte";
  import { LICENSE_FEE, LICENSE_TERM } from "$lib/tacsim/reference";
  import { isSpaceDockingActive, isSpaceHullDisabled } from "$lib/tacsim/space-fire";
  import {
    GUIDED_TOUR_KEYS,
    evaluateSailingPreflightReadiness,
    preflightTag,
    formatQuestHoldReadinessSummary,
    inferStationPortFromRoomEntry,
    resolveNextGuidedOfferDestination,
    resolveOriginPortRestockNeed,
  } from "$lib/stores/quests.svelte";
  import { parseAccountStandingLines } from "$lib/tacsim/economyLines";
  import {
    computeDockedTurnaroundPlan,
    estimateDestinationCargoNetPnl,
    evaluateOrbitalMiningClusters,
    filterOrbitalMiningClusters,
    type OrbitalClusterZoneFilter,
    findBestOutboundArbitrageForPort,
    formatRealTransitDuration,
    formatCargoNetPnl,
    formatMinorCredits,
    PORT_TRADE_FEED,
  } from "$lib/tacsim/trade";

  let { app }: { app: GameApp } = $props();

  const PORT_LABELS: Record<string, string> = {
    ceres: "Ceres Freeport",
    stickney: "Stickney Yards",
    luna: "Aitken Highport",
    deimos: "Voltaire Anchorage",
    titan: "Ligeia Terminal",
  };

  const frame = $derived(app.chart.frame);
  const chart = $derived(frame?.chart ?? null);
  const questMining = $derived(app.quests?.surfaceMiningStatus ?? null);
  const questStepNo = $derived.by((): number | null => {
    const key = app.quests?.trackedQuest?.key;
    if (!key) return null;
    const idx = GUIDED_TOUR_KEYS.indexOf(key);
    return idx >= 0 ? idx + 1 : null;
  });
  const questDest = $derived.by(() => {
    if (app.quests?.activeDestinationPort) return app.quests.activeDestinationPort;
    if (questMining?.mineDone) {
      const inferred = inferStationPortFromRoomEntry(app.quests?.trackedQuest?.nextRoomEntry) ?? "ceres";
      return {
        questTitle: questMining.questTitle,
        portId: inferred,
        portLabel: PORT_LABELS[inferred] ?? "Ceres Freeport",
      };
    }
    return resolveNextGuidedOfferDestination(
      app.quests?.nextGuidedOffer ?? null,
      chart?.vantage.port || chart?.vantage.body || null,
    );
  });
  const liveStowage = $derived(
    app.tacsim?.ambient?.ownStowage ??
      app.tacsim?.ambient?.stowage ??
      (app.tacsim?.trade?.hullId ? app.tacsim.trade.stowage : null),
  );
  let clusterZoneFilter = $state<OrbitalClusterZoneFilter>("all");
  const orbitalMiningClusters = $derived(
    evaluateOrbitalMiningClusters(app.tacsim?.trade, liveStowage, {
      currentBodyId: chart?.vantage.body || chart?.vantage.port || null,
      routes: chart?.routes ?? null,
    }),
  );
  const coreClusterCount = $derived(orbitalMiningClusters.filter((c) => c.zone === "Core").length);
  const frontierClusterCount = $derived(orbitalMiningClusters.filter((c) => c.zone === "Frontier").length);
  const visibleOrbitalClusters = $derived(
    filterOrbitalMiningClusters(orbitalMiningClusters, clusterZoneFilter),
  );
  const bestOrbitalBelt = $derived(visibleOrbitalClusters[0] ?? null);
  const clusterLicenseReadiness = $derived.by(() => {
    const standing = parseAccountStandingLines(app.tacsim?.accountStandingLines ?? []);
    const lic = standing.license;
    if (!lic) {
      return {
        tone: "info" as const,
        badge: "Unchecked",
        text: "Prospecting license standing not checked yet (+license).",
        buttonLabel: "Check License",
        command: "+license",
        disabled: false,
        showButton: true,
      };
    }
    if (lic.state === "active") {
      const daysText = lic.daysLeft !== null && lic.daysLeft > 0 ? ` (${lic.daysLeft}d left)` : "";
      return {
        tone: "ok" as const,
        badge: `Active${daysText}`,
        text: lic.detailText || "Freeport Registry prospecting license active.",
        buttonLabel: null,
        command: null,
        disabled: false,
        showButton: false,
      };
    }
    if (lic.state === "grace") {
      return {
        tone: "warn" as const,
        badge: "Grace",
        text: lic.detailText || "Prospecting license in grace period — renew before lapse.",
        buttonLabel: `Renew License (${LICENSE_FEE})`,
        command: "+license/buy go",
        disabled: false,
        showButton: true,
      };
    }
    if (lic.state === "preview") {
      return {
        tone: "warn" as const,
        badge: lic.badgeLabel || "Quote",
        text: lic.detailText || "License quote ready — confirm purchase to activate.",
        buttonLabel: `Buy License (${LICENSE_FEE})`,
        command: "+license/buy go",
        disabled: false,
        showButton: true,
      };
    }
    if (lic.state === "suspended") {
      return {
        tone: "bad" as const,
        badge: "Suspended",
        text: lic.detailText || "Prospecting license suspended by Registry.",
        buttonLabel: "License Suspended",
        command: null,
        disabled: true,
        showButton: true,
      };
    }
    return {
      tone: "bad" as const,
      badge: lic.badgeLabel || "Required",
      text: `Extraction & claims require a ${LICENSE_FEE} / ${LICENSE_TERM} Freeport Registry license.`,
      buttonLabel: `Buy License (${LICENSE_FEE})`,
      command: "+license/buy go",
      disabled: false,
      showButton: true,
    };
  });
  const isShipDockedAtBerth = $derived(
    Boolean(app.tacsim?.ambient?.docked) && !Boolean(app.tacsim?.trade?.voyage),
  );
  const trackedHold = $derived(
    app.quests?.trackedQuest ? formatQuestHoldReadinessSummary(app.quests.trackedQuest, liveStowage) : null,
  );
  const needsRigRecovery = $derived(trackedHold?.tag === "[RECOVER RIG FIRST]");
  const oreHoldReady = $derived(trackedHold?.tag === "[ORE HOLD READY]");
  const chartHullWrecked = $derived(isSpaceHullDisabled(app.tacsim?.spaceFire));
  const chartDockingActive = $derived(
    isSpaceDockingActive(app.picture?.spaceMode, app.picture?.spaceDockingData),
  );
  const chartUnderWay = $derived(Boolean(app.tacsim?.trade?.voyage));
  const chartPlanBlocked = $derived(chartHullWrecked || chartDockingActive);
  const chartAshoreBlocked = $derived(chartPlanBlocked || chartUnderWay);
  const chartDepartBlock = $derived.by((): { label: string; reason: string } | null => {
    if (chartHullWrecked) {
      return { label: "Hull Wrecked", reason: "Hull wrecked — drive offline" };
    }
    if (chartDockingActive) {
      return { label: "Docking Active", reason: "Complete or abort 6-DOF docking first" };
    }
    if (chartUnderWay) {
      return { label: "Under Way", reason: "Ship is already under way" };
    }
    if (needsRigRecovery) {
      return { label: "Recover Rig First", reason: "Recover surface rig (+tv/1 recover go) before undocking" };
    }
    return null;
  });
  const arrivedAtDest = $derived.by(() => {
    if (!questDest) return false;
    if (app.tacsim?.ambient?.settledPad || needsRigRecovery) return false;
    if (app.tacsim?.isAboardShip && chartAshoreBlocked) return false;
    const tracked = app.quests?.trackedQuest;
    if (questMining && !(tracked?.canFinishNow || tracked?.readyToFinish)) {
      return false;
    }
    const rawPort = (chart?.vantage.port || "").trim().toLowerCase();
    if (!rawPort) return false;
    const pid = questDest.portId.toLowerCase();
    const plbl = questDest.portLabel.toLowerCase();
    return rawPort === pid || rawPort === plbl || rawPort.includes(pid) || rawPort.includes(plbl);
  });
  const chartPreflight = $derived.by(() => {
    if (arrivedAtDest || needsRigRecovery) return null;
    if (questDest) {
      return evaluateSailingPreflightReadiness(
        questDest,
        app.quests?.activeTradeNeed ?? null,
        liveStowage,
      );
    }
    if (questMining && !questMining.mineDone && !app.tacsim?.ambient?.settledPad && liveStowage) {
      return evaluateSailingPreflightReadiness(
        {
          questTitle: questMining.questTitle,
          portId: "commons",
          portLabel: "Freeport Commons",
        },
        null,
        liveStowage,
      );
    }
    return null;
  });
  const chartCurrentPort = $derived(
    chart?.vantage.port ||
      chart?.vantage.body ||
      app.tacsim?.ambient?.port ||
      app.tacsim?.trade?.hullPort ||
      null,
  );
  const chartOriginRestock = $derived(
    chartPreflight &&
      !chartPreflight.stocked &&
      !(app.tacsim?.isAboardShip && chartAshoreBlocked) &&
      app.quests
      ? resolveOriginPortRestockNeed(
          app.quests.active,
          app.quests.trackedKey,
          liveStowage,
          chartCurrentPort,
          app.quests.nextGuidedOffer,
        )
      : null,
  );

  /** The picture's size in its own units; it scales to the pane. */
  const SIZE = 640;
  let flat = $state(false);
  /** The port that the player picked. The pick ends with the trip. */
  let picked = $state<string | null>(null);
  $effect(() => {
    void chartUnderWay;
    picked = null;
  });

  const points = $derived<ChartPoint[]>(chart ? bodyPoints(chart, SIZE) : []);
  const pointOf = $derived(new Map(points.map((p) => [p.id, p])));
  const heading = $derived(chart ? chartHeading(chart) : "");
  const bodies = $derived(chart ? bodyLines(chart) : []);
  const routes = $derived(chart ? routeLines(chart) : []);
  const windows = $derived(chart ? windowLines(chart) : []);
  /** The flat map's rows, north up (row 0 of the grid is the south edge). */
  const flatRows = $derived(frame ? expandRows({ ...frame.grid, units: [] }).map((r) => r.join("")).reverse() : []);

  const RING = "#3a3f4a";
  const ROUTE = "#c2a86b";
  const QUEST_GOLD = "#ffd84d";
  const HERE = "#f2c94c";
  const BODY = "#9fc4d8";
  const MOON = "#6b7a88";
  const LAG = "#46788f";
  /** Doc 21 cut G.5c: the light-lag rings about the viewer's body. */
  const rings = $derived(
    chart ? LAG_RING_MINUTES.map((minutes) => ({ minutes, points: lagRing(chart, minutes, SIZE) })) : [],
  );

  function isQuestRoute(r: ChartRoute | undefined): boolean {
    if (!r || !questDest) return false;
    const pid = questDest.portId.toLowerCase();
    return r.to.toLowerCase() === pid || r.venue.toLowerCase() === pid;
  }

  const orderedRouteItems = $derived.by(() => {
    if (!chart) return [];
    const haveFuelT = liveStowage ? Math.floor(Math.max(0, liveStowage.propellantKg ?? 0) / 1000) : null;
    const haveStoresD = liveStowage ? Math.max(0, Math.floor(liveStowage.provisionsCrewDays ?? 0)) : null;
    const canScanOutbound =
      !chartHullWrecked &&
      !chartDockingActive &&
      !chartUnderWay &&
      !app.tacsim?.ambient?.settledPad &&
      (app.tacsim?.trade?.asks?.length ?? 0) > 0;
    const rawItems = routes.map((line, i) => {
      const r = chart.routes[i];
      const passage = r?.loaded ?? r?.empty ?? null;
      const realEta = passage && passage.total_s > 0 ? formatRealTransitDuration(passage.total_s) : "";
      let supply: { ready: boolean; text: string } | null = null;
      if (passage && haveFuelT !== null && haveStoresD !== null && (passage.burn_t > 0 || passage.crew_days > 0)) {
        const needFuelT = Math.ceil(passage.burn_t);
        const needStoresD = Math.ceil(passage.crew_days);
        const lowFuel = needFuelT > 0 && haveFuelT < needFuelT;
        const lowStores = needStoresD > 0 && haveStoresD < needStoresD;
        if (!lowFuel && !lowStores) {
          // The chart plans an empty hull, so its figures clear nothing (B-027).
          supply = { ready: true, text: `${preflightTag(true)} empty hull ${needFuelT}t` };
        } else {
          const parts: string[] = [];
          if (lowFuel) parts.push(`Fuel ${haveFuelT}/${needFuelT}t (+${needFuelT - haveFuelT}t)`);
          if (lowStores) parts.push(`Stores ${haveStoresD}/${needStoresD}d (+${needStoresD - haveStoresD}d)`);
          supply = { ready: false, text: parts.join(" · ") };
        }
      }
      const cargoNetPnl =
        r && liveStowage
          ? estimateDestinationCargoNetPnl(
              r.venue || r.to,
              liveStowage,
              app.tacsim?.trade?.marketBulletins ?? null,
            )
          : null;
      const cargoPayout = cargoNetPnl?.payout ?? null;
      const outboundArb =
        r && canScanOutbound
          ? findBestOutboundArbitrageForPort({
              destPort: r.venue || r.to,
              asks: app.tacsim.trade.asks,
              marketBulletins: app.tacsim.trade.marketBulletins ?? null,
              goodsById: app.tacsim.goodsById ?? new Map(),
              stowage: liveStowage,
              creditsMinor: app.tacsim.trade.creditsMinor,
              hasActiveHull: Boolean(app.tacsim.trade.hullId || liveStowage),
            })
          : null;
      const destBody = r
        ? chart.bodies.find((b) => b.id.toLowerCase() === r.body.toLowerCase())
        : undefined;
      const commsSummary =
        destBody && !destBody.here && destBody.lag_s !== null
          ? formatSignalDelaySummary(destBody.lag_s)
          : "";
      const destWin = r
        ? chart.window.find((w) => w.to.toLowerCase() === r.to.toLowerCase())
        : undefined;
      const windowSavings = destWin ? summarizeRouteWindowSavings(destWin) : "";
      return {
        line,
        route: r,
        isQuest: isQuestRoute(r),
        isBestSell: false,
        realEta,
        supply,
        cargoPayout,
        cargoNetPnl,
        outboundArb,
        commsSummary,
        windowSavings,
      };
    });
    let bestGross = 0;
    let bestIdx = -1;
    for (let i = 0; i < rawItems.length; i++) {
      const gross = rawItems[i]!.cargoPayout?.estGrossMinor ?? 0;
      if (gross > bestGross) {
        bestGross = gross;
        bestIdx = i;
      }
    }
    if (bestIdx >= 0) {
      rawItems[bestIdx]!.isBestSell = true;
    }
    if (!questDest) return rawItems;
    return [
      ...rawItems.filter((item) => item.isQuest),
      ...rawItems.filter((item) => !item.isQuest),
    ];
  });

  const questBodyIds = $derived.by(() => {
    const out = new Set<string>();
    if (!chart) return out;
    if (questDest) {
      const pid = questDest.portId.toLowerCase();
      out.add(pid);
      for (const r of chart.routes) {
        if (r.to.toLowerCase() === pid || r.venue.toLowerCase() === pid) {
          out.add(r.body.toLowerCase());
        }
      }
    } else if (questMining && !questMining.mineDone) {
      const miningBody =
        inferStationPortFromRoomEntry(app.quests?.trackedQuest?.nextRoomEntry) ?? "ceres";
      out.add(miningBody.toLowerCase());
    } else {
      return out;
    }
    for (const b of chart.bodies) {
      if (out.has(b.id.toLowerCase()) && b.parent) {
        out.add(b.parent.toLowerCase());
      }
    }
    return out;
  });

  function prefillRoutePlan(portId: string | undefined): void {
    if (!portId || chartPlanBlocked) return;
    picked = portId;
    if (app.tacsim) {
      app.tacsim.selectedDestination = portId;
    }
    app.focusComposer?.(`+ship/plan ${portId}`);
  }

  function selectMapBody(bodyId: string): void {
    const low = bodyId.toLowerCase();
    // A body with more than one port means the port of its own name, or else the first. The body that
    // the ship is at means none of them.
    const here = chart?.vantage.body.toLowerCase() === low;
    const matched =
      routeItemFor(low) ??
      orderedRouteItems.find(
        (it) =>
          !here &&
          it.route &&
          (it.route.body.toLowerCase() === low ||
            (chart?.bodies.some(
              (cb) => cb.parent?.toLowerCase() === low && cb.id.toLowerCase() === it.route?.body.toLowerCase(),
            ) ??
              false)),
      );
    if (matched?.route) {
      const portId = matched.route.venue || matched.route.to;
      picked = portId;
      if (app.tacsim) {
        app.tacsim.selectedDestination = portId;
      }
    }
  }

  const twice = secondPress(() => app);
  const LICENSE_BUY = "+license/buy go";
  const LICENSE_NAMES = `spends ${LICENSE_FEE} on a prospecting license`;

  // The offers of the drawer need the board of this port, the bulletin and the ship's hold.
  const hasChart = $derived(chart !== null);
  $effect(() =>
    hasChart ? app.portFeeds?.show(PORT_TRADE_FEED, ["listings", "market_bulletins", "ship"]) : undefined,
  );
  const buying = sentWords(() => app.portFeeds?.view(PORT_TRADE_FEED, "listings") ?? { state: "not_here" }, () => []);
  /** Nothing more is bought while a purchase is on its way, or a run of commands that go out one by one. */
  const buyOut = $derived(buying.out || app.tacsim?.batchOut);
  /** Buys on the second press (Q-53-7), and asks again for the board, which nothing tells of. */
  function buyFromChart(cmd: string, cost: string): void {
    if (buyOut || !twice.press(cmd, `spends ${cost}`)) return;
    dispatchMapCommand(cmd);
    app.tacsim.requestPortTrade?.();
    buying.send(cmd, () => {});
  }

  function dispatchMapCommand(cmd: string): void {
    if (!cmd) return;
    if (typeof app.submit === "function") {
      app.submit(cmd);
      return;
    }
    app.focusComposer?.(cmd);
  }

  /** The route to a port, by its id or its name. */
  function routeItemFor(key: string | null | undefined) {
    const want = (key ?? "").trim().toLowerCase();
    if (!want) return null;
    return (
      orderedRouteItems.find(
        (it) => it.route && (it.route.venue.toLowerCase() === want || it.route.to.toLowerCase() === want),
      ) ?? null
    );
  }
  /** The route that the player picked here. Without one the drawer shows a route, and no ship leaves for it. */
  const pickedRouteItem = $derived(routeItemFor(picked));
  const activeDrawerItem = $derived(
    pickedRouteItem ??
      routeItemFor(app.tacsim?.selectedDestination || questDest?.portId) ??
      orderedRouteItems[0] ??
      null,
  );
  const drawerDepartBlock = $derived(
    chartDepartBlock ??
      (pickedRouteItem ? null : { label: "Pick a Route First", reason: "Pick a route on the chart or in the list" }),
  );

  const activeDrawerPreflight = $derived.by(() => {
    const item = activeDrawerItem;
    const r = item?.route;
    if (!r) return null;
    const passage = r.loaded ?? r.empty ?? null;
    const needFuelT = passage && passage.burn_t > 0 ? Math.ceil(passage.burn_t) : 0;
    const needStoresD = passage && passage.crew_days > 0 ? Math.ceil(passage.crew_days) : 0;
    const haveFuelT = liveStowage ? Math.floor(Math.max(0, liveStowage.propellantKg ?? 0) / 1000) : null;
    const haveStoresD = liveStowage ? Math.max(0, Math.floor(liveStowage.provisionsCrewDays ?? 0)) : null;
    const fuelOk = haveFuelT === null || needFuelT <= 0 || haveFuelT >= needFuelT;
    const storesOk = haveStoresD === null || needStoresD <= 0 || haveStoresD >= needStoresD;
    const turnaround =
      liveStowage &&
      !chartHullWrecked &&
      !chartDockingActive &&
      !chartUnderWay &&
      !app.tacsim?.ambient?.settledPad &&
      (!fuelOk || !storesOk) &&
      (app.tacsim?.trade?.asks?.length ?? 0) > 0
        ? computeDockedTurnaroundPlan({
            asks: app.tacsim.trade.asks,
            goodsById: app.tacsim.goodsById ?? new Map(),
            stowage: liveStowage,
            creditsMinor: app.tacsim.trade.creditsMinor ?? 0,
            targetFuelTonnes: fuelOk ? null : needFuelT,
            targetStoresDays: storesOk ? null : needStoresD,
          })
        : null;
    return {
      portId: r.venue || r.to,
      destName: PORT_LABELS[(r.venue || r.to).toLowerCase()] ?? r.to,
      needFuelT,
      needStoresD,
      haveFuelT,
      haveStoresD,
      fuelOk,
      storesOk,
      turnaround,
      item,
    };
  });

  function prefillQuestPlan(): void {
    prefillRoutePlan(questDest?.portId);
  }

  function openQuestGroundChart(): void {
    if (!questMining) return;
    if (app.quarry) {
      app.quarry.mode = "ground";
      app.quarry.family = questMining.recommendedFamily;
    }
    if (app.switchScreen?.("quarry")) {
      return;
    }
    app.focusComposer?.("+chart/ground");
  }
</script>

<!-- A purchase from the drawer. The board says when the next one may go out. -->
{#snippet buyButton(cmd: string, cost: string, look: string, label: string, act = label)}
  {@const armed = twice.armed(cmd, `spends ${cost}`)}
  <button
    type="button"
    class="drawer-fix-btn {look}"
    class:armed
    disabled={buyOut}
    title={armed ? `Confirm spending ${cost} (${cmd})` : `Click twice to confirm spending ${cost} (${cmd})`}
    onclick={() => buyFromChart(cmd, cost)}
  >
    {buying.words === cmd ? SENT : armed ? `Confirm ${act}` : label}
  </button>
{/snippet}

<div class="chart">
  {#if !chart}
    <p class="muted pad">
      {app.chart.refused ? "The sky chart the server sent did not read." : "Waiting for the sky chart (r asks again)."}
    </p>
  {:else}
    <h2>{heading}</h2>
    {#if questDest || (questMining && !questMining.mineDone)}
      <div
        class="quest-dest-banner"
        class:arrived={!needsRigRecovery && (arrivedAtDest || oreHoldReady)}
        class:recover={needsRigRecovery}
        role="status"
        aria-label="active quest destination"
      >
        <span
          class="qbadge"
          class:arrived={!needsRigRecovery && (arrivedAtDest || oreHoldReady)}
          class:recover={needsRigRecovery}
        >
          {#if needsRigRecovery}[RECOVER RIG FIRST]{:else if arrivedAtDest}[QUEST ARRIVED]{:else if oreHoldReady}[ORE HOLD READY]{:else}[QUEST]{/if}{#if questStepNo !== null}{" "}Step {questStepNo}/7{/if}
        </span>
        {#if needsRigRecovery}
          <strong>Recover Rig First</strong>
          <span class="muted">— stow mined ore (+tv/1 recover go) before returning to {questDest?.portLabel ?? "Ceres Freeport"}</span>
        {:else if questDest && arrivedAtDest}
          <strong>At {questDest.portLabel}</strong>
          <span class="muted">— {questDest.questTitle}</span>
        {:else if questDest}
          <strong>{#if oreHoldReady}Return to{:else}Destination{/if}: {questDest.portLabel}</strong>
          <span class="muted">— {questDest.questTitle}</span>
        {:else if questMining}
          <strong>Surface Mining: {questMining.targetOreSlug}</strong>
          <span class="muted">— {questMining.questTitle}</span>
        {/if}
        {#if chartPreflight}
          <span class="qpreflight" aria-label="chart sailing preflight">
            {preflightTag(chartPreflight.stocked)}
            Fuel {chartPreflight.propellantTonnes}t · Stores {chartPreflight.provisionsDays}d{#if chartPreflight.cargoRequired} · {#if chartPreflight.cargoOk}✓{:else}✗{/if} {chartPreflight.cargoLabel} {chartPreflight.cargoQty}/{chartPreflight.cargoTarget}{/if}
          </span>
        {/if}
        <span class="qactions">
          {#if needsRigRecovery}
            <button
              type="button"
              class="qplan-btn recover"
              onclick={() => app.focusComposer?.("+tv/1 recover go")}
            >
              Recover Rig (+tv/1 recover go)
            </button>
          {:else if questDest && arrivedAtDest}
            {#if app.quests?.trackedQuest?.canFinishNow && app.quests.trackedQuest.finishCmd}
              <button
                type="button"
                class="qarrived-btn"
                onclick={() => app.focusComposer?.(app.quests.trackedQuest!.finishCmd)}
              >
                Turn In Now (?)
              </button>
            {:else if app.tacsim?.isAboardShip && !chartHullWrecked && !chartDockingActive && !chartUnderWay}
              <button
                type="button"
                class="qarrived-btn"
                onclick={() => app.focusComposer?.("+ship/leave")}
              >
                Step Ashore (+ship/leave)
              </button>
            {:else if app.quests?.trackedQuest}
              <button
                type="button"
                class="qarrived-btn"
                onclick={() => app.quests.openQuestDialog(app.quests.trackedQuest!.key)}
              >
                Open Quest Dialog
              </button>
            {/if}
          {:else}
            {#if questMining && !questMining.mineDone}
              <button type="button" class="qground-btn" onclick={openQuestGroundChart}>
                Ground Chart ({questMining.recommendedFamily.toUpperCase()})
              </button>
            {/if}
            {#if chartPreflight && !chartPreflight.stocked}
              {#if !chartPreflight.cargoOk && !chartPreflight.cargoNeedsBuy}
                <button
                  type="button"
                  class="qground-btn"
                  onclick={() => app.focusComposer?.("+tv/1 recover go")}
                >
                  Recover Rig (+tv/1 recover go)
                </button>
                <button
                  type="button"
                  class="qground-btn"
                  onclick={() => app.focusComposer?.("+chart/ground")}
                >
                  Ground Chart (+chart/ground)
                </button>
              {:else if app.tacsim?.ambient?.settledPad}
                <span class="muted" aria-label="surface pad no market note">
                  Surface pad (no market) — restock at {questDest?.portLabel ?? "station"}
                </span>
              {:else if app.tacsim?.isAboardShip && !app.tacsim?.ambient?.settledPad}
                {#if !chartAshoreBlocked}
                  <button
                    type="button"
                    class="qground-btn"
                    onclick={() => app.focusComposer?.("+ship/leave")}
                  >
                    Step Ashore to Restock (+ship/leave)
                  </button>
                {:else if chartDepartBlock}
                  <span class="muted" aria-label="chart aboard restock blocked">
                    {chartDepartBlock.reason}
                  </span>
                {/if}
              {:else if !chartPreflight.cargoOk}
                <button
                  type="button"
                  class="qground-btn"
                  onclick={() => app.focusComposer?.("+market/list")}
                >
                  Buy {chartPreflight.cargoLabel} (+market/list)
                </button>
              {:else if chartOriginRestock}
                <button
                  type="button"
                  class="qground-btn"
                  onclick={() => app.focusComposer?.("+market/list")}
                >
                  Restock {chartOriginRestock.commoditySlug === "provisions" ? "Provisions" : "Propellant"} ({chartOriginRestock.roomName})
                </button>
              {/if}
            {/if}
            {#if questDest}
              <button
                type="button"
                class="qplan-btn"
                disabled={chartPlanBlocked}
                title={chartPlanBlocked ? chartDepartBlock?.reason : `+ship/plan ${questDest.portId}`}
                onclick={prefillQuestPlan}
              >
                Plan +ship/plan {questDest.portId}
              </button>
            {/if}
          {/if}
        </span>
      </div>
    {/if}
    <div class="row">
      <div class="picture">
        {#if flat}
          <pre class="flat" aria-label="the flat sky map">{flatRows.join("\n")}</pre>
        {:else}
          <svg viewBox="0 0 {SIZE} {SIZE}" role="img" aria-label="the sky chart">
            <rect x="0" y="0" width={SIZE} height={SIZE} fill="#0e1116" />
            {#each chart.bodies.filter((b) => b.parent === null) as b (b.id)}
              <circle cx={SIZE / 2} cy={SIZE / 2} r={orbitRadius(b, chart, SIZE)} fill="none" stroke={RING} stroke-width="1" />
            {/each}
            {#each rings as ring (ring.minutes)}
              {#if ring.points.length > 1}
                <polyline
                  points={ring.points.map((p) => `${p.x.toFixed(1)},${p.y.toFixed(1)}`).join(" ")}
                  fill="none"
                  stroke={LAG}
                  stroke-width="1"
                  stroke-dasharray="2 4"
                />
                {@const top = ring.points[Math.floor(ring.points.length / 4)]}
                {#if top}
                  <text x={top.x} y={top.y - 3} fill={LAG} font-size="10" text-anchor="middle">{ring.minutes} min</text>
                {/if}
              {/if}
            {/each}
            {#each chart.routes as r (r.to)}
              {@const line = routePolyline(r, points)}
              {@const qRoute = isQuestRoute(r)}
              {#if line.length > 1}
                <polyline
                  points={line.map((p) => `${p.x.toFixed(1)},${p.y.toFixed(1)}`).join(" ")}
                  fill="none"
                  stroke={qRoute ? QUEST_GOLD : ROUTE}
                  stroke-width={qRoute ? "2.5" : "1.5"}
                  stroke-dasharray={qRoute ? undefined : "4 3"}
                  data-quest-route={qRoute ? r.to : undefined}
                />
              {/if}
            {/each}
            <circle cx={SIZE / 2} cy={SIZE / 2} r="5" fill="#f5d36b" />
            {#each chart.bodies as b (b.id)}
              {@const p = pointOf.get(b.id)}
              {@const qBody = questBodyIds.has(b.id.toLowerCase())}
              {#if p && b.parent === null}
                <!-- svelte-ignore a11y_click_events_have_key_events -->
                <!-- svelte-ignore a11y_no_static_element_interactions -->
                <g class="map-body-hit" data-map-body={b.id} onclick={() => selectMapBody(b.id)}>
                  <circle cx={p.x} cy={p.y} r="16" fill="transparent" />
                  <circle cx={p.x} cy={p.y} r={b.here ? 6 : 4} fill={b.here ? HERE : BODY} />
                  {#if b.here}
                    <circle cx={p.x} cy={p.y} r="11" fill="none" stroke={HERE} stroke-width="1.5" />
                  {/if}
                  {#if qBody}
                    <circle cx={p.x} cy={p.y} r="13.5" fill="none" stroke={QUEST_GOLD} stroke-width="2" data-quest-body={b.id} />
                    <circle cx={p.x} cy={p.y} r="16.5" fill="none" stroke="#fef08a" stroke-width="1" opacity="0.7" />
                  {/if}
                  <text x={p.x + 8} y={p.y - 6} fill={qBody ? QUEST_GOLD : b.here ? HERE : BODY} font-size="13">
                    {qBody ? `[!] ${b.label}` : b.label}
                  </text>
                </g>
              {:else if p}
                <!-- svelte-ignore a11y_click_events_have_key_events -->
                <!-- svelte-ignore a11y_no_static_element_interactions -->
                <g class="map-body-hit" data-map-body={b.id} onclick={() => selectMapBody(b.id)}>
                  <text x={p.x + 8} y={p.y + 12} fill={qBody ? QUEST_GOLD : MOON} font-size="10">
                    {qBody ? `[!] ${b.label}` : b.label}
                  </text>
                </g>
              {/if}
            {/each}
          </svg>
        {/if}
        <div class="toggles">
          <button type="button" class:on={!flat} onclick={() => (flat = false)}>picture</button>
          <button type="button" class:on={flat} onclick={() => (flat = true)}>flat map</button>
          <span class="muted">{scaleCaption(chart)}</span>
        </div>
      </div>
      <div class="tables">
        {#if activeDrawerPreflight}
          {@const pf = activeDrawerPreflight}
          <section class="route-preflight-drawer" aria-label="map route preflight drawer">
            <div class="drawer-head">
              <div>
                <strong>Route Preflight: {pf.destName}</strong>
                {#if pf.item.realEta || pf.item.commsSummary || pf.item.windowSavings}
                  <div class="drawer-sub">
                    {#if pf.item.realEta}<span>{pf.item.realEta}</span>{/if}
                    {#if pf.item.commsSummary}<span>· {pf.item.commsSummary}</span>{/if}
                    {#if pf.item.windowSavings}<span>· {pf.item.windowSavings}</span>{/if}
                  </div>
                {/if}
              </div>
              <div class="drawer-actions">
                <button
                  type="button"
                  class="drawer-btn plot"
                  disabled={chartPlanBlocked}
                  title={chartPlanBlocked ? chartDepartBlock?.reason : `+ship/plan ${pf.portId}`}
                  onclick={() => prefillRoutePlan(pf.portId)}
                >
                  Plot Route
                </button>
                <button
                  type="button"
                  class="drawer-btn depart"
                  disabled={drawerDepartBlock !== null}
                  title={drawerDepartBlock?.reason ?? `+ship/undock ${pf.portId}`}
                  onclick={() => {
                    if (!drawerDepartBlock) dispatchMapCommand(`+ship/undock ${pf.portId}`);
                  }}
                >
                  {drawerDepartBlock
                    ? drawerDepartBlock.label
                    : `${pf.fuelOk ? (pf.storesOk ? "" : "Low Stores — ") : "Low Fuel — "}Undock & Depart`}
                </button>
              </div>
            </div>

            <div class="drawer-checklist" aria-label="route preflight checklist">
              {#if pf.haveFuelT !== null && pf.fuelOk && pf.storesOk}
                <span class="pf-pill">{preflightTag(true)}</span>
              {/if}
              <span class="pf-pill">Empty hull:</span>
              <span class="pf-pill" class:warn={!pf.fuelOk}>
                {#if pf.haveFuelT !== null && pf.needFuelT > 0}
                  {pf.fuelOk ? "" : "✗ "}Fuel {pf.haveFuelT}/{pf.needFuelT}t{#if !pf.fuelOk}{" "}(+{pf.needFuelT - pf.haveFuelT}t){/if}
                {:else}
                  Fuel {pf.needFuelT > 0 ? `${pf.needFuelT}t req` : "—"}
                {/if}
              </span>
              <span class="pf-pill" class:warn={!pf.storesOk}>
                {#if pf.haveStoresD !== null && pf.needStoresD > 0}
                  {pf.storesOk ? "" : "✗ "}Stores {pf.haveStoresD}/{pf.needStoresD}d{#if !pf.storesOk}{" "}(+{pf.needStoresD - pf.haveStoresD}d){/if}
                {:else}
                  Stores {pf.needStoresD > 0 ? `${pf.needStoresD}d req` : "—"}
                {/if}
              </span>
              {#if pf.item.cargoPayout}
                {@const net = pf.item.cargoNetPnl}
                <span class="pf-pill gold">
                  {#if pf.item.isBestSell}[BEST SELL]{" "}{/if}★ Est. Cargo ~{Math.floor(pf.item.cargoPayout.estGrossMinor / 100)}cr{#if net}{" "}({formatCargoNetPnl(net)}){/if} ({pf.item.cargoPayout.itemSummary})
                </span>
              {:else if liveStowage}
                <span class="pf-pill info">
                  Hold {(liveStowage.cargoKg / 1000).toFixed(0)}/{((liveStowage.cargoMaxKg ?? 100_000) / 1000).toFixed(0)}t
                </span>
              {/if}
            </div>

            {#if pf.item.outboundArb}
              {@const arb = pf.item.outboundArb}
              <div class="drawer-arb-bar" aria-label="outbound trade arbitrage">
                <span class="arb-copy">
                  Outbound Trade: Buy <strong>{arb.itemLabel}</strong> @ {Math.floor(arb.askUnitMinor / 100)}cr → Sell {arb.destLabel} @ {Math.floor(arb.destBidMinor / 100)}cr (+{Math.floor(arb.unitSpreadMinor / 100)}cr/t{#if arb.loadableQty > 0}, est. +{Math.floor(arb.estTotalProfitMinor / 100)}cr for {arb.loadableQty}t{/if})
                </span>
                {#if arb.buyCommand && arb.loadableQty > 0}
                  {@const cost = formatMinorCredits(arb.totalCostMinor)}
                  {@render buyButton(arb.buyCommand, cost, "arb", `Load ${arb.loadableQty}t ${arb.itemLabel}`, `Buy ${arb.loadableQty}t (${cost})`)}
                {/if}
              </div>
            {/if}

            {#if pf.turnaround && (pf.turnaround.fuel.buyCommand || pf.turnaround.stores.buyCommand)}
              <div class="drawer-inline-fixes" aria-label="inline route turnaround">
                {#if !pf.fuelOk && pf.turnaround.fuel.buyCommand}
                  {@const { buyCommand, buyQty, costText } = pf.turnaround.fuel}
                  {@render buyButton(buyCommand, costText, "fuel", `Top Up Fuel (+${buyQty}t · ${costText})`)}
                {/if}
                {#if !pf.storesOk && pf.turnaround.stores.buyCommand}
                  {@const { buyCommand, buyQty, costText } = pf.turnaround.stores}
                  {@render buyButton(buyCommand, costText, "stores", `Top Up Stores (+${buyQty}d · ${costText})`)}
                {/if}
              </div>
            {/if}
          </section>
        {/if}
        <h3>the sky</h3>
        <pre>{bodies.join("\n")}</pre>
        {#if orderedRouteItems.length > 0}
          <h3>passages now</h3>
          <ul class="passage-list">
            {#each orderedRouteItems as item, i (item.route?.venue ?? item.route?.to ?? i)}
              {@const routePort = item.route?.venue || item.route?.to}
              <li class:quest-row={item.isQuest}>
                <button
                  type="button"
                  class="passage-btn"
                  disabled={chartPlanBlocked}
                  title={chartPlanBlocked
                    ? chartDepartBlock?.reason
                    : routePort
                      ? `Prefill +ship/plan ${routePort}`
                      : undefined}
                  onclick={() => prefillRoutePlan(routePort)}
                >
                  {#if item.isQuest}<span class="qbadge">[QUEST]</span>{" "}{/if}{#if item.isBestSell}<span class="passage-best">[BEST SELL]</span>{" "}{/if}{item.line}{#if item.realEta}{" "}<span class="passage-meta">{item.realEta}</span>{/if}{#if item.supply}{" "}<span class="passage-supply" class:warn={!item.supply.ready}>{item.supply.text}</span>{/if}{#if item.cargoPayout}{" "}<span class="passage-payout">Cargo ~{Math.floor(item.cargoPayout.estGrossMinor / 100)}cr{#if item.cargoNetPnl}{" "}({formatCargoNetPnl(item.cargoNetPnl)}){/if}</span>{:else if item.outboundArb}{" "}<span class="passage-arb">Load {item.outboundArb.itemLabel} +{Math.floor(item.outboundArb.unitSpreadMinor / 100)}cr/t</span>{/if}{#if item.commsSummary}{" "}<span class="passage-comms">{item.commsSummary}</span>{/if}{#if item.windowSavings}{" "}<span class="passage-window">{item.windowSavings}</span>{/if}
                </button>
              </li>
            {/each}
          </ul>
        {/if}
        {#if windows.length > 0}
          <h3>the window</h3>
          <ul>
            {#each windows as line, i (i)}
              <li>{line}</li>
            {/each}
          </ul>
        {/if}
        {#if orbitalMiningClusters.length > 0}
          <section class="orbital-clusters-panel" aria-label="orbital asteroid mining clusters">
            <div class="clusters-head-row">
              <h3>orbital mining clusters</h3>
              <div class="cluster-zone-filters" role="group" aria-label="filter orbital clusters by zone">
                {#each [
                  { id: "all" as const, label: `All (${orbitalMiningClusters.length})` },
                  { id: "core" as const, label: `Core (${coreClusterCount})` },
                  { id: "frontier" as const, label: `Frontier (${frontierClusterCount})` },
                ] as zf (zf.id)}
                  <button
                    type="button"
                    class="cl-zone-btn"
                    class:active={clusterZoneFilter === zf.id}
                    onclick={() => (clusterZoneFilter = zf.id)}
                  >
                    {zf.label}
                  </button>
                {/each}
              </div>
            </div>
            {#if bestOrbitalBelt}
              <div class="best-belt-bar" role="status" aria-label="best orbital belt recommendation">
                <span class="bb-tag">Best Belt</span>
                <span class="bb-copy">
                  <strong>{bestOrbitalBelt.label}</strong> ({bestOrbitalBelt.zone} · {bestOrbitalBelt.topOreLabel} {Math.round(bestOrbitalBelt.topBidMinor / 100)}cr/t @ {bestOrbitalBelt.bestPortLabel} · ~{Math.round(bestOrbitalBelt.estFullHoldMinor / 100)}cr / {bestOrbitalBelt.freeHoldTonnes}t free){#if bestOrbitalBelt.isSyndicateHeld}{" "}· Syndicate Risk{:else if bestOrbitalBelt.zone === "Core"}{" "}· Safe Commons{/if}
                </span>
                <button
                  type="button"
                  class="cluster-ap-btn bb-btn"
                  aria-label={`Autopilot Best (${bestOrbitalBelt.label})`}
                  disabled={chartPlanBlocked || isShipDockedAtBerth || chartUnderWay}
                  title={chartPlanBlocked
                    ? chartDepartBlock?.reason
                    : chartUnderWay
                      ? "Finish current port voyage before engaging cluster autopilot"
                      : isShipDockedAtBerth
                        ? "Undock first (+ship/undock) before engaging cluster autopilot"
                        : bestOrbitalBelt.autopilotCommand}
                  onclick={() => {
                    if (!chartPlanBlocked && !isShipDockedAtBerth && !chartUnderWay) {
                      dispatchMapCommand(bestOrbitalBelt.autopilotCommand);
                    }
                  }}
                >
                  {chartUnderWay && !chartPlanBlocked
                    ? "Under Way"
                    : isShipDockedAtBerth && !chartPlanBlocked
                      ? "Undock First"
                      : `Autopilot Best (${bestOrbitalBelt.label})`}
                </button>
              </div>
            {/if}
            <div
              class="cluster-license-bar {clusterLicenseReadiness.tone}"
              role="status"
              aria-label="prospecting license readiness"
            >
              <span class="cl-lic-badge {clusterLicenseReadiness.tone}">
                License: {clusterLicenseReadiness.badge}
              </span>
              <span class="cl-lic-copy">{clusterLicenseReadiness.text}</span>
              {#if clusterLicenseReadiness.showButton && clusterLicenseReadiness.buttonLabel}
                {@const isPaidLicense = clusterLicenseReadiness.command === "+license/buy go"}
                <button
                  type="button"
                  class="cl-lic-btn {clusterLicenseReadiness.tone}"
                  class:armed={isPaidLicense && twice.armed(LICENSE_BUY, LICENSE_NAMES)}
                  disabled={clusterLicenseReadiness.disabled}
                  title={isPaidLicense
                    ? (twice.armed(LICENSE_BUY, LICENSE_NAMES)
                        ? `Confirm spending ${LICENSE_FEE} (+license/buy go)`
                        : `Click twice to confirm spending ${LICENSE_FEE} (+license/buy go)`)
                    : (clusterLicenseReadiness.command ?? "License suspended by Registry")}
                  onclick={() => {
                    if (clusterLicenseReadiness.disabled || !clusterLicenseReadiness.command) return;
                    if (isPaidLicense && !twice.press(LICENSE_BUY, LICENSE_NAMES)) return;
                    dispatchMapCommand(clusterLicenseReadiness.command);
                  }}
                >
                  {isPaidLicense && twice.armed(LICENSE_BUY, LICENSE_NAMES)
                    ? `Confirm ${clusterLicenseReadiness.buttonLabel} (${LICENSE_FEE})`
                    : clusterLicenseReadiness.buttonLabel}
                </button>
              {/if}
            </div>
            <ul class="cluster-list">
              {#each visibleOrbitalClusters as cl (cl.clusterId)}
                <li class="cluster-item" class:m-type={cl.hasMType}>
                  <div class="cluster-copy">
                    <span class="cluster-zone" class:core={cl.zone === "Core"}>{cl.zone}</span>
                    <strong>{cl.label}</strong>
                    {#if cl.isSyndicateHeld}
                      <span class="cluster-risk-pill syndicate">Syndicate Risk</span>
                    {:else if cl.zone === "Core"}
                      <span class="cluster-risk-pill safe">Safe Commons</span>
                    {/if}
                    <span class="cluster-meta">{cl.tenureSummary} · Rocks {cl.rockComposition}</span>
                    <span class="cluster-econ">
                      {cl.topOreLabel} {Math.round(cl.topBidMinor / 100)}cr/t @ {cl.bestPortLabel} · ~{Math.round(cl.estFullHoldMinor / 100)}cr hold ({cl.freeHoldTonnes}t)
                    </span>
                  </div>
                  <button
                    type="button"
                    class="cluster-ap-btn"
                    aria-label={`Autopilot to ${cl.label}`}
                    disabled={chartPlanBlocked || isShipDockedAtBerth || chartUnderWay}
                    title={chartPlanBlocked
                      ? chartDepartBlock?.reason
                      : chartUnderWay
                        ? "Finish current port voyage before engaging cluster autopilot"
                        : isShipDockedAtBerth
                          ? "Undock first (+ship/undock) before engaging cluster autopilot"
                          : cl.autopilotCommand}
                    onclick={() => {
                      if (!chartPlanBlocked && !isShipDockedAtBerth && !chartUnderWay) {
                        dispatchMapCommand(cl.autopilotCommand);
                      }
                    }}
                  >
                    {chartUnderWay && !chartPlanBlocked
                      ? "Under Way"
                      : isShipDockedAtBerth && !chartPlanBlocked
                        ? "Undock First"
                        : "Autopilot"}
                  </button>
                </li>
              {/each}
            </ul>
          </section>
        {/if}
      </div>
    </div>
  {/if}
</div>

<style>
  .chart {
    padding: 0.5rem 0.75rem;
    overflow: auto;
    height: 100%;
    box-sizing: border-box;
  }
  .quest-dest-banner {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.5rem;
    padding: 0.35rem 0.65rem;
    margin: 0 0 0.6rem;
    border-radius: 6px;
    border: 1px solid #d4a64a;
    background: rgba(212, 166, 74, 0.14);
    color: #fef3c7;
    font-size: 0.84rem;
  }
  .qbadge {
    color: #ffd84d;
    font-weight: 700;
    font-family: var(--font-mono, monospace);
    font-size: 0.78rem;
  }
  .qactions {
    margin-left: auto;
    display: flex;
    flex-wrap: wrap;
    gap: 0.4rem;
  }
  .qplan-btn {
    border: 1px solid #d4a64a;
    border-radius: 4px;
    background: rgba(212, 166, 74, 0.24);
    color: #fef3c7;
    font: inherit;
    font-size: 0.78rem;
    font-weight: 600;
    padding: 0.15rem 0.55rem;
    cursor: pointer;
  }
  .qplan-btn:hover {
    background: rgba(212, 166, 74, 0.38);
  }
  .qground-btn {
    border: 1px solid #34d399;
    border-radius: 4px;
    background: rgba(16, 185, 129, 0.22);
    color: #d1fae5;
    font: inherit;
    font-size: 0.78rem;
    font-weight: 600;
    padding: 0.15rem 0.55rem;
    cursor: pointer;
  }
  .qground-btn:hover {
    background: rgba(16, 185, 129, 0.36);
  }
  .tables ul.passage-list {
    list-style: none;
    padding-left: 0;
  }
  .passage-btn {
    background: none;
    border: 1px solid transparent;
    border-radius: 4px;
    color: inherit;
    font: inherit;
    text-align: left;
    padding: 0.12rem 0.35rem;
    cursor: pointer;
    width: 100%;
  }
  .orbital-clusters-panel {
    margin-top: 0.75rem;
  }
  .cluster-list {
    list-style: none;
    padding-left: 0;
    margin: 0.25rem 0 0;
    display: flex;
    flex-direction: column;
    gap: 0.35rem;
  }
  .cluster-item {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.45rem;
    padding: 0.32rem 0.48rem;
    border-radius: 5px;
    border: 1px solid rgba(56, 189, 248, 0.3);
    background: rgba(12, 22, 36, 0.78);
    font-size: 0.76rem;
  }
  .cluster-item.m-type {
    border-color: rgba(250, 204, 21, 0.5);
    background: rgba(52, 38, 12, 0.45);
  }
  .cluster-copy {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.3rem;
  }
  .cluster-zone {
    padding: 0.04rem 0.3rem;
    border-radius: 3px;
    background: rgba(180, 83, 9, 0.72);
    color: #fef3c7;
    font-size: 0.66rem;
    font-weight: 800;
  }
  .cluster-zone.core {
    background: rgba(16, 84, 52, 0.78);
    color: #a7f3d0;
  }
  .cluster-meta {
    color: #94a3b8;
    font-size: 0.72rem;
  }
  .cluster-econ {
    color: #6ee7b7;
    font-family: var(--font-mono, monospace);
    font-size: 0.71rem;
    font-weight: 700;
  }
  .cluster-ap-btn {
    flex: 0 0 auto;
    border-radius: 4px;
    padding: 0.18rem 0.5rem;
    font: inherit;
    font-size: 0.72rem;
    font-weight: 700;
    cursor: pointer;
    border: 1px solid rgba(250, 204, 21, 0.65);
    background: rgba(120, 78, 14, 0.88);
    color: #fef9c3;
  }
  .cluster-ap-btn:disabled {
    opacity: 0.48;
    cursor: not-allowed;
  }
  .passage-btn:hover {
    border-color: rgba(212, 166, 74, 0.55);
    background: rgba(212, 166, 74, 0.1);
  }
  .tables li.quest-row {
    color: #fde68a;
    font-weight: 600;
  }
  .tables li.quest-row .passage-btn {
    border-color: rgba(255, 216, 77, 0.45);
    background: rgba(212, 166, 74, 0.12);
  }
  h2 {
    font-size: 1rem;
    margin: 0 0 0.5rem;
  }
  h3 {
    font-size: 0.85rem;
    margin: 0.75rem 0 0.25rem;
    color: var(--muted, #9aa);
  }
  .row {
    display: flex;
    gap: 1rem;
    flex-wrap: wrap;
    align-items: flex-start;
  }
  .picture {
    flex: 0 1 480px;
    min-width: 280px;
  }
  svg {
    width: 100%;
    height: auto;
    display: block;
    border-radius: 4px;
  }
  .flat {
    background: #0e1116;
    color: #cfd8e3;
    font-size: 0.7rem;
    line-height: 1.05;
    padding: 0.5rem;
    overflow: auto;
    border-radius: 4px;
    margin: 0;
  }
  .toggles {
    display: flex;
    gap: 0.5rem;
    align-items: center;
    margin-top: 0.35rem;
    font-size: 0.8rem;
  }
  .toggles button {
    background: transparent;
    border: 1px solid #555;
    color: inherit;
    border-radius: 3px;
    padding: 0.1rem 0.5rem;
    cursor: pointer;
  }
  .toggles button.on {
    border-color: #c2a86b;
    color: #c2a86b;
  }
  .tables {
    flex: 1 1 320px;
    min-width: 280px;
  }
  .tables pre {
    font-size: 0.78rem;
    margin: 0;
    white-space: pre;
    overflow: auto;
  }
  .tables ul {
    margin: 0;
    padding-left: 1.1rem;
    font-size: 0.85rem;
  }
  .tables li {
    margin-bottom: 0.25rem;
  }
  .muted {
    color: var(--muted, #9aa);
  }
  .pad {
    padding: 0.5rem;
  }
  .quest-dest-banner.arrived {
    border-color: rgba(52, 211, 153, 0.7);
    background: rgba(16, 74, 52, 0.35);
  }
  .quest-dest-banner.recover {
    border-color: rgba(248, 113, 113, 0.78);
    background: rgba(127, 29, 29, 0.42);
    color: #fecaca;
  }
  .qbadge.arrived {
    color: #6ee7b7;
  }
  .qbadge.recover {
    color: #f87171;
  }
  .qplan-btn.recover {
    border-color: #f87171;
    background: rgba(185, 28, 28, 0.48);
    color: #fecaca;
  }
  .qplan-btn.recover:hover {
    background: rgba(220, 38, 38, 0.62);
  }
  .qpreflight {
    font-family: var(--mono, monospace);
    font-size: 0.72rem;
    font-weight: 700;
    padding: 0.1rem 0.42rem;
    border-radius: 4px;
    border: 1px solid rgba(251, 191, 36, 0.55);
    background: rgba(78, 56, 12, 0.45);
    color: #fde68a;
  }
  .qarrived-btn {
    background: rgba(16, 94, 62, 0.85);
    border: 1px solid rgba(52, 211, 153, 0.75);
    color: #d1fae5;
    border-radius: 4px;
    padding: 0.18rem 0.55rem;
    font-size: 0.78rem;
    font-weight: 700;
    cursor: pointer;
  }
  .passage-meta,
  .passage-supply,
  .passage-payout,
  .passage-comms,
  .passage-window {
    display: inline-block;
    font-family: var(--mono, monospace);
    font-size: 0.72rem;
    font-weight: 600;
    padding: 0.04rem 0.35rem;
    border-radius: 4px;
    margin-left: 0.25rem;
    vertical-align: middle;
  }
  .passage-meta {
    color: #93c5fd;
    background: rgba(30, 58, 138, 0.35);
    border: 1px solid rgba(96, 165, 250, 0.45);
  }
  .passage-supply.warn {
    color: #fed7aa;
    background: rgba(124, 45, 18, 0.45);
    border: 1px solid rgba(251, 146, 60, 0.6);
  }
  .passage-payout {
    color: #fde68a;
    background: rgba(113, 63, 18, 0.42);
    border: 1px solid rgba(250, 204, 21, 0.55);
  }
  .passage-best {
    display: inline-block;
    font-family: var(--mono, monospace);
    font-size: 0.7rem;
    font-weight: 700;
    padding: 0.04rem 0.34rem;
    border-radius: 4px;
    color: #6ee7b7;
    background: rgba(16, 74, 52, 0.55);
    border: 1px solid rgba(52, 211, 153, 0.65);
    vertical-align: middle;
  }
  .passage-arb {
    display: inline-block;
    font-family: var(--mono, monospace);
    font-size: 0.72rem;
    font-weight: 600;
    padding: 0.04rem 0.35rem;
    border-radius: 4px;
    margin-left: 0.25rem;
    vertical-align: middle;
    color: #a7f3d0;
    background: rgba(6, 78, 59, 0.48);
    border: 1px solid rgba(52, 211, 153, 0.52);
  }
  .drawer-arb-bar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 0.45rem;
    padding: 0.3rem 0.5rem;
    border-radius: 4px;
    border: 1px solid rgba(52, 211, 153, 0.48);
    background: rgba(6, 78, 59, 0.32);
    color: #d1fae5;
    font-size: 0.76rem;
  }
  .drawer-fix-btn.arb {
    background: rgba(16, 128, 84, 0.85);
    border: 1px solid rgba(52, 211, 153, 0.72);
  }
  .passage-comms {
    color: #a5f3fc;
    background: rgba(22, 78, 99, 0.42);
    border: 1px solid rgba(34, 211, 238, 0.5);
  }
  .passage-window {
    color: #c4b5fd;
    background: rgba(76, 29, 149, 0.42);
    border: 1px solid rgba(167, 139, 250, 0.5);
  }
  .map-body-hit {
    cursor: pointer;
  }
  .map-body-hit:hover text {
    text-decoration: underline;
  }
  .route-preflight-drawer {
    display: flex;
    flex-direction: column;
    gap: 0.45rem;
    padding: 0.55rem 0.7rem;
    margin: 0 0 0.7rem;
    border-radius: 6px;
    border: 1px solid rgba(56, 189, 248, 0.42);
    background: rgba(9, 18, 30, 0.92);
    font-size: 0.82rem;
  }
  .drawer-head {
    display: flex;
    justify-content: space-between;
    align-items: flex-start;
    gap: 0.5rem;
    flex-wrap: wrap;
  }
  .drawer-sub {
    display: flex;
    gap: 0.35rem;
    flex-wrap: wrap;
    font-size: 0.74rem;
    color: #93c5fd;
    margin-top: 0.1rem;
  }
  .drawer-actions,
  .drawer-checklist,
  .drawer-inline-fixes {
    display: flex;
    gap: 0.4rem;
    flex-wrap: wrap;
    align-items: center;
  }
  .drawer-btn {
    border-radius: 4px;
    padding: 0.22rem 0.58rem;
    font: inherit;
    font-size: 0.76rem;
    font-weight: 700;
    cursor: pointer;
    color: #f8fafc;
  }
  .drawer-btn.plot {
    background: rgba(14, 116, 144, 0.82);
    border: 1px solid rgba(56, 189, 248, 0.65);
  }
  .drawer-btn.depart {
    background: rgba(16, 128, 84, 0.85);
    border: 1px solid rgba(52, 211, 153, 0.7);
  }
  .pf-pill {
    font-family: var(--mono, monospace);
    font-size: 0.73rem;
    font-weight: 700;
    padding: 0.14rem 0.45rem;
    border-radius: 4px;
    border: 1px solid rgba(148, 163, 184, 0.4);
    background: rgba(30, 41, 59, 0.7);
    color: #cbd5e1;
  }
  .pf-pill.warn {
    color: #fed7aa;
    background: rgba(124, 45, 18, 0.52);
    border-color: rgba(251, 146, 60, 0.68);
  }
  .pf-pill.gold {
    color: #fde68a;
    background: rgba(113, 63, 18, 0.48);
    border-color: rgba(250, 204, 21, 0.6);
  }
  .pf-pill.info {
    color: #bae6fd;
    background: rgba(22, 78, 99, 0.45);
    border-color: rgba(56, 189, 248, 0.5);
  }
  .drawer-fix-btn {
    border-radius: 4px;
    padding: 0.2rem 0.55rem;
    font: inherit;
    font-size: 0.74rem;
    font-weight: 700;
    cursor: pointer;
    color: #f8fafc;
  }
  .drawer-fix-btn:disabled {
    cursor: default;
    opacity: 0.6;
  }
  .drawer-fix-btn.fuel {
    background: rgba(180, 83, 9, 0.85);
    border: 1px solid rgba(251, 146, 60, 0.72);
  }
  .drawer-fix-btn.stores {
    background: rgba(109, 40, 217, 0.78);
    border: 1px solid rgba(196, 181, 253, 0.68);
  }
  .cluster-license-bar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.4rem;
    padding: 0.3rem 0.5rem;
    margin: 0 0 0.45rem;
    border-radius: 5px;
    border: 1px solid rgba(56, 189, 248, 0.42);
    background: rgba(12, 26, 40, 0.88);
    font-size: 0.74rem;
    color: #dbeafe;
  }
  .cluster-license-bar.ok {
    border-color: rgba(52, 211, 153, 0.52);
    background: rgba(12, 46, 36, 0.62);
  }
  .cluster-license-bar.warn {
    border-color: rgba(250, 204, 21, 0.6);
    background: rgba(74, 48, 12, 0.62);
  }
  .cluster-license-bar.bad {
    border-color: rgba(248, 113, 113, 0.62);
    background: rgba(78, 20, 22, 0.62);
  }
  .cl-lic-badge {
    font-weight: 800;
    padding: 0.05rem 0.36rem;
    border-radius: 4px;
    font-size: 0.68rem;
  }
  .cl-lic-badge.ok {
    background: rgba(16, 128, 84, 0.72);
    color: #a7f3d0;
  }
  .cl-lic-badge.warn {
    background: rgba(146, 64, 14, 0.78);
    color: #fef3c7;
  }
  .cl-lic-badge.bad {
    background: rgba(153, 27, 27, 0.8);
    color: #fecaca;
  }
  .cl-lic-badge.info {
    background: rgba(14, 116, 144, 0.72);
    color: #cffafe;
  }
  .cl-lic-copy {
    flex: 1 1 auto;
  }
  .cl-lic-btn {
    padding: 0.16rem 0.48rem;
    border-radius: 4px;
    border: 1px solid rgba(56, 189, 248, 0.65);
    background: rgba(14, 116, 144, 0.82);
    color: #f8fafc;
    font: inherit;
    font-size: 0.72rem;
    font-weight: 700;
    cursor: pointer;
  }
  .cl-lic-btn.warn {
    border-color: rgba(250, 204, 21, 0.75);
    background: rgba(146, 64, 14, 0.88);
  }
  .cl-lic-btn.bad {
    border-color: rgba(248, 113, 113, 0.75);
    background: rgba(153, 27, 27, 0.88);
  }
  .cl-lic-btn:disabled {
    opacity: 0.55;
    cursor: not-allowed;
  }
  .clusters-head-row {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 0.4rem;
    margin-bottom: 0.35rem;
  }
  .clusters-head-row h3 {
    margin: 0;
  }
  .cluster-zone-filters {
    display: flex;
    gap: 0.25rem;
  }
  .cl-zone-btn {
    padding: 0.14rem 0.44rem;
    border-radius: 4px;
    border: 1px solid rgba(56, 189, 248, 0.38);
    background: rgba(15, 28, 44, 0.88);
    color: #cbd5e1;
    font: inherit;
    font-size: 0.7rem;
    font-weight: 700;
    cursor: pointer;
  }
  .cl-zone-btn.active {
    border-color: rgba(52, 211, 153, 0.75);
    background: rgba(12, 74, 58, 0.9);
    color: #ecfdf5;
  }
  .best-belt-bar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.4rem;
    padding: 0.32rem 0.52rem;
    margin: 0 0 0.45rem;
    border-radius: 5px;
    border: 1px solid rgba(250, 204, 21, 0.52);
    background: rgba(58, 40, 12, 0.68);
    font-size: 0.74rem;
    color: #fef3c7;
  }
  .bb-tag {
    padding: 0.06rem 0.36rem;
    border-radius: 4px;
    background: rgba(161, 98, 7, 0.88);
    color: #fef9c3;
    font-size: 0.67rem;
    font-weight: 800;
  }
  .bb-copy {
    flex: 1 1 auto;
  }
  .cluster-risk-pill {
    display: inline-block;
    margin-left: 0.3rem;
    padding: 0.04rem 0.32rem;
    border-radius: 3px;
    font-size: 0.65rem;
    font-weight: 800;
  }
  .cluster-risk-pill.syndicate {
    background: rgba(153, 27, 27, 0.85);
    color: #fecaca;
  }
  .cluster-risk-pill.safe {
    background: rgba(16, 102, 74, 0.85);
    color: #a7f3d0;
  }
</style>
