<script lang="ts">
  // The schema-driven character sheet: walks `app.sheet.schema.sections`
  // and renders each one purely from its `layout`/`FieldType` — no field id
  // or template name is ever special-cased here, so Vampire/Mage/Werewolf
  // (and any future ruleset) need zero changes on this side. See
  // $lib/sheet.ts for the rendering rules (pip-vs-bar threshold, track mark
  // glyphs, map/list dispatch) and web/README.md for the payload contract.
  import type { GameApp } from "$lib/game.svelte";
  import {
    GUIDED_TOUR_KEYS,
    evaluateSailingPreflightReadiness,
    extractActiveTradeNeed,
    extractQuestSuggestedAction,
    formatQuestHoldReadinessSummary,
    inferStationPortFromRoomEntry,
    resolveNextGuidedOfferDestination,
    resolveOriginPortRestockNeed,
    resolveQuestPreflightDestination,
  } from "$lib/stores/quests.svelte";
  import {
    approvalKind,
    asNumber,
    asStringList,
    asText,
    barPct,
    capitalize,
    deepestLevel,
    isPipRange,
    layoutKind,
    listItems,
    mapEntries,
    pipRow,
    trackCells,
    trackMarkSymbol,
    visibleFields,
    type FieldType,
  } from "$lib/sheet";
  import {
    estimateDestinationCargoPayout,
    formatRealTransitDuration,
    formatVoyageRealCountdown,
    summarizeShipSimCareer,
  } from "$lib/tacsim/trade";

  let { app }: { app: GameApp } = $props();

  const sheet = $derived(app.sheet);
  const trackedQuest = $derived(
    app.quests?.active.find((q) => q.key === app.quests?.trackedKey) ?? app.quests?.active[0] ?? null,
  );
  const completedQuestsCount = $derived(app.quests?.completed.length ?? 0);
  const availableQuestsCount = $derived(app.quests?.available.length ?? 0);
  const trackedDoneCount = $derived(
    trackedQuest ? trackedQuest.checkpoints.filter((c) => c.checked || c.liveReady).length : 0,
  );
  const guidedTour = $derived(app.quests?.guidedTourProgress ?? null);
  const guidedRoadmap = $derived(guidedTour ? (app.quests?.guidedTourRoadmap ?? []) : []);
  const nextGuidedOffer = $derived(app.quests?.nextGuidedOffer ?? null);
  const trackedStepNo = $derived.by(() => {
    if (!trackedQuest) return 0;
    const idx = (GUIDED_TOUR_KEYS as readonly string[]).indexOf(trackedQuest.key);
    return idx >= 0 ? idx + 1 : 0;
  });
  const liveStowage = $derived(
    app.tacsim?.ambient?.ownStowage ??
      app.tacsim?.ambient?.stowage ??
      (app.tacsim?.trade?.hullId ? app.tacsim.trade.stowage : null),
  );
  const holdReadiness = $derived(
    trackedQuest ? formatQuestHoldReadinessSummary(trackedQuest, liveStowage) : null,
  );
  const currentPort = $derived(
    app.tacsim?.ambient?.port ??
      app.tacsim?.trade?.hullPort ??
      app.tacsim?.trade?.venueId ??
      inferStationPortFromRoomEntry(
        (app.tacsim?.view3dOpen ? app.tacsim?.physicalLocationKey : null) ??
          app.tacsim?.serverStationRoomEntry,
      ),
  );
  const trackedDest = $derived(
    resolveQuestPreflightDestination(
      trackedQuest,
      currentPort,
      Boolean(app.tacsim?.ambient?.settledPad),
    ),
  );
  const trackedPreflight = $derived(
    trackedQuest && trackedDest && holdReadiness?.tag !== "[RECOVER RIG FIRST]"
      ? evaluateSailingPreflightReadiness(
          trackedDest,
          extractActiveTradeNeed([trackedQuest], trackedQuest.key),
          liveStowage,
        )
      : null,
  );
  const aboardDockingActive = $derived.by(() => {
    if (!app.tacsim?.isAboardShip) return false;
    if (app.picture?.spaceMode === "docking") return true;
    const dock = app.picture?.spaceDockingData;
    if (dock === null || typeof dock !== "object") return false;
    const rec = dock as { active?: unknown; closed?: unknown; refused?: unknown };
    return rec.active !== false && rec.closed !== true && rec.refused !== true;
  });
  const aboardHullWrecked = $derived(
    Boolean(
      app.tacsim?.isAboardShip &&
        typeof app.tacsim?.spaceFire?.hullPct === "number" &&
        Number.isFinite(app.tacsim.spaceFire.hullPct) &&
        app.tacsim.spaceFire.hullPct <= 0,
    ),
  );
  const aboardUnderWay = $derived(
    Boolean(app.tacsim?.isAboardShip && app.tacsim?.trade?.voyage),
  );
  const aboardAshoreBlocked = $derived(aboardHullWrecked || aboardDockingActive || aboardUnderWay);
  const aboardSailBlocked = $derived(aboardHullWrecked || aboardDockingActive);
  const trackedRestockNeed = $derived(
    trackedQuest && trackedPreflight && !trackedPreflight.ready && !aboardAshoreBlocked
      ? resolveOriginPortRestockNeed([trackedQuest], trackedQuest.key, liveStowage, currentPort)
      : null,
  );
  const nextOfferDest = $derived(
    !trackedQuest && nextGuidedOffer && currentPort
      ? resolveNextGuidedOfferDestination(nextGuidedOffer, currentPort)
      : null,
  );
  const nextOfferPreflight = $derived(
    nextOfferDest && liveStowage && !app.tacsim?.ambient?.settledPad
      ? evaluateSailingPreflightReadiness(nextOfferDest, null, liveStowage)
      : null,
  );
  const nextOfferRestockNeed = $derived(
    nextGuidedOffer && nextOfferPreflight && !nextOfferPreflight.ready && !aboardAshoreBlocked
      ? resolveOriginPortRestockNeed([], null, liveStowage, currentPort, nextGuidedOffer)
      : null,
  );
  function isBlockedSheetCmd(rawCmd: string): boolean {
    const low = rawCmd.trim().toLowerCase();
    if (!low) return false;
    if (
      aboardSailBlocked &&
      (low.startsWith("+ship/plan") ||
        low.startsWith("+ship/undock") ||
        low.startsWith("+ship/order depart") ||
        low === "sim" ||
        low.startsWith("sim "))
    ) {
      return true;
    }
    if (
      aboardAshoreBlocked &&
      (low.startsWith("+ship/undock") ||
        low.startsWith("+ship/order depart") ||
        low.startsWith("+ship/leave") ||
        low.startsWith("+market/") ||
        low.startsWith("+tv/bay"))
    ) {
      return true;
    }
    return false;
  }
  const suggestedAction = $derived.by(() => {
    const raw = trackedQuest ? extractQuestSuggestedAction(trackedQuest, liveStowage, currentPort) : null;
    if (!raw) return null;
    if (isBlockedSheetCmd(raw.command)) return null;
    return raw;
  });
  const trackedRecoverRigFirst = $derived(holdReadiness?.tag === "[RECOVER RIG FIRST]");
  const otherReadyHere = $derived(
    (app.quests?.active ?? []).filter(
      (item) =>
        item.key !== trackedQuest?.key &&
        item.canFinishNow &&
        formatQuestHoldReadinessSummary(item, liveStowage)?.tag !== "[RECOVER RIG FIRST]",
    ),
  );
  const topOffer = $derived.by(() => {
    const avail = app.quests?.available ?? [];
    if (avail.length === 0) return null;
    return (
      avail.find(
        (item) =>
          item.category.toLowerCase() === "guided" ||
          (GUIDED_TOUR_KEYS as readonly string[]).includes(item.key),
      ) ?? avail[0]
    );
  });
  const topOfferStepNo = $derived.by(() => {
    if (!topOffer) return 0;
    const idx = (GUIDED_TOUR_KEYS as readonly string[]).indexOf(topOffer.key);
    return idx >= 0 ? idx + 1 : 0;
  });

  function resolveSheetRouteTelemetry(destPortId: string | null | undefined) {
    if (!destPortId) return null;
    const targetLow = destPortId.toLowerCase();
    const routes = app.chart?.frame?.chart?.routes ?? [];
    const matched = routes.find(
      (r) =>
        r.venue.toLowerCase() === targetLow ||
        r.body.toLowerCase() === targetLow ||
        r.to.toLowerCase().includes(targetLow),
    );
    if (!matched) return null;
    const passage = matched.loaded ?? matched.empty ?? null;
    const needFuelT = passage && passage.burn_t > 0 ? Math.ceil(passage.burn_t) : 0;
    const needStoresD = passage && passage.crew_days > 0 ? Math.ceil(passage.crew_days) : 0;
    const realEta = passage && passage.total_s > 0 ? formatRealTransitDuration(passage.total_s) : "";
    const transitDays = passage && passage.total_s > 0 ? (passage.total_s / 86400).toFixed(1) : null;
    const cargoPayout = liveStowage ? estimateDestinationCargoPayout(destPortId, liveStowage) : null;
    return {
      destLabel: matched.to || destPortId,
      needFuelT,
      needStoresD,
      realEta,
      transitDays,
      cargoPayout,
    };
  }
  const trackedRoute = $derived(
    trackedDest ? resolveSheetRouteTelemetry(trackedDest.portId) : null,
  );
  const trackedFuelOk = $derived(
    trackedPreflight
      ? trackedRoute && trackedRoute.needFuelT > 0
        ? trackedPreflight.propellantTonnes >= trackedRoute.needFuelT
        : trackedPreflight.propellantOk
      : false,
  );
  const trackedProvOk = $derived(
    trackedPreflight
      ? trackedRoute && trackedRoute.needStoresD > 0
        ? trackedPreflight.provisionsDays >= trackedRoute.needStoresD
        : trackedPreflight.provisionsOk
      : false,
  );
  const trackedPreflightReady = $derived(
    Boolean(trackedPreflight && trackedPreflight.ready && trackedFuelOk && trackedProvOk),
  );
  const nextOfferRoute = $derived(
    nextOfferDest ? resolveSheetRouteTelemetry(nextOfferDest.portId) : null,
  );
  const nextOfferFuelOk = $derived(
    nextOfferPreflight
      ? nextOfferRoute && nextOfferRoute.needFuelT > 0
        ? nextOfferPreflight.propellantTonnes >= nextOfferRoute.needFuelT
        : nextOfferPreflight.propellantOk
      : false,
  );
  const nextOfferProvOk = $derived(
    nextOfferPreflight
      ? nextOfferRoute && nextOfferRoute.needStoresD > 0
        ? nextOfferPreflight.provisionsDays >= nextOfferRoute.needStoresD
        : nextOfferPreflight.provisionsOk
      : false,
  );
  const nextOfferPreflightReady = $derived(
    Boolean(nextOfferPreflight && nextOfferPreflight.ready && nextOfferFuelOk && nextOfferProvOk),
  );
  const vesselCorridorTelemetry = $derived.by(() => {
    if (!liveStowage) return null;
    const hullName =
      app.tacsim?.ambient?.ownHullName ||
      app.tacsim?.ambient?.hullName ||
      app.tacsim?.trade?.hullName ||
      (app.tacsim?.trade?.hullId ? `Hull ${app.tacsim.trade.hullId}` : "");
    const haveFuelT = Math.floor(Math.max(0, liveStowage.propellantKg ?? 0) / 1000);
    const tankMaxT = Math.round(Math.max(0, liveStowage.propellantMaxKg ?? 0) / 1000);
    const haveStoresD = Math.max(0, Math.floor(liveStowage.provisionsCrewDays ?? 0));
    const cargoT = Math.floor(Math.max(0, liveStowage.cargoKg ?? 0) / 1000);
    const cargoMaxT = Math.round(Math.max(0, liveStowage.cargoMaxKg ?? 0) / 1000);

    const v = app.tacsim?.trade?.voyage ?? null;
    if (v && (v.status === "under_way" || v.status === "departing")) {
      const realClock =
        typeof v.etaRealSeconds === "number" && v.etaRealSeconds >= 0
          ? formatVoyageRealCountdown(Math.max(0, v.etaRealSeconds))
          : "";
      const realEta =
        v.status === "departing"
          ? "Clearing berth"
          : v.etaIcDays && realClock
            ? `ETA ${v.etaIcDays}d · ${realClock} real`
            : v.etaIcDays
              ? `ETA ${v.etaIcDays}d`
              : realClock
                ? `${realClock} real`
                : v.summary || "";
      const haulPayout = estimateDestinationCargoPayout(v.destination, liveStowage);
      return {
        mode: "voyage" as const,
        hullName,
        haveFuelT,
        tankMaxT,
        haveStoresD,
        cargoT,
        cargoMaxT,
        destLabel: v.destination || "Destination",
        realEta,
        haulPayout,
      };
    }

    const curPortLow = (currentPort ?? "").toLowerCase();
    let targetPort =
      trackedDest?.portId ||
      nextOfferDest?.portId ||
      app.tacsim?.selectedDestination ||
      "stickney";
    if (curPortLow && targetPort.toLowerCase() === curPortLow) {
      targetPort = curPortLow === "stickney" ? "ceres" : "stickney";
    }
    const route = resolveSheetRouteTelemetry(targetPort);
    if (!route || (route.needFuelT <= 0 && route.needStoresD <= 0)) return null;
    const lowFuel = route.needFuelT > 0 && haveFuelT < route.needFuelT;
    const lowStores = route.needStoresD > 0 && haveStoresD < route.needStoresD;
    return {
      mode: "docked" as const,
      hullName,
      haveFuelT,
      tankMaxT,
      haveStoresD,
      cargoT,
      cargoMaxT,
      destPort: targetPort,
      destLabel: route.destLabel,
      needFuelT: route.needFuelT,
      needStoresD: route.needStoresD,
      needFuelAdd: Math.max(0, route.needFuelT - haveFuelT),
      needStoresAdd: Math.max(0, route.needStoresD - haveStoresD),
      lowFuel,
      lowStores,
      ready: !lowFuel && !lowStores,
      realEta: route.realEta,
      transitDays: route.transitDays,
      cargoPayout: route.cargoPayout,
    };
  });
  const simCareerHonors = $derived(
    summarizeShipSimCareer(app.tacsim?.trade?.simulator?.tournaments ?? []),
  );

  // No poll: since interface cut I1 every command-side sheet write
  // republishes the keyframe to the subject (see web/README.md), so the
  // panel is live by push; the Refresh button remains a manual nudge.
</script>

{#snippet pips(value: number, max: number)}
  <span class="pips">
    {#each pipRow(value, max) as filled, i (i)}
      <span class="pip" class:filled aria-hidden="true">{filled ? "●" : "○"}</span>
    {/each}
    <span class="pipnum">{Math.max(0, Math.min(max, Math.trunc(value)))}</span>
  </span>
{/snippet}

{#snippet numBar(value: number, min: number, max: number)}
  <span class="numbar">
    <span class="numval">{value}<span class="nummax">/{max}</span></span>
    <span class="bar"><span class="barfill" style={`width:${barPct(value, min, max)}%`}></span></span>
  </span>
{/snippet}

{#snippet typedValue(ty: FieldType, value: unknown)}
  {#if ty.kind === "dots"}
    {@render pips(asNumber(value), ty.max)}
  {:else if ty.kind === "number"}
    {#if isPipRange(ty.min, ty.max)}
      {@render pips(asNumber(value), ty.max)}
    {:else}
      {@render numBar(asNumber(value), ty.min, ty.max)}
    {/if}
  {:else if ty.kind === "text"}
    <span class="text">{asText(value) || "—"}</span>
  {:else if ty.kind === "enum"}
    <span class="text">{capitalize(asText(value))}</span>
  {:else if ty.kind === "list"}
    {#if asStringList(value).length > 0}
      <span class="taglist">
        {#each asStringList(value) as item, i (i)}
          <span class="chip">{item}</span>
        {/each}
      </span>
    {:else}
      <span class="text muted">—</span>
    {/if}
  {:else if ty.kind === "track"}
    {@render trackRow(trackCells(value), ty.levels)}
  {:else}
    <span class="text muted">—</span>
  {/if}
{/snippet}

{#snippet trackRow(marks: (string | null)[], levels: { id: string; label: string; penalty: number }[])}
  {@const cur = deepestLevel(marks, levels)}
  <span class="track">
    <span class="boxes">
      {#each marks as mark, i (i)}
        <span class="box" class:filled={mark !== null}>{trackMarkSymbol(mark)}</span>
      {/each}
    </span>
    {#if cur}
      <span class="tracklevel muted">{cur.label}{#if cur.penalty < 0}&nbsp;({cur.penalty}){/if}</span>
    {/if}
  </span>
{/snippet}

<div class="sheet">
  {#if sheet.unavailable}
    <div class="empty">
      <p><strong>Character sheets</strong></p>
      <p class="muted">
        The sheet isn't available right now.
        <button type="button" class="linklike" onclick={() => app.refreshSheet()}>Try again</button>
      </p>
    </div>
  {:else if !sheet.loaded || sheet.schema === null}
    <p class="muted loading">Loading…</p>
  {:else}
    {@const schema = sheet.schema}
    <div class="head">
      {#if sheet.approval}
        <span class="approval" data-kind={approvalKind(sheet.approval)}>{sheet.approval.state}</span>
      {/if}
      <span class="grow"></span>
      {#if app.tacsim}
        <button
          type="button"
          class="qlog-btn"
          title="Customize 3D character avatar (synced to other players)"
          onclick={() => {
            app.tacsim.openModal("avatar");
            app.switchScreen?.("scene");
          }}
        >
          Customize Avatar
        </button>
      {/if}
      <button type="button" class="refresh" title="Refresh sheet" onclick={() => app.refreshSheet()}>
        ↻
      </button>
    </div>

    <div class="sections">
      {#if vesselCorridorTelemetry}
        <section
          class="block vessel-corridor"
          class:ready={!aboardSailBlocked && vesselCorridorTelemetry.mode === "docked" && vesselCorridorTelemetry.ready}
          class:warn={aboardHullWrecked || (!aboardDockingActive && vesselCorridorTelemetry.mode === "docked" && !vesselCorridorTelemetry.ready)}
          class:voyage={!aboardHullWrecked && (aboardDockingActive || vesselCorridorTelemetry.mode === "voyage")}
          aria-label="sheet vessel corridor telemetry"
        >
          <div class="vc-head">
            <h3>
              {vesselCorridorTelemetry.hullName || "Charter Hull"}
              <span class="vc-badge">
                {#if aboardHullWrecked}
                  Hull Wrecked
                {:else if aboardDockingActive}
                  Docking Active
                {:else if vesselCorridorTelemetry.mode === "voyage"}
                  Under Way
                {:else if vesselCorridorTelemetry.ready}
                  Corridor Ready
                {:else}
                  Check Supplies
                {/if}
              </span>
            </h3>
            <span class="vc-vitals">
              Fuel {vesselCorridorTelemetry.haveFuelT}{#if vesselCorridorTelemetry.tankMaxT > 0}/{vesselCorridorTelemetry.tankMaxT}{/if}t · Stores {vesselCorridorTelemetry.haveStoresD}d · Hold {vesselCorridorTelemetry.cargoT}{#if vesselCorridorTelemetry.cargoMaxT > 0}/{vesselCorridorTelemetry.cargoMaxT}{/if}t
            </span>
          </div>
          <p class="vc-line">
            {#if vesselCorridorTelemetry.mode === "voyage"}
              → <strong>{vesselCorridorTelemetry.destLabel}</strong>{#if vesselCorridorTelemetry.realEta}{" "}· {vesselCorridorTelemetry.realEta}{/if}{#if vesselCorridorTelemetry.haulPayout}{" "}· <span class="vc-payout">Hauling {vesselCorridorTelemetry.haulPayout.itemSummary} (~{Math.floor(vesselCorridorTelemetry.haulPayout.estGrossMinor / 100)}cr)</span>{/if}
            {:else if !vesselCorridorTelemetry.ready}
              → <strong>{vesselCorridorTelemetry.destLabel}</strong>:{" "}
              {#if vesselCorridorTelemetry.lowFuel}Low fuel {vesselCorridorTelemetry.haveFuelT}/{vesselCorridorTelemetry.needFuelT}t (+{vesselCorridorTelemetry.needFuelAdd}t){/if}{#if vesselCorridorTelemetry.lowFuel && vesselCorridorTelemetry.lowStores}{" "}·{" "}{/if}{#if vesselCorridorTelemetry.lowStores}Low stores {vesselCorridorTelemetry.haveStoresD}/{vesselCorridorTelemetry.needStoresD}d (+{vesselCorridorTelemetry.needStoresAdd}d){/if}{#if vesselCorridorTelemetry.realEta}{" "}· {vesselCorridorTelemetry.realEta}{/if}{#if vesselCorridorTelemetry.cargoPayout}{" "}· <span class="vc-payout">Cargo ~{Math.floor(vesselCorridorTelemetry.cargoPayout.estGrossMinor / 100)}cr</span>{/if}
            {:else}
              → <strong>{vesselCorridorTelemetry.destLabel}</strong>: Fuel {vesselCorridorTelemetry.haveFuelT}/{vesselCorridorTelemetry.needFuelT}t · Stores {vesselCorridorTelemetry.haveStoresD}/{vesselCorridorTelemetry.needStoresD}d{#if vesselCorridorTelemetry.realEta}{" "}· {vesselCorridorTelemetry.realEta}{/if}{#if vesselCorridorTelemetry.transitDays}{" "}(~{vesselCorridorTelemetry.transitDays}d){/if}{#if vesselCorridorTelemetry.cargoPayout}{" "}· <span class="vc-payout">Cargo ~{Math.floor(vesselCorridorTelemetry.cargoPayout.estGrossMinor / 100)}cr</span>{/if}
            {/if}
          </p>
        </section>
      {/if}
      {#if simCareerHonors}
        <section
          class="block sim-honors"
          class:all-ace={simCareerHonors.allAce}
          aria-label="sheet simulator honors"
        >
          <div class="sh-head">
            <h3>
              Simulator Honors
              <span class="sh-badge">
                {simCareerHonors.allAce
                  ? "All Ace"
                  : `${simCareerHonors.clearedDrills}/${simCareerHonors.totalDrills} Cleared`}
              </span>
            </h3>
            {#if simCareerHonors.recommendedDrillId}
              <button
                type="button"
                class="qlog-btn"
                onclick={() => app.focusComposer?.(`SIM DRILL ${simCareerHonors.recommendedDrillId}`)}
              >
                {simCareerHonors.recommendedActionLabel}
              </button>
            {/if}
          </div>
          <p class="sh-line">
            {#if simCareerHonors.aceCount > 0}<span class="sh-medal" data-medal="ace">{simCareerHonors.aceCount} Ace</span>{/if}
            {#if simCareerHonors.goldCount > 0}<span class="sh-medal" data-medal="gold">{simCareerHonors.goldCount} Gold</span>{/if}
            {#if simCareerHonors.silverCount > 0}<span class="sh-medal" data-medal="silver">{simCareerHonors.silverCount} Silver</span>{/if}
            {#if simCareerHonors.bronzeCount > 0}<span class="sh-medal" data-medal="bronze">{simCareerHonors.bronzeCount} Bronze</span>{/if}
            {#if simCareerHonors.careerScore > 0}
              <span class="sh-score">{simCareerHonors.careerScore} pts</span>
            {:else}
              <span class="muted">No drills cleared yet — launch from Engineering Sim Bay during transit</span>
            {/if}
          </p>
        </section>
      {/if}
      {#if trackedQuest || completedQuestsCount > 0 || availableQuestsCount > 0}
        <section class="block quest-summary" class:mastered={guidedTour?.allDone} aria-label="guided quest progress">
          <div class="qsum-head">
            <h3>
              Guided Quests
              {#if guidedTour}
                <span class="qsum-tour-badge" class:mastered={guidedTour.allDone}>
                  {guidedTour.allDone
                    ? `Corridor Captain (${guidedTour.completed}/${guidedTour.total})`
                    : `Tour ${guidedTour.completed}/${guidedTour.total}`}
                </span>
              {/if}
            </h3>
            <button type="button" class="qlog-btn" onclick={() => app.quests?.openLog()}>
              Open Quest Log
            </button>
          </div>
          {#if guidedRoadmap.length > 0}
            <div class="qsum-roadmap" role="group" aria-label="guided corridor tour steps">
              {#each guidedRoadmap as step (step.key)}
                {@const isStepRecover =
                  trackedRecoverRigFirst && step.status === "active" && step.key === trackedQuest?.key}
                {@const badge =
                  step.status === "completed"
                    ? "✓"
                    : step.status === "active"
                      ? isStepRecover
                        ? "!"
                        : step.readyToTurnIn
                          ? "?"
                          : "▸"
                      : step.status === "available"
                        ? "!"
                        : "○"}
                {@const tip = `Step ${step.step}/7 · ${step.shortLabel} · ${step.giverLabel} (${step.giverRoomName})`}
                {#if step.status === "active" || step.status === "available"}
                  <button
                    type="button"
                    class="qsum-step"
                    class:current={step.status === "active"}
                    class:recover={isStepRecover}
                    class:avail={step.status === "available"}
                    title={`${tip} — click to open dialog`}
                    onclick={() => app.quests?.openQuestDialog(step.key)}
                  >
                    {badge} {step.step}. {step.shortLabel}
                  </button>
                {:else if step.status === "completed"}
                  <button
                    type="button"
                    class="qsum-step done"
                    title={`${tip} — click to view in Completed log`}
                    onclick={() => app.quests?.openLog("completed")}
                  >
                    {badge} {step.step}. {step.shortLabel}
                  </button>
                {:else}
                  <span
                    class="qsum-step upcoming"
                    title={tip}
                  >
                    {badge} {step.step}. {step.shortLabel}
                  </span>
                {/if}
              {/each}
            </div>
          {/if}
          {#if trackedQuest}
            <div class="qsum-line">
              <strong class="qsum-title">{trackedQuest.title}</strong>
              {#if trackedStepNo > 0}
                <span class="qsum-step-badge">Step {trackedStepNo}/7</span>
              {/if}
              {#if trackedQuest.checkpoints.length > 0}
                <span class="qsum-prog">({trackedDoneCount}/{trackedQuest.checkpoints.length})</span>
              {/if}
            </div>
            {#if trackedQuest.nextStep}
              <p class="qsum-next">{trackedQuest.nextStep}</p>
            {/if}
            {#if holdReadiness}
              <div
                class="qsum-readiness"
                class:ready={holdReadiness.ready}
                class:recover={holdReadiness.tag === "[RECOVER RIG FIRST]"}
                aria-label="sheet quest hold readiness"
              >
                <strong>{holdReadiness.tag}</strong> {holdReadiness.text}
              </div>
            {/if}
            {#if trackedPreflight && trackedDest}
              <div class="qsum-readiness" class:ready={trackedPreflightReady} aria-label="sheet quest sailing preflight">
                <strong>{trackedPreflightReady ? "[PRE-FLIGHT OK]" : "[CHECK BEFORE UNDOCK]"}</strong>
                {trackedFuelOk ? " ✓" : " ✗"} Propellant {#if trackedRoute && trackedRoute.needFuelT > 0}{trackedPreflight.propellantTonnes}/{trackedRoute.needFuelT}t{#if !trackedFuelOk}{" "}(+{trackedRoute.needFuelT - trackedPreflight.propellantTonnes}t){/if}{:else}{trackedPreflight.propellantTonnes}t{/if} ·
                {trackedProvOk ? " ✓" : " ✗"} Provisions {#if trackedRoute && trackedRoute.needStoresD > 0}{trackedPreflight.provisionsDays}/{trackedRoute.needStoresD}d{#if !trackedProvOk}{" "}(+{trackedRoute.needStoresD - trackedPreflight.provisionsDays}d){/if}{:else}{trackedPreflight.provisionsDays}d{/if}{#if trackedPreflight.cargoRequired} · {trackedPreflight.cargoOk ? "✓" : "✗"} {trackedPreflight.cargoLabel} {trackedPreflight.cargoQty}/{trackedPreflight.cargoTarget}{/if} → {trackedDest.portLabel}{#if trackedRoute?.realEta}{" "}· {trackedRoute.realEta}{#if trackedRoute.transitDays}{" "}(~{trackedRoute.transitDays}d){/if}{/if}{#if trackedRoute?.cargoPayout}{" "}· Cargo ~{Math.floor(trackedRoute.cargoPayout.estGrossMinor / 100)}cr{/if}{#if trackedRestockNeed}{" "}· {app.tacsim?.isAboardShip && !app.tacsim?.ambient?.settledPad ? `Step ashore (+ship/leave) → ${trackedRestockNeed.roomName}` : `Restock ${trackedRestockNeed.commoditySlug} at ${trackedRestockNeed.roomName}`}{/if}
              </div>
            {/if}
            {#if liveStowage}
              <p class="qsum-hold" aria-label="sheet ship hold summary">
                Ship Hold: {(Math.max(0, liveStowage.cargoKg) / 1000).toFixed(1)}t cargo · {Math.floor(Math.max(0, liveStowage.propellantKg) / 1000)}t propellant · {Math.max(0, Math.floor(liveStowage.provisionsCrewDays))}d provisions
              </p>
            {/if}
            {#if trackedRecoverRigFirst || trackedQuest.canFinishNow || suggestedAction || otherReadyHere.length > 0 || availableQuestsCount > 0}
              <div class="qsum-actions">
                {#if trackedQuest.canFinishNow && !trackedRecoverRigFirst}
                  <button
                    type="button"
                    class="qsum-action-btn ready"
                    onclick={() => app.quests?.openQuestDialog(trackedQuest.key)}
                  >
                    [?] Ready to turn in here
                  </button>
                {:else if suggestedAction}
                  {@const sugCmd = suggestedAction.command.trim()}
                  <button
                    type="button"
                    class="qsum-action-btn step"
                    class:recover={trackedRecoverRigFirst}
                    title={`Prefill ${sugCmd}`}
                    onclick={() => app.focusComposer?.(suggestedAction.command)}
                  >
                    Next: {suggestedAction.label}{suggestedAction.label.includes(sugCmd) ? "" : ` (${sugCmd})`}
                  </button>
                {:else if trackedRecoverRigFirst}
                  <button
                    type="button"
                    class="qsum-action-btn recover"
                    title="Prefill +tv/1 recover go"
                    onclick={() => app.focusComposer?.("+tv/1 recover go")}
                  >
                    Next: Recover Rig (+tv/1 recover go)
                  </button>
                {/if}
                {#if otherReadyHere.length === 1}
                  <button
                    type="button"
                    class="qsum-action-btn ready"
                    onclick={() => app.quests?.openQuestDialog(otherReadyHere[0]!.key)}
                  >
                    [?] Ready to turn in: {otherReadyHere[0]!.title}
                  </button>
                {:else if otherReadyHere.length > 1}
                  <button
                    type="button"
                    class="qsum-action-btn ready"
                    onclick={() => app.quests?.openLog("active")}
                  >
                    [?] {otherReadyHere.length} ready to turn in here
                  </button>
                {/if}
                {#if availableQuestsCount > 0}
                  <button
                    type="button"
                    class="qsum-action-btn offer"
                    onclick={() =>
                      availableQuestsCount === 1 && topOffer
                        ? app.quests?.openQuestDialog(topOffer.key)
                        : app.quests?.openLog("available")}
                  >
                    [!] {availableQuestsCount} quest offer{availableQuestsCount === 1 ? "" : "s"} here
                  </button>
                {/if}
              </div>
            {/if}
          {:else if topOffer}
            <div class="qsum-actions">
              <button
                type="button"
                class="qsum-action-btn offer"
                onclick={() => app.quests?.openQuestDialog(topOffer.key)}
              >
                [!] {topOffer.giverName ? `${topOffer.giverName} offers: ` : ""}{topOffer.title}{availableQuestsCount > 1 ? ` (+${availableQuestsCount - 1} more)` : ""}{#if topOfferStepNo > 0}{" "}Step {topOfferStepNo}/7{/if}
              </button>
              {#if availableQuestsCount > 1}
                <button
                  type="button"
                  class="qlog-btn"
                  onclick={() => app.quests?.openLog("available")}
                >
                  All Offers ({availableQuestsCount})
                </button>
              {/if}
            </div>
          {:else if nextGuidedOffer}
            <p class="qsum-next">
              <strong>Next Guided ({nextGuidedOffer.step}/7):</strong> {nextGuidedOffer.shortLabel} — speak with <strong>{nextGuidedOffer.giverLabel}</strong> ({nextGuidedOffer.giverRoomName})
            </p>
            {#if nextOfferPreflight && nextOfferDest}
              <div
                class="qsum-readiness"
                class:ready={nextOfferPreflightReady}
                aria-label="sheet next guided sailing preflight"
              >
                <strong>{nextOfferPreflightReady ? "[PRE-FLIGHT OK]" : "[CHECK BEFORE UNDOCK]"}</strong>
                {nextOfferFuelOk ? " ✓" : " ✗"} Propellant {#if nextOfferRoute && nextOfferRoute.needFuelT > 0}{nextOfferPreflight.propellantTonnes}/{nextOfferRoute.needFuelT}t{#if !nextOfferFuelOk}{" "}(+{nextOfferRoute.needFuelT - nextOfferPreflight.propellantTonnes}t){/if}{:else}{nextOfferPreflight.propellantTonnes}t{/if} ·
                {nextOfferProvOk ? " ✓" : " ✗"} Provisions {#if nextOfferRoute && nextOfferRoute.needStoresD > 0}{nextOfferPreflight.provisionsDays}/{nextOfferRoute.needStoresD}d{#if !nextOfferProvOk}{" "}(+{nextOfferRoute.needStoresD - nextOfferPreflight.provisionsDays}d){/if}{:else}{nextOfferPreflight.provisionsDays}d{/if} → {nextOfferDest.portLabel}{#if nextOfferRoute?.realEta}{" "}· {nextOfferRoute.realEta}{#if nextOfferRoute.transitDays}{" "}(~{nextOfferRoute.transitDays}d){/if}{/if}{#if nextOfferRoute?.cargoPayout}{" "}· Cargo ~{Math.floor(nextOfferRoute.cargoPayout.estGrossMinor / 100)}cr{/if}{#if nextOfferRestockNeed}{" "}· {app.tacsim?.isAboardShip && !app.tacsim?.ambient?.settledPad ? `Step ashore (+ship/leave) → ${nextOfferRestockNeed.roomName}` : `Restock ${nextOfferRestockNeed.commoditySlug} at ${nextOfferRestockNeed.roomName}`}{/if}
              </div>
            {/if}
            {#if (nextOfferDest && !aboardSailBlocked) || (nextOfferRestockNeed && app.tacsim?.isAboardShip && !app.tacsim?.ambient?.settledPad && !aboardAshoreBlocked)}
              <div class="qsum-actions">
                {#if nextOfferRestockNeed && app.tacsim?.isAboardShip && !app.tacsim?.ambient?.settledPad && !aboardAshoreBlocked}
                  <button
                    type="button"
                    class="qsum-action-btn step"
                    onclick={() => app.focusComposer?.("+ship/leave")}
                  >
                    Step Ashore (+ship/leave)
                  </button>
                {/if}
                {#if nextOfferDest && !aboardSailBlocked}
                  <button
                    type="button"
                    class="qsum-action-btn step"
                    onclick={() => app.focusComposer?.(`+ship/plan ${nextOfferDest.portId}`)}
                  >
                    Sail → {nextOfferDest.portLabel} (+ship/plan {nextOfferDest.portId})
                  </button>
                {/if}
              </div>
            {/if}
          {:else if guidedTour?.allDone && !(app.tacsim?.isAboardShip && aboardAshoreBlocked)}
            <div class="qsum-actions">
              <button
                type="button"
                class="qsum-action-btn ready"
                onclick={() => app.focusComposer?.("+market/jobs")}
              >
                Jobs Board (+market/jobs)
              </button>
            </div>
          {/if}
          {#if completedQuestsCount > 0}
            <p class="qsum-done">Completed: {completedQuestsCount}</p>
          {/if}
        </section>
      {/if}
      {#each schema.sections as section (section.id)}
        {@const kind = layoutKind(section.layout)}
        {@const fields = visibleFields(sheet.data, section)}
        {#if kind === "tracks"}
          {#each fields as field (field.id)}
            {#if field.ty.kind === "track"}
              <section class="block">
                <h3>{field.label}</h3>
                {@render trackRow(trackCells(sheet.data[field.id]), field.ty.levels)}
              </section>
            {/if}
          {/each}
        {:else if kind === "map"}
          {#if fields.length > 0}
            <section class="block">
              <h3>{section.label}</h3>
              {#each fields as field (field.id)}
                {#if field.ty.kind === "map"}
                  {@const entries = mapEntries(sheet.data, field)}
                  <div class="mapfield">
                    {#if fields.length > 1}<h4>{field.label}</h4>{/if}
                    {#if entries.length === 0}
                      <p class="muted small">None.</p>
                    {:else}
                      {#each entries as entry (entry.key)}
                        <div class="row maprow">
                          <span class="flabel">{entry.key}</span>
                          {@render typedValue(field.ty.value, entry.value)}
                        </div>
                      {/each}
                    {/if}
                  </div>
                {/if}
              {/each}
            </section>
          {/if}
        {:else if fields.length > 0}
          <section class="block">
            <h3>{section.label}</h3>
            <div class="fields" class:gridlayout={kind === "grid"}>
              {#each fields as field (field.id)}
                <div class="row">
                  <span class="flabel">
                    {field.label}
                    {#if field.staff_only}<span class="staffbadge" title="Staff-only field">★</span>{/if}
                  </span>
                  {@render typedValue(field.ty, sheet.data[field.id])}
                </div>
                {#if field.ty.kind === "list" && listItems(sheet.data, field).length > 0 && field.ty.of.kind !== "text"}
                  <!-- non-text list elements (none in the current schema, but
                       kept generic): fall back to the raw JSON rather than
                       silently dropping data. -->
                  <div class="row sub muted small">{JSON.stringify(listItems(sheet.data, field))}</div>
                {/if}
              {/each}
            </div>
          </section>
        {/if}
      {/each}
    </div>
  {/if}
</div>

<style>
  .sheet {
    height: 100%;
    overflow-y: auto;
    padding: 0.6rem 0.75rem 1rem;
    font-size: 0.85rem;
    display: flex;
    flex-direction: column;
    gap: 0.6rem;
  }

  .empty {
    padding: 0.5rem 0.1rem;
  }

  .loading {
    padding: 0.5rem 0.1rem;
  }

  .muted {
    color: var(--fg-muted);
  }

  .small {
    font-size: 0.78rem;
  }

  .linklike {
    background: none;
    border: none;
    color: var(--accent);
    cursor: pointer;
    font: inherit;
    padding: 0;
    text-decoration: underline;
  }

  .head {
    display: flex;
    align-items: center;
    gap: 0.5rem;
  }

  .grow {
    flex: 1;
  }

  .approval {
    display: inline-flex;
    align-items: center;
    border-radius: 999px;
    padding: 0.1rem 0.6rem;
    font-size: 0.72rem;
    font-weight: 600;
    text-transform: capitalize;
    border: 1px solid var(--border);
    color: var(--fg-muted);
  }

  .approval[data-kind="approved"] {
    color: var(--success);
    border-color: var(--success);
  }

  .approval[data-kind="pending"] {
    color: var(--warn);
    border-color: var(--warn);
  }

  .refresh {
    background: none;
    border: 1px solid var(--border);
    border-radius: 6px;
    color: var(--fg-muted);
    cursor: pointer;
    font-size: 0.9rem;
    line-height: 1;
    padding: 0.15rem 0.45rem;
  }

  .refresh:hover {
    color: var(--fg);
  }

  .sections {
    display: flex;
    flex-direction: column;
    gap: 0.7rem;
  }

  .block h3 {
    margin: 0 0 0.35rem;
    font-size: 0.78rem;
    letter-spacing: 0.03em;
    text-transform: uppercase;
    color: var(--fg-muted);
  }

  .mapfield h4 {
    margin: 0.3rem 0 0.2rem;
    font-size: 0.78rem;
    color: var(--fg-muted);
    font-weight: 600;
  }

  .fields {
    display: flex;
    flex-direction: column;
    gap: 0.3rem;
  }

  .fields.gridlayout {
    display: grid;
    grid-template-columns: repeat(2, 1fr);
    column-gap: 0.75rem;
    row-gap: 0.3rem;
  }

  .row {
    display: flex;
    align-items: baseline;
    justify-content: space-between;
    gap: 0.5rem;
  }

  .row.sub {
    justify-content: flex-start;
  }

  .maprow {
    padding: 0.1rem 0;
    border-bottom: 1px solid var(--border);
  }

  .flabel {
    color: var(--fg);
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .staffbadge {
    color: var(--warn);
    margin-left: 0.25rem;
    font-size: 0.7rem;
  }

  .text {
    color: var(--fg);
    text-align: right;
    overflow-wrap: anywhere;
  }

  .pips {
    display: inline-flex;
    align-items: center;
    gap: 0.05rem;
    white-space: nowrap;
  }

  .pip {
    color: var(--fg-faint);
    font-size: 0.85rem;
    line-height: 1;
  }

  .pip.filled {
    color: var(--accent);
  }

  .pipnum {
    color: var(--fg-muted);
    font-size: 0.7rem;
    margin-left: 0.3rem;
  }

  .numbar {
    display: inline-flex;
    align-items: center;
    gap: 0.4rem;
  }

  .numval {
    color: var(--fg);
    font-variant-numeric: tabular-nums;
  }

  .nummax {
    color: var(--fg-faint);
  }

  .bar {
    display: inline-block;
    width: 4.5rem;
    height: 0.4rem;
    border-radius: 999px;
    background: var(--bg-input);
    overflow: hidden;
  }

  .barfill {
    display: block;
    height: 100%;
    background: var(--accent);
  }

  .taglist {
    display: flex;
    flex-wrap: wrap;
    gap: 0.25rem;
    justify-content: flex-end;
  }

  .chip {
    background: var(--bg-input);
    border: 1px solid var(--border);
    border-radius: 999px;
    padding: 0 0.45rem;
    font-size: 0.75rem;
    color: var(--fg-muted);
  }

  .track {
    display: flex;
    align-items: center;
    gap: 0.5rem;
    flex-wrap: wrap;
  }

  .boxes {
    display: inline-flex;
    gap: 0.15rem;
  }

  .box {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    width: 1.1rem;
    height: 1.1rem;
    border: 1px solid var(--border);
    border-radius: 3px;
    font-size: 0.68rem;
    font-weight: 700;
    color: var(--fg-muted);
  }

  .box.filled {
    border-color: var(--error);
    color: var(--error);
  }

  .tracklevel {
    font-size: 0.75rem;
  }

  .quest-summary {
    border-color: rgba(212, 166, 74, 0.65);
    background: rgba(212, 166, 74, 0.08);
  }

  .qsum-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.5rem;
    margin-bottom: 0.25rem;
  }

  .qsum-head h3 {
    margin: 0;
    color: #ffd84d;
  }

  .qlog-btn {
    border: 1px solid #d4a64a;
    border-radius: 4px;
    background: rgba(212, 166, 74, 0.2);
    color: #fef3c7;
    font: inherit;
    font-size: 0.72rem;
    font-weight: 600;
    padding: 0.1rem 0.45rem;
    cursor: pointer;
  }

  .qlog-btn:hover {
    background: rgba(212, 166, 74, 0.34);
  }

  .qsum-line {
    display: flex;
    align-items: baseline;
    flex-wrap: wrap;
    gap: 0.4rem;
    font-size: 0.8rem;
  }

  .qsum-title {
    color: #fde68a;
  }

  .qsum-step-badge {
    padding: 0.04rem 0.36rem;
    border-radius: 999px;
    border: 1px solid rgba(251, 191, 36, 0.55);
    background: rgba(212, 166, 74, 0.16);
    color: #fde68a;
    font-family: var(--font-mono);
    font-size: 0.66rem;
    font-weight: 700;
  }

  .qsum-prog {
    color: #93c5fd;
    font-family: var(--font-mono);
    font-size: 0.72rem;
  }

  .qsum-actions {
    display: flex;
    flex-wrap: wrap;
    gap: 0.3rem;
    margin-top: 0.3rem;
  }

  .qsum-action-btn {
    border: 1px solid #d4a64a;
    border-radius: 4px;
    background: rgba(212, 166, 74, 0.18);
    color: #fef3c7;
    font: inherit;
    font-size: 0.72rem;
    font-weight: 600;
    padding: 0.14rem 0.45rem;
    cursor: pointer;
    text-align: left;
  }

  .qsum-action-btn.ready {
    border-color: rgba(52, 211, 153, 0.75);
    background: rgba(16, 185, 129, 0.22);
    color: #a7f3d0;
  }

  .qsum-action-btn.ready:hover {
    background: rgba(16, 185, 129, 0.34);
  }

  .qsum-action-btn.offer:hover {
    background: rgba(212, 166, 74, 0.34);
  }

  .qsum-action-btn.step {
    border-color: rgba(125, 211, 252, 0.65);
    background: rgba(14, 116, 144, 0.22);
    color: #bae6fd;
  }

  .qsum-action-btn.step:hover {
    background: rgba(14, 116, 144, 0.36);
  }

  .qsum-action-btn.recover {
    border-color: #f87171;
    background: rgba(127, 29, 29, 0.42);
    color: #fecaca;
    font-weight: 700;
  }

  .qsum-action-btn.recover:hover {
    background: rgba(153, 27, 27, 0.56);
  }

  .qsum-next,
  .qsum-done {
    margin: 0.18rem 0 0;
    font-size: 0.75rem;
    color: var(--fg-muted);
  }

  .qsum-done {
    color: #86efac;
  }

  .qsum-readiness {
    margin-top: 0.25rem;
    padding: 0.16rem 0.42rem;
    border-radius: 4px;
    border: 1px solid rgba(251, 191, 36, 0.45);
    background: rgba(212, 166, 74, 0.12);
    color: #fde68a;
    font-family: var(--font-mono);
    font-size: 0.72rem;
  }

  .qsum-readiness.ready {
    border-color: rgba(52, 211, 153, 0.55);
    background: rgba(16, 185, 129, 0.14);
    color: #a7f3d0;
  }

  .qsum-readiness.recover {
    border-color: rgba(248, 113, 113, 0.65);
    background: rgba(239, 68, 68, 0.16);
    color: #fecaca;
  }

  .qsum-hold {
    margin: 0.22rem 0 0;
    font-family: var(--font-mono);
    font-size: 0.7rem;
    color: var(--fg-muted);
  }

  .quest-summary.mastered {
    border-color: rgba(52, 211, 153, 0.7);
    background: linear-gradient(90deg, rgba(16, 185, 129, 0.14), rgba(212, 166, 74, 0.1));
  }

  .qsum-tour-badge {
    margin-left: 0.45rem;
    padding: 0.06rem 0.4rem;
    border-radius: 999px;
    border: 1px solid rgba(251, 191, 36, 0.65);
    background: rgba(212, 166, 74, 0.2);
    color: #fde68a;
    font-family: var(--font-mono);
    font-size: 0.68rem;
    font-weight: 700;
    vertical-align: middle;
  }

  .qsum-tour-badge.mastered {
    border-color: rgba(52, 211, 153, 0.75);
    background: rgba(16, 185, 129, 0.22);
    color: #a7f3d0;
  }

  .qsum-roadmap {
    display: flex;
    flex-wrap: wrap;
    gap: 0.25rem;
    margin: 0.25rem 0 0.35rem;
  }

  .qsum-step {
    display: inline-flex;
    align-items: center;
    padding: 0.1rem 0.38rem;
    border-radius: 4px;
    border: 1px solid rgba(148, 163, 184, 0.28);
    background: rgba(15, 23, 42, 0.55);
    color: var(--fg-muted);
    font: inherit;
    font-size: 0.69rem;
    line-height: 1.2;
  }

  button.qsum-step {
    cursor: pointer;
  }

  .qsum-step.done {
    border-color: rgba(52, 211, 153, 0.55);
    background: rgba(16, 185, 129, 0.14);
    color: #6ee7b7;
  }

  .qsum-step.current,
  .qsum-step.avail {
    border-color: rgba(251, 191, 36, 0.75);
    background: rgba(212, 166, 74, 0.22);
    color: #fde68a;
    font-weight: 700;
  }

  .qsum-step.recover {
    border-color: rgba(248, 113, 113, 0.8);
    background: rgba(127, 29, 29, 0.42);
    color: #fecaca;
    font-weight: 700;
  }

  .qsum-step.upcoming {
    opacity: 0.68;
  }

  .vessel-corridor {
    border: 1px solid rgba(56, 189, 248, 0.45);
    background: rgba(12, 34, 54, 0.45);
    border-radius: 6px;
    padding: 0.45rem 0.65rem;
  }

  .vessel-corridor.ready {
    border-color: rgba(52, 211, 153, 0.55);
    background: rgba(10, 44, 34, 0.45);
  }

  .vessel-corridor.warn {
    border-color: rgba(251, 191, 36, 0.58);
    background: rgba(54, 36, 10, 0.48);
  }

  .vc-head {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 0.35rem;
  }

  .vc-badge {
    display: inline-block;
    margin-left: 0.4rem;
    padding: 0.05rem 0.38rem;
    border-radius: 4px;
    font-size: 0.64rem;
    font-weight: 800;
    text-transform: uppercase;
    letter-spacing: 0.04em;
    background: #38bdf8;
    color: #082f49;
  }

  .vessel-corridor.ready .vc-badge {
    background: #34d399;
    color: #052e16;
  }

  .vessel-corridor.warn .vc-badge {
    background: #fbbf24;
    color: #451a03;
  }

  .vc-vitals {
    font-family: var(--font-mono);
    font-size: 0.72rem;
    color: var(--fg-muted);
  }

  .vc-line {
    margin: 0.28rem 0 0;
    font-family: var(--font-mono);
    font-size: 0.74rem;
  }

  .vc-payout {
    color: #fde68a;
    font-weight: 600;
  }

  .sim-honors {
    border: 1px solid rgba(251, 191, 36, 0.42);
    background: rgba(34, 24, 10, 0.42);
    border-radius: 6px;
    padding: 0.45rem 0.65rem;
  }

  .sim-honors.all-ace {
    border-color: rgba(56, 189, 248, 0.65);
    background: rgba(10, 36, 54, 0.5);
  }

  .sh-head {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 0.35rem;
  }

  .sh-badge {
    display: inline-block;
    margin-left: 0.4rem;
    padding: 0.05rem 0.38rem;
    border-radius: 4px;
    font-size: 0.64rem;
    font-weight: 800;
    text-transform: uppercase;
    letter-spacing: 0.04em;
    background: #fbbf24;
    color: #451a03;
  }

  .sim-honors.all-ace .sh-badge {
    background: #38bdf8;
    color: #082f49;
  }

  .sh-line {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.32rem;
    margin: 0.28rem 0 0;
    font-family: var(--font-mono);
    font-size: 0.72rem;
  }

  .sh-medal {
    padding: 0.04rem 0.34rem;
    border-radius: 3px;
    font-weight: 800;
    border: 1px solid rgba(229, 154, 92, 0.55);
    color: #f6c496;
    background: rgba(74, 42, 16, 0.72);
  }

  .sh-medal[data-medal="silver"] {
    border-color: rgba(203, 213, 225, 0.65);
    color: #e2e8f0;
    background: rgba(51, 65, 85, 0.78);
  }

  .sh-medal[data-medal="gold"] {
    border-color: rgba(251, 191, 36, 0.75);
    color: #fde047;
    background: rgba(84, 58, 10, 0.82);
  }

  .sh-medal[data-medal="ace"] {
    border-color: rgba(56, 189, 248, 0.85);
    color: #7dd3fc;
    background: rgba(12, 64, 92, 0.86);
  }

  .sh-score {
    color: #6ee7b7;
    font-weight: 700;
  }
</style>
