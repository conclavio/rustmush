<script lang="ts">
  // The cockpit screen (16b cut Q.5; doc 16 §5): the whole of what the arena
  // tells one pilot, updating by itself as the frames arrive — the ground
  // around the tank with the contacts on it, what the platform is doing, what
  // is left of it, what it can shoot with (and, 17b cut M5.5, the mind sealed
  // to fly it when the pilot is not in the seat), what it holds, and the
  // arena's own notices.
  //
  // It renders ONLY what the payload carries. There is no lookup by id into
  // any other store — not who, not presence, not the unit feed, not the atlas
  // map — because the observer rule (doc 16 §1) is that nothing tells a pilot
  // anything about a unit their platform has not detected, and a client that
  // joined a contact to a name it happened to know would break it without the
  // server ever sending a wrong byte. `$lib/cockpit`'s decoder does not even
  // keep the fields that could leak: no contact `id`, no `lock` digits, no
  // `unit` object number, no notice `text`. (The notices pane also shows the
  // pilot's own `Sys` replies while seated — 16b cut B.1 — which are lines
  // the server sent this pilot, never a lookup; the notice sentences' own
  // copies are kept out of it.)
  //
  // Doc 21 cut G.3c adds the first-person picture above the map
  // (`PictureView.svelte`): drawn by the gateway from this pilot's own feeds,
  // so it shows exactly what this screen does, and its keys are the one
  // place this tab SENDS an order (`HEADING`, as the SSH TUI's view does;
  // doc 21 cut G.12c adds §7.3's `SPEED`, `FIRE` and `LOCK` keys, stepped
  // from the frame this screen hands it). Its `F1`–`F6` prefill `ORDER`
  // through this screen's own `prefill`, never sent.
  //
  // Every string printed here comes out of `cockpitView`, and the canvas draws
  // from `composeWindow` — both pure, both pinned by vitest against the
  // committed fixtures, so what the test reads is what the player sees.
  import { untrack } from "svelte";
  import type { GameApp } from "$lib/game.svelte";
  import { tacsimAudio } from "$lib/tacsim/audio";
  import {
    COCKPIT_VIEW_CELLS,
    COCKPIT_ZOOM_CELLS,
    cockpitView,
    composeWindow,
    contactText,
    damageText,
    getLockedHostileIndex,
    isMindSwitchCoolingDown,
    labelPlan,
    listLiveHostileContacts,
    markerOwners,
    NOT_IN_A_COCKPIT,
    pickNextHostileDesignator,
    scanText,
    terrainCacheKey,
    WAITING_FOR_THE_MAP,
    type ArenaMap,
    type CockpitWeapon,
    type ComposedWindow,
    type Marker,
  } from "$lib/cockpit";
  import { biomeTerrainColours } from "$lib/stores/map.svelte";
  import { isInteractiveControl } from "$lib/keys";
  import {
    DEFAULT_MAX_SPEED_KPH,
    DEFAULT_REVERSE_KPH,
    gateWord,
    speedLine,
  } from "$lib/picture";
  import PictureView from "./PictureView.svelte";
  import DollView from "./DollView.svelte";
  import ContextActionBar, { type ContextActionSlot } from "./ContextActionBar.svelte";
  import { lookFor } from "$lib/look";
  import { detachmentLines } from "$lib/detachment";
  import {
    buildGroundEvadeBreakCommands,
    buildGroundStancePresetCommands,
    classifyContactRowMeta,
    computeCompactOddsFloorPct,
    computeGroundCompassTape,
    computeOwnHullIntegrityPct,
    computeSpeedPresets,
    evaluateClosestThreatAdvisory,
    evaluateCrippledFinishOpportunity,
    evaluateExposedRearOpportunity,
    evaluateGroundCombatAlerts,
    evaluateGroundForceBalance,
    evaluateGroundMindStatus,
    evaluateGroundMotorStatus,
    evaluateGroundScopeStatus,
    evaluateGroundThrottleGauge,
    evaluateGroundVolleyPlan,
    evaluateLockedTargetDossier,
    evaluateObjectiveTelemetry,
    evaluateOwnArmorAdvisory,
    evaluatePendingDetachmentOrder,
    evaluateTerrainTactics,
    evaluateThermalTelemetry,
    evaluateUnscannedContactAdvisory,
    evaluateWeaponFit,
    extractIncomingHullImpact,
    filterAndSortContactRows,
    formatClockPosition,
    formatMatchModeBadge,
    formatGroundWreckDebriefSummary,
    formatOddsFloorBadge,
    formatRelativeArcBadge,
    formatShipSimLeaderBadge,
    formatSquadOrderCommand,
    formatWeaponArmedSpec,
    formatWeaponCycleCountdown,
    isFriendlyGroundContact,
    isGroundPowerNotOnline,
    isNeutralGroundContact,
    pickBestHostileContact,
    resolveSquadAdvanceSpot,
    summarizeCombatEvents,
    summarizeCatchupReport,
    summarizeDetachmentRoster,
    summarizeGroundWeaponsReadiness,
    summarizeLockedWeaponOdds,
    summarizeSectionHealthCounts,
    summarizeSensorForces,
    summarizeStandingOrder,
    type ContactFilterMode,
    type ContactSortMode,
    type GroundCatchupSummary,
  } from "$lib/tacsim/groundCombatTactics";

  let { app }: { app: GameApp } = $props();

  /** What a marker is painted in. The kinds are the whole vocabulary: by the
   * viewer's relation (doc 32 cut CF.0, Q-CF-12; `contactKind`) — neutral or
   * not yet classified, own or friend, hostile — a contact that reads dead,
   * you, and (16b cut V.1) a named spot of the ground, in a sand tone none of
   * the others is. The contacts' and your own colours are the picture's
   * (`mush-pixel`'s overlay: FRIEND, HOSTILE, UNKNOWN, YOU, WRECK), so one
   * contact is one colour on the map and in the picture above it. */
  const MARKER_COLOURS: Record<Marker["kind"], string> = {
    you: "#ffffff",
    unknown: "#aaaaa2",
    friendly: "#5a96f0",
    hostile: "#e6463c",
    wreck: "#6e645a",
    spot: "#d8c8a0",
    // 16b cut I.2: a replay's kinds, which `composeWindow` never produces —
    // named here only because the record is total over `MarkerKind`; the
    // replay screen paints them (`ReplayScreen.svelte`).
    red: "#e05a5a",
    blue: "#4f7fd1",
    // Doc 32 cut CF.4: the campaign layer's glyphs, ground-toned.
    campaign: "#c8b88a",
  };

  /** The viewport, in arena cells; `+`/`−` step through `COCKPIT_ZOOM_CELLS`. */
  let cells = $state(COCKPIT_VIEW_CELLS);
  let canvas: HTMLCanvasElement | undefined = $state();

  const frame = $derived(app.cockpit.frame);
  const ground = $derived(app.cockpit.holdsTheGround ? app.cockpit.map : null);

  const win = $derived<ComposedWindow | null>(
    frame !== null && ground !== null ? composeWindow(ground, frame, cells, cells) : null,
  );
  const view = $derived(frame === null ? null : cockpitView(frame, win, app.cockpit.notices));
  /** The status pane's scope row. EMCON rides it and auto-target the lock row
   * under it, whatever rows follow them (a rig's line is one more). */
  const scopeRow = $derived(view === null ? -1 : view.status.findIndex((l) => l.startsWith("scope ")));
  /** Doc 22 cut U.4: the pilot's own unit's look — static art keyed by the
   * frame's own `unit_type`, never a lookup into another store. */
  const look = $derived(frame === null ? null : lookFor(frame.unit_type));
  const lockedDossier = $derived(evaluateLockedTargetDossier(frame));
  const lockedTargetFriendly = $derived.by((): boolean => {
    if (!frame?.lock_designator) return false;
    const locked =
      frame.contacts.find(
        (c) => c.designator.toLowerCase() === frame.lock_designator!.toLowerCase(),
      ) ?? null;
    return isFriendlyGroundContact(locked);
  });
  const lockedTargetNeutral = $derived.by((): boolean => {
    if (!frame?.lock_designator || lockedTargetFriendly) return false;
    const locked =
      frame.contacts.find(
        (c) => c.designator.toLowerCase() === frame.lock_designator!.toLowerCase(),
      ) ?? null;
    return isNeutralGroundContact(locked);
  });
  const lockedTargetNonHostile = $derived(lockedTargetFriendly || lockedTargetNeutral);

  /** Whether the pilot has been asked about the neutral they hold locked. The answer stands for
   * that lock, and a new lock is asked about again. */
  let neutralAsked = false;
  const lockKey = $derived(`${frame?.match}:${frame?.lock_designator}`);
  $effect(() => {
    void lockKey;
    neutralAsked = false;
  });

  /**
   * Whether a fire control may send its order now (B-115, Q-53-14). The first press on a neutral
   * answers with one line that names the relation, and the next one fires. A friendly or a wreck
   * is refused with the reason, so no key does nothing in silence.
   */
  function mayFire(): boolean {
    const lock = frame?.lock_designator;
    if (!lock) return true;
    let line: string;
    if (lockedDossier?.readsDead) {
      line = `${lock} is a wreck. Nothing was fired.`;
    } else if (lockedTargetFriendly) {
      line = `${lock} is friendly. Nothing was fired.`;
    } else if (lockedTargetNeutral && !neutralAsked) {
      neutralAsked = true;
      line = `${lock} is neutral. Nothing was fired: press again to fire on them.`;
    } else {
      return true;
    }
    app.cockpit.pushReply(line);
    return false;
  }
  const groundVolleyPlan = $derived(evaluateGroundVolleyPlan(frame));
  const ownArmorAdvisory = $derived(frame?.wreck ? null : evaluateOwnArmorAdvisory(frame?.sections));
  const closestThreat = $derived(
    frame === null ? null : evaluateClosestThreatAdvisory(frame.contacts),
  );
  const exposedRearOpp = $derived(
    frame === null ? null : evaluateExposedRearOpportunity(frame.contacts, frame.lock_designator),
  );
  const crippledFinishOpp = $derived(
    frame === null ? null : evaluateCrippledFinishOpportunity(frame.contacts, frame.lock_designator),
  );
  const unscannedContact = $derived(
    frame === null ? null : evaluateUnscannedContactAdvisory(frame.contacts),
  );
  const pendingDetachmentOrder = $derived(evaluatePendingDetachmentOrder(frame?.detachment));
  const detachmentRosterSummary = $derived(summarizeDetachmentRoster(frame?.detachment));
  const standingOrderBadge = $derived(summarizeStandingOrder(frame?.order));
  let activeCatchup = $state<{ match: number | null; report: GroundCatchupSummary } | null>(null);
  $effect(() => {
    const f = frame;
    if (!f) {
      activeCatchup = null;
      return;
    }
    if (f.catchup) {
      const report = summarizeCatchupReport(f.catchup);
      if (report) {
        activeCatchup = { match: f.match, report };
      }
    } else if (activeCatchup && activeCatchup.match !== f.match) {
      activeCatchup = null;
    }
  });
  const thermalTelemetry = $derived(
    frame === null
      ? null
      : evaluateThermalTelemetry(
          frame.heat,
          frame.wreck || isGroundPowerNotOnline(frame.power) || frame.armed === false
            ? []
            : frame.weapons,
        ),
  );
  let wasOverheated = false;
  $effect(() => {
    const isHot = Boolean(frame?.heat?.overheated);
    if (isHot && !wasOverheated) {
      tacsimAudio.playRedAlertKlaxon();
    }
    wasOverheated = isHot;
  });
  type GroundCombatEventFilter = "all" | "hits" | "incoming" | "alerts";
  let groundEventFilter = $state<GroundCombatEventFilter>("all");
  function matchesGroundEventFilter(
    ev: { tone: string },
    filter: GroundCombatEventFilter,
  ): boolean {
    if (filter === "all") return true;
    if (filter === "hits") return ev.tone === "kill" || ev.tone === "crit" || ev.tone === "hit";
    if (filter === "incoming") return ev.tone === "incoming";
    return ev.tone === "warn" || ev.tone === "info";
  }
  const allCombatEvents = $derived(frame === null ? [] : summarizeCombatEvents(frame.notices, 16));
  const groundEventCounts = $derived.by(() => {
    let hits = 0;
    let incoming = 0;
    let alerts = 0;
    for (const ev of allCombatEvents) {
      if (matchesGroundEventFilter(ev, "hits")) hits += 1;
      else if (matchesGroundEventFilter(ev, "incoming")) incoming += 1;
      else alerts += 1;
    }
    return { all: allCombatEvents.length, hits, incoming, alerts };
  });
  const combatEvents = $derived(
    allCombatEvents.filter((ev) => matchesGroundEventFilter(ev, groundEventFilter)).slice(0, 4),
  );
  let contactFilter = $state<ContactFilterMode>("all");
  let contactSort = $state<ContactSortMode>("default");
  const bestHostile = $derived(frame === null ? null : pickBestHostileContact(frame.contacts));
  const visibleContactRows = $derived(
    frame === null || view === null
      ? []
      : filterAndSortContactRows(view.contacts, frame.contacts, contactFilter, contactSort),
  );
  const groundContactCounts = $derived.by(() => {
    if (frame === null || view === null) return { all: 0, hostile: 0, friendly: 0 };
    return {
      all: view.contacts.length,
      hostile: filterAndSortContactRows(view.contacts, frame.contacts, "hostile", "default").length,
      friendly: filterAndSortContactRows(view.contacts, frame.contacts, "friendly", "default").length,
    };
  });
  function cycleContactSort(): void {
    contactSort = contactSort === "default" ? "odds" : contactSort === "odds" ? "range" : "default";
  }
  let lastGroundAudioMatch: number | null = null;
  let lastGroundAudioNoticeSig = "";

  $effect(() => {
    if (!frame) {
      lastGroundAudioMatch = null;
      lastGroundAudioNoticeSig = "";
      return;
    }
    const latest = frame.notices.length > 0 ? frame.notices[frame.notices.length - 1] : null;
    const sig = latest
      ? `${frame.match}:${frame.t_ms ?? ""}:${frame.notices.length}:${latest.kind}:${latest.designator ?? ""}:${latest.section ?? ""}`
      : "";
    // Review B-35: Seed per-match marker on first frame of a match, and retain it across
    // quiet frames (`notices.length === 0`) so subsequent combat notices always trigger audio.
    if (frame.match !== lastGroundAudioMatch) {
      lastGroundAudioMatch = frame.match;
      lastGroundAudioNoticeSig = sig;
      return;
    }
    if (!latest) {
      lastGroundAudioNoticeSig = "";
      return;
    }
    if (sig === lastGroundAudioNoticeSig) return;
    lastGroundAudioNoticeSig = sig;
    tacsimAudio.playForGroundCombatNotice(latest.kind);
  });
  const terrainTactics = $derived(evaluateTerrainTactics(ground, frame));
  const groundAlerts = $derived(evaluateGroundCombatAlerts(frame));
  const weaponsReadiness = $derived(
    frame ? summarizeGroundWeaponsReadiness(frame.weapons) : null,
  );
  const lockedWeaponOdds = $derived(summarizeLockedWeaponOdds(frame));
  const oddsFloorBadge = $derived(formatOddsFloorBadge(frame?.odds_floor_permille));
  const compactOddsFloorPct = $derived(computeCompactOddsFloorPct(frame?.odds_floor_permille));
  const powerNotOnline = $derived(isGroundPowerNotOnline(frame?.power));
  const powerStarting = $derived((frame?.power ?? "").trim().toLowerCase() === "starting");
  const steeringBlocked = $derived(frame === null || frame.wreck || powerNotOnline);
  const motionBlocked = $derived(
    frame === null || frame.wreck || frame.immobile || powerNotOnline,
  );
  const objectiveTelemetry = $derived(
    evaluateObjectiveTelemetry(frame, ground?.cell_cm ?? 1000),
  );
  const groundCompass = $derived(
    frame === null
      ? null
      : computeGroundCompassTape(
          frame.heading_deg,
          lockedDossier && !lockedDossier.readsDead && !lockedTargetNonHostile ? lockedDossier.bearingDeg : null,
          objectiveTelemetry?.bearingDeg ?? null,
        ),
  );
  const sensorForceTally = $derived(frame ? summarizeSensorForces(frame.contacts) : null);
  const groundForceBalance = $derived(
    frame ? evaluateGroundForceBalance(frame.contacts, frame.wreck) : null,
  );
  const groundScopeStatus = $derived(
    frame ? evaluateGroundScopeStatus(frame.scope, frame.ecm, frame.wreck, frame.power) : null,
  );
  const matchModeBadge = $derived(formatMatchModeBadge(frame?.mode));
  const groundMindStatus = $derived(evaluateGroundMindStatus(frame?.mind));
  const groundMotorStatus = $derived(
    frame && !frame.wreck ? evaluateGroundMotorStatus(frame.motor, frame.posture) : null,
  );
  const isMotorDriveLive = $derived(
    frame !== null &&
      !frame.wreck &&
      !frame.immobile &&
      !powerNotOnline &&
      frame.motor != null &&
      frame.motor.outcome === null &&
      Boolean(frame.motor.goal),
  );
  const isDriveHoldLive = $derived(
    isMotorDriveLive && frame?.motor?.goal?.trim().toLowerCase() === "hold",
  );
  const isInterceptingLockedTarget = $derived.by(() => {
    if (!isMotorDriveLive || !lockedDossier?.cell || !frame?.motor) return false;
    const [tx, ty] = lockedDossier.cell;
    if (frame.motor.goalCell && frame.motor.goalCell[0] === tx && frame.motor.goalCell[1] === ty) {
      return true;
    }
    return frame.motor.goal.trim() === `${tx},${ty}`;
  });
  const isDrivingToObjective = $derived.by(() => {
    if (!isMotorDriveLive || !frame?.objective || !frame?.motor) return false;
    const [ox, oy] = frame.objective.cell;
    if (frame.motor.goalCell && frame.motor.goalCell[0] === ox && frame.motor.goalCell[1] === oy) {
      return true;
    }
    const goalTrim = frame.motor.goal.trim();
    if (goalTrim === `${ox},${oy}`) return true;
    return Boolean(
      frame.objective.letter &&
        goalTrim.toLowerCase() === frame.objective.letter.trim().toLowerCase(),
    );
  });
  const activeTargetManeuverAspect = $derived.by<
    "face" | "flank_l" | "flank_r" | "break" | null
  >(() => {
    if (
      frame === null ||
      frame.wreck ||
      powerNotOnline ||
      lockedDossier === null ||
      lockedDossier.readsDead
    ) {
      return null;
    }
    const normDelta = (targetDeg: number) =>
      ((((targetDeg - frame.heading_deg) % 360) + 540) % 360) - 180;
    if (Math.abs(normDelta(lockedDossier.bearingDeg)) <= 15) return "face";
    if (lockedTargetNonHostile) return null;
    if (Math.abs(normDelta(lockedDossier.bearingDeg - 45)) <= 15) return "flank_l";
    if (Math.abs(normDelta(lockedDossier.bearingDeg + 45)) <= 15) return "flank_r";
    if (Math.abs(normDelta(lockedDossier.bearingDeg + 180)) <= 15) return "break";
    return null;
  });
  const isFacingLockedTarget = $derived(activeTargetManeuverAspect === "face");
  const isArmorAngledToTarget = $derived.by(() => {
    if (
      frame === null ||
      frame.wreck ||
      powerNotOnline ||
      lockedTargetNonHostile ||
      lockedDossier === null ||
      lockedDossier.readsDead ||
      ownArmorAdvisory?.angleOffsetDeg == null
    ) {
      return false;
    }
    const targetDeg = lockedDossier.bearingDeg + ownArmorAdvisory.angleOffsetDeg;
    const delta = ((((targetDeg - frame.heading_deg) % 360) + 540) % 360) - 180;
    return Math.abs(delta) <= 12;
  });
  const activeSquadOrderObjective = $derived(
    frame !== null && !frame.wreck && frame.order?.objective
      ? frame.order.objective.trim().toLowerCase()
      : null,
  );
  const activeGroundStance = $derived.by<"ambush" | "assault" | null>(() => {
    if (!frame || frame.wreck || powerNotOnline) return null;
    if (
      frame.weapons_free === false &&
      Math.abs(frame.speed_kph) < 1 &&
      (frame.ecm === null || frame.ecm === "off")
    ) {
      return "ambush";
    }
    if (
      frame.armed !== false &&
      frame.weapons.length > 0 &&
      !isAllWeaponsDry() &&
      frame.weapons_free === true &&
      (frame.ecm === null || frame.ecm === "on")
    ) {
      return "assault";
    }
    return null;
  });
  const shipSimLeaderBadge = $derived(formatShipSimLeaderBadge(frame?.ship_sim));
  const sectionHealthSummary = $derived(summarizeSectionHealthCounts(frame?.sections));
  const ownHullIntegrityPct = $derived(
    frame?.wreck ? 0 : computeOwnHullIntegrityPct(frame?.sections),
  );
  const incomingHullImpact = $derived(extractIncomingHullImpact(frame?.notices));
  let dismissedDebriefMatch = $state<number | null>(null);
  let dismissedDebriefFallback = $state(false);
  let debriefCopiedMatch = $state<number | null>(null);
  let debriefCopiedFallback = $state(false);
  let controlsHelpOpen = $state(false);
  $effect(() => {
    if (!frame?.wreck) {
      dismissedDebriefFallback = false;
    }
  });
  const matchKills = $derived(app.cockpit.matchKills ?? 0);
  const matchHits = $derived(app.cockpit.matchHits ?? 0);
  const matchMisses = $derived(app.cockpit.matchMisses ?? 0);
  const matchShots = $derived(matchHits + matchMisses);
  const matchAccuracyPct = $derived(
    matchShots > 0 ? Math.round((matchHits * 100) / matchShots) : 0,
  );
  const showWreckDebrief = $derived(
    frame !== null &&
      frame.wreck &&
      (frame.match !== null && frame.match > 0
        ? frame.match !== dismissedDebriefMatch
        : !dismissedDebriefFallback),
  );
  const debriefCopied = $derived(
    frame !== null &&
      ((frame.match !== null && debriefCopiedMatch === frame.match) ||
        (frame.match === null && debriefCopiedFallback)),
  );

  function copyGroundDebrief(): void {
    if (!frame) return;
    const summary = formatGroundWreckDebriefSummary({
      matchId: frame.match,
      mode: frame.mode,
      kills: matchKills,
      hits: matchHits,
      misses: matchMisses,
      elapsedSec: frame.t_ms !== null ? frame.t_ms / 1000 : null,
      heat: frame.heat,
    });
    if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
      void navigator.clipboard.writeText(summary).catch(() => {});
    }
    if (frame.match !== null) {
      debriefCopiedMatch = frame.match;
    } else {
      debriefCopiedFallback = true;
    }
  }

  function runAlertCommands(commands?: string[]): void {
    if (!commands || frame?.wreck) return;
    for (const cmd of commands) {
      app.helm(cmd);
    }
  }

  function steerHeading(deg: number): void {
    if (steeringBlocked) return;
    const norm = ((Math.round(deg) % 360) + 360) % 360;
    app.helm(`HEADING ${norm} QUIET`);
  }

  const squadSupportTarget = $derived(
    lockedTargetFriendly && lockedDossier && !lockedDossier.readsDead
      ? lockedDossier.designator
      : (frame?.callsign ?? null),
  );
  const squadAdvanceSpot = $derived(
    resolveSquadAdvanceSpot(frame?.objective?.letter, ground?.spots),
  );

  function issueSquadOrder(
    objective: "ENGAGE" | "ADVANCE" | "HOLD" | "WITHDRAW" | "SCREEN" | "SUPPORT" | "RELEASE",
    arg?: string | number | null,
  ): void {
    if (frame?.wreck) return;
    app.helm(formatSquadOrderCommand(frame?.detachment?.all_order_prefill, objective, arg));
  }

  function clearAllStandingRules(): void {
    if (!frame || frame.wreck) return;
    for (const rule of frame.rules) {
      app.helm(`MIND RULE ${rule.slot} OFF`);
    }
  }

  function setHullPosture(posture: "return" | "guard" | "hold"): void {
    // Review B-141: Server `posture::order` does not gate `MIND POSTURE` on mind ROM/class.
    if (!frame || frame.wreck) return;
    app.helm(`MIND POSTURE ${posture}`);
  }

  function toggleWeaponArm(weapon: CockpitWeapon): void {
    if (!frame || frame.wreck) return;
    if (weapon.armed) {
      app.helm(`MIND RULE ${weapon.armed.slot} OFF`);
    } else {
      if (powerNotOnline) return;
      if (frame?.weapons_free === false) {
        app.helm("FIRE FREE");
      }
      const oddsPct = Math.max(10, compactOddsFloorPct, fireRuleOdds);
      app.helm(`FIRE ${weapon.id} WHEN odds >= ${oddsPct}`);
    }
  }

  function faceLockedTarget(): void {
    if (!lockedDossier || steeringBlocked) return;
    app.helm(`HEADING ${lockedDossier.bearingDeg} QUIET`);
  }

  function squadEngageLocked(): void {
    if (!lockedDossier || frame?.wreck || lockedDossier.readsDead || lockedTargetNonHostile) return;
    const prefix = frame?.detachment?.all_order_prefill || "ORDER ALL ";
    app.helm(`${prefix}ENGAGE ${lockedDossier.designator}`);
  }

  const combatActionBarFocus = $derived.by((): { text: string; tone: "default" | "ready" | "warn" | "quest" | "danger" } => {
    if (!frame) return { text: "No Cockpit Signal", tone: "default" };
    if (frame.wreck) return { text: "Hull Wrecked · [8] Exit Pod", tone: "danger" };
    if (powerNotOnline) {
      return {
        text: powerStarting ? "Reactor Starting..." : "Reactor Cold · Click Startup",
        tone: "warn",
      };
    }
    const hostiles = listLiveHostileContacts(frame.contacts);
    if (frame.lock_designator) {
      if (lockedDossier?.readsDead) {
        return { text: `Lock: ${frame.lock_designator} [Wreck] · [Tab] Next`, tone: "warn" };
      }
      if (lockedTargetFriendly) {
        return { text: `Lock: ${frame.lock_designator} [Friendly] · [Tab] Next`, tone: "warn" };
      }
      if (lockedTargetNeutral) {
        return { text: `Lock: ${frame.lock_designator} [Neutral] · [Tab] Next`, tone: "warn" };
      }
      const idx = getLockedHostileIndex(frame.contacts, frame.lock_designator);
      const idxStr = idx && idx.total > 1 ? ` (${idx.index}/${idx.total})` : "";
      const rangeStr = frame.lock_range_m != null ? ` · ${frame.lock_range_m}m` : "";
      const unarmedFocus = frame.weapons.length === 0;
      const allDryFocus =
        frame.weapons.length > 0 &&
        frame.weapons.every((w) => w.rounds_max > 0 && w.rounds <= 0);
      if (unarmedFocus) {
        return { text: `Lock: ${frame.lock_designator}${idxStr}${rangeStr} · Unarmed`, tone: "warn" };
      }
      if (allDryFocus) {
        return { text: `Lock: ${frame.lock_designator}${idxStr}${rangeStr} · No Ammo`, tone: "warn" };
      }
      const pctStr = frame.lock_percent != null ? ` · ${frame.lock_percent}%` : "";
      return { text: `Lock: ${frame.lock_designator}${idxStr}${rangeStr}${pctStr}`, tone: "danger" };
    }
    if (hostiles.length > 0) {
      return { text: `${hostiles.length} Hostile(s) · [Tab] Cycle / [3] Lock`, tone: "warn" };
    }
    if (frame.contacts.length > 0) {
      return { text: `${frame.contacts.length} Contact(s) · None hostile`, tone: "default" };
    }
    return { text: "Scope Clear · Press [4] Scan", tone: "default" };
  });

  // Wave 191 + 203 + 209: Unified WoW-style bottom Ground Combat numbered action bar with live weapon cooldowns, heat sweep, & hostile cycle lock
  const combatActionSlots = $derived.by((): ContextActionSlot[] => {
    if (frame === null) return [];
    const weaponsFree = frame.weapons_free !== false;
    const isWeaponDry = (w: { rounds: number; rounds_max: number }): boolean =>
      w.rounds_max > 0 && w.rounds <= 0;
    const readyCount = frame.weapons.filter((w) => w.ready && !isWeaponDry(w)).length;
    const allWeaponsDry =
      frame.weapons.length > 0 && frame.weapons.every((w) => isWeaponDry(w));
    const activeWpn =
      frame.weapons.find((w) => w.ready && !isWeaponDry(w)) ??
      frame.weapons
        .filter((w) => !isWeaponDry(w) && w.ready_in_ms > 0)
        .sort((a, b) => a.ready_in_ms - b.ready_in_ms)[0] ??
      frame.weapons.find((w) => !isWeaponDry(w)) ??
      frame.weapons[0] ??
      null;
    const primaryBadge = activeWpn
      ? activeWpn.ready && !isWeaponDry(activeWpn)
        ? "Ready"
        : `${Math.max(1, Math.ceil(activeWpn.ready_in_ms / 1000))}s`
      : undefined;
    const primaryCooldown =
      activeWpn && !activeWpn.ready && !isWeaponDry(activeWpn)
        ? Math.min(1, activeWpn.ready_in_ms / 10_000)
        : 0;
    const heatFrac =
      frame.heat && frame.heat.max > 0 ? Math.min(1, frame.heat.heat / frame.heat.max) : 0;
    const hostiles = listLiveHostileContacts(frame.contacts);
    const lockIdx = getLockedHostileIndex(frame.contacts, frame.lock_designator);
    const targetWrecked = lockedDossier?.readsDead === true;
    const targetNonFireable = targetWrecked || lockedTargetFriendly;
    const candNextHostile =
      frame.lock_designator && hostiles.length > 0
        ? pickNextHostileDesignator(frame.contacts, frame.lock_designator, 1)
        : null;
    const nextHostile =
      candNextHostile && candNextHostile.designator !== frame.lock_designator
        ? candNextHostile
        : null;
    // B-451: `LOCK nearest` is only the word of a standing rule, so the order names the contact.
    const lockPick =
      nextHostile ??
      (frame.lock_designator || hostiles.length === 0
        ? null
        : hostiles.reduce((a, b) => (b.range_m < a.range_m ? b : a)));
    let hasDryWeapon = false;
    let bestLoadedLockPct: number | null = null;
    for (const w of frame.weapons) {
      const dry = w.rounds_max != null && w.rounds_max > 0 && (w.rounds ?? 0) <= 0;
      if (dry) {
        hasDryWeapon = true;
      } else if (
        w.percent != null &&
        (bestLoadedLockPct === null || w.percent > bestLoadedLockPct)
      ) {
        bestLoadedLockPct = w.percent;
      }
    }
    const unarmedHull = frame.weapons.length === 0;
    const displayLockPct =
      unarmedHull || allWeaponsDry || powerNotOnline
        ? null
        : hasDryWeapon && bestLoadedLockPct !== null
          ? bestLoadedLockPct
          : (frame.lock_percent ?? bestLoadedLockPct);
    const lockBadge = frame.lock_designator
      ? targetWrecked
        ? nextHostile
          ? `Next ${nextHostile.designator}`
          : "Wreck"
        : lockedTargetFriendly
          ? nextHostile
            ? `Next ${nextHostile.designator}`
            : "Ally"
          : lockedTargetNeutral
            ? nextHostile
              ? `Next ${nextHostile.designator}`
              : "Neutral"
            : lockIdx && lockIdx.total > 1
            ? displayLockPct != null
              ? `${lockIdx.index}/${lockIdx.total} · ${displayLockPct}%`
              : `${lockIdx.index}/${lockIdx.total}`
            : displayLockPct != null
              ? `${displayLockPct}%`
              : "Locked"
      : hostiles.length > 0
        ? `${hostiles.length} Hostiles`
        : undefined;
    const zeroReady = frame.weapons.length > 0 && readyCount === 0;
    return [
      {
        id: "combat.fire",
        label: "Fire Main",
        title: frame.wreck
          ? "Vehicle destroyed"
          : powerNotOnline
            ? powerStarting
              ? "Reactor starting"
              : "Reactor offline — click Startup"
            : lockedTargetFriendly
              ? "Friendly target locked — fire blocked"
              : lockedTargetNeutral
                ? "Neutral target locked: fire"
                : unarmedHull
                  ? "No weapons mounted"
                  : "fire",
        tone: "danger",
        disabled: frame.wreck || powerNotOnline || targetNonFireable || unarmedHull || zeroReady,
        badge: frame.wreck
          ? "Wreck"
          : powerNotOnline
            ? powerStarting
              ? "Starting"
              : "Cold"
            : targetWrecked
              ? "Wreck"
              : lockedTargetFriendly
                ? "Ally"
                : lockedTargetNeutral
                  ? "Neutral"
                  : unarmedHull
                    ? "Unarmed"
                    : allWeaponsDry
                      ? "Dry"
                      : primaryBadge,
        cooldownFrac: frame.wreck ? 0 : primaryCooldown,
        onTrigger: () => app.focusComposer("fire"),
      },
      {
        id: "combat.volley",
        label: "Fire All",
        title: frame.wreck
          ? "Vehicle destroyed"
          : powerNotOnline
            ? powerStarting
              ? "Reactor starting"
              : "Reactor offline — click Startup"
            : lockedTargetFriendly
              ? "Friendly target locked — volley blocked"
              : lockedTargetNeutral
                ? "Neutral target locked: fire all"
                : unarmedHull
                  ? "No weapons mounted"
                  : "fire all",
        tone: "danger",
        disabled: frame.wreck || powerNotOnline || targetNonFireable || unarmedHull || zeroReady,
        badge: frame.wreck
          ? "Wreck"
          : powerNotOnline
            ? powerStarting
              ? "Starting"
              : "Cold"
            : targetWrecked
              ? "Wreck"
              : lockedTargetFriendly
                ? "Ally"
                : lockedTargetNeutral
                  ? "Neutral"
                  : unarmedHull
                    ? "Unarmed"
                    : allWeaponsDry
                      ? "Dry"
                      : frame.weapons.length > 0
                        ? `${readyCount}/${frame.weapons.length}`
                        : undefined,
        onTrigger: () => app.focusComposer("fire all"),
      },
      {
        id: "combat.lock",
        label: nextHostile ? "Cycle Lock" : "Lock Nearest",
        title: frame.wreck
          ? "Vehicle destroyed"
          : lockPick
            ? `lock ${lockPick.designator}`
            : frame.lock_designator
              ? "No other hostile contact to lock"
              : "No hostile contact to lock",
        tone: "quest",
        disabled: frame.wreck || lockPick === null,
        badge: frame.wreck ? "Wreck" : lockBadge,
        onTrigger: () => {
          if (lockPick) app.focusComposer(`lock ${lockPick.designator}`);
        },
      },
      {
        id: "combat.scan",
        label: "Sensor Sweep",
        title: frame.wreck ? "Vehicle destroyed" : "scan",
        disabled: frame.wreck,
        onTrigger: () => app.focusComposer("scan"),
      },
      {
        id: "combat.emcon",
        label: "ECM / EMCON",
        title: frame.wreck
          ? "Vehicle destroyed"
          : frame.ecm === null
            ? "No ECM pod mounted"
            : powerNotOnline
              ? powerStarting
                ? "Reactor starting"
                : "Reactor offline — startup required"
              : frame.ecm === "on"
                ? "emcon off"
                : "emcon on",
        disabled: frame.wreck || powerNotOnline || frame.ecm === null,
        badge: frame.wreck
          ? "Offline"
          : frame.ecm === null
            ? "No ECM"
            : powerNotOnline
              ? powerStarting
                ? "Boot"
                : "Cold"
              : frame.ecm === "on"
                ? "Active"
                : "Standby",
        onTrigger: () => {
          if (!frame.wreck && !powerNotOnline && frame.ecm !== null) {
            app.focusComposer(frame.ecm === "on" ? "emcon off" : "emcon on");
          }
        },
      },
      {
        id: "combat.gate",
        label: weaponsFree ? "Weapons Hold" : "Weapons Free",
        title: frame.wreck
          ? "Vehicle destroyed"
          : powerNotOnline
            ? powerStarting
              ? "Reactor starting"
              : "Reactor offline — startup required"
            : unarmedHull
              ? "No weapons mounted"
              : allWeaponsDry
                ? "All weapons out of ammo"
                : weaponsFree
                  ? "fire hold"
                  : "fire free",
        tone: frame.wreck || frame.heat?.overheated ? "danger" : "warn",
        disabled: frame.wreck || powerNotOnline || unarmedHull || allWeaponsDry,
        badge: frame.wreck
          ? "Offline"
          : powerNotOnline
            ? powerStarting
              ? "Boot"
              : "Cold"
            : unarmedHull
              ? "Unarmed"
              : allWeaponsDry
                ? "Dry"
                : frame.heat?.overheated
                  ? "Hot"
                  : weaponsFree
                    ? "Free"
                    : "Hold",
        cooldownFrac: frame.wreck || powerNotOnline || unarmedHull || allWeaponsDry ? 0 : heatFrac,
        onTrigger: () => {
          if (!frame.wreck && !powerNotOnline && !unarmedHull && !allWeaponsDry) {
            app.focusComposer(weaponsFree ? "fire hold" : "fire free");
          }
        },
      },
      {
        id: "combat.stop",
        label: "All Stop",
        title: frame.wreck
          ? "Vehicle destroyed"
          : frame.immobile
            ? "Vehicle immobilized"
            : powerNotOnline
              ? powerStarting
                ? "Reactor starting"
                : "Reactor offline — startup required"
              : "speed 0",
        disabled: motionBlocked,
        onTrigger: () => app.focusComposer("speed 0"),
      },
      {
        id: "combat.exit",
        label: "Exit Pod",
        title: "exit",
        onTrigger: () => app.focusComposer("exit"),
      },
    ];
  });

  /** The drawn size of one cell: big enough to see, small enough that a 256
   * cell window still fits a phone. */
  const CANVAS_MAX = 560;
  const cellPx = $derived(
    win === null ? 0 : Math.max(2, Math.min(12, Math.floor(CANVAS_MAX / Math.max(win.w, win.h, 1)))),
  );

  // **The terrain cache** (16b cut B.2, `T-33`). The ground is painted once
  // per WINDOW into an offscreen canvas and every frame copies it with one
  // `drawImage` before the markers go on top; before this, every keyframe —
  // up to two a second while a fight is on — repainted every cell, 6,144
  // `fillRect`s for the fixture's ground and 65,536 at 256 cells of a full
  // arena. The cache is keyed on the window (`terrainCacheKey`: its corner,
  // its size and the cell size in pixels) and on the map OBJECT, compared by
  // identity — a new map is new ground — and NEVER on the frame: a contact
  // that moves, a notice, a new heading repaint the markers and nothing else.
  // Plain `let`s, not `$state`: the effect writes them, and must not re-run
  // because it did.
  let terrainCanvas: HTMLCanvasElement | null = null;
  let terrainKey = "";
  let terrainGround: ArenaMap | null = null;

  function zoom(delta: number): void {
    const at = COCKPIT_ZOOM_CELLS.indexOf(cells);
    const next = COCKPIT_ZOOM_CELLS[Math.min(COCKPIT_ZOOM_CELLS.length - 1, Math.max(0, at + delta))];
    if (next !== undefined) {
      cells = next;
    }
  }

  /** Prefill the composer with an order; the player presses Enter. */
  function prefill(line: string): void {
    app.focusComposer(line);
  }

  // -- speed drag slider, auto-target, and weapons-free rule controls --------

  const maxKph = $derived(frame?.max_speed_kph ?? DEFAULT_MAX_SPEED_KPH);
  const reverseKph = $derived(Math.abs(frame?.reverse_kph ?? DEFAULT_REVERSE_KPH));
  const speedPresets = $derived(computeSpeedPresets(maxKph, reverseKph));
  let sliderKph = $state<number | null>(null);
  const currentSliderKph = $derived(sliderKph ?? frame?.speed_kph ?? 0);
  const groundThrottleGauge = $derived(
    frame === null
      ? null
      : evaluateGroundThrottleGauge(
          frame.speed_kph,
          maxKph,
          reverseKph,
          frame.immobile,
          frame.wreck,
          frame.power,
        ),
  );

  function applySpeedPreset(kph: number): void {
    if (motionBlocked) return;
    const clamped = Math.max(-reverseKph, Math.min(maxKph, Math.round(kph)));
    sliderKph = clamped;
    app.helm(speedLine(clamped));
  }

  $effect(() => {
    const f = frame;
    if (!f) {
      sliderKph = null;
      return;
    }
    if (sliderKph !== null && f.speed_kph === sliderKph) {
      sliderKph = null;
    }
  });

  function onSpeedSlider(ev: Event): void {
    if (motionBlocked) return;
    const raw = Number((ev.currentTarget as HTMLInputElement).value);
    if (!Number.isFinite(raw)) return;
    const clamped = Math.max(-reverseKph, Math.min(maxKph, Math.round(raw)));
    sliderKph = clamped;
    app.helm(speedLine(clamped));
  }

  function stopSpeed(): void {
    if (motionBlocked) return;
    sliderKph = 0;
    app.helm(speedLine(0));
  }

  // The standing rules' two buttons follow the frame, as the picture's keys do
  // (`PictureView`): when what the frame shows changes (a rule armed or
  // removed from the terminal) the button follows it, and it is otherwise left
  // as the last press set it, so an arming still in flight is not shown as
  // undone. A disarm removes the slots the frame names, never a guessed one.
  let autoTargetArmed = $state(false);
  let lockRuleSlot: number | null = null;
  let frameShowsLockRule = false;

  let fireRuleWeapon = $state("ALL");
  let fireRuleOdds = $state(60);
  const effectiveFireRuleOdds = $derived(Math.max(10, compactOddsFloorPct, fireRuleOdds));
  let fireRuleArmed = $state(false);
  let fireRuleSlots: number[] = [];
  let frameShowsFireRule = false;

  $effect(() => {
    const f = frame;
    untrack(() => {
      if (!f) {
        autoTargetArmed = false;
        fireRuleArmed = false;
        lockRuleSlot = null;
        fireRuleSlots = [];
        frameShowsLockRule = false;
        frameShowsFireRule = false;
        return;
      }
      lockRuleSlot = f.rules.find((r) => r.action === "lock")?.slot ?? null;
      fireRuleSlots = f.rules.filter((r) => r.action === "fire").map((r) => r.slot);
      if ((lockRuleSlot !== null) !== frameShowsLockRule) {
        frameShowsLockRule = lockRuleSlot !== null;
        autoTargetArmed = frameShowsLockRule;
      }
      if (fireRuleSlots.length > 0 !== frameShowsFireRule) {
        frameShowsFireRule = fireRuleSlots.length > 0;
        fireRuleArmed = frameShowsFireRule;
      }
      if (fireRuleWeapon !== "ALL" && !f.weapons.some((w) => w.id === fireRuleWeapon)) {
        fireRuleWeapon = "ALL";
      }
      const floor = computeCompactOddsFloorPct(f.odds_floor_permille);
      if (floor > 0 && fireRuleOdds < floor) {
        fireRuleOdds = floor;
      }
    });
  });

  /** Arm the lock rule, or remove the slot the frame shows holding it; with
   * none shown (an arming still in flight) there is no slot to name. */
  function toggleAutoTarget(): void {
    if (frame?.wreck) return;
    if (autoTargetArmed) {
      autoTargetArmed = false;
      const slot = lockRuleSlot;
      lockRuleSlot = null;
      if (slot !== null) app.helm(`MIND RULE ${slot} OFF`);
    } else {
      autoTargetArmed = true;
      app.helm("LOCK nearest WHEN nolock");
    }
  }

  function setFireRuleOdds(pct: number): void {
    if (Number.isFinite(pct)) {
      fireRuleOdds = Math.max(10, compactOddsFloorPct, Math.min(100, Math.round(pct)));
    }
  }

  function sendFireRule(): void {
    setFireRuleOdds(fireRuleOdds);
    app.helm(`FIRE ${fireRuleWeapon} WHEN odds >= ${fireRuleOdds}`);
  }

  function isAllWeaponsDry(): boolean {
    return weaponsReadiness !== null && weaponsReadiness.total > 0 && weaponsReadiness.dry === weaponsReadiness.total;
  }

  function isFireRuleArmingBlocked(): boolean {
    return (
      !fireRuleArmed &&
      (powerNotOnline ||
        isAllWeaponsDry() ||
        (frame !== null && (frame.armed === false || frame.weapons.length === 0)))
    );
  }

  // B-450: these choose the rule's values and never give the order to open fire. An armed rule is
  // sent again with its new value, once a drag ends; an unarmed one waits for the toggle.
  function onFireWeaponChange(ev: Event): void {
    if (frame?.wreck || isFireRuleArmingBlocked()) return;
    fireRuleWeapon = (ev.currentTarget as HTMLSelectElement).value || "ALL";
    if (fireRuleArmed) sendFireRule();
  }

  function onFireOddsInput(ev: Event): void {
    if (frame?.wreck || isFireRuleArmingBlocked()) return;
    setFireRuleOdds(Number((ev.currentTarget as HTMLInputElement).value));
  }

  function onFireOddsChange(ev: Event): void {
    onFireOddsInput(ev);
    if (fireRuleArmed && !frame?.wreck) sendFireRule();
  }

  function applyFireOddsPreset(pct: number): void {
    if (frame?.wreck || pct < compactOddsFloorPct || isFireRuleArmingBlocked()) return;
    setFireRuleOdds(pct);
    if (fireRuleArmed) sendFireRule();
  }

  /** Arm the fire rule, or remove the slots the frame shows holding fire
   * rules (and no hold rule with them); with none shown (an arming still in
   * flight), the one disarm that reaches a rule not yet given a slot. */
  function toggleFireRule(): void {
    if (frame?.wreck || isFireRuleArmingBlocked()) return;
    if (fireRuleArmed) {
      fireRuleArmed = false;
      const slots = fireRuleSlots;
      fireRuleSlots = [];
      if (slots.length === 0) app.helm(`FIRE ${fireRuleWeapon} OFF`);
      for (const slot of slots) app.helm(`MIND RULE ${slot} OFF`);
    } else {
      fireRuleArmed = true;
      if (frame?.weapons_free === false) app.helm("FIRE FREE");
      sendFireRule();
    }
  }

  function weaponForLine(line: string): CockpitWeapon | null {
    if (!frame) return null;
    return frame.weapons.find((w) => line === w.id || line.startsWith(`${w.id}  `)) ?? null;
  }

  function legendParts(
    legend: string,
    w: ComposedWindow | null,
  ): { text: string; cmd: string | null; kind: "spot" | "contact" | "plain" }[] {
    if (!legend) return [];
    return legend.split("  ").map((part) => {
      const marker = w?.markers.find((m) => `${m.glyph} ${m.designator}` === part);
      if (marker?.kind === "spot") {
        return { text: part, cmd: `DRIVE ${marker.glyph}`, kind: "spot" };
      }
      if (
        marker &&
        marker.kind !== "you" &&
        marker.kind !== "campaign" &&
        marker.kind !== "wreck" &&
        marker.kind !== "friendly"
      ) {
        return { text: part, cmd: `LOCK ${marker.designator}`, kind: "contact" };
      }
      return { text: part, cmd: null, kind: "plain" };
    });
  }

  function formatSimClock(totalSec: number): string {
    const s = Math.max(0, Math.floor(totalSec));
    const m = Math.floor(s / 60);
    const rem = s % 60;
    return `${String(m).padStart(2, "0")}:${String(rem).padStart(2, "0")}`;
  }

  function formatCompactEta(totalSec: number): string {
    const s = Math.max(0, Math.floor(totalSec));
    const h = Math.floor(s / 3600);
    const m = Math.floor((s % 3600) / 60);
    const rem = s % 60;
    if (h > 0) return `${h}h ${String(m).padStart(2, "0")}m`;
    if (m > 0) return `${m}m ${String(rem).padStart(2, "0")}s`;
    return `${rem}s`;
  }

  /** Clicking a contact marker on the arena window locks that contact. */
  function onMapClick(ev: MouseEvent): void {
    if (frame?.wreck) return;
    const w = win;
    const c = canvas;
    const px = cellPx;
    if (!w || !c || px <= 0) return;
    const rect = c.getBoundingClientRect();
    const scaleX = rect.width > 0 ? c.width / rect.width : 1;
    const scaleY = rect.height > 0 ? c.height / rect.height : 1;
    const mx = (ev.clientX - rect.left) * scaleX;
    const my = (ev.clientY - rect.top) * scaleY;
    const maxDist = Math.max(8, px * 1.8);
    let best: Marker | null = null;
    let bestDistSq = maxDist * maxDist;
    for (const marker of w.markers) {
      // Doc 32 cut CF.4 (Q-CF-50): click-to-lock is the field layer's alone.
      if (
        marker.kind === "you" ||
        marker.kind === "spot" ||
        marker.kind === "campaign" ||
        marker.kind === "wreck" ||
        marker.kind === "friendly"
      )
        continue;
      const contactRec = frame?.contacts.find(
        (ct) => ct.designator.toUpperCase() === marker.designator.toUpperCase(),
      );
      if (
        contactRec &&
        (contactRec.reads_dead === true ||
          isFriendlyGroundContact(contactRec) ||
          isNeutralGroundContact(contactRec))
      ) {
        continue;
      }
      const cx = marker.x * px + px / 2;
      const cy = (w.h - 1 - marker.y) * px + px / 2;
      const d2 = (mx - cx) * (mx - cx) + (my - cy) * (my - cy);
      if (d2 <= bestDistSq) {
        bestDistSq = d2;
        best = marker;
      }
    }
    if (best !== null) {
      app.helm(`LOCK ${best.designator}`);
    }
  }

  /** Double-clicking a cell on the arena window drives to that arena coordinate. */
  function onMapDblClick(ev: MouseEvent): void {
    if (motionBlocked) return;
    const w = win;
    const c = canvas;
    const px = cellPx;
    if (!w || !c || px <= 0) return;
    const rect = c.getBoundingClientRect();
    const scaleX = rect.width > 0 ? c.width / rect.width : 1;
    const scaleY = rect.height > 0 ? c.height / rect.height : 1;
    const mx = (ev.clientX - rect.left) * scaleX;
    const my = (ev.clientY - rect.top) * scaleY;
    const col = Math.max(0, Math.min(w.w - 1, Math.floor(mx / px)));
    const row = Math.max(0, Math.min(w.h - 1, Math.floor(my / px)));
    const cellX = w.x0 + col;
    const cellY = w.y0 + (w.h - 1 - row);
    app.helm(`DRIVE ${cellX},${cellY}`);
  }

  $effect(() => {
    const w = win;
    const c = canvas;
    const f = frame;
    const g = ground;
    if (!w || !c || !f || !g) return;
    const px = cellPx;
    c.width = w.w * px;
    c.height = w.h * px;
    const ctx = c.getContext("2d");
    if (!ctx) return;
    ctx.clearRect(0, 0, c.width, c.height);
    // The ground first, from the marker-free rows: a contact standing on a
    // wall must not repaint the wall as whatever its own glyph means. Painted
    // into the cache only when the window or the map changed (see above).
    const key = terrainCacheKey(w, px);
    if (terrainCanvas === null || key !== terrainKey || g !== terrainGround) {
      const off = terrainCanvas ?? document.createElement("canvas");
      off.width = c.width;
      off.height = c.height;
      const tctx = off.getContext("2d");
      if (!tctx) return;
      tctx.clearRect(0, 0, off.width, off.height);
      const palette = biomeTerrainColours(g.surface);
      for (let row = 0; row < w.h; row += 1) {
        const line = w.terrain[row] ?? "";
        for (let col = 0; col < w.w; col += 1) {
          const colour = palette[line.charAt(col)] ?? "transparent";
          if (colour === "transparent") continue;
          tctx.fillStyle = colour;
          tctx.fillRect(col * px, row * px, px, px);
        }
      }
      terrainCanvas = off;
      terrainKey = key;
      terrainGround = g;
    }
    ctx.drawImage(terrainCanvas, 0, 0);
    // Which labels are painted (16b cut B.1, `B-09`): a hostile and the lock at
    // every zoom, the rest from 6 px, an overlapping label skipped in frame
    // order and the lock's never — decided once, by the pure `labelPlan`.
    const labels = labelPlan(w.markers, f.lock_designator, px);
    // Under 6 px a label is a fixed 8 px font with a one-pixel halo in the
    // canvas's own background, so it reads over terrain and over other dots.
    const halo = px < 6 ? getComputedStyle(c).backgroundColor || "#000" : null;
    // 16b cut V.1: which markers own their cell, once per paint — the owner rule
    // `markerLegend` names by. A spot a later marker landed on is drawn nowhere.
    const owns = markerOwners(w.markers);
    const centre = (marker: Marker): [number, number] => [
      marker.x * px + px / 2,
      // `marker.y` counts from the SOUTH; the canvas paints north-up.
      (w.h - 1 - marker.y) * px + px / 2,
    ];
    const label = (marker: Marker, cx: number, cy: number, colour: string): void => {
      ctx.fillStyle = colour;
      ctx.textBaseline = "middle";
      if (halo !== null) {
        ctx.font = "8px ui-monospace, monospace";
        ctx.lineWidth = 2;
        ctx.strokeStyle = halo;
        ctx.strokeText(marker.designator, cx + px * 0.8, cy);
      } else {
        ctx.font = `${Math.max(8, px)}px ui-monospace, monospace`;
      }
      ctx.fillText(marker.designator, cx + px * 0.8, cy);
    };
    // Then the markers, in the order they were composed — the spots first — so
    // a later one covers an earlier one here exactly as it does in the glyph
    // rows.
    for (const [i, marker] of w.markers.entries()) {
      const [cx, cy] = centre(marker);
      const colour = MARKER_COLOURS[marker.kind];
      ctx.fillStyle = colour;
      if (marker.kind === "campaign") {
        // Doc 32 cut CF.4: the server's glyph itself, small — ground, not a unit.
        if (owns[i] !== true) continue;
        ctx.font = `${Math.max(7, Math.floor(px * 0.9))}px ui-monospace, monospace`;
        ctx.textAlign = "center";
        ctx.textBaseline = "middle";
        ctx.fillText(marker.glyph, cx, cy);
        ctx.textAlign = "start";
        continue;
      }
      if (marker.kind === "spot") {
        // A hollow square, never a dot, a wedge or a ring: ground, not a unit.
        // `strokeRect` and not a path, so the lock ring stays the one `stroke`.
        if (owns[i] !== true) continue;
        const side = Math.max(4, px * 0.9);
        ctx.lineWidth = 1;
        ctx.strokeStyle = colour;
        ctx.strokeRect(cx - side / 2, cy - side / 2, side, side);
        continue;
      }
      if (marker.kind === "you") {
        // A wedge, pointing the way the tank is pointing (0° is north).
        const r = Math.max(3, px * 0.9);
        const a = (f.heading_deg * Math.PI) / 180;
        ctx.beginPath();
        ctx.moveTo(cx + r * Math.sin(a), cy - r * Math.cos(a));
        ctx.lineTo(cx + r * 0.7 * Math.sin(a + 2.5), cy - r * 0.7 * Math.cos(a + 2.5));
        ctx.lineTo(cx + r * 0.7 * Math.sin(a - 2.5), cy - r * 0.7 * Math.cos(a - 2.5));
        ctx.closePath();
        ctx.fill();
      } else {
        ctx.beginPath();
        ctx.arc(cx, cy, Math.max(2, px * 0.45), 0, Math.PI * 2);
        ctx.fill();
        if (marker.designator === f.lock_designator) {
          ctx.lineWidth = Math.max(1, px * 0.2);
          ctx.strokeStyle = "#fff8dc";
          ctx.beginPath();
          ctx.arc(cx, cy, Math.max(4, px * 0.85), 0, Math.PI * 2);
          ctx.stroke();
        }
      }
      if (labels[i] === true) {
        label(marker, cx, cy, colour);
      }
    }
    // 16b cut V.1: the spots' names last, in authored order, under the same
    // owner gate as their squares — `labelPlan` placed them after every
    // contact, so a field's name never displaces a contact's label.
    for (const [i, marker] of w.markers.entries()) {
      if (marker.kind !== "spot" || owns[i] !== true || labels[i] !== true) continue;
      const [cx, cy] = centre(marker);
      label(marker, cx, cy, MARKER_COLOURS.spot);
    }
  });

  // Wave 209: Unified `[Tab]` / `[Shift+Tab]` hostile target cycling in Ground Combat
  function onCockpitKeyDown(ev: KeyboardEvent): void {
    if (
      frame === null ||
      frame.wreck ||
      ev.defaultPrevented ||
      ev.isComposing ||
      ev.key !== "Tab" ||
      ev.ctrlKey ||
      ev.altKey ||
      ev.metaKey
    ) {
      return;
    }
    const tgt = ev.target as HTMLElement | null;
    // Review B-36: Leave Tab to focused interactive controls (buttons, links, inputs, tabs).
    if (
      tgt &&
      (tgt.tagName === "INPUT" ||
        tgt.tagName === "TEXTAREA" ||
        tgt.tagName === "SELECT" ||
        tgt.isContentEditable ||
        isInteractiveControl(tgt))
    ) {
      return;
    }
    if (typeof document !== "undefined" && document.querySelector('[role="dialog"], .tac-backdrop') !== null) {
      return;
    }
    const next = pickNextHostileDesignator(frame.contacts, frame.lock_designator, ev.shiftKey ? -1 : 1);
    if (!next) return;
    ev.preventDefault();
    app.focusComposer(`lock ${next.designator}`);
  }
</script>

<svelte:window onkeydown={onCockpitKeyDown} />

<div class="cockpit">
  {#if frame === null || view === null}
    <p class="muted pad">{NOT_IN_A_COCKPIT}</p>
  {:else}
    {#if showWreckDebrief}
      <div class="ground-debrief-card" role="status" aria-label="post-combat wreck debrief">
        <div class="debrief-copy">
          <strong class="debrief-title"
            >Vehicle Destroyed{#if frame.match !== null} — Match {frame.match} Debrief{/if}</strong
          >
          <span class="debrief-stats">
            Kills {matchKills} · Hits {matchHits}/{matchShots}{#if matchShots > 0} ({matchAccuracyPct}%){/if}{#if frame.t_ms !== null}
              {" "}· {formatSimClock(frame.t_ms / 1000)}{/if}{#if frame.heat}
              {" "}· Heat {frame.heat.heat}/{frame.heat.max}{/if}
          </span>
        </div>
        <div class="debrief-actions">
          <button
            type="button"
            class="inline-btn"
            class:active={debriefCopied}
            aria-pressed={debriefCopied}
            aria-label="copy ground combat debrief"
            onclick={copyGroundDebrief}>{debriefCopied ? "Copied Debrief" : "Copy Debrief"}</button
          >
          <button
            type="button"
            class="inline-btn"
            title="EXIT"
            onclick={() => app.helm("EXIT")}>Exit Pod</button
          >
          <button
            type="button"
            class="inline-btn"
            onclick={() => {
              if (frame.match !== null && frame.match > 0) {
                dismissedDebriefMatch = frame.match;
              } else {
                dismissedDebriefFallback = true;
              }
            }}>Dismiss</button
          >
        </div>
      </div>
    {/if}
    {#if pendingDetachmentOrder}
      <div class="pending-order-banner" role="status" aria-label="pending detachment order alert">
        <span class="pending-order-text">{pendingDetachmentOrder.label}</span>
        <div class="pending-order-actions">
          {#if pendingDetachmentOrder.wilcoCommand}
            <button
              type="button"
              class="inline-btn ack-wilco"
              disabled={frame.wreck}
              onclick={() => app.helm(pendingDetachmentOrder.wilcoCommand!)}>Ack Wilco</button
            >
          {/if}
          {#if pendingDetachmentOrder.negativeCommand}
            <button
              type="button"
              class="inline-btn ack-decline"
              disabled={frame.wreck}
              onclick={() => app.helm(pendingDetachmentOrder.negativeCommand!)}>Decline Order</button
            >
          {/if}
        </div>
      </div>
    {/if}
    {#if activeCatchup}
      <div class="catchup-banner" role="status" aria-label="hull reclaim catch-up summary">
        <span class="catchup-text">{activeCatchup.report.summary}</span>
        <button
          type="button"
          class="inline-btn"
          onclick={() => (activeCatchup = null)}>Dismiss</button
        >
      </div>
    {/if}
    {#if frame.ship_sim}
      {@const ssim = frame.ship_sim}
      <div class="ship-sim-banner" aria-label="onboard ship simulator telemetry">
        <div class="ship-sim-left">
          {#if ssim.active_drill}
            <span class="ship-sim-tag">DRILL</span>
            <strong>{ssim.drill_title ?? ssim.active_drill}</strong>
            {#if frame.t_ms !== null}
              <span class="ship-sim-meta">{formatSimClock(frame.t_ms / 1000)}{ssim.target_s ? ` / PAR ${formatSimClock(ssim.target_s)}` : ""}</span>
            {/if}
            {#if ssim.my_best_score !== null && ssim.my_best_rank !== null}
              <span class="ship-sim-pb">PB #{ssim.my_best_rank} ({ssim.my_best_score}){#if ssim.my_best_medal && ssim.my_best_medal !== "None"}{" "}· {ssim.my_best_medal}{/if}</span>
            {/if}
            {#if shipSimLeaderBadge}
              <span class="ship-sim-meta" aria-label="drill leaderboard leader">{shipSimLeaderBadge}</span>
            {/if}
            {#if ssim.pace_target_label && ssim.pace_target_s && frame.t_ms !== null}
              {@const paceDeltaS = Math.trunc(ssim.pace_target_s - frame.t_ms / 1000)}
              <span class="ship-sim-pace" class:behind={paceDeltaS < 0} data-ship-sim-pace>
                Pace {paceDeltaS >= 0 ? `+${paceDeltaS}s` : `${paceDeltaS}s`} vs {ssim.pace_target_label} {formatSimClock(ssim.pace_target_s)}
              </span>
            {/if}
          {:else}
            <span class="ship-sim-tag">ONBOARD SIM</span>
            <strong>{ssim.hull_name}</strong>
            <span class="ship-sim-meta">{ssim.rig_name}</span>
          {/if}
        </div>
        <div class="ship-sim-right">
          {#if !ssim.docked && ssim.voyage_dest}
            <span>
              TRANSIT → <strong>{ssim.voyage_dest}</strong>
              {#if ssim.voyage_pct !== null} ({ssim.voyage_pct}%){/if}
              {#if ssim.voyage_eta_s !== null && ssim.voyage_eta_s > 0} · ETA {formatCompactEta(ssim.voyage_eta_s)}{/if}
              {#if ssim.relay_delay_s > 0} · +{ssim.relay_delay_s}s lag{/if}
            </span>
          {:else if !ssim.docked}
            <span>{ssim.hull_name} UNDER WAY{ssim.relay_delay_s > 0 ? ` · +${ssim.relay_delay_s}s lag` : ""}</span>
          {:else}
            <span class="ship-sim-docked">{ssim.hull_name} DOCKED · PORT RELAY LIVE</span>
          {/if}
        </div>
      </div>
    {/if}
    {#if groundCompass}
      <div class="ground-compass-tape" aria-label="ground heading compass tape">
        <span class="compass-hdg-pill">
          {String(groundCompass.headingDeg).padStart(3, "0")}° {groundCompass.headingWord}
        </span>
        <div class="compass-track" aria-hidden="true">
          <span class="compass-center-notch"></span>
          {#each groundCompass.ticks as tk (tk.label)}
            <span
              class="compass-tick"
              class:cardinal={tk.cardinal}
              style="left: {tk.leftPct}%">{tk.label}</span
            >
          {/each}
          {#if groundCompass.objectiveMarker}
            <span
              class="compass-pip objective"
              class:clamped={groundCompass.objectiveMarker.clamped}
              style="left: {groundCompass.objectiveMarker.leftPct}%"
              aria-label="compass objective marker"
              title={`Objective ${groundCompass.objectiveMarker.bearingDeg}°`}
            >◆</span>
          {/if}
          {#if groundCompass.lockedMarker}
            <span
              class="compass-pip locked"
              class:clamped={groundCompass.lockedMarker.clamped}
              style="left: {groundCompass.lockedMarker.leftPct}%"
              aria-label="compass locked target marker"
              title={`Locked target ${groundCompass.lockedMarker.bearingDeg}°`}
            >▼</span>
          {/if}
        </div>
      </div>
    {/if}
    <!-- Doc 21 cut G.3c: the first-person picture top-left, the arena map and contacts stacked beside it. -->
    <div class="top-deck">
      <PictureView
        {app}
        headingDeg={frame.heading_deg}
        {frame}
        {prefill}
        {mayFire}
        combatTally={matchKills > 0 || matchShots > 0 ? `${matchKills}K · ${matchHits}/${matchShots}H` : null}
        terrainCover={terrainTactics.selfTerrain ? terrainTactics.selfTerrain.name : null}
        targetTerrainCover={!lockedDossier?.readsDead &&
        !lockedTargetNonHostile &&
        terrainTactics.targetTerrain &&
        terrainTactics.targetTerrain.coverTone !== "open"
          ? terrainTactics.targetTerrain.name
          : null}
        forceBalance={groundForceBalance
          ? {
              text: `${groundForceBalance.ownSide}v${groundForceBalance.hostileSide}`,
              tone:
                groundForceBalance.tone === "advantage"
                  ? "ok"
                  : groundForceBalance.tone === "danger"
                    ? "danger"
                    : "even",
            }
          : null}
      />
      <div class="side-column">
        <section class="mapbox" aria-label="arena map">
          <header>
            <strong>{view.heading}</strong>
            <span class="grow"></span>
            {#if sensorForceTally && sensorForceTally.unknown > 0}
              <span class="map-hdr-pill unid" aria-label="map unidentified contacts"
                >{sensorForceTally.unknown} Unid</span
              >
            {/if}
            {#if frame.lock_designator}
              <span
                class="map-hdr-pill lock"
                class:wreck={lockedDossier?.readsDead === true}
                data-relation={lockedDossier?.readsDead
                  ? "wreck"
                  : lockedTargetFriendly
                    ? "friendly"
                    : lockedTargetNeutral
                      ? "neutral"
                      : "hostile"}
                aria-label="map locked target"
                >Lock {frame.lock_designator}{#if lockedDossier?.readsDead}{" "}[Wreck]{:else if lockedTargetFriendly}{" "}[Ally]{:else if lockedTargetNeutral}{" "}[Neutral]{/if}</span
              >
            {/if}
            <span class="dim">{cells} cells</span>
            <!-- 16b cut B.1 (`B-60`): only the glyphs moved. The labels and the
                 handlers were always true — fewer cells IS zooming in — but the
                 button that zooms in wore a minus sign. -->
            <button
              type="button"
              class="zoom"
              aria-label="zoom in"
              disabled={COCKPIT_ZOOM_CELLS.indexOf(cells) <= 0}
              onclick={() => zoom(-1)}>+</button
            >
            <button
              type="button"
              class="zoom"
              aria-label="zoom out"
              disabled={COCKPIT_ZOOM_CELLS.indexOf(cells) >= COCKPIT_ZOOM_CELLS.length - 1}
              onclick={() => zoom(1)}>−</button
            >
          </header>
          {#if win === null}
            <p class="muted">{WAITING_FOR_THE_MAP}</p>
          {:else}
            <div class="canvas-wrap">
              <canvas
                bind:this={canvas}
                aria-label="arena window"
                style="max-width: min(100%, {win.w * cellPx}px); max-height: 240px; aspect-ratio: {win.w} / {win.h}"
                onclick={onMapClick}
                ondblclick={onMapDblClick}
              ></canvas>
            </div>
            {#if view.legend.length > 0}
              <p class="legendline">{#each legendParts(view.legend, win) as item, idx (idx)}{@const legendContact =
                  item.kind === "contact" && item.cmd !== null
                    ? frame.contacts.find(
                        (ct) => ct.designator.toUpperCase() === item.cmd!.slice(5).toUpperCase(),
                      )
                    : undefined}{@const legendContactBlocked =
                  legendContact !== undefined &&
                  (legendContact.reads_dead === true ||
                    isFriendlyGroundContact(legendContact) ||
                    isNeutralGroundContact(legendContact))}{@const isLegendActive =
                  item.cmd !== null &&
                  ((item.kind === "spot" &&
                    isMotorDriveLive &&
                    frame.motor?.goal?.trim().toUpperCase() === item.cmd.slice(6).toUpperCase()) ||
                    (item.kind === "contact" &&
                      !frame.wreck &&
                      Boolean(frame.lock_designator) &&
                      frame.lock_designator!.toUpperCase() === item.cmd.slice(5).toUpperCase()))}{#if idx > 0}{"  "}{/if}{#if item.cmd}<button
                      type="button"
                      class="legend-btn"
                      class:active={isLegendActive}
                      aria-pressed={isLegendActive}
                      data-kind={item.kind}
                      disabled={frame.wreck ||
                        legendContactBlocked ||
                        (motionBlocked && item.cmd.toUpperCase().startsWith("DRIVE"))}
                      title={legendContactBlocked
                        ? legendContact?.reads_dead === true
                          ? "Target destroyed"
                          : isFriendlyGroundContact(legendContact)
                            ? "Friendly unit"
                            : "Neutral unit"
                        : item.cmd}
                      onclick={() => app.helm(item.cmd!)}>{item.text}</button>{:else}<span>{item.text}</span>{/if}{/each}</p>
            {/if}
          {/if}
        </section>

        <section class="pane contacts-pane" aria-label="contacts">
          <h4 class="pt">contacts</h4>
          {#if view.contacts.length > 0}
            <div class="contact-controls" role="group" aria-label="contact filter and priority lock">
              <button
                type="button"
                class="inline-btn"
                class:active={contactFilter === "all"}
                aria-pressed={contactFilter === "all"}
                aria-label="All"
                onclick={() => (contactFilter = "all")}>All ({groundContactCounts.all})</button
              >
              <button
                type="button"
                class="inline-btn"
                class:active={contactFilter === "hostile"}
                aria-pressed={contactFilter === "hostile"}
                aria-label="Hostiles"
                disabled={groundContactCounts.hostile === 0 && contactFilter !== "hostile"}
                title={groundContactCounts.hostile === 0 && contactFilter !== "hostile"
                  ? "No hostile contacts on sensors"
                  : undefined}
                onclick={() => (contactFilter = "hostile")}>Hostiles ({groundContactCounts.hostile})</button
              >
              <button
                type="button"
                class="inline-btn"
                class:active={contactFilter === "friendly"}
                aria-pressed={contactFilter === "friendly"}
                aria-label="Allies"
                disabled={groundContactCounts.friendly === 0 && contactFilter !== "friendly"}
                title={groundContactCounts.friendly === 0 && contactFilter !== "friendly"
                  ? "No allied contacts on sensors"
                  : undefined}
                onclick={() => (contactFilter = "friendly")}>Allies ({groundContactCounts.friendly})</button
              >
              <button
                type="button"
                class="inline-btn"
                class:active={contactSort !== "default"}
                aria-pressed={contactSort !== "default"}
                onclick={cycleContactSort}
                >{contactSort === "odds" ? "Sort: Odds" : contactSort === "range" ? "Sort: Range" : "Sort: Default"}</button
              >
              {#if bestHostile}
                <button
                  type="button"
                  class="inline-btn best-lock-btn"
                  class:active={bestHostile.designator === frame.lock_designator}
                  aria-pressed={bestHostile.designator === frame.lock_designator}
                  disabled={frame.wreck}
                  title={`LOCK ${bestHostile.designator}`}
                  onclick={() => app.helm(`LOCK ${bestHostile.designator}`)}
                  >Lock Best ({bestHostile.designator}{bestHostile.bestOdds > 0 ? ` ${bestHostile.bestOdds}%` : ""})</button
                >
              {/if}
            </div>
          {/if}
          {#each visibleContactRows as row (row.designator)}
            {@const ctObj = frame.contacts.find((c) => c.designator === row.designator)}
            {@const ctMeta = classifyContactRowMeta(ctObj)}
            {@const ctArc = ctObj && ctObj.reads_dead !== true ? formatRelativeArcBadge(ctObj.relative_deg) : null}
            <div
              class="contact"
              class:locked={row.designator === frame.lock_designator}
              data-locked={row.designator === frame.lock_designator ? "true" : undefined}
              data-relation={ctMeta.relationTone}
            >
              <button
                type="button"
                class="desig"
                aria-pressed={row.designator === frame.lock_designator}
                disabled={frame.wreck || ctObj?.reads_dead === true || isFriendlyGroundContact(ctObj)}
                title={ctObj?.reads_dead === true
                  ? "Target destroyed"
                  : isFriendlyGroundContact(ctObj)
                    ? "Friendly unit"
                    : contactText(row)}
                onclick={() => app.helm(`LOCK ${row.designator}`)}>{row.designator}</button
              >
              <span class="detail">{row.detail}</span>
              {#if ctArc && ctArc !== "Ahead"}
                <span class="ct-tag arc" aria-label={`relative arc for ${row.designator}`}>{ctArc}</span>
              {/if}
              {#if ctObj && ctObj.reads_dead !== true}
                <span class="ct-tag clock" aria-label={`clock bearing for ${row.designator}`}
                  >{formatClockPosition(ctObj.bearing_deg, frame.heading_deg)}</span
                >
              {/if}
              {#if ctMeta.isRearExposed}
                <span class="ct-tag rear">Rear</span>
              {/if}
              {#if ctMeta.isCrippled}
                <span class="ct-tag crit">Crit</span>
              {/if}
              {#if ctObj && ctObj.reads_dead !== true && ctObj.age_s >= 10}
                <span class="ct-tag stale" aria-label={`stale plot for ${row.designator}`}
                  >Stale {Math.round(ctObj.age_s)}s</span
                >
              {/if}
              {#if ctMeta.isMoving}
                <span class="ct-tag move" title="Moving">•</span>
              {/if}
              <button
                type="button"
                class="scanbtn"
                disabled={frame.wreck || ctObj?.reads_dead === true}
                title={ctObj?.reads_dead === true ? "Target destroyed" : `SCAN ${row.designator}`}
                onclick={() => app.helm(`SCAN ${row.designator}`)}>scan</button
              >
            </div>
            {#if row.chips.length > 0}
              <p class="chips" title={scanText(row.chips)}>
                {#each row.chips as chip, i (i)}
                  <span class="chip" data-band={chip.band}
                    >{chip.letter === "g" ? chip.word : `${chip.word}/${chip.letter}`}</span
                  >
                {/each}
              </p>
            {/if}
          {/each}
          {#if view.contacts.length === 0}
            <p class="line">(no contacts)</p>
          {/if}
        </section>

        {#if lockedDossier}
          <div
            class="target-dossier"
            data-relation={lockedDossier.readsDead
              ? "wreck"
              : lockedTargetFriendly
                ? "friendly"
                : lockedTargetNeutral
                  ? "neutral"
                  : "hostile"}
            aria-label="locked target dossier"
          >
            <div class="dossier-head">
              <strong class="dossier-desig">Target {lockedDossier.designator}</strong>
              <span class="dossier-class">{lockedDossier.className}</span>
              <span class="aspect-badge" data-tone={lockedDossier.aspectTone}
                >{lockedDossier.aspectLabel}</span
              >
              {#if !lockedDossier.readsDead && lockedTargetFriendly}
                <span class="dossier-state friendly">Friendly</span>
              {:else if !lockedDossier.readsDead && lockedTargetNeutral}
                <span class="dossier-state neutral">Neutral</span>
              {/if}
              {#if lockedDossier.readsDead}
                <span class="dossier-state dead">Wreck</span>
              {:else if lockedDossier.moving}
                <span class="dossier-state moving">Moving</span>
              {:else}
                <span class="dossier-state">Static</span>
              {/if}
            </div>
            <div class="dossier-metrics">
              <span>{lockedDossier.rangeM}m ({lockedDossier.band})</span>
              <span>Brg {String(lockedDossier.bearingDeg).padStart(3, "0")}°</span>
              <span class="dossier-arc" aria-label="locked target relative arc"
                >{formatRelativeArcBadge(lockedDossier.relativeDeg)}</span
              >
              <span class="dossier-clock" aria-label="locked target clock bearing"
                >{formatClockPosition(lockedDossier.bearingDeg, frame.heading_deg)}</span
              >
              {#if !frame.wreck && !powerNotOnline && frame.weapons.length > 0 && !isAllWeaponsDry() && !lockedDossier.readsDead && !lockedTargetNonHostile && lockedDossier.hitPercent !== null}
                <span class="dossier-odds">Hit {lockedDossier.hitPercent}%</span>
              {/if}
              {#if !frame.wreck && !powerNotOnline && lockedDossier.bestWeaponId}
                <span class="dossier-best"
                  >Best: {lockedDossier.bestWeaponId}
                  {lockedDossier.bestWeaponPercent != null ? `${lockedDossier.bestWeaponPercent}%` : ""}
                  {lockedDossier.bestWeaponRangeLabel ? `(${lockedDossier.bestWeaponRangeLabel})` : ""}{#if lockedDossier.bestWeaponReady === false && (lockedDossier.bestWeaponReadyInMs ?? 0) > 0}
                    {" "}· {(lockedDossier.bestWeaponReadyInMs! / 1000).toFixed(1)}s{:else if lockedDossier.bestWeaponWouldOverheat}
                    {" "}· Hot{/if}</span
                >
              {/if}
              {#if !frame.wreck && !powerNotOnline && frame.armed !== false && frame.weapons.length > 0 && !isAllWeaponsDry() && lockedDossier.rangeAdvice}
                <span class="dossier-range-advice" data-tone={lockedDossier.rangeAdviceTone ?? "optimal"}
                  >{lockedDossier.rangeAdvice}</span
                >
              {/if}
              {#if !lockedDossier.readsDead && !lockedTargetNonHostile && terrainTactics.targetTerrain && terrainTactics.targetTerrain.coverTone !== "open"}
                <span
                  class="dossier-cover"
                  data-tone={terrainTactics.targetTerrain.coverTone}
                  aria-label="locked target terrain cover">Cover: {terrainTactics.targetTerrain.name}</span
                >
              {/if}
              {#if !frame.wreck && lockedDossier.stalePlot}
                <span class="dossier-stale" aria-label="stale sensor plot warning"
                  >Stale plot ({lockedDossier.ageS}s)</span
                >
              {/if}
              {#if lockedDossier.scanAgeS != null}
                <span
                  class="dossier-scan-age"
                  data-stale={!frame.wreck && lockedDossier.scanAgeS >= 15 ? "true" : "false"}
                  aria-label="locked target scan age">Scan {lockedDossier.scanAgeS}s</span
                >
              {/if}
            </div>
            {#if lockedDossier.fatalSections.length > 0}
              <div class="dossier-fatal">Fatal sections: {lockedDossier.fatalSections.join(", ")}</div>
            {/if}
            {#if !frame.wreck && !powerNotOnline && frame.weapons.length > 0 && !isAllWeaponsDry() && (lockedDossier.criticalVitals?.length ?? 0) > 0}
              <div class="dossier-vital-crit" aria-label="critical fatal section">
                Kill Shot: {lockedDossier.criticalVitals!.join(", ")} critical!
              </div>
            {/if}
            {#if !lockedDossier.readsDead && !lockedTargetNonHostile && lockedWeaponOdds.length > 0}
              <div class="dossier-weapon-odds" aria-label="locked target weapon odds">
                {#each lockedWeaponOdds as wo (wo.id)}
                  <button
                    type="button"
                    class="wpn-odds-chip"
                    class:ready={!frame.wreck && !powerNotOnline && wo.ready}
                    class:dry={wo.outOfAmmo === true}
                    data-tone={wo.tone}
                    data-dry={wo.outOfAmmo ? "true" : undefined}
                    title={frame.wreck
                      ? "Vehicle destroyed"
                      : powerNotOnline
                        ? powerStarting
                          ? "Reactor starting"
                          : "Reactor offline — click Startup"
                        : wo.outOfAmmo
                          ? `${wo.id} out of ammo`
                          : `FIRE ${wo.id}`}
                    disabled={frame.wreck || powerNotOnline || lockedDossier.readsDead || wo.outOfAmmo === true}
                    onclick={() => app.helm(`FIRE ${wo.id}`)}
                    >{wo.id} {wo.percent}%{#if wo.outOfAmmo}<span class="wpn-odds-meta" aria-hidden="true"> · Dry</span>{:else if wo.cooldownLabel}<span class="wpn-odds-meta" aria-hidden="true"> · {wo.cooldownLabel}</span>{/if}</button
                  >
                {/each}
              </div>
            {/if}
            <div class="dossier-actions">
              {#if lockedDossier.bestWeaponId}
                <button
                  type="button"
                  class="inline-btn"
                  class:overheat-risk={!frame.wreck && !powerNotOnline && lockedDossier.bestWeaponWouldOverheat === true}
                  data-ready={!frame.wreck && !powerNotOnline && lockedDossier.bestWeaponReady !== false ? "true" : "false"}
                  data-overheat-risk={!frame.wreck && !powerNotOnline && lockedDossier.bestWeaponWouldOverheat ? "true" : undefined}
                  title={frame.wreck
                    ? "Vehicle destroyed"
                    : powerNotOnline
                      ? powerStarting
                        ? "Reactor starting"
                        : "Reactor offline — click Startup"
                      : lockedDossier.bestWeaponReady === false
                        ? `${lockedDossier.bestWeaponId} cycling${(lockedDossier.bestWeaponReadyInMs ?? 0) > 0 ? ` (${(lockedDossier.bestWeaponReadyInMs! / 1000).toFixed(1)}s)` : ""}`
                        : lockedDossier.bestWeaponWouldOverheat
                          ? `Overheat risk: FIRE ${lockedDossier.bestWeaponId}`
                          : `FIRE ${lockedDossier.bestWeaponId}`}
                  disabled={frame.wreck || powerNotOnline || lockedDossier.readsDead || lockedTargetNonHostile || lockedDossier.bestWeaponReady === false}
                  onclick={() => app.helm(`FIRE ${lockedDossier.bestWeaponId}`)}
                  >Fire {lockedDossier.bestWeaponId}</button
                >
              {/if}
              {#if groundVolleyPlan && groundVolleyPlan.safeCount >= 2}
                <button
                  type="button"
                  class="inline-btn"
                  title={frame.wreck
                    ? "Vehicle destroyed"
                    : powerNotOnline
                      ? powerStarting
                        ? "Reactor starting"
                        : "Reactor offline — click Startup"
                      : groundVolleyPlan.safeCommands.join(" ; ")}
                  disabled={frame.wreck || powerNotOnline || lockedDossier.readsDead || lockedTargetNonHostile}
                  onclick={() => {
                    for (const cmd of groundVolleyPlan.safeCommands) {
                      app.helm(cmd);
                    }
                  }}>{groundVolleyPlan.label}</button
                >
              {/if}
              <button
                type="button"
                class="inline-btn"
                title={frame.wreck
                  ? "Vehicle destroyed"
                  : powerNotOnline
                    ? powerStarting
                      ? "Reactor starting"
                      : "Reactor offline — click Startup"
                    : lockedTargetFriendly
                      ? "Friendly target locked — fire blocked"
                      : lockedTargetNeutral
                        ? "Neutral target locked: press twice to fire"
                        : frame.armed === false || frame.weapons.length === 0
                          ? "No weapons mounted"
                          : weaponsReadiness !== null && weaponsReadiness.total > 0 && weaponsReadiness.ready === 0
                            ? weaponsReadiness.dry === weaponsReadiness.total
                              ? "All weapons out of ammo"
                              : "All weapons cycling"
                            : "FIRE"}
                disabled={frame.wreck ||
                  powerNotOnline ||
                  frame.armed === false ||
                  lockedDossier.readsDead ||
                  lockedTargetFriendly ||
                  frame.weapons.length === 0 ||
                  (weaponsReadiness !== null && weaponsReadiness.total > 0 && weaponsReadiness.ready === 0)}
                onclick={() => {
                  if (mayFire()) app.helm("FIRE");
                }}>Fire Locked</button
              >
              <button
                type="button"
                class="inline-btn"
                title={frame.wreck ? "Vehicle destroyed" : `SCAN ${lockedDossier.designator}`}
                disabled={frame.wreck || lockedDossier.readsDead}
                onclick={() => app.helm(`SCAN ${lockedDossier.designator}`)}>Scan Lock</button
              >
              <button
                type="button"
                class="inline-btn"
                class:active={!steeringBlocked && !lockedDossier.readsDead && isFacingLockedTarget}
                aria-pressed={!steeringBlocked && !lockedDossier.readsDead && isFacingLockedTarget}
                title={frame.wreck
                  ? "Vehicle destroyed"
                  : powerNotOnline
                    ? powerStarting
                      ? "Reactor starting"
                      : "Reactor offline — click Startup"
                    : lockedDossier.readsDead
                      ? "Target destroyed"
                      : `HEADING ${lockedDossier.bearingDeg} QUIET`}
                disabled={steeringBlocked || lockedDossier.readsDead}
                onclick={faceLockedTarget}>Face Target</button
              >
              <button
                type="button"
                class="inline-btn"
                class:active={!steeringBlocked && !lockedDossier.readsDead && !lockedTargetNonHostile && activeTargetManeuverAspect === "flank_l"}
                aria-pressed={!steeringBlocked && !lockedDossier.readsDead && !lockedTargetNonHostile && activeTargetManeuverAspect === "flank_l"}
                title={frame.wreck
                  ? "Vehicle destroyed"
                  : powerNotOnline
                    ? powerStarting
                      ? "Reactor starting"
                      : "Reactor offline — click Startup"
                    : lockedTargetFriendly
                      ? "Friendly target locked — maneuver blocked"
                      : lockedTargetNeutral
                        ? "Neutral target locked — maneuver blocked"
                        : lockedDossier.readsDead
                          ? "Target destroyed"
                          : `HEADING ${(lockedDossier.bearingDeg + 315) % 360} QUIET`}
                disabled={steeringBlocked || lockedDossier.readsDead || lockedTargetNonHostile}
                onclick={() => app.helm(`HEADING ${(lockedDossier.bearingDeg + 315) % 360} QUIET`)}
                >Flank L</button
              >
              <button
                type="button"
                class="inline-btn"
                class:active={!steeringBlocked && !lockedDossier.readsDead && !lockedTargetNonHostile && activeTargetManeuverAspect === "flank_r"}
                aria-pressed={!steeringBlocked && !lockedDossier.readsDead && !lockedTargetNonHostile && activeTargetManeuverAspect === "flank_r"}
                title={frame.wreck
                  ? "Vehicle destroyed"
                  : powerNotOnline
                    ? powerStarting
                      ? "Reactor starting"
                      : "Reactor offline — click Startup"
                    : lockedTargetFriendly
                      ? "Friendly target locked — maneuver blocked"
                      : lockedTargetNeutral
                        ? "Neutral target locked — maneuver blocked"
                        : lockedDossier.readsDead
                          ? "Target destroyed"
                          : `HEADING ${(lockedDossier.bearingDeg + 45) % 360} QUIET`}
                disabled={steeringBlocked || lockedDossier.readsDead || lockedTargetNonHostile}
                onclick={() => app.helm(`HEADING ${(lockedDossier.bearingDeg + 45) % 360} QUIET`)}
                >Flank R</button
              >
              <button
                type="button"
                class="inline-btn"
                class:active={!steeringBlocked && !lockedDossier.readsDead && !lockedTargetNonHostile && activeTargetManeuverAspect === "break"}
                aria-pressed={!steeringBlocked && !lockedDossier.readsDead && !lockedTargetNonHostile && activeTargetManeuverAspect === "break"}
                title={frame.wreck
                  ? "Vehicle destroyed"
                  : powerNotOnline
                    ? powerStarting
                      ? "Reactor starting"
                      : "Reactor offline — click Startup"
                    : lockedTargetFriendly
                      ? "Friendly target locked — maneuver blocked"
                      : lockedTargetNeutral
                        ? "Neutral target locked — maneuver blocked"
                        : lockedDossier.readsDead
                          ? "Target destroyed"
                          : `HEADING ${(lockedDossier.bearingDeg + 180) % 360} QUIET`}
                disabled={steeringBlocked || lockedDossier.readsDead || lockedTargetNonHostile}
                onclick={() => app.helm(`HEADING ${(lockedDossier.bearingDeg + 180) % 360} QUIET`)}
                >Break</button
              >
              <button
                type="button"
                class="inline-btn"
                title={frame.wreck
                  ? "Vehicle destroyed"
                  : powerNotOnline
                    ? powerStarting
                      ? "Reactor starting"
                      : "Reactor offline — click Startup"
                    : frame.immobile
                      ? "Drivetrain disabled"
                      : lockedTargetFriendly
                        ? "Friendly target locked — maneuver blocked"
                        : lockedTargetNeutral
                          ? "Neutral target locked — maneuver blocked"
                          : lockedDossier.readsDead
                            ? "Target destroyed"
                            : "Turn 180° opposite target and accelerate to full speed"}
                disabled={motionBlocked || lockedDossier.readsDead || lockedTargetNonHostile}
                onclick={() => {
                  for (const cmd of buildGroundEvadeBreakCommands(
                    lockedDossier.bearingDeg,
                    frame.max_speed_kph,
                  )) {
                    app.helm(cmd);
                  }
                }}>Evade Break</button
              >
              {#if ownArmorAdvisory?.angleOffsetDeg != null && ownArmorAdvisory.angleLabel}
                <button
                  type="button"
                  class="inline-btn"
                  class:active={!steeringBlocked && !lockedDossier.readsDead && !lockedTargetNonHostile && isArmorAngledToTarget}
                  aria-pressed={!steeringBlocked && !lockedDossier.readsDead && !lockedTargetNonHostile && isArmorAngledToTarget}
                  title={frame.wreck
                    ? "Vehicle destroyed"
                    : powerNotOnline
                      ? powerStarting
                        ? "Reactor starting"
                        : "Reactor offline — click Startup"
                      : lockedTargetFriendly
                        ? "Friendly target locked — maneuver blocked"
                        : lockedTargetNeutral
                          ? "Neutral target locked — maneuver blocked"
                          : lockedDossier.readsDead
                            ? "Target destroyed"
                            : `HEADING ${(lockedDossier.bearingDeg + ownArmorAdvisory.angleOffsetDeg + 360) % 360} QUIET`}
                  disabled={steeringBlocked || lockedDossier.readsDead || lockedTargetNonHostile}
                  onclick={() =>
                    app.helm(
                      `HEADING ${(lockedDossier.bearingDeg + ownArmorAdvisory.angleOffsetDeg! + 360) % 360} QUIET`,
                    )}>{ownArmorAdvisory.angleLabel}</button
                >
              {/if}
              {#if lockedDossier.cell !== null}
                <button
                  type="button"
                  class="inline-btn"
                  class:active={!motionBlocked && !lockedDossier.readsDead && isInterceptingLockedTarget}
                  aria-pressed={!motionBlocked && !lockedDossier.readsDead && isInterceptingLockedTarget}
                  title={frame.wreck
                    ? "Vehicle destroyed"
                    : powerNotOnline
                      ? powerStarting
                        ? "Reactor starting"
                        : "Reactor offline — click Startup"
                      : frame.immobile
                        ? "Drivetrain disabled"
                        : lockedDossier.readsDead
                          ? "Target destroyed"
                          : `DRIVE ${lockedDossier.cell[0]},${lockedDossier.cell[1]}`}
                  disabled={motionBlocked || lockedDossier.readsDead}
                  onclick={() => app.helm(`DRIVE ${lockedDossier.cell![0]},${lockedDossier.cell![1]}`)}
                  >Intercept</button
                >
              {/if}
              <button
                type="button"
                class="inline-btn"
                title={frame.wreck
                  ? "Vehicle destroyed"
                  : lockedDossier.readsDead
                    ? "Target destroyed"
                    : lockedTargetFriendly
                      ? "Friendly target locked — squad engage blocked"
                      : lockedTargetNeutral
                        ? "Neutral target locked — squad engage blocked"
                        : `ORDER ALL ENGAGE ${lockedDossier.designator}`}
                disabled={frame.wreck || lockedDossier.readsDead || lockedTargetNonHostile}
                onclick={squadEngageLocked}>Squad Engage</button
              >
              {#if frame}
                {@const prevDossierHostile = pickNextHostileDesignator(
                  frame.contacts,
                  lockedDossier.designator,
                  -1,
                )}
                {@const nextDossierHostile = pickNextHostileDesignator(
                  frame.contacts,
                  lockedDossier.designator,
                  1,
                )}
                {#if prevDossierHostile && prevDossierHostile.designator !== lockedDossier.designator && prevDossierHostile.designator !== nextDossierHostile?.designator}
                  <button
                    type="button"
                    class="inline-btn"
                    aria-label="previous hostile target"
                    disabled={frame.wreck}
                    title={`LOCK ${prevDossierHostile.designator}`}
                    onclick={() => app.helm(`LOCK ${prevDossierHostile.designator}`)}
                    >Prev Hostile ({prevDossierHostile.designator})</button
                  >
                {/if}
                {#if nextDossierHostile && nextDossierHostile.designator !== lockedDossier.designator}
                  <button
                    type="button"
                    class="inline-btn"
                    aria-label="next hostile target"
                    disabled={frame.wreck}
                    title={`LOCK ${nextDossierHostile.designator}`}
                    onclick={() => app.helm(`LOCK ${nextDossierHostile.designator}`)}
                    >Next Hostile ({nextDossierHostile.designator})</button
                  >
                {/if}
              {/if}
            </div>
          </div>
        {/if}
      </div>
    </div>

    <div class="squad-tactics-bar" aria-label="squad and posture controls">
      <div class="tactics-group">
        <span class="tactics-lbl">Squad</span>
        <button
          type="button"
          class="inline-btn"
          class:active={activeSquadOrderObjective === "engage"}
          aria-pressed={activeSquadOrderObjective === "engage"}
          disabled={frame.wreck}
          title={formatSquadOrderCommand(frame.detachment?.all_order_prefill, "ENGAGE")}
          onclick={() => issueSquadOrder("ENGAGE")}>Squad Free</button
        >
        <button
          type="button"
          class="inline-btn"
          class:active={activeSquadOrderObjective === "advance"}
          aria-pressed={activeSquadOrderObjective === "advance"}
          disabled={frame.wreck || !squadAdvanceSpot}
          title={squadAdvanceSpot
            ? formatSquadOrderCommand(
                frame.detachment?.all_order_prefill,
                "ADVANCE",
                squadAdvanceSpot,
              )
            : "No named map spot to advance on"}
          onclick={() => {
            if (squadAdvanceSpot) issueSquadOrder("ADVANCE", squadAdvanceSpot);
          }}>{squadAdvanceSpot ? `Squad Advance (${squadAdvanceSpot})` : "Squad Advance"}</button
        >
        <button
          type="button"
          class="inline-btn"
          class:active={activeSquadOrderObjective === "hold"}
          aria-pressed={activeSquadOrderObjective === "hold"}
          disabled={frame.wreck}
          title={formatSquadOrderCommand(frame.detachment?.all_order_prefill, "HOLD")}
          onclick={() => issueSquadOrder("HOLD")}>Squad Hold</button
        >
        <button
          type="button"
          class="inline-btn"
          class:active={activeSquadOrderObjective === "screen"}
          aria-pressed={activeSquadOrderObjective === "screen"}
          disabled={frame.wreck}
          title={formatSquadOrderCommand(
            frame.detachment?.all_order_prefill,
            "SCREEN",
            ((Math.round(frame.heading_deg) % 360) + 360) % 360,
          )}
          onclick={() =>
            issueSquadOrder("SCREEN", ((Math.round(frame.heading_deg) % 360) + 360) % 360)}
          >Squad Screen</button
        >
        <button
          type="button"
          class="inline-btn"
          class:active={activeSquadOrderObjective === "withdraw"}
          aria-pressed={activeSquadOrderObjective === "withdraw"}
          disabled={frame.wreck}
          title={formatSquadOrderCommand(frame.detachment?.all_order_prefill, "WITHDRAW")}
          onclick={() => issueSquadOrder("WITHDRAW")}>Squad Withdraw</button
        >
        <button
          type="button"
          class="inline-btn"
          class:active={activeSquadOrderObjective === "support"}
          aria-pressed={activeSquadOrderObjective === "support"}
          disabled={frame.wreck}
          title={formatSquadOrderCommand(
            frame.detachment?.all_order_prefill,
            "SUPPORT",
            squadSupportTarget,
          )}
          onclick={() => issueSquadOrder("SUPPORT", squadSupportTarget)}>Squad Support</button
        >
        <button
          type="button"
          class="inline-btn"
          disabled={frame.wreck}
          title={formatSquadOrderCommand(frame.detachment?.all_order_prefill, "RELEASE")}
          onclick={() => issueSquadOrder("RELEASE")}>Squad Release</button
        >
      </div>
      {#if frame.mind}
        <div class="tactics-group">
          <span class="tactics-lbl">Hull Posture</span>
          <button
            type="button"
            class="inline-btn"
            class:active={!frame.wreck && groundMotorStatus?.posture === "return"}
            aria-pressed={!frame.wreck && groundMotorStatus?.posture === "return"}
            disabled={frame.wreck || groundMotorStatus?.posture === "return"}
            title={frame.wreck
              ? "Vehicle destroyed"
              : groundMotorStatus?.posture === "return"
                ? "Already in return posture"
                : "MIND POSTURE return"}
            onclick={() => setHullPosture("return")}>Return</button
          >
          <button
            type="button"
            class="inline-btn"
            class:active={!frame.wreck && groundMotorStatus?.posture === "guard"}
            aria-pressed={!frame.wreck && groundMotorStatus?.posture === "guard"}
            disabled={frame.wreck || groundMotorStatus?.posture === "guard"}
            title={frame.wreck
              ? "Vehicle destroyed"
              : groundMotorStatus?.posture === "guard"
                ? "Already in guard posture"
                : "MIND POSTURE guard"}
            onclick={() => setHullPosture("guard")}>Guard</button
          >
          <button
            type="button"
            class="inline-btn"
            class:active={!frame.wreck && groundMotorStatus?.posture === "hold"}
            aria-pressed={!frame.wreck && groundMotorStatus?.posture === "hold"}
            disabled={frame.wreck || groundMotorStatus?.posture === "hold"}
            title={frame.wreck
              ? "Vehicle destroyed"
              : groundMotorStatus?.posture === "hold"
                ? "Already in hold posture"
                : "MIND POSTURE hold"}
            onclick={() => setHullPosture("hold")}>Hold Position</button
          >
        </div>
      {/if}
      <div class="tactics-group" aria-label="ground stance presets">
        <span class="tactics-lbl">Stance</span>
        <button
          type="button"
          class="inline-btn"
          class:active={activeGroundStance === "ambush"}
          aria-pressed={activeGroundStance === "ambush"}
          title={buildGroundStancePresetCommands("ambush", {
            hasEcm: frame.ecm !== null,
            canMove: !motionBlocked,
          }).join(" + ")}
          disabled={frame.wreck}
          onclick={() => {
            for (const cmd of buildGroundStancePresetCommands("ambush", {
              hasEcm: frame.ecm !== null,
              canMove: !motionBlocked,
            })) {
              app.helm(cmd);
            }
          }}>Ambush</button
        >
        <button
          type="button"
          class="inline-btn"
          class:active={activeGroundStance === "assault"}
          aria-pressed={activeGroundStance === "assault"}
          title={frame.wreck
            ? "Vehicle destroyed"
            : powerNotOnline
              ? powerStarting
                ? "Reactor starting"
                : "Reactor offline — click Startup"
              : frame.armed === false || frame.weapons.length === 0
                ? "No weapons mounted"
                : isAllWeaponsDry()
                  ? "All weapons out of ammo"
                  : buildGroundStancePresetCommands("assault", {
                      hasEcm: frame.ecm !== null,
                      canMove: !motionBlocked,
                    }).join(" + ")}
          disabled={frame.wreck || powerNotOnline || frame.armed === false || frame.weapons.length === 0 || isAllWeaponsDry()}
          onclick={() => {
            if (frame.wreck || powerNotOnline || frame.armed === false || frame.weapons.length === 0 || isAllWeaponsDry()) return;
            for (const cmd of buildGroundStancePresetCommands("assault", {
              hasEcm: frame.ecm !== null,
              canMove: !motionBlocked,
            })) {
              app.helm(cmd);
            }
          }}>Assault</button
        >
      </div>
      {#if objectiveTelemetry}
        <span
          class="objective-pill"
          class:on-point={objectiveTelemetry.onObjective}
          aria-label="ground objective telemetry">{objectiveTelemetry.summary}</span
        >
        {#if !objectiveTelemetry.onObjective}
          <button
            type="button"
            class="inline-btn"
            class:active={!motionBlocked && isDrivingToObjective}
            aria-pressed={!motionBlocked && isDrivingToObjective}
            title={powerNotOnline
              ? powerStarting
                ? "Reactor starting"
                : "Reactor offline — click Startup"
              : frame.immobile
                ? "Drivetrain disabled"
                : objectiveTelemetry.driveCommand}
            disabled={motionBlocked}
            onclick={() => app.helm(objectiveTelemetry.driveCommand)}>Drive Obj</button
          >
        {/if}
      {/if}
      {#if sensorForceTally}
        <span class="sensor-tally-pill" aria-label="sensor force tally">{sensorForceTally.summary}</span>
      {/if}
      {#if groundForceBalance}
        <span
          class="force-balance-pill"
          data-tone={groundForceBalance.tone}
          aria-label="ground force balance">{groundForceBalance.label}</span
        >
      {/if}
      {#if detachmentRosterSummary}
        <span class="det-roster-pill" aria-label="detachment roster summary"
          >{detachmentRosterSummary}</span
        >
      {/if}
      {#if groundScopeStatus}
        <span
          class="scope-status-pill"
          data-tone={groundScopeStatus.tone}
          aria-label="sensor scope and ecm posture">{groundScopeStatus.label}</span
        >
      {/if}
      {#if matchModeBadge}
        <span class="mode-pill" aria-label="arena match mode">{matchModeBadge}</span>
      {/if}
      {#if groundMindStatus}
        <span
          class="mind-status-pill"
          class:rom={groundMindStatus.romFallback}
          aria-label="sealed mind status">{groundMindStatus.label}</span
        >
      {/if}
      {#if groundMotorStatus?.motorLabel}
        <span
          class="motor-status-pill"
          data-state={groundMotorStatus.motorState}
          aria-label="ground autopilot motor status">{groundMotorStatus.motorLabel}</span
        >
        {#if groundMotorStatus.canHold}
          <button
            type="button"
            class="inline-btn"
            disabled={motionBlocked}
            title={frame.wreck
              ? "Vehicle destroyed"
              : powerNotOnline
                ? powerStarting
                  ? "Reactor starting"
                  : "Reactor offline — click Startup"
                : frame.immobile
                  ? "Drivetrain disabled"
                  : "Stop and hold position"}
            onclick={() => {
              if (!motionBlocked) app.helm("drive hold");
            }}>Hold Here</button
          >
        {/if}
        {#if groundMotorStatus.canRelease}
          <button
            type="button"
            class="inline-btn"
            disabled={frame.wreck}
            title={frame.wreck ? "Vehicle destroyed" : "Release autopilot drive"}
            onclick={() => {
              if (!frame.wreck) app.helm("drive off");
            }}>Release Drive</button
          >
        {/if}
      {/if}
      {#if groundMotorStatus?.postureLabel}
        <span class="posture-status-pill" aria-label="ground hull posture"
          >{groundMotorStatus.postureLabel}</span
        >
      {/if}
      {#if ownArmorAdvisory}
        <span
          class="armor-advisory-pill"
          class:critical={ownArmorAdvisory.critical}
          aria-label="own hull armor advisory">{ownArmorAdvisory.summary}</span
        >
      {/if}
      {#if closestThreat}
        <button
          type="button"
          class="inline-btn threat-advisory-btn"
          class:danger={!frame.wreck && (closestThreat.rearOrFlank || closestThreat.dangerClose)}
          disabled={frame.wreck}
          title={frame.wreck ? "Vehicle destroyed" : `LOCK ${closestThreat.designator}`}
          aria-label="closest hostile threat advisory"
          onclick={() => app.helm(`LOCK ${closestThreat.designator}`)}
          >{closestThreat.label}</button
        >
        {#if !frame.wreck && Math.abs(closestThreat.relativeDeg) >= 60}
          <button
            type="button"
            class="inline-btn face-threat-btn"
            disabled={steeringBlocked}
            title={powerNotOnline
              ? powerStarting
                ? "Reactor starting"
                : "Reactor offline — click Startup"
              : `HEADING ${closestThreat.bearingDeg} QUIET`}
            aria-label="turn front armor toward closest threat"
            onclick={() => app.helm(`HEADING ${closestThreat.bearingDeg} QUIET`)}
            >Face {closestThreat.designator}</button
          >
        {/if}
      {/if}
      {#if exposedRearOpp}
        <button
          type="button"
          class="inline-btn rear-opp-btn"
          disabled={frame.wreck}
          title={frame.wreck ? "Vehicle destroyed" : `LOCK ${exposedRearOpp.designator}`}
          aria-label="exposed rear armor target opportunity"
          onclick={() => app.helm(`LOCK ${exposedRearOpp.designator}`)}
          >{exposedRearOpp.label}</button
        >
      {/if}
      {#if crippledFinishOpp}
        <button
          type="button"
          class="inline-btn crippled-opp-btn"
          disabled={frame.wreck}
          title={frame.wreck ? "Vehicle destroyed" : `LOCK ${crippledFinishOpp.designator}`}
          aria-label="crippled target finish opportunity"
          onclick={() => app.helm(`LOCK ${crippledFinishOpp.designator}`)}
          >{crippledFinishOpp.label}</button
        >
      {/if}
      {#if unscannedContact}
        <span class="unscanned-pill" aria-label="unscanned contact advisory">{unscannedContact.label}</span>
      {/if}
      {#if standingOrderBadge}
        <span
          class="standing-order-pill"
          class:hold-fire={standingOrderBadge.holdFire}
          aria-label="active standing order">{standingOrderBadge.label}</span
        >
      {/if}
      {#if matchKills > 0 || matchShots > 0}
        <span class="combat-score-pill" aria-label="match combat tally">
          {matchKills}K · {matchHits}/{matchShots}{#if matchShots > 0} ({matchAccuracyPct}%){/if}
        </span>
      {/if}
      <button
        type="button"
        class="inline-btn"
        class:active={controlsHelpOpen}
        aria-expanded={controlsHelpOpen}
        onclick={() => (controlsHelpOpen = !controlsHelpOpen)}>Keys ?</button
      >
    </div>

    {#if controlsHelpOpen}
      <div class="combat-keys-card" aria-label="ground combat keyboard controls">
        <span><strong>W / S</strong> Throttle</span>
        <span><strong>A / D</strong> Steer</span>
        <span><strong>X</strong> All Stop</span>
        <span><strong>Space</strong> Steady Helm</span>
        <span><strong>Q / E / C</strong> Look / Center</span>
        <span><strong>G</strong> Fire Volley</span>
        <span><strong>F / Shift+F</strong> Fire Gate / Auto-Fire</span>
        <span><strong>Shift+1–4</strong> Weapon Slot</span>
        <span><strong>Tab / Shift+Tab</strong> Cycle Hostile Lock</span>
        <span><strong>N / M / L</strong> Scan / EMCON / Auto-Lock</span>
        <span><strong>V / + / −</strong> View / Zoom</span>
        <span><strong>Z</strong> Startup</span>
        <span><strong>Y / Shift+N</strong> Wilco / Negative</span>
        <span><strong>F1–F6</strong> Detachment Orders</span>
        <span><strong>1–6</strong> Action Bar</span>
        <span><strong>Click Map Contact</strong> Lock</span>
        <span><strong>Double-Click Map</strong> Drive Waypoint</span>
      </div>
    {/if}

    {#if groundAlerts.length > 0}
      <div class="ground-alerts-bar" role="status" aria-label="critical cockpit alerts">
        {#each groundAlerts as alert (alert.id)}
          <div class="ground-alert-pill" data-severity={alert.severity}>
            <strong class="alert-tag">{alert.label}</strong>
            <span class="alert-detail">{alert.detail}</span>
            {#if alert.actionLabel && alert.actionCommands}
              {@const ventAlreadyIdle =
                (alert.id === "overheat" || alert.id === "heat_critical") &&
                (frame.armed === false || frame.weapons_free === false) &&
                (frame.immobile || powerNotOnline || Math.abs(frame.speed_kph) < 1)}
              {@const stopAlreadyIdle =
                alert.id === "movement_blocked" &&
                (frame.immobile || powerNotOnline || Math.abs(frame.speed_kph) < 1)}
              <button
                type="button"
                class="inline-btn alert-action-btn"
                disabled={frame.wreck || ventAlreadyIdle || stopAlreadyIdle}
                title={frame.wreck
                  ? "Vehicle destroyed"
                  : ventAlreadyIdle
                    ? "Already holding fire and stopped"
                    : stopAlreadyIdle
                      ? "Already stopped"
                      : alert.actionCommands.join(" + ")}
                onclick={() => {
                  if (!frame.wreck && !ventAlreadyIdle && !stopAlreadyIdle) {
                    runAlertCommands(alert.actionCommands);
                  }
                }}>{alert.actionLabel}</button
              >
            {/if}
          </div>
        {/each}
      </div>
    {/if}

    <div class="panes">
      {#if frame?.detachment}
        <section class="pane full" aria-label="detachment">
          <h4 class="pt">detachment</h4>
          {#each detachmentLines(frame.detachment) as line, i (i)}
            <p class="line">{line}</p>
          {/each}
          <div class="detachment-actions">
            <button type="button" disabled={frame.wreck} onclick={() => prefill(frame!.detachment!.all_order_prefill)}>Order ALL</button>
            {#each frame.detachment.slots as slot (slot.slot)}
              <button type="button" disabled={frame.wreck} onclick={() => prefill(slot.order_prefill)}>Order {slot.slot}</button>
            {/each}
            {#if frame.detachment.wilco_command}
              <button
                type="button"
                class:active={!frame.wreck && frame.detachment.my_order?.response === "wilco"}
                aria-pressed={!frame.wreck && frame.detachment.my_order?.response === "wilco"}
                disabled={frame.wreck || frame.detachment.my_order?.response === "wilco"}
                title={frame.wreck ? "Vehicle destroyed" : frame.detachment.wilco_command}
                onclick={() => app.helm(frame!.detachment!.wilco_command!)}>WILCO</button
              >
            {/if}
            {#if frame.detachment.negative_command}
              <button
                type="button"
                class:active={!frame.wreck && frame.detachment.my_order?.response === "negative"}
                aria-pressed={!frame.wreck && frame.detachment.my_order?.response === "negative"}
                disabled={frame.wreck || frame.detachment.my_order?.response === "negative"}
                title={frame.wreck ? "Vehicle destroyed" : frame.detachment.negative_command}
                onclick={() => app.helm(frame!.detachment!.negative_command!)}>NEGATIVE</button
              >
            {/if}
          </div>
        </section>
      {/if}
      <section class="pane" aria-label="status">
        <h4 class="pt">status</h4>
        {#each view.status as line, i (i)}
          <div class="status-row">
            <p class="line">{line}</p>
            {#if i === 1 && (frame.power === "off" || (frame.power as string).trim().toLowerCase() === "offline") && !frame.wreck}
              <button
                type="button"
                class="inline-btn"
                onclick={() => app.helm("STARTUP")}>Startup</button
              >
            {:else if i === scopeRow && frame.ecm !== null}
              <button
                type="button"
                class="inline-btn"
                class:active={!frame.wreck && !powerNotOnline && frame.ecm === "on"}
                aria-pressed={!frame.wreck && !powerNotOnline && frame.ecm === "on"}
                disabled={frame.wreck || powerNotOnline}
                title={frame.wreck
                  ? "Vehicle destroyed"
                  : powerNotOnline
                    ? powerStarting
                      ? "Reactor starting"
                      : "Reactor offline — click Startup"
                    : `EMCON ${frame.ecm === "on" ? "off" : "on"}`}
                onclick={() => app.helm(`EMCON ${frame.ecm === "on" ? "off" : "on"}`)}
              >EMCON</button>
            {:else if scopeRow >= 0 && i === scopeRow + 1}
              <button
                type="button"
                class="inline-btn"
                class:active={!frame.wreck && autoTargetArmed}
                aria-pressed={!frame.wreck && autoTargetArmed}
                disabled={frame.wreck}
                title={frame.wreck
                  ? "Vehicle destroyed"
                  : autoTargetArmed
                    ? "Disable auto-target"
                    : "LOCK nearest WHEN nolock"}
                onclick={toggleAutoTarget}>Auto-target</button
              >
            {/if}
          </div>
          {#if i === 2}
            <div class="speed-control">
              <input
                type="range"
                class="speed-slider"
                aria-label="speed slider"
                min={-reverseKph}
                max={maxKph}
                step="1"
                disabled={motionBlocked}
                value={currentSliderKph}
                oninput={onSpeedSlider}
                onchange={onSpeedSlider}
              />
              <button
                type="button"
                class="inline-btn stop-btn"
                class:active={!motionBlocked && Math.abs(frame.speed_kph) < 1}
                aria-pressed={!motionBlocked && Math.abs(frame.speed_kph) < 1}
                disabled={motionBlocked}
                title="SPEED 0 QUIET"
                onclick={stopSpeed}>Stop</button
              >
            </div>
            {#if groundThrottleGauge}
              <div
                class="throttle-gauge"
                data-gear={groundThrottleGauge.gear}
                aria-label="ground throttle gauge"
              >
                <span class="throttle-track" aria-hidden="true">
                  <span class="throttle-fill" style="width: {groundThrottleGauge.pct}%"></span>
                </span>
                <span class="throttle-lbl">{groundThrottleGauge.label}</span>
              </div>
            {/if}
            <div class="mobility-presets" aria-label="mobility and heading presets">
              {#each speedPresets as preset (preset.id)}
                {@const isPresetActive =
                  !motionBlocked &&
                  Math.abs(currentSliderKph - preset.kph) <= 2}
                <button
                  type="button"
                  class="inline-btn"
                  class:active={isPresetActive}
                  aria-pressed={isPresetActive}
                  title={`SPEED ${preset.kph} QUIET`}
                  disabled={motionBlocked}
                  onclick={() => applySpeedPreset(preset.kph)}>{preset.label}</button
                >
              {/each}
              <span class="preset-sep" aria-hidden="true">|</span>
              {#each [
                { label: "N", aria: "Heading North", deg: 0 },
                { label: "E", aria: "Heading East", deg: 90 },
                { label: "S", aria: "Heading South", deg: 180 },
                { label: "W", aria: "Heading West", deg: 270 },
              ] as card (card.deg)}
                {@const isHdgActive =
                  !steeringBlocked &&
                  Math.abs(((((frame.heading_deg - card.deg) % 360) + 540) % 360) - 180) <= 15}
                <button
                  type="button"
                  class="inline-btn"
                  class:active={isHdgActive}
                  aria-pressed={isHdgActive}
                  aria-label={card.aria}
                  title={`HEADING ${card.deg} QUIET`}
                  disabled={steeringBlocked}
                  onclick={() => steerHeading(card.deg)}>{card.label}</button
                >
              {/each}
              <span class="preset-sep" aria-hidden="true">|</span>
              <button
                type="button"
                class="inline-btn"
                class:active={!motionBlocked && isDriveHoldLive}
                aria-pressed={!motionBlocked && isDriveHoldLive}
                title="DRIVE HOLD"
                disabled={motionBlocked}
                onclick={() => app.helm("DRIVE HOLD")}>Drive Hold</button
              >
              <button
                type="button"
                class="inline-btn"
                class:active={!frame.wreck && isMotorDriveLive && !isDriveHoldLive}
                aria-pressed={!frame.wreck && isMotorDriveLive && !isDriveHoldLive}
                data-driving={!frame.wreck && isMotorDriveLive ? "true" : "false"}
                title={frame.wreck ? "Vehicle destroyed" : "DRIVE OFF"}
                disabled={frame.wreck}
                onclick={() => app.helm("DRIVE OFF")}>Drive Off</button
              >
            </div>
            {#if terrainTactics.selfTerrain || (!lockedDossier?.readsDead && !lockedTargetNonHostile && terrainTactics.targetTerrain)}
              <div class="terrain-intel" aria-label="terrain cover telemetry">
                {#if terrainTactics.selfTerrain}
                  <span class="terrain-pill" data-tone={terrainTactics.selfTerrain.coverTone}>
                    Ground: {terrainTactics.selfTerrain.name}
                  </span>
                {/if}
                {#if !lockedDossier?.readsDead && !lockedTargetNonHostile && terrainTactics.targetTerrain && terrainTactics.targetDesignator}
                  <span class="terrain-pill" data-tone={terrainTactics.targetTerrain.coverTone}>
                    {terrainTactics.targetDesignator}: {terrainTactics.targetTerrain.name}
                  </span>
                {/if}
              </div>
            {/if}
            {#if frame.receiver !== null}
              {@const rcvrPct = Math.max(0, Math.min(100, frame.receiver.reach_percent))}
              {@const rcvrTone = rcvrPct < 50 ? "critical" : "warn"}
              <div
                class="receiver-jam-banner"
                data-tone={rcvrTone}
                role="status"
                aria-label="sensor receiver jamming"
              >
                <div class="receiver-jam-head">
                  <span class="receiver-jam-lbl">Receiver Jammed · {rcvrPct}% reach</span>
                  <span class="receiver-jam-budget"
                    >{frame.receiver.budget}/{frame.receiver.budget_max}</span
                  >
                </div>
                <div class="receiver-jam-track" aria-hidden="true">
                  <div class="receiver-jam-fill" style="width: {rcvrPct}%"></div>
                </div>
              </div>
            {/if}
            {#if thermalTelemetry}
              <div class="thermal-meter" data-tone={thermalTelemetry.tone} aria-label="thermal telemetry">
                <div class="thermal-track">
                  <div
                    class="thermal-volley"
                    class:overheat={thermalTelemetry.volleyWouldOverheat}
                    style="width: {thermalTelemetry.volleyProjectedPct}%"
                  ></div>
                  <div class="thermal-fill" style="width: {thermalTelemetry.pct}%"></div>
                </div>
                <div class="thermal-caption">
                  <span
                    >Heat {thermalTelemetry.current}/{thermalTelemetry.max} ({thermalTelemetry.pct}%){#if !thermalTelemetry.overheated}
                      {" "}· Margin {thermalTelemetry.headroom}{/if}</span
                  >
                  {#if thermalTelemetry.overheated}
                    <span class="thermal-alert">Overheated</span>
                  {:else if thermalTelemetry.readyVolleyHeat > 0}
                    <span class:thermal-alert={thermalTelemetry.volleyWouldOverheat}>
                      +{thermalTelemetry.readyVolleyHeat} volley{thermalTelemetry.volleyWouldOverheat ? " (overheat risk)" : ""}
                    </span>
                  {/if}
                </div>
              </div>
            {/if}
          {/if}
        {/each}
      </section>

      <section
        class="pane damage-pane"
        data-impact={incomingHullImpact?.kind ?? undefined}
        aria-label="damage"
      >
        <h4 class="pt">damage</h4>
        {#if incomingHullImpact}
          <div
            class="impact-banner"
            data-kind={incomingHullImpact.kind}
            role="status"
            aria-label="incoming hull impact">{incomingHullImpact.label}</div
          >
        {/if}
        {#if ownHullIntegrityPct !== null}
          {@const hullTone =
            ownHullIntegrityPct < 35 ? "critical" : ownHullIntegrityPct < 70 ? "warn" : "ok"}
          <div class="hull-integrity-bar" data-tone={hullTone} aria-label="own hull integrity">
            <span class="hull-int-lbl">Hull Integrity {ownHullIntegrityPct}%</span>
            <div class="hull-int-track" aria-hidden="true">
              <div class="hull-int-fill" style="width: {ownHullIntegrityPct}%"></div>
            </div>
          </div>
        {/if}
        {#if sectionHealthSummary}
          <div
            class="damage-summary"
            class:crit={sectionHealthSummary.critical > 0 || sectionHealthSummary.destroyed > 0}
            aria-label="section health summary">{sectionHealthSummary.label}</div
          >
        {/if}
        {#if look?.doll && frame}
          <DollView doll={look.doll} sections={frame.sections} label={look.label} wreck={frame.wreck} />
        {/if}
        <div class="damage-grid">
          {#each view.damage as row, i (i)}
            {@const secTone =
              row.pct <= 0 || row.condition === "destroyed"
                ? "destroyed"
                : row.pct < 45 || row.condition === "crippled"
                  ? "critical"
                  : row.pct < 80 || row.condition === "damaged" || row.condition === "scarred"
                    ? "warn"
                    : "ok"}
            <div class="damage-section" data-tone={secTone}>
              <p class="line damage-head" title={damageText(row)}>
                <span class="rowid">{row.id}</span>
                <span class="cond">{row.condition}</span>
                <span class="frac">{row.internals}</span>
              </p>
              <div class="sec-bar" aria-hidden="true">
                <div class="sec-bar-fill" data-tone={secTone} style="width: {row.pct}%"></div>
              </div>
              <div class="facets">
                {#each row.facets as facet, f (f)}
                  {@const fTone =
                    facet.pct <= 0 ? "destroyed" : facet.pct < 45 ? "critical" : facet.pct < 80 ? "warn" : "ok"}
                  <div class="facet">
                    <span class="barlabel">{facet.id} {facet.armor}</span>
                    <div class="facet-bar" aria-hidden="true">
                      <div class="facet-bar-fill" data-tone={fTone} style="width: {facet.pct}%"></div>
                    </div>
                  </div>
                {/each}
              </div>
            </div>
          {/each}
        </div>
        {#if view.damage.length === 0}
          <p class="muted">Nothing here.</p>
        {/if}
      </section>

      <section class="pane" aria-label="weapons">
        <h4 class="pt">weapons</h4>
        {#if frame?.mind}<button type="button" onclick={() => { app.mindReadoutOpen = true; app.refreshMindTrace(); }}>Card &amp; trace</button>{/if}
        {#if frame.weapons.length > 0}
          <div class="wf-controls" aria-label="weapons free controls">
            <button
              type="button"
              class="inline-btn wf-toggle"
              class:active={!frame.wreck && fireRuleArmed}
              aria-pressed={!frame.wreck && fireRuleArmed}
              aria-label="weapons free toggle"
              disabled={frame.wreck || isFireRuleArmingBlocked()}
                title={frame.wreck
                  ? "Vehicle destroyed"
                  : fireRuleArmed
                    ? `FIRE ${fireRuleWeapon} OFF`
                    : powerNotOnline
                      ? powerStarting
                        ? "Reactor starting"
                        : "Reactor offline — click Startup"
                      : frame.armed === false
                        ? "Unarmed hull"
                        : frame.weapons.length === 0
                          ? "No weapons mounted"
                          : isAllWeaponsDry()
                            ? "All weapons out of ammo"
                            : `FIRE ${fireRuleWeapon} WHEN odds >= ${effectiveFireRuleOdds}`}
              onclick={toggleFireRule}>{gateWord(frame.weapons_free)}</button
            >
            <select
              class="wf-select"
              aria-label="weapons free weapon"
              disabled={frame.wreck || isFireRuleArmingBlocked()}
              value={fireRuleWeapon}
              onchange={onFireWeaponChange}
            >
              <option value="ALL">ALL</option>
              {#each frame.weapons as w (w.id)}
                <option value={w.id}>{w.id}</option>
              {/each}
            </select>
            <input
              type="range"
              class="wf-slider"
              aria-label="weapons free odds"
              disabled={frame.wreck || isFireRuleArmingBlocked()}
              min={Math.max(10, compactOddsFloorPct)}
              max="100"
              step="5"
              value={effectiveFireRuleOdds}
              oninput={onFireOddsInput}
              onchange={onFireOddsChange}
            />
            <span class="wf-odds">&gt;={effectiveFireRuleOdds}%</span>
            <span class="wf-presets" role="group" aria-label="weapons free odds presets">
              {#each [40, 60, 80] as const as pct (pct)}
                {@const belowFloor = pct < compactOddsFloorPct}
                <button
                  type="button"
                  class="inline-btn"
                  class:active={!frame.wreck && effectiveFireRuleOdds === pct}
                  aria-pressed={!frame.wreck && effectiveFireRuleOdds === pct}
                  disabled={frame.wreck || belowFloor || isFireRuleArmingBlocked()}
                  title={frame.wreck
                    ? "Vehicle destroyed"
                    : belowFloor
                      ? `Below match Compact floor (${compactOddsFloorPct}%)`
                      : !fireRuleArmed && powerNotOnline
                        ? powerStarting
                          ? "Reactor starting"
                          : "Reactor offline — click Startup"
                        : !fireRuleArmed && frame.armed === false
                          ? "Unarmed hull"
                          : !fireRuleArmed && frame.weapons.length === 0
                            ? "No weapons mounted"
                            : !fireRuleArmed && isAllWeaponsDry()
                              ? "All weapons out of ammo"
                              : fireRuleArmed
                                ? `FIRE ${fireRuleWeapon} WHEN odds >= ${pct}`
                                : `Set the odds to ${pct}%`}
                  onclick={() => applyFireOddsPreset(pct)}>{pct}%</button
                >
              {/each}
            </span>
            <button
              type="button"
              class="inline-btn volley-btn"
              class:ready-volley={!frame.wreck && !powerNotOnline && frame.armed !== false && lockedDossier?.readsDead !== true && !lockedTargetNonHostile && (weaponsReadiness?.ready ?? 0) > 0}
              class:overheat-risk={!frame.wreck && !powerNotOnline && frame.armed !== false && lockedDossier?.readsDead !== true && !lockedTargetNonHostile && (weaponsReadiness?.ready ?? 0) > 0 && thermalTelemetry?.volleyWouldOverheat}
              data-ready-count={weaponsReadiness?.ready ?? 0}
              data-overheat-risk={!frame.wreck && !powerNotOnline && frame.armed !== false && lockedDossier?.readsDead !== true && !lockedTargetNonHostile && (weaponsReadiness?.ready ?? 0) > 0 && thermalTelemetry?.volleyWouldOverheat ? "true" : undefined}
              disabled={frame.wreck ||
                powerNotOnline ||
                frame.armed === false ||
                lockedDossier?.readsDead === true ||
                lockedTargetFriendly ||
                (weaponsReadiness !== null &&
                  weaponsReadiness.total > 0 &&
                  weaponsReadiness.ready === 0)}
              title={frame.wreck
                ? "Vehicle destroyed"
                : powerNotOnline
                  ? powerStarting
                    ? "Reactor starting"
                    : "Reactor offline — click Startup"
                  : frame.armed === false
                    ? "No weapons mounted"
                    : lockedDossier?.readsDead
                      ? "Locked target is wrecked"
                      : lockedTargetFriendly
                        ? "Friendly target locked — volley blocked"
                        : lockedTargetNeutral
                          ? "Neutral target locked: press twice to fire"
                          : thermalTelemetry?.volleyWouldOverheat
                            ? `Overheat risk (+${thermalTelemetry.readyVolleyHeat} heat): FIRE ALL`
                            : weaponsReadiness && weaponsReadiness.total > 0
                              ? `FIRE ALL (${weaponsReadiness.ready}/${weaponsReadiness.total} ready)`
                              : "FIRE ALL"}
              onclick={() => {
                if (mayFire()) app.helm("FIRE ALL");
              }}>Volley</button
            >
            {#if weaponsReadiness}
              <span
                class="wpn-summary-pill"
                class:warn={!frame.wreck && !powerNotOnline && (weaponsReadiness.dry > 0 || weaponsReadiness.lowAmmo)}
                aria-label="weapon readiness summary"
                >{frame.wreck
                  ? "Offline"
                  : powerNotOnline
                    ? powerStarting
                      ? "Reactor starting"
                      : "Reactor offline"
                    : weaponsReadiness.summary}</span
              >
            {/if}
            {#if oddsFloorBadge}
              <span class="odds-floor-pill" aria-label="match odds floor">{oddsFloorBadge}</span>
            {/if}
          </div>
        {/if}
        {#if frame.seated && frame.rules.length > 0}
          <div class="rule-pills" aria-label="active rules">
            {#each frame.rules as rule (rule.slot)}
              <button
                type="button"
                class="inline-btn rule-pill"
                disabled={frame.wreck}
                title={`MIND RULE ${rule.slot} OFF`}
                onclick={() => app.helm(`MIND RULE ${rule.slot} OFF`)}
              >S{rule.slot} {rule.action} ×</button>
            {/each}
            <button
              type="button"
              class="inline-btn rule-clear-all"
              disabled={frame.wreck}
              title="Clear all active standing rules"
              onclick={clearAllStandingRules}>Clear All Rules</button
            >
          </div>
        {/if}
        {#each view.weapons as line, i (i)}
          {@const weapon = weaponForLine(line)}
          {#if weapon !== null}
            {@const fit = evaluateWeaponFit(weapon, frame.lock_range_m, frame.heat)}
            {@const cycleLbl = formatWeaponCycleCountdown(weapon)}
            {@const armedSpec = formatWeaponArmedSpec(weapon.armed)}
            {@const isBestWeapon = Boolean(
              !frame.wreck && !powerNotOnline && lockedDossier?.bestWeaponId && lockedDossier.bestWeaponId === weapon.id,
            )}
            <p class="line"><button
                type="button"
                class="weapon-btn"
                class:ready={!frame.wreck && !powerNotOnline && weapon.ready && !fit.outOfAmmo}
                class:cycling={!frame.wreck && !powerNotOnline && !weapon.ready && !fit.outOfAmmo}
                class:best={isBestWeapon}
                disabled={frame.wreck || powerNotOnline || fit.outOfAmmo || lockedDossier?.readsDead === true || lockedTargetFriendly}
                data-ready={!frame.wreck && !powerNotOnline && weapon.ready && !fit.outOfAmmo ? "true" : "false"}
                data-best={isBestWeapon ? "true" : undefined}
                style={!weapon.ready && !fit.outOfAmmo && weapon.ready_in_ms > 0
                  ? `--cooldown-pct: ${Math.min(100, Math.max(10, Math.round((weapon.ready_in_ms / 5000) * 100)))}%`
                  : undefined}
                title={frame.wreck
                  ? "Vehicle destroyed"
                  : powerNotOnline
                    ? powerStarting
                      ? "Reactor starting"
                      : "Reactor offline — click Startup"
                    : fit.outOfAmmo
                      ? `${weapon.id} out of ammo`
                      : lockedDossier?.readsDead
                        ? "Locked target is wrecked"
                        : lockedTargetFriendly
                          ? "Friendly target locked — fire blocked"
                          : lockedTargetNeutral
                            ? "Neutral target locked: press twice to fire"
                            : `FIRE ${weapon.id}`}
                onclick={() => {
                  if (mayFire()) app.helm(`FIRE ${weapon.id}`);
                }}>{line}</button></p>
            <div class="weapon-telemetry" data-weapon-id={weapon.id}>
              {#if isBestWeapon}
                <span class="best-wpn-pill" aria-label={`recommended best weapon ${weapon.id}`}
                  >Best</span
                >
              {/if}
              {#if weapon.rounds_max > 0}
                <span class="ammo-bar" title={`Ammo ${weapon.rounds}/${weapon.rounds_max}`}>
                  <span
                    class="ammo-fill"
                    class:low={fit.lowAmmo}
                    class:empty={fit.outOfAmmo}
                    style="width: {fit.ammoPct}%"
                  ></span>
                </span>
                {#if fit.outOfAmmo}
                  <span class="ammo-state-pill dry">Dry</span>
                {:else if fit.lowAmmo}
                  <span class="ammo-state-pill low">Low {weapon.rounds}/{weapon.rounds_max}</span>
                {/if}
              {/if}
              {#if cycleLbl}
                <span class="cycle-pill">{cycleLbl}</span>
              {/if}
              <span class="fit-pill" data-fit={fit.rangeFit}>{fit.rangeLabel}</span>
              {#if fit.isColdGun}
                <span class="heat-pill cold">Cold</span>
              {:else if fit.wouldOverheat}
                <span class="heat-pill overheat">+{fit.heatPerShot} heat · Overheat risk</span>
              {:else}
                <span class="heat-pill">+{fit.heatPerShot} heat</span>
              {/if}
              {#if armedSpec}
                <span class="armed-spec-pill" aria-label={`armed trigger for ${weapon.id}`}>{armedSpec}</span>
              {/if}
              <button
                type="button"
                class="inline-btn arm-btn"
                class:active={!frame.wreck && weapon.armed !== null}
                aria-pressed={!frame.wreck && weapon.armed !== null}
                disabled={frame.wreck || (!weapon.armed && (powerNotOnline || fit.outOfAmmo))}
                aria-label={weapon.armed ? `Disarm ${weapon.id}` : `Arm ${weapon.id}`}
                title={frame.wreck
                  ? "Vehicle destroyed"
                  : weapon.armed
                    ? `MIND RULE ${weapon.armed.slot} OFF`
                    : powerNotOnline
                      ? powerStarting
                        ? "Reactor starting"
                        : "Reactor offline — click Startup"
                      : fit.outOfAmmo
                        ? `${weapon.id} out of ammo`
                        : `FIRE ${weapon.id} WHEN odds >= ${effectiveFireRuleOdds}`}
                onclick={() => toggleWeaponArm(weapon)}
                >{weapon.armed ? `S${weapon.armed.slot} Disarm` : `Arm >=${effectiveFireRuleOdds}%`}</button
              >
            </div>
          {:else}
            <p class="line">{line}</p>
          {/if}
        {/each}
        <!-- 17b cut M5.5: the mind's four lines, the section's tail (in
             `(no weapon)`'s place on an unarmed hull). On the profile row each
             sealed profile the mind is NOT flying is a button that switches to
             `MIND PROFILE <name>`; the flown one is plain text, since the
             cockpit refuses a switch to it (the review's D4); the row's text
             is `mindLines`' own. -->
        {#each view.mind as line, i (i)}
          {#if i === 1 && view.profiles.length > 0}
            <p class="line mind profiles" title={line}>{#each view.profiles as profile, p (p)}<span
                  class="lead">{profile.lead}</span>{#if profile.active}<span class="flown"
                    >{profile.name}</span
                  >{:else}<button
                    type="button"
                    class="profile"
                    disabled={frame.wreck ||
                      frame.mind?.off === true ||
                      frame.mind?.class === "0" ||
                      isMindSwitchCoolingDown(frame.mind, frame.t_ms)}
                    title={frame.wreck
                      ? "Vehicle destroyed"
                      : frame.mind?.off === true || frame.mind?.class === "0"
                        ? "Mind is on ROM — profile switch unavailable"
                        : isMindSwitchCoolingDown(frame.mind, frame.t_ms)
                          ? "Mind profile switch cooling down"
                          : `MIND PROFILE ${profile.name}`}
                    onclick={() => app.helm(`MIND PROFILE ${profile.name}`)}>{profile.name}</button
                  >{/if}{/each}</p>
          {:else}
            <p class="line mind">{line}</p>
          {/if}
        {/each}
      </section>

      <section class="pane wide" aria-label="notices">
        <h4 class="pt">notices</h4>
        {#if allCombatEvents.length > 0}
          <div class="combat-events" aria-label="combat event flash">
            <div class="combat-event-filters" role="group" aria-label="filter combat events">
              {#each [
                { id: "all", label: "All" },
                { id: "hits", label: "Hits" },
                { id: "incoming", label: "Incoming" },
                { id: "alerts", label: "Alerts" },
              ] as const as gf (gf.id)}
                {@const evFilterEmpty =
                  gf.id !== "all" && groundEventCounts[gf.id] === 0 && groundEventFilter !== gf.id}
                <button
                  type="button"
                  class="inline-btn"
                  class:active={groundEventFilter === gf.id}
                  aria-pressed={groundEventFilter === gf.id}
                  disabled={evFilterEmpty}
                  title={evFilterEmpty ? "No matching combat events" : undefined}
                  onclick={() => (groundEventFilter = gf.id)}
                  >{gf.label}{groundEventCounts[gf.id] > 0 ? ` (${groundEventCounts[gf.id]})` : ""}</button
                >
              {/each}
            </div>
            {#if combatEvents.length > 0}
              {#each combatEvents as ev, idx (idx)}
                {@const evDesig =
                  ev.designator && /^[A-Za-z0-9._-]{1,32}$/.test(ev.designator) ? ev.designator : null}
                {@const evNonLockable =
                  evDesig !== null &&
                  frame.contacts.some(
                    (c) =>
                      c.designator.toLowerCase() === evDesig.toLowerCase() &&
                      (c.reads_dead || isFriendlyGroundContact(c) || isNeutralGroundContact(c)),
                  )}
                {#if evDesig !== null && !evNonLockable}
                  {@const evLocked =
                    (frame.lock_designator ?? "").toLowerCase() === evDesig.toLowerCase()}
                  <button
                    type="button"
                    class="event-pill clickable"
                    class:locked-ev={!frame.wreck && evLocked}
                    aria-pressed={!frame.wreck && evLocked}
                    disabled={frame.wreck || evLocked}
                    data-tone={ev.tone}
                    data-designator={evDesig}
                    title={frame.wreck ? "Vehicle destroyed" : evLocked ? `${evDesig} already locked` : `LOCK ${evDesig}`}
                    aria-label={`Lock ${evDesig} from ${ev.tag} event`}
                    onclick={() => app.helm(`LOCK ${evDesig}`)}
                    ><strong>{ev.tag}</strong> {ev.summary}</button
                  >
                {:else}
                  <span class="event-pill" data-tone={ev.tone}
                    ><strong>{ev.tag}</strong> {ev.summary}</span
                  >
                {/if}
              {/each}
            {:else}
              <span class="event-pill" data-tone="info">No matching events</span>
            {/if}
          </div>
        {/if}
        {#each view.notices.slice(-12) as line, i (i)}
          <p class="line dim">{line}</p>
        {/each}
        {#if view.notices.length === 0}
          <p class="muted">Nothing yet.</p>
        {/if}
      </section>
    </div>
    <ContextActionBar
      context="Ground Combat"
      slots={combatActionSlots}
      focusSummary={combatActionBarFocus.text}
      focusTone={combatActionBarFocus.tone}
      ariaLabel="ground combat action bar"
      compact={true}
    />
  {/if}
</div>

<style>
  .cockpit {
    height: 100%;
    overflow-y: auto;
    padding: 0.5rem 0.65rem;
    display: flex;
    flex-direction: column;
    gap: 0.5rem;
  }

  .top-deck {
    display: flex;
    flex-wrap: wrap;
    align-items: flex-start;
    gap: 0.5rem;
  }

  .side-column {
    flex: 1 1 18rem;
    min-width: 15rem;
    max-width: 28rem;
    display: flex;
    flex-direction: column;
    gap: 0.5rem;
  }

  .mapbox {
    min-width: 0;
    border: 1px solid var(--border);
    border-radius: 6px;
    background: var(--bg-panel);
    padding: 0.4rem 0.6rem;
  }

  .mapbox header {
    display: flex;
    align-items: center;
    gap: 0.4rem;
    font-family: var(--font-mono);
    font-size: 0.85rem;
  }

  .grow {
    flex: 1;
  }

  .map-hdr-pill {
    font-size: 0.72rem;
    font-weight: 700;
    padding: 0.08rem 0.32rem;
    border-radius: 3px;
    border: 1px solid var(--border);
  }

  .map-hdr-pill.lock {
    color: var(--error);
    border-color: var(--error);
  }

  .map-hdr-pill.unid {
    color: var(--warn);
    border-color: var(--warn);
  }

  .zoom {
    background: none;
    border: 1px solid var(--border);
    border-radius: 4px;
    color: var(--fg-muted);
    cursor: pointer;
    font: inherit;
    line-height: 1;
    padding: 0.05rem 0.4rem;
  }

  .zoom:hover {
    color: var(--fg);
  }

  .canvas-wrap {
    overflow: auto;
    max-height: 260px;
    margin: 0.3rem 0;
    display: flex;
    justify-content: center;
  }

  canvas {
    image-rendering: pixelated;
    display: block;
    background: var(--bg);
    cursor: pointer;
    width: auto;
    height: auto;
  }

  .legendline {
    margin: 0;
    font-family: var(--font-mono);
    font-size: 0.78rem;
    color: var(--fg-muted);
    white-space: pre-wrap;
  }

  .legend-btn {
    background: none;
    border: none;
    border-bottom: 1px dotted var(--border);
    color: var(--fg-muted);
    cursor: pointer;
    font: inherit;
    padding: 0;
  }

  .legend-btn:hover {
    color: var(--accent, #6aa0ff);
  }

  .legend-btn.active {
    color: #5eead4;
    border-bottom-color: #2dd4bf;
    font-weight: 600;
  }

  .panes {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(14rem, 1fr));
    gap: 0.5rem;
    align-items: start;
  }

  .pane {
    display: flex;
    flex-direction: column;
    gap: 0.15rem;
    padding: 0.45rem 0.6rem;
    border: 1px solid var(--border);
    border-radius: 6px;
    background: var(--bg-panel);
    min-width: 0;
    max-height: 38vh;
    overflow-y: auto;
    overflow-x: auto;
  }

  .contacts-pane {
    max-height: 24vh;
  }

  .pane.full {
    grid-column: 1 / -1;
  }

  .pane.wide {
    grid-column: span 2;
  }

  .pt {
    margin: 0 0 0.1rem;
    font-size: 0.72rem;
    letter-spacing: 0.08em;
    text-transform: uppercase;
    color: var(--fg-muted);
    font-weight: 600;
  }

  .line {
    margin: 0;
    font-family: var(--font-mono);
    font-size: 0.82rem;
    white-space: pre;
  }

  .status-row {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.35rem;
  }

  .inline-btn {
    background: none;
    border: 1px solid var(--border);
    border-radius: 4px;
    color: var(--fg-muted);
    cursor: pointer;
    font-family: var(--font-mono);
    font-size: 0.72rem;
    padding: 0.05rem 0.4rem;
    line-height: 1.2;
    white-space: nowrap;
  }

  .inline-btn:hover {
    color: var(--fg);
    border-color: var(--fg-muted);
  }

  .inline-btn.active {
    color: var(--fg);
    border-color: var(--accent, #6aa0ff);
    background: var(--bg-input);
  }

  .speed-control {
    display: flex;
    align-items: center;
    gap: 0.35rem;
    margin: 0.05rem 0 0.1rem;
  }

  .speed-slider {
    width: 100%;
    accent-color: var(--accent, #6aa0ff);
    cursor: pointer;
  }

  .throttle-gauge {
    display: flex;
    align-items: center;
    gap: 0.4rem;
    margin: 0.05rem 0 0.2rem;
    font-size: 0.72rem;
    font-family: var(--font-mono);
  }

  .throttle-track {
    flex: 1;
    height: 5px;
    border-radius: 3px;
    background: rgba(148, 163, 184, 0.2);
    overflow: hidden;
  }

  .throttle-fill {
    display: block;
    height: 100%;
    border-radius: 3px;
    background: #38bdf8;
    transition: width 120ms ease;
  }

  .throttle-gauge[data-gear="flank"] .throttle-fill {
    background: #34d399;
  }

  .throttle-gauge[data-gear="rev"] .throttle-fill {
    background: #f59e0b;
  }

  .throttle-gauge[data-gear="immobile"] .throttle-lbl {
    color: #f87171;
  }

  .throttle-lbl {
    min-width: 5.5rem;
    text-align: right;
    color: var(--fg-muted);
    font-weight: 700;
  }

  .dossier-weapon-odds {
    display: flex;
    flex-wrap: wrap;
    gap: 0.25rem;
    margin-top: 0.22rem;
  }

  .wpn-odds-chip {
    border: 1px solid rgba(148, 163, 184, 0.35);
    background: rgba(15, 23, 42, 0.72);
    color: #cbd5e1;
    border-radius: 3px;
    padding: 0.06rem 0.34rem;
    font-family: var(--font-mono);
    font-size: 0.68rem;
    font-weight: 700;
    cursor: pointer;
  }

  .wpn-odds-chip[data-tone="high"] {
    border-color: rgba(52, 211, 153, 0.6);
    color: #6ee7b7;
  }

  .wpn-odds-chip[data-tone="mid"] {
    border-color: rgba(251, 191, 36, 0.55);
    color: #fde68a;
  }

  .wpn-odds-chip[data-tone="low"] {
    border-color: rgba(248, 113, 113, 0.5);
    color: #fca5a5;
  }

  .wf-controls {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.25rem;
    margin: 0.1rem 0 0.2rem;
    font-family: var(--font-mono);
    font-size: 0.75rem;
  }

  .volley-btn.overheat-risk {
    border-color: #ef4444;
    color: #fecaca;
    background: rgba(153, 27, 27, 0.42);
  }

  .wpn-summary-pill {
    padding: 0.05rem 0.35rem;
    border-radius: 4px;
    border: 1px solid #2b4e3f;
    background: #0b1f18;
    color: #86efac;
    font-size: 0.7rem;
  }

  .wpn-summary-pill.warn {
    border-color: #d97706;
    background: #241908;
    color: #fde68a;
  }

  .odds-floor-pill {
    padding: 0.05rem 0.35rem;
    border-radius: 4px;
    border: 1px solid rgba(251, 191, 36, 0.55);
    background: rgba(120, 53, 15, 0.28);
    color: #fde68a;
    font-size: 0.7rem;
    font-weight: 600;
  }

  .cycle-pill {
    border-radius: 3px;
    padding: 0.04rem 0.32rem;
    border: 1px solid rgba(56, 189, 248, 0.55);
    background: rgba(12, 74, 110, 0.28);
    color: #bae6fd;
    font-size: 0.69rem;
    line-height: 1.25;
  }

  .ammo-state-pill {
    border-radius: 3px;
    padding: 0.04rem 0.32rem;
    font-size: 0.69rem;
    line-height: 1.25;
    font-weight: 600;
  }

  .ammo-state-pill.dry {
    border: 1px solid rgba(248, 113, 113, 0.7);
    background: rgba(127, 29, 29, 0.34);
    color: #fecaca;
  }

  .ammo-state-pill.low {
    border: 1px solid rgba(251, 191, 36, 0.65);
    background: rgba(120, 53, 15, 0.32);
    color: #fde68a;
  }

  .objective-pill {
    padding: 0.05rem 0.42rem;
    border-radius: 4px;
    border: 1px solid #38bdf8;
    background: #0c1f33;
    color: #bae6fd;
    font-family: var(--font-mono);
    font-size: 0.72rem;
  }

  .objective-pill.on-point {
    border-color: #10b981;
    background: #0a241a;
    color: #86efac;
    font-weight: 600;
  }

  .sensor-tally-pill {
    padding: 0.05rem 0.42rem;
    border-radius: 4px;
    border: 1px solid var(--border);
    background: rgba(15, 23, 42, 0.55);
    color: #cbd5e1;
    font-family: var(--font-mono);
    font-size: 0.72rem;
  }

  .rule-pills {
    display: flex;
    flex-wrap: wrap;
    gap: 0.25rem;
    margin: 0.05rem 0 0.15rem;
  }

  .rule-pill:hover {
    color: var(--error);
    border-color: var(--error);
  }

  .wf-select {
    background: var(--bg-input);
    border: 1px solid var(--border);
    border-radius: 4px;
    color: var(--fg);
    font: inherit;
    padding: 0.05rem 0.25rem;
  }

  .wf-slider {
    flex: 1 1 3.5rem;
    min-width: 3.5rem;
    accent-color: var(--accent, #6aa0ff);
    cursor: pointer;
  }

  .wf-odds {
    color: var(--fg-muted);
    min-width: 2.6rem;
  }

  .weapon-btn {
    background: none;
    border: none;
    border-bottom: 1px dotted var(--border);
    color: var(--fg);
    cursor: pointer;
    font: inherit;
    padding: 0.05rem 0.2rem;
    border-radius: 3px;
    text-align: left;
    white-space: pre;
    display: inline-block;
  }

  .weapon-btn.ready {
    border-left: 2px solid var(--success);
    padding-left: 0.3rem;
  }

  .weapon-btn.best {
    border-left: 3px solid #34d399;
    background: rgba(16, 185, 129, 0.14);
    color: #d1fae5;
    font-weight: 700;
  }

  .weapon-btn.cycling {
    border-left: 2px solid var(--warn);
    padding-left: 0.3rem;
    background: linear-gradient(
      90deg,
      rgba(232, 194, 104, 0.18) var(--cooldown-pct, 30%),
      transparent var(--cooldown-pct, 30%)
    );
  }

  .weapon-btn:hover {
    color: var(--accent, #6aa0ff);
  }

  .damage-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(7.2rem, 1fr));
    gap: 0.2rem 0.45rem;
  }

  .damage-section {
    min-width: 0;
  }

  .damage-head {
    display: flex;
    justify-content: space-between;
    align-items: baseline;
    gap: 0.2rem;
    font-size: 0.75rem;
  }

  .rowid {
    display: inline-block;
    min-width: 0;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .detachment-actions {
    display: flex;
    flex-wrap: wrap;
    gap: 0.35rem;
    margin-top: 0.3rem;
  }

  .cond {
    color: var(--fg-muted);
    display: inline-block;
    min-width: 0;
  }

  .frac {
    color: var(--fg-muted);
  }

  .facets {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 0.04rem 0.3rem;
    margin-left: 0.15rem;
  }

  .facet {
    min-width: 0;
  }

  .barlabel {
    font-family: var(--font-mono);
    font-size: 0.72rem;
    color: var(--fg-muted);
  }

  .contact {
    display: flex;
    align-items: baseline;
    gap: 0.4rem;
    padding: 0.05rem 0.2rem;
    border-radius: 3px;
    border-left: 2px solid transparent;
  }

  .contact[data-relation="hostile"] {
    border-left-color: rgba(248, 113, 113, 0.72);
  }

  .contact[data-relation="friendly"] {
    border-left-color: rgba(96, 165, 250, 0.72);
  }

  .contact[data-relation="unknown"] {
    border-left-color: rgba(251, 191, 36, 0.62);
  }

  .contact[data-relation="wreck"] {
    opacity: 0.65;
    border-left-color: rgba(148, 163, 184, 0.45);
  }

  .ct-tag {
    font-size: 0.66rem;
    font-weight: 700;
    padding: 0.01rem 0.24rem;
    border-radius: 3px;
    line-height: 1.2;
  }

  .ct-tag.rear {
    border: 1px solid rgba(52, 211, 153, 0.6);
    background: rgba(6, 95, 70, 0.32);
    color: #6ee7b7;
  }

  .ct-tag.crit {
    border: 1px solid rgba(251, 146, 60, 0.68);
    background: rgba(154, 52, 18, 0.34);
    color: #fed7aa;
  }

  .ct-tag.stale {
    border: 1px solid rgba(250, 204, 21, 0.62);
    background: rgba(113, 63, 18, 0.34);
    color: #fde68a;
  }

  .ct-tag.move {
    color: #7dd3fc;
    padding: 0;
  }

  .ct-tag.arc {
    border: 1px solid rgba(125, 211, 252, 0.45);
    background: rgba(14, 116, 144, 0.2);
    color: #bae6fd;
  }

  .ct-tag.clock {
    border: 1px solid rgba(148, 163, 184, 0.35);
    background: rgba(30, 41, 59, 0.35);
    color: #cbd5e1;
  }

  .contact-controls {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.25rem;
    margin-bottom: 0.2rem;
  }

  .best-lock-btn {
    border-color: rgba(248, 113, 113, 0.55);
    color: #fca5a5;
  }

  .contact.locked {
    border-left: 2px solid var(--accent, #6aa0ff);
    background: rgba(110, 168, 254, 0.12);
    padding-left: 0.35rem;
  }

  .desig {
    background: none;
    border: none;
    border-bottom: 1px dotted var(--border);
    color: var(--accent);
    cursor: pointer;
    font-family: var(--font-mono);
    font-size: 0.82rem;
    padding: 0;
    min-width: 2.5rem;
    text-align: left;
  }

  /* 17b cut M5.5's review: a little air between the last weapon line and the
     mind's first, so the tail does not read as one more weapon (on an unarmed
     hull it follows the heading and takes none). */
  .line:not(.mind) + .line.mind {
    margin-top: 0.35rem;
  }

  /* 17b cut M5.5: a sealed profile on the mind tail's profile row. */
  .profile {
    background: none;
    border: none;
    border-bottom: 1px dotted var(--border);
    color: var(--accent);
    cursor: pointer;
    font: inherit;
    padding: 0;
  }

  /* The profile the mind flies: named, not offered (a switch to it is refused). */
  .flown {
    font-weight: 600;
  }

  .detail {
    font-family: var(--font-mono);
    font-size: 0.82rem;
    flex: 1;
    white-space: pre;
  }

  .scanbtn {
    background: none;
    border: 1px solid var(--border);
    border-radius: 999px;
    color: var(--fg-muted);
    cursor: pointer;
    font: inherit;
    font-size: 0.7rem;
    padding: 0 0.45rem;
  }

  .chips {
    display: flex;
    flex-wrap: wrap;
    gap: 0.2rem;
    margin: 0 0 0.25rem 0.5rem;
  }

  .chip {
    border-radius: 3px;
    font-family: var(--font-mono);
    font-size: 0.72rem;
    padding: 0 0.3rem;
    border: 1px solid var(--border);
  }

  .chip[data-band="green"] {
    color: var(--success);
  }

  .chip[data-band="yellow"] {
    color: var(--warn);
  }

  .chip[data-band="red"] {
    color: var(--error);
  }

  .chip[data-band="destroyed"] {
    color: var(--error);
    opacity: 0.6;
    text-decoration: line-through;
  }

  .muted {
    color: var(--fg-muted);
    font-size: 0.85rem;
    margin: 0;
  }

  .dim {
    color: var(--fg-muted);
  }

  .pad {
    padding: 0.8rem;
  }

  .ship-sim-banner {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 0.45rem 0.9rem;
    padding: 0.34rem 0.65rem;
    margin-bottom: 0.35rem;
    border: 1px solid rgba(56, 189, 248, 0.45);
    border-left: 3px solid #38bdf8;
    border-radius: 5px;
    background: rgba(8, 24, 38, 0.92);
    font-family: var(--font-mono);
    font-size: 0.76rem;
    color: #dbeafe;
  }

  .ship-sim-left,
  .ship-sim-right {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.4rem;
  }

  .ship-sim-tag {
    font-size: 0.66rem;
    font-weight: 800;
    letter-spacing: 0.05em;
    padding: 0.05rem 0.35rem;
    border-radius: 3px;
    background: #38bdf8;
    color: #082f49;
  }

  .ship-sim-meta {
    color: #93c5fd;
  }

  .ship-sim-pb {
    color: #fde047;
    font-weight: 700;
  }

  .ship-sim-pace {
    color: #6ee7b7;
    font-weight: 700;
  }

  .ship-sim-pace.behind {
    color: #fbbf24;
  }

  .ship-sim-docked {
    color: #6ee7b7;
  }

  .target-dossier {
    display: flex;
    flex-direction: column;
    gap: 0.28rem;
    padding: 0.45rem 0.6rem;
    border: 1px solid rgba(110, 168, 254, 0.45);
    border-left: 3px solid var(--accent, #6aa0ff);
    border-radius: 6px;
    background: var(--bg-panel);
    font-family: var(--font-mono);
    font-size: 0.76rem;
  }

  .dossier-head,
  .dossier-metrics,
  .dossier-actions {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.35rem;
  }

  .dossier-desig {
    color: #fde047;
  }

  .dossier-class {
    color: var(--fg-muted);
  }

  .aspect-badge,
  .dossier-state,
  .fit-pill,
  .heat-pill,
  .event-pill {
    border-radius: 3px;
    padding: 0.04rem 0.32rem;
    border: 1px solid var(--border);
    font-size: 0.69rem;
    line-height: 1.25;
  }

  .aspect-badge[data-tone="advantage"] {
    color: var(--success);
    border-color: var(--success);
  }

  .aspect-badge[data-tone="caution"] {
    color: var(--warn);
    border-color: var(--warn);
  }

  .dossier-state.dead {
    color: var(--error);
    border-color: var(--error);
  }

  .dossier-state.moving {
    color: #38bdf8;
    border-color: rgba(56, 189, 248, 0.5);
  }

  .dossier-state.friendly {
    color: #7dd3fc;
    border-color: rgba(56, 189, 248, 0.65);
    background: rgba(14, 116, 144, 0.25);
  }

  .dossier-state.neutral {
    color: #cbd5e1;
    border-color: rgba(148, 163, 184, 0.6);
    background: rgba(51, 65, 85, 0.35);
  }

  .target-dossier[data-relation="friendly"] .dossier-desig {
    color: #7dd3fc;
  }

  .target-dossier[data-relation="neutral"] .dossier-desig {
    color: #cbd5e1;
  }

  .dossier-odds {
    color: #6ee7b7;
    font-weight: 600;
  }

  .dossier-best {
    color: #93c5fd;
  }

  .dossier-range-advice {
    font-size: 0.72rem;
    font-weight: 600;
    padding: 0.05rem 0.35rem;
    border-radius: 3px;
    border: 1px solid rgba(110, 231, 183, 0.45);
    color: #6ee7b7;
    background: rgba(16, 185, 129, 0.14);
  }

  .dossier-range-advice[data-tone="close"] {
    border-color: rgba(251, 191, 36, 0.55);
    color: #fde68a;
    background: rgba(245, 158, 11, 0.16);
  }

  .dossier-stale {
    font-size: 0.72rem;
    font-weight: 700;
    padding: 0.05rem 0.35rem;
    border-radius: 3px;
    border: 1px solid rgba(251, 146, 60, 0.65);
    color: #fed7aa;
    background: rgba(194, 65, 12, 0.28);
  }

  .dossier-cover {
    font-size: 0.72rem;
    font-weight: 700;
    padding: 0.05rem 0.35rem;
    border-radius: 3px;
    border: 1px solid rgba(251, 191, 36, 0.55);
    color: #fde68a;
    background: rgba(146, 64, 14, 0.28);
  }

  .dossier-scan-age {
    font-size: 0.72rem;
    font-weight: 600;
    padding: 0.05rem 0.32rem;
    border-radius: 3px;
    border: 1px solid var(--border);
    color: var(--muted);
  }

  .dossier-scan-age[data-stale="true"] {
    border-color: rgba(251, 191, 36, 0.65);
    color: #fde68a;
  }

  .standing-order-pill {
    font-family: var(--font-mono);
    font-size: 0.72rem;
    font-weight: 600;
    padding: 0.1rem 0.42rem;
    border-radius: 4px;
    border: 1px solid rgba(250, 204, 21, 0.55);
    background: rgba(161, 98, 7, 0.24);
    color: #fef08a;
  }

  .standing-order-pill.hold-fire {
    border-color: rgba(251, 146, 60, 0.7);
    color: #fed7aa;
  }

  .armor-advisory-pill {
    font-family: var(--font-mono);
    font-size: 0.72rem;
    font-weight: 600;
    padding: 0.1rem 0.42rem;
    border-radius: 4px;
    border: 1px solid rgba(110, 231, 183, 0.45);
    background: rgba(6, 78, 59, 0.25);
    color: #a7f3d0;
  }

  .armor-advisory-pill.critical {
    border-color: rgba(248, 113, 113, 0.7);
    background: rgba(153, 27, 27, 0.32);
    color: #fecaca;
  }

  .threat-advisory-btn {
    border-color: rgba(251, 191, 36, 0.55);
    color: #fde68a;
  }

  .threat-advisory-btn.danger {
    border-color: rgba(248, 113, 113, 0.78);
    background: rgba(153, 27, 27, 0.35);
    color: #fecaca;
    font-weight: 700;
  }

  .rear-opp-btn {
    border-color: rgba(52, 211, 153, 0.65);
    background: rgba(6, 95, 70, 0.28);
    color: #6ee7b7;
    font-weight: 600;
  }

  .crippled-opp-btn {
    border-color: rgba(251, 146, 60, 0.72);
    background: rgba(154, 52, 18, 0.34);
    color: #fed7aa;
    font-weight: 700;
  }

  .unscanned-pill {
    padding: 0.06rem 0.38rem;
    border-radius: 4px;
    border: 1px solid rgba(56, 189, 248, 0.65);
    background: rgba(12, 74, 110, 0.3);
    color: #bae6fd;
    font-size: 0.7rem;
    font-weight: 600;
  }

  .scope-status-pill {
    padding: 0.06rem 0.38rem;
    border-radius: 4px;
    border: 1px solid rgba(52, 211, 153, 0.45);
    background: rgba(6, 78, 59, 0.25);
    color: #a7f3d0;
    font-size: 0.7rem;
    font-weight: 600;
  }

  .scope-status-pill[data-tone="warn"] {
    border-color: rgba(251, 191, 36, 0.65);
    background: rgba(120, 53, 15, 0.3);
    color: #fde68a;
  }

  .scope-status-pill[data-tone="hostile"] {
    border-color: rgba(248, 113, 113, 0.72);
    background: rgba(127, 29, 29, 0.34);
    color: #fecaca;
  }

  .mode-pill {
    padding: 0.06rem 0.36rem;
    border-radius: 4px;
    border: 1px solid rgba(148, 163, 184, 0.45);
    background: rgba(30, 41, 59, 0.45);
    color: #cbd5e1;
    font-size: 0.7rem;
    font-weight: 600;
  }

  .mind-status-pill {
    padding: 0.06rem 0.38rem;
    border-radius: 4px;
    border: 1px solid rgba(56, 189, 248, 0.5);
    background: rgba(12, 74, 110, 0.3);
    color: #bae6fd;
    font-size: 0.7rem;
    font-weight: 600;
  }

  .mind-status-pill.rom {
    border-color: rgba(251, 146, 60, 0.72);
    background: rgba(154, 52, 18, 0.36);
    color: #fed7aa;
    font-weight: 700;
  }

  .motor-status-pill {
    padding: 0.06rem 0.4rem;
    border-radius: 4px;
    border: 1px solid rgba(56, 189, 248, 0.65);
    background: rgba(12, 74, 110, 0.38);
    color: #7dd3fc;
    font-size: 0.7rem;
    font-weight: 700;
  }

  .motor-status-pill[data-state="arrived"] {
    border-color: rgba(52, 211, 153, 0.65);
    background: rgba(6, 78, 59, 0.38);
    color: #6ee7b7;
  }

  .motor-status-pill[data-state="no_route"] {
    border-color: rgba(251, 191, 36, 0.72);
    background: rgba(120, 53, 15, 0.4);
    color: #fde68a;
  }

  .posture-status-pill {
    padding: 0.06rem 0.38rem;
    border-radius: 4px;
    border: 1px solid rgba(125, 211, 252, 0.45);
    background: rgba(15, 23, 42, 0.5);
    color: #bae6fd;
    font-size: 0.7rem;
    font-weight: 600;
  }

  .force-balance-pill {
    padding: 0.06rem 0.38rem;
    border-radius: 4px;
    border: 1px solid rgba(148, 163, 184, 0.5);
    background: rgba(30, 41, 59, 0.48);
    color: #e2e8f0;
    font-size: 0.7rem;
    font-weight: 700;
  }

  .force-balance-pill[data-tone="advantage"] {
    border-color: rgba(52, 211, 153, 0.65);
    background: rgba(6, 78, 59, 0.42);
    color: #6ee7b7;
  }

  .force-balance-pill[data-tone="danger"] {
    border-color: rgba(248, 113, 113, 0.75);
    background: rgba(153, 27, 27, 0.44);
    color: #fecaca;
  }

  .det-roster-pill {
    padding: 0.06rem 0.38rem;
    border-radius: 4px;
    border: 1px solid rgba(96, 165, 250, 0.55);
    background: rgba(30, 58, 138, 0.34);
    color: #bfdbfe;
    font-size: 0.71rem;
    font-weight: 600;
  }

  .ground-compass-tape {
    display: flex;
    align-items: center;
    gap: 0.5rem;
    padding: 0.16rem 0.5rem;
    border: 1px solid var(--border);
    border-radius: 5px;
    background: rgba(8, 16, 28, 0.88);
    font-family: var(--font-mono);
    font-size: 0.72rem;
  }

  .compass-hdg-pill {
    color: #7dd3fc;
    font-weight: 700;
    white-space: nowrap;
    min-width: 4.1rem;
  }

  .compass-track {
    position: relative;
    flex: 1;
    height: 1.15rem;
    overflow: hidden;
    border-top: 1px solid rgba(56, 189, 248, 0.25);
    border-bottom: 1px solid rgba(56, 189, 248, 0.25);
  }

  .compass-center-notch {
    position: absolute;
    left: 50%;
    top: 0;
    bottom: 0;
    width: 1px;
    background: rgba(125, 211, 252, 0.7);
    transform: translateX(-50%);
  }

  .compass-tick {
    position: absolute;
    top: 50%;
    transform: translate(-50%, -50%);
    color: #64748b;
    font-size: 0.65rem;
  }

  .compass-tick.cardinal {
    color: #cbd5e1;
    font-weight: 700;
  }

  .compass-pip {
    position: absolute;
    top: 50%;
    transform: translate(-50%, -50%);
    font-size: 0.72rem;
    line-height: 1;
  }

  .compass-pip.locked {
    color: #f87171;
  }

  .compass-pip.objective {
    color: #facc15;
  }

  .compass-pip.clamped {
    opacity: 0.85;
  }

  .hull-integrity-bar {
    display: flex;
    align-items: center;
    gap: 0.45rem;
    font-family: var(--font-mono);
    font-size: 0.72rem;
    font-weight: 700;
    color: #86efac;
    margin-bottom: 0.2rem;
  }

  .hull-integrity-bar[data-tone="warn"] {
    color: #fde047;
  }

  .hull-integrity-bar[data-tone="critical"] {
    color: #fca5a5;
  }

  .hull-int-lbl {
    white-space: nowrap;
  }

  .hull-int-track {
    flex: 1;
    height: 6px;
    border-radius: 3px;
    background: rgba(15, 23, 42, 0.75);
    overflow: hidden;
  }

  .hull-int-fill {
    height: 100%;
    background: #34d399;
  }

  .hull-integrity-bar[data-tone="warn"] .hull-int-fill {
    background: #eab308;
  }

  .hull-integrity-bar[data-tone="critical"] .hull-int-fill {
    background: #ef4444;
  }

  .damage-summary {
    font-size: 0.7rem;
    color: #94a3b8;
    margin-bottom: 0.25rem;
    font-weight: 600;
  }

  .damage-pane[data-impact="hit"] {
    box-shadow: inset 0 0 0 1px rgba(251, 146, 60, 0.75);
  }

  .damage-pane[data-impact="breach"],
  .damage-pane[data-impact="disabled"] {
    box-shadow: inset 0 0 0 2px rgba(248, 113, 113, 0.9);
  }

  .impact-banner {
    margin-bottom: 0.25rem;
    padding: 0.12rem 0.4rem;
    border-radius: 4px;
    border: 1px solid rgba(251, 146, 60, 0.72);
    background: rgba(154, 52, 18, 0.35);
    color: #fed7aa;
    font-size: 0.72rem;
    font-weight: 700;
  }

  .impact-banner[data-kind="breach"],
  .impact-banner[data-kind="disabled"] {
    border-color: rgba(248, 113, 113, 0.85);
    background: rgba(153, 27, 27, 0.45);
    color: #fecaca;
  }

  .damage-summary.crit {
    color: #fca5a5;
  }

  .dossier-arc {
    color: #7dd3fc;
    font-weight: 600;
  }

  .dossier-clock {
    color: #fde68a;
    font-weight: 600;
  }

  .pending-order-banner {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 0.45rem;
    padding: 0.28rem 0.55rem;
    margin-bottom: 0.35rem;
    border-radius: 5px;
    border: 1px solid rgba(251, 191, 36, 0.72);
    background: rgba(146, 64, 14, 0.38);
    color: #fef3c7;
    font-family: var(--font-mono);
    font-size: 0.74rem;
  }

  .pending-order-text {
    font-weight: 700;
  }

  .pending-order-actions {
    display: flex;
    align-items: center;
    gap: 0.3rem;
  }

  .inline-btn.ack-wilco {
    border-color: rgba(52, 211, 153, 0.7);
    background: rgba(6, 95, 70, 0.45);
    color: #a7f3d0;
    font-weight: 700;
  }

  .inline-btn.ack-decline {
    border-color: rgba(248, 113, 113, 0.65);
    background: rgba(127, 29, 29, 0.4);
    color: #fecaca;
  }

  .catchup-banner {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.5rem;
    padding: 0.25rem 0.55rem;
    margin-bottom: 0.35rem;
    border-radius: 5px;
    border: 1px solid rgba(56, 189, 248, 0.5);
    background: rgba(12, 74, 110, 0.35);
    color: #e0f2fe;
    font-family: var(--font-mono);
    font-size: 0.74rem;
  }

  .catchup-text {
    font-weight: 600;
  }

  .dossier-fatal {
    color: #fca5a5;
    font-size: 0.72rem;
  }

  .dossier-vital-crit {
    color: #fecaca;
    background: rgba(185, 28, 28, 0.38);
    border: 1px solid rgba(248, 113, 113, 0.75);
    border-radius: 4px;
    padding: 0.08rem 0.38rem;
    font-size: 0.72rem;
    font-weight: 700;
    align-self: flex-start;
  }

  .thermal-meter {
    display: flex;
    flex-direction: column;
    gap: 0.16rem;
    margin: 0.18rem 0 0.25rem;
    font-family: var(--font-mono);
    font-size: 0.71rem;
  }

  .receiver-jam-banner {
    display: flex;
    flex-direction: column;
    gap: 0.16rem;
    margin: 0.18rem 0 0.24rem;
    padding: 0.24rem 0.42rem;
    border-radius: 5px;
    border: 1px solid #d97706;
    background: rgba(120, 53, 15, 0.22);
    color: #fde68a;
    font-family: var(--font-mono);
    font-size: 0.71rem;
  }

  .receiver-jam-banner[data-tone="critical"] {
    border-color: #ef4444;
    background: rgba(127, 29, 29, 0.3);
    color: #fecaca;
  }

  .receiver-jam-head {
    display: flex;
    justify-content: space-between;
    gap: 0.4rem;
    font-weight: 700;
  }

  .receiver-jam-track {
    height: 4px;
    border-radius: 999px;
    background: rgba(15, 23, 42, 0.7);
    overflow: hidden;
  }

  .receiver-jam-fill {
    height: 100%;
    background: #fbbf24;
  }

  .receiver-jam-banner[data-tone="critical"] .receiver-jam-fill {
    background: #f87171;
  }

  .thermal-track {
    position: relative;
    height: 7px;
    border-radius: 999px;
    background: rgba(148, 163, 184, 0.18);
    overflow: hidden;
  }

  .thermal-volley,
  .thermal-fill {
    position: absolute;
    inset: 0 auto 0 0;
    border-radius: 999px;
  }

  .thermal-volley {
    background: rgba(251, 191, 36, 0.42);
  }

  .thermal-volley.overheat {
    background: rgba(248, 113, 113, 0.58);
  }

  .thermal-fill {
    background: #38bdf8;
  }

  .thermal-meter[data-tone="warm"] .thermal-fill {
    background: #fbbf24;
  }

  .thermal-meter[data-tone="critical"] .thermal-fill,
  .thermal-meter[data-tone="overheat"] .thermal-fill {
    background: #f87171;
  }

  .thermal-caption {
    display: flex;
    justify-content: space-between;
    gap: 0.4rem;
    color: var(--fg-muted);
  }

  .thermal-alert {
    color: var(--error);
    font-weight: 600;
  }

  .weapon-telemetry {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.28rem;
    margin: 0.04rem 0 0.22rem 0.4rem;
    font-family: var(--font-mono);
  }

  .ammo-bar {
    display: inline-block;
    width: 2.8rem;
    height: 5px;
    border-radius: 999px;
    background: rgba(148, 163, 184, 0.2);
    overflow: hidden;
  }

  .ammo-fill {
    display: block;
    height: 100%;
    background: var(--success);
  }

  .ammo-fill.low {
    background: var(--warn);
  }

  .ammo-fill.empty {
    background: var(--error);
  }

  .fit-pill[data-fit="close"] {
    color: var(--success);
    border-color: var(--success);
  }

  .fit-pill[data-fit="effective"] {
    color: #38bdf8;
    border-color: rgba(56, 189, 248, 0.5);
  }

  .fit-pill[data-fit="far"] {
    color: var(--warn);
    border-color: var(--warn);
  }

  .fit-pill[data-fit="out_of_range"] {
    color: var(--error);
    border-color: var(--error);
  }

  .heat-pill {
    color: var(--fg-muted);
  }

  .heat-pill.cold {
    color: #7dd3fc;
  }

  .heat-pill.overheat {
    color: var(--error);
    border-color: var(--error);
  }

  .armed-spec-pill {
    font-size: 0.67rem;
    padding: 0.04rem 0.36rem;
    border-radius: 4px;
    border: 1px solid #38bdf8;
    background: rgba(14, 116, 144, 0.2);
    color: #bae6fd;
    font-weight: 600;
  }

  .best-wpn-pill {
    font-size: 0.67rem;
    font-weight: 700;
    padding: 0.04rem 0.36rem;
    border-radius: 4px;
    border: 1px solid #34d399;
    background: rgba(16, 185, 129, 0.22);
    color: #6ee7b7;
  }

  .arm-btn {
    margin-left: auto;
    font-size: 0.68rem;
  }

  .combat-events {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.25rem;
    margin-bottom: 0.25rem;
    font-family: var(--font-mono);
  }

  .combat-event-filters {
    display: inline-flex;
    align-items: center;
    gap: 0.2rem;
  }

  .wf-presets {
    display: inline-flex;
    align-items: center;
    gap: 0.18rem;
  }

  .event-pill[data-tone="kill"],
  .event-pill[data-tone="crit"] {
    color: #fde047;
    border-color: rgba(253, 224, 71, 0.55);
  }

  .event-pill[data-tone="hit"] {
    color: var(--success);
    border-color: var(--success);
  }

  .event-pill[data-tone="incoming"] {
    color: var(--error);
    border-color: var(--error);
  }

  .event-pill[data-tone="warn"] {
    color: var(--warn);
    border-color: var(--warn);
  }

  .event-pill.clickable {
    background: transparent;
    font: inherit;
    font-size: 0.69rem;
    cursor: pointer;
  }

  .event-pill.clickable:hover:not(:disabled) {
    background: rgba(56, 189, 248, 0.14);
  }

  .event-pill.clickable.locked-ev {
    box-shadow: 0 0 0 1px rgba(251, 191, 36, 0.55);
  }

  .squad-tactics-bar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 0.4rem 0.8rem;
    padding: 0.3rem 0.55rem;
    border: 1px solid var(--border);
    border-radius: 6px;
    background: var(--bg-panel);
    font-family: var(--font-mono);
    font-size: 0.72rem;
  }

  .tactics-group {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.28rem;
  }

  .tactics-lbl {
    color: var(--fg-muted);
    font-weight: 600;
    margin-right: 0.15rem;
  }

  .mobility-presets,
  .terrain-intel {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.24rem;
    margin: 0.12rem 0;
    font-family: var(--font-mono);
    font-size: 0.71rem;
  }

  .preset-sep {
    color: var(--border);
    margin: 0 0.08rem;
  }

  .terrain-pill {
    border-radius: 3px;
    padding: 0.04rem 0.32rem;
    border: 1px solid var(--border);
    color: var(--fg-muted);
  }

  .terrain-pill[data-tone="cover"] {
    color: var(--success);
    border-color: var(--success);
  }

  .terrain-pill[data-tone="rough"] {
    color: var(--warn);
    border-color: var(--warn);
  }

  .terrain-pill[data-tone="hazard"] {
    color: var(--error);
    border-color: var(--error);
  }

  .sec-bar,
  .facet-bar {
    width: 100%;
    height: 4px;
    border-radius: 999px;
    background: rgba(148, 163, 184, 0.18);
    overflow: hidden;
    margin: 0.08rem 0 0.14rem;
  }

  .facet-bar {
    height: 3px;
    margin: 0.04rem 0 0.08rem;
  }

  .sec-bar-fill,
  .facet-bar-fill {
    height: 100%;
    border-radius: 999px;
    background: var(--success);
  }

  .sec-bar-fill[data-tone="warn"],
  .facet-bar-fill[data-tone="warn"] {
    background: var(--warn);
  }

  .sec-bar-fill[data-tone="critical"],
  .facet-bar-fill[data-tone="critical"],
  .sec-bar-fill[data-tone="destroyed"],
  .facet-bar-fill[data-tone="destroyed"] {
    background: var(--error);
  }

  .ground-alerts-bar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.32rem 0.5rem;
    padding: 0.28rem 0.45rem;
    border-radius: 5px;
    border: 1px solid rgba(248, 113, 113, 0.45);
    background: rgba(127, 29, 29, 0.16);
    font-family: var(--font-mono);
    font-size: 0.72rem;
  }

  .ground-alert-pill {
    display: inline-flex;
    align-items: center;
    gap: 0.34rem;
    padding: 0.1rem 0.4rem;
    border-radius: 4px;
    border: 1px solid var(--warn);
    background: rgba(245, 158, 11, 0.12);
    color: var(--fg);
  }

  .ground-alert-pill[data-severity="danger"] {
    border-color: var(--error);
    background: rgba(239, 68, 68, 0.18);
  }

  .alert-tag {
    font-weight: 700;
  }

  .ground-alert-pill[data-severity="danger"] .alert-tag {
    color: var(--error);
  }

  .ground-alert-pill[data-severity="warn"] .alert-tag {
    color: var(--warn);
  }

  .alert-detail {
    color: var(--fg-muted);
  }

  .ground-debrief-card {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 0.45rem 0.75rem;
    padding: 0.42rem 0.65rem;
    border-radius: 6px;
    border: 1px solid rgba(239, 68, 68, 0.75);
    background: rgba(127, 29, 29, 0.28);
    font-family: var(--font-mono);
    font-size: 0.76rem;
  }

  .debrief-copy {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.35rem 0.7rem;
  }

  .debrief-title {
    color: #fca5a5;
  }

  .debrief-stats {
    color: var(--fg);
  }

  .debrief-actions {
    display: inline-flex;
    flex-wrap: wrap;
    gap: 0.3rem;
  }

  .combat-score-pill {
    margin-left: auto;
    padding: 0.06rem 0.42rem;
    border-radius: 4px;
    border: 1px solid var(--border);
    color: #fde68a;
    font-weight: 600;
  }

  .combat-keys-card {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.3rem 0.85rem;
    padding: 0.28rem 0.55rem;
    border-radius: 5px;
    border: 1px solid var(--border);
    background: var(--bg-panel);
    font-family: var(--font-mono);
    font-size: 0.72rem;
    color: var(--fg-muted);
  }

  .combat-keys-card strong {
    color: var(--accent);
  }
</style>
