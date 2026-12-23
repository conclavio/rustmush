<script lang="ts">
  // 3D Station & Ship Interior Viewport + Contextual Quick Actions (`SceneScreen.svelte`).
  // Toggleable 3D split above `Scrollback`; when seated at the Bridge Helm, hands off
  // seamlessly into `PictureView.svelte` (`mush-pixel-wasm` SpaceCockpit & 60 Hz Docking).

  import { untrack } from "svelte";
  import type { GameApp } from "$lib/game.svelte";
  import { dialogIsOpen, isInteractiveControl, isTextField } from "$lib/keys";
  import { PICTURE_PREF_KEY } from "$lib/picture";
  import { storageGet, storageSet } from "$lib/storage";
  import { tacsimAudio } from "$lib/tacsim/audio";
  import {
    GUIDED_TOUR_KEYS,
    evaluateRefitHoldReadiness,
    evaluateSailingPreflightReadiness,
    preflightTag,
    extractActiveDestinationPort,
    extractActiveTradeNeed,
    extractQuestSuggestedAction,
    findAllSecondaryReadyTurnIns,
    formatQuestHoldReadinessSummary,
    guidedStepNumber,
    inferStationPortFromRoomEntry,
    needsOriginPortProcurement,
    needsSurfaceExpeditionBoarding,
    resolveNextGuidedOfferDestination,
    resolveOriginPortRestockNeed,
    resolveQuestShipTargetCompartment,
    resolveStowageObjectiveRoom,
  } from "$lib/stores/quests.svelte";
  import {
    findShipExitPath,
    normalizePortVenueTarget,
    resolveLocalStationQuestTarget,
    type DockedStepAshoreReason,
    type QuickActionQuestContext,
  } from "$lib/tacsim/spatial";
  import {
    buildAttitudeSlewCommand,
    buildAutopilotCommand,
    buildLaserModeToggleCommand,
    buildMineContestCommand,
    buildMineDronesCommand,
    buildMineLaserCommand,
    buildMineStakeCommand,
    buildMountPrimaryCommand,
    buildProgradeSlewCommand,
    buildRollManeuverCommand,
    buildSalvageTowCommand,
    buildSpaceDoctrinePresetCommands,
    buildSpaceManeuverCommand,
    buildTorpedoSalvoCommand,
    classifyProgradeAlignment,
    classifySpinalAlignment,
    computeProgradeAngleDeg,
    computeMountCooldownPct,
    computeMountMagazinePct,
    computeOrbitalMiningCollarState,
    computeOrbitalRadarPlot,
    describeSpaceStrikeBand,
    evaluateSpaceAlphaStrike,
    evaluateSpaceBandDiagram,
    evaluateSpaceBurnEndurance,
    evaluateSpaceCenterReticle,
    evaluateSpaceCombatAlerts,
    evaluateSpaceEmconAdvisory,
    evaluateSpaceEngagementSolution,
    evaluateSpaceEngineeringState,
    formatPicketBanner,
    picketOrderBlock,
    evaluateSpaceInterceptAdvisory,
    evaluateSpaceShipVitals,
    evaluateOrbitalDroneBayGuard,
    evaluateOrbitalExtractionTelemetry,
    evaluateOrbitalRockAssayValueMinor,
    extractOrbitalClusterRocks,
    extractOrbitalHolotankSummary,
    filterOrbitalContacts,
    formatClosingSpeedBadge,
    formatAltitudeDeltaBadge,
    formatClosureEtaBadge,
    formatOrbitalRockReservesShort,
    formatSpaceEngagementReport,
    formatContactBurnBadge,
    formatHeldLockSummary,
    formatMountAtLockEffect,
    formatMountMeta,
    formatMountStateLabel,
    formatNearestCanopyBodyBadge,
    formatSpaceAttitudeBadge,
    formatSpaceMiningTelemetryBadge,
    isSpaceDockingActive,
    isSpaceHullDisabled,
    nextSpaceEmconPosture,
    orbitalTargetCommand,
    pickBestBallisticFlightMs,
    pickBestReadySpaceMountId,
    pickNearestDerelictOrbitalContact,
    isOrbitalRockBloomRisk,
    isOrbitalRockFamilyDepleted,
    pickNearestHostileOrbitalContact,
    pickNextOrbitalRock,
    pickNextOrbitalTarget,
    rankOrbitalClusterAssays,
    resolveCollectorDroneLaunchCount,
    resolveSpaceBridgeHotkey,
    sortOrbitalContacts,
    spaceSeatHasChannel,
    spaceSeatMaySend,
    summarizeCombinedTorpedoThreat,
    summarizeSpaceCombatEvents,
    summarizeBeamReadiness,
    summarizeLaserPosture,
    summarizePointDefenseInventory,
    summarizeSpaceCombatReadiness,
    summarizeSpaceForces,
    summarizeSpinalInventory,
    summarizeTorpedoInventory,
    type OrbitalContactFilter,
    type OrbitalContactSort,
    type SpaceLockGuidance,
    type SpaceManeuver,
    type SpaceSubsystemDamageItem,
  } from "$lib/tacsim/space-fire";
  import { parseAccountStandingLines } from "$lib/tacsim/economy";
  import {
    bulletinSaleValueMinor,
    classifyFlipBurnPhase,
    computeCorridorLightLagSeconds,
    computeFlipBurnCountdown,
    estimateDestinationCargoPayout,
    evaluateOrbitalOreHoldReturn,
    formatLightLagText,
    formatRealTransitDuration,
    formatVoyageRealCountdown,
    getSpectralOreFamilyOptions,
    resolveSpectralOreMarket,
    resolveWashFamilyOreMarket,
    summarizeShipSimCareer,
  } from "$lib/tacsim/trade";
  import { TacsimStage3D, type WorldInteractable3D } from "$lib/tacsim/stage3d";
  import PictureView from "./PictureView.svelte";
  import TacsimMinimap from "./TacsimMinimap.svelte";
  import LazyPanel from "./LazyPanel.svelte";
  import SecondPressLine from "./SecondPressLine.svelte";
  import { secondPress } from "$lib/tacsim/secondPress.svelte";
  import ContextActionBar, {
    type ActionBarContext,
    type ContextActionSlot,
  } from "./ContextActionBar.svelte";

  let { app, onCmd }: { app: GameApp; onCmd: (cmd: string) => void } = $props();

  let canvasEl: HTMLCanvasElement | undefined = $state();
  let wrapEl: HTMLDivElement | undefined = $state();
  let stage = $state.raw<TacsimStage3D | null>(null);
  let resizing = $state(false);
  let tacticalExpanded = $state(false);
  let showSpaceKeys = $state(false);
  let arrivalWelcomeDismissed = $state(false);
  let bridgeHoloZoom = $state<0 | 1 | 2>(0);
  let lastCycledOrbitalId = $state<string | null>(null);
  let nowMs = $state(Date.now());
  let dragStartY = 0;
  let dragStartH = 380;

  $effect(() => {
    const active = app.tacsim.trade.voyage !== null || app.tacsim.departureStartedAtMs !== null;
    if (!active) return;
    nowMs = Date.now();
    const id = setInterval(() => {
      nowMs = Date.now();
    }, 1000);
    return () => clearInterval(id);
  });

  function sendTacCmd(cmd: string): void {
    tacsimAudio.playForCommand(cmd);
    onCmd(cmd);
  }

  function handleAction(act: string): void {
    stage?.notifyExplicitCommandSent();
    if (act === "ui:goto_bridge") {
      const fromComp = app.tacsim.physicalLocationKey ?? app.tacsim.serverShipCompartment ?? "airlock";
      const hops = findShipExitPath(app.tacsim.shipTemplate, fromComp, "bridge");
      onCmd(hops[0]?.command ?? "bridge");
      return;
    }
    if (act === "ui:goto_engineering") {
      if (app.tacsim.seatedAtBridgeHelm) {
        app.tacsim.standFromBridgeHelm();
      }
      if (app.tacsim.orbitalCruiseView) {
        app.tacsim.setOrbitalCruiseView(false);
      }
      const fromComp = app.tacsim.physicalLocationKey ?? app.tacsim.serverShipCompartment ?? "bridge";
      if (fromComp === "engineering") {
        app.tacsim.openModal("sim");
        return;
      }
      const hops = findShipExitPath(app.tacsim.shipTemplate, fromComp, "engineering");
      onCmd(hops[0]?.command ?? "engineering");
      return;
    }
    if (act.startsWith("ui:") || act === "seat:helm") {
      if (act === "ui:sit_helm" || act === "seat:helm") {
        // Ensure PictureView renders immediately on helm handoff
        if (storageGet(PICTURE_PREF_KEY) !== "on") {
          storageSet(PICTURE_PREF_KEY, "on");
        }
      }
      app.tacsim.executeUiOrMushAction(act);
    } else {
      if (act.trim().toLowerCase() === "+ship/leave") {
        app.tacsim.dismissRecentArrival();
      }
      onCmd(act);
    }
  }

  function handleInteractable(wi: WorldInteractable3D): void {
    switch (wi.kind) {
      case "npc":
        stage?.triggerPlayerEmote("wave", 1.8);
        if (wi.npcMeta) {
          const qm =
            wi.npcMeta.questMarker ??
            (app.quests.prioritizedRoomMarkers ?? app.quests.roomMarkers).find(
              (m) => m.npcId === wi.npcMeta?.id,
            ) ??
            null;
          if (qm && (qm.marker === "available" || qm.marker === "turn_in")) {
            app.quests.openNpcDialog(wi.npcMeta.id);
          } else {
            app.tacsim.openNpcModal(wi.npcMeta);
          }
        }
        break;
      case "plaque":
        stage?.triggerPlayerEmote("interact", 1.5);
        app.tacsim.openDetailModal(
          wi.title.toUpperCase(),
          wi.detailBody || "Inspecting...",
          wi.actionOrKey,
        );
        break;
      case "helm_seat":
        handleAction("ui:sit_helm");
        break;
      default:
        stage?.triggerPlayerEmote("interact", 1.5);
        handleAction(wi.actionOrKey);
        break;
    }
  }

  // Mount / teardown Three.js stage when the 3D walk or orbital cruise canvas is active
  $effect(() => {
    const c = canvasEl;
    if (!c || !app.tacsim.view3dOpen || showBridgeVisor) {
      return;
    }
    const inst = new TacsimStage3D(c, {
      onSendCommand: (cmd) => onCmd(cmd),
      onInteractableTriggered: handleInteractable,
      onFocusedPromptChanged: (p) => {
        app.tacsim.focusedPrompt = p;
      },
      onPhysicalLocationChanged: (loc) => {
        app.tacsim.physicalLocationKey = loc;
      },
      isUiBlockingInput: () =>
        app.tacsim.activeModal !== null ||
        app.quests.hasOpenOverlay ||
        app.requests.current !== null ||
        app.screens.helpOpen ||
        app.screens.paletteOpen,
    });
    stage = inst;

    const wrap = wrapEl;
    const ro =
      typeof ResizeObserver !== "undefined" && wrap
        ? new ResizeObserver((entries) => {
            const rect = entries[0]?.contentRect;
            if (rect) inst.resize(rect.width, rect.height);
          })
        : null;
    if (ro && wrap) ro.observe(wrap);
    if (wrap) {
      const initialHeight = untrack(() => app.tacsim.viewportHeightPx);
      inst.resize(wrap.clientWidth || 720, wrap.clientHeight || initialHeight);
    }

    return () => {
      ro?.disconnect();
      inst.dispose();
      stage = null;
      app.tacsim.focusedPrompt = null;
    };
  });

  // Resize the live stage in-place without tearing down WebGL state when viewport height changes
  $effect(() => {
    const s = stage;
    const h = app.tacsim.viewportHeightPx;
    const wrap = wrapEl;
    if (s && wrap) {
      s.resize(wrap.clientWidth || 720, h);
    }
  });

  // Push reactive room/pack/actor/stowage/holotank state into the live Three.js stage
  $effect(() => {
    const s = stage;
    const _rev = app.tacsim.packsRevision;
    void _rev;
    if (!s) return;
    s.syncWorldState({
      stationPack: app.tacsim.stationPack,
      shipTemplate: app.tacsim.shipTemplate,
      isAboardShip: app.tacsim.isAboardShip,
      serverStationRoomEntry: app.tacsim.serverStationRoomEntry,
      serverShipCompartment: app.tacsim.serverShipCompartment,
      roomRevision: app.tacsim.roomRevision,
      ambient: app.tacsim.ambient,
      berthDockedHulls: app.tacsim.berthDockedHulls,
      berthOwnHullName:
        app.tacsim.trade.berth?.ownHullName ?? app.tacsim.ambient.ownHullName,
      berthOwnHullDockedHere:
        app.tacsim.trade.berth?.ownHullDockedHere ?? app.tacsim.ambient.ownHullDockedHere,
      visibleActors: app.tacsim.visibleActors,
      actorSpeech: app.tacsim.actorSpeech,
      actorComposing: app.tacsim.actorComposing,
      selfAvatar: app.tacsim.selfAvatar,
      remoteAvatars: app.tacsim.remoteAvatars,
      roomMarkers: effectiveRoomMarkers,
      questRoomEntry: resolvedQuestStationTarget,
      questShipCompartment: resolvedQuestShipTarget,
      stowageCargoKg: app.tacsim.trade.stowage.cargoKg,
      holotankData: app.picture.spaceHolotankData,
      holotankLockSolution: spaceHullWrecked || dockingActive ? null : (spaceFireSolution?.kind ?? null),
      holotankLeadFlightMs: spaceHullWrecked || dockingActive ? null : orbitalLeadFlightMs,
      holotankHullWrecked: spaceHullWrecked,
      holotankDockingActive: dockingActive,
      voyageTransit: activeVoyage
        ? {
            origin: activeVoyage.origin ?? null,
            destination: activeVoyage.destination,
            progress01: Math.max(0, Math.min(1, (activeVoyage.progressPermille ?? 0) / 1000)),
          }
        : null,
      orbitalMode: {
        active: showOrbitalCruise3D,
        departureStartedAtMs: app.tacsim.departureStartedAtMs,
        destination: activeVoyage?.destination ?? null,
        progress01: Math.max(0, Math.min(1, (activeVoyage?.progressPermille ?? 0) / 1000)),
      },
    });
  });

  const resolvedQuestStationTarget = $derived.by((): string | null => {
    const quests = app.quests;
    const pack = app.tacsim.stationPack;
    if (!quests || !pack) return null;
    const liveStowage =
      app.tacsim.ambient?.ownStowage ??
      app.tacsim.ambient?.stowage ??
      (app.tacsim.trade?.hullId ? app.tacsim.trade.stowage : null);
    const currentEntry =
      (app.tacsim.view3dOpen ? app.tacsim.physicalLocationKey : null) ??
      app.tacsim.serverStationRoomEntry;
    const currentPort =
      inferStationPortFromRoomEntry(currentEntry) ??
      app.tacsim.ambient?.port ??
      app.tacsim.trade?.hullPort ??
      null;
    const rawTarget =
      resolveStowageObjectiveRoom(
        quests.active,
        quests.trackedKey,
        liveStowage,
        currentPort,
        !trackedQuest ? quests.nextGuidedOffer : null,
      ) ||
      trackedQuest?.nextRoomEntry ||
      trackedQuest?.checkpoints.find((c) => !c.checked && !c.liveReady && c.roomEntry)?.roomEntry ||
      (!trackedQuest ? quests.nextGuidedOffer?.giverRoomEntry : null) ||
      null;
    const resolved = resolveLocalStationQuestTarget(
      pack,
      rawTarget,
      needsOriginPortProcurement(quests.active, quests.trackedKey, liveStowage),
      needsSurfaceExpeditionBoarding(quests.active, quests.trackedKey, liveStowage, currentPort),
    );
    return resolved?.roomEntry ?? null;
  });

  const resolvedQuestShipTarget = $derived.by((): string | null => {
    const quests = app.quests;
    if (!quests || !app.tacsim.isAboardShip || app.tacsim.seatedAtBridgeHelm) return null;
    const settledPad = Boolean(app.tacsim.ambient?.settledPad);
    const dockedPortId =
      app.tacsim.ambient?.docked && !settledPad
        ? normalizePortVenueTarget(app.tacsim.ambient?.port ?? app.tacsim.trade?.hullPort)
        : null;
    const liveStowage =
      app.tacsim.ambient?.ownStowage ??
      app.tacsim.ambient?.stowage ??
      (app.tacsim.trade?.hullId ? app.tacsim.trade.stowage : null);
    return resolveQuestShipTargetCompartment(
      quests.active,
      quests.trackedKey,
      dockedPortId,
      settledPad,
      quests.nextGuidedOffer,
      liveStowage,
    );
  });

  function onResizeDown(ev: PointerEvent): void {
    ev.preventDefault();
    resizing = true;
    dragStartY = ev.clientY;
    dragStartH = app.tacsim.viewportHeightPx;
    (ev.currentTarget as HTMLElement | null)?.setPointerCapture?.(ev.pointerId);
  }

  function onResizeMove(ev: PointerEvent): void {
    if (!resizing) return;
    const next = Math.max(220, Math.min(680, Math.round(dragStartH + (ev.clientY - dragStartY))));
    app.tacsim.viewportHeightPx = next;
    if (stage && wrapEl) {
      stage.resize(wrapEl.clientWidth || 720, next);
    }
  }

  function onResizeUp(ev: PointerEvent): void {
    if (!resizing) return;
    resizing = false;
    (ev.currentTarget as HTMLElement | null)?.releasePointerCapture?.(ev.pointerId);
  }

  const trackedQuest = $derived(
    app.quests?.active.find((q) => q.key === app.quests?.trackedKey) ?? app.quests?.active[0] ?? null,
  );
  const trackedStepNo = $derived.by(() => {
    if (!trackedQuest) return 0;
    const idx = (GUIDED_TOUR_KEYS as readonly string[]).indexOf(trackedQuest.key);
    return idx >= 0 ? idx + 1 : 0;
  });
  const shipTargetDeckLabel = $derived.by((): string | null => {
    if (!app.tacsim.isAboardShip || !resolvedQuestShipTarget) return null;
    const curComp = (app.tacsim.serverShipCompartment || app.tacsim.physicalLocationKey || "").toLowerCase();
    const target = resolvedQuestShipTarget.toLowerCase();
    if (curComp === target) return null;
    if (target === "bridge") return "Bridge";
    if (target === "bay") return "Vehicle Bay";
    if (target === "airlock") return "Airlock";
    return null;
  });
  const questMining = $derived(app.quests?.surfaceMiningStatus ?? null);
  const PORT_LABELS: Record<string, string> = {
    ceres: "Ceres Freeport",
    stickney: "Stickney Yards",
    luna: "Aitken Highport",
    deimos: "Voltaire Anchorage",
    titan: "Ligeia Terminal",
    isidis: "Isidis Concession",
  };
  const questDest = $derived.by(() => {
    if (!app.quests) return null;
    const direct = extractActiveDestinationPort(app.quests.active, app.quests.trackedKey);
    if (direct) return direct;
    if (questMining?.mineDone) {
      const slug = inferStationPortFromRoomEntry(trackedQuest?.nextRoomEntry) ?? "ceres";
      return {
        questTitle: questMining.questTitle,
        portId: slug,
        portLabel: PORT_LABELS[slug] ?? "Ceres Freeport",
      };
    }
    return resolveNextGuidedOfferDestination(
      app.quests.nextGuidedOffer,
      app.tacsim.ambient?.port || app.tacsim.trade?.hullPort || app.tacsim.trade?.venueId || null,
    );
  });
  const trackedQuestStep = $derived.by((): number | null => {
    const key = trackedQuest?.key ?? app.quests?.nextGuidedOffer?.key ?? null;
    if (!key) return null;
    const idx = GUIDED_TOUR_KEYS.indexOf(key);
    return idx >= 0 ? idx + 1 : null;
  });
  const questStepTag = $derived(trackedQuestStep !== null ? ` [Step ${trackedQuestStep}/7]` : "");
  const inVehicleBay = $derived(
    app.tacsim.isAboardShip &&
      (app.tacsim.serverShipCompartment === "bay" || app.tacsim.physicalLocationKey === "bay"),
  );
  const roomOfferMarker = $derived(
    !trackedQuest
      ? ((app.quests?.prioritizedRoomMarkers ?? app.quests?.roomMarkers ?? []).find(
          (m) => m.marker === "turn_in" || m.marker === "available",
        ) ?? null)
      : null,
  );
  const roomOfferExtraCount = $derived(Math.max(0, (roomOfferMarker?.questCount ?? 1) - 1));
  const roomOfferStepNo = $derived(
    roomOfferMarker ? guidedStepNumber(roomOfferMarker.questKey) : null,
  );
  const nextGuidedOffer = $derived(
    !trackedQuest && !roomOfferMarker ? (app.quests?.nextGuidedOffer ?? null) : null,
  );
  const guidedTour = $derived(app.quests?.guidedTourProgress ?? null);
  const arrivalWelcomeOffer = $derived.by(
    (): { npcId: string; questKey: string; npcName: string } | null => {
      if (arrivalWelcomeDismissed || app.tacsim.isAboardShip || !app.quests) return null;
      const roomEntry =
        (app.tacsim.view3dOpen ? app.tacsim.physicalLocationKey : null) ??
        app.tacsim.serverStationRoomEntry;
      if (roomEntry !== "room.c03_arrivals") return null;
      if (app.quests.active.length > 0 || app.quests.completed.length > 0) return null;
      if (roomOfferMarker && roomOfferMarker.marker === "available") {
        return {
          npcId: roomOfferMarker.npcId,
          questKey: roomOfferMarker.questKey,
          npcName: roomOfferMarker.npcName,
        };
      }
      const avail = app.quests.available.find(
        (q) => Boolean(q.acceptCmd) || q.key.includes("guide_01"),
      );
      if (avail) {
        return {
          npcId: avail.giverId,
          questKey: avail.key,
          npcName: avail.giverName || "Maren Halvorsen",
        };
      }
      return null;
    },
  );
  const dockingActive = $derived(
    isSpaceDockingActive(app.picture?.spaceMode, app.picture?.spaceDockingData),
  );
  const spaceHullWrecked = $derived(isSpaceHullDisabled(app.tacsim.spaceFire));
  const activeVoyage = $derived(app.tacsim.trade.voyage);
  const isUnderWay = $derived(
    activeVoyage !== null ||
      (app.tacsim.isAboardShip && !app.tacsim.ambient.docked && !app.tacsim.ambient.settledPad),
  );
  const recentArrivalPort = $derived(
    app.tacsim.isAboardShip && !isUnderWay && !spaceHullWrecked && !dockingActive
      ? app.tacsim.recentArrivalPort
      : null,
  );
  const isDepartingStation = $derived(
    app.tacsim.departureStartedAtMs !== null && nowMs - app.tacsim.departureStartedAtMs < 10_500,
  );
  const voyageFlipPhase = $derived(
    classifyFlipBurnPhase(isDepartingStation, (activeVoyage?.progressPermille ?? 0) / 1000),
  );
  const isFinalApproach = $derived(voyageFlipPhase.phase === "approach");
  const showOrbitalCruise3D = $derived(
    app.tacsim.isAboardShip && app.tacsim.orbitalCruiseView && !dockingActive,
  );
  const showBridgeVisor = $derived(app.tacsim.seatedAtBridgeHelm && !showOrbitalCruise3D);
  const showBridgeHoloZoomToggle = $derived(
    app.tacsim.view3dOpen &&
      app.tacsim.isAboardShip &&
      !showBridgeVisor &&
      !showOrbitalCruise3D &&
      (app.tacsim.physicalLocationKey ?? app.tacsim.serverShipCompartment) === "bridge",
  );
  $effect(() => {
    if (!showBridgeHoloZoomToggle) {
      if (bridgeHoloZoom !== 0) bridgeHoloZoom = 0;
      stage?.setBridgeHoloZoomLevel(0);
      return;
    }
    stage?.setBridgeHoloZoomLevel(bridgeHoloZoom);
  });
  // The bare-key bridge orders are live while this strip is open: open it for a fight or on a press only.
  const showTacticalStrip = $derived(
    tacticalExpanded ||
      app.tacsim.spaceFire.mounts.length > 0 ||
      app.tacsim.spaceFire.lock !== null ||
      app.tacsim.spaceFire.picket?.hailed === true,
  );
  const liveVoyageEtaText = $derived.by(() => {
    const v = activeVoyage;
    if (!v) return "";
    if (v.status === "departing") return "Clearing berth";
    let realClock = "";
    if (typeof v.etaRealSeconds === "number" && v.etaRealSeconds >= 0) {
      const elapsedS = v.capturedAtMs ? Math.max(0, Math.floor((nowMs - v.capturedAtMs) / 1000)) : 0;
      realClock = formatVoyageRealCountdown(Math.max(0, v.etaRealSeconds - elapsedS));
    }
    if (v.etaIcDays && realClock) return `ETA ${v.etaIcDays}d · ${realClock} real`;
    if (v.etaIcDays && v.etaUtc) return `ETA ${v.etaIcDays}d (~${v.etaUtc})`;
    if (v.etaIcDays) return `ETA ${v.etaIcDays}d`;
    return v.summary;
  });
  const liveVoyageFlipCountdown = $derived.by(() => {
    const v = activeVoyage;
    if (!v || v.status === "departing") return null;
    const progress01 = Math.max(0, Math.min(1, (v.progressPermille ?? 0) / 1000));
    let remS: number | null = null;
    if (typeof v.etaRealSeconds === "number" && v.etaRealSeconds >= 0) {
      const elapsedS = v.capturedAtMs ? Math.max(0, Math.floor((nowMs - v.capturedAtMs) / 1000)) : 0;
      remS = Math.max(0, v.etaRealSeconds - elapsedS);
    }
    return computeFlipBurnCountdown(progress01, remS);
  });
  const liveVoyageProgressPct = $derived(
    Math.min(100, Math.max(3, Math.round((activeVoyage?.progressPermille ?? 0) / 10))),
  );
  const liveTransitLightLagText = $derived.by(() => {
    if (!isUnderWay || !activeVoyage) return "";
    const serverLagS = app.tacsim.trade.simulator?.relayDelayS ?? 0;
    if (serverLagS > 0) return formatLightLagText(serverLagS);
    const progress01 = Math.max(0, Math.min(1, (activeVoyage.progressPermille ?? 0) / 1000));
    return formatLightLagText(
      computeCorridorLightLagSeconds(activeVoyage.origin, activeVoyage.destination, progress01),
    );
  });
  const transitSimSummary = $derived.by(() => {
    if (!isUnderWay) return null;
    const tournaments = app.tacsim.trade.simulator?.tournaments ?? [];
    if (tournaments.length === 0) return null;
    return summarizeShipSimCareer(tournaments);
  });
  const primaryDestPort = $derived(
    questDest?.portId || app.tacsim.selectedDestination || "stickney",
  );
  const primaryDestLabel = $derived(
    PORT_LABELS[primaryDestPort.toLowerCase()] ?? primaryDestPort.toUpperCase(),
  );
  const liveRoutePreflight = $derived.by(() => {
    if (isUnderWay || recentArrivalPort || !liveStowage) return null;
    const routes = app.chart?.frame?.chart?.routes ?? [];
    const targetLow = primaryDestPort.toLowerCase();
    const matched = routes.find(
      (r) =>
        r.venue.toLowerCase() === targetLow ||
        r.body.toLowerCase() === targetLow ||
        r.to.toLowerCase().includes(targetLow),
    );
    const passage = matched?.loaded ?? matched?.empty ?? null;
    if (!passage || (passage.burn_t <= 0 && passage.crew_days <= 0)) return null;
    const needFuelT = Math.ceil(passage.burn_t);
    const needStoresD = Math.ceil(passage.crew_days);
    const haveFuelT = Math.floor(Math.max(0, liveStowage.propellantKg ?? 0) / 1000);
    const haveStoresD = Math.max(0, liveStowage.provisionsCrewDays ?? 0);
    const lowFuel = needFuelT > 0 && haveFuelT < needFuelT;
    const lowStores = needStoresD > 0 && haveStoresD < needStoresD;
    return {
      needFuelT,
      needStoresD,
      haveFuelT,
      haveStoresD,
      lowFuel,
      lowStores,
      ready: !lowFuel && !lowStores,
      realEta: passage.total_s > 0 ? formatRealTransitDuration(passage.total_s) : "",
      transitDays: passage.total_s > 0 ? (passage.total_s / 86400).toFixed(1) : null,
    };
  });
  const dockTargetMatchesQuest = $derived(
    Boolean(
      questDest &&
        normalizePortVenueTarget(app.tacsim.dockTarget) === questDest.portId.toLowerCase(),
    ),
  );
  const liveStowage = $derived(
    app.tacsim.ambient?.ownStowage ??
      app.tacsim.ambient?.stowage ??
      (app.tacsim.trade?.hullId ? app.tacsim.trade.stowage : null),
  );
  const dockHoldReadiness = $derived(
    trackedQuest ? formatQuestHoldReadinessSummary(trackedQuest, liveStowage) : null,
  );
  const secondaryReadyHere = $derived(
    trackedQuest
      ? findAllSecondaryReadyTurnIns(
          app.quests?.active ?? [],
          app.quests?.trackedKey ?? null,
          liveStowage,
        )
      : [],
  );
  const step6OreHeldQty = $derived.by((): number | null => {
    if (!questMining?.mineDone || !liveStowage) return null;
    const slug = questMining.targetOreSlug.toLowerCase();
    const norm = slug.replace(/_/g, " ");
    let total = 0;
    for (const line of liveStowage.cargoLines ?? []) {
      const g = (line.good || "").toLowerCase();
      const l = (line.label || "").toLowerCase();
      if (g === slug || g.endsWith(`:${slug}`) || g.includes(slug) || l.includes(norm)) {
        total += line.qty;
      }
    }
    return total;
  });
  const questRecoverRigFirst = $derived(
    Boolean(questMining?.recoverRig) && step6OreHeldQty !== null && step6OreHeldQty < 1,
  );
  const questOreHoldReady = $derived(step6OreHeldQty !== null && step6OreHeldQty >= 1);
  const effectiveRoomMarkers = $derived.by(() => {
    const raw = app.quests?.roomMarkers ?? [];
    if (!questRecoverRigFirst) return raw;
    const activeKey = trackedQuest?.key ?? "";
    return raw.map((m) =>
      m.marker === "turn_in" && (!m.questKey || !activeKey || m.questKey === activeKey)
        ? { ...m, marker: "recover" as const, symbol: "!" as const }
        : m,
    );
  });
  const arrivedAtQuestDest = $derived.by(() => {
    if (!questDest || dockingActive || spaceHullWrecked || isUnderWay || questRecoverRigFirst) return false;
    if (!app.tacsim.ambient?.docked || app.tacsim.ambient?.settledPad) return false;
    const curPort = normalizePortVenueTarget(
      app.tacsim.ambient.port || app.tacsim.trade?.hullPort || "",
    );
    if (!curPort || curPort !== questDest.portId.toLowerCase()) return false;
    if (
      questMining?.mineDone &&
      !trackedQuest?.readyToFinish &&
      !trackedQuest?.canFinishNow &&
      !questOreHoldReady
    ) {
      return false;
    }
    return true;
  });
  const helmPreflight = $derived.by(() => {
    if (!questDest || arrivedAtQuestDest || questRecoverRigFirst || !liveStowage) return null;
    const need = app.quests ? extractActiveTradeNeed(app.quests.active, app.quests.trackedKey) : null;
    return evaluateSailingPreflightReadiness(questDest, need, liveStowage);
  });
  const helmOriginRestock = $derived.by(() => {
    if (spaceHullWrecked || dockingActive || isUnderWay) return null;
    if (!helmPreflight || helmPreflight.stocked || !app.quests) return null;
    if (!app.tacsim.ambient?.docked || app.tacsim.ambient?.settledPad) return null;
    const dockedPort = normalizePortVenueTarget(app.tacsim.ambient?.port ?? app.tacsim.trade?.hullPort);
    return resolveOriginPortRestockNeed(
      app.quests.active,
      app.quests.trackedKey,
      liveStowage,
      dockedPort,
      app.quests.nextGuidedOffer,
    );
  });
  const helmPreExpeditionRestock = $derived.by(() => {
    if (spaceHullWrecked || dockingActive || isUnderWay) return null;
    if (questDest || !questMining || questMining.mineDone || !app.quests) return null;
    if (!app.tacsim.ambient?.docked || app.tacsim.ambient?.settledPad) return null;
    const dockedPort = normalizePortVenueTarget(app.tacsim.ambient?.port ?? app.tacsim.trade?.hullPort);
    return resolveOriginPortRestockNeed(app.quests.active, app.quests.trackedKey, liveStowage, dockedPort);
  });
  const helmOriginBuyCargo = $derived.by(() => {
    if (spaceHullWrecked || dockingActive || isUnderWay) return false;
    if (!helmPreflight || helmPreflight.stocked || helmOriginRestock) return false;
    if (!app.tacsim.ambient?.docked || app.tacsim.ambient?.settledPad) return false;
    const dockedPort = normalizePortVenueTarget(app.tacsim.ambient?.port ?? app.tacsim.trade?.hullPort);
    if (dockedPort !== "ceres" && dockedPort !== "stickney") return false;
    return helmPreflight.cargoRequired && !helmPreflight.cargoOk && helmPreflight.cargoNeedsBuy;
  });
  const helmMissingMinedOre = $derived.by(() => {
    if (!helmPreflight || helmPreflight.stocked || helmOriginRestock) return false;
    return helmPreflight.cargoRequired && !helmPreflight.cargoOk && !helmPreflight.cargoNeedsBuy;
  });
  const helmPreflightHint = $derived.by(() => {
    if (!helmPreflight) return "";
    const parts = [
      `Propellant ${helmPreflight.propellantTonnes}t`,
      `Stores ${helmPreflight.provisionsDays}d`,
    ];
    if (helmPreflight.cargoRequired) {
      parts.push(`${helmPreflight.cargoLabel} ${helmPreflight.cargoQty}/${helmPreflight.cargoTarget}`);
    }
    if (helmOriginRestock) {
      parts.push(`Restock ${helmOriginRestock.commoditySlug} at ${helmOriginRestock.roomName} (+ship/leave)`);
    } else if (helmOriginBuyCargo) {
      parts.push(`Buy ${helmPreflight.cargoLabel} at Exchange (+ship/leave)`);
    } else if (helmMissingMinedOre) {
      parts.push(`Recover rig / mine ${helmPreflight.cargoLabel} (+tv/1 recover go)`);
    }
    return parts.join(" · ");
  });

  const dockedAtStationPort = $derived.by((): boolean => {
    if (!app.tacsim.isAboardShip || !app.tacsim.ambient?.docked || app.tacsim.ambient?.settledPad) {
      return false;
    }
    const p = normalizePortVenueTarget(app.tacsim.ambient?.port ?? app.tacsim.trade?.hullPort);
    return p === "ceres" || p === "stickney";
  });
  const bridgeCargoPayout = $derived(
    !isUnderWay && !recentArrivalPort && liveStowage
      ? estimateDestinationCargoPayout(primaryDestPort, liveStowage, app.tacsim.trade.marketBulletins)
      : null,
  );
  const arrivalCargoPayout = $derived(
    recentArrivalPort && liveStowage
      ? estimateDestinationCargoPayout(recentArrivalPort, liveStowage, app.tacsim.trade.marketBulletins)
      : null,
  );
  const transitCargoPayout = $derived(
    isUnderWay && activeVoyage && liveStowage
      ? estimateDestinationCargoPayout(activeVoyage.destination, liveStowage, app.tacsim.trade.marketBulletins)
      : null,
  );
  const isBridgeHoldEmptyForCorridor = $derived(
    Boolean(
      !isUnderWay &&
        !recentArrivalPort &&
        dockedAtStationPort &&
        liveStowage &&
        (liveStowage.cargoKg ?? 0) <= 0 &&
        !bridgeCargoPayout &&
        !questMining,
    ),
  );

  const quickActionQuestCtx = $derived.by((): QuickActionQuestContext => {
    const currentEntry =
      (app.tacsim.view3dOpen ? app.tacsim.physicalLocationKey : null) ??
      app.tacsim.serverStationRoomEntry;
    const currentPort =
      inferStationPortFromRoomEntry(currentEntry) ??
      app.tacsim.ambient?.port ??
      app.tacsim.trade?.hullPort ??
      null;
    const rawSug = trackedQuest ? extractQuestSuggestedAction(trackedQuest) : null;
    const rawCmdLow = (rawSug?.command ?? "").toLowerCase();
    const sug = trackedQuest
      ? extractQuestSuggestedAction(trackedQuest, liveStowage, currentPort)
      : null;
    const cmdLow = (sug?.command ?? "").toLowerCase();
    const wantsEnroll = rawCmdLow.startsWith("+coop/enroll") || cmdLow.startsWith("+coop/enroll");
    const wantsRefit = rawCmdLow.startsWith("+coop/refit") || cmdLow.startsWith("+coop/refit");
    const refitCheck = wantsRefit && liveStowage ? evaluateRefitHoldReadiness(liveStowage) : null;
    const refitHoldBlocked = Boolean(refitCheck && !refitCheck.ready);
    const activeTrade = app.quests
      ? extractActiveTradeNeed(app.quests.active, app.quests.trackedKey)
      : null;
    const needsOriginRestock = Boolean(helmOriginRestock || helmPreExpeditionRestock);
    let stepAshoreReason: DockedStepAshoreReason | null = null;
    if (dockedAtStationPort && !questRecoverRigFirst && !needsOriginRestock) {
      const dockedTarget =
        resolvedQuestShipTarget ??
        (app.quests
          ? resolveQuestShipTargetCompartment(
              app.quests.active,
              app.quests.trackedKey,
              normalizePortVenueTarget(app.tacsim.ambient?.port ?? app.tacsim.trade?.hullPort),
              false,
              app.quests.nextGuidedOffer,
              liveStowage,
            )
          : null);
      if (wantsRefit) {
        stepAshoreReason = refitHoldBlocked ? "clear_hold" : "refit";
      } else if (
        app.quests &&
        liveStowage &&
        dockedTarget === "airlock" &&
        needsOriginPortProcurement(app.quests.active, app.quests.trackedKey, liveStowage)
      ) {
        stepAshoreReason = "buy_cargo";
      } else if (arrivedAtQuestDest || dockedTarget === "airlock") {
        stepAshoreReason = "arrived";
      }
    }
    let dockedLocalCargoSellCr = 0;
    let dockedRouteSupplyDeficit: { kind: "fuel" | "stores"; addAmount: number } | null = null;
    if (dockedAtStationPort && !isUnderWay && liveStowage && !questRecoverRigFirst && !wantsRefit) {
      const dockedPort = normalizePortVenueTarget(
        app.tacsim.ambient?.port ?? app.tacsim.trade?.hullPort,
      );
      if (dockedPort) {
        const localPayout = estimateDestinationCargoPayout(dockedPort, liveStowage, app.tacsim.trade.marketBulletins);
        if (localPayout && localPayout.estGrossMinor > 0) {
          dockedLocalCargoSellCr = Math.floor(localPayout.estGrossMinor / 100);
        } else if (!needsOriginRestock && !stepAshoreReason) {
          const nextDest =
            primaryDestPort.toLowerCase() === dockedPort
              ? dockedPort === "stickney"
                ? "ceres"
                : "stickney"
              : primaryDestPort;
          const nextLow = nextDest.toLowerCase();
          const routes = app.chart?.frame?.chart?.routes ?? [];
          const matched = routes.find(
            (r) =>
              r.venue.toLowerCase() === nextLow ||
              r.body.toLowerCase() === nextLow ||
              r.to.toLowerCase().includes(nextLow),
          );
          const passage = matched?.loaded ?? matched?.empty ?? null;
          if (passage && (passage.burn_t > 0 || passage.crew_days > 0)) {
            const needFuelT = Math.ceil(passage.burn_t);
            const needStoresD = Math.ceil(passage.crew_days);
            const haveFuelT = Math.floor(Math.max(0, liveStowage.propellantKg ?? 0) / 1000);
            const haveStoresD = Math.max(0, Math.floor(liveStowage.provisionsCrewDays ?? 0));
            if (needFuelT > 0 && haveFuelT < needFuelT) {
              dockedRouteSupplyDeficit = { kind: "fuel", addAmount: needFuelT - haveFuelT };
            } else if (needStoresD > 0 && haveStoresD < needStoresD) {
              dockedRouteSupplyDeficit = { kind: "stores", addAmount: needStoresD - haveStoresD };
            }
          }
        }
      }
    }
    return {
      wantsEnroll,
      wantsRefit,
      refitHoldBlocked,
      wantsMiningLaunch: Boolean(questMining && !questMining.mineDone),
      needsRigRecovery: questRecoverRigFirst,
      oreHoldReady: questOreHoldReady,
      needsOriginRestock,
      dockedAtStationPort,
      stepAshoreReason,
      wantsTrade: Boolean(activeTrade && !questRecoverRigFirst),
      wantsSailing: Boolean(questDest && !arrivedAtQuestDest && !questRecoverRigFirst),
      hasVehicleBay: app.tacsim.shipTemplate.compartments.has("bay"),
      dockedLocalCargoSellCr,
      dockedRouteSupplyDeficit,
    };
  });
  const effectiveQuickActions = $derived(app.tacsim.quickActionsWithQuest(quickActionQuestCtx));
  const simCareer = $derived(
    summarizeShipSimCareer(app.tacsim.trade.simulator?.tournaments ?? []),
  );
  const simCareerBadge = $derived(
    simCareer
      ? simCareer.allAce
        ? "All Ace"
        : `${simCareer.clearedDrills}/${simCareer.totalDrills}`
      : undefined,
  );
  // Wave 191: Unified WoW-style Context-Swapping Numbered Bottom Action Bar (`[1]`–`[8]`)
  const sceneActionBarContext = $derived<ActionBarContext>(
    app.tacsim.view3dOpen && (showBridgeVisor || showOrbitalCruise3D)
      ? "Space Helm"
      : app.tacsim.isAboardShip
        ? "Ship Deck"
        : "Station Walk",
  );
  const sceneActionBarSlots = $derived.by((): ContextActionSlot[] => {
    if (app.tacsim.view3dOpen && showBridgeVisor) {
      const slots: ContextActionSlot[] = [];
      if (!isUnderWay) {
        if (!spaceHullWrecked && !dockingActive && liveRoutePreflight && !liveRoutePreflight.ready) {
          slots.push({
            id: "helm.refuel",
            label: "Step Ashore (Refuel)",
            title: "+ship/leave",
            tone: "warn",
            onTrigger: () => onCmd("+ship/leave"),
          });
        }
        const planBlocked = spaceHullWrecked || dockingActive;
        slots.push({
          id: "helm.plan",
          label: `Plan ${primaryDestLabel}`,
          title: spaceHullWrecked
            ? "Hull wrecked — drive offline"
            : dockingActive
              ? "Complete or abort 6-DOF docking first"
              : `+ship/plan ${primaryDestPort}`,
          accent: !planBlocked,
          disabled: planBlocked,
          onTrigger: () => {
            if (planBlocked) return;
            app.tacsim.selectedDestination = primaryDestPort;
            onCmd(`+ship/plan ${primaryDestPort}`);
          },
        });
        const departBlocked = spaceHullWrecked || dockingActive || questRecoverRigFirst;
        slots.push({
          id: "helm.depart",
          label: spaceHullWrecked
            ? "Hull Wrecked"
            : dockingActive
              ? "Docking Active"
              : questRecoverRigFirst
                ? "Recover Rig First"
                : liveRoutePreflight && !liveRoutePreflight.ready
                  ? `${liveRoutePreflight.lowFuel ? "Low Fuel" : "Low Stores"} → ${primaryDestLabel}`
                  : `Depart → ${primaryDestLabel}`,
          title: spaceHullWrecked
            ? "Hull wrecked — drive offline"
            : dockingActive
              ? "Complete or abort 6-DOF docking first"
              : questRecoverRigFirst
                ? "Recover surface rig (+tv/1 recover go) before undocking"
                : `+ship/undock ${primaryDestPort}`,
          tone: spaceHullWrecked
            ? "danger"
            : dockingActive || questRecoverRigFirst || (liveRoutePreflight && !liveRoutePreflight.ready)
              ? "warn"
              : "default",
          disabled: departBlocked,
          onTrigger: () => {
            if (departBlocked) return;
            app.tacsim.selectedDestination = primaryDestPort;
            onCmd(`+ship/undock ${primaryDestPort}`);
          },
        });
        slots.push({
          id: "helm.routes",
          label: "Routes",
          title: "Open Sailing Plan modal",
          onTrigger: () => handleAction("ui:open_sailing"),
        });
      } else {
        slots.push({
          id: "helm.orbital_view",
          label: "Orbital View",
          title: dockingActive
            ? "6-DOF docking approach active — abort dock first"
            : "Switch to 3D orbital cruise view",
          accent: !dockingActive,
          disabled: dockingActive,
          onTrigger: () => {
            if (!dockingActive) app.tacsim.setOrbitalCruiseView(true);
          },
        });
        slots.push({
          id: "helm.eng_sim",
          label: "Eng Sim Bay",
          title: spaceHullWrecked
            ? "Hull wrecked — Engineering simulator bay offline"
            : dockingActive
              ? "6-DOF docking approach active — abort dock first"
              : "Stand down to Engineering Combat Simulator Bay",
          tone: spaceHullWrecked ? "danger" : dockingActive ? "default" : "ready",
          badge: spaceHullWrecked ? "Offline" : dockingActive ? undefined : (simCareerBadge ?? "Transit"),
          disabled: spaceHullWrecked || dockingActive,
          onTrigger: () => {
            if (!spaceHullWrecked && !dockingActive) handleAction("ui:goto_engineering");
          },
        });
      }
      const dockLaunchBlocked = dockingActive || spaceHullWrecked || spaceBurnDry;
      slots.push({
        id: "helm.dock",
        label: `${dockTargetMatchesQuest ? "[Q] " : ""}60 Hz Dock (${app.tacsim.dockTarget})`,
        title: spaceHullWrecked
          ? "Hull wrecked — drive offline"
          : dockingActive
            ? "60 Hz docking approach already active"
            : spaceBurnDry
              ? "0 m/s delta-V — propellant tank empty"
              : "Open 60 Hz docking approach",
        extraClass: dockTargetMatchesQuest ? "quest-dock" : undefined,
        tone: dockTargetMatchesQuest ? "quest" : "default",
        badge: dockingActive ? "Live" : undefined,
        disabled: dockLaunchBlocked,
        onTrigger: () => {
          if (!dockLaunchBlocked) handleAction("ui:dock_destination");
        },
      });
      if (dockingActive) {
        slots.push({
          id: "helm.dock_abort",
          label: "Abort 60 Hz Dock",
          title: "+helm/dock abort",
          tone: "danger",
          onTrigger: () => onCmd("+helm/dock abort"),
        });
      }
      // Review B-51: Exclude dedicated point-defense mounts from offensive ready counts.
      const offensiveMounts = app.tacsim.spaceFire.mounts.filter(
        (m) => m.family !== "point_defence",
      );
      const totalMounts =
        offensiveMounts.length > 0 ? offensiveMounts.length : app.tacsim.spaceFire.mounts.length;
      const readyMounts = (offensiveMounts.length > 0 ? offensiveMounts : app.tacsim.spaceFire.mounts).filter(
        (m) =>
          m.state === "ready" &&
          !(m.rounds !== null && m.rounds <= 0) &&
          !(m.family === "laser" && m.mode === "defense"),
      ).length;
      const allMountsDown =
        totalMounts > 0 && app.tacsim.spaceFire.mounts.every((m) => m.state === "down");
      const allMountsDry =
        totalMounts > 0 &&
        !allMountsDown &&
        app.tacsim.spaceFire.mounts.every(
          (m) => m.state === "down" || m.state === "empty" || (m.rounds !== null && m.rounds <= 0),
        );
      const allMountsHot =
        totalMounts > 0 &&
        !allMountsDown &&
        !allMountsDry &&
        app.tacsim.spaceFire.mounts.every((m) => m.state === "down" || m.state === "too_hot") &&
        app.tacsim.spaceFire.mounts.some((m) => m.state === "too_hot");
      const allMountsDefense =
        totalMounts > 0 &&
        !allMountsDown &&
        !allMountsDry &&
        !allMountsHot &&
        app.tacsim.spaceFire.mounts.every(
          (m) => m.state === "down" || (m.family === "laser" && m.mode === "defense"),
        ) &&
        app.tacsim.spaceFire.mounts.some((m) => m.family === "laser" && m.mode === "defense");
      const allMountsPastReach =
        totalMounts > 0 &&
        readyMounts === 0 &&
        !allMountsDown &&
        !allMountsDry &&
        !allMountsHot &&
        !allMountsDefense &&
        app.tacsim.spaceFire.mounts.every((m) => m.state === "down" || m.state === "past_reach") &&
        app.tacsim.spaceFire.mounts.some((m) => m.state === "past_reach");
      slots.push({
        id: "helm.tactical",
        label: `Tactical ${showTacticalStrip ? "▾" : "▸"}`,
        title: "Toggle space tactical fire control strip",
        ariaExpanded: showTacticalStrip,
        tone:
          spaceHullWrecked || combinedTorpedoThreat.count > 0 || allMountsDown
            ? "danger"
            : allMountsDry || allMountsHot || allMountsPastReach
              ? "warn"
              : "default",
        badge:
          spaceHullWrecked
            ? "Wreck"
            : combinedTorpedoThreat.count > 0
              ? combinedTorpedoThreat.minTtiS !== null
                ? `T-${combinedTorpedoThreat.minTtiS}s`
                : `${combinedTorpedoThreat.count} Torp`
              : allMountsDown
                ? "Down"
                : allMountsDry
                  ? "Dry"
                  : allMountsHot
                    ? "Hot"
                    : allMountsDefense
                      ? "PDC"
                      : allMountsPastReach
                        ? "Range"
                        : totalMounts > 0
                          ? `${readyMounts}/${totalMounts}`
                          : undefined,
        cooldownFrac: totalMounts > 0 ? (totalMounts - readyMounts) / totalMounts : 0,
        onTrigger: () => (tacticalExpanded = !tacticalExpanded),
      });
      slots.push({
        id: "helm.stand",
        label: "Stand From Helm",
        title: "Leave bridge helm seat",
        onTrigger: () => app.tacsim.standFromBridgeHelm(),
      });
      return slots;
    }
    if (app.tacsim.view3dOpen && showOrbitalCruise3D) {
      return [
        {
          id: "ui:sit_helm",
          label: isUnderWay || spaceHullWrecked ? "Bridge Visor" : "Take Bridge Helm",
          title: "Open Bridge Flight Visor",
          accent: true,
          tone: spaceHullWrecked || combinedTorpedoThreat.count > 0 ? "danger" : "default",
          badge: spaceHullWrecked
            ? "Wrecked"
            : combinedTorpedoThreat.count > 0
              ? combinedTorpedoThreat.minTtiS !== null
                ? `T-${combinedTorpedoThreat.minTtiS}s`
                : `${combinedTorpedoThreat.count} Torp`
              : undefined,
          onTrigger: () => handleAction("ui:sit_helm"),
        },
        {
          id: "cruise.interior",
          label: "Bridge Interior",
          title: "Return to walkable ship interior",
          onTrigger: () => app.tacsim.setOrbitalCruiseView(false),
        },
        ...(isUnderWay
          ? [
              {
                id: "cruise.eng_sim",
                label: "Eng Sim Bay",
                title: spaceHullWrecked
                  ? "Hull wrecked — Engineering simulator bay offline"
                  : "Head down to Engineering Combat Simulator Bay",
                tone: (spaceHullWrecked ? "danger" : "ready") as "danger" | "ready",
                badge: spaceHullWrecked ? "Offline" : (simCareerBadge ?? "Transit"),
                disabled: spaceHullWrecked,
                onTrigger: () => {
                  if (!spaceHullWrecked) handleAction("ui:goto_engineering");
                },
              },
            ]
          : []),
        {
          id: "cruise.orders",
          label: "Orders",
          title: "+ship/orders",
          onTrigger: () => onCmd("+ship/orders"),
        },
        {
          id: "cruise.routes",
          label: "Routes",
          title: "Open Sailing Plan modal",
          onTrigger: () => handleAction("ui:open_sailing"),
        },
        {
          id: "cruise.dock",
          label: `60 Hz Dock (${app.tacsim.dockTarget})`,
          title: spaceHullWrecked
            ? "Hull wrecked — drive offline"
            : spaceBurnDry
              ? "0 m/s delta-V — propellant tank empty"
              : "Open 60 Hz docking approach",
          disabled: spaceHullWrecked || spaceBurnDry,
          onTrigger: () => {
            if (!spaceHullWrecked && !spaceBurnDry) handleAction("ui:dock_destination");
          },
        },
        {
          id: "cruise.stand",
          label: "Stand From Helm",
          title: "Leave bridge helm seat",
          onTrigger: () => app.tacsim.standFromBridgeHelm(),
        },
      ];
    }
    const aboardAshoreBlocked = app.tacsim.isAboardShip && (spaceHullWrecked || dockingActive || isUnderWay);
    const aboardSailBlocked = app.tacsim.isAboardShip && (spaceHullWrecked || dockingActive);
    const filteredQuickActions = aboardAshoreBlocked
      ? effectiveQuickActions.filter((qa) => qa.action.trim().toLowerCase() !== "+ship/leave")
      : effectiveQuickActions;
    return filteredQuickActions.map((qa): ContextActionSlot => {
      if (qa.action === "ui:open_sim" && simCareerBadge) {
        return {
          id: `${qa.action}:${qa.label}`,
          label: qa.label,
          title: aboardSailBlocked
            ? (spaceHullWrecked ? "Hull wrecked — simulator bay offline" : "6-DOF docking approach active — abort dock first")
            : undefined,
          tone: aboardSailBlocked ? (spaceHullWrecked ? "danger" : "default") : (qa.tone ?? "ready"),
          accent: aboardSailBlocked ? false : qa.accent,
          badge: aboardSailBlocked ? (spaceHullWrecked ? "Offline" : undefined) : simCareerBadge,
          disabled: aboardSailBlocked,
          onTrigger: () => {
            if (!aboardSailBlocked) handleAction(qa.action);
          },
        };
      }
      if (qa.action === "SIM DRILL gunnery" && simCareer?.recommendedDrillId) {
        const recCmd = `SIM DRILL ${simCareer.recommendedDrillId}`;
        return {
          id: `sim.recommended:${simCareer.recommendedDrillId}`,
          label: simCareer.recommendedActionLabel,
          title: aboardSailBlocked
            ? (spaceHullWrecked ? "Hull wrecked — simulator bay offline" : "6-DOF docking approach active — abort dock first")
            : recCmd,
          tone: aboardSailBlocked ? (spaceHullWrecked ? "danger" : "default") : "quest",
          badge: aboardSailBlocked ? (spaceHullWrecked ? "Offline" : undefined) : (simCareer.recommendedNextMedal !== "None" ? simCareer.recommendedNextMedal : undefined),
          disabled: aboardSailBlocked,
          onTrigger: () => {
            if (!aboardSailBlocked) handleAction(recCmd);
          },
        };
      }
      if (qa.action === "ui:goto_engineering" && (simCareerBadge || isUnderWay || aboardSailBlocked)) {
        return {
          id: `${qa.action}:${qa.label}`,
          label: qa.label,
          title: aboardSailBlocked
            ? (spaceHullWrecked ? "Hull wrecked — Engineering simulator bay offline" : "6-DOF docking approach active — abort dock first")
            : undefined,
          tone: spaceHullWrecked ? "danger" : dockingActive ? "default" : (isUnderWay ? "ready" : (qa.tone ?? "default")),
          accent: aboardSailBlocked ? false : qa.accent,
          badge: spaceHullWrecked ? "Offline" : dockingActive ? undefined : (simCareerBadge ?? "Transit"),
          disabled: aboardSailBlocked,
          onTrigger: () => {
            if (!aboardSailBlocked) handleAction(qa.action);
          },
        };
      }
      const isDeckSimOrPlanBlocked =
        aboardSailBlocked &&
        (qa.action === "ui:open_sim" ||
          qa.action.trim().toLowerCase().startsWith("+ship/plan"));
      return {
        id: qa.action === "ui:sit_helm" || qa.action === "seat:helm" ? "ui:sit_helm" : `${qa.action}:${qa.label}`,
        label: qa.label,
        title: isDeckSimOrPlanBlocked
          ? (spaceHullWrecked ? "Hull wrecked — drive offline" : "Complete or abort 6-DOF docking first")
          : undefined,
        tone: isDeckSimOrPlanBlocked ? (spaceHullWrecked ? "danger" : "default") : (qa.tone ?? "default"),
        accent: isDeckSimOrPlanBlocked ? false : qa.accent,
        disabled: isDeckSimOrPlanBlocked,
        onTrigger: () => {
          if (!isDeckSimOrPlanBlocked) handleAction(qa.action);
        },
      };
    });
  });
  const sceneActionBarFocus = $derived.by((): { text: string; tone: "default" | "ready" | "warn" | "quest" | "recover" | "danger" } => {
    if (sceneActionBarContext === "Space Helm") {
      if (spaceHullWrecked) {
        return { text: "Hull Wrecked · Drive Offline", tone: "danger" };
      }
      if (dockingActive) {
        return { text: "6-DOF Docking Active", tone: "warn" };
      }
      if (isUnderWay) {
        return {
          text: `Voyage → ${activeVoyage?.destination ?? primaryDestLabel} (${liveVoyageProgressPct}%)`,
          tone: "ready",
        };
      }
      if (liveRoutePreflight && !liveRoutePreflight.ready) {
        return { text: `Route → ${primaryDestLabel} · Low Supplies`, tone: "warn" };
      }
      return { text: `Route → ${primaryDestLabel} · ${preflightTag(true)}`, tone: "default" };
    }
    if (sceneActionBarContext === "Ship Deck") {
      const hull = app.tacsim.ambient.hullName || app.tacsim.trade.hullName || "Ship";
      if (spaceHullWrecked) {
        return { text: `${hull} · Hull Wrecked`, tone: "danger" };
      }
      if (dockingActive) {
        return { text: `${hull} · 6-DOF Docking Active`, tone: "warn" };
      }
      if (isUnderWay) {
        return {
          text: `${hull} · En Route ${activeVoyage?.destination ?? primaryDestLabel} (${liveVoyageProgressPct}%)`,
          tone: "ready",
        };
      }
      const port = (app.tacsim.ambient.port || app.tacsim.trade.hullPort || "port").toUpperCase();
      const fuel = liveStowage ? ` · Fuel ${Math.floor(Math.max(0, liveStowage.propellantKg ?? 0) / 1000)}t` : "";
      return {
        text: `${hull} · Docked ${port}${fuel}`,
        tone: questRecoverRigFirst ? "recover" : "default",
      };
    }
    if (app.tacsim.focusedPrompt) {
      return { text: `Focus: ${app.tacsim.focusedPrompt.title} [E]`, tone: "quest" };
    }
    if (trackedQuest) {
      return { text: `Quest: ${trackedQuest.title}`, tone: "quest" };
    }
    const roomName = app.tacsim.roomView?.name || "Station";
    return { text: `Room: ${roomName}`, tone: "default" };
  });

  const currentStationRoomEntry = $derived(
    (app.tacsim.view3dOpen ? app.tacsim.physicalLocationKey : null) ??
      app.tacsim.serverStationRoomEntry,
  );
  const inBerthGallery = $derived(
    !app.tacsim.isAboardShip &&
      (currentStationRoomEntry === "room.c01_berth_gallery" ||
        currentStationRoomEntry === "room.p01_berth_gallery" ||
        currentStationRoomEntry === "room.l01_berth_gallery"),
  );
  const berthOwnHullDockedHere = $derived(
    Boolean(
      app.tacsim.ambient.ownHullName &&
        (app.tacsim.trade.berth?.ownHullDockedHere ?? app.tacsim.ambient.ownHullDockedHere),
    ),
  );
  const berthReadiness = $derived.by(() => {
    if (!inBerthGallery || !berthOwnHullDockedHere || isUnderWay || recentArrivalPort || !liveStowage) {
      return null;
    }
    if (quickActionQuestCtx.wantsRefit || questRecoverRigFirst) return null;
    const curPort = inferStationPortFromRoomEntry(currentStationRoomEntry);
    const destPort =
      curPort && primaryDestPort.toLowerCase() === curPort
        ? curPort === "stickney"
          ? "ceres"
          : "stickney"
        : primaryDestPort;
    const destLabel = PORT_LABELS[destPort.toLowerCase()] ?? destPort.toUpperCase();
    const routes = app.chart?.frame?.chart?.routes ?? [];
    const targetLow = destPort.toLowerCase();
    const matched = routes.find(
      (r) =>
        r.venue.toLowerCase() === targetLow ||
        r.body.toLowerCase() === targetLow ||
        r.to.toLowerCase().includes(targetLow),
    );
    const passage = matched?.loaded ?? matched?.empty ?? null;
    if (!passage || (passage.burn_t <= 0 && passage.crew_days <= 0)) return null;
    const needFuelT = Math.ceil(passage.burn_t);
    const needStoresD = Math.ceil(passage.crew_days);
    const haveFuelT = Math.floor(Math.max(0, liveStowage.propellantKg ?? 0) / 1000);
    const haveStoresD = Math.max(0, Math.floor(liveStowage.provisionsCrewDays ?? 0));
    const lowFuel = needFuelT > 0 && haveFuelT < needFuelT;
    const lowStores = needStoresD > 0 && haveStoresD < needStoresD;
    const cargoPayout = estimateDestinationCargoPayout(destPort, liveStowage, app.tacsim.trade.marketBulletins);
    const holdEmpty = Boolean(
      (liveStowage.cargoKg ?? 0) <= 0 && !cargoPayout && !questMining,
    );
    return {
      destPort,
      destLabel,
      needFuelT,
      needStoresD,
      haveFuelT,
      haveStoresD,
      needFuelAdd: Math.max(0, needFuelT - haveFuelT),
      needStoresAdd: Math.max(0, needStoresD - haveStoresD),
      lowFuel,
      lowStores,
      ready: !lowFuel && !lowStores,
      realEta: passage.total_s > 0 ? formatRealTransitDuration(passage.total_s) : "",
      transitDays: passage.total_s > 0 ? (passage.total_s / 86400).toFixed(1) : null,
      cargoPayout,
      holdEmpty,
    };
  });

  const minimapStatusCue = $derived.by(() => {
    if (showOrbitalCruise3D || isUnderWay || recentArrivalPort || spaceHullWrecked || dockingActive || !liveStowage) return null;
    if (resolvedQuestStationTarget || resolvedQuestShipTarget) return null;
    if (quickActionQuestCtx.wantsRefit || questRecoverRigFirst) return null;
    const curPort = app.tacsim.isAboardShip
      ? normalizePortVenueTarget(app.tacsim.ambient?.port ?? app.tacsim.trade?.hullPort)
      : inferStationPortFromRoomEntry(currentStationRoomEntry) ??
        normalizePortVenueTarget(app.tacsim.trade?.venueId ?? app.tacsim.ambient?.port);
    if (curPort && (curPort === "ceres" || curPort === "stickney")) {
      const localPayout = estimateDestinationCargoPayout(curPort, liveStowage, app.tacsim.trade.marketBulletins);
      if (localPayout && localPayout.estGrossMinor > 0) {
        const cr = Math.floor(localPayout.estGrossMinor / 100);
        return {
          text: app.tacsim.isAboardShip
            ? `Sell ~${cr}cr ashore`
            : `Sell ~${cr}cr at Exchange`,
          tone: "ready" as const,
          action: app.tacsim.isAboardShip ? "+ship/leave" : "ui:open_trade",
          title: app.tacsim.isAboardShip
            ? `Step ashore (+ship/leave) to sell ${localPayout.itemSummary}`
            : `Open Exchange to sell ${localPayout.itemSummary}`,
        };
      }
    }
    const destPort =
      curPort && primaryDestPort.toLowerCase() === curPort
        ? curPort === "stickney"
          ? "ceres"
          : "stickney"
        : primaryDestPort;
    const targetLow = destPort.toLowerCase();
    const routes = app.chart?.frame?.chart?.routes ?? [];
    const matched = routes.find(
      (r) =>
        r.venue.toLowerCase() === targetLow ||
        r.body.toLowerCase() === targetLow ||
        r.to.toLowerCase().includes(targetLow),
    );
    const passage = matched?.loaded ?? matched?.empty ?? null;
    if (!passage || (passage.burn_t <= 0 && passage.crew_days <= 0)) return null;
    const needFuelT = Math.ceil(passage.burn_t);
    const needStoresD = Math.ceil(passage.crew_days);
    const haveFuelT = Math.floor(Math.max(0, liveStowage.propellantKg ?? 0) / 1000);
    const haveStoresD = Math.max(0, Math.floor(liveStowage.provisionsCrewDays ?? 0));
    if (needFuelT > 0 && haveFuelT < needFuelT) {
      const addT = needFuelT - haveFuelT;
      return {
        text: app.tacsim.isAboardShip
          ? `Low Fuel +${addT}t · Ashore`
          : `Low Fuel +${addT}t → Exchange`,
        tone: "warn" as const,
        action: app.tacsim.isAboardShip ? "+ship/leave" : "ui:open_trade",
        title: `Need +${addT}t propellant for ${PORT_LABELS[targetLow] ?? destPort}`,
      };
    }
    if (needStoresD > 0 && haveStoresD < needStoresD) {
      const addD = needStoresD - haveStoresD;
      return {
        text: app.tacsim.isAboardShip
          ? `Low Stores +${addD}d · Ashore`
          : `Low Stores +${addD}d → Exchange`,
        tone: "warn" as const,
        action: app.tacsim.isAboardShip ? "+ship/leave" : "ui:open_trade",
        title: `Need +${addD}d provisions for ${PORT_LABELS[targetLow] ?? destPort}`,
      };
    }
    const realEta = passage.total_s > 0 ? formatRealTransitDuration(passage.total_s) : "";
    const shortDest = PORT_LABELS[targetLow] ?? destPort;
    return {
      text: `${preflightTag(true)} → ${shortDest}${realEta ? ` (${realEta})` : ""}`,
      tone: "info" as const,
      action: "ui:open_sailing",
      title: `Open Sailing Plan for ${shortDest}`,
    };
  });

  let torpedoSalvoCount = $state<1 | 2 | 4>(1);
  let spaceHailDraft = $state("");
  let selectedBridgeSeat = $state("command");
  let selectedAutopilotDest = $state("ceres");
  let spaceSlewYawDeg = $state(0);
  let spaceSlewPitchDeg = $state(0);
  let orbitalContactFilter = $state<OrbitalContactFilter>("all");
  let orbitalContactSort = $state<OrbitalContactSort>("range");

  const orbitalHolotankSummary = $derived(
    extractOrbitalHolotankSummary(app.picture?.spaceHolotankData),
  );
  const lockedOrbitalRole = $derived.by((): "derelict" | "friendly" | "neutral" | null => {
    const lid = (app.tacsim.spaceFire.lock?.id ?? app.tacsim.spaceFire.lockId ?? "").trim().toLowerCase();
    if (!lid) return null;
    const match = orbitalHolotankSummary.contacts.find((c) => c.id.toLowerCase() === lid);
    if (match) {
      if (match.isDerelict === true) return "derelict";
      if (match.isFriendly === true) return "friendly";
      if (!match.isHostile) return "neutral";
      return null;
    }
    const cockpitMatch = app.tacsim.spaceFire.cockpitContacts?.find(
      (c) => c.id.trim().toLowerCase() === lid,
    );
    if (!cockpitMatch) return null;
    if (cockpitMatch.kind === "derelict") return "derelict";
    const rel = cockpitMatch.relation.trim().toLowerCase();
    if (rel === "friend" || rel === "friendly" || rel === "ally" || rel === "own") {
      return "friendly";
    }
    if (rel !== "hostile" && rel !== "foe" && rel !== "enemy") {
      return "neutral";
    }
    return null;
  });
  const hasSpaceLock = $derived(Boolean(app.tacsim.spaceFire.lock || app.tacsim.spaceFire.lockId));
  const spaceCanMove = $derived(spaceSeatHasChannel(app.tacsim.spaceBridgeSeat, "movement"));
  const spaceCanSensors = $derived(spaceSeatHasChannel(app.tacsim.spaceBridgeSeat, "sensors"));
  const spaceCanFire = $derived(spaceSeatHasChannel(app.tacsim.spaceBridgeSeat, "fire"));
  /** The next contact that this station may approach (a rock) or lock (a ship). */
  function nextOrbitalTargetAfter(currentId: string | null, direction: 1 | -1) {
    return pickNextOrbitalTarget(
      app.picture.spaceHolotankData,
      currentId,
      direction,
      spaceBurnDry || !spaceCanMove,
      !spaceCanSensors,
    );
  }
  // Review B-210: Persist minimap radar zoom across orbital cruise unmount/remount transitions.
  let minimapRadarZoomIdx = $state<number>(1);
  const inActiveSpaceBubble = $derived(app.tacsim.spaceFlightMode === "bubble");
  const inDecoupledFreeFlight = $derived(app.tacsim.spaceFlightMode === "free_flight");
  function maneuverCmd(maneuver: SpaceManeuver): string {
    return buildSpaceManeuverCommand(maneuver, inDecoupledFreeFlight, app.picture?.spaceHolotankData);
  }
  // In a bubble the push is a standing order at half thrust until Cut Thrust. Only free flight takes
  // a short burn.
  const combatBurnButtons = $derived<{ id: SpaceManeuver; label: string }[]>([
    { id: "ahead", label: inDecoupledFreeFlight ? "Burn +5" : "Ahead 50%" },
    { id: "brake", label: inDecoupledFreeFlight ? "Brake -5" : "Brake 50%" },
    { id: "port", label: "Evade Port" },
    { id: "starboard", label: "Evade Stbd" },
    { id: "up", label: "Evade Up" },
    { id: "down", label: "Evade Down" },
  ]);
  const lockedOrbitalNonThreat = $derived(lockedOrbitalRole !== null);
  const lockedOrbitalKnownNonDerelict = $derived.by(() => {
    const lid = (app.tacsim.spaceFire.lock?.id ?? app.tacsim.spaceFire.lockId ?? "").trim().toLowerCase();
    if (!lid) return false;
    const match = orbitalHolotankSummary.contacts.find((c) => !c.isRock && c.id.toLowerCase() === lid);
    if (match !== undefined) return match.isDerelict !== true;
    const cockpitMatch = app.tacsim.spaceFire.cockpitContacts?.find(
      (c) => c.id.trim().toLowerCase() === lid,
    );
    return cockpitMatch !== undefined && cockpitMatch.kind !== "derelict";
  });
  const orbitalLeadFlightMs = $derived(pickBestBallisticFlightMs(app.tacsim.spaceFire.mounts));
  const orbitalLeadPip = $derived.by(() => {
    if (!orbitalLeadFlightMs || lockedOrbitalNonThreat) return null;
    const plot = computeOrbitalRadarPlot(
      app.picture?.spaceHolotankData,
      app.tacsim.spaceFire.lock?.id ?? app.tacsim.spaceFire.lockId,
      app.tacsim.spaceFire.yawDeg,
      1,
      orbitalLeadFlightMs,
    );
    return plot?.leadPip ?? null;
  });
  const combinedTorpedoThreat = $derived(
    summarizeCombinedTorpedoThreat(
      orbitalHolotankSummary,
      app.tacsim.spaceFire.cockpitContacts,
      app.tacsim.spaceFire.pdcMode,
      app.tacsim.spaceFire.mounts,
    ),
  );
  const filteredOrbitalContacts = $derived(
    sortOrbitalContacts(
      filterOrbitalContacts(orbitalHolotankSummary.contacts, orbitalContactFilter),
      orbitalContactSort,
    ),
  );
  const orbitalContactCounts = $derived.by(() => {
    const all = orbitalHolotankSummary.contacts.length;
    let hostile = 0;
    let ships = 0;
    let rocks = 0;
    for (const c of orbitalHolotankSummary.contacts) {
      if (c.isRock) rocks += 1;
      else {
        ships += 1;
        if (c.isHostile && !c.isDerelict) hostile += 1;
      }
    }
    return { all, hostile, ships, rocks } as const;
  });
  const nearestHostileOrbital = $derived(
    pickNearestHostileOrbitalContact(orbitalHolotankSummary.contacts),
  );
  const nearestDerelictOrbital = $derived(
    pickNearestDerelictOrbitalContact(orbitalHolotankSummary.contacts),
  );
  const spaceStrikeBands = $derived(
    evaluateSpaceBandDiagram(app.tacsim.spaceFire.lock?.facet ?? null),
  );
  const spaceStrikeBandInfo = $derived(
    app.tacsim.spaceFire.lock ? describeSpaceStrikeBand(app.tacsim.spaceFire.lock.facet) : null,
  );
  const spaceBurnDry = $derived(
    app.tacsim.spaceFire.deltaVMps !== null && app.tacsim.spaceFire.deltaVMps <= 0,
  );
  const spaceCombatReadiness = $derived(
    summarizeSpaceCombatReadiness(app.tacsim.spaceFire.mounts),
  );
  const spaceTorpedoInventory = $derived(
    summarizeTorpedoInventory(app.tacsim.spaceFire.mounts),
  );
  $effect(() => {
    const rem = spaceTorpedoInventory.totalRounds;
    const cur = untrack(() => torpedoSalvoCount);
    if (rem !== null && rem > 0 && cur > rem) {
      torpedoSalvoCount = rem >= 2 ? 2 : 1;
    }
  });
  const spaceLaserPosture = $derived(
    summarizeLaserPosture(app.tacsim.spaceFire.mounts),
  );
  const spaceBeamReadiness = $derived(
    summarizeBeamReadiness(app.tacsim.spaceFire.mounts),
  );
  const spaceSpinalInventory = $derived(
    summarizeSpinalInventory(app.tacsim.spaceFire.mounts),
  );
  const spacePdcInventory = $derived(
    summarizePointDefenseInventory(app.tacsim.spaceFire.mounts),
  );
  const spaceMiningBadge = $derived(
    formatSpaceMiningTelemetryBadge(app.tacsim.spaceFire.mining),
  );
  const activeSpaceThrustPreset = $derived.by(() => {
    const tp = app.tacsim.spaceFire.thrustPermille;
    for (const preset of [0, 250, 500, 750, 1000] as const) {
      if (Math.abs(tp - preset) <= 50) return preset;
    }
    return null;
  });
  const activeSpaceRollPreset = $derived.by(() => {
    const r = app.tacsim.spaceFire.rollDeg;
    if (r === null || !Number.isFinite(r)) return null;
    for (const preset of [-90, 0, 90, 180] as const) {
      const delta = ((((r - preset) % 360) + 540) % 360) - 180;
      if (Math.abs(delta) <= 15) return preset;
    }
    return null;
  });
  const activeSpaceDoctrine = $derived.by<"combat_ready" | "silent_running" | null>(() => {
    const em = (app.tacsim.spaceFire.emcon ?? "").trim().toLowerCase();
    if (em === "combat" && app.tacsim.spaceFire.pdcMode === "AUTO") return "combat_ready";
    if (em === "ghost" && app.tacsim.spaceFire.thrustPermille <= 10) return "silent_running";
    return null;
  });
  const isSpaceAttitudeZero = $derived.by(() => {
    const yaw = app.tacsim.spaceFire.yawDeg;
    const pitch = app.tacsim.spaceFire.pitchDeg;
    if (yaw === null || pitch === null || !Number.isFinite(yaw) || !Number.isFinite(pitch)) {
      return false;
    }
    const yDelta = ((((yaw % 360) + 540) % 360) - 180);
    return Math.abs(yDelta) <= 5 && Math.abs(pitch) <= 5;
  });
  const isSpaceAimBoreAligned = $derived.by(() => {
    const yaw = app.tacsim.spaceFire.yawDeg;
    const pitch = app.tacsim.spaceFire.pitchDeg;
    if (!lockedOrbitalAim || yaw === null || pitch === null) return false;
    return (
      computeProgradeAngleDeg(yaw, pitch, lockedOrbitalAim.bearingDeg, lockedOrbitalAim.pitchDeg) <= 5
    );
  });
  const isSpaceLeadBoreAligned = $derived.by(() => {
    const yaw = app.tacsim.spaceFire.yawDeg;
    const pitch = app.tacsim.spaceFire.pitchDeg;
    if (!orbitalLeadPip || yaw === null || pitch === null) return false;
    return (
      computeProgradeAngleDeg(yaw, pitch, orbitalLeadPip.bearingDeg, orbitalLeadPip.pitchDeg) <= 5
    );
  });
  const spaceFireSolution = $derived(
    spaceHullWrecked || dockingActive
      ? null
      : evaluateSpaceEngagementSolution(app.tacsim.spaceFire, lockedOrbitalNonThreat),
  );
  const spaceAlphaStrike = $derived(
    evaluateSpaceAlphaStrike(
      app.tacsim.spaceFire.mounts,
      app.tacsim.spaceFire.lock?.id ?? app.tacsim.spaceFire.lockId,
      torpedoSalvoCount,
    ),
  );
  const spaceVitals = $derived(evaluateSpaceShipVitals(app.tacsim.spaceFire));
  const spaceEngineering = $derived(
    evaluateSpaceEngineeringState(app.tacsim.spaceFire, {
      hullWrecked: spaceHullWrecked,
      dockingActive,
      seat: app.tacsim.spaceBridgeSeat,
    }),
  );
  const spaceBurnEndurance = $derived(
    evaluateSpaceBurnEndurance(
      app.picture?.spaceHolotankData,
      spaceVitals?.deltaVMps,
      spaceHullWrecked,
    ),
  );
  const spaceCombatAlerts = $derived(evaluateSpaceCombatAlerts(app.tacsim.spaceFire));
  const spaceAttitudeBadge = $derived(formatSpaceAttitudeBadge(app.tacsim.spaceFire));
  const spaceProgradeAlignment = $derived(classifyProgradeAlignment(app.tacsim.spaceFire));
  const spaceProgradeSlewCmd = $derived(buildProgradeSlewCommand(app.tacsim.spaceFire, false));
  const spaceRetrogradeSlewCmd = $derived(buildProgradeSlewCommand(app.tacsim.spaceFire, true));
  const spaceCanopyLandmarkBadge = $derived(
    formatNearestCanopyBodyBadge(app.tacsim.spaceFire.canopyBodies),
  );
  const spaceForceTally = $derived(summarizeSpaceForces(orbitalHolotankSummary.contacts));
  const spaceEmconAdvisory = $derived(
    evaluateSpaceEmconAdvisory(
      app.tacsim.spaceFire,
      orbitalHolotankSummary.hostileCount,
      combinedTorpedoThreat.count,
      lockedOrbitalNonThreat,
    ),
  );
  const lockedOrbitalClosingMps = $derived.by((): number | null => {
    const lid = (app.tacsim.spaceFire.lock?.id ?? app.tacsim.spaceFire.lockId ?? "").trim().toLowerCase();
    if (!lid) return null;
    const match = orbitalHolotankSummary.contacts.find((c) => c.id.toLowerCase() === lid);
    return typeof match?.closingMps === "number" ? match.closingMps : null;
  });
  const lockedOrbitalClosingBadge = $derived(formatClosingSpeedBadge(lockedOrbitalClosingMps));
  const spaceInterceptAdvisory = $derived(
    spaceHullWrecked || dockingActive
      ? null
      : evaluateSpaceInterceptAdvisory(
          app.tacsim.spaceFire,
          lockedOrbitalClosingMps,
          lockedOrbitalNonThreat,
        ),
  );
  const lockedOrbitalBurnBadge = $derived.by(() => {
    const lid = (app.tacsim.spaceFire.lock?.id ?? app.tacsim.spaceFire.lockId ?? "").trim().toLowerCase();
    if (!lid) return null;
    const match = orbitalHolotankSummary.contacts.find((c) => c.id.toLowerCase() === lid);
    const fromHolo = formatContactBurnBadge(match?.accelMps2);
    if (fromHolo) return fromHolo;
    const cc = (app.tacsim.spaceFire.cockpitContacts ?? []).find((c) => c.id.toLowerCase() === lid);
    return cc?.burning ? "Burning" : null;
  });
  const lockedOrbitalDeltaZKm = $derived.by((): number | null => {
    const lid = (app.tacsim.spaceFire.lock?.id ?? app.tacsim.spaceFire.lockId ?? "").trim().toLowerCase();
    if (!lid) return null;
    const match = orbitalHolotankSummary.contacts.find((c) => c.id.toLowerCase() === lid);
    return typeof match?.deltaZKm === "number" ? match.deltaZKm : null;
  });
  const lockedOrbitalAltBadge = $derived(formatAltitudeDeltaBadge(lockedOrbitalDeltaZKm));
  const lockedOrbitalAim = $derived.by((): { bearingDeg: number; pitchDeg: number } | null => {
    const lid = (app.tacsim.spaceFire.lock?.id ?? app.tacsim.spaceFire.lockId ?? "").trim().toLowerCase();
    if (!lid) return null;
    const match = orbitalHolotankSummary.contacts.find((c) => c.id.toLowerCase() === lid);
    if (
      match &&
      typeof match.bearingDeg === "number" &&
      typeof match.pitchDeg === "number"
    ) {
      return { bearingDeg: match.bearingDeg, pitchDeg: match.pitchDeg };
    }
    const cc = (app.tacsim.spaceFire.cockpitContacts ?? []).find((c) => c.id.toLowerCase() === lid);
    if (cc) {
      return { bearingDeg: cc.bearingDeg, pitchDeg: cc.pitchDeg };
    }
    return null;
  });
  const lockedSpinalAlignment = $derived(
    !spaceHullWrecked && lockedOrbitalAim && !lockedOrbitalNonThreat
      ? classifySpinalAlignment(
          app.tacsim.spaceFire,
          lockedOrbitalAim.bearingDeg,
          lockedOrbitalAim.pitchDeg,
        )
      : null,
  );
  const spaceCenterReticle = $derived(
    evaluateSpaceCenterReticle(
      app.tacsim.spaceFire,
      lockedOrbitalAim,
      combinedTorpedoThreat,
      spaceBurnEndurance?.gLoad ?? null,
      lockedOrbitalClosingMps,
      lockedOrbitalDeltaZKm,
      lockedOrbitalBurnBadge,
      orbitalHolotankSummary.pdcRangeKm,
      nearestHostileOrbital,
      lockedOrbitalNonThreat,
      lockedOrbitalRole,
    ),
  );
  const lockedClosureEta = $derived.by(() => {
    const lid = (app.tacsim.spaceFire.lock?.id ?? app.tacsim.spaceFire.lockId ?? "").trim().toLowerCase();
    if (!lid) return null;
    const match = orbitalHolotankSummary.contacts.find((c) => c.id.toLowerCase() === lid);
    const rangeM =
      app.tacsim.spaceFire.lock?.rangeM ??
      (typeof match?.rangeKm === "number" ? match.rangeKm * 1000 : null);
    return formatClosureEtaBadge(rangeM, match?.closingMps);
  });

  function slewSpaceAttitude(dYaw: number, dPitch: number, reset = false): void {
    if (reset) {
      spaceSlewYawDeg = 0;
      spaceSlewPitchDeg = 0;
    } else {
      const baseYaw = app.tacsim.spaceFire.yawDeg ?? spaceSlewYawDeg;
      const basePitch = app.tacsim.spaceFire.pitchDeg ?? spaceSlewPitchDeg;
      spaceSlewYawDeg = ((baseYaw + dYaw) % 360 + 360) % 360;
      spaceSlewPitchDeg = Math.max(-90, Math.min(90, basePitch + dPitch));
    }
    onCmd(buildAttitudeSlewCommand(spaceSlewYawDeg, spaceSlewPitchDeg));
  }
  type SpaceCombatLogFilter = "all" | "weapons" | "pdc" | "alerts";
  let spaceLogFilter = $state<SpaceCombatLogFilter>("all");
  function matchesSpaceLogFilter(
    ev: { kind: string },
    filter: SpaceCombatLogFilter,
  ): boolean {
    if (filter === "all") return true;
    const k = ev.kind;
    if (filter === "weapons") {
      return k === "beam" || k === "railgun" || k === "torpedo" || k === "impact";
    }
    if (filter === "pdc") return k === "pdc";
    return k !== "beam" && k !== "railgun" && k !== "torpedo" && k !== "impact" && k !== "pdc";
  }
  const spaceCombatLogCounts = $derived.by(() => {
    const evs = app.tacsim.spaceCombatEvents;
    let weapons = 0;
    let pdc = 0;
    let alerts = 0;
    for (const ev of evs) {
      if (matchesSpaceLogFilter(ev, "weapons")) weapons += 1;
      else if (matchesSpaceLogFilter(ev, "pdc")) pdc += 1;
      else alerts += 1;
    }
    return { all: evs.length, weapons, pdc, alerts };
  });
  const recentSpaceCombatEvents = $derived(
    app.tacsim.spaceCombatEvents
      .filter((ev) => matchesSpaceLogFilter(ev, spaceLogFilter))
      .slice(-4)
      .reverse(),
  );
  const spaceCombatTally = $derived(
    app.tacsim.spaceCombatTally ?? summarizeSpaceCombatEvents(app.tacsim.spaceCombatEvents),
  );
  const twice = secondPress(() => app);
  const LICENSE_BUY = "+license/buy go";
  const LICENSE_NAMES = "spends 2,500cr on a prospecting license";
  $effect(() => {
    if (spaceHullWrecked || dockingActive) twice.disarm();
  });
  let copiedSpaceLog = $state(false);
  let copiedSpaceLogTimer: ReturnType<typeof setTimeout> | null = null;

  function copySpaceEngagementLog(): void {
    const report = formatSpaceEngagementReport(
      orbitalHolotankSummary.bubbleTitle,
      spaceCombatTally,
      recentSpaceCombatEvents,
    );
    if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
      void navigator.clipboard.writeText(report).catch(() => {});
    }
    copiedSpaceLog = true;
    if (copiedSpaceLogTimer !== null) clearTimeout(copiedSpaceLogTimer);
    copiedSpaceLogTimer = setTimeout(() => {
      copiedSpaceLog = false;
      copiedSpaceLogTimer = null;
    }, 1800);
  }
  // B-116: the server says whether a customs picket holds the ship.
  const spacePicket = $derived(app.tacsim.spaceFire.picket ?? null);
  const spacePicketBlock = $derived(picketOrderBlock(spacePicket));
  let lastTriggeredSpacePulseSeq = 0;
  let lastSpaceCombatAudioSeq = 0;
  let lastLiveTorpedoCount = 0;
  let lastInPdcTorpCount = 0;
  let wasSpaceVitalsCritical = false;
  let spaceImpactHitmarker = $state<"hit" | "kill" | null>(null);
  let spaceImpactTimer: ReturnType<typeof setTimeout> | null = null;

  $effect(() => {
    return () => {
      if (copiedSpaceLogTimer !== null) {
        clearTimeout(copiedSpaceLogTimer);
        copiedSpaceLogTimer = null;
      }
      if (spaceImpactTimer !== null) {
        clearTimeout(spaceImpactTimer);
        spaceImpactTimer = null;
      }
    };
  });

  $effect(() => {
    const pulse = app.tacsim.lastSpaceCombatPulse;
    if (!pulse) {
      lastTriggeredSpacePulseSeq = 0;
      return;
    }
    if (pulse.seq === lastTriggeredSpacePulseSeq) return;
    lastTriggeredSpacePulseSeq = pulse.seq;
    stage?.triggerOrbitalWeaponPulse(pulse.kind, Boolean(pulse.isKill));
    if (pulse.kind === "impact") {
      spaceImpactHitmarker = pulse.isKill ? "kill" : "hit";
      if (spaceImpactTimer !== null) clearTimeout(spaceImpactTimer);
      spaceImpactTimer = setTimeout(() => {
        spaceImpactHitmarker = null;
        spaceImpactTimer = null;
      }, pulse.isKill ? 1400 : 850);
    }
  });

  $effect(() => {
    const torps = combinedTorpedoThreat.count;
    const inPdc = combinedTorpedoThreat.inPdcCount;
    if ((torps > lastLiveTorpedoCount && torps > 0) || (inPdc > lastInPdcTorpCount && inPdc > 0)) {
      tacsimAudio.playRedAlertKlaxon();
    }
    lastLiveTorpedoCount = torps;
    lastInPdcTorpCount = inPdc;
  });

  $effect(() => {
    const hull = app.tacsim.spaceFire.hullPct;
    const heat = app.tacsim.spaceFire.heatPermille;
    const crit = (hull !== null && hull < 30) || (heat !== null && heat >= 950);
    if (crit && !wasSpaceVitalsCritical) {
      tacsimAudio.playRedAlertKlaxon();
    }
    wasSpaceVitalsCritical = crit;
  });

  $effect(() => {
    const evts = app.tacsim.spaceCombatEvents;
    if (evts.length === 0) {
      lastSpaceCombatAudioSeq = 0;
      return;
    }
    const latest = evts[evts.length - 1];
    if (!latest) return;
    if (latest.seq < lastSpaceCombatAudioSeq) {
      lastSpaceCombatAudioSeq = 0;
    }
    if (latest.seq === lastSpaceCombatAudioSeq) return;
    const hadPrior = lastSpaceCombatAudioSeq > 0;
    lastSpaceCombatAudioSeq = latest.seq;
    if (hadPrior) {
      tacsimAudio.playForSpaceCombatEvent(latest.kind, latest.summary);
    }
  });

  function submitSpaceHail(): void {
    const lockId = app.tacsim.spaceFire.lock?.id ?? app.tacsim.spaceFire.lockId;
    if (!lockId) return;
    const msg = spaceHailDraft.trim();
    sendTacCmd(msg.length > 0 ? `+tac/hail ${lockId}=${msg}` : `+tac/hail ${lockId}`);
    spaceHailDraft = "";
  }

  const orbitalCollar = $derived(
    computeOrbitalMiningCollarState(app.tacsim.spaceFire, app.picture?.spaceHolotankData),
  );
  const orbitalCollarSpectralMarket = $derived(
    orbitalCollar?.spectral
      ? resolveSpectralOreMarket(orbitalCollar.spectral, app.tacsim.trade)
      : null,
  );
  let selectedMineFamily = $state<string>("");
  let selectedDroneCount = $state<number>(1);
  $effect(() => {
    void orbitalCollar?.rockId;
    selectedMineFamily = "";
  });
  const orbitalCollarFamilyOptions = $derived(
    orbitalCollar?.spectral
      ? getSpectralOreFamilyOptions(orbitalCollar.spectral, app.tacsim.trade)
      : [],
  );
  const activeMineFamilyOption = $derived(
    selectedMineFamily
      ? (orbitalCollarFamilyOptions.find((o) => o.familyToken === selectedMineFamily) ?? null)
      : null,
  );
  const orbitalCollarResolvedPrimaryCmd = $derived.by(() => {
    if (!orbitalCollar) return "";
    if (!orbitalCollar.matched || !activeMineFamilyOption) {
      return orbitalCollar.primaryActionCmd;
    }
    return orbitalCollar.laserActive
      ? buildMineDronesCommand(orbitalCollar.rockId, 1, activeMineFamilyOption.familyToken)
      : buildMineLaserCommand(orbitalCollar.rockId, activeMineFamilyOption.familyToken);
  });
  const orbitalCollarResolvedPrimaryLabel = $derived.by(() => {
    if (!orbitalCollar) return "";
    if (!spaceHullWrecked && !dockingActive && Boolean(orbitalHoldTelemetry?.isFull) && orbitalCollar.matched) {
      return "Hold Full — Return";
    }
    if (orbitalCollar.matched && activeMineFamilyOption && !orbitalCollar.laserActive) {
      return `Extract ${activeMineFamilyOption.oreLabel}`;
    }
    return orbitalCollar.primaryActionLabel;
  });
  const orbitalAssay = $derived(app.tacsim.orbitalClusterAssay ?? null);
  const orbitalDroneBayGuard = $derived(
    evaluateOrbitalDroneBayGuard(
      orbitalCollar,
      app.tacsim.spaceFire.mining?.maxDrones ?? orbitalAssay?.status?.maxDrones ?? 4,
      app.tacsim.spaceFire.mining?.isProspector ?? null,
    ),
  );
  const resolvedCollectorDroneCount = $derived(
    resolveCollectorDroneLaunchCount(
      selectedDroneCount,
      orbitalDroneBayGuard.freeSlots,
      orbitalDroneBayGuard.maxDrones,
    ),
  );
  const orbitalExtractionTel = $derived(
    evaluateOrbitalExtractionTelemetry(app.tacsim.spaceFire.mining, (fam) => {
      const q = resolveWashFamilyOreMarket(fam, app.tacsim.trade, app.tacsim.trade.stowage);
      return q && q.bestBidMinor > 0
        ? { bidMinor: q.bestBidMinor, portLabel: q.bestPortLabel }
        : null;
    }),
  );
  const miningBloomPermille = $derived(app.tacsim.spaceFire.mining?.bloomPermille ?? null);
  const orbitalBloomHeat = $derived(
    miningBloomPermille ??
      Math.max(
        orbitalAssay?.status?.frontierBloomHeat ?? 0,
        app.tacsim.spaceFire.mining?.frontierBloomHeat ?? 0,
      ),
  );
  const orbitalBloomLabel = $derived(
    miningBloomPermille !== null
      ? `Mining Bloom: ${Math.round(miningBloomPermille / 10)}%`
      : `Bloom Heat: ${orbitalBloomHeat}`,
  );
  const effectiveOrbitalZone = $derived(
    orbitalAssay?.zone && orbitalAssay.zone !== "unknown"
      ? orbitalAssay.zone
      : (app.tacsim.spaceFire.mining?.zone ?? "unknown"),
  );
  const orbitalLicenseReadiness = $derived.by(() => {
    const standing = parseAccountStandingLines(app.tacsim.accountStandingLines ?? []);
    const lic = standing.license;
    if (!lic) {
      return {
        tone: "info" as const,
        pillLabel: "License: Unchecked",
        buttonLabel: "Check License",
        command: "+license",
        disabled: false,
        showButton: true,
      };
    }
    if (lic.state === "active") {
      const daysText = lic.daysLeft !== null && lic.daysLeft > 0 ? ` (${lic.daysLeft}d)` : "";
      return {
        tone: "ok" as const,
        pillLabel: `License: Active${daysText}`,
        buttonLabel: null,
        command: null,
        disabled: false,
        showButton: false,
      };
    }
    if (lic.state === "grace") {
      return {
        tone: "warn" as const,
        pillLabel: "License: Grace — Renew",
        buttonLabel: "Renew License",
        command: "+license/buy go",
        disabled: false,
        showButton: true,
      };
    }
    if (lic.state === "preview") {
      return {
        tone: "warn" as const,
        pillLabel: lic.badgeLabel || "License Quote",
        buttonLabel: "Buy License",
        command: "+license/buy go",
        disabled: false,
        showButton: true,
      };
    }
    if (lic.state === "suspended") {
      return {
        tone: "bad" as const,
        pillLabel: "License: Suspended",
        buttonLabel: "License Suspended",
        command: null,
        disabled: true,
        showButton: true,
      };
    }
    return {
      tone: "bad" as const,
      pillLabel: `${lic.badgeLabel || "No License"} (2,500cr)`,
      buttonLabel: "Buy License",
      command: "+license/buy go",
      disabled: false,
      showButton: true,
    };
  });
  const orbitalOreSaleMinor = (goodId: string, tonnes: number): number =>
    bulletinSaleValueMinor(app.tacsim.trade, goodId, tonnes);
  const activeCollarAssay = $derived.by(() => {
    if (!orbitalCollar || !orbitalAssay?.rocks) return null;
    const assay = orbitalAssay.rocks[orbitalCollar.rockId.toUpperCase()];
    if (!assay) return null;
    const reservesShort = formatOrbitalRockReservesShort(assay);
    const valMinor = evaluateOrbitalRockAssayValueMinor(assay, orbitalOreSaleMinor);
    return {
      assay,
      reservesShort,
      estValueCr: valMinor > 0 ? Math.round(valMinor / 100) : 0,
    };
  });
  // Review B-141: Check depletion against the selected ore family when one is active, not only total reserves.
  const activeCollarRockDepleted = $derived(
    isOrbitalRockFamilyDepleted(activeCollarAssay?.assay, activeMineFamilyOption?.familyToken),
  );
  const activeCollarTotalDepleted = $derived(
    Boolean(activeCollarAssay && activeCollarAssay.assay.totalReserveTonnes <= 0),
  );
  // Review B-141: Ship carries a single mining laser; disable Extract when it is already cycling on another rock.
  const laserBusyOtherRock = $derived(
    Boolean(
      orbitalCollar?.anyLaserActive &&
        !orbitalCollar?.laserActive &&
        orbitalCollar?.activeLaserRock,
    ),
  );
  const effectiveCollarTenureKind = $derived(
    activeCollarAssay?.assay.tenureKind ?? orbitalCollar?.tenureKind ?? undefined,
  );
  const effectiveCollarTenureLabel = $derived.by((): string | null => {
    if (activeCollarAssay?.assay.tenureLabel) return activeCollarAssay.assay.tenureLabel;
    const tk = orbitalCollar?.tenureKind;
    if (!tk) return null;
    if (tk === "commons") return "Commons";
    if (tk === "open") return "Open";
    if (tk === "yours") return "Your Claim";
    if (tk === "held") {
      return orbitalCollar?.tenureHolder ? `Held by ${orbitalCollar.tenureHolder}` : "Held";
    }
    return null;
  });
  const activeCollarRockBloomRisk = $derived(
    Boolean(
      !activeCollarRockDepleted &&
        effectiveCollarTenureKind &&
        isOrbitalRockBloomRisk(effectiveOrbitalZone, effectiveCollarTenureKind),
    ),
  );
  const orbitalAssayRanking = $derived(
    rankOrbitalClusterAssays(orbitalAssay, orbitalOreSaleMinor),
  );
  const bestAssayedRockAction = $derived.by(() => {
    const best = orbitalAssayRanking?.bestPick;
    if (!best) return null;
    const activeRockUpper = (orbitalCollar?.rockId ?? "").trim().toUpperCase();
    const isMatchedBest = Boolean(orbitalCollar?.matched && activeRockUpper === best.rockId);
    const valText = best.estValueCr > 0 ? ` (~${best.estValueCr}cr)` : ` (${best.assay.totalReserveTonnes}t)`;
    return {
      ...best,
      isMatchedBest,
      label: isMatchedBest ? `On Best Assay: Rock ${best.rockId}` : `Best Assay: Rock ${best.rockId}${valText}`,
      command: `+helm/approach ${best.rockId}`,
    };
  });
  const collarStakeBlockReason = $derived.by((): string | null => {
    const kind = effectiveCollarTenureKind;
    if (kind === "commons") return "Block is Core commons — cannot stake a claim";
    if (kind === "yours") return "You already hold the claim on this block";
    if (kind === "held") return `Block is ${effectiveCollarTenureLabel ?? "held"} — use Contest Claim`;
    return null;
  });
  const collarContestBlockReason = $derived.by((): string | null => {
    const kind = effectiveCollarTenureKind;
    if (kind === "commons") return "Block is Core commons — cannot contest";
    if (kind === "open") return "Block is open — use Stake Claim instead";
    if (kind === "yours") return "You already hold the claim on this block";
    if (kind === "held" && orbitalCollar?.contestable === false && !activeCollarAssay) {
      return "Claim is not within the 30-day Registry contest window";
    }
    return null;
  });
  const orbitalAssayRockRows = $derived.by(() => {
    const rocks = orbitalAssay?.rocks;
    if (!rocks) return [];
    return Object.values(rocks)
      .sort((a, b) => a.rockId.localeCompare(b.rockId))
      .map((assay) => {
        const valMinor = evaluateOrbitalRockAssayValueMinor(assay, orbitalOreSaleMinor);
        return {
          assay,
          reservesShort: formatOrbitalRockReservesShort(assay),
          estValueCr: valMinor > 0 ? Math.round(valMinor / 100) : 0,
        };
      });
  });
  const orbitalClusterRocks = $derived(
    extractOrbitalClusterRocks(app.tacsim.spaceFire, app.picture?.spaceHolotankData).map((rk) => ({
      ...rk,
      market: resolveSpectralOreMarket(rk.spectral, app.tacsim.trade),
      assay: orbitalAssay?.rocks?.[rk.rockId.toUpperCase()] ?? null,
    })),
  );
  const topValueClusterRock = $derived.by(() => {
    let best: (typeof orbitalClusterRocks)[number] | null = null;
    for (const rk of orbitalClusterRocks) {
      if (!rk.market || rk.market.bestBidMinor <= 0) continue;
      if (!best || !best.market) {
        best = rk;
        continue;
      }
      if (rk.market.bestBidMinor > best.market.bestBidMinor) {
        best = rk;
      } else if (rk.market.bestBidMinor === best.market.bestBidMinor) {
        const rkRange = rk.rangeM ?? Number.MAX_SAFE_INTEGER;
        const bestRange = best.rangeM ?? Number.MAX_SAFE_INTEGER;
        if (rkRange < bestRange || (rkRange === bestRange && rk.rockId < best.rockId)) {
          best = rk;
        }
      }
    }
    return best;
  });
  const orbitalNextRock = $derived(
    orbitalCollar
      ? pickNextOrbitalRock(app.tacsim.spaceFire, app.picture?.spaceHolotankData, orbitalCollar.rockId)
      : null,
  );
  const orbitalHoldTelemetry = $derived.by(() => {
    const st =
      app.tacsim.ambient?.ownStowage ??
      app.tacsim.ambient?.stowage ??
      app.tacsim.trade?.stowage ??
      null;
    if (!st || !st.cargoMaxKg || st.cargoMaxKg <= 0) return null;
    const maxT = Math.round(st.cargoMaxKg / 1000);
    const usedT = Math.floor(Math.max(0, st.cargoKg) / 1000);
    const freeT = Math.max(0, maxT - usedT);
    return { usedT, maxT, freeT, isFull: freeT <= 0 };
  });
  const orbitalCollarHoldUpsideCr = $derived.by(() => {
    if (
      !orbitalCollarSpectralMarket ||
      orbitalCollarSpectralMarket.bestBidMinor <= 0 ||
      !orbitalHoldTelemetry ||
      orbitalHoldTelemetry.isFull ||
      orbitalHoldTelemetry.freeT <= 0
    ) {
      return null;
    }
    return Math.round(
      (orbitalHoldTelemetry.freeT * orbitalCollarSpectralMarket.bestBidMinor) / 100,
    );
  });
  const orbitalOreReturn = $derived.by(() => {
    const inClusterOrFlight =
      orbitalClusterRocks.length > 0 ||
      Boolean(orbitalCollar) ||
      (!app.tacsim.ambient?.docked && showOrbitalCruise3D);
    if (!inClusterOrFlight) return null;
    const st =
      app.tacsim.ambient?.ownStowage ??
      app.tacsim.ambient?.stowage ??
      app.tacsim.trade?.stowage ??
      null;
    if (!st) return null;
    return evaluateOrbitalOreHoldReturn(st, app.tacsim.trade);
  });
  const bestReadyMountId = $derived(
    pickBestReadySpaceMountId(
      app.tacsim.spaceFire.mounts,
      !lockedOrbitalNonThreat &&
        (app.tacsim.spaceFire.lock !== null || app.tacsim.spaceFire.lockId !== null),
    ),
  );
  const activeTradeDeltas = $derived(app.tacsim.tradeDeltas ?? []);

  function planQuestDestination(): void {
    if (!questDest || spaceHullWrecked || dockingActive) return;
    app.tacsim.selectedDestination = questDest.portId;
    onCmd(`+ship/plan ${questDest.portId}`);
  }

  function handleQuestDestChipClick(): void {
    if (questRecoverRigFirst || helmMissingMinedOre) {
      onCmd("+tv/1 recover go");
      return;
    }
    if (arrivedAtQuestDest || helmOriginRestock || helmOriginBuyCargo) {
      if (spaceHullWrecked || dockingActive || isUnderWay) return;
      onCmd("+ship/leave");
      return;
    }
    planQuestDestination();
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
    onCmd("+chart/ground");
  }

  // Wave 209 + 210: Unified `[Tab]` / `[Shift+Tab]` orbital target cycling & `[Z]` Bridge Holo-Tank zoom cycle
  function onSceneWindowKeyDown(ev: KeyboardEvent): void {
    if (
      ev.defaultPrevented ||
      ev.isComposing ||
      ev.ctrlKey ||
      ev.altKey ||
      ev.metaKey
    ) {
      return;
    }
    const tgt = ev.target as HTMLElement | null;
    if (isTextField(tgt)) {
      return;
    }
    // Review B-03: Never hijack Space, Enter, or Tab while an interactive control has focus.
    const interactiveFocused = isInteractiveControl(tgt);
    if (
      interactiveFocused &&
      (ev.key === " " || ev.key === "Spacebar" || ev.key === "Enter" || ev.key === "Tab")
    ) {
      return;
    }
    if (
      app.tacsim.activeModal !== null ||
      app.quests.hasOpenOverlay ||
      app.requests.current !== null ||
      app.screens.helpOpen ||
      app.screens.paletteOpen ||
      dialogIsOpen()
    ) {
      return;
    }
    if (dockingActive) {
      if (ev.key === "Backspace" && !ev.repeat) {
        ev.preventDefault();
        onCmd("+helm/dock abort");
      }
      return;
    }
    if ((ev.key === "i" || ev.key === "I") && !ev.repeat && app.tacsim.available) {
      // Do not shadow a room's single-letter exit `i` if one exists
      if (!app.screens?.exits?.has?.("i")) {
        ev.preventDefault();
        app.tacsim.openInventoryModal();
        return;
      }
    }
    if (showBridgeHoloZoomToggle && (ev.key === "z" || ev.key === "Z") && !ev.repeat) {
      ev.preventDefault();
      bridgeHoloZoom = ((bridgeHoloZoom + 1) % 3) as 0 | 1 | 2;
      return;
    }
    if (!(showBridgeVisor || showOrbitalCruise3D)) {
      return;
    }
    if (spaceHullWrecked) {
      return;
    }
    if (ev.key === "Tab") {
      // Review B-03: Only cycle orbital targets on Tab when focus is on the body or visor itself.
      const onVisorOrBody =
        tgt === null ||
        tgt === document.body ||
        tgt === document.documentElement ||
        (typeof tgt.closest === "function" &&
          Boolean(tgt.closest(".visor-canvas, .stage-wrap")));
      if (interactiveFocused || !onVisorOrBody) return;
      const currentId =
        app.tacsim.spaceFire.lockId ??
        app.tacsim.spaceFire.mining?.approachingRock ??
        app.tacsim.spaceFire.mining?.matchedRock ??
        lastCycledOrbitalId;
      const next = nextOrbitalTargetAfter(currentId, ev.shiftKey ? -1 : 1);
      if (!next) return;
      ev.preventDefault();
      lastCycledOrbitalId = next.target.id;
      sendTacCmd(orbitalTargetCommand(next.target));
      return;
    }
    if (showTacticalStrip && !ev.repeat) {
      const aimCmd =
        orbitalLeadPip?.command ??
        (lockedOrbitalAim
          ? buildAttitudeSlewCommand(lockedOrbitalAim.bearingDeg, lockedOrbitalAim.pitchDeg)
          : null);
      const action = resolveSpaceBridgeHotkey(
        ev.key,
        app.tacsim.spaceFire,
        torpedoSalvoCount,
        aimCmd,
        lockedOrbitalNonThreat,
        dockingActive,
        orbitalCollar,
        app.tacsim.spaceBridgeSeat,
      );
      if (action && action.commands.length > 0) {
        ev.preventDefault();
        for (const cmd of action.commands) {
          if (action.isTactical) sendTacCmd(cmd);
          else onCmd(cmd);
        }
      }
    }
  }
</script>

<svelte:window onkeydown={onSceneWindowKeyDown} />

{#snippet lockGuidanceButton(order: SpaceLockGuidance, label: string)}
  {@const gate = app.tacsim.spaceGuidanceGates[order]}
  <button
    type="button"
    class="qbtn"
    class:active={app.tacsim.spaceGuidanceMode === order}
    aria-pressed={app.tacsim.spaceGuidanceMode === order}
    disabled={!gate.can}
    title={gate.can ? `+helm/guidance ${order}` : (gate.why ?? "")}
    onclick={() => onCmd(`+helm/guidance ${order}`)}>{label}</button
  >
{/snippet}

{#snippet damagePill(fault: SpaceSubsystemDamageItem)}
  <span
    class="sv-pill"
    class:warn={fault.state !== "patched"}
    aria-label={`${fault.label.toLowerCase()} damage`}
    >{fault.label}
    {fault.state === "open"
      ? "damaged"
      : fault.state === "patching"
        ? `patching ${fault.remainingSec}s`
        : "patched"}</span
  >
{/snippet}

{#if app.tacsim.available}
  <div class="port-bar" role="toolbar" aria-label="port and ship actions">
    <button
      type="button"
      class="btn3d"
      class:on={app.tacsim.view3dOpen}
      onclick={() => app.tacsim.toggle3dView()}
      title="Toggle 3D station & ship interior viewport"
    >
      {app.tacsim.view3dOpen ? "3D ON" : "3D VIEW"}
    </button>

    <button
      type="button"
      class="btn3d"
      class:on={app.tacsim.activeModal === "inventory"}
      onclick={() => app.tacsim.openInventoryModal()}
      title="Open Cargo Hold & Inventory Manifest [I]"
    >
      Cargo [I]{#if liveStowage && (liveStowage.cargoLines?.length ?? 0) > 0}{" "}({liveStowage.cargoLines.length}){/if}
    </button>

    <button
      type="button"
      class="btn3d"
      class:on={app.tacsim.activeModal === "avatar"}
      onclick={() => app.tacsim.openModal("avatar")}
      title="Customize 3D character avatar (synced to other players)"
    >
      Avatar
    </button>

    <button
      type="button"
      class="btn3d"
      class:on={app.tacsim.activeModal === "world"}
      onclick={() => app.tacsim.openModal("world")}
      title="Open World Affairs Desk: Factions, Standing, Progress Clocks, Territory & Chronicle"
    >
      World
    </button>

    <button
      type="button"
      class="btn3d"
      class:on={app.tacsim.activeModal === "squad"}
      onclick={() => app.tacsim.openModal("squad")}
      title="Open Squad & Captain's Log: Party/Squadron, Hull Black Box, Customs Law & Notes"
    >
      Squad
    </button>

    {#if showBridgeHoloZoomToggle}
      <button
        type="button"
        class="btn3d"
        class:on={bridgeHoloZoom > 0}
        aria-pressed={bridgeHoloZoom > 0}
        onclick={() => {
          bridgeHoloZoom = ((bridgeHoloZoom + 1) % 3) as 0 | 1 | 2;
        }}
        title="Cycle Bridge Holo-Tank 3D close-up magnification [Z] (1× / 1.8× / 2.8×)"
      >
        {bridgeHoloZoom === 0 ? "Holo Zoom: 1× [Z]" : bridgeHoloZoom === 1 ? "Holo Zoom: 1.8× [Z]" : "Holo Zoom: 2.8× [Z]"}
      </button>
    {/if}

    {#if app.tacsim.isAboardShip && app.tacsim.ambient.hullName}
      <span class="hull-pill" aria-label="ship vitals summary">
        {#if activeVoyage}
          {app.tacsim.ambient.hullName} · → {activeVoyage.destination}{liveVoyageEtaText ? ` · ${liveVoyageEtaText}` : ""}
        {:else}
          {app.tacsim.ambient.hullName} · {app.tacsim.ambient.docked ? "Docked" : "Under Way"}{#if liveStowage}{" "}· Fuel {Math.floor(Math.max(0, liveStowage.propellantKg ?? 0) / 1000)}/{Math.round(Math.max(0, liveStowage.propellantMaxKg ?? 0) / 1000)}t · Stores {Math.max(0, Math.floor(liveStowage.provisionsCrewDays ?? 0))}d · Hold {Math.floor(Math.max(0, liveStowage.cargoKg ?? 0) / 1000)}/{Math.round(Math.max(0, liveStowage.cargoMaxKg ?? 0) / 1000)}t{/if}
        {/if}
      </span>
    {:else if app.tacsim.ambient.ownHullName}
      <span class="hull-pill" aria-label="ship vitals summary">
        {app.tacsim.ambient.ownHullName} · {app.tacsim.ambient.ownHullDockedHere ? "Cradled Here" : "Away"}{#if liveStowage}{" "}· Fuel {Math.floor(Math.max(0, liveStowage.propellantKg ?? 0) / 1000)}/{Math.round(Math.max(0, liveStowage.propellantMaxKg ?? 0) / 1000)}t · Stores {Math.max(0, Math.floor(liveStowage.provisionsCrewDays ?? 0))}d · Hold {Math.floor(Math.max(0, liveStowage.cargoKg ?? 0) / 1000)}/{Math.round(Math.max(0, liveStowage.cargoMaxKg ?? 0) / 1000)}t{/if}
      </span>
    {/if}

    {#if inVehicleBay && questMining}
      <button
        type="button"
        class="quest-dest-chip"
        class:arrived={questOreHoldReady}
        class:recover={questRecoverRigFirst}
        class:warn={!questRecoverRigFirst && !questOreHoldReady && Boolean(helmPreExpeditionRestock)}
        onclick={() => handleAction("ui:open_rig")}
        title={helmPreExpeditionRestock && !questRecoverRigFirst && !questOreHoldReady
          ? `Check hold before undocking: Restock ${helmPreExpeditionRestock.commoditySlug} at ${helmPreExpeditionRestock.roomName} (+ship/leave)`
          : `Open Dray-P Prospector Rig Cradle for ${questMining.questTitle}`}
      >
        {#if questRecoverRigFirst}
          <span class="qdest-tag">[RECOVER RIG FIRST]</span>{" "}Rig: {questMining.scanDone ? "✓" : "○"} Scan · {questMining.soundDone ? "✓" : "○"} Sound · {questMining.mineDone ? "✓" : "○"} {questMining.targetOreSlug}{questStepTag}
        {:else if questOreHoldReady}
          <span class="qdest-tag">[ORE HOLD READY]</span>{" "}Rig: {questMining.scanDone ? "✓" : "○"} Scan · {questMining.soundDone ? "✓" : "○"} Sound · {questMining.mineDone ? "✓" : "○"} {questMining.targetOreSlug}{questStepTag}
        {:else if helmPreExpeditionRestock}
          <span class="qdest-tag">[CHECK HOLD]</span>{" "}Rig: Restock {helmPreExpeditionRestock.commoditySlug} at {helmPreExpeditionRestock.roomName} · +ship/leave{questStepTag}
        {:else}
          <span class="qdest-tag">[QUEST]</span>{" "}Rig: {questMining.scanDone ? "✓" : "○"} Scan · {questMining.soundDone ? "✓" : "○"} Sound · {questMining.mineDone ? "✓" : "○"} {questMining.targetOreSlug}{questStepTag}
        {/if}
      </button>
    {:else if app.tacsim.isAboardShip && questDest}
      <button
        type="button"
        class="quest-dest-chip"
        class:arrived={arrivedAtQuestDest || questOreHoldReady}
        class:recover={questRecoverRigFirst}
        class:warn={!questRecoverRigFirst && helmPreflight !== null && !helmPreflight.stocked}
        onclick={handleQuestDestChipClick}
        title={questRecoverRigFirst
          ? `Recover mining rig so mined ${questMining?.targetOreSlug ?? "ore"} transfers into ship hold (+tv/1 recover go)`
          : arrivedAtQuestDest
            ? `Docked at ${questDest.portLabel} — cycle ashore (+ship/leave)`
            : helmPreflight && !helmPreflight.stocked
              ? `Check hold before undocking: ${helmPreflightHint}${helmOriginRestock || helmOriginBuyCargo ? "" : helmMissingMinedOre ? "" : ` (+ship/plan ${questDest.portId})`}`
              : `Plan quest route to ${questDest.portLabel} (+ship/plan ${questDest.portId})`}
      >
        {#if questRecoverRigFirst}
          <span class="qdest-tag">[RECOVER RIG FIRST]</span>{" "}Recover Rig (+tv/1 recover go){questStepTag}
        {:else if arrivedAtQuestDest}
          <span class="qdest-tag">[QUEST ARRIVED]</span>{" "}At {questDest.portLabel} · +ship/leave{questStepTag}
        {:else}
          <span class="qdest-tag">{questOreHoldReady ? "[ORE HOLD READY]" : "[QUEST]"}</span>{" "}Dest: {questDest.portLabel}{questStepTag}{helmPreflight ? (helmPreflight.stocked ? ` · ${preflightTag(true)}` : helmOriginRestock ? ` · [CHECK HOLD] · Restock ${helmOriginRestock.commoditySlug} (+ship/leave)` : helmOriginBuyCargo ? ` · [CHECK HOLD] · Buy ${helmPreflight.cargoLabel} (+ship/leave)` : helmMissingMinedOre ? " · [CHECK HOLD] · +tv/1 recover go" : " · [CHECK HOLD]") : ""}
        {/if}
      </button>
    {:else if app.tacsim.isAboardShip && questMining && !questMining.mineDone}
      <button
        type="button"
        class="quest-dest-chip"
        class:warn={Boolean(helmPreExpeditionRestock)}
        onclick={() => (helmPreExpeditionRestock ? onCmd("+ship/leave") : openQuestGroundChart())}
        title={helmPreExpeditionRestock
          ? `Check hold before undocking: Restock ${helmPreExpeditionRestock.commoditySlug} at ${helmPreExpeditionRestock.roomName} (+ship/leave)`
          : `Open Ground Chart (${questMining.recommendedFamily.toUpperCase()} wash) to pick a landing site`}
      >
        <span class="qdest-tag">[QUEST]</span>{" "}Mine {questMining.targetOreSlug}{#if helmPreExpeditionRestock}{questStepTag} · [CHECK HOLD] · +ship/leave{:else}{" "}· Ground Chart{questStepTag}{/if}
      </button>
    {/if}
  </div>

  {#if activeTradeDeltas.length > 0}
    <div class="trade-delta-toasts" role="status" aria-live="polite" aria-label="trade delta feedback">
      {#each activeTradeDeltas as delta (delta.id)}
        <button
          type="button"
          class="delta-chip"
          class:pos={delta.positive}
          class:neg={!delta.positive}
          data-kind={delta.kind}
          onclick={() => app.tacsim.dismissTradeDelta?.(delta.id)}
          title="Dismiss update"
        >
          {delta.text}
        </button>
      {/each}
    </div>
  {/if}

  {#if berthReadiness}
    <div
      class="berth-readiness-strip"
      class:warn={!berthReadiness.ready}
      role="status"
      aria-label="berth pre-boarding readiness"
    >
      <div class="br-copy">
        <span class="br-badge">{berthReadiness.ready ? preflightTag(true) : "Berth Check"}</span>
        <span class="br-text">
          → <strong>{berthReadiness.destLabel}</strong>:{" "}
          {#if berthReadiness.ready}
            Empty hull: Fuel {berthReadiness.haveFuelT}/{berthReadiness.needFuelT}t · Stores {berthReadiness.haveStoresD}/{berthReadiness.needStoresD}d{#if berthReadiness.realEta}{" "}· {berthReadiness.realEta}{/if}{#if berthReadiness.transitDays}{" "}(~{berthReadiness.transitDays}d){/if}{#if berthReadiness.cargoPayout}{" "}· <span class="br-payout">Cargo ~{Math.floor(berthReadiness.cargoPayout.estGrossMinor / 100)}cr</span>{:else if berthReadiness.holdEmpty}{" "}· <span class="br-empty">Hold empty</span>{/if}
          {:else}
            {#if berthReadiness.lowFuel}Low fuel {berthReadiness.haveFuelT}/{berthReadiness.needFuelT}t (+{berthReadiness.needFuelAdd}t){/if}{#if berthReadiness.lowFuel && berthReadiness.lowStores}{" "}·{" "}{/if}{#if berthReadiness.lowStores}Low stores {berthReadiness.haveStoresD}/{berthReadiness.needStoresD}d (+{berthReadiness.needStoresAdd}d){/if}
          {/if}
        </span>
      </div>
      <div class="br-btns">
        {#if !berthReadiness.ready}
          <button
            type="button"
            class="qbtn"
            data-tone="warn"
            onclick={() => app.tacsim.openModal("trade")}
          >
            Open Exchange (Top Up)
          </button>
          <button
            type="button"
            class="qbtn"
            onclick={() => onCmd("+ship/board")}
          >
            Board Anyway (+ship/board)
          </button>
        {:else}
          <button
            type="button"
            class="qbtn"
            onclick={() => onCmd("+ship/board")}
          >
            Board Ship (+ship/board)
          </button>
        {/if}
      </div>
    </div>
  {/if}

  {#if app.tacsim.view3dOpen}
    {#if showBridgeVisor}
      <div class="helm-visor">
        <div class="visor-bar">
          <span class="visor-title">
            {#if spaceHullWrecked}
              Bridge Visor · Hull Wrecked
            {:else if dockingActive}
              Bridge Visor · 6-DOF Docking
            {:else if isUnderWay && activeVoyage}
              Bridge Visor · {voyageFlipPhase.shortTag} → {activeVoyage.destination} ({liveVoyageEtaText}){#if liveVoyageFlipCountdown}{" "}· {liveVoyageFlipCountdown.label}{/if}{#if transitCargoPayout}{" "}· Cargo ~{Math.floor(transitCargoPayout.estGrossMinor / 100)}cr{/if}
            {:else}
              Bridge Flight Deck · Docked
            {/if}
          </span>
          {#if !isUnderWay && liveRoutePreflight}
            <span
              class="route-preflight-pill"
              class:warn={!liveRoutePreflight.ready}
              role="status"
              aria-label="live route fuel preflight"
            >
              {#if liveRoutePreflight.ready}
                {preflightTag(true)} Empty hull: Fuel {liveRoutePreflight.haveFuelT}/{liveRoutePreflight.needFuelT}t · Stores {liveRoutePreflight.haveStoresD}/{liveRoutePreflight.needStoresD}d{#if liveRoutePreflight.realEta}{" "}· {liveRoutePreflight.realEta}{/if}{#if liveRoutePreflight.transitDays}{" "}(~{liveRoutePreflight.transitDays}d){/if}{#if bridgeCargoPayout}{" "}· Cargo ~{Math.floor(bridgeCargoPayout.estGrossMinor / 100)}cr{:else if isBridgeHoldEmptyForCorridor}{" "}· Hold empty{/if}
              {:else}
                {#if liveRoutePreflight.lowFuel}Low fuel {liveRoutePreflight.haveFuelT}/{liveRoutePreflight.needFuelT}t (+{liveRoutePreflight.needFuelT - liveRoutePreflight.haveFuelT}t){/if}{#if liveRoutePreflight.lowFuel && liveRoutePreflight.lowStores} · {/if}{#if liveRoutePreflight.lowStores}Low stores {liveRoutePreflight.haveStoresD}/{liveRoutePreflight.needStoresD}d{/if}
              {/if}
            </span>
          {/if}
          {#if questDest}
            <button
              type="button"
              class="quest-dest-chip"
              class:arrived={arrivedAtQuestDest || questOreHoldReady}
              class:recover={questRecoverRigFirst}
              class:warn={!questRecoverRigFirst && helmPreflight !== null && !helmPreflight.stocked}
              onclick={handleQuestDestChipClick}
              title={questRecoverRigFirst
                ? `Recover mining rig so mined ${questMining?.targetOreSlug ?? "ore"} transfers into ship hold (+tv/1 recover go)`
                : arrivedAtQuestDest
                  ? `Docked at ${questDest.portLabel} — cycle ashore (+ship/leave)`
                  : helmPreflight && !helmPreflight.stocked
                    ? `Check hold before undocking: ${helmPreflightHint}${helmOriginRestock || helmOriginBuyCargo || helmMissingMinedOre ? "" : ` (+ship/plan ${questDest.portId})`}`
                    : `Plan quest route to ${questDest.portLabel} (+ship/plan ${questDest.portId})`}
            >
              {#if questRecoverRigFirst}
                <span class="qdest-tag">[RECOVER RIG FIRST]</span>{" "}Recover Rig (+tv/1 recover go){questStepTag}
              {:else if arrivedAtQuestDest}
                <span class="qdest-tag">[QUEST ARRIVED]</span>{" "}At {questDest.portLabel} · +ship/leave{questStepTag}
              {:else}
                <span class="qdest-tag">{questOreHoldReady ? "[ORE HOLD READY]" : "[QUEST]"}</span>{" "}Dest: {questDest.portLabel}{questStepTag}{helmPreflight ? (helmPreflight.stocked ? ` · ${preflightTag(true)}` : helmOriginRestock ? ` · [CHECK HOLD] · Restock ${helmOriginRestock.commoditySlug} (+ship/leave)` : helmOriginBuyCargo ? ` · [CHECK HOLD] · Buy ${helmPreflight.cargoLabel} (+ship/leave)` : helmMissingMinedOre ? " · [CHECK HOLD] · +tv/1 recover go" : " · [CHECK HOLD]") : ""}
              {/if}
            </button>
          {:else if questMining && !questMining.mineDone}
            <button
              type="button"
              class="quest-dest-chip"
              class:warn={Boolean(helmPreExpeditionRestock)}
              onclick={() => (helmPreExpeditionRestock ? onCmd("+ship/leave") : openQuestGroundChart())}
              title={helmPreExpeditionRestock
                ? `Check hold before undocking: Restock ${helmPreExpeditionRestock.commoditySlug} at ${helmPreExpeditionRestock.roomName} (+ship/leave)`
                : `Open Ground Chart (${questMining.recommendedFamily.toUpperCase()} wash) to pick a landing site`}
            >
              <span class="qdest-tag">[QUEST]</span>{" "}Mine {questMining.targetOreSlug}{#if helmPreExpeditionRestock}{questStepTag} · [CHECK HOLD] · +ship/leave{:else}{" "}· Ground Chart{questStepTag}{/if}
            </button>
          {/if}
        </div>
        {#if dockingActive && questDest}
          <div
            class="quest-dock-banner"
            class:recover={questRecoverRigFirst}
            class:ready={!questRecoverRigFirst && (questOreHoldReady || Boolean(dockHoldReadiness?.ready))}
            role="status"
            aria-label="quest docking approach"
          >
            <span class="qdest-tag">[QUEST DOCK]</span>
            <strong>{questDest.portLabel}</strong>
            <span class="qd-sep">—</span>
            <span>{questDest.questTitle}{questStepTag}</span>
            {#if dockHoldReadiness}
              <span
                class="qd-hold"
                class:ready={dockHoldReadiness.ready}
                class:recover={dockHoldReadiness.tag === "[RECOVER RIG FIRST]"}
              >
                {dockHoldReadiness.tag} {dockHoldReadiness.text}
              </span>
            {/if}
            {#if trackedQuest?.nextStep}
              <span class="qd-step">· {trackedQuest.nextStep}</span>
            {/if}
          </div>
        {/if}

        {#if recentArrivalPort}
          <div class="arrival-handoff-strip inline" role="status" aria-label="voyage arrival handoff">
            <div class="ah-copy">
              <span class="ah-badge">Arrived</span>
              <strong>Docked at {recentArrivalPort}</strong>
              <span class="ah-sub">
                {#if arrivalCargoPayout}
                  Sell {arrivalCargoPayout.itemSummary} (~{Math.floor(arrivalCargoPayout.estGrossMinor / 100)}cr) ashore{#if trackedQuest?.nextStep} · {trackedQuest.nextStep}{/if}
                {:else}
                  {trackedQuest?.nextStep || "Step ashore to trade or turn in."}
                {/if}
              </span>
            </div>
            <div class="ah-btns">
              <button
                type="button"
                class="qbtn"
                data-tone="ready"
                onclick={() => {
                  app.tacsim.dismissRecentArrival();
                  onCmd("+ship/leave");
                }}
              >
                Step Ashore (+ship/leave)
              </button>
              <button
                type="button"
                class="qbtn"
                onclick={() => {
                  app.tacsim.dismissRecentArrival();
                  app.tacsim.openModal("inventory");
                }}
              >
                Cargo &amp; Bids
              </button>
              <button
                type="button"
                class="qbtn"
                onclick={() => app.tacsim.dismissRecentArrival()}
              >
                Dismiss
              </button>
            </div>
          </div>
        {/if}

        {#if orbitalCollar}
          <div
            class="orbital-collar-hud"
            class:in-envelope={orbitalCollar.inEnvelope}
            class:matched={orbitalCollar.matched}
            role="status"
            aria-label="orbital mining collar reticle"
          >
            <div class="oc-info">
              <span class="oc-badge">{orbitalCollar.matched ? "MATCHED" : orbitalCollar.inEnvelope ? "IN COLLAR" : "APPROACH"}</span>
              <strong>{orbitalCollar.rockLabel}</strong>
              {#if orbitalCollarSpectralMarket}
                <span class="oc-pill spectral">
                  {orbitalCollarSpectralMarket.spectralCode}: {orbitalCollarSpectralMarket.compositionSummary} · {orbitalCollarSpectralMarket.topOreLabel} {Math.floor(orbitalCollarSpectralMarket.bestBidMinor / 100)}cr/t{#if !orbitalCollarSpectralMarket.isLiveBulletin}{" "}(Ref){/if} @ {orbitalCollarSpectralMarket.bestPortLabel}
                </span>
              {/if}
              <span class="oc-range">
                {#if orbitalCollar.rangeM !== null}
                  {orbitalCollar.rangeM >= 10000 ? `${(orbitalCollar.rangeM / 1000).toFixed(1)} km` : `${orbitalCollar.rangeM} m`}
                {:else}
                  Scanning range
                {/if}
                {#if orbitalCollar.relSpeedMps !== null}
                  {" "}· {orbitalCollar.relSpeedMps.toFixed(1)} m/s
                {/if}
                {#if !orbitalCollar.matched && orbitalCollar.approachEtaSeconds !== null}
                  {" "}· ETA {orbitalCollar.approachEtaSeconds >= 60 ? `${Math.floor(orbitalCollar.approachEtaSeconds / 60)}m ${orbitalCollar.approachEtaSeconds % 60}s` : `${orbitalCollar.approachEtaSeconds}s`}
                {/if}
              </span>
              <span class="oc-status">{orbitalCollar.statusLabel}</span>
              {#if orbitalCollar.activeDrones > 0}
                <span class="oc-pill drones" class:full={orbitalDroneBayGuard.bayFull}>
                  Drones: {orbitalCollar.activeDrones}/{orbitalDroneBayGuard.maxDrones}{orbitalDroneBayGuard.bayFull ? " · Bay Full" : ""} · Station Held
                </span>
              {/if}
              {#if orbitalExtractionTel.droneWingSummary}
                <span class="oc-pill wing">{orbitalExtractionTel.droneWingSummary}</span>
              {/if}
              {#if orbitalDroneBayGuard.tooCloseStandoff}
                <span class="oc-pill standoff" role="alert">
                  Stand Off &lt;250m (No Drones)
                </span>
              {/if}
              {#if orbitalCollar.laserActive}
                <span class="oc-pill laser">{orbitalExtractionTel.laserPillText}</span>
              {/if}
              {#if orbitalHoldTelemetry}
                <span class="oc-pill hold" class:full={orbitalHoldTelemetry.isFull}>
                  {orbitalHoldTelemetry.isFull
                    ? `Hold Full (${orbitalHoldTelemetry.usedT}/${orbitalHoldTelemetry.maxT}t)`
                    : `Hold: ${orbitalHoldTelemetry.freeT}/${orbitalHoldTelemetry.maxT}t free`}
                </span>
                {#if orbitalCollar.matched && !orbitalHoldTelemetry.isFull && orbitalHoldTelemetry.freeT > 0}
                  {@const cyclesToFill = Math.ceil(orbitalHoldTelemetry.freeT / 4)}
                  <span class="oc-pill cycles">
                    ~{cyclesToFill} laser cycles (~{cyclesToFill}m IC to fill)
                  </span>
                {/if}
              {/if}
              {#if orbitalCollarHoldUpsideCr !== null}
                <span class="oc-pill upside">
                  Free Hold Upside: ~{orbitalCollarHoldUpsideCr}cr
                </span>
              {/if}
              {#if activeCollarAssay}
                <span class="oc-pill assay" data-tenure={activeCollarAssay.assay.tenureKind}>
                  Assay: {activeCollarAssay.reservesShort}{#if activeCollarAssay.estValueCr > 0}{" "}(~{activeCollarAssay.estValueCr}cr){/if}{#if activeCollarAssay.assay.tenureLabel}{" "}· {activeCollarAssay.assay.tenureLabel}{/if}
                </span>
              {:else if effectiveCollarTenureLabel}
                <span class="oc-pill assay" data-tenure={effectiveCollarTenureKind}>
                  Tenure: {effectiveCollarTenureLabel}{#if orbitalCollar?.contestable}{" "}· Contestable{/if}{#if orbitalCollar?.pinged}{" "}· Pinged{/if}
                </span>
              {/if}
              {#if orbitalDroneBayGuard.prospectorRequired}
                <span class="oc-pill standoff" role="status">
                  Standard Hull (Refit Dray-P for Drones)
                </span>
              {/if}
              {#if activeCollarRockDepleted}
                <span class="oc-pill depleted" role="alert">
                  {activeCollarTotalDepleted ? "Rock Depleted — Switch Rock" : "Ore Family Depleted — Switch Family"}
                </span>
              {:else if activeCollarRockBloomRisk}
                <span class="oc-pill bloom-risk">
                  {effectiveCollarTenureKind === "held" ? "+18 Bloom Heat Risk (Held)" : "+18 Bloom Heat Risk (Frontier)"}
                </span>
              {/if}
              {#if orbitalBloomHeat > 0}
                <span class="oc-pill bloom-heat">
                  {orbitalBloomLabel}
                </span>
              {/if}
              <span class="oc-pill license {orbitalLicenseReadiness.tone}" aria-label="orbital prospecting license">
                {orbitalLicenseReadiness.pillLabel}
              </span>
              {#if orbitalHoldTelemetry?.isFull && (orbitalCollar.matched || orbitalCollar.laserActive)}
                <span class="oc-pill hold-full-alert" role="alert">
                  Hold Full — Return to Port
                </span>
              {/if}
              {#if orbitalCollar.matched && orbitalCollarFamilyOptions.length >= 2}
                <div class="oc-family-group" role="group" aria-label="orbital ore target family">
                  {#each orbitalCollarFamilyOptions as fOpt (fOpt.familyToken)}
                    {@const isActiveFam = selectedMineFamily
                      ? selectedMineFamily === fOpt.familyToken
                      : fOpt.isPrimaryDefault}
                    <button
                      type="button"
                      class="oc-fam-chip"
                      class:active={isActiveFam}
                      class:top={fOpt.isTopValue}
                      aria-pressed={isActiveFam}
                      disabled={spaceHullWrecked || dockingActive}
                      title={`Target ${fOpt.oreLabel} (${Math.floor(fOpt.bestBidMinor / 100)}cr/t @ ${fOpt.bestPortLabel})`}
                      onclick={() => {
                        if (!spaceHullWrecked && !dockingActive) {
                          selectedMineFamily = fOpt.familyToken;
                        }
                      }}
                    >
                      {fOpt.oreLabel} ({Math.floor(fOpt.bestBidMinor / 100)}cr/t){#if fOpt.isTopValue}{" "}★{/if}
                    </button>
                  {/each}
                </div>
              {/if}
            </div>
            <div class="oc-bar-wrap" aria-label="collar envelope progress">
              <div class="oc-bar-fill" style="width: {orbitalCollar.progressPct}%"></div>
            </div>
            <div class="oc-actions">
              <button
                type="button"
                class="oc-cta"
                class:ready={!spaceHullWrecked && !dockingActive && !(Boolean(orbitalHoldTelemetry?.isFull) && orbitalCollar.matched) && !(activeCollarRockDepleted && orbitalCollar.matched) && !(laserBusyOtherRock && orbitalCollar.matched) && !(orbitalCollar.laserActive && orbitalCollar.matched && !orbitalDroneBayGuard.canLaunchOne) && (orbitalCollar.inEnvelope || orbitalCollar.matched)}
                aria-pressed={!spaceHullWrecked && !dockingActive && orbitalCollar.matched}
                disabled={spaceHullWrecked || dockingActive || (spaceBurnDry && !orbitalCollar.matched) || (Boolean(orbitalHoldTelemetry?.isFull) && orbitalCollar.matched) || (activeCollarRockDepleted && orbitalCollar.matched) || (laserBusyOtherRock && orbitalCollar.matched) || (orbitalCollar.laserActive && orbitalCollar.matched && !orbitalDroneBayGuard.canLaunchOne)}
                data-dry-dv={!spaceHullWrecked && spaceBurnDry && !orbitalCollar.matched ? "true" : undefined}
                title={spaceHullWrecked
                  ? "Hull wrecked — systems offline"
                  : dockingActive
                    ? "6-DOF docking approach active — abort dock first"
                    : activeCollarRockDepleted && orbitalCollar.matched
                      ? (activeCollarTotalDepleted
                          ? "Asteroid reserves depleted (0t) — approach another rock"
                          : "Selected ore family depleted on this rock — switch ore family or rock")
                      : laserBusyOtherRock && orbitalCollar.matched
                        ? `Mining laser is already cycling on Rock ${orbitalCollar.activeLaserRock}`
                        : Boolean(orbitalHoldTelemetry?.isFull) && orbitalCollar.matched
                          ? "Cargo hold is full — plan return to port before extracting more ore"
                          : orbitalCollar.laserActive && orbitalCollar.matched && orbitalDroneBayGuard.blockReason
                            ? orbitalDroneBayGuard.blockReason
                            : spaceBurnDry && !orbitalCollar.matched
                              ? "Out of propellant (0 m/s dV)"
                              : orbitalCollarResolvedPrimaryCmd}
                data-collar-state={orbitalCollar.matched
                  ? "matched"
                  : orbitalCollar.inEnvelope
                    ? "collar"
                    : "approach"}
                onclick={() => {
                  if (!spaceHullWrecked && !dockingActive && (!spaceBurnDry || orbitalCollar.matched) && !(Boolean(orbitalHoldTelemetry?.isFull) && orbitalCollar.matched) && !(activeCollarRockDepleted && orbitalCollar.matched) && !(laserBusyOtherRock && orbitalCollar.matched) && !(orbitalCollar.laserActive && orbitalCollar.matched && !orbitalDroneBayGuard.canLaunchOne)) {
                    sendTacCmd(orbitalCollarResolvedPrimaryCmd);
                  }
                }}
              >
                {activeCollarRockDepleted && orbitalCollar.matched
                  ? (activeCollarTotalDepleted ? "Rock Depleted" : "Family Depleted")
                  : laserBusyOtherRock && orbitalCollar.matched
                    ? `Laser Busy (Rock ${orbitalCollar.activeLaserRock})`
                    : orbitalCollar.laserActive && orbitalCollar.matched && !orbitalDroneBayGuard.canLaunchOne
                      ? orbitalDroneBayGuard.bulkLabel
                      : orbitalCollarResolvedPrimaryLabel}
              </button>
              {#if orbitalCollar.matched && !orbitalDroneBayGuard.prospectorRequired && orbitalDroneBayGuard.freeSlots >= 2}
                <div class="oc-drone-qty-group" role="group" aria-label="collector drone launch count">
                  {#each [1, 2, 3, 4] as n (n)}
                    <button
                      type="button"
                      class="oc-fam-chip"
                      class:active={resolvedCollectorDroneCount === n}
                      aria-pressed={resolvedCollectorDroneCount === n}
                      disabled={spaceHullWrecked || dockingActive || n > orbitalDroneBayGuard.freeSlots}
                      title={n > orbitalDroneBayGuard.freeSlots
                        ? `Only ${orbitalDroneBayGuard.freeSlots} bay slot(s) free`
                        : `Select ${n} collector drone${n === 1 ? "" : "s"}`}
                      onclick={() => {
                        if (!spaceHullWrecked && !dockingActive && n <= orbitalDroneBayGuard.freeSlots) {
                          selectedDroneCount = n;
                        }
                      }}
                    >
                      {n}x
                    </button>
                  {/each}
                </div>
              {/if}
              {#if orbitalCollar.matched && !orbitalCollar.laserActive}
                <button
                  type="button"
                  class="qbtn"
                  disabled={spaceHullWrecked || dockingActive || Boolean(orbitalHoldTelemetry?.isFull) || activeCollarRockDepleted || !orbitalDroneBayGuard.canLaunchOne}
                  title={spaceHullWrecked
                    ? "Hull wrecked — mining systems offline"
                    : dockingActive
                      ? "6-DOF docking approach active — abort dock first"
                      : activeCollarRockDepleted
                        ? "Asteroid reserves depleted (0t)"
                        : orbitalHoldTelemetry?.isFull
                          ? "Cargo hold is full — return to port before launching collector drones"
                          : orbitalDroneBayGuard.blockReason ?? buildMineDronesCommand(orbitalCollar.rockId, resolvedCollectorDroneCount, activeMineFamilyOption?.familyToken)}
                  onclick={() => {
                    if (!spaceHullWrecked && !dockingActive && !orbitalHoldTelemetry?.isFull && !activeCollarRockDepleted && orbitalDroneBayGuard.canLaunchOne) {
                      sendTacCmd(buildMineDronesCommand(orbitalCollar.rockId, resolvedCollectorDroneCount, activeMineFamilyOption?.familyToken));
                    }
                  }}
                >
                  {resolvedCollectorDroneCount > 1 ? `Launch ${resolvedCollectorDroneCount}x Drones` : "Launch Drones"}
                </button>
              {/if}
              {#if orbitalCollar.matched}
                <button
                  type="button"
                  class="qbtn oc-drones-full"
                  disabled={spaceHullWrecked || dockingActive || Boolean(orbitalHoldTelemetry?.isFull) || activeCollarRockDepleted || !orbitalDroneBayGuard.canLaunchBulk}
                  title={spaceHullWrecked
                    ? "Hull wrecked — mining systems offline"
                    : dockingActive
                      ? "6-DOF docking approach active — abort dock first"
                      : activeCollarRockDepleted
                        ? "Asteroid reserves depleted (0t)"
                        : orbitalHoldTelemetry?.isFull
                          ? "Cargo hold is full — return to port before launching collector drones"
                          : orbitalDroneBayGuard.blockReason ?? buildMineDronesCommand(orbitalCollar.rockId, orbitalDroneBayGuard.bulkLaunchCount, activeMineFamilyOption?.familyToken)}
                  onclick={() => {
                    if (!spaceHullWrecked && !dockingActive && !orbitalHoldTelemetry?.isFull && !activeCollarRockDepleted && orbitalDroneBayGuard.canLaunchBulk) {
                      sendTacCmd(buildMineDronesCommand(orbitalCollar.rockId, orbitalDroneBayGuard.bulkLaunchCount, activeMineFamilyOption?.familyToken));
                    }
                  }}
                >
                  {orbitalDroneBayGuard.bulkLabel}
                </button>
              {/if}
              {#if orbitalDroneBayGuard.resetStandoffCommand}
                <button
                  type="button"
                  class="qbtn oc-standoff-reset"
                  disabled={spaceHullWrecked || dockingActive || spaceBurnDry || orbitalDroneBayGuard.stationHeld}
                  title={spaceHullWrecked
                    ? "Hull wrecked — drive offline"
                    : dockingActive
                      ? "6-DOF docking approach active — abort dock first"
                      : spaceBurnDry
                        ? "Out of propellant (0 m/s dV)"
                        : orbitalDroneBayGuard.stationHoldReason ?? orbitalDroneBayGuard.resetStandoffCommand}
                  onclick={() => {
                    if (!spaceHullWrecked && !dockingActive && !spaceBurnDry && !orbitalDroneBayGuard.stationHeld && orbitalDroneBayGuard.resetStandoffCommand) {
                      sendTacCmd(orbitalDroneBayGuard.resetStandoffCommand);
                    }
                  }}
                >
                  {orbitalDroneBayGuard.stationHeld ? "Drones Out" : "Reset 600m Standoff"}
                </button>
              {/if}
              <button
                type="button"
                class="qbtn"
                disabled={spaceHullWrecked || dockingActive}
                title={spaceHullWrecked
                  ? "Hull wrecked — scanners offline"
                  : dockingActive
                    ? "6-DOF docking approach active — abort dock first"
                    : "+mine/ping"}
                onclick={() => {
                  if (!spaceHullWrecked && !dockingActive) {
                    sendTacCmd("+mine/ping");
                  }
                }}
              >
                Ping Rocks
              </button>
              <button
                type="button"
                class="qbtn"
                disabled={spaceHullWrecked || dockingActive}
                title={spaceHullWrecked
                  ? "Hull wrecked — sensors offline"
                  : dockingActive
                    ? "6-DOF docking approach active — abort dock first"
                    : "+mine/status"}
                onclick={() => {
                  if (!spaceHullWrecked && !dockingActive) {
                    sendTacCmd("+mine/status");
                  }
                }}
              >
                Mine Status
              </button>
              {#if orbitalLicenseReadiness.showButton && orbitalLicenseReadiness.buttonLabel}
                {@const isPaidLicense = orbitalLicenseReadiness.command === "+license/buy go"}
                <button
                  type="button"
                  class="qbtn oc-license-btn {orbitalLicenseReadiness.tone}"
                  class:armed={isPaidLicense && twice.armed(LICENSE_BUY, LICENSE_NAMES)}
                  disabled={orbitalLicenseReadiness.disabled}
                  title={isPaidLicense
                    ? (twice.armed(LICENSE_BUY, LICENSE_NAMES)
                        ? "Confirm spending 2,500cr (+license/buy go)"
                        : "Click twice to confirm spending 2,500cr (+license/buy go)")
                    : (orbitalLicenseReadiness.command ?? "Prospecting license suspended by Registry")}
                  onclick={() => {
                    if (orbitalLicenseReadiness.disabled || !orbitalLicenseReadiness.command) return;
                    if (isPaidLicense && !twice.press(LICENSE_BUY, LICENSE_NAMES)) return;
                    sendTacCmd(orbitalLicenseReadiness.command);
                  }}
                >
                  {isPaidLicense && twice.armed(LICENSE_BUY, LICENSE_NAMES)
                    ? `Confirm ${orbitalLicenseReadiness.buttonLabel} (2,500cr)`
                    : orbitalLicenseReadiness.buttonLabel}
                </button>
              {/if}
              {#if bestAssayedRockAction}
                <button
                  type="button"
                  class="qbtn oc-best-assay-btn"
                  class:active={bestAssayedRockAction.isMatchedBest}
                  disabled={spaceHullWrecked || dockingActive || spaceBurnDry || orbitalDroneBayGuard.stationHeld || bestAssayedRockAction.isMatchedBest}
                  title={bestAssayedRockAction.isMatchedBest
                    ? `Matched to top assayed rock (${bestAssayedRockAction.rockId})`
                    : spaceHullWrecked
                      ? "Hull wrecked — drive offline"
                      : dockingActive
                        ? "6-DOF docking approach active — abort dock first"
                        : orbitalDroneBayGuard.stationHeld
                          ? (orbitalDroneBayGuard.stationHoldReason ?? "Collector drones out — hold station")
                          : spaceBurnDry
                            ? "Out of propellant (0 m/s dV)"
                            : bestAssayedRockAction.command}
                  onclick={() => {
                    if (!spaceHullWrecked && !dockingActive && !spaceBurnDry && !orbitalDroneBayGuard.stationHeld && !bestAssayedRockAction.isMatchedBest) {
                      sendTacCmd(bestAssayedRockAction.command);
                    }
                  }}
                >
                  {bestAssayedRockAction.label}
                </button>
              {/if}
              {#if orbitalNextRock}
                <button
                  type="button"
                  class="qbtn"
                  disabled={spaceHullWrecked || dockingActive || spaceBurnDry || orbitalDroneBayGuard.stationHeld}
                  title={spaceHullWrecked
                    ? "Hull wrecked — drive offline"
                    : dockingActive
                      ? "6-DOF docking approach active — abort dock first"
                      : orbitalDroneBayGuard.stationHeld
                        ? (orbitalDroneBayGuard.stationHoldReason ?? "Collector drones out — hold station")
                        : spaceBurnDry
                          ? "Out of propellant (0 m/s dV)"
                          : orbitalNextRock.approachCmd}
                  onclick={() => {
                    if (!spaceHullWrecked && !dockingActive && !spaceBurnDry && !orbitalDroneBayGuard.stationHeld) {
                      sendTacCmd(orbitalNextRock.approachCmd);
                    }
                  }}
                >
                  Next Rock: {orbitalNextRock.rockId}
                </button>
              {/if}
              <button
                type="button"
                class="qbtn"
                disabled={spaceHullWrecked || dockingActive || collarStakeBlockReason !== null}
                title={spaceHullWrecked
                  ? "Hull wrecked — comms offline"
                  : dockingActive
                    ? "6-DOF docking approach active — abort dock first"
                    : collarStakeBlockReason ?? buildMineStakeCommand(orbitalCollar.rockId, activeMineFamilyOption?.familyToken)}
                onclick={() => {
                  if (!spaceHullWrecked && !dockingActive && collarStakeBlockReason === null) {
                    sendTacCmd(buildMineStakeCommand(orbitalCollar.rockId, activeMineFamilyOption?.familyToken));
                  }
                }}
              >
                Stake Claim
              </button>
              <button
                type="button"
                class="qbtn"
                disabled={spaceHullWrecked || dockingActive || collarContestBlockReason !== null}
                title={spaceHullWrecked
                  ? "Hull wrecked — comms offline"
                  : dockingActive
                    ? "6-DOF docking approach active — abort dock first"
                    : collarContestBlockReason ?? "Contest Registry claim on this rock"}
                onclick={() => {
                  if (!spaceHullWrecked && !dockingActive && collarContestBlockReason === null) {
                    const cmd = buildMineContestCommand(orbitalCollar.rockId);
                    if (twice.press(cmd)) sendTacCmd(cmd);
                  }
                }}
              >
                {twice.armed(buildMineContestCommand(orbitalCollar.rockId)) ? "Confirm Contest" : "Contest Claim"}
              </button>
            </div>
            <SecondPressLine {twice} />
          </div>
        {/if}

        {#if orbitalClusterRocks.length > 0}
          <div class="cluster-rocks-strip" role="region" aria-label="orbital cluster rock selector">
            <span class="cr-head">Cluster Rocks ({orbitalClusterRocks.length})</span>
            {#each orbitalClusterRocks as rk (rk.rockId)}
              <button
                type="button"
                class="cr-chip"
                class:active={rk.isMatched || rk.isApproaching || rk.isLaserActive}
                class:high-value={rk.market?.spectralCode === "M-TYPE"}
                disabled={spaceHullWrecked || dockingActive || spaceBurnDry || orbitalDroneBayGuard.stationHeld || rk.isMatched}
                title={spaceHullWrecked
                  ? "Hull wrecked — drive offline"
                  : dockingActive
                    ? "6-DOF docking active — abort dock first"
                    : rk.isMatched
                      ? `Velocity matched to Rock ${rk.rockId}`
                      : orbitalDroneBayGuard.stationHeld
                        ? (orbitalDroneBayGuard.stationHoldReason ?? "Collector drones out — hold station")
                        : spaceBurnDry
                          ? "Out of propellant (0 m/s dV)"
                          : rk.approachCmd}
                onclick={() => {
                  if (!spaceHullWrecked && !dockingActive && !spaceBurnDry && !orbitalDroneBayGuard.stationHeld && !rk.isMatched) {
                    sendTacCmd(rk.approachCmd);
                  }
                }}
              >
                <strong>Rock {rk.rockId}</strong>
                {#if rk.spectral}
                  <span class="cr-spec">{rk.spectral}</span>
                {/if}
                {#if rk.rangeM !== null}
                  <span class="cr-dist">{rk.rangeM >= 1000 ? `${(rk.rangeM / 1000).toFixed(1)} km` : `${rk.rangeM} m`}</span>
                {/if}
                {#if rk.market}
                  <span class="cr-val">{rk.market.topOreLabel} {Math.floor(rk.market.bestBidMinor / 100)}cr/t{#if !rk.market.isLiveBulletin}{" "}Ref{/if}</span>
                {/if}
                {#if rk.assay}
                  <span class="cr-assay">{rk.assay.totalReserveTonnes}t · {rk.assay.tenureLabel}</span>
                {:else if rk.tenureKind}
                  <span class="cr-assay">
                    {rk.tenureKind === "commons"
                      ? "Commons"
                      : rk.tenureKind === "open"
                        ? "Open"
                        : rk.tenureKind === "yours"
                          ? "Your Claim"
                          : rk.tenureHolder
                            ? `Held (${rk.tenureHolder})`
                            : "Held"}{#if rk.contestable}{" "}· Contestable{/if}
                  </span>
                {/if}
                {#if topValueClusterRock && rk.rockId === topValueClusterRock.rockId}
                  <span class="cr-top-tag">Top Ore</span>
                {/if}
                {#if rk.isMatched}
                  <span class="cr-state matched">Matched</span>
                {:else if rk.isApproaching}
                  <span class="cr-state">Closing</span>
                {/if}
              </button>
            {/each}
            {#if topValueClusterRock && !topValueClusterRock.isMatched && !topValueClusterRock.isApproaching && topValueClusterRock.market}
              <button
                type="button"
                class="cr-top-cta"
                disabled={spaceHullWrecked || dockingActive || spaceBurnDry || orbitalDroneBayGuard.stationHeld}
                title={spaceHullWrecked
                  ? "Hull wrecked — drive offline"
                  : dockingActive
                    ? "6-DOF docking active — abort dock first"
                    : orbitalDroneBayGuard.stationHeld
                      ? (orbitalDroneBayGuard.stationHoldReason ?? "Collector drones out — hold station")
                      : spaceBurnDry
                        ? "Out of propellant (0 m/s dV)"
                        : topValueClusterRock.approachCmd}
                onclick={() => {
                  if (!spaceHullWrecked && !dockingActive && !spaceBurnDry && !orbitalDroneBayGuard.stationHeld) {
                    sendTacCmd(topValueClusterRock.approachCmd);
                  }
                }}
              >
                Approach Top Ore: Rock {topValueClusterRock.rockId} ({Math.floor(topValueClusterRock.market.bestBidMinor / 100)}cr/t{#if !topValueClusterRock.market.isLiveBulletin}{" "}Ref{/if})
              </button>
            {/if}
          </div>
        {/if}

        {#if orbitalAssayRockRows.length > 0 || orbitalBloomHeat > 0}
          <div class="cluster-assay-strip" role="status" aria-label="orbital prospecting assay">
            <span class="ca-head">
              Prospecting Assay{#if orbitalAssay?.clusterName}{" "}— {orbitalAssay.clusterName}{#if orbitalAssay.zone}{" "}({orbitalAssay.zone}){/if}{/if}
            </span>
            {#each orbitalAssayRockRows as row (row.assay.rockId)}
              <span class="ca-chip" data-tenure={row.assay.tenureKind}>
                <strong>Block {row.assay.rockId}</strong>
                <span>{row.reservesShort}{#if row.estValueCr > 0}{" "}(~{row.estValueCr}cr){/if}</span>
                {#if row.assay.tenureLabel}
                  <span class="ca-tenure">{row.assay.tenureLabel}</span>
                {/if}
              </span>
            {/each}
            {#if orbitalBloomHeat > 0}
              <span class="oc-pill bloom-heat">{orbitalBloomLabel}</span>
            {/if}
          </div>
        {/if}

        {#if orbitalOreReturn}
          <div
            class="ore-return-strip"
            class:nearly-full={orbitalOreReturn.isHoldNearlyFull}
            role="status"
            aria-label="orbital ore hold return telemetry"
          >
            <span class="or-badge" class:full={orbitalOreReturn.isHoldNearlyFull}>
              {#if orbitalOreReturn.holdMaxTonnes > 0}
                {orbitalOreReturn.isHoldFull ? "Hold Full" : "Ore Hold"} {orbitalOreReturn.holdUsedTonnes}/{orbitalOreReturn.holdMaxTonnes}t ({orbitalOreReturn.holdFillPercent}%)
              {:else}
                Ore Hold {orbitalOreReturn.oreTonnes}t
              {/if}
            </span>
            <span class="or-cargo">{orbitalOreReturn.oreSummary}</span>
            <span class="or-payout">
              Best Return: <strong>{orbitalOreReturn.bestPortLabel}</strong> (~{Math.round(orbitalOreReturn.estGrossMinor / 100)}cr)
            </span>
            {#if orbitalOreReturn.splitPortSummary}
              <span class="or-split-bonus">
                {orbitalOreReturn.splitPortSummary}
              </span>
            {/if}
            {#if orbitalOreReturn.recommendedWorksSummary}
              <span
                class="or-works-bonus"
                title={orbitalOreReturn.recommendedWorksCommand
                  ? `The works quotes its fee once docked: ${orbitalOreReturn.recommendedWorksCommand}`
                  : "Live raw ore vs Works milling comparison"}
              >
                {orbitalOreReturn.recommendedWorksSummary}
              </span>
            {/if}
            <button
              type="button"
              class="or-plan-btn"
              class:ready={orbitalOreReturn.isHoldNearlyFull}
              disabled={spaceHullWrecked || dockingActive || isUnderWay || spaceBurnDry}
              title={spaceHullWrecked
                ? "Hull wrecked — drive offline"
                : dockingActive
                  ? "6-DOF docking active — abort dock first"
                  : isUnderWay
                    ? "Voyage already under way"
                    : spaceBurnDry
                      ? "Out of propellant (0 m/s dV)"
                      : orbitalOreReturn.planCommand}
              onclick={() => {
                if (!spaceHullWrecked && !dockingActive && !isUnderWay && !spaceBurnDry) {
                  app.tacsim.selectedDestination = orbitalOreReturn.bestPortId;
                  onCmd(orbitalOreReturn.planCommand);
                }
              }}
            >
              {spaceHullWrecked
                ? "Hull Wrecked"
                : dockingActive
                  ? "Docking Active"
                  : isUnderWay
                    ? "Under Way"
                    : spaceBurnDry
                      ? "0 dV"
                      : `Plan Return → ${orbitalOreReturn.bestPortLabel}`}
            </button>
          </div>
        {/if}

        {#if !showTacticalStrip && spaceEngineering.damage.length > 0}
          <div class="visor-tac-strip" aria-label="ship damage">
            <div class="space-vitals-bar">
              {#each spaceEngineering.damage as fault (fault.slug)}
                {@render damagePill(fault)}
              {/each}
            </div>
          </div>
        {/if}

        {#if showTacticalStrip}
          <div class="visor-tac-strip" aria-label="space fire control and mounts">
            {#if spacePicket?.hailed}
              <div class="picket-alert-bar" role="status" aria-label="customs picket hail alert">
                <span class="picket-alert-label">Customs Picket · {formatPicketBanner(spacePicket)}</span>
                <div class="visor-btns">
                  <button
                    type="button"
                    class="qbtn"
                    class:active={!spaceHullWrecked && app.tacsim.spaceFire.thrustPermille === 0}
                    disabled={spaceHullWrecked ||
                      !spaceCanMove ||
                      (app.tacsim.spaceFire.thrustPermille !== null &&
                        app.tacsim.spaceFire.thrustPermille <= 0)}
                    title={spaceHullWrecked
                      ? "Hull wrecked — drive offline"
                      : !spaceCanMove
                        ? "Requires Command or Helm bridge station"
                        : "+helm/thrust 0"}
                    onclick={() => {
                      if (!spaceHullWrecked && spaceCanMove) {
                        onCmd("+helm/thrust 0");
                      }
                    }}>Heave To (0%)</button
                  >
                  <button
                    type="button"
                    class="qbtn"
                    disabled={spaceHullWrecked || dockingActive || !spaceCanMove || spacePicketBlock !== null}
                    title={spaceHullWrecked
                      ? "Hull wrecked — helm offline"
                      : dockingActive
                        ? "6-DOF docking approach active — abort dock first"
                        : !spaceCanMove
                          ? "Requires Command or Helm bridge station"
                          : (spacePicketBlock ?? "+helm/submit")}
                    onclick={() => onCmd("+helm/submit")}
                    >Submit Inspection</button
                  >
                  <button
                    type="button"
                    class="qbtn danger"
                    disabled={spaceHullWrecked ||
                      spaceBurnDry ||
                      dockingActive ||
                      !spaceCanMove ||
                      spacePicketBlock !== null}
                    data-dry-dv={!spaceHullWrecked && spaceBurnDry ? "true" : undefined}
                    title={spaceHullWrecked
                      ? "Hull wrecked — drive offline"
                      : dockingActive
                        ? "6-DOF docking approach active — abort dock first"
                        : !spaceCanMove
                          ? "Requires Command or Helm bridge station"
                          : spaceBurnDry
                            ? "Out of propellant (0 m/s dV)"
                            : (spacePicketBlock ?? "+helm/run")}
                    onclick={() => {
                    if (twice.press("+helm/run")) onCmd("+helm/run");
                  }}
                    >{twice.armed("+helm/run") ? "Confirm Run Picket" : "Run Picket"}</button
                  >
                </div>
              </div>
            {/if}

            {#if combinedTorpedoThreat.count > 0}
              <div
                class="torpedo-alert-bar"
                class:imminent={combinedTorpedoThreat.imminent}
                aria-label="incoming torpedo alert"
              >
                <span class="torp-alert-label"
                  >Incoming Torpedoes ({combinedTorpedoThreat.count}){#if combinedTorpedoThreat.minTtiS !== null}
                    {" "}· TTI {combinedTorpedoThreat.minTtiS}s{/if}{#if combinedTorpedoThreat.nearestInboundKm !== null}
                    {" "}· {combinedTorpedoThreat.nearestInboundKm.toFixed(1)} km{/if}{#if !spaceHullWrecked && !dockingActive && combinedTorpedoThreat.inPdcCount > 0}
                    {" "}· In PDC Range ({combinedTorpedoThreat.inPdcCount}){/if}{#if !spaceHullWrecked && combinedTorpedoThreat.pdcManualWarning}
                    {" "}· PDC Manual!{/if}{#if !spaceHullWrecked && combinedTorpedoThreat.offenseLasersIdleCount > 0}
                    {" "}· 0 Def Lasers ({combinedTorpedoThreat.offenseLasersIdleCount} Off){/if}</span
                >
                {#if (orbitalHolotankSummary.inboundTorpedoes?.length ?? 0) > 0}
                  <div class="torp-chip-list" aria-label="tracked incoming warheads">
                    {#each orbitalHolotankSummary.inboundTorpedoes ?? [] as tp (tp.id)}
                      <span class="torp-chip" class:in-pdc={!spaceHullWrecked && !dockingActive && tp.inPdc}
                        >Torp {tp.id}{#if tp.rangeKm !== null} · {tp.rangeKm} km{/if}{#if tp.ttiS !== null}
                          {" "}· T-{tp.ttiS}s{/if}</span
                      >
                    {/each}
                  </div>
                {/if}
                <div class="visor-btns">
                  <button
                    type="button"
                    class="qbtn danger"
                    class:active={!spaceHullWrecked && spaceLaserPosture.allDefense}
                    aria-pressed={!spaceHullWrecked && spaceLaserPosture.allDefense}
                    disabled={spaceHullWrecked ||
                      !spaceCanFire ||
                      (app.tacsim.spaceFire.mounts.length > 0 &&
                        spaceLaserPosture.totalLasers === 0)}
                    title={spaceHullWrecked
                      ? "Hull wrecked — weapons offline"
                      : !spaceCanFire
                        ? "Requires Command or Tactical bridge station"
                        : app.tacsim.spaceFire.mounts.length > 0 &&
                            spaceLaserPosture.totalLasers === 0
                          ? "No laser mounts installed"
                          : "+tac/pdc point"}
                    onclick={() => sendTacCmd("+tac/pdc point")}>All Lasers Defense</button
                  >
                  <button
                    type="button"
                    class="qbtn"
                    class:active={!spaceHullWrecked && app.tacsim.spaceFire.pdcMode === "AUTO"}
                    aria-pressed={!spaceHullWrecked && app.tacsim.spaceFire.pdcMode === "AUTO"}
                    disabled={spaceHullWrecked || !spaceCanFire}
                    title={spaceHullWrecked
                      ? "Hull wrecked — point defense offline"
                      : !spaceCanFire
                        ? "Requires Command or Tactical bridge station"
                        : "+tac/pdc auto"}
                    onclick={() => sendTacCmd("+tac/pdc auto")}>Auto Point Defense</button
                  >
                  <button
                    type="button"
                    class="qbtn"
                    disabled={spaceHullWrecked || spaceBurnDry || dockingActive || !spaceCanMove}
                    data-dry-dv={!spaceHullWrecked && spaceBurnDry ? "true" : undefined}
                    title={spaceHullWrecked
                      ? "Hull wrecked — drive offline"
                      : dockingActive
                        ? "6-DOF docking approach active — abort dock first"
                        : !spaceCanMove
                          ? "Requires Command or Helm bridge station"
                          : spaceBurnDry
                            ? "Out of propellant (0 m/s dV)"
                            : maneuverCmd("port")}
                    onclick={() => onCmd(maneuverCmd("port"))}>Evade Burn</button
                  >
                </div>
              </div>
            {/if}

            {#if combinedTorpedoThreat.outboundCount > 0}
              <div class="outbound-salvo-bar" aria-label="outbound torpedo salvo tracking">
                <span
                  >Outbound Salvo ({combinedTorpedoThreat.outboundCount}){#if combinedTorpedoThreat.minOutboundTtiS !== null}
                    {" "}· Impact T-{combinedTorpedoThreat.minOutboundTtiS}s{/if}</span
                >
                {#if (orbitalHolotankSummary.outboundTorpedoes?.length ?? 0) > 0}
                  <div class="torp-chip-list" aria-label="tracked outbound warheads">
                    {#each orbitalHolotankSummary.outboundTorpedoes ?? [] as tp (tp.id)}
                      <span class="torp-chip outbound"
                        >Salvo {tp.id}{#if tp.rangeKm !== null} · {tp.rangeKm} km{/if}{#if tp.ttiS !== null}
                          {" "}· T-{tp.ttiS}s{/if}</span
                      >
                    {/each}
                  </div>
                {/if}
              </div>
            {/if}

            {#if nearestDerelictOrbital}
              {@const derelictLocked =
                (app.tacsim.spaceFire.lock?.id ?? app.tacsim.spaceFire.lockId ?? "").toLowerCase() ===
                nearestDerelictOrbital.id.toLowerCase()}
              {@const derelictTowed = app.tacsim.spaceTowContact === nearestDerelictOrbital.id}
              {@const derelictClamped = app.tacsim.spaceClampedDerelict === nearestDerelictOrbital.id}
              <div class="salvage-opportunity-bar" aria-label="salvageable derelict opportunity">
                <span
                  >Derelict Adrift: {nearestDerelictOrbital.label}{#if nearestDerelictOrbital.rangeKm !== null}
                    {" "}· {nearestDerelictOrbital.rangeKm.toFixed(1)} km{/if}</span
                >
                <div class="visor-btns">
                  <button
                    type="button"
                    class="qbtn"
                    class:active={!spaceHullWrecked && derelictLocked}
                    aria-pressed={!spaceHullWrecked && derelictLocked}
                    disabled={spaceHullWrecked || dockingActive || derelictLocked || !spaceCanSensors}
                    title={spaceHullWrecked
                      ? "Hull wrecked — sensors offline"
                      : dockingActive
                        ? "6-DOF docking approach active — abort dock first"
                        : !spaceCanSensors
                          ? "Requires Command, Tactical, or EW bridge station"
                          : derelictLocked
                            ? "Already locked on nearest derelict"
                            : `+tac/lock ${nearestDerelictOrbital.id}`}
                    onclick={() => sendTacCmd(`+tac/lock ${nearestDerelictOrbital.id}`)}
                    >Lock Derelict</button
                  >
                  <button
                    type="button"
                    class="qbtn"
                    disabled={spaceHullWrecked || spaceBurnDry || dockingActive || !spaceCanMove}
                    data-dry-dv={!spaceHullWrecked && spaceBurnDry ? "true" : undefined}
                    title={spaceHullWrecked
                      ? "Hull wrecked — drive offline"
                      : dockingActive
                        ? "6-DOF docking approach active — abort dock first"
                        : !spaceCanMove
                          ? "Requires Command or Helm bridge station"
                          : spaceBurnDry
                            ? "Out of propellant (0 m/s dV)"
                            : `+helm/approach ${nearestDerelictOrbital.id}`}
                    onclick={() => onCmd(`+helm/approach ${nearestDerelictOrbital.id}`)}
                    >Approach Derelict</button
                  >
                  <button
                    type="button"
                    class="qbtn"
                    class:danger={dockingActive}
                    disabled={(!dockingActive && (spaceHullWrecked || spaceBurnDry)) || !spaceCanMove}
                    data-dry-dv={!spaceHullWrecked && !dockingActive && spaceBurnDry ? "true" : undefined}
                    title={dockingActive
                      ? "+helm/dock abort"
                      : spaceHullWrecked
                        ? "Hull wrecked — docking collar offline"
                        : !spaceCanMove
                          ? "Requires Command or Helm bridge station"
                          : spaceBurnDry
                            ? "Out of propellant (0 m/s dV)"
                            : `+helm/dock ${nearestDerelictOrbital.id}`}
                    onclick={() =>
                      onCmd(dockingActive ? "+helm/dock abort" : `+helm/dock ${nearestDerelictOrbital.id}`)}
                    >{dockingActive ? "Abort Dock" : "Dock Derelict"}</button
                  >
                  <button
                    type="button"
                    class="qbtn"
                    class:active={!spaceHullWrecked && derelictTowed}
                    aria-pressed={!spaceHullWrecked && derelictTowed}
                    disabled={spaceHullWrecked ||
                      dockingActive ||
                      !spaceCanMove ||
                      Boolean(app.tacsim.spaceTowTarget) ||
                      !derelictClamped}
                    title={spaceHullWrecked
                      ? "Hull wrecked — tow rig offline"
                      : dockingActive
                        ? "6-DOF docking approach active — abort dock first"
                        : !spaceCanMove
                          ? "Requires Command or Helm bridge station"
                          : app.tacsim.spaceTowTarget
                            ? `Already towing ${app.tacsim.spaceTowTarget} — release tow first`
                            : !derelictClamped
                              ? "Complete 6-DOF hard-dock clamp before attaching tow line"
                              : `+helm/tow ${nearestDerelictOrbital.id}`}
                    onclick={() => onCmd(buildSalvageTowCommand(nearestDerelictOrbital.id, false))}
                    >Tow Salvage</button
                  >
                </div>
              </div>
            {/if}

            {#if spaceVitals || orbitalHolotankSummary.pdcRangeKm !== null || spaceAttitudeBadge !== null}
              <div class="space-vitals-bar" aria-label="ship combat vitals">
                {#if spaceVitals && spaceVitals.hullPct !== null}
                  <div class="sv-gauge" data-tone={spaceVitals.hullTone}>
                    <span class="sv-lbl">Hull {spaceVitals.hullPct}%</span>
                    <div class="sv-track">
                      <div class="sv-fill hull" style="width: {spaceVitals.hullPct}%"></div>
                    </div>
                  </div>
                {/if}
                {#if spaceVitals && spaceVitals.heatPct !== null}
                  <div class="sv-gauge" data-tone={spaceVitals.heatTone}>
                    <span class="sv-lbl"
                      >Heat {spaceVitals.heatPct}%{spaceVitals.heatPct >= 75
                        ? ` (${Math.max(0, 100 - spaceVitals.heatPct)}% left)`
                        : ""}</span
                    >
                    <div class="sv-track">
                      <div class="sv-fill heat" style="width: {spaceVitals.heatPct}%"></div>
                    </div>
                  </div>
                  {#if !spaceHullWrecked && spaceVitals.heatPct >= 75 && app.tacsim.spaceFire.thrustPermille > 0}
                    <button
                      type="button"
                      class="qbtn danger"
                      aria-label="cut thrust to cool ship"
                      disabled={!spaceCanMove}
                      title={spaceCanMove ? "+helm/thrust 0" : "Requires Command or Helm bridge station"}
                      onclick={() => onCmd("+helm/thrust 0")}>Cool (0%)</button
                    >
                  {/if}
                {/if}
                {#if spaceVitals && spaceVitals.heatPct !== null && (spaceVitals.heatPct >= 40 || spaceEngineering.propellantKg !== null)}
                  <button
                    type="button"
                    class="qbtn"
                    class:danger={!spaceHullWrecked && spaceVitals.heatPct >= 80 && spaceEngineering.canCoolant}
                    aria-label="emergency coolant blowdown"
                    disabled={!spaceEngineering.canCoolant}
                    title={spaceEngineering.coolantDisabledReason ??
                      "Emergency coolant blowdown: dump 450‰ heat for 250 kg propellant (+helm/coolant)"}
                    onclick={() => {
                      if (spaceEngineering.canCoolant) onCmd("+helm/coolant");
                    }}
                    >Vent Coolant{spaceEngineering.propellantKg !== null
                      ? ` (${spaceEngineering.propellantKg} kg)`
                      : ""}</button
                  >
                {/if}
                {#each spaceEngineering.damage as fault (fault.slug)}
                  {#if fault.state !== "open" || !spaceEngineering.crits.some((c) => c.slug === fault.slug)}
                    {@render damagePill(fault)}
                  {/if}
                {/each}
                {#each spaceEngineering.crits as crit (crit.slug)}
                  <button
                    type="button"
                    class="qbtn danger"
                    aria-label={`repair ${crit.label.toLowerCase()} critical damage`}
                    disabled={!spaceEngineering.canRepair}
                    title={spaceEngineering.repairDisabledReason ??
                      `Underway damage-control repair (${crit.repairCommand})`}
                    onclick={() => {
                      if (spaceEngineering.canRepair) onCmd(crit.repairCommand);
                    }}>Repair {crit.label}</button
                  >
                {/each}
                {#if spaceEngineering.decoysRemaining !== null || spaceEngineering.activeDecoySec > 0}
                  <button
                    type="button"
                    class="qbtn"
                    class:active={!spaceHullWrecked && spaceEngineering.activeDecoySec > 0}
                    aria-pressed={!spaceHullWrecked && spaceEngineering.activeDecoySec > 0}
                    aria-label="deploy ecm decoy canister"
                    disabled={!spaceEngineering.canDecoy}
                    title={spaceEngineering.decoyDisabledReason ??
                      "Deploy active thermal/radar ECM decoy canister for 15s (+tac/decoy)"}
                    onclick={() => {
                      if (spaceEngineering.canDecoy) sendTacCmd("+tac/decoy");
                    }}
                    >{spaceEngineering.activeDecoySec > 0
                      ? `Decoy ${spaceEngineering.activeDecoySec}s (${spaceEngineering.decoysRemaining ?? 0})`
                      : `Decoy (${spaceEngineering.decoysRemaining ?? 0})`}</button
                  >
                {/if}
                {#if spaceVitals && spaceVitals.deltaVMps !== null}
                  <span class="sv-pill" class:warn={spaceVitals.lowDeltaV}
                    >dV {spaceVitals.deltaVMps} m/s</span
                  >
                {/if}
                {#if spaceBurnEndurance}
                  <span
                    class="sv-pill"
                    class:warn={!spaceHullWrecked && !dockingActive && spaceBurnEndurance.low}
                    aria-label="ship burn endurance">{spaceBurnEndurance.label}</span
                  >
                  {@const burnCutIdle =
                    app.tacsim.spaceFire.thrustPermille !== null &&
                    app.tacsim.spaceFire.thrustPermille <= 0}
                  <button
                    type="button"
                    class="qbtn"
                    aria-label="cut burn thrust to zero"
                    disabled={spaceHullWrecked || burnCutIdle || !spaceCanMove}
                    title={spaceHullWrecked
                      ? "Hull wrecked — drive offline"
                      : !spaceCanMove
                        ? "Requires Command or Helm bridge station"
                        : burnCutIdle
                          ? "Throttle already at 0%"
                          : "+helm/thrust 0"}
                    onclick={() => {
                      if (!spaceHullWrecked) {
                        onCmd("+helm/thrust 0");
                      }
                    }}>Cut Burn</button
                  >
                {/if}
                {#if spaceVitals && spaceVitals.pdcMode !== null}
                    <button
                      type="button"
                      class="qbtn sv-pdc-btn"
                      class:active={!spaceHullWrecked && spaceVitals.pdcMode === "AUTO"}
                      aria-pressed={!spaceHullWrecked && spaceVitals.pdcMode === "AUTO"}
                      disabled={spaceHullWrecked || !spaceCanFire}
                      title={spaceHullWrecked
                        ? "Hull wrecked — point defense offline"
                        : !spaceCanFire
                          ? "Requires Command or Tactical bridge station"
                          : spaceVitals.pdcMode === "AUTO"
                            ? "Switch point defense to manual control (+tac/pdc manual)"
                            : "Enable automatic point defense (+tac/pdc auto)"}
                      onclick={() => {
                        if (!spaceHullWrecked && spaceCanFire) {
                          sendTacCmd(spaceVitals.pdcMode === "AUTO" ? "+tac/pdc manual" : "+tac/pdc auto");
                        }
                      }}
                      >PDC {spaceVitals.pdcMode === "AUTO" ? "Auto" : "Manual"}</button
                    >
                {/if}
                {#if orbitalHolotankSummary.pdcRangeKm !== null}
                  <span class="sv-pill">PDC Ring {orbitalHolotankSummary.pdcRangeKm} km</span>
                {/if}
                {#if orbitalHolotankSummary.liveTorpedoCount > 0}
                  <span class="sv-pill warn" aria-label="incoming torpedo vitals"
                    >In {orbitalHolotankSummary.liveTorpedoCount} Torp{orbitalHolotankSummary.minTorpedoTtiS !== null
                      ? ` (${orbitalHolotankSummary.minTorpedoTtiS}s)`
                      : ""}</span
                  >
                {/if}
                {#if (orbitalHolotankSummary.outboundTorpedoCount ?? 0) > 0}
                  <span class="sv-pill" aria-label="outbound torpedo vitals"
                    >Out {orbitalHolotankSummary.outboundTorpedoCount}{orbitalHolotankSummary.minOutboundTorpedoTtiS != null
                      ? ` (${orbitalHolotankSummary.minOutboundTorpedoTtiS}s)`
                      : ""}</span
                  >
                {/if}
                {#if app.tacsim.spaceFire.emcon && app.tacsim.spaceFire.emcon.trim().length > 0}
                  {@const emNorm = app.tacsim.spaceFire.emcon.trim().toLowerCase()}
                  {@const nextEmcon = nextSpaceEmconPosture(emNorm)}
                  <button
                    type="button"
                    class="qbtn sv-emcon-btn"
                    class:warn={!spaceHullWrecked && (emNorm === "ghost" || emNorm === "passive")}
                    class:active={!spaceHullWrecked && emNorm === "combat"}
                    aria-pressed={!spaceHullWrecked && emNorm === "combat"}
                    disabled={spaceHullWrecked || !spaceCanSensors}
                    aria-label="ship emcon posture"
                    title={spaceHullWrecked
                      ? "Hull wrecked — EMCON offline"
                      : !spaceCanSensors
                        ? "Requires Command, Tactical, or EW bridge station"
                        : `Cycle EMCON posture (+helm/emcon ${nextEmcon})`}
                    onclick={() => {
                      if (!spaceHullWrecked) onCmd(`+helm/emcon ${nextEmcon}`);
                    }}
                    >Emcon: {emNorm.charAt(0).toUpperCase() + emNorm.slice(1)}</button
                  >
                {/if}
                {#if spaceAttitudeBadge}
                  <span class="sv-pill" aria-label="ship flight attitude and speed">{spaceAttitudeBadge}</span>
                {/if}
                {#if orbitalHolotankSummary.bubbleTitle}
                  <span class="sv-pill" aria-label="space bubble sector title"
                    >{orbitalHolotankSummary.bubbleTitle}</span
                  >
                {/if}
                {#if spaceCanopyLandmarkBadge}
                  <span class="sv-pill" aria-label="nearest celestial reference"
                    >{spaceCanopyLandmarkBadge}</span
                  >
                {/if}
                {#if spaceForceTally}
                  <span class="sv-pill" aria-label="space bubble force tally"
                    >{spaceForceTally.summary}</span
                  >
                {/if}
                {#if spaceEmconAdvisory}
                  <span
                    class="sv-pill"
                    class:warn={spaceEmconAdvisory.kind === "sensors_cold"}
                    aria-label="space emcon posture advisory">{spaceEmconAdvisory.label}</span
                  >
                  <button
                    type="button"
                    class="qbtn"
                    disabled={spaceHullWrecked || !spaceCanSensors}
                    title={spaceHullWrecked
                      ? "Hull wrecked — EMCON offline"
                      : !spaceCanSensors
                        ? "Requires Command, Tactical, or EW bridge station"
                        : spaceEmconAdvisory.actionCommand}
                    onclick={() => {
                      if (!spaceHullWrecked) onCmd(spaceEmconAdvisory.actionCommand);
                    }}
                    >{spaceEmconAdvisory.actionLabel}</button
                  >
                {/if}
                {#if spaceProgradeAlignment}
                  <span
                    class="sv-pill sv-align-pill"
                    data-align={spaceProgradeAlignment.kind}
                    aria-label="ship prograde alignment">{spaceProgradeAlignment.label}</span
                  >
                {/if}
                {#if spaceProgradeSlewCmd}
                  <button
                    type="button"
                    class="qbtn"
                    class:active={!spaceHullWrecked && !dockingActive && spaceProgradeAlignment?.kind === "prograde"}
                    aria-pressed={!spaceHullWrecked && !dockingActive && spaceProgradeAlignment?.kind === "prograde"}
                    disabled={spaceHullWrecked || dockingActive || !spaceCanMove}
                    title={spaceHullWrecked
                      ? "Hull wrecked — attitude offline"
                      : dockingActive
                        ? "6-DOF docking approach active — abort dock first"
                        : !spaceCanMove
                          ? "Requires Command or Helm bridge station"
                          : spaceProgradeSlewCmd}
                    onclick={() => onCmd(spaceProgradeSlewCmd)}>Align Pro</button
                  >
                {/if}
                {#if spaceRetrogradeSlewCmd}
                  <button
                    type="button"
                    class="qbtn"
                    class:active={!spaceHullWrecked && !dockingActive && spaceProgradeAlignment?.kind === "retrograde"}
                    aria-pressed={!spaceHullWrecked && !dockingActive && spaceProgradeAlignment?.kind === "retrograde"}
                    disabled={spaceHullWrecked || dockingActive || !spaceCanMove}
                    title={spaceHullWrecked
                      ? "Hull wrecked — attitude offline"
                      : dockingActive
                        ? "6-DOF docking approach active — abort dock first"
                        : !spaceCanMove
                          ? "Requires Command or Helm bridge station"
                          : spaceRetrogradeSlewCmd}
                    onclick={() => onCmd(spaceRetrogradeSlewCmd)}>Flip Retro</button
                  >
                {/if}
              </div>
            {/if}

            {#if spaceImpactHitmarker}
              <div
                class="space-impact-hitmarker"
                data-hitmarker={spaceImpactHitmarker}
                role="status"
                aria-label="space naval impact hitmarker"
              >
                {spaceImpactHitmarker === "kill" ? "Target Disabled" : "Direct Hit"}
              </div>
            {/if}

            {#if spaceCombatAlerts.length > 0}
              <div class="space-alerts-bar" role="status" aria-label="critical ship combat alerts">
                {#each spaceCombatAlerts as alert (alert.id)}
                  <div class="space-alert-pill" data-severity={alert.severity}>
                    <strong>{alert.label}</strong>
                    <span>{alert.detail}</span>
                    {#if alert.actionLabel && alert.actionCommand}
                      {@const alertCutIdle =
                        alert.actionCommand === "+helm/thrust 0" &&
                        app.tacsim.spaceFire.thrustPermille !== null &&
                        app.tacsim.spaceFire.thrustPermille <= 0}
                      {@const alertDockBlocked =
                        dockingActive &&
                        alert.actionCommand.startsWith("+helm/") &&
                        alert.actionCommand !== "+helm/thrust 0"}
                      {@const alertSeatBlocked = !spaceSeatMaySend(app.tacsim.spaceBridgeSeat, alert.actionCommand)}
                      <button
                        type="button"
                        class="qbtn"
                        disabled={spaceHullWrecked || alertDockBlocked || alertSeatBlocked || alertCutIdle}
                        title={spaceHullWrecked
                          ? "Hull wrecked — systems offline"
                          : alertDockBlocked
                            ? "6-DOF docking approach active — abort dock first"
                            : alertSeatBlocked
                              ? `Another bridge station controls ${alert.actionCommand}`
                              : alertCutIdle
                                ? "Throttle already at 0%"
                                : alert.actionCommand}
                        onclick={() => {
                          if (!spaceHullWrecked && !alertDockBlocked) {
                            onCmd(alert.actionCommand!);
                          }
                        }}>{alert.actionLabel}</button
                      >
                    {/if}
                  </div>
                {/each}
              </div>
            {/if}

            <div class="visor-lock-row">
              <span class="lock-pill" class:active={!spaceHullWrecked && !dockingActive && app.tacsim.spaceFire.lock !== null}>
                {formatHeldLockSummary(app.tacsim.spaceFire, lockedOrbitalRole)}{#if lockedOrbitalClosingBadge} · {lockedOrbitalClosingBadge}{#if lockedClosureEta} ({lockedClosureEta}){/if}{/if}{#if lockedOrbitalAltBadge} · {lockedOrbitalAltBadge}{/if}{#if lockedOrbitalBurnBadge} · {lockedOrbitalBurnBadge}{/if}
              </span>
              {#if lockedSpinalAlignment}
                <span
                  class="spinal-pill"
                  class:aligned={lockedSpinalAlignment.aligned}
                  class:near={lockedSpinalAlignment.near}
                  aria-label="spinal target alignment">{lockedSpinalAlignment.label}</span
                >
                {#if !lockedSpinalAlignment.aligned && lockedOrbitalAim}
                  {@const slewCmd = buildAttitudeSlewCommand(
                    lockedOrbitalAim.bearingDeg,
                    lockedOrbitalAim.pitchDeg,
                  )}
                  <button
                    type="button"
                    class="qbtn"
                    aria-label="slew nose to locked target"
                    disabled={spaceHullWrecked || dockingActive || !spaceCanMove}
                    title={spaceHullWrecked
                      ? "Hull wrecked — attitude offline"
                      : dockingActive
                        ? "6-DOF docking approach active — abort dock first"
                        : !spaceCanMove
                          ? "Requires Command or Helm bridge station"
                          : slewCmd}
                    onclick={() => onCmd(slewCmd)}>Slew to Lock</button
                  >
                {/if}
              {/if}
              {#if spaceFireSolution}
                <span
                  class="solution-pill"
                  data-kind={spaceFireSolution.kind}
                  aria-label="space weapon firing solution">{spaceFireSolution.label}</span
                >
                {#if spaceFireSolution.actionLabel && spaceFireSolution.actionCommand}
                  {@const solNeedsDv =
                    spaceFireSolution.actionCommand.startsWith("+helm/approach") ||
                    spaceFireSolution.actionCommand.startsWith("+helm/match")}
                  {@const solCutIdle =
                    spaceFireSolution.actionCommand === "+helm/thrust 0" &&
                    app.tacsim.spaceFire.thrustPermille !== null &&
                    app.tacsim.spaceFire.thrustPermille <= 0}
                  {@const solSeatBlocked = !spaceSeatMaySend(
                    app.tacsim.spaceBridgeSeat,
                    spaceFireSolution.actionCommand,
                  )}
                  <button
                    type="button"
                    class="qbtn"
                    disabled={spaceHullWrecked || dockingActive || solSeatBlocked || (solNeedsDv && spaceBurnDry) || solCutIdle}
                    data-dry-dv={!spaceHullWrecked && solNeedsDv && spaceBurnDry ? "true" : undefined}
                    title={spaceHullWrecked
                      ? "Hull wrecked — systems offline"
                      : dockingActive
                        ? "6-DOF docking approach active — abort dock first"
                        : solSeatBlocked
                          ? `Another bridge station controls ${spaceFireSolution.actionCommand}`
                          : solNeedsDv && spaceBurnDry
                            ? "Out of propellant (0 m/s dV)"
                            : solCutIdle
                              ? "Throttle already at 0%"
                              : spaceFireSolution.actionCommand}
                    onclick={() => sendTacCmd(spaceFireSolution.actionCommand!)}
                    >{spaceFireSolution.actionLabel}</button
                  >
                {/if}
                {#if spaceFireSolution.order}
                  {@render lockGuidanceButton(spaceFireSolution.order, "Close Intercept")}
                {/if}
              {/if}
              {#if spaceInterceptAdvisory}
                <span
                  class="intercept-pill"
                  data-kind={spaceInterceptAdvisory.kind}
                  aria-label="space intercept maneuver advisory">{spaceInterceptAdvisory.label}</span
                >
                {#if spaceInterceptAdvisory.order}
                  {@render lockGuidanceButton(
                    spaceInterceptAdvisory.order,
                    spaceInterceptAdvisory.order === "match" ? "Match Velocity" : "Chase Intercept",
                  )}
                {/if}
              {/if}
              {#if app.tacsim.spaceFire.mounts.length > 0}
                <span class="readiness-pill" aria-label="space weapon readiness summary"
                  >{spaceHullWrecked ? "Hull Wrecked" : spaceCombatReadiness.summary}</span
                >
              {/if}
              {#if spaceMiningBadge}
                <span class="mining-telemetry-pill" aria-label="space mining telemetry"
                  >{spaceMiningBadge}</span
                >
              {/if}
              {#if app.tacsim.spaceFire.lock}
                {#if !spaceHullWrecked && !dockingActive && !lockedOrbitalNonThreat && orbitalHolotankSummary.pdcRangeKm !== null && orbitalHolotankSummary.pdcRangeKm > 0 && app.tacsim.spaceFire.lock.rangeM <= orbitalHolotankSummary.pdcRangeKm * 1000}
                  <span class="sv-pill warn" aria-label="locked target in pdc range">In PDC</span>
                {/if}
                {#if !spaceHullWrecked && !dockingActive && !lockedOrbitalNonThreat}
                  <div
                    class="band-diagram"
                    aria-label="five band strike diagram"
                    title={spaceStrikeBandInfo?.callout}
                  >
                    {#each spaceStrikeBands as b (b.key)}
                      <span class="band-chip" class:active={b.active} class:exposed={b.active && b.exposed}
                        >{b.label}</span
                      >
                    {/each}
                    {#if spaceStrikeBandInfo}
                      <span
                        class="band-callout"
                        class:exposed={spaceStrikeBandInfo.exposed}
                        aria-label="active strike band advice">{spaceStrikeBandInfo.callout}</span
                      >
                    {/if}
                  </div>
                {/if}
              {/if}
              <div class="visor-btns">
                {#each [0, 250, 500, 750, 1000] as tp (tp)}
                  {@const thrustDry = tp > 0 && spaceBurnDry}
                  <button
                    type="button"
                    class="qbtn"
                    class:active={!spaceHullWrecked && !dockingActive && activeSpaceThrustPreset === tp}
                    aria-pressed={!spaceHullWrecked && !dockingActive && activeSpaceThrustPreset === tp}
                    disabled={spaceHullWrecked || dockingActive || thrustDry || !spaceCanMove}
                    data-dry-dv={!spaceHullWrecked && thrustDry ? "true" : undefined}
                    title={spaceHullWrecked
                      ? "Hull wrecked — drive offline"
                      : dockingActive
                        ? "6-DOF docking approach active — abort dock first"
                        : !spaceCanMove
                          ? "Requires Command or Helm bridge station"
                          : thrustDry
                            ? "Out of propellant (0 m/s dV)"
                            : `+helm/thrust ${tp}`}
                    onclick={() => onCmd(`+helm/thrust ${tp}`)}>{tp / 10}%</button
                  >
                {/each}
                <button
                  type="button"
                  class="qbtn"
                  disabled={spaceHullWrecked || !spaceCanSensors}
                  title={spaceHullWrecked
                    ? "Hull wrecked — sensors offline"
                    : !spaceCanSensors
                      ? "Requires Command, Tactical, or EW bridge station"
                      : "+tac/scan"}
                  onclick={() => sendTacCmd("+tac/scan")}>Scan</button
                >
                {#if !spaceHullWrecked && !dockingActive && spaceCanFire && !lockedOrbitalNonThreat && hasSpaceLock && spaceAlphaStrike.readyOffensiveCount > 0}
                  <button
                    type="button"
                    class="qbtn danger"
                    aria-label="fire alpha strike volley"
                    title={spaceAlphaStrike.commands.join(" ; ")}
                    onclick={() => {
                      for (const cmd of spaceAlphaStrike.commands) {
                        sendTacCmd(cmd);
                      }
                    }}>{spaceAlphaStrike.label}</button
                  >
                {/if}
                <button
                  type="button"
                  class="qbtn danger"
                  disabled={spaceHullWrecked ||
                    dockingActive ||
                    !spaceCanFire ||
                    !hasSpaceLock ||
                    spaceBeamReadiness.isBlocked ||
                    lockedOrbitalNonThreat}
                  data-blocked={spaceHullWrecked ||
                    dockingActive ||
                    !spaceCanFire ||
                    !hasSpaceLock ||
                    spaceBeamReadiness.isBlocked ||
                    lockedOrbitalNonThreat
                    ? "true"
                    : "false"}
                  title={spaceHullWrecked
                    ? "Hull wrecked — weapons offline"
                    : dockingActive
                      ? "6-DOF docking approach active — abort dock first"
                      : !spaceCanFire
                        ? "Requires Command or Tactical bridge station"
                        : !hasSpaceLock
                          ? "Acquire a target lock first (+tac/lock)"
                          : lockedOrbitalNonThreat
                            ? lockedOrbitalRole === "friendly"
                              ? "Friendly target locked — beam fire blocked"
                              : lockedOrbitalRole === "neutral"
                                ? "Neutral contact locked — beam fire blocked"
                                : "Salvage derelict locked — beam fire blocked"
                            : spaceBeamReadiness.isBlocked
                              ? spaceBeamReadiness.offenseLasers === 0
                                ? "All lasers on Defense mode (+tac/pdc offense)"
                                : spaceBeamReadiness.badgeLabel === "Far"
                                  ? "Target past beam reach"
                                  : spaceBeamReadiness.badgeLabel === "Hot"
                                    ? "Offensive beam lasers too hot"
                                    : "Offensive beam lasers offline"
                              : "Fire beam laser battery"}
                  onclick={() => {
                    const lockId = app.tacsim.spaceFire.lock?.id ?? app.tacsim.spaceFire.lockId;
                    sendTacCmd(lockId ? `+tac/beam ${lockId}` : "+tac/beam");
                  }}>Fire Beam</button
                >
                {#if !spaceHullWrecked && spaceBeamReadiness.badgeLabel}
                  <span
                    class="beam-state-badge"
                    data-tone={spaceBeamReadiness.tone}
                    aria-label="beam laser readiness">{spaceBeamReadiness.badgeLabel}</span
                  >
                {/if}
                <button
                  type="button"
                  class="qbtn"
                  disabled={spaceHullWrecked ||
                    dockingActive ||
                    !spaceCanFire ||
                    !hasSpaceLock ||
                    spaceSpinalInventory.isBlocked ||
                    lockedOrbitalNonThreat}
                  data-dry={spaceSpinalInventory.isDry ? "true" : "false"}
                  data-blocked={spaceHullWrecked ||
                    dockingActive ||
                    !spaceCanFire ||
                    !hasSpaceLock ||
                    spaceSpinalInventory.isBlocked ||
                    lockedOrbitalNonThreat
                    ? "true"
                    : "false"}
                  title={spaceHullWrecked
                    ? "Hull wrecked — weapons offline"
                    : dockingActive
                      ? "6-DOF docking approach active — abort dock first"
                      : !spaceCanFire
                        ? "Requires Command or Tactical bridge station"
                        : !hasSpaceLock
                          ? "Acquire a target lock first (+tac/lock)"
                          : lockedOrbitalNonThreat
                            ? lockedOrbitalRole === "friendly"
                              ? "Friendly target locked — railgun fire blocked"
                              : lockedOrbitalRole === "neutral"
                                ? "Neutral contact locked — railgun fire blocked"
                                : "Salvage derelict locked — railgun fire blocked"
                            : spaceSpinalInventory.isDry
                              ? "Spinal railgun magazine is dry"
                              : spaceSpinalInventory.isBlocked
                                ? spaceSpinalInventory.statusSuffix === "Hot"
                                  ? "Spinal railgun too hot"
                                  : spaceSpinalInventory.statusSuffix === "Far"
                                    ? "Target past railgun reach"
                                    : "Spinal railgun offline"
                                : "Fire spinal railgun"}
                  onclick={() => {
                    const lockId = app.tacsim.spaceFire.lock?.id ?? app.tacsim.spaceFire.lockId;
                    sendTacCmd(lockId ? `+tac/railgun ${lockId}` : "+tac/railgun");
                  }}>Fire Railgun</button
                >
                {#if !spaceHullWrecked && spaceSpinalInventory.badgeLabel}
                  <span
                    class="rail-mag-badge"
                    class:dry={spaceSpinalInventory.isDry}
                    class:low={spaceSpinalInventory.isLow}
                    aria-label="spinal railgun slugs">{spaceSpinalInventory.badgeLabel}</span
                  >
                {/if}
                <div class="salvo-group" role="group" aria-label="torpedo salvo size">
                  {#each [1, 2, 4] as cnt (cnt)}
                    {@const salvoUnavailable =
                      spaceHullWrecked ||
                      dockingActive ||
                      !spaceCanFire ||
                      spaceTorpedoInventory.isDry ||
                      (spaceTorpedoInventory.totalRounds !== null &&
                        cnt > spaceTorpedoInventory.totalRounds)}
                    <button
                      type="button"
                      class="qbtn salvo-btn"
                      class:active={!spaceHullWrecked && !dockingActive && torpedoSalvoCount === cnt}
                      aria-pressed={!spaceHullWrecked && !dockingActive && torpedoSalvoCount === cnt}
                      disabled={salvoUnavailable}
                      title={spaceHullWrecked
                        ? "Hull wrecked — weapons offline"
                        : dockingActive
                          ? "6-DOF docking approach active — abort dock first"
                          : !spaceCanFire
                            ? "Requires Command or Tactical bridge station"
                            : spaceTorpedoInventory.isDry
                              ? "Torpedo magazines are dry"
                              : salvoUnavailable
                                ? `Only ${spaceTorpedoInventory.totalRounds} torpedoes remaining`
                                : `Set torpedo salvo size to x${cnt}`}
                      onclick={() => (torpedoSalvoCount = cnt as 1 | 2 | 4)}>x{cnt}</button
                    >
                  {/each}
                  <button
                    type="button"
                    class="qbtn danger"
                    disabled={spaceHullWrecked ||
                      dockingActive ||
                      !spaceCanFire ||
                      !hasSpaceLock ||
                      spaceTorpedoInventory.isBlocked ||
                      lockedOrbitalNonThreat}
                    data-dry={spaceTorpedoInventory.isDry ? "true" : "false"}
                    data-blocked={spaceHullWrecked ||
                      dockingActive ||
                      !spaceCanFire ||
                      !hasSpaceLock ||
                      spaceTorpedoInventory.isBlocked ||
                      lockedOrbitalNonThreat
                      ? "true"
                      : "false"}
                    title={spaceHullWrecked
                      ? "Hull wrecked — weapons offline"
                      : dockingActive
                        ? "6-DOF docking approach active — abort dock first"
                        : !spaceCanFire
                          ? "Requires Command or Tactical bridge station"
                          : !hasSpaceLock
                            ? "Acquire a target lock first (+tac/lock)"
                            : lockedOrbitalNonThreat
                              ? lockedOrbitalRole === "friendly"
                                ? "Friendly target locked — torpedo launch blocked"
                                : lockedOrbitalRole === "neutral"
                                  ? "Neutral contact locked — torpedo launch blocked"
                                  : "Salvage derelict locked — torpedo launch blocked"
                              : spaceTorpedoInventory.isDry
                                ? "Torpedo magazines are dry"
                                : spaceTorpedoInventory.isBlocked
                                  ? spaceTorpedoInventory.statusSuffix === "Hot"
                                    ? "Torpedo tubes too hot"
                                    : spaceTorpedoInventory.statusSuffix === "Far"
                                      ? "Target past torpedo reach"
                                      : "Torpedo tubes offline"
                                  : `Launch x${torpedoSalvoCount} torpedo salvo`}
                    onclick={() =>
                      sendTacCmd(
                        buildTorpedoSalvoCommand(
                          app.tacsim.spaceFire.lock?.id ?? app.tacsim.spaceFire.lockId,
                          torpedoSalvoCount,
                        ),
                      )}>Launch Torpedo</button
                  >
                  {#if !spaceHullWrecked && spaceTorpedoInventory.badgeLabel}
                    <span
                      class="torp-mag-badge"
                      class:dry={spaceTorpedoInventory.isDry}
                      class:low={spaceTorpedoInventory.isLow}
                      aria-label="torpedo magazine rounds">{spaceTorpedoInventory.badgeLabel}</span
                    >
                  {/if}
                </div>
                <button
                  type="button"
                  class="qbtn"
                  class:active={!spaceHullWrecked && spaceLaserPosture.allOffense}
                  aria-pressed={!spaceHullWrecked && spaceLaserPosture.allOffense}
                  disabled={spaceHullWrecked || !spaceCanFire || (app.tacsim.spaceFire.mounts.length > 0 && spaceLaserPosture.totalLasers === 0)}
                  title={spaceHullWrecked
                    ? "Hull wrecked — weapons offline"
                    : !spaceCanFire
                      ? "Requires Command or Tactical bridge station"
                      : app.tacsim.spaceFire.mounts.length > 0 && spaceLaserPosture.totalLasers === 0
                        ? "No dual-mode laser batteries mounted"
                        : "+tac/pdc offense"}
                  onclick={() => sendTacCmd("+tac/pdc offense")}>Laser Offense</button
                >
                <button
                  type="button"
                  class="qbtn"
                  class:active={!spaceHullWrecked && spaceLaserPosture.allDefense}
                  aria-pressed={!spaceHullWrecked && spaceLaserPosture.allDefense}
                  disabled={spaceHullWrecked || !spaceCanFire || (app.tacsim.spaceFire.mounts.length > 0 && spaceLaserPosture.totalLasers === 0)}
                  title={spaceHullWrecked
                    ? "Hull wrecked — weapons offline"
                    : !spaceCanFire
                      ? "Requires Command or Tactical bridge station"
                      : app.tacsim.spaceFire.mounts.length > 0 && spaceLaserPosture.totalLasers === 0
                        ? "No dual-mode laser batteries mounted"
                        : "+tac/pdc point"}
                  onclick={() => sendTacCmd("+tac/pdc point")}>Laser Defense</button
                >
                {#if !spaceHullWrecked && spaceLaserPosture.badgeLabel}
                  <span class="laser-split-badge" aria-label="dual-mode laser allocation"
                    >{spaceLaserPosture.badgeLabel}</span
                  >
                {/if}
                <button
                  type="button"
                  class="qbtn"
                  class:active={!spaceHullWrecked && app.tacsim.spaceFire.pdcMode === "AUTO"}
                  aria-pressed={!spaceHullWrecked && app.tacsim.spaceFire.pdcMode === "AUTO"}
                  disabled={spaceHullWrecked || !spaceCanFire}
                  title={spaceHullWrecked
                    ? "Hull wrecked — point defense offline"
                    : !spaceCanFire
                      ? "Requires Command or Tactical bridge station"
                      : "+tac/pdc auto"}
                  onclick={() => sendTacCmd("+tac/pdc auto")}>Auto Point Defense</button
                >
                {#if !spaceHullWrecked && spacePdcInventory.badgeLabel}
                  <span
                    class="pdc-mag-badge"
                    class:dry={spacePdcInventory.isDry}
                    class:low={spacePdcInventory.isLow}
                    aria-label="point defense ammo">{spacePdcInventory.badgeLabel}</span
                  >
                {/if}
                {#if lockedOrbitalAim}
                  {@const aimDisabled = spaceHullWrecked || dockingActive || !spaceCanMove}
                  <button
                    type="button"
                    class="qbtn"
                    class:active={!aimDisabled && isSpaceAimBoreAligned}
                    aria-pressed={!aimDisabled && isSpaceAimBoreAligned}
                    disabled={aimDisabled}
                    data-aligned={!aimDisabled && isSpaceAimBoreAligned ? "true" : "false"}
                    title={spaceHullWrecked
                      ? "Hull wrecked — RCS offline"
                      : dockingActive
                        ? "6-DOF docking approach active — abort dock first"
                        : !spaceCanMove
                          ? "Requires Command or Helm bridge station"
                          : buildAttitudeSlewCommand(lockedOrbitalAim.bearingDeg, lockedOrbitalAim.pitchDeg)}
                    onclick={() =>
                      onCmd(buildAttitudeSlewCommand(lockedOrbitalAim.bearingDeg, lockedOrbitalAim.pitchDeg))}
                    >Aim Nose ({String(lockedOrbitalAim.bearingDeg).padStart(3, "0")}° {lockedOrbitalAim.pitchDeg >= 0 ? `+${lockedOrbitalAim.pitchDeg}` : lockedOrbitalAim.pitchDeg}°)</button
                  >
                {/if}
                {#if orbitalLeadPip}
                  {@const leadDisabled = spaceHullWrecked || dockingActive || !spaceCanMove}
                  <button
                    type="button"
                    class="qbtn"
                    class:active={!leadDisabled && isSpaceLeadBoreAligned}
                    aria-pressed={!leadDisabled && isSpaceLeadBoreAligned}
                    disabled={leadDisabled}
                    data-aligned={!leadDisabled && isSpaceLeadBoreAligned ? "true" : "false"}
                    aria-label="slew nose to ballistic lead solution"
                    title={spaceHullWrecked
                      ? "Hull wrecked — RCS offline"
                      : dockingActive
                        ? "6-DOF docking approach active — abort dock first"
                        : !spaceCanMove
                          ? "Requires Command or Helm bridge station"
                          : `Ballistic lead (${orbitalLeadPip.flightSec}s): ${orbitalLeadPip.command}`}
                    onclick={() => onCmd(orbitalLeadPip.command)}
                    >Lead Nose ({String(orbitalLeadPip.bearingDeg).padStart(3, "0")}° {orbitalLeadPip.pitchDeg >= 0 ? `+${orbitalLeadPip.pitchDeg}` : orbitalLeadPip.pitchDeg}° · {orbitalLeadPip.flightSec}s)</button
                  >
                {/if}
                {#if orbitalHolotankSummary.contacts.length > 0}
                  {@const curOrbitalId =
                    app.tacsim.spaceFire.lock?.id ??
                    app.tacsim.spaceFire.lockId ??
                    app.tacsim.spaceFire.mining?.approachingRock ??
                    app.tacsim.spaceFire.mining?.matchedRock ??
                    lastCycledOrbitalId}
                  {@const nextOrbitalTarget = nextOrbitalTargetAfter(curOrbitalId, 1)}
                  {@const canCycleNextOrbital = Boolean(
                    !spaceHullWrecked &&
                      !dockingActive &&
                      nextOrbitalTarget &&
                      (nextOrbitalTarget.target.id !== curOrbitalId || nextOrbitalTarget.total > 1),
                  )}
                  <button
                    type="button"
                    class="qbtn"
                    aria-label="cycle next orbital target"
                    disabled={!canCycleNextOrbital}
                    data-next-target={nextOrbitalTarget?.target.id ?? ""}
                    title={spaceHullWrecked
                      ? "Hull wrecked — sensors offline"
                      : dockingActive
                        ? "6-DOF docking approach active — abort dock first"
                        : !spaceCanSensors && !spaceCanMove
                          ? "Requires Command, Helm, Tactical, or EW bridge station"
                          : canCycleNextOrbital && nextOrbitalTarget
                            ? `Lock next: ${nextOrbitalTarget.target.label ?? nextOrbitalTarget.target.id} (Tab)`
                            : "No other orbital target to lock"}
                    onclick={() => {
                      const next = nextOrbitalTargetAfter(curOrbitalId, 1);
                      if (!next) return;
                      lastCycledOrbitalId = next.target.id;
                      sendTacCmd(orbitalTargetCommand(next.target));
                    }}>Next Target</button
                  >
                {/if}
                {#if app.tacsim.spaceFire.lock || app.tacsim.spaceFire.lockId}
                  <button
                    type="button"
                    class="qbtn"
                    disabled={spaceHullWrecked || dockingActive || !spaceCanSensors}
                    title={spaceHullWrecked
                      ? "Hull wrecked — sensors offline"
                      : dockingActive
                        ? "6-DOF docking approach active — abort dock first"
                        : !spaceCanSensors
                          ? "Requires Command, Tactical, or EW bridge station"
                          : "+tac/lock off"}
                    onclick={() => sendTacCmd("+tac/lock off")}
                    >Clear Lock</button
                  >
                {/if}
                <button
                  type="button"
                  class="qbtn"
                  disabled={spaceHullWrecked || dockingActive || !spaceCanMove || spacePicketBlock !== null}
                  title={spaceHullWrecked
                    ? "Hull wrecked — comms offline"
                    : dockingActive
                      ? "6-DOF docking approach active — abort dock first"
                      : !spaceCanMove
                        ? "Requires Command or Helm bridge station"
                        : (spacePicketBlock ?? "+helm/submit")}
                  onclick={() => onCmd("+helm/submit")}>Customs Submit</button
                >
                <button
                  type="button"
                  class="qbtn danger"
                  disabled={spaceHullWrecked ||
                    spaceBurnDry ||
                    dockingActive ||
                    !spaceCanMove ||
                    spacePicketBlock !== null}
                  data-dry-dv={spaceBurnDry ? "true" : undefined}
                  title={spaceHullWrecked
                    ? "Hull wrecked — drive offline"
                    : dockingActive
                      ? "6-DOF docking approach active — abort dock first"
                      : !spaceCanMove
                        ? "Requires Command or Helm bridge station"
                        : spaceBurnDry
                          ? "Out of propellant (0 m/s dV)"
                          : (spacePicketBlock ?? "+helm/run")}
                  onclick={() => {
                    if (twice.press("+helm/run")) onCmd("+helm/run");
                  }}
                  >{twice.armed("+helm/run") ? "Confirm Run Picket" : "Run Picket"}</button
                >
                <button
                  type="button"
                  class="qbtn"
                  class:active={showSpaceKeys}
                  aria-expanded={showSpaceKeys}
                  onclick={() => (showSpaceKeys = !showSpaceKeys)}>Keys ?</button
                >
              </div>
            </div>

            {#if showSpaceKeys}
              <div class="space-keys-strip" aria-label="space combat keyboard shortcuts">
                <span class="sk-group"><strong>View:</strong> <kbd>v</kbd> Cycle · <kbd>Tab</kbd> Target · <kbd>Z</kbd> Holo Zoom · <kbd>+</kbd>/<kbd>-</kbd> Zoom · <kbd>,</kbd>/<kbd>.</kbd> Orbit/Look · <kbd>Ctrl+K</kbd> Palette</span>
                <span class="sk-group"><strong>Fire:</strong> <kbd>Space</kbd>/<kbd>F1</kbd> Beam · <kbd>G</kbd> Alpha · <kbd>T</kbd>/<kbd>F2</kbd> Torp · <kbd>F</kbd>/<kbd>F3</kbd> Rail · <kbd>R</kbd> Scan · <kbd>P</kbd> PDC · <kbd>K</kbd> EMCON · <kbd>X</kbd> Stop · <kbd>U</kbd> Decouple · <kbd>O</kbd> Pro · <kbd>B</kbd> Retro · <kbd>J</kbd> Aim/Lead · <kbd>Y</kbd> Approach</span>
                <span class="sk-group"><strong>Dock:</strong> <kbd>W/A/S/D</kbd> Trans · <kbd>Arrows</kbd> Pitch/Yaw · <kbd>Q</kbd>/<kbd>E</kbd> Roll · <kbd>R</kbd>/<kbd>F</kbd> Closure · <kbd>X</kbd> Dampeners · <kbd>Backspace</kbd> Abort</span>
              </div>
            {/if}

            <div class="visor-bridge-row" aria-label="bridge emcon and guidance controls">
              <div class="bridge-group">
                <span class="bridge-lbl">EMCON</span>
                {#each ["ghost", "passive", "standard", "combat"] as mode (mode)}
                  <button
                    type="button"
                    class="qbtn"
                    class:active={!spaceHullWrecked && app.tacsim.spaceFire.emcon.toLowerCase() === mode}
                    aria-pressed={!spaceHullWrecked && app.tacsim.spaceFire.emcon.toLowerCase() === mode}
                    disabled={spaceHullWrecked || !spaceCanSensors}
                    title={spaceHullWrecked
                      ? "Hull wrecked — EMCON offline"
                      : !spaceCanSensors
                        ? "Requires Command, Tactical, or EW bridge station"
                        : `+helm/emcon ${mode}`}
                    onclick={() => onCmd(`+helm/emcon ${mode}`)}
                    >{mode.charAt(0).toUpperCase() + mode.slice(1)}</button
                  >
                {/each}
              </div>
              <div class="bridge-group">
                <span class="bridge-lbl">Guidance</span>
                {#each ["prograde", "retrograde"] as gmode (gmode)}
                  {@const guidDisabled = spaceHullWrecked || dockingActive || !spaceCanMove || !inDecoupledFreeFlight || spaceBurnDry}
                  <button
                    type="button"
                    class="qbtn"
                    class:active={!guidDisabled && app.tacsim.spaceGuidanceMode === gmode}
                    aria-pressed={!guidDisabled && app.tacsim.spaceGuidanceMode === gmode}
                    disabled={guidDisabled}
                    data-dry-dv={spaceBurnDry ? "true" : undefined}
                    title={spaceHullWrecked
                      ? "Hull wrecked — drive offline"
                      : dockingActive
                        ? "6-DOF docking approach active — abort dock first"
                        : !spaceCanMove
                          ? "Requires Command or Helm bridge station"
                          : !inDecoupledFreeFlight
                            ? "Prograde and retrograde work only in free flight. On a passage to a port, press Decouple first"
                            : spaceBurnDry
                              ? "Out of propellant (0 m/s dV)"
                              : `+helm/guidance ${gmode}`}
                    onclick={() => onCmd(`+helm/guidance ${gmode}`)}
                    >{gmode.charAt(0).toUpperCase() + gmode.slice(1)}</button
                  >
                {/each}
                {@render lockGuidanceButton("intercept", "Intercept")}
                {@render lockGuidanceButton("match", "Match")}
                <button
                  type="button"
                  class="qbtn"
                  class:active={!spaceHullWrecked && !dockingActive && inDecoupledFreeFlight}
                  aria-pressed={!spaceHullWrecked && !dockingActive && inDecoupledFreeFlight}
                  disabled={spaceHullWrecked || dockingActive || !spaceCanMove}
                  title={spaceHullWrecked
                    ? "Hull wrecked — RCS offline"
                    : dockingActive
                      ? "6-DOF docking approach active — abort dock first"
                      : !spaceCanMove
                        ? "Requires Command or Helm bridge station"
                        : "+helm/decouple"}
                  onclick={() => onCmd("+helm/decouple")}
                  >{inDecoupledFreeFlight ? "Decoupled" : "Decouple"}</button
                >
              </div>
              <div class="bridge-group" aria-label="space doctrine presets">
                <span class="bridge-lbl">Doctrine</span>
                <button
                  type="button"
                  class="qbtn danger"
                  class:active={!spaceHullWrecked && activeSpaceDoctrine === "combat_ready"}
                  aria-pressed={!spaceHullWrecked && activeSpaceDoctrine === "combat_ready"}
                  disabled={spaceHullWrecked || !spaceCanSensors || !spaceCanFire}
                  title={spaceHullWrecked
                    ? "Hull wrecked — systems offline"
                    : !spaceCanSensors || !spaceCanFire
                      ? "Requires Command or Tactical bridge station"
                      : "Combat Emcon + Auto PDC + Active Scan"}
                  onclick={() => {
                    for (const cmd of buildSpaceDoctrinePresetCommands("combat_ready")) {
                      onCmd(cmd);
                    }
                  }}>Battle Stations</button
                >
                <button
                  type="button"
                  class="qbtn"
                  class:active={!spaceHullWrecked && !dockingActive && activeSpaceDoctrine === "silent_running"}
                  aria-pressed={!spaceHullWrecked && !dockingActive && activeSpaceDoctrine === "silent_running"}
                  disabled={spaceHullWrecked || dockingActive || !spaceCanSensors || !spaceCanMove}
                  title={spaceHullWrecked
                    ? "Hull wrecked — systems offline"
                    : dockingActive
                      ? "6-DOF docking approach active — abort dock first"
                      : !spaceCanSensors || !spaceCanMove
                        ? "Requires Command bridge station (movement + sensors)"
                        : "Ghost Emcon + Cut Thrust (0%)"}
                  onclick={() => {
                    for (const cmd of buildSpaceDoctrinePresetCommands("silent_running")) {
                      onCmd(cmd);
                    }
                  }}>Silent Running</button
                >
              </div>
              <div class="bridge-group">
                <select
                  class="bridge-select"
                  aria-label="free-flight autopilot destination"
                  disabled={spaceHullWrecked || dockingActive || inActiveSpaceBubble || !spaceCanMove || app.tacsim.spaceFlightMode === "docked"}
                  title={spaceHullWrecked
                    ? "Hull wrecked — drive offline"
                    : dockingActive
                      ? "6-DOF docking approach active — abort dock first"
                      : inActiveSpaceBubble
                        ? "Autopilot unavailable inside an active space bubble"
                        : !spaceCanMove
                          ? "Requires Command or Helm bridge station"
                          : app.tacsim.spaceFlightMode === "docked"
                            ? "Undock first (+ship/undock)"
                            : undefined}
                  bind:value={selectedAutopilotDest}
                >
                  <option value="ceres">Ceres</option>
                  <option value="stickney">Stickney</option>
                  <option value="luna">Luna</option>
                  <option value="deimos">Deimos</option>
                  <option value="titan">Titan</option>
                </select>
                <button
                  type="button"
                  class="qbtn"
                  class:active={!spaceHullWrecked && !dockingActive && Boolean(app.tacsim.spaceAutopilotDest)}
                  aria-pressed={!spaceHullWrecked && !dockingActive && Boolean(app.tacsim.spaceAutopilotDest)}
                  disabled={spaceHullWrecked || spaceBurnDry || dockingActive || inActiveSpaceBubble || !spaceCanMove || app.tacsim.spaceFlightMode === "docked"}
                  data-dry-dv={spaceBurnDry ? "true" : undefined}
                  title={spaceHullWrecked
                    ? "Hull wrecked — drive offline"
                    : dockingActive
                      ? "6-DOF docking approach active — abort dock first"
                      : inActiveSpaceBubble
                        ? "Autopilot unavailable inside an active space bubble"
                        : !spaceCanMove
                          ? "Requires Command or Helm bridge station"
                          : app.tacsim.spaceFlightMode === "docked"
                            ? "Undock first (+ship/undock)"
                            : spaceBurnDry
                              ? "Out of propellant (0 m/s dV)"
                              : buildAutopilotCommand(selectedAutopilotDest)}
                  onclick={() => onCmd(buildAutopilotCommand(selectedAutopilotDest))}
                  >{app.tacsim.spaceAutopilotDest
                    ? `Autopilot: ${app.tacsim.spaceAutopilotDest}`
                    : "Autopilot"}</button
                >
              </div>
              <div class="bridge-group">
                <select
                  class="bridge-select"
                  aria-label="bridge station selector"
                  bind:value={selectedBridgeSeat}
                >
                  <option value="command">Command</option>
                  <option value="helm">Helm</option>
                  <option value="tactical">Tactical</option>
                  <option value="ew">EW / Sensors</option>
                  <option value="engineering">Engineering</option>
                  <option value="flight_ops">Flight Ops</option>
                </select>
                <button
                  type="button"
                  class="qbtn"
                  class:active={app.tacsim.spaceBridgeSeat === selectedBridgeSeat}
                  aria-pressed={app.tacsim.spaceBridgeSeat === selectedBridgeSeat}
                  disabled={app.tacsim.spaceBridgeSeat === selectedBridgeSeat}
                  title={app.tacsim.spaceBridgeSeat === selectedBridgeSeat
                    ? "Already holding this bridge station"
                    : `+helm/station ${selectedBridgeSeat}`}
                  onclick={() => onCmd(`+helm/station ${selectedBridgeSeat}`)}>Claim Seat</button
                >
                {#if app.tacsim.spaceBridgeSeat}
                  <span class="sv-pill" aria-label="active bridge station"
                    >Seat: {app.tacsim.spaceBridgeSeat === "ew"
                      ? "EW"
                      : app.tacsim.spaceBridgeSeat === "flight_ops"
                        ? "Flight Ops"
                        : app.tacsim.spaceBridgeSeat.charAt(0).toUpperCase() +
                          app.tacsim.spaceBridgeSeat.slice(1)}</span
                  >
                {/if}
                {#if app.tacsim.spaceSeatAssigned}
                  <button
                    type="button"
                    class="qbtn"
                    title="+helm/station off"
                    onclick={() => onCmd("+helm/station off")}>Vacate</button
                  >
                {/if}
              </div>
              {#if app.tacsim.spaceFire.lock || app.tacsim.spaceFire.lockId}
                <div class="bridge-group">
                  <input
                    type="text"
                    class="hail-input"
                    aria-label="space hail message"
                    placeholder="Hail message..."
                    disabled={spaceHullWrecked}
                    bind:value={spaceHailDraft}
                    onkeydown={(e) => {
                      if (e.key === "Enter" && !spaceHullWrecked) {
                        e.preventDefault();
                        submitSpaceHail();
                      }
                    }}
                  />
                  <button
                    type="button"
                    class="qbtn"
                    disabled={spaceHullWrecked}
                    title={spaceHullWrecked ? "Hull wrecked — comms offline" : undefined}
                    onclick={submitSpaceHail}>Hail</button
                  >
                </div>
              {/if}
            </div>

            <div class="visor-bridge-row" aria-label="naval armor roll, combat burn, and salvage tow controls">
              <div class="bridge-group">
                <span class="bridge-lbl">Armor Roll</span>
                {#each [
                  { deg: -90, label: "Roll -90°" },
                  { deg: 0, label: "Level 0°" },
                  { deg: 90, label: "Roll +90°" },
                  { deg: 180, label: "Invert 180°" },
                ] as rp (rp.deg)}
                  <button
                    type="button"
                    class="qbtn"
                    class:active={!spaceHullWrecked && !dockingActive && activeSpaceRollPreset === rp.deg}
                    aria-pressed={!spaceHullWrecked && !dockingActive && activeSpaceRollPreset === rp.deg}
                    disabled={spaceHullWrecked || dockingActive || !spaceCanMove}
                    title={spaceHullWrecked
                      ? "Hull wrecked — attitude thrusters offline"
                      : dockingActive
                        ? "6-DOF docking approach active — abort dock first"
                        : !spaceCanMove
                          ? "Requires Command or Helm bridge station"
                          : buildRollManeuverCommand(rp.deg)}
                    onclick={() => onCmd(buildRollManeuverCommand(rp.deg))}>{rp.label}</button
                  >
                {/each}
              </div>
              <div class="bridge-group">
                <span class="bridge-lbl">Spinal Slew</span>
                <button
                  type="button"
                  class="qbtn"
                  disabled={spaceHullWrecked || dockingActive || !spaceCanMove}
                  title={spaceHullWrecked
                    ? "Hull wrecked — attitude thrusters offline"
                    : dockingActive
                      ? "6-DOF docking approach active — abort dock first"
                      : !spaceCanMove
                        ? "Requires Command or Helm bridge station"
                        : undefined}
                  onclick={() => slewSpaceAttitude(-15, 0)}>Yaw -15°</button
                >
                <button
                  type="button"
                  class="qbtn"
                  disabled={spaceHullWrecked || dockingActive || !spaceCanMove}
                  title={spaceHullWrecked
                    ? "Hull wrecked — attitude thrusters offline"
                    : dockingActive
                      ? "6-DOF docking approach active — abort dock first"
                      : !spaceCanMove
                        ? "Requires Command or Helm bridge station"
                        : undefined}
                  onclick={() => slewSpaceAttitude(15, 0)}>Yaw +15°</button
                >
                <button
                  type="button"
                  class="qbtn"
                  disabled={spaceHullWrecked || dockingActive || !spaceCanMove}
                  title={spaceHullWrecked
                    ? "Hull wrecked — attitude thrusters offline"
                    : dockingActive
                      ? "6-DOF docking approach active — abort dock first"
                      : !spaceCanMove
                        ? "Requires Command or Helm bridge station"
                        : undefined}
                  onclick={() => slewSpaceAttitude(0, -10)}>Pitch -10°</button
                >
                <button
                  type="button"
                  class="qbtn"
                  disabled={spaceHullWrecked || dockingActive || !spaceCanMove}
                  title={spaceHullWrecked
                    ? "Hull wrecked — attitude thrusters offline"
                    : dockingActive
                      ? "6-DOF docking approach active — abort dock first"
                      : !spaceCanMove
                        ? "Requires Command or Helm bridge station"
                        : undefined}
                  onclick={() => slewSpaceAttitude(0, 10)}>Pitch +10°</button
                >
                <button
                  type="button"
                  class="qbtn"
                  class:active={!spaceHullWrecked && !dockingActive && isSpaceAttitudeZero}
                  aria-pressed={!spaceHullWrecked && !dockingActive && isSpaceAttitudeZero}
                  disabled={spaceHullWrecked || dockingActive || !spaceCanMove}
                  title={spaceHullWrecked
                    ? "Hull wrecked — attitude thrusters offline"
                    : dockingActive
                      ? "6-DOF docking approach active — abort dock first"
                      : !spaceCanMove
                        ? "Requires Command or Helm bridge station"
                        : undefined}
                  onclick={() => slewSpaceAttitude(0, 0, true)}>Zero</button
                >
              </div>
              <div class="bridge-group">
                <span class="bridge-lbl">Combat Burn</span>
                {#each combatBurnButtons as push (push.id)}
                  <button
                    type="button"
                    class="qbtn"
                    disabled={spaceHullWrecked || spaceBurnDry || dockingActive || !spaceCanMove}
                    data-dry-dv={!spaceHullWrecked && spaceBurnDry ? "true" : undefined}
                    title={spaceHullWrecked
                      ? "Hull wrecked — drive offline"
                      : dockingActive
                        ? "6-DOF docking approach active — abort dock first"
                        : !spaceCanMove
                          ? "Requires Command or Helm bridge station"
                          : spaceBurnDry
                            ? "Out of propellant (0 m/s dV)"
                            : maneuverCmd(push.id)}
                    onclick={() => onCmd(maneuverCmd(push.id))}>{push.label}</button
                  >
                {/each}
              </div>
              <div class="bridge-group">
                <span class="bridge-lbl">Salvage</span>
                {#if app.tacsim.spaceTowTarget}
                  <span class="sv-pill" aria-label="active salvage tow"
                    >Tow {app.tacsim.spaceTowTarget}</span
                  >
                {/if}
                {#if app.tacsim.spaceFire.lock || app.tacsim.spaceFire.lockId}
                  {@const lockTarget = app.tacsim.spaceFire.lock?.id ?? app.tacsim.spaceFire.lockId}
                  {@const towTarget = lockedOrbitalKnownNonDerelict
                    ? (nearestDerelictOrbital?.id ?? null)
                    : lockTarget}
                  {@const towClamped = app.tacsim.spaceClampedDerelict === towTarget}
                  <button
                    type="button"
                    class="qbtn"
                    disabled={spaceHullWrecked || spaceBurnDry || dockingActive || !spaceCanMove || lockedOrbitalKnownNonDerelict}
                    data-dry-dv={!spaceHullWrecked && spaceBurnDry ? "true" : undefined}
                    title={spaceHullWrecked
                      ? "Hull wrecked — drive offline"
                      : dockingActive
                        ? "6-DOF docking approach active — abort dock first"
                        : !spaceCanMove
                          ? "Requires Command or Helm bridge station"
                          : lockedOrbitalKnownNonDerelict
                            ? "Disable target ship drive before approaching for collar docking"
                            : spaceBurnDry
                              ? "Out of propellant (0 m/s dV)"
                              : `+helm/approach ${lockTarget}`}
                    onclick={() => onCmd(`+helm/approach ${lockTarget}`)}>Approach Lock</button
                  >
                  <button
                    type="button"
                    class="qbtn"
                    class:danger={dockingActive}
                    disabled={(!dockingActive && (spaceHullWrecked || spaceBurnDry || lockedOrbitalKnownNonDerelict)) || !spaceCanMove}
                    data-dry-dv={!spaceHullWrecked && !dockingActive && spaceBurnDry ? "true" : undefined}
                    title={dockingActive
                      ? "+helm/dock abort"
                      : spaceHullWrecked
                        ? "Hull wrecked — docking collar offline"
                        : !spaceCanMove
                          ? "Requires Command or Helm bridge station"
                          : lockedOrbitalKnownNonDerelict
                            ? "Disable target ship drive before docking"
                            : spaceBurnDry
                              ? "Out of propellant (0 m/s dV)"
                              : `+helm/dock ${lockTarget}`}
                    onclick={() =>
                      onCmd(dockingActive ? "+helm/dock abort" : `+helm/dock ${lockTarget}`)}
                    >{dockingActive ? "Abort Dock" : "Dock Lock"}</button
                  >
                  <button
                    type="button"
                    class="qbtn"
                    class:active={!spaceHullWrecked && Boolean(app.tacsim.spaceTowTarget)}
                    aria-pressed={!spaceHullWrecked && Boolean(app.tacsim.spaceTowTarget)}
                    disabled={spaceHullWrecked ||
                      dockingActive ||
                      !spaceCanMove ||
                      Boolean(app.tacsim.spaceTowTarget) ||
                      !towTarget ||
                      !towClamped}
                    title={spaceHullWrecked
                      ? "Hull wrecked — tow rig offline"
                      : dockingActive
                        ? "6-DOF docking approach active — abort dock first"
                        : !spaceCanMove
                          ? "Requires Command or Helm bridge station"
                          : app.tacsim.spaceTowTarget
                            ? `Already towing ${app.tacsim.spaceTowTarget} — release tow first`
                            : !towTarget
                              ? "Locked contact is not a salvageable derelict"
                              : !towClamped
                                ? "Complete 6-DOF hard-dock clamp before attaching tow line"
                                : `+helm/tow ${towTarget}`}
                    onclick={() => {
                      if (towTarget) onCmd(buildSalvageTowCommand(towTarget));
                    }}>{app.tacsim.spaceTowTarget ? `Tow ${app.tacsim.spaceTowTarget}` : "Attach Tow"}</button
                  >
                {/if}
                <button
                  type="button"
                  class="qbtn"
                  class:danger={!spaceHullWrecked && Boolean(app.tacsim.spaceTowTarget)}
                  disabled={spaceHullWrecked || !spaceCanMove || !app.tacsim.spaceTowTarget}
                  title={spaceHullWrecked
                    ? "Hull wrecked — tow rig offline"
                    : !spaceCanMove
                      ? "Requires Command or Helm bridge station"
                      : app.tacsim.spaceTowTarget
                        ? "+helm/tow release"
                        : "No active salvage tow line"}
                  onclick={() => {
                    const cmd = buildSalvageTowCommand(null, true);
                    if (twice.press(cmd)) onCmd(cmd);
                  }}
                  >{twice.armed(buildSalvageTowCommand(null, true)) ? "Confirm Release Tow" : "Release Tow"}</button
                >
              </div>
            </div>

            {#if orbitalHolotankSummary.contacts.length > 0}
              <div class="visor-contacts-row" aria-label="orbital contact selector">
                <span class="bridge-lbl">Contacts</span>
                {#if spaceHullWrecked}
                  <span class="sv-pill danger" aria-label="orbital contacts hull wrecked badge">Hull Wrecked</span>
                {/if}
                {#if dockingActive}
                  <span class="sv-pill info" aria-label="orbital contacts docking active badge">Docking</span>
                {/if}
                {#if spaceBurnDry}
                  <span class="sv-pill warn" aria-label="propellant exhausted warning">0 dV</span>
                {/if}
                {#each ["all", "hostile", "ships", "rocks"] as const as cf (cf)}
                  {@const filterEmpty =
                    cf !== "all" && orbitalContactCounts[cf] === 0 && orbitalContactFilter !== cf}
                  <button
                    type="button"
                    class="qbtn"
                    class:active={orbitalContactFilter === cf}
                    aria-pressed={orbitalContactFilter === cf}
                    aria-label={cf === "hostile" ? "Hostiles" : cf.charAt(0).toUpperCase() + cf.slice(1)}
                    disabled={filterEmpty}
                    title={filterEmpty ? "No matching contacts in bubble" : undefined}
                    onclick={() => (orbitalContactFilter = cf)}
                    >{cf === "hostile" ? "Hostiles" : cf.charAt(0).toUpperCase() + cf.slice(1)} ({orbitalContactCounts[cf]})</button
                  >
                {/each}
                {#if orbitalHolotankSummary.derelictCount > 0}
                  <button
                    type="button"
                    class="qbtn"
                    class:active={orbitalContactFilter === "derelicts"}
                    aria-pressed={orbitalContactFilter === "derelicts"}
                    onclick={() => (orbitalContactFilter = "derelicts")}
                    >Derelicts ({orbitalHolotankSummary.derelictCount})</button
                  >
                {/if}
                <button
                  type="button"
                  class="qbtn"
                  aria-label="toggle orbital contact sort"
                  class:active={orbitalContactSort === "threat"}
                  aria-pressed={orbitalContactSort === "threat"}
                  onclick={() =>
                    (orbitalContactSort = orbitalContactSort === "range" ? "threat" : "range")}
                  >{orbitalContactSort === "threat" ? "Sort: Threat" : "Sort: Range"}</button
                >
                {#if nearestHostileOrbital}
                  {@const nearestHostileLocked =
                    (app.tacsim.spaceFire.lock?.id ?? app.tacsim.spaceFire.lockId ?? "").toLowerCase() ===
                    nearestHostileOrbital.id.toLowerCase()}
                  <button
                    type="button"
                    class="qbtn danger"
                    class:active={!spaceHullWrecked && nearestHostileLocked}
                    aria-pressed={!spaceHullWrecked && nearestHostileLocked}
                    disabled={spaceHullWrecked || dockingActive || nearestHostileLocked || !spaceCanSensors}
                    title={spaceHullWrecked
                      ? "Hull wrecked — sensors offline"
                      : dockingActive
                        ? "6-DOF docking approach active — abort dock first"
                        : !spaceCanSensors
                          ? "Requires Command, Tactical, or EW bridge station"
                          : nearestHostileLocked
                            ? "Already locked on nearest hostile"
                            : `+tac/lock ${nearestHostileOrbital.id}`}
                    onclick={() => sendTacCmd(`+tac/lock ${nearestHostileOrbital.id}`)}
                    >Lock Hostile ({nearestHostileOrbital.label})</button
                  >
                {/if}
                {#each filteredOrbitalContacts.slice(0, 8) as ct (ct.id)}
                  {@const isLocked =
                    (app.tacsim.spaceFire.lock?.id ?? app.tacsim.spaceFire.lockId ?? "").toLowerCase() ===
                    ct.id.toLowerCase()}
                  {@const ctEta =
                    !ct.isRock && ct.rangeKm !== null
                      ? formatClosureEtaBadge(ct.rangeKm * 1000, ct.closingMps)
                      : null}
                  {@const ctAlt = !ct.isRock ? formatAltitudeDeltaBadge(ct.deltaZKm) : null}
                  {@const inPdc =
                    !ct.isRock &&
                    !ct.isFriendly &&
                    !ct.isDerelict &&
                    ct.isHostile &&
                    orbitalHolotankSummary.pdcRangeKm !== null &&
                    orbitalHolotankSummary.pdcRangeKm > 0 &&
                    ct.rangeKm !== null &&
                    ct.rangeKm <= orbitalHolotankSummary.pdcRangeKm}
                  <button
                    type="button"
                    class="contact-pill"
                    class:locked={isLocked}
                    aria-pressed={isLocked}
                    class:hostile={ct.isHostile && !ct.isDerelict}
                    class:friendly={ct.isFriendly}
                    class:derelict={ct.isDerelict === true}
                    disabled={spaceHullWrecked ||
                      dockingActive ||
                      !(ct.isRock ? spaceCanMove : spaceCanSensors) ||
                      (ct.isRock && spaceBurnDry) ||
                      (!ct.isRock && isLocked)}
                    data-dry-dv={!spaceHullWrecked && ct.isRock && spaceBurnDry ? "true" : undefined}
                    data-in-pdc={!spaceHullWrecked && !dockingActive && inPdc ? "true" : undefined}
                    data-lock-tone={isLocked
                      ? ct.isDerelict
                        ? "derelict"
                        : ct.isFriendly
                          ? "friendly"
                          : "hostile"
                      : undefined}
                    title={spaceHullWrecked
                      ? "Hull wrecked — sensors offline"
                      : dockingActive
                        ? "6-DOF docking approach active — abort dock first"
                        : ct.isRock && !spaceCanMove
                          ? "Requires Command or Helm bridge station"
                          : !ct.isRock && !spaceCanSensors
                            ? "Requires Command, Tactical, or EW bridge station"
                            : ct.isRock && spaceBurnDry
                              ? "Out of propellant (0 m/s dV)"
                              : !ct.isRock && isLocked
                                ? `Already locked onto ${ct.label}`
                                : undefined}
                    onclick={() =>
                      sendTacCmd(ct.isRock ? `+helm/approach ${ct.id}` : `+tac/lock ${ct.id}`)}
                  >
                    <span>{ct.label}{#if ct.isDerelict}{" "}[Derelict]{:else if ct.isFriendly}{" "}[Ally]{/if}{#if app.tacsim.spaceTowContact === ct.id}{" "}[Towed]{/if}</span>
                    {#if ct.rangeKm !== null}
                      <span class="ct-range">{ct.rangeKm} km</span>
                    {/if}
                    {#if !spaceHullWrecked && !dockingActive && inPdc}
                      <span class="ct-pdc" aria-label={`contact ${ct.id} inside pdc range`}>In PDC</span>
                    {/if}
                    {#if !ct.isRock && typeof ct.bearingDeg === "number"}
                      <span class="ct-brg" aria-label={`bearing for ${ct.id}`}
                        >{String(ct.bearingDeg).padStart(3, "0")}°{#if typeof ct.pitchDeg === "number" && ct.pitchDeg !== 0}
                          {" "}{ct.pitchDeg > 0 ? `+${ct.pitchDeg}` : ct.pitchDeg}°{/if}</span
                      >
                    {/if}
                    {#if formatClosingSpeedBadge(ct.closingMps)}
                      <span class="ct-closing" class:closing={(ct.closingMps ?? 0) > 0}
                        >{formatClosingSpeedBadge(ct.closingMps)}</span
                      >
                    {/if}
                    {#if ctEta}
                      <span class="ct-eta">{ctEta}</span>
                    {/if}
                    {#if ctAlt}
                      <span class="ct-alt" data-dir={(ct.deltaZKm ?? 0) > 0 ? "above" : "below"}>{ctAlt}</span>
                    {/if}
                    {#if formatContactBurnBadge(ct.accelMps2)}
                      <span class="ct-burn">{formatContactBurnBadge(ct.accelMps2)}</span>
                    {/if}
                    {#if isLocked && !ct.isDerelict && !ct.isFriendly && app.tacsim.spaceFire.lock?.facet}
                      {@const f = app.tacsim.spaceFire.lock.facet}
                      <span
                        class="ct-facet"
                        data-exposed={f === "rear" || f === "top" ? "true" : "false"}
                        aria-label="locked contact exposed hull band"
                        >[{f.charAt(0).toUpperCase() + f.slice(1)}]</span
                      >
                    {/if}
                  </button>
                {/each}
              </div>
            {/if}

            {#if app.tacsim.spaceFire.mounts.length > 0}
              <div class="visor-mounts-row">
                {#each app.tacsim.spaceFire.mounts as m (m.id)}
                  {@const effect = formatMountAtLockEffect(m)}
                  {@const primaryCmd = buildMountPrimaryCommand(
                    m,
                    app.tacsim.spaceFire.lock?.id ?? app.tacsim.spaceFire.lockId,
                    torpedoSalvoCount,
                  )}
                  {@const toggleCmd = buildLaserModeToggleCommand(m)}
                  {@const magPct = computeMountMagazinePct(m)}
                  {@const cdPct = computeMountCooldownPct(m)}
                  {@const isOffensiveFire = m.family !== "point_defence" && m.mode !== "defense"}
                  {@const isZeroMag = m.rounds !== null && m.rounds <= 0}
                  {@const mountNonThreatBlocked = isOffensiveFire && lockedOrbitalNonThreat}
                  {@const mountNoLockBlocked = isOffensiveFire && !hasSpaceLock}
                  {@const mountSeatBlocked = !spaceCanFire}
                  {@const mountDockingBlocked = isOffensiveFire && dockingActive}
                  {@const mountFireBlocked =
                    spaceHullWrecked ||
                    mountSeatBlocked ||
                    mountDockingBlocked ||
                    mountNoLockBlocked ||
                    m.state === "down" ||
                    m.state === "empty" ||
                    isZeroMag ||
                    mountNonThreatBlocked ||
                    (isOffensiveFire &&
                      (m.state === "cycling" || m.state === "too_hot" || m.state === "past_reach"))}
                  <div
                    class="mount-chip"
                    class:ready={!spaceHullWrecked && !mountDockingBlocked && m.state === "ready" && !isZeroMag && m.mode !== "defense"}
                    class:best={!spaceHullWrecked && !dockingActive && bestReadyMountId !== null && m.id === bestReadyMountId}
                    class:warn={!spaceHullWrecked && !isZeroMag && (m.state === "cycling" || m.state === "too_hot" || m.state === "past_reach")}
                    class:down={spaceHullWrecked || m.state === "empty" || m.state === "down" || isZeroMag}
                  >
                    {#if !spaceHullWrecked && cdPct !== null}
                      <div class="mount-cd-bar" aria-hidden="true">
                        <div class="mount-cd-fill" style="width: {cdPct}%"></div>
                      </div>
                    {/if}
                    <button
                      type="button"
                      class="mount-fire-btn"
                      title={spaceHullWrecked
                        ? "Hull wrecked — weapons offline"
                        : mountSeatBlocked
                          ? "Requires Command or Tactical bridge station"
                          : mountDockingBlocked
                            ? "6-DOF docking approach active — abort dock first"
                            : m.state === "down"
                              ? `${m.id} is offline`
                              : isZeroMag || m.state === "empty"
                                ? `${m.id} magazine is empty`
                                : mountNoLockBlocked
                                  ? "Acquire a target lock first (+tac/lock)"
                                  : mountNonThreatBlocked
                                    ? lockedOrbitalRole === "friendly"
                                      ? "Friendly target locked — offensive fire blocked"
                                      : lockedOrbitalRole === "neutral"
                                        ? "Neutral contact locked — offensive fire blocked"
                                        : "Salvage derelict locked — offensive fire blocked"
                                    : mountFireBlocked
                                      ? `${m.id}: ${formatMountStateLabel(m)}`
                                      : m.family === "laser" && m.mode !== "defense"
                                        ? `Fires all offensive laser mounts (${primaryCmd})`
                                        : primaryCmd}
                      disabled={mountFireBlocked}
                      onclick={() => sendTacCmd(primaryCmd)}
                    >
                      {#if !spaceHullWrecked && !dockingActive && bestReadyMountId !== null && m.id === bestReadyMountId}
                        <span class="m-best" aria-label="recommended best mount">Best</span>
                      {/if}
                      <span class="m-id">{m.id}</span>
                      <span class="m-meta">{formatMountMeta(m)}</span>
                      <span class="m-state">{spaceHullWrecked ? "Offline" : formatMountStateLabel(m)}</span>
                      {#if !spaceHullWrecked && effect && !mountNonThreatBlocked && !mountDockingBlocked}
                        <span class="m-effect">{effect}</span>
                      {/if}
                    </button>
                    {#if toggleCmd}
                      <button
                        type="button"
                        class="mount-mode-btn"
                        class:active={!spaceHullWrecked && m.mode === "defense"}
                        aria-pressed={!spaceHullWrecked && m.mode === "defense"}
                        aria-label={`Switch ${m.id} laser mode`}
                        title={spaceHullWrecked ? "Hull wrecked — weapons offline" : toggleCmd}
                        disabled={spaceHullWrecked || m.state === "down"}
                        onclick={() => sendTacCmd(toggleCmd)}
                        >{m.mode === "defense" ? "To Offense" : "To Defense"}</button
                      >
                    {/if}
                    {#if magPct !== null}
                      <div class="mount-mag-bar" aria-hidden="true">
                        <div
                          class="mount-mag-fill"
                          class:low={magPct > 0 && magPct <= 30}
                          class:empty={magPct <= 0}
                          style="width: {magPct}%"
                        ></div>
                      </div>
                    {/if}
                  </div>
                {/each}
              </div>
            {/if}

            {#if app.tacsim.spaceCombatEvents.length > 0}
              <div class="space-combat-feed" aria-label="naval combat engagement feed">
                <span class="bridge-lbl">Engagement</span>
                {#if spaceCombatTally}
                  <span class="space-tally-pill" aria-label="space engagement tally"
                    >{spaceCombatTally.summary}</span
                  >
                {/if}
                <div class="space-log-filters" role="group" aria-label="filter space combat log">
                  {#each [
                    { id: "all", label: "All" },
                    { id: "weapons", label: "Weapons" },
                    { id: "pdc", label: "PDC" },
                    { id: "alerts", label: "Alerts" },
                  ] as const as lf (lf.id)}
                    {@const spaceLogEmpty =
                      lf.id !== "all" && spaceCombatLogCounts[lf.id] === 0 && spaceLogFilter !== lf.id}
                    <button
                      type="button"
                      class="qbtn"
                      class:active={spaceLogFilter === lf.id}
                      aria-pressed={spaceLogFilter === lf.id}
                      disabled={spaceLogEmpty}
                      title={spaceLogEmpty ? "No matching engagement events" : undefined}
                      onclick={() => (spaceLogFilter = lf.id)}
                      >{lf.label}{spaceCombatLogCounts[lf.id] > 0 ? ` (${spaceCombatLogCounts[lf.id]})` : ""}</button
                    >
                  {/each}
                </div>
                {#if recentSpaceCombatEvents.length > 0}
                  {#each recentSpaceCombatEvents as ev (ev.seq)}
                    {#if ev.targetId && /^[A-Za-z0-9._-]{1,48}$/.test(ev.targetId)}
                      {@const evLocked =
                        (app.tacsim.spaceFire.lock?.id ?? app.tacsim.spaceFire.lockId ?? "").toLowerCase() ===
                        ev.targetId.toLowerCase()}
                      <button
                        type="button"
                        class="space-ev-pill clickable"
                        class:locked-ev={!spaceHullWrecked && evLocked}
                        aria-pressed={!spaceHullWrecked && evLocked}
                        disabled={spaceHullWrecked || dockingActive || !spaceCanSensors || evLocked}
                        data-tone={ev.tone}
                        data-target-id={ev.targetId}
                        title={spaceHullWrecked
                          ? "Hull wrecked — sensors offline"
                          : dockingActive
                            ? "6-DOF docking approach active — abort dock first"
                            : !spaceCanSensors
                              ? "Requires Command, Tactical, or EW bridge station"
                              : evLocked
                                ? `Already locked onto ${ev.targetId}`
                                : `+tac/lock ${ev.targetId}`}
                        aria-label={`Lock ${ev.targetId} from ${ev.tag} event`}
                        onclick={() => sendTacCmd(`+tac/lock ${ev.targetId}`)}
                        ><strong>{ev.tag}</strong> {ev.summary}</button
                      >
                    {:else}
                      <span class="space-ev-pill" data-tone={ev.tone}
                        ><strong>{ev.tag}</strong> {ev.summary}</span
                      >
                    {/if}
                  {/each}
                {:else}
                  <span class="space-ev-pill" data-tone="info">No matching events</span>
                {/if}
                <button
                  type="button"
                  class="qbtn"
                  class:active={copiedSpaceLog}
                  aria-pressed={copiedSpaceLog}
                  aria-label="copy naval combat engagement log"
                  onclick={copySpaceEngagementLog}>{copiedSpaceLog ? "Copied Log" : "Copy Log"}</button
                >
              </div>
            {/if}
          </div>
        {/if}

        <div class="visor-canvas">
          <PictureView
            {app}
            headingDeg={0}
            autoShow={true}
            deckManagesKeys={true}
            waitingNote={activeVoyage
              ? `${activeVoyage.summary}${liveVoyageEtaText ? ` (${liveVoyageEtaText})` : ""} — awaiting orbital visor telemetry…`
              : ""}
            prefill={(ln) => app.focusComposer(ln)}
          />
        </div>
      </div>
    {:else}
      <div
        class="stage-wrap"
        bind:this={wrapEl}
        style="height: {app.tacsim.viewportHeightPx}px;"
      >
        <canvas bind:this={canvasEl} class="stage-canvas"></canvas>

        {#if showOrbitalCruise3D && spaceCenterReticle}
          <div
            class="orbital-center-reticle"
            data-tone={spaceCenterReticle.tone}
            aria-label="space flight center reticle"
          >
            <span class="ocr-cross" aria-hidden="true"></span>
            <span class="ocr-status">{spaceCenterReticle.label}</span>
          </div>
        {/if}

        <div class="hud-hint">
          {#if showOrbitalCruise3D}
            Drag orbit · Scroll zoom · Tab / Shift+Tab cycle target
          {:else}
            WASD move · Shift sprint · Drag orbit · Scroll zoom · E / Click interact
          {/if}
        </div>

        {#if !showOrbitalCruise3D}
          <TacsimMinimap
            stationPack={app.tacsim.stationPack}
            shipTemplate={app.tacsim.shipTemplate}
            isAboardShip={app.tacsim.isAboardShip}
            activeRoomEntry={app.tacsim.physicalLocationKey ?? app.tacsim.serverStationRoomEntry}
            activeShipCompartment={app.tacsim.physicalLocationKey ?? app.tacsim.serverShipCompartment}
            questRoomEntry={resolvedQuestStationTarget}
            questShipCompartment={resolvedQuestShipTarget}
            questIsTurnIn={Boolean(trackedQuest?.canFinishNow || trackedQuest?.readyToFinish)}
            questRecoverRig={questRecoverRigFirst}
            statusCue={minimapStatusCue}
            orbitalHolotank={app.picture?.spaceHolotankData}
            orbitalLockId={app.tacsim.spaceFire.lock?.id ?? app.tacsim.spaceFire.lockId}
            orbitalLockFacet={app.tacsim.spaceFire.lock?.facet ?? null}
            orbitalYawDeg={app.tacsim.spaceFire.yawDeg}
            orbitalLeadFlightMs={orbitalLeadFlightMs}
            orbitalRadarActive={app.tacsim.isAboardShip && app.tacsim.spaceFire.bubbleActive === true}
            orbitalDryDv={spaceBurnDry}
            orbitalDockingActive={dockingActive}
            orbitalHullWrecked={spaceHullWrecked}
            bind:radarZoomIdx={minimapRadarZoomIdx}
            onCmd={handleAction}
          />
        {/if}

        {#if showOrbitalCruise3D}
          <div class="orbital-transit-hud" role="status" aria-label="orbital transit view">
            <div class="ot-left">
              <div class="ot-badge-row">
                <span
                  class="ot-badge"
                  class:departing={voyageFlipPhase.phase === "departing"}
                  class:flip={voyageFlipPhase.phase === "flip"}
                  class:brake={voyageFlipPhase.phase === "brake"}
                  class:approaching={voyageFlipPhase.phase === "approach"}
                  data-phase={voyageFlipPhase.phase}
                >
                  {voyageFlipPhase.label}
                </span>
                <span class="ot-pct">{liveVoyageProgressPct}%</span>
                {#if spaceHullWrecked}
                  <span
                    class="ot-threat-badge critical"
                    data-hull-wrecked="true"
                    aria-label="orbital transit combat alert"
                  >
                    Hull Wrecked
                  </span>
                  <button
                    type="button"
                    class="ot-battle-btn"
                    aria-label="switch to bridge combat visor"
                    onclick={() => (app.tacsim.orbitalCruiseView = false)}
                  >
                    Bridge Visor
                  </button>
                {:else if combinedTorpedoThreat.count > 0 || app.tacsim.spaceFire.lock || app.tacsim.spaceFire.lockId}
                  {@const lockTitle =
                    app.tacsim.spaceFire.lock?.label ??
                    app.tacsim.spaceFire.lock?.id ??
                    app.tacsim.spaceFire.lockId}
                  {@const cruiseNonThreatLock =
                    combinedTorpedoThreat.count === 0 && lockedOrbitalNonThreat}
                  <span
                    class="ot-threat-badge"
                    class:critical={combinedTorpedoThreat.count > 0}
                    data-lock-role={combinedTorpedoThreat.count > 0 ? "torpedo" : (lockedOrbitalRole ?? "hostile")}
                    aria-label="orbital transit combat alert"
                  >
                    {#if combinedTorpedoThreat.count > 0}
                      Incoming Torp ({combinedTorpedoThreat.count}){#if combinedTorpedoThreat.minTtiS !== null} · T-{combinedTorpedoThreat.minTtiS}s{/if}
                    {:else if lockedOrbitalRole === "derelict"}
                      Hulk: {lockTitle}
                    {:else if lockedOrbitalRole === "friendly"}
                      Ally: {lockTitle}
                    {:else}
                      Locked: {lockTitle}
                    {/if}
                  </span>
                  <button
                    type="button"
                    class="ot-battle-btn"
                    aria-label="switch to bridge combat visor"
                    onclick={() => (app.tacsim.orbitalCruiseView = false)}
                  >
                    {cruiseNonThreatLock ? "Bridge Visor" : "Battle Stations"}
                  </button>
                {/if}
              </div>
                <span class="ot-route">
                {#if activeVoyage?.origin}<span class="ot-origin">{activeVoyage.origin}</span>{" "}→{" "}{:else}→{" "}{/if}<strong>{activeVoyage?.destination ?? primaryDestLabel}</strong>
                {#if activeVoyage && activeVoyage.legs > 0}
                  <span class="ot-leg">Leg {activeVoyage.leg}/{activeVoyage.legs}</span>
                {/if}
                {#if liveVoyageEtaText}
                  <span class="ot-eta">· {liveVoyageEtaText}</span>
                {/if}
                {#if liveVoyageFlipCountdown}
                  <span class="ot-eta" data-flip-countdown>· {liveVoyageFlipCountdown.label}</span>
                {/if}
                {#if liveTransitLightLagText}
                  <span class="ot-lag" aria-label="light-delay relay lag">· Relay {liveTransitLightLagText}</span>
                {/if}
              </span>
              {#if transitCargoPayout || liveStowage}
                <span class="ot-manifest" aria-label="orbital transit manifest">
                  {#if transitCargoPayout}
                    <span class="ot-payout">Hauling {transitCargoPayout.itemSummary} (~{Math.floor(transitCargoPayout.estGrossMinor / 100)}cr)</span>
                  {/if}
                  {#if liveStowage}
                    {#if transitCargoPayout}{" "}·{" "}{/if}<span class="ot-fuel">Fuel {Math.floor(Math.max(0, liveStowage.propellantKg ?? 0) / 1000)}t · Stores {Math.max(0, Math.floor(liveStowage.provisionsCrewDays ?? 0))}d</span>
                  {/if}
                </span>
              {/if}
              <div
                class="ot-progress-track"
                aria-label="transit flip-and-burn progress ({voyageFlipPhase.label}, {liveVoyageProgressPct}%)"
              >
                <div
                  class="ot-progress-fill"
                  class:flip={voyageFlipPhase.phase === "flip"}
                  class:brake={voyageFlipPhase.phase === "brake"}
                  class:approaching={voyageFlipPhase.phase === "approach"}
                  style="width: {liveVoyageProgressPct}%;"
                ></div>
                <span
                  class="ot-flip-marker"
                  class:passed={liveVoyageProgressPct >= 50}
                  title="50% Midpoint Flip Turnover (180° braking burn)"
                  aria-label="50% flip turnover midpoint"
                ></span>
              </div>
              <div class="transit-activity-drawer" aria-label="transit activity quick-drawer">
                <button
                  type="button"
                  class="ta-btn primary"
                  onclick={() => app.tacsim.openModal("sim")}
                >
                  {transitSimSummary?.recommendedActionLabel
                    ? `Sim · ${transitSimSummary.recommendedActionLabel}`
                    : "Onboard Sim Drills"}
                </button>
                <button
                  type="button"
                  class="ta-btn"
                  onclick={() => app.tacsim.openModal("trade")}
                >
                  Dest Market Prep
                </button>
                <button
                  type="button"
                  class="ta-btn"
                  onclick={() => app.tacsim.openModal("inventory")}
                >
                  Cargo Manifest
                </button>
                <button
                  type="button"
                  class="ta-btn"
                  onclick={() => {
                    app.tacsim.openModal("sailing");
                    onCmd("+ship/orders");
                  }}
                >
                  Ship Orders
                </button>
              </div>
            </div>
          </div>
        {:else if app.tacsim.isAboardShip && isUnderWay}
          <div class="cabin-transit-dock">
            <button
              type="button"
              class="orbital-reenter-btn"
              onclick={() => app.tacsim.setOrbitalCruiseView(true)}
            >
              Orbital Cruise View
            </button>
            {#if activeVoyage}
              <span class="cabin-transit-pill" role="status" aria-label="cabin transit status">
                {voyageFlipPhase.label} {liveVoyageProgressPct}% · {#if activeVoyage.origin}{activeVoyage.origin}{" "}→{" "}{:else}→{" "}{/if}{activeVoyage.destination}{#if liveVoyageEtaText}{" "}· {liveVoyageEtaText}{/if}{#if liveTransitLightLagText}{" "}· Relay {liveTransitLightLagText}{/if}{#if transitCargoPayout}{" "}· Cargo ~{Math.floor(transitCargoPayout.estGrossMinor / 100)}cr{/if}
              </span>
            {/if}
            <div class="transit-activity-drawer inline" aria-label="transit activity quick-drawer">
              <button
                type="button"
                class="ta-btn primary"
                onclick={() => app.tacsim.openModal("sim")}
              >
                {transitSimSummary?.recommendedDrillTitle
                  ? `Sim: ${transitSimSummary.recommendedDrillTitle}`
                  : "Onboard Sim"}
              </button>
              <button
                type="button"
                class="ta-btn"
                onclick={() => app.tacsim.openModal("trade")}
              >
                Market Prep
              </button>
              <button
                type="button"
                class="ta-btn"
                onclick={() => app.tacsim.openModal("inventory")}
              >
                Cargo Manifest
              </button>
            </div>
          </div>
        {:else if recentArrivalPort}
          <div class="arrival-handoff-strip floating" role="status" aria-label="voyage arrival handoff">
            <div class="ah-copy">
              <span class="ah-badge">Arrived</span>
              <strong>Docked at {recentArrivalPort}</strong>
              <span class="ah-sub">
                {#if arrivalCargoPayout}
                  Sell {arrivalCargoPayout.itemSummary} (~{Math.floor(arrivalCargoPayout.estGrossMinor / 100)}cr) ashore{#if trackedQuest?.nextStep} · {trackedQuest.nextStep}{/if}
                {:else}
                  {trackedQuest?.nextStep || "Step ashore to trade or turn in."}
                {/if}
              </span>
            </div>
            <div class="ah-btns">
              <button
                type="button"
                class="qbtn"
                data-tone="ready"
                onclick={() => {
                  app.tacsim.dismissRecentArrival();
                  onCmd("+ship/leave");
                }}
              >
                Step Ashore (+ship/leave)
              </button>
              <button
                type="button"
                class="qbtn"
                onclick={() => {
                  app.tacsim.dismissRecentArrival();
                  app.tacsim.openModal("inventory");
                }}
              >
                Cargo &amp; Bids
              </button>
              <button
                type="button"
                class="qbtn"
                onclick={() => app.tacsim.dismissRecentArrival()}
              >
                Dismiss
              </button>
            </div>
          </div>
        {/if}

        {#if arrivalWelcomeOffer}
          <div class="arrival-welcome-card" role="region" aria-label="Ceres arrival welcome">
            <div class="aw-copy">
              <strong>Welcome to Ceres Freeport</strong>
              <span>
                Start the optional 7-step Guided Tour with {arrivalWelcomeOffer.npcName} to charter a ship and run your first trade corridor, or explore freely.
              </span>
            </div>
            <div class="aw-btns">
              <button
                type="button"
                class="qbtn"
                data-tone="ready"
                onclick={() => {
                  const offer = arrivalWelcomeOffer;
                  arrivalWelcomeDismissed = true;
                  if (offer?.npcId) {
                    app.quests.openNpcDialog(offer.npcId);
                  } else if (offer?.questKey) {
                    app.quests.openQuestDialog(offer.questKey);
                  }
                }}
              >
                Start Guided Tour
              </button>
              <button
                type="button"
                class="qbtn"
                onclick={() => (arrivalWelcomeDismissed = true)}
              >
                Explore Freely
              </button>
            </div>
          </div>
        {/if}

        {#if trackedQuest}
          {@const pillRecover = dockHoldReadiness?.tag === "[RECOVER RIG FIRST]"}
          <button
            type="button"
            class="quest-hud-pill"
            data-ready={(trackedQuest.readyToFinish || trackedQuest.canFinishNow) && !pillRecover ? "true" : "false"}
            data-recover={pillRecover ? "true" : "false"}
            onclick={() => app.quests?.openQuestDialog(trackedQuest.key)}
            title="Open quest dialog"
          >
            <span class="qhud-crest">{pillRecover ? "!" : trackedQuest.readyToFinish || trackedQuest.canFinishNow ? "?" : "▸"}</span>
            <span class="qhud-body">
              <strong>{trackedQuest.title}{#if trackedStepNo > 0} [Step {trackedStepNo}/7]{/if}</strong>
              {#if shipTargetDeckLabel}
                <span>Deck: Go to {shipTargetDeckLabel}{#if pillRecover && shipTargetDeckLabel === "Vehicle Bay"}{" "}(Recover Rig){/if}{#if trackedQuest.nextStep}{" "}· {trackedQuest.nextStep}{/if}</span>
              {:else}
                <span>{trackedQuest.nextStep}</span>
              {/if}
              {#if dockHoldReadiness}
                <span
                  class="qhud-hold"
                  class:ready={dockHoldReadiness.ready}
                  class:recover={pillRecover}
                >
                  {dockHoldReadiness.tag} {dockHoldReadiness.text}
                </span>
              {/if}
            </span>
          </button>
          {#if secondaryReadyHere.length > 0}
            <button
              type="button"
              class="quest-hud-secondary"
              aria-label="secondary ready turn-in"
              onclick={() =>
                secondaryReadyHere.length === 1
                  ? app.quests?.openQuestDialog(secondaryReadyHere[0]!.key)
                  : app.quests?.openLog("active")}
              title={secondaryReadyHere.length === 1
                ? `Ready to turn in: ${secondaryReadyHere[0]!.title}`
                : `${secondaryReadyHere.length} quests ready to turn in here`}
            >
              <span class="qhud-crest">?</span>
              <span class="qhud-sec-text">
                {#if secondaryReadyHere.length === 1}
                  Turn in: {secondaryReadyHere[0]!.title}
                {:else}
                  {secondaryReadyHere.length} ready to turn in here
                {/if}
              </span>
            </button>
          {/if}
        {:else if roomOfferMarker}
          <button
            type="button"
            class="quest-hud-pill"
            data-ready={roomOfferMarker.marker === "turn_in" ? "true" : "false"}
            onclick={() => app.quests?.openNpcDialog(roomOfferMarker.npcId)}
            title="Speak with {roomOfferMarker.npcName}"
          >
            <span class="qhud-crest">{roomOfferMarker.symbol}</span>
            <span class="qhud-body">
              <strong>{roomOfferMarker.npcName}{roomOfferStepNo !== null ? ` [Step ${roomOfferStepNo}/${GUIDED_TOUR_KEYS.length}]` : ""}</strong>
              <span>{roomOfferMarker.questTitle}{roomOfferExtraCount > 0 ? ` (+${roomOfferExtraCount} more)` : ""}</span>
            </span>
          </button>
        {:else if nextGuidedOffer}
          <button
            type="button"
            class="quest-hud-pill"
            data-ready="false"
            onclick={() => app.quests?.openLog("completed")}
            title="Next Guided Tour Step ({nextGuidedOffer.step}/7)"
          >
            <span class="qhud-crest">!</span>
            <span class="qhud-body">
              <strong>Next Guided ({nextGuidedOffer.step}/7): {nextGuidedOffer.shortLabel}</strong>
              <span>
                {#if shipTargetDeckLabel}Deck: Go to {shipTargetDeckLabel} · {/if}Speak with {nextGuidedOffer.giverLabel} ({nextGuidedOffer.giverRoomName}){#if questDest} · Sail: +ship/plan {questDest.portId}{/if}
              </span>
            </span>
          </button>
        {:else if guidedTour?.allDone}
          <button
            type="button"
            class="quest-hud-pill"
            data-ready="true"
            onclick={() => app.quests?.openLog("completed")}
            title="Guided Corridor Tour Complete ({guidedTour.completed}/{guidedTour.total})"
          >
            <span class="qhud-crest">★</span>
            <span class="qhud-body">
              <strong>Corridor Captain ({guidedTour.completed}/{guidedTour.total})</strong>
              <span>Guided Tour Complete · Open Completed Log</span>
            </span>
          </button>
        {/if}

        {#if app.tacsim.focusedPrompt}
          {@const fpTitle = app.tacsim.focusedPrompt.title}
          {@const fpKind =
            fpTitle.startsWith("[!]") && fpTitle.includes("Recover Rig First")
              ? "recover"
              : fpTitle.startsWith("[?]") && fpTitle.includes("Turn In")
                ? "turn_in"
                : fpTitle.startsWith("[!]")
                  ? "available"
                  : fpTitle.startsWith("[?]")
                    ? "in_progress"
                    : "default"}
          <button
            type="button"
            class="interact-banner"
            data-quest-prompt={fpKind}
            onclick={() => {
              // Trigger focused interactable on click too
              const ev = new KeyboardEvent("keydown", { code: "KeyE", key: "e", bubbles: true });
              window.dispatchEvent(ev);
            }}
          >
            <span class="ititle">{app.tacsim.focusedPrompt.title}</span>
            <span class="isub">{app.tacsim.focusedPrompt.subtitle}</span>
          </button>
        {/if}

        {#if stage && !stage.supported}
          <div class="webgl-fallback">
            WebGL is unavailable in this browser context — using text & diegetic port modals.
          </div>
        {/if}
      </div>
      <div
        class="resize-grip"
        role="separator"
        aria-orientation="horizontal"
        onpointerdown={onResizeDown}
        onpointermove={onResizeMove}
        onpointerup={onResizeUp}
      ></div>
    {/if}
  {/if}

  <ContextActionBar
    context={sceneActionBarContext}
    slots={sceneActionBarSlots}
    focusSummary={sceneActionBarFocus.text}
    focusTone={sceneActionBarFocus.tone}
    ariaLabel="unified context action bar"
  />

  <!-- The trade desk, the sailing plan and the other windows over the scene. -->
  <LazyPanel
    name="this window"
    load={() => import("./TacsimPortModals.svelte")}
    props={{ app, onCmd, onSilentCmd: (cmd: string) => app.submitUiQuery(cmd) }}
    open={app.tacsim.activeModal !== null}
    onClose={() => app.tacsim.closeModal()}
  />
{/if}

<style>
  .port-bar {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 0.4rem;
    padding: 0.32rem 0.75rem;
    border-bottom: 1px solid rgba(56, 189, 248, 0.32);
    background: linear-gradient(180deg, rgba(13, 27, 44, 0.96), rgba(7, 16, 27, 0.98));
    box-shadow: inset 0 1px 0 rgba(125, 211, 252, 0.14);
    flex: none;
  }

  .btn3d {
    background: linear-gradient(180deg, rgba(20, 38, 58, 0.95), rgba(11, 22, 35, 0.98));
    border: 1px solid rgba(74, 134, 184, 0.52);
    border-radius: 2px;
    clip-path: polygon(5px 0, 100% 0, 100% calc(100% - 5px), calc(100% - 5px) 100%, 0 100%, 0 5px);
    color: #bddcf2;
    font: inherit;
    font-family: var(--font-mono);
    font-size: 0.74rem;
    font-weight: 700;
    padding: 0.2rem 0.62rem;
    cursor: pointer;
    box-shadow: inset 0 1px 0 rgba(186, 230, 253, 0.14);
    transition: filter 110ms ease, border-color 110ms ease;
  }

  .btn3d:hover {
    filter: brightness(1.14);
    border-color: rgba(96, 198, 252, 0.8);
  }

  .btn3d.on {
    background: linear-gradient(180deg, #1b5c86, #103b59);
    border-color: #4cc2ff;
    color: #eef9ff;
    box-shadow: inset 0 1px 0 rgba(186, 230, 253, 0.3);
  }

  .hull-pill {
    font-family: var(--font-mono);
    font-size: 0.74rem;
    color: #88d4ff;
    padding: 0.1rem 0.5rem;
    border-radius: 999px;
    border: 1px solid rgb(80 170 230 / 35%);
    background: rgb(16 42 68 / 45%);
  }

  .quest-dest-chip {
    display: inline-flex;
    align-items: center;
    gap: 0.3rem;
    font-family: var(--font-mono);
    font-size: 0.73rem;
    font-weight: 600;
    color: #fef3c7;
    padding: 0.12rem 0.55rem;
    border-radius: 999px;
    border: 1px solid #fbbf24;
    background: rgba(251, 191, 36, 0.18);
    cursor: pointer;
    box-shadow: 0 0 8px rgba(251, 191, 36, 0.25);
  }

  .quest-dest-chip:hover {
    filter: brightness(1.14);
  }

  .qdest-tag {
    color: #fbbf24;
    font-weight: 800;
  }

  .quest-dest-chip.arrived {
    border-color: #34d399;
    background: rgba(16, 185, 129, 0.2);
    color: #d1fae5;
    box-shadow: 0 0 8px rgba(52, 211, 153, 0.28);
  }

  .quest-dest-chip.arrived .qdest-tag {
    color: #6ee7b7;
  }

  .quest-dest-chip.warn {
    border-color: #f97316;
    background: rgba(249, 115, 22, 0.2);
    color: #ffedd5;
    box-shadow: 0 0 8px rgba(249, 115, 22, 0.28);
  }

  .quest-dest-chip.warn .qdest-tag {
    color: #fdba74;
  }

  .quest-dest-chip.recover {
    border-color: #f87171;
    background: rgba(220, 38, 38, 0.24);
    color: #fee2e2;
    box-shadow: 0 0 10px rgba(248, 113, 113, 0.34);
  }

  .quest-dest-chip.recover .qdest-tag {
    color: #fca5a5;
  }

  .qbtn {
    background: var(--bg);
    border: 1px solid var(--border);
    border-radius: 6px;
    color: var(--fg);
    font: inherit;
    font-size: 0.76rem;
    padding: 0.16rem 0.58rem;
    cursor: pointer;
  }

  .qbtn:hover {
    border-color: var(--accent);
  }

  .qbtn[data-tone="ready"] {
    background: rgba(6, 78, 59, 0.45);
    border-color: #34d399;
    color: #a7f3d0;
    font-weight: 600;
  }

  .qbtn[data-tone="warn"] {
    background: rgba(120, 53, 15, 0.42);
    border-color: #f59e0b;
    color: #fde68a;
    font-weight: 600;
  }

  .stage-wrap {
    position: relative;
    width: 100%;
    background: #06090f;
    overflow: hidden;
    flex: none;
  }

  .stage-canvas {
    width: 100%;
    height: 100%;
    display: block;
    touch-action: none;
  }

  .hud-hint {
    position: absolute;
    top: 0.45rem;
    right: 0.6rem;
    padding: 0.15rem 0.5rem;
    border-radius: 5px;
    background: rgb(6 12 22 / 72%);
    color: #9bb8d4;
    font-family: var(--font-mono);
    font-size: 0.7rem;
    pointer-events: none;
  }

  .interact-banner {
    position: absolute;
    left: 50%;
    bottom: 0.75rem;
    transform: translateX(-50%);
    display: flex;
    flex-direction: column;
    align-items: center;
    gap: 0.1rem;
    padding: 0.38rem 1.05rem;
    border-radius: 8px;
    background: rgb(8 20 34 / 88%);
    border: 1px solid #44d492;
    cursor: pointer;
    box-shadow: 0 4px 16px rgb(0 0 0 / 45%);
  }

  .interact-banner[data-quest-prompt="available"] {
    background: rgb(32 23 5 / 92%);
    border-color: #eab308;
    box-shadow: 0 4px 18px rgb(234 179 8 / 32%);
  }

  .interact-banner[data-quest-prompt="available"] .ititle {
    color: #fde047;
  }

  .interact-banner[data-quest-prompt="turn_in"] {
    background: rgb(7 32 20 / 92%);
    border-color: #34d399;
    box-shadow: 0 4px 18px rgb(52 211 153 / 36%);
  }

  .interact-banner[data-quest-prompt="turn_in"] .ititle {
    color: #6ee7b7;
  }

  .interact-banner[data-quest-prompt="recover"] {
    background: rgb(48 14 16 / 94%);
    border-color: #f87171;
    box-shadow: 0 4px 18px rgb(248 113 113 / 36%);
  }

  .interact-banner[data-quest-prompt="recover"] .ititle {
    color: #fca5a5;
  }

  .interact-banner[data-quest-prompt="in_progress"] {
    background: rgb(14 23 36 / 90%);
    border-color: #64748b;
  }

  .interact-banner[data-quest-prompt="in_progress"] .ititle {
    color: #e2e8f0;
  }

  .ititle {
    color: #66ffaa;
    font-weight: 700;
    font-size: 0.86rem;
  }

  .isub {
    color: #b8d8ee;
    font-size: 0.74rem;
  }

  .webgl-fallback {
    position: absolute;
    inset: 0;
    display: flex;
    align-items: center;
    justify-content: center;
    color: var(--fg-muted);
    font-size: 0.85rem;
    padding: 1rem;
    text-align: center;
  }

  .resize-grip {
    height: 5px;
    background: var(--border);
    cursor: ns-resize;
    flex: none;
  }

  .resize-grip:hover {
    background: var(--accent);
  }

  .helm-visor {
    display: flex;
    flex-direction: column;
    border-bottom: 1px solid var(--border);
    background: #060a12;
    flex: none;
  }

  .visor-bar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    flex-wrap: wrap;
    gap: 0.4rem;
    padding: 0.35rem 0.75rem;
    background: #0c1828;
    border-bottom: 1px solid #1e3d5c;
  }

  .visor-title {
    font-family: var(--font-mono);
    font-size: 0.76rem;
    font-weight: 700;
    color: #77d4ff;
    text-transform: uppercase;
  }

  .route-preflight-pill {
    font-family: var(--font-mono);
    font-size: 0.71rem;
    font-weight: 700;
    padding: 0.1rem 0.5rem;
    border-radius: 999px;
    border: 1px solid #38bdf8;
    background: rgb(12 34 54 / 45%);
    color: #bae6fd;
  }

  .route-preflight-pill.warn {
    border-color: #f59e0b;
    background: rgb(120 53 15 / 55%);
    color: #fde68a;
  }

  .visor-btns {
    display: flex;
    flex-wrap: wrap;
    gap: 0.3rem;
  }

  .qbtn.danger {
    background: #521a24;
    border-color: #c44a62;
    color: #ffeef2;
    font-weight: 600;
  }

  .quest-dock-banner {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 0.4rem;
    padding: 0.28rem 0.75rem;
    background: #231a06;
    border-bottom: 1px solid #8a6a1a;
    color: #f8e9b5;
    font-family: var(--font-mono);
    font-size: 0.74rem;
  }

  .quest-dock-banner.recover {
    background: #2a0d11;
    border-bottom-color: #f87171;
    color: #fee2e2;
  }

  .quest-dock-banner.recover .qdest-tag {
    color: #fca5a5;
  }

  .quest-dock-banner.ready {
    background: #08241a;
    border-bottom-color: #34d399;
    color: #d1fae5;
  }

  .quest-dock-banner.ready .qdest-tag {
    color: #6ee7b7;
  }

  .quest-dock-banner .qd-sep,
  .quest-dock-banner .qd-step {
    color: #d6c38d;
  }

  .quest-dock-banner .qd-hold {
    padding: 0.04rem 0.4rem;
    border-radius: 4px;
    border: 1px solid #eab308;
    background: rgb(234 179 8 / 16%);
    color: #fde047;
    font-weight: 700;
  }

  .quest-dock-banner .qd-hold.ready {
    border-color: #34d399;
    background: rgb(16 185 129 / 20%);
    color: #6ee7b7;
  }

  .quest-dock-banner .qd-hold.recover {
    border-color: #f87171;
    background: rgb(220 38 38 / 24%);
    color: #fecaca;
  }

  .visor-tac-strip {
    display: flex;
    flex-direction: column;
    gap: 0.35rem;
    padding: 0.35rem 0.75rem;
    background: #08121f;
    border-bottom: 1px solid #18324c;
  }

  .visor-lock-row {
    display: flex;
    align-items: center;
    justify-content: space-between;
    flex-wrap: wrap;
    gap: 0.4rem;
  }

  .lock-pill {
    font-family: var(--font-mono);
    font-size: 0.73rem;
    padding: 0.14rem 0.55rem;
    border-radius: 6px;
    border: 1px solid #2b4a68;
    background: #0e1d30;
    color: #9ec0dd;
  }

  .lock-pill.active {
    border-color: #e69b38;
    background: #2b1d0c;
    color: #ffd588;
    font-weight: 600;
  }

  .readiness-pill {
    font-family: var(--font-mono);
    font-size: 0.7rem;
    padding: 0.12rem 0.48rem;
    border-radius: 6px;
    border: 1px solid #245a46;
    background: #0a2018;
    color: #86efac;
    font-weight: 600;
  }

  .spinal-pill {
    font-family: var(--font-mono);
    font-size: 0.7rem;
    padding: 0.12rem 0.48rem;
    border-radius: 6px;
    border: 1px solid #2b4a68;
    background: #0e1d30;
    color: #9ec0dd;
    font-weight: 600;
  }

  .spinal-pill.aligned {
    border-color: #10b981;
    background: #0a261c;
    color: #86efac;
  }

  .spinal-pill.near {
    border-color: #f59e0b;
    background: #271b08;
    color: #fde68a;
  }

  .space-keys-strip {
    display: flex;
    flex-wrap: wrap;
    gap: 0.35rem 0.75rem;
    padding: 0.32rem 0.55rem;
    border-radius: 6px;
    border: 1px solid #1e3d5a;
    background: #0b1828;
    font-family: var(--font-mono);
    font-size: 0.69rem;
    color: #b8d8f0;
  }

  .sk-group strong {
    color: #7dd3fc;
    font-weight: 600;
  }

  .space-keys-strip kbd {
    display: inline-block;
    padding: 0.02rem 0.28rem;
    border-radius: 3px;
    border: 1px solid #2c5274;
    background: #10243a;
    color: #e6f4ff;
    font-family: var(--font-mono);
    font-size: 0.66rem;
  }

  .visor-mounts-row {
    display: flex;
    flex-wrap: wrap;
    gap: 0.35rem;
  }

  .mount-chip {
    position: relative;
    overflow: hidden;
    display: inline-flex;
    align-items: center;
    gap: 0.38rem;
    padding: 0.16rem 0.52rem 0.24rem;
    border-radius: 6px;
    border: 1px solid #24405c;
    background: #0c1a2a;
    font-family: var(--font-mono);
    font-size: 0.71rem;
    color: #d8ecfc;
  }

  .mount-mag-bar {
    position: absolute;
    left: 0;
    right: 0;
    bottom: 0;
    height: 3px;
    background: rgba(15, 23, 42, 0.85);
  }

  .mount-mag-fill {
    height: 100%;
    background: #38bdf8;
  }

  .mount-mag-fill.low {
    background: #f59e0b;
  }

  .mount-mag-fill.empty {
    background: #ef4444;
  }

  .mount-cd-bar {
    position: absolute;
    left: 0;
    right: 0;
    top: 0;
    height: 2px;
    background: rgba(15, 23, 42, 0.85);
  }

  .mount-cd-fill {
    height: 100%;
    background: #fbbf24;
  }

  .mount-chip.ready {
    border-color: #2f8f66;
    background: #0b241c;
  }

  .mount-chip.best {
    border-color: #eab308;
    box-shadow: 0 0 0 1px rgba(234, 179, 8, 0.35);
  }

  .m-best {
    font-size: 0.65rem;
    font-weight: 700;
    color: #fde047;
    background: rgba(161, 98, 7, 0.35);
    border: 1px solid rgba(250, 204, 21, 0.55);
    border-radius: 3px;
    padding: 0 0.25rem;
  }

  .mount-chip.warn {
    border-color: #9e7428;
    background: #241b0c;
  }

  .mount-chip.down {
    border-color: #8c353e;
    background: #261015;
  }

  .m-id {
    font-weight: 700;
    color: #eff8ff;
    text-transform: uppercase;
  }

  .m-meta {
    color: #9ac4e2;
  }

  .m-state {
    color: #77f2b4;
    font-weight: 600;
  }

  .mount-chip.warn .m-state {
    color: #ffcf6e;
  }

  .torpedo-alert-bar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    flex-wrap: wrap;
    gap: 0.4rem;
    padding: 0.22rem 0.55rem;
    border-radius: 6px;
    border: 1px solid #f87171;
    background: rgba(153, 27, 27, 0.38);
    color: #fecaca;
    font-family: var(--font-mono);
    font-size: 0.74rem;
    font-weight: 700;
  }

  .torpedo-alert-bar.imminent {
    border-color: #ef4444;
    background: rgba(185, 28, 28, 0.56);
    color: #ffffff;
  }

  .outbound-salvo-bar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    padding: 0.18rem 0.55rem;
    border-radius: 6px;
    border: 1px solid rgba(56, 189, 248, 0.55);
    background: rgba(12, 74, 110, 0.34);
    color: #bae6fd;
    font-family: var(--font-mono);
    font-size: 0.72rem;
    font-weight: 600;
  }

  .salvage-opportunity-bar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 0.4rem;
    padding: 0.22rem 0.55rem;
    border-radius: 6px;
    border: 1px solid rgba(52, 211, 153, 0.6);
    background: rgba(6, 78, 59, 0.34);
    color: #a7f3d0;
    font-family: var(--font-mono);
    font-size: 0.72rem;
    font-weight: 600;
  }

  .solution-pill {
    font-family: var(--font-mono);
    font-size: 0.72rem;
    font-weight: 600;
    padding: 0.12rem 0.45rem;
    border-radius: 4px;
    border: 1px solid rgba(110, 231, 183, 0.5);
    background: rgba(6, 78, 59, 0.28);
    color: #a7f3d0;
  }

  .solution-pill[data-kind="past_reach"],
  .solution-pill[data-kind="thermal_hold"],
  .solution-pill[data-kind="defense_only"] {
    border-color: rgba(251, 191, 36, 0.6);
    background: rgba(146, 64, 14, 0.3);
    color: #fde68a;
  }

  .intercept-pill {
    font-family: var(--font-mono);
    font-size: 0.72rem;
    font-weight: 600;
    padding: 0.12rem 0.45rem;
    border-radius: 4px;
    border: 1px solid rgba(52, 211, 153, 0.55);
    background: rgba(6, 78, 59, 0.3);
    color: #a7f3d0;
  }

  .intercept-pill[data-kind="overshoot"],
  .intercept-pill[data-kind="opening"] {
    border-color: rgba(251, 146, 60, 0.65);
    background: rgba(154, 52, 18, 0.32);
    color: #fed7aa;
  }

  .solution-pill[data-kind="cycling"] {
    border-color: rgba(56, 189, 248, 0.55);
    background: rgba(12, 74, 110, 0.3);
    color: #bae6fd;
  }

  .solution-pill[data-kind="ordnance_dry"],
  .solution-pill[data-kind="mounts_offline"] {
    border-color: rgba(248, 113, 113, 0.65);
    background: rgba(127, 29, 29, 0.36);
    color: #fecaca;
  }

  .picket-alert-bar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    flex-wrap: wrap;
    gap: 0.4rem;
    padding: 0.22rem 0.55rem;
    border-radius: 6px;
    border: 1px solid #f59e0b;
    background: rgba(120, 53, 15, 0.42);
    color: #fde68a;
    font-family: var(--font-mono);
    font-size: 0.73rem;
    font-weight: 700;
  }

  .space-vitals-bar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.45rem 0.75rem;
    padding: 0.2rem 0.5rem;
    border-radius: 5px;
    border: 1px solid #1e3b57;
    background: rgba(8, 19, 32, 0.85);
    font-family: var(--font-mono);
    font-size: 0.71rem;
  }

  .sv-gauge {
    display: inline-flex;
    align-items: center;
    gap: 0.35rem;
    color: #cde6fa;
  }

  .sv-gauge[data-tone="warn"] .sv-lbl,
  .sv-gauge[data-tone="warm"] .sv-lbl {
    color: #fcd34d;
  }

  .sv-gauge[data-tone="critical"] .sv-lbl {
    color: #fca5a5;
    font-weight: 700;
  }

  .sv-track {
    width: 4.5rem;
    height: 5px;
    border-radius: 999px;
    background: rgba(148, 163, 184, 0.2);
    overflow: hidden;
  }

  .sv-fill {
    height: 100%;
    border-radius: 999px;
  }

  .sv-fill.hull {
    background: #34d399;
  }

  .sv-gauge[data-tone="warn"] .sv-fill.hull {
    background: #f59e0b;
  }

  .sv-gauge[data-tone="critical"] .sv-fill.hull {
    background: #ef4444;
  }

  .sv-fill.heat {
    background: #38bdf8;
  }

  .sv-gauge[data-tone="warm"] .sv-fill.heat {
    background: #f59e0b;
  }

  .sv-gauge[data-tone="critical"] .sv-fill.heat {
    background: #ef4444;
  }

  .sv-pill {
    padding: 0.06rem 0.4rem;
    border-radius: 4px;
    border: 1px solid #264260;
    background: #0d1d2f;
    color: #bae6fd;
  }

  .sv-pill.warn,
  .sv-emcon-btn.warn {
    border-color: #d97706;
    color: #fde68a;
  }

  .sv-align-pill[data-align="prograde"] {
    border-color: #10b981;
    color: #86efac;
  }

  .sv-align-pill[data-align="retrograde"] {
    border-color: #f59e0b;
    color: #fde68a;
  }

  .sv-align-pill[data-align="off_axis"] {
    border-color: #38bdf8;
    color: #bae6fd;
  }

  .space-alerts-bar {
    display: flex;
    flex-wrap: wrap;
    gap: 0.32rem;
    align-items: center;
  }

  .space-impact-hitmarker {
    display: inline-flex;
    align-items: center;
    padding: 0.14rem 0.55rem;
    border-radius: 5px;
    font-family: var(--font-mono);
    font-size: 0.72rem;
    font-weight: 700;
    letter-spacing: 0.04em;
    text-transform: uppercase;
    border: 1px solid #f97316;
    background: rgba(124, 45, 18, 0.88);
    color: #ffedd5;
  }

  .space-impact-hitmarker[data-hitmarker="kill"] {
    border-color: #34d399;
    background: rgba(6, 78, 59, 0.9);
    color: #d1fae5;
  }

  .space-alert-pill {
    display: inline-flex;
    align-items: center;
    gap: 0.35rem;
    padding: 0.12rem 0.48rem;
    border-radius: 5px;
    font-family: var(--font-mono);
    font-size: 0.69rem;
    border: 1px solid #d97706;
    background: #271a08;
    color: #fde68a;
  }

  .space-alert-pill[data-severity="danger"] {
    border-color: #ef4444;
    background: #2f0d10;
    color: #fecaca;
  }

  .band-diagram {
    display: inline-flex;
    align-items: center;
    gap: 0.22rem;
    font-family: var(--font-mono);
    font-size: 0.68rem;
  }

  .band-chip {
    padding: 0.08rem 0.34rem;
    border-radius: 4px;
    border: 1px solid #24405c;
    background: #0a1624;
    color: #7899b5;
  }

  .band-chip.active {
    border-color: #f59e0b;
    background: #2b1d0c;
    color: #fde68a;
    font-weight: 700;
  }

  .band-chip.exposed {
    border-color: #34d399;
    background: #0d2b20;
    color: #6ee7b7;
  }

  .band-callout {
    margin-left: 0.16rem;
    padding: 0.08rem 0.38rem;
    border-radius: 4px;
    border: 1px solid #2b4c6f;
    background: #0c1c2e;
    color: #bae6fd;
    font-weight: 600;
  }

  .band-callout.exposed {
    border-color: #34d399;
    background: #0d2b20;
    color: #6ee7b7;
  }

  .salvo-group {
    display: inline-flex;
    align-items: center;
    gap: 0.16rem;
  }

  .torp-mag-badge,
  .rail-mag-badge,
  .pdc-mag-badge {
    font-family: var(--font-mono);
    font-size: 0.68rem;
    font-weight: 700;
    padding: 0.1rem 0.34rem;
    border-radius: 4px;
    background: rgba(14, 116, 144, 0.25);
    border: 1px solid rgba(56, 189, 248, 0.45);
    color: #bae6fd;
  }

  .torp-mag-badge.low,
  .rail-mag-badge.low,
  .pdc-mag-badge.low {
    background: rgba(146, 64, 14, 0.35);
    border-color: rgba(251, 191, 36, 0.55);
    color: #fde68a;
  }

  .torp-mag-badge.dry,
  .rail-mag-badge.dry,
  .pdc-mag-badge.dry {
    background: rgba(127, 29, 29, 0.45);
    border-color: rgba(248, 113, 113, 0.65);
    color: #fecaca;
  }

  .laser-split-badge {
    font-family: var(--font-mono);
    font-size: 0.68rem;
    font-weight: 700;
    padding: 0.1rem 0.34rem;
    border-radius: 4px;
    background: rgba(30, 58, 138, 0.32);
    border: 1px solid rgba(96, 165, 250, 0.45);
    color: #bfdbfe;
  }

  .mining-telemetry-pill {
    font-family: var(--font-mono);
    font-size: 0.68rem;
    font-weight: 700;
    padding: 0.1rem 0.4rem;
    border-radius: 4px;
    background: rgba(6, 78, 59, 0.38);
    border: 1px solid rgba(52, 211, 153, 0.52);
    color: #6ee7b7;
  }

  .beam-state-badge {
    font-family: var(--font-mono);
    font-size: 0.68rem;
    font-weight: 700;
    padding: 0.1rem 0.34rem;
    border-radius: 4px;
    background: rgba(6, 95, 70, 0.32);
    border: 1px solid rgba(52, 211, 153, 0.48);
    color: #a7f3d0;
  }

  .beam-state-badge[data-tone="cycling"],
  .beam-state-badge[data-tone="warn"] {
    background: rgba(146, 64, 14, 0.35);
    border-color: rgba(251, 191, 36, 0.55);
    color: #fde68a;
  }

  .beam-state-badge[data-tone="danger"] {
    background: rgba(127, 29, 29, 0.45);
    border-color: rgba(248, 113, 113, 0.65);
    color: #fecaca;
  }

  .qbtn.active {
    border-color: #38bdf8;
    background: rgba(14, 116, 144, 0.45);
    color: #e0f2fe;
  }

  .visor-bridge-row,
  .visor-contacts-row {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.35rem 0.65rem;
    font-family: var(--font-mono);
    font-size: 0.71rem;
  }

  .bridge-group {
    display: inline-flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.22rem;
  }

  .bridge-lbl {
    color: #7ea3c4;
    font-weight: 600;
    text-transform: uppercase;
    font-size: 0.65rem;
  }

  .bridge-select,
  .hail-input {
    background: #0c1a2a;
    border: 1px solid #264463;
    border-radius: 5px;
    color: #e2f1ff;
    font-family: var(--font-mono);
    font-size: 0.71rem;
    padding: 0.14rem 0.36rem;
  }

  .hail-input {
    width: 9.5rem;
  }

  .contact-pill {
    display: inline-flex;
    align-items: center;
    gap: 0.32rem;
    padding: 0.12rem 0.48rem;
    border-radius: 999px;
    border: 1px solid #294969;
    background: #0d1d2f;
    color: #cde6fa;
    cursor: pointer;
    font-family: var(--font-mono);
    font-size: 0.7rem;
  }

  .contact-pill.hostile {
    border-color: #dc2626;
    color: #fecaca;
  }

  .contact-pill.friendly {
    border-color: #3b82f6;
    color: #bfdbfe;
  }

  .contact-pill.derelict {
    border-color: #10b981;
    color: #a7f3d0;
  }

  .contact-pill.locked {
    background: #2b1d0c;
    border-color: #f59e0b;
    color: #fde68a;
    font-weight: 700;
  }

  .contact-pill.locked.friendly {
    background: #0c2438;
    border-color: #38bdf8;
    color: #bae6fd;
  }

  .contact-pill.locked.derelict {
    background: #0a2a20;
    border-color: #34d399;
    color: #a7f3d0;
  }

  .ct-range {
    color: #88acc9;
    font-size: 0.66rem;
  }

  .ct-brg {
    color: #93c5fd;
    font-size: 0.65rem;
    font-variant-numeric: tabular-nums;
  }

  .ct-closing {
    color: #7dd3fc;
    font-size: 0.64rem;
  }

  .ct-closing.closing {
    color: #fbbf24;
    font-weight: 700;
  }

  .ct-burn {
    color: #fb923c;
    font-size: 0.64rem;
    font-weight: 700;
  }

  .ct-pdc {
    color: #fecaca;
    background: rgba(153, 27, 27, 0.72);
    border: 1px solid #f87171;
    border-radius: 3px;
    padding: 0 0.24rem;
    font-size: 0.62rem;
    font-weight: 700;
  }

  .ct-eta {
    color: #fde047;
    font-size: 0.64rem;
    font-weight: 700;
  }

  .ct-alt {
    color: #7dd3fc;
    font-size: 0.64rem;
    font-weight: 700;
  }

  .ct-alt[data-dir="below"] {
    color: #c4b5fd;
  }

  .ct-facet {
    color: #93c5fd;
    font-size: 0.64rem;
    font-weight: 700;
  }

  .ct-facet[data-exposed="true"] {
    color: #fde047;
  }

  .space-tally-pill {
    padding: 0.08rem 0.44rem;
    border-radius: 4px;
    border: 1px solid #38bdf8;
    background: #0b2236;
    color: #bae6fd;
    font-weight: 700;
  }

  .torp-chip-list {
    display: inline-flex;
    flex-wrap: wrap;
    gap: 0.25rem;
  }

  .torp-chip {
    font-family: var(--font-mono);
    font-size: 0.67rem;
    padding: 0.06rem 0.36rem;
    border-radius: 4px;
    border: 1px solid rgba(251, 146, 60, 0.72);
    background: rgba(124, 45, 18, 0.42);
    color: #fed7aa;
    font-weight: 700;
  }

  .torp-chip.outbound {
    border-color: rgba(56, 189, 248, 0.72);
    background: rgba(12, 74, 110, 0.44);
    color: #bae6fd;
  }

  .torp-chip.in-pdc {
    border-color: #ef4444;
    background: rgba(153, 27, 27, 0.56);
    color: #fecaca;
  }

  .orbital-center-reticle {
    position: absolute;
    left: 50%;
    top: 50%;
    transform: translate(-50%, -50%);
    pointer-events: none;
    display: flex;
    flex-direction: column;
    align-items: center;
    gap: 0.35rem;
    z-index: 4;
  }

  .ocr-cross {
    width: 28px;
    height: 28px;
    border: 1.5px solid rgba(56, 189, 248, 0.55);
    border-radius: 50%;
    box-shadow: inset 0 0 0 1px rgba(56, 189, 248, 0.25);
  }

  .orbital-center-reticle[data-tone="aligned"] .ocr-cross {
    border-color: rgba(52, 211, 153, 0.9);
  }

  .orbital-center-reticle[data-tone="caution"] .ocr-cross {
    border-color: rgba(251, 191, 36, 0.85);
  }

  .orbital-center-reticle[data-tone="danger"] .ocr-cross {
    border-color: rgba(248, 113, 113, 0.95);
  }

  .ocr-status {
    font-family: var(--font-mono);
    font-size: 0.68rem;
    font-weight: 700;
    padding: 0.08rem 0.42rem;
    border-radius: 4px;
    background: rgba(6, 14, 24, 0.78);
    border: 1px solid rgba(56, 189, 248, 0.45);
    color: #bae6fd;
    white-space: nowrap;
  }

  .orbital-center-reticle[data-tone="aligned"] .ocr-status {
    border-color: rgba(52, 211, 153, 0.75);
    color: #86efac;
  }

  .orbital-center-reticle[data-tone="caution"] .ocr-status {
    border-color: rgba(251, 191, 36, 0.75);
    color: #fde68a;
  }

  .orbital-center-reticle[data-tone="danger"] .ocr-status {
    border-color: rgba(248, 113, 113, 0.9);
    background: rgba(127, 29, 29, 0.82);
    color: #fecaca;
  }

  .mount-fire-btn {
    display: inline-flex;
    align-items: center;
    gap: 0.36rem;
    background: none;
    border: none;
    color: inherit;
    font: inherit;
    padding: 0;
    cursor: pointer;
  }

  .mount-fire-btn:disabled {
    cursor: not-allowed;
    opacity: 0.65;
  }

  .mount-mode-btn {
    margin-left: 0.25rem;
    padding: 0.06rem 0.34rem;
    border-radius: 4px;
    border: 1px solid #2c5278;
    background: #10243a;
    color: #93c5fd;
    cursor: pointer;
    font-family: var(--font-mono);
    font-size: 0.66rem;
  }

  .mount-mode-btn:hover {
    border-color: #60a5fa;
    color: #ffffff;
  }

  .space-combat-feed {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.28rem 0.45rem;
    font-family: var(--font-mono);
    font-size: 0.69rem;
  }

  .space-log-filters {
    display: inline-flex;
    align-items: center;
    gap: 0.2rem;
  }

  .space-ev-pill {
    padding: 0.08rem 0.42rem;
    border-radius: 4px;
    border: 1px solid #264260;
    background: #0a1726;
    color: #cde6fa;
  }

  .space-ev-pill.clickable {
    font: inherit;
    cursor: pointer;
    transition: border-color 120ms ease, background 120ms ease;
  }

  .space-ev-pill.clickable:hover {
    background: #132944;
    border-color: #60a5fa;
  }

  .space-ev-pill.clickable.locked-ev {
    box-shadow: 0 0 0 1px rgba(251, 191, 36, 0.55);
  }

  .space-ev-pill[data-tone="fire"] {
    border-color: #ef4444;
    color: #fecaca;
  }

  .space-ev-pill[data-tone="hit"] {
    border-color: #f59e0b;
    color: #fde68a;
  }

  .space-ev-pill[data-tone="defense"] {
    border-color: #38bdf8;
    color: #bae6fd;
  }

  .space-ev-pill[data-tone="warn"] {
    border-color: #d97706;
    color: #fcd34d;
  }

  .mount-chip.down .m-state {
    color: #ff858f;
  }

  .m-effect {
    color: #ffdd8a;
    font-weight: 700;
  }

  .visor-canvas {
    padding: 0.35rem 0.6rem;
    max-height: 440px;
    overflow: auto;
  }

  .quest-hud-pill {
    position: absolute;
    top: 0.55rem;
    right: 0.65rem;
    z-index: 4;
    display: inline-flex;
    align-items: center;
    gap: 0.45rem;
    max-width: min(320px, 46%);
    padding: 0.32rem 0.6rem;
    border-radius: 8px;
    border: 1px solid #d4a64a;
    background: rgba(12, 18, 28, 0.88);
    color: #fef3c7;
    text-align: left;
    font: inherit;
    font-size: 0.75rem;
    cursor: pointer;
    box-shadow: 0 4px 14px rgba(0, 0, 0, 0.45);
  }

  .quest-hud-pill[data-ready="true"] {
    border-color: #fbbf24;
    background: rgba(34, 24, 6, 0.92);
    box-shadow: 0 0 12px rgba(251, 191, 36, 0.35);
  }

  .quest-hud-pill[data-recover="true"] {
    border-color: #f87171;
    background: rgba(48, 12, 16, 0.94);
    box-shadow: 0 0 12px rgba(248, 113, 113, 0.4);
  }

  .quest-hud-pill[data-recover="true"] .qhud-crest {
    background: #f87171;
    color: #240709;
  }

  .quest-hud-pill:hover {
    filter: brightness(1.12);
  }

  .quest-hud-secondary {
    position: absolute;
    top: 4.15rem;
    right: 0.65rem;
    z-index: 4;
    display: inline-flex;
    align-items: center;
    gap: 0.4rem;
    max-width: min(320px, 46%);
    padding: 0.24rem 0.55rem;
    border-radius: 7px;
    border: 1px solid #34d399;
    background: rgba(8, 36, 26, 0.92);
    color: #bbf7d0;
    font: inherit;
    font-size: 0.72rem;
    font-weight: 700;
    cursor: pointer;
    box-shadow: 0 3px 10px rgba(0, 0, 0, 0.45);
  }

  .quest-hud-secondary:hover {
    filter: brightness(1.12);
  }

  .qhud-sec-text {
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .qhud-crest {
    flex: none;
    display: inline-flex;
    align-items: center;
    justify-content: center;
    width: 1.25rem;
    height: 1.25rem;
    border-radius: 999px;
    background: #fbbf24;
    color: #161103;
    font-weight: 800;
    font-size: 0.78rem;
  }

  .qhud-body {
    display: flex;
    flex-direction: column;
    min-width: 0;
  }

  .qhud-body strong {
    color: #fde68a;
    font-size: 0.76rem;
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .qhud-body span {
    color: #cbd5e1;
    font-size: 0.7rem;
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .qhud-body .qhud-hold {
    margin-top: 0.1rem;
    color: #fde047;
    font-family: var(--font-mono);
    font-size: 0.67rem;
    font-weight: 700;
  }

  .qhud-body .qhud-hold.ready {
    color: #6ee7b7;
  }

  .qhud-body .qhud-hold.recover {
    color: #fecaca;
  }

  .orbital-transit-hud {
    position: absolute;
    left: 0.75rem;
    right: 0.75rem;
    bottom: 0.7rem;
    z-index: 5;
    display: flex;
    align-items: center;
    justify-content: space-between;
    flex-wrap: wrap;
    gap: 0.65rem;
    padding: 0.5rem 0.85rem;
    border-radius: 9px;
    border: 1px solid rgb(72 196 255 / 45%);
    background: rgb(6 14 26 / 88%);
    backdrop-filter: blur(4px);
    box-shadow: 0 6px 20px rgb(0 0 0 / 50%);
  }

  .ot-left {
    display: flex;
    flex-direction: column;
    gap: 0.28rem;
    min-width: 220px;
    flex: 1 1 280px;
  }

  .ot-badge-row {
    display: flex;
    align-items: center;
    gap: 0.45rem;
  }

  .ot-pct {
    font-family: var(--font-mono);
    font-size: 0.7rem;
    font-weight: 700;
    color: #93c5fd;
  }

  .ot-badge {
    align-self: flex-start;
    font-family: var(--font-mono);
    font-size: 0.68rem;
    font-weight: 800;
    letter-spacing: 0.05em;
    text-transform: uppercase;
    padding: 0.06rem 0.45rem;
    border-radius: 4px;
    color: #9ceeff;
    background: rgb(22 86 128 / 55%);
    border: 1px solid rgb(82 204 255 / 55%);
  }

  .ot-badge.departing {
    color: #bbf7d0;
    background: rgb(12 88 54 / 62%);
    border-color: #34d399;
  }

  .ot-badge.flip {
    color: #fde68a;
    background: rgb(133 77 14 / 70%);
    border-color: #f59e0b;
  }

  .ot-badge.brake {
    color: #fed7aa;
    background: rgb(124 45 18 / 66%);
    border-color: #fb923c;
  }

  .ot-badge.approaching {
    color: #fef08a;
    background: rgb(116 74 12 / 68%);
    border-color: #facc15;
  }

  .ot-threat-badge {
    font-family: var(--font-mono);
    font-size: 0.68rem;
    font-weight: 800;
    letter-spacing: 0.04em;
    padding: 0.06rem 0.45rem;
    border-radius: 4px;
    color: #fed7aa;
    background: rgb(146 64 14 / 75%);
    border: 1px solid #fb923c;
  }

  .ot-threat-badge.critical {
    color: #fee2e2;
    background: rgb(153 27 27 / 85%);
    border-color: #f87171;
  }

  .ot-battle-btn {
    font-family: var(--font-mono);
    font-size: 0.66rem;
    font-weight: 800;
    padding: 0.08rem 0.5rem;
    border-radius: 4px;
    cursor: pointer;
    color: #fff1f2;
    background: rgb(185 28 28 / 85%);
    border: 1px solid #fca5a5;
  }

  .ot-battle-btn:hover {
    background: rgb(220 38 38 / 95%);
  }

  .ot-route {
    font-family: var(--font-mono);
    font-size: 0.78rem;
    color: #d9eeff;
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.35rem;
  }

  .ot-leg {
    color: #8eb5d4;
    font-size: 0.72rem;
  }

  .ot-eta {
    color: #fde68a;
    font-weight: 600;
  }

  .ot-manifest {
    font-family: var(--font-mono);
    font-size: 0.72rem;
    color: #93c5fd;
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.25rem;
  }

  .ot-payout {
    color: #6ee7b7;
    font-weight: 600;
  }

  .ot-fuel {
    color: #a5d4f5;
  }

  .ot-progress-track {
    position: relative;
    width: 100%;
    max-width: 380px;
    height: 7px;
    border-radius: 999px;
    background: rgb(18 36 56 / 95%);
    overflow: hidden;
  }

  .ot-progress-fill {
    height: 100%;
    border-radius: 999px;
    background: linear-gradient(90deg, #22d3ee, #60a5fa);
    transition: width 0.4s ease;
  }

  .ot-progress-fill.flip {
    background: linear-gradient(90deg, #38bdf8, #f59e0b);
  }

  .ot-progress-fill.brake {
    background: linear-gradient(90deg, #22d3ee 0%, #f59e0b 50%, #fb923c 100%);
  }

  .ot-progress-fill.approaching {
    background: linear-gradient(90deg, #22d3ee 0%, #fb923c 60%, #34d399 100%);
  }

  .ot-flip-marker {
    position: absolute;
    left: 50%;
    top: 0;
    bottom: 0;
    width: 2px;
    transform: translateX(-50%);
    background: rgb(250 204 21 / 85%);
    box-shadow: 0 0 4px rgb(250 204 21 / 75%);
    pointer-events: none;
  }

  .ot-flip-marker.passed {
    background: rgb(255 255 255 / 92%);
  }

  .cabin-transit-dock {
    position: absolute;
    left: 0.75rem;
    bottom: 0.7rem;
    z-index: 5;
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.45rem;
  }

  .orbital-reenter-btn {
    padding: 0.28rem 0.72rem;
    border-radius: 7px;
    border: 1px solid #38bdf8;
    background: rgb(8 26 44 / 90%);
    color: #bae6fd;
    font-family: var(--font-mono);
    font-size: 0.74rem;
    font-weight: 700;
    cursor: pointer;
    box-shadow: 0 4px 12px rgb(0 0 0 / 45%);
  }

  .cabin-transit-pill {
    padding: 0.24rem 0.65rem;
    border-radius: 7px;
    border: 1px solid rgb(72 196 255 / 40%);
    background: rgb(6 14 26 / 86%);
    color: #dbeafe;
    font-family: var(--font-mono);
    font-size: 0.72rem;
    font-weight: 600;
    backdrop-filter: blur(4px);
    box-shadow: 0 4px 12px rgb(0 0 0 / 40%);
  }

  .orbital-reenter-btn:hover {
    filter: brightness(1.15);
  }

  .arrival-welcome-card,
  .arrival-handoff-strip {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.75rem;
    padding: 0.5rem 0.75rem;
    border-radius: 8px;
    border: 1px solid rgb(52 211 153 / 62%);
    background: rgb(8 28 32 / 94%);
    color: #dcfce7;
    font-size: 0.78rem;
    box-shadow: 0 6px 18px rgb(0 0 0 / 50%);
  }

  .arrival-welcome-card,
  .arrival-handoff-strip.floating {
    position: absolute;
    left: 50%;
    bottom: 0.75rem;
    transform: translateX(-50%);
    z-index: 6;
    width: min(92%, 620px);
  }

  .arrival-handoff-strip.inline {
    margin: 0.25rem 0.45rem;
  }

  .aw-copy,
  .ah-copy {
    display: flex;
    flex-direction: column;
    gap: 0.14rem;
    min-width: 0;
  }

  .aw-copy strong,
  .ah-copy strong {
    font-size: 0.82rem;
    color: #ecfdf5;
  }

  .aw-copy span,
  .ah-sub {
    color: #a7f3d0;
    font-size: 0.73rem;
  }

  .ah-badge {
    display: inline-block;
    width: fit-content;
    font-family: var(--font-mono);
    font-size: 0.64rem;
    font-weight: 800;
    text-transform: uppercase;
    letter-spacing: 0.05em;
    padding: 0.04rem 0.4rem;
    border-radius: 4px;
    color: #052e16;
    background: #34d399;
  }

  .aw-btns,
  .ah-btns {
    display: flex;
    align-items: center;
    gap: 0.35rem;
    flex: none;
  }

  .berth-readiness-strip {
    display: flex;
    align-items: center;
    justify-content: space-between;
    flex-wrap: wrap;
    gap: 0.45rem 0.75rem;
    padding: 0.32rem 0.75rem;
    border-bottom: 1px solid rgb(56 189 248 / 42%);
    background: rgb(8 28 40 / 90%);
    color: #e0f2fe;
    font-family: var(--font-mono);
    font-size: 0.74rem;
    flex: none;
  }

  .berth-readiness-strip.warn {
    border-bottom-color: rgb(251 191 36 / 55%);
    background: rgb(38 24 8 / 92%);
    color: #fef3c7;
  }

  .br-copy {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 0.45rem;
    min-width: 0;
  }

  .br-badge {
    display: inline-block;
    font-size: 0.64rem;
    font-weight: 800;
    text-transform: uppercase;
    letter-spacing: 0.05em;
    padding: 0.06rem 0.42rem;
    border-radius: 4px;
    color: #082f49;
    background: #38bdf8;
    flex: none;
  }

  .berth-readiness-strip.warn .br-badge {
    color: #451a03;
    background: #fbbf24;
  }

  .br-payout {
    color: #fde68a;
    font-weight: 600;
  }

  .br-empty {
    color: #a5d4f5;
  }

  .br-btns {
    display: flex;
    align-items: center;
    gap: 0.35rem;
    flex: none;
  }

  /* Wave D (P5): Floating Credit / Cargo / Supply Delta Toast Chips */
  .trade-delta-toasts {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 0.35rem;
    padding: 0.25rem 0.75rem;
    background: rgb(6 14 24 / 92%);
    border-bottom: 1px solid rgb(56 189 248 / 28%);
  }

  .delta-chip {
    font-family: var(--font-mono);
    font-size: 0.74rem;
    font-weight: 800;
    padding: 0.12rem 0.52rem;
    border-radius: 999px;
    cursor: pointer;
    border: 1px solid rgb(52 211 153 / 65%);
    background: rgb(12 68 48 / 85%);
    color: #a7f3d0;
  }

  .delta-chip[data-kind="cargo"].pos {
    border-color: rgb(56 189 248 / 68%);
    background: rgb(14 58 84 / 88%);
    color: #bae6fd;
  }

  .delta-chip.neg {
    border-color: rgb(251 146 60 / 65%);
    background: rgb(104 42 14 / 86%);
    color: #fed7aa;
  }

  /* Wave D (P4): Orbital Mining Collar Reticle Bar */
  .orbital-collar-hud {
    display: flex;
    align-items: center;
    justify-content: space-between;
    flex-wrap: wrap;
    gap: 0.5rem;
    padding: 0.36rem 0.72rem;
    border-bottom: 1px solid rgb(251 191 36 / 52%);
    background: rgb(28 20 8 / 92%);
    color: #fef3c7;
    font-family: var(--font-mono);
    font-size: 0.75rem;
  }

  .orbital-collar-hud.in-envelope,
  .orbital-collar-hud.matched {
    border-bottom-color: rgb(52 211 153 / 65%);
    background: rgb(8 34 26 / 94%);
    color: #d1fae5;
  }

  .oc-info {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 0.45rem;
  }

  .oc-badge {
    font-size: 0.65rem;
    font-weight: 800;
    padding: 0.08rem 0.42rem;
    border-radius: 4px;
    background: #fbbf24;
    color: #451a03;
  }

  .orbital-collar-hud.in-envelope .oc-badge,
  .orbital-collar-hud.matched .oc-badge {
    background: #34d399;
    color: #052e16;
  }

  .oc-range {
    color: #7dd3fc;
    font-weight: 700;
  }

  .oc-status {
    color: #e2e8f0;
  }

  .oc-bar-wrap {
    flex: 1 1 110px;
    max-width: 180px;
    height: 7px;
    border-radius: 999px;
    background: rgb(15 23 42 / 90%);
    border: 1px solid rgb(148 163 184 / 35%);
    overflow: hidden;
  }

  .oc-bar-fill {
    height: 100%;
    background: #fbbf24;
    transition: width 180ms ease;
  }

  .orbital-collar-hud.in-envelope .oc-bar-fill,
  .orbital-collar-hud.matched .oc-bar-fill {
    background: #34d399;
  }

  .oc-cta {
    border-radius: 4px;
    padding: 0.2rem 0.62rem;
    font: inherit;
    font-size: 0.74rem;
    font-weight: 800;
    cursor: pointer;
    border: 1px solid rgb(56 189 248 / 70%);
    background: rgb(14 96 130 / 90%);
    color: #f0f9ff;
  }

  .oc-pill.spectral {
    background: rgb(20 46 68 / 88%);
    border-color: rgb(56 189 248 / 55%);
    color: #bae6fd;
  }

  .oc-pill.upside {
    background: rgb(16 62 44 / 88%);
    border-color: rgb(52 211 153 / 62%);
    color: #a7f3d0;
    font-weight: 700;
  }

  .oc-pill.hold-full-alert {
    background: rgb(120 46 14 / 92%);
    border-color: rgb(251 146 60 / 82%);
    color: #ffedd5;
    font-weight: 800;
  }

  .oc-family-group {
    display: inline-flex;
    align-items: center;
    gap: 0.25rem;
    margin-left: 0.2rem;
  }

  .oc-fam-chip {
    padding: 0.1rem 0.42rem;
    border-radius: 4px;
    border: 1px solid rgb(56 189 248 / 48%);
    background: rgb(15 36 56 / 90%);
    color: #cbd5e1;
    font: inherit;
    font-size: 0.68rem;
    font-weight: 700;
    cursor: pointer;
  }

  .oc-fam-chip.top {
    border-color: rgb(250 204 21 / 62%);
    color: #fef08a;
  }

  .oc-fam-chip.active {
    border-color: rgb(52 211 153 / 85%);
    background: rgb(12 72 50 / 92%);
    color: #ecfdf5;
  }

  .oc-fam-chip:disabled {
    opacity: 0.48;
    cursor: not-allowed;
  }

  .qbtn.oc-drones-full {
    border-color: rgb(250 204 21 / 62%);
    background: rgb(104 72 14 / 88%);
    color: #fef9c3;
  }

  .cr-top-tag {
    padding: 0.02rem 0.28rem;
    border-radius: 3px;
    background: rgb(161 98 7 / 78%);
    color: #fef08a;
    font-size: 0.64rem;
    font-weight: 800;
  }

  .cr-top-cta {
    margin-left: auto;
    padding: 0.18rem 0.56rem;
    border-radius: 5px;
    border: 1px solid rgb(250 204 21 / 72%);
    background: rgb(120 82 14 / 92%);
    color: #fef9c3;
    font: inherit;
    font-weight: 800;
    cursor: pointer;
  }

  .cr-top-cta:disabled {
    opacity: 0.48;
    cursor: not-allowed;
  }

  .cluster-rocks-strip {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 0.38rem;
    padding: 0.3rem 0.72rem;
    border-bottom: 1px solid rgb(56 189 248 / 28%);
    background: rgb(7 15 26 / 90%);
    font-family: var(--font-mono);
    font-size: 0.72rem;
  }

  .cr-head {
    color: #93c5fd;
    font-weight: 700;
    margin-right: 0.2rem;
  }

  .cr-chip {
    display: inline-flex;
    align-items: center;
    gap: 0.32rem;
    padding: 0.16rem 0.48rem;
    border-radius: 5px;
    border: 1px solid rgb(56 189 248 / 42%);
    background: rgb(14 32 48 / 88%);
    color: #e2e8f0;
    font: inherit;
    cursor: pointer;
  }

  .cr-chip.high-value {
    border-color: rgb(250 204 21 / 62%);
    background: rgb(58 42 10 / 75%);
  }

  .cr-chip.active {
    border-color: rgb(52 211 153 / 78%);
    background: rgb(10 56 40 / 88%);
  }

  .cr-chip:disabled {
    opacity: 0.48;
    cursor: not-allowed;
  }

  .cr-spec {
    color: #7dd3fc;
    font-weight: 700;
  }

  .cr-val {
    color: #fde68a;
  }

  .cr-assay {
    color: #a7f3d0;
    font-size: 0.66rem;
  }

  .oc-pill.assay {
    background: rgb(15 44 58 / 88%);
    border: 1px solid rgb(56 189 248 / 55%);
    color: #bae6fd;
  }

  .oc-pill.assay[data-tenure="open"] {
    border-color: rgb(52 211 153 / 65%);
    color: #a7f3d0;
  }

  .oc-pill.assay[data-tenure="held"] {
    border-color: rgb(251 191 36 / 65%);
    color: #fde68a;
  }

  .oc-pill.bloom-heat {
    background: rgb(127 29 29 / 82%);
    border: 1px solid rgb(248 113 113 / 70%);
    color: #fecaca;
  }

  .oc-pill.cycles {
    background: rgb(14 48 64 / 86%);
    border: 1px solid rgb(56 189 248 / 50%);
    color: #bae6fd;
  }

  .oc-pill.depleted {
    background: rgb(127 29 29 / 88%);
    border: 1px solid rgb(248 113 113 / 72%);
    color: #fecaca;
    font-weight: 800;
  }

  .oc-pill.bloom-risk {
    background: rgb(120 53 15 / 84%);
    border: 1px solid rgb(251 191 36 / 68%);
    color: #fef3c7;
    font-weight: 700;
  }

  .oc-best-assay-btn {
    border-color: rgb(52 211 153 / 65%);
    color: #a7f3d0;
  }

  .oc-pill.license.ok {
    background: rgb(16 74 52 / 78%);
    border: 1px solid rgb(52 211 153 / 58%);
    color: #a7f3d0;
  }

  .oc-pill.license.warn {
    background: rgb(120 53 15 / 82%);
    border: 1px solid rgb(250 204 21 / 62%);
    color: #fef3c7;
  }

  .oc-pill.license.bad {
    background: rgb(127 29 29 / 84%);
    border: 1px solid rgb(248 113 113 / 68%);
    color: #fecaca;
  }

  .oc-pill.license.info {
    background: rgb(15 41 66 / 84%);
    border: 1px solid rgb(56 189 248 / 50%);
    color: #bae6fd;
  }

  .oc-license-btn.warn {
    border-color: rgb(250 204 21 / 72%);
    color: #fef3c7;
  }

  .oc-license-btn.bad {
    border-color: rgb(248 113 113 / 72%);
    color: #fecaca;
  }

  .or-split-bonus {
    padding: 0.08rem 0.4rem;
    border-radius: 4px;
    background: rgb(120 53 15 / 78%);
    border: 1px solid rgb(251 191 36 / 62%);
    color: #fef08a;
    font-weight: 700;
  }

  .or-works-bonus {
    padding: 0.08rem 0.4rem;
    border-radius: 4px;
    background: rgb(30 41 59 / 84%);
    border: 1px solid rgb(148 163 184 / 48%);
    color: #cbd5e1;
    font-weight: 600;
  }

  .oc-drone-qty-group {
    display: inline-flex;
    align-items: center;
    gap: 0.2rem;
  }

  .cluster-assay-strip {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 0.36rem;
    padding: 0.28rem 0.72rem;
    border-bottom: 1px solid rgb(52 211 153 / 28%);
    background: rgb(6 18 24 / 90%);
    font-family: var(--font-mono);
    font-size: 0.7rem;
    color: #cbd5e1;
  }

  .ca-head {
    color: #6ee7b7;
    font-weight: 700;
  }

  .ca-chip {
    display: inline-flex;
    align-items: center;
    gap: 0.3rem;
    padding: 0.12rem 0.44rem;
    border-radius: 4px;
    border: 1px solid rgb(100 116 139 / 45%);
    background: rgb(15 28 42 / 86%);
  }

  .ca-chip[data-tenure="open"] {
    border-color: rgb(52 211 153 / 58%);
  }

  .ca-chip[data-tenure="held"] {
    border-color: rgb(251 191 36 / 58%);
  }

  .ca-tenure {
    padding: 0.02rem 0.28rem;
    border-radius: 3px;
    background: rgb(30 41 59 / 88%);
    color: #fde68a;
    font-weight: 700;
    font-size: 0.64rem;
  }

  .cr-state {
    padding: 0.02rem 0.28rem;
    border-radius: 3px;
    background: rgb(30 64 175 / 60%);
    color: #dbeafe;
    font-size: 0.66rem;
    font-weight: 700;
  }

  .ore-return-strip {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 0.45rem;
    padding: 0.3rem 0.72rem;
    border-bottom: 1px solid rgb(56 189 248 / 32%);
    background: rgb(7 18 30 / 92%);
    font-family: var(--font-mono);
    font-size: 0.72rem;
  }

  .ore-return-strip.nearly-full {
    border-bottom-color: rgb(52 211 153 / 58%);
    background: rgb(7 32 24 / 92%);
  }

  .or-badge {
    padding: 0.08rem 0.4rem;
    border-radius: 4px;
    border: 1px solid rgb(56 189 248 / 50%);
    background: rgb(14 44 68 / 88%);
    color: #bae6fd;
    font-weight: 700;
  }

  .or-badge.full {
    border-color: rgb(52 211 153 / 72%);
    background: rgb(6 78 59 / 88%);
    color: #6ee7b7;
  }

  .or-cargo {
    color: #e2e8f0;
  }

  .or-payout {
    color: #fde68a;
  }

  .or-plan-btn {
    margin-left: auto;
    padding: 0.16rem 0.56rem;
    border-radius: 4px;
    border: 1px solid rgb(56 189 248 / 65%);
    background: rgb(14 96 130 / 90%);
    color: #f0f9ff;
    font: inherit;
    font-weight: 700;
    cursor: pointer;
  }

  .or-plan-btn.ready {
    border-color: rgb(52 211 153 / 78%);
    background: rgb(12 108 70 / 92%);
  }

  .or-plan-btn:disabled {
    opacity: 0.48;
    cursor: not-allowed;
  }

  .cr-state.matched {
    background: rgb(16 128 84 / 85%);
    color: #ecfdf5;
  }

  .oc-cta.ready {
    border-color: rgb(52 211 153 / 85%);
    background: rgb(16 128 84 / 92%);
    color: #ecfdf5;
  }

  .oc-actions {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 0.35rem;
  }

  .oc-pill {
    font-size: 0.66rem;
    font-weight: 700;
    padding: 0.06rem 0.38rem;
    border-radius: 999px;
    border: 1px solid rgb(56 189 248 / 45%);
    background: rgb(12 34 52 / 86%);
    color: #bae6fd;
  }

  .oc-pill.drones {
    border-color: rgb(251 191 36 / 55%);
    background: rgb(88 54 12 / 78%);
    color: #fef3c7;
  }

  .oc-pill.drones.full {
    border-color: rgb(248 113 113 / 72%);
    background: rgb(127 29 29 / 84%);
    color: #fee2e2;
  }

  .oc-pill.standoff {
    border-color: rgb(251 146 60 / 78%);
    background: rgb(124 45 18 / 86%);
    color: #ffedd5;
  }

  .qbtn.oc-standoff-reset {
    border-color: rgb(56 189 248 / 72%);
    background: rgb(12 74 110 / 84%);
    color: #e0f2fe;
  }

  .oc-pill.laser {
    border-color: rgb(52 211 153 / 65%);
    background: rgb(12 74 52 / 82%);
    color: #a7f3d0;
  }

  .oc-pill.wing {
    border-color: rgb(125 211 252 / 55%);
    background: rgb(12 44 68 / 82%);
    color: #e0f2fe;
  }

  .oc-pill.hold.full {
    border-color: rgb(248 113 113 / 75%);
    background: rgb(127 29 29 / 84%);
    color: #fee2e2;
  }

  /* Wave L: In-Transit Living Bridge Relay Lag & Activity Quick-Drawer */
  .ot-origin {
    color: #93c5fd;
    font-weight: 600;
  }

  .ot-lag {
    color: #c4b5fd;
    font-weight: 600;
    font-size: 0.74rem;
  }

  .transit-activity-drawer {
    display: flex;
    flex-wrap: wrap;
    gap: 0.32rem;
    margin-top: 0.35rem;
  }

  .transit-activity-drawer.inline {
    margin-top: 0;
  }

  .ta-btn {
    border-radius: 4px;
    padding: 0.18rem 0.52rem;
    font: inherit;
    font-size: 0.72rem;
    font-weight: 700;
    cursor: pointer;
    border: 1px solid rgb(56 189 248 / 50%);
    background: rgb(12 30 52 / 90%);
    color: #e0f2fe;
  }

  .ta-btn.primary {
    border-color: rgb(251 191 36 / 72%);
    background: rgb(92 58 10 / 88%);
    color: #fef3c7;
  }
</style>
