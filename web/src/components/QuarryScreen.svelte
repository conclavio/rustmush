<script lang="ts">
  // The quarry screen (doc 20 cut SM.9; §10, D-20-13): the hull's rigs on the left, the map in
  // the middle — the drive view, the whole site, or the body's ground chart as a 2:1 picture
  // with a flat-map toggle — and the viewer's readings and log (or the ground chart's sites)
  // on the right. Every glyph is the frame's (`$lib/quarry`'s pure helpers, pinned by vitest);
  // the picture colours a glyph and draws a mark, never decides one. The one thing reckoned
  // here is where along its frozen leg the viewer's own moving rig stands now (the lead's 0z
  // ruling 1): a one-second tick re-draws it while a leg is in flight, and pulls nothing.
  //
  // **Click-to-prefill, never submit**: a site cell prefills `+tv/<n> drive <x>,<y>`, a reading
  // `+tv/<n> drive <target>`, a ground site `+ship/plan <venue>` — each into the composer.
  import { untrack } from "svelte";

  import type { GameApp } from "$lib/game.svelte";
  import { passageFor, showPassages } from "$lib/tacsim/passage";
  import { portRef } from "$lib/tacsim/reference";
  import PassageCheck from "./PassageCheck.svelte";
  import PlaceText from "./PlaceText.svelte";
  import {
    badgeOf,
    drillOrder,
    filterGroundSites,
    filterSiteReadingsByGrade,
    glyphColour,
    groundPoint,
    groundPassage,
    groundPrintRows,
    hasFreeBlock,
    icNow,
    isValidSurfacePlanAddress,
    matchGroundSiteClaim,
    oreWanted,
    pickBestSurfaceReading,
    placedRows,
    projectSoundingPins,
    rankSiteAutoFillTargets,
    rigHopper,
    rigPrefill,
    siteCellOf,
    summarizeGroundRigFleetTriage,
    summarizeRigFleetStatus,
    summarizeSiteReadingPortfolio,
    yieldBadge,
    type GroundSiteFilter,
    type SiteReadingGradeFilter,
  } from "$lib/quarry";
  import {
    formatSurfaceFieldRecoveryCommand,
    formatSurfaceForgetCommand,
    formatSurfaceMindLaunchCommand,
    formatSurfacePermissionsCommand,
    formatSurfacePlanShowCommand,
    formatSurfacePostureCommand,
    formatSurfaceQuietAlertsCommand,
    formatSurfaceQuietSoundCommand,
    formatSurfaceRoutePlanCommand,
    formatSurfaceTargetedMineCommand,
  } from "$lib/tacsim/economyLines";
  import { canRenew, claimFacts, claimsAt, claimsDesk, claimSites, OWN_CLAIMS, registryDesk, rigPlaces } from "$lib/tacsim/fieldDesk";
  import { deeperLabel, hopperWords } from "$lib/tacsim/lode";
  import { isRefusedInField } from "$lib/tacsim/rigDoing";
  import { fieldHere } from "$lib/tacsim/squadFeeds";
  import { OPERATIONS_FEED } from "$lib/tacsim/worldFeeds";
  import { isSpaceDockingActive, isSpaceHullDisabled } from "$lib/tacsim/space-fire";
  import {
    compareGroundWashFamilies,
    estimateBestDestinationCargoPayout,
    evaluateGroundChartSites,
    formatMinorCredits,
    resolveSurfaceReadingOreMarket,
    oreSaleMinor,
    resolveWashFamilyOreMarket,
  } from "$lib/tacsim/trade";
  import { expandRows } from "$lib/stores/map.svelte";
  import {
    GUIDED_TOUR_KEYS,
    departureCheck,
    extractSurfaceMiningPrepActions,
    inferStationPortFromRoomEntry,
    normalizeGoodSlug,
    oreStowed,
    resolveOriginPortRestockNeed,
    tourStep,
  } from "$lib/stores/quests.svelte";
  import { PAD_LOCK_REASON } from "$lib/tacsim/pad";
  import ContextActionBar, { type ContextActionSlot } from "./ContextActionBar.svelte";
  import DeskGroups from "./DeskGroups.svelte";
  import PortSection from "./PortSection.svelte";
  import SecondPressLine from "./SecondPressLine.svelte";
  import { secondPress } from "$lib/tacsim/secondPress.svelte";

  let { app }: { app: GameApp } = $props();

  const q = $derived(app.quarry);
  const site = $derived(q.site);
  const block = $derived(site?.site ?? null);
  const ground = $derived(q.ground);
  const groundBlock = $derived(ground?.ground ?? null);
  const moving = $derived(block?.rigs.some((r) => r.leg !== null) ?? false);
  const questMining = $derived(app.quests?.surfaceMiningStatus ?? null);
  const questMiningPrepActions = $derived(
    extractSurfaceMiningPrepActions(questMining, q.selectedRig ?? 1),
  );
  const padStep = $derived(app.quests?.padStep ?? null);
  const rigStep = $derived(app.quests?.rigStep ?? null);
  const quarryOnPad = $derived(Boolean(app.tacsim?.isAboardShip && app.tacsim?.ambient?.settledPad));

  // Wave D (P4): Live 4-Stage Surface Prospecting Pipeline state (1. Scan -> 2. Sound -> 3. Drill -> 4. Recover)
  const surfacePipeline = $derived.by(() => {
    if (q.mode === "ground" || !block) return null;
    const activeRig =
      block.rigs.find((r) => r.slot === q.selectedRig) ?? block.rigs[0] ?? null;
    const hopper = activeRig && rigHopper(activeRig);
    const hopperT = hopper?.loadedT ?? 0;
    const hopperCapT = hopper?.capT ?? 0;
    const chargePct = activeRig?.charge_pct ?? 100;
    const hopperFull = hopperCapT > 0 && hopperT >= hopperCapT;
    const lowBattery = chargePct <= 25;

    let scanDone: boolean;
    let soundDone: boolean;
    let drillDone: boolean;
    let recoverDone: boolean;

    if (questMining) {
      scanDone = questMining.scanDone;
      soundDone = questMining.soundDone;
      drillDone = questMining.mineDone;
      recoverDone = questMiningHoldState === "stowed" && hopperT <= 0;
    } else {
      const hasReadings = block.readings.length > 0;
      // A scan reads a field, such as F-SE. Only a sounding finds the address of a pocket, such as G71.
      const hasSounded = block.readings.some((r) => /^[A-P]\d+$/.test(r.target));
      scanDone = hasReadings || hopperT > 0;
      soundDone = hasSounded || hopperT > 0;
      drillDone = hopperT > 0;
      recoverDone = false;
    }

    const nextIdx = !scanDone ? 0 : !soundDone ? 1 : !drillDone ? 2 : !recoverDone ? 3 : 4;
    // On a pad the rule of the pad says what is next, and its act stands in the bar.
    const activeIdx = padStep ? -1 : nextIdx;
    const rigSlot = activeRig?.slot ?? q.selectedRig ?? 1;
    const stages = [
      { idx: 0, label: "1. Scan", command: rigPrefill(rigSlot, "scan go"), done: scanDone, active: activeIdx === 0, urgent: false },
      { idx: 1, label: "2. Sound", command: rigPrefill(rigSlot, "sound go"), done: soundDone, active: activeIdx === 1, urgent: false },
      { idx: 2, label: "3. Drill", command: drillOrder(block, rigSlot, oreWanted(questMining)), done: drillDone, active: activeIdx === 2, urgent: false },
      {
        idx: 3,
        label: "4. Recover",
        command: rigPrefill(rigSlot, "recover go"),
        done: recoverDone,
        active: activeIdx === 3,
        urgent:
          hopperFull ||
          lowBattery ||
          (nextIdx === 3 && (hopperT > 0 || questMiningHoldState === "recover")),
      },
    ];
    return {
      rigSlot,
      hopperT,
      hopperCapT,
      hopperUnread: activeRig !== null && hopper === null,
      chargePct,
      hopperFull,
      lowBattery,
      nextIdx,
      stages,
    };
  });

  const bestSurfaceReading = $derived.by(() => {
    if (q.mode === "ground" || !block || block.readings.length === 0) return null;
    return pickBestSurfaceReading(block.readings, (r) => isQuestReadingMatch(r, block.family));
  });

  const sandboxBestPayout = $derived.by(() => {
    if (questMining || q.mode === "ground" || !block) return null;
    return estimateBestDestinationCargoPayout(liveStowage, app.tacsim?.trade?.marketBulletins);
  });

  /** `family` is the word of a reading, which is that of the `family` parameter. */
  function matchesQuestOre(family: string | null): boolean {
    return questMining !== null && family !== null && family === normalizeCanonicalFamilyWord(questMining.recommendedFamily);
  }

  const recommendedQuestSite = $derived.by(() => {
    if (!questMining || questMining.mineDone || !groundBlock) return null;
    const matched = groundBlock.sites.find((s) => !s.here && matchesQuestOre(s.best_family));
    if (matched) return matched;
    // Before the player has surface readings at any site, guide them to the one that the quest names, or the first open site.
    const named = app.quests?.miningSite ?? "commons";
    return (
      groundBlock.sites.find((s) => !s.here && s.venue.toLowerCase() === named) ??
      groundBlock.sites.find((s) => !s.here && hasFreeBlock(s)) ??
      null
    );
  });

  const questMiningStep = $derived.by((): number | null => {
    const key = app.quests?.trackedQuest?.key;
    if (!key) return null;
    const idx = GUIDED_TOUR_KEYS.indexOf(key);
    return idx >= 0 ? idx + 1 : null;
  });

  const liveStowage = $derived(
    app.tacsim?.ambient?.ownStowage ??
      app.tacsim?.ambient?.stowage ??
      app.tacsim?.trade?.stowage ??
      null,
  );
  const quarryHullWrecked = $derived(isSpaceHullDisabled(app.tacsim?.spaceFire));
  const quarryDockingActive = $derived(
    isSpaceDockingActive(app.picture?.spaceMode, app.picture?.spaceDockingData),
  );
  const quarryUnderWay = $derived(Boolean(app.tacsim?.trade?.voyage));
  const quarryPlanBlock = $derived.by((): { label: string; reason: string } | null => {
    if (quarryHullWrecked) {
      return { label: "Hull Wrecked", reason: "Hull wrecked — drive offline" };
    }
    if (quarryDockingActive) {
      return { label: "Docking Active", reason: "Complete or abort 6-DOF docking first" };
    }
    return null;
  });
  const quarryAshoreBlocked = $derived(
    quarryHullWrecked || quarryDockingActive || quarryUnderWay || quarryOnPad,
  );
  const quarryAshoreBlockReason = $derived(
    quarryHullWrecked
      ? "Hull wrecked — restock unavailable"
      : quarryDockingActive
        ? "Docking active — restock unavailable"
        : quarryUnderWay
          ? "Under way — restock unavailable"
          : quarryOnPad
            ? PAD_LOCK_REASON
            : null,
  );
  const quarryDepartBlock = $derived.by((): { label: string; reason: string } | null => {
    if (quarryPlanBlock) return quarryPlanBlock;
    if (quarryUnderWay) {
      return { label: "Under Way", reason: "Ship is already under way" };
    }
    if (questMiningHoldState === "recover") {
      return { label: "Recover Rig First", reason: `Recover surface rig (${app.quests.recoverRigCommand}) before undocking` };
    }
    return null;
  });

  const questMiningHoldQty = $derived.by((): number | null => {
    if (!questMining) return null;
    const st = liveStowage;
    if (!st || !Array.isArray(st.cargoLines)) return null;
    const want = normalizeGoodSlug(questMining.targetOreSlug);
    let total = 0;
    for (const line of st.cargoLines) {
      if (normalizeGoodSlug(line.good) === want || normalizeGoodSlug(line.label) === want) {
        total += Math.max(0, line.qty);
      }
    }
    return total;
  });

  const questReturnDest = $derived.by(() => {
    if (!questMining?.mineDone || app.quests?.settling) return null;
    if (app.quests?.activeDestinationPort) return app.quests.activeDestinationPort;
    const inferred = inferStationPortFromRoomEntry(app.quests?.trackedQuest?.nextRoomEntry) ?? "ceres";
    return {
      questTitle: questMining.questTitle,
      portId: inferred,
      portLabel: portRef(inferred)?.name ?? "Ceres Freeport",
    };
  });

  const questMiningHoldState = $derived.by((): "stowed" | "recover" | null => {
    if (questMiningHoldQty === null) return null;
    const stowed = oreStowed(questMining, questMiningHoldQty);
    return stowed === null ? null : stowed ? "stowed" : "recover";
  });

  // The passage of a ship that has left is no news, so nobody asks for it.
  const atBerth = $derived(!app.tacsim?.trade?.voyage && Boolean(liveStowage));
  const returnPort = $derived((atBerth && questMiningHoldState === "stowed" && questReturnDest?.portId) || null);
  const questReturnPreflight = $derived(
    questMiningHoldState === "stowed" && questReturnDest
      ? departureCheck(questReturnDest, null, liveStowage, passageFor(app.portFeeds, returnPort ? { to: returnPort } : null))
      : null,
  );

  /** Where an expedition goes: to the landing site that the quest names. */
  const expedition = $derived(questMining && !questMining.mineDone && !quarryOnPad ? (app.quests.activeDestinationPort ?? null) : null);
  const expeditionPort = $derived((atBerth && expedition?.portId) || null);
  const questExpeditionPreflight = $derived.by(() => {
    if (!expedition || !liveStowage) return null;
    if (q.mode !== "ground" && block !== null) return null;
    const passage = passageFor(app.portFeeds, expeditionPort ? { to: expeditionPort } : null);
    const check = departureCheck(expedition, null, liveStowage, passage, app.quests.rigs)!;
    const currentPort =
      app.tacsim?.trade?.venueId ||
      app.tacsim?.ambient?.port ||
      app.tacsim?.trade?.hullPort ||
      null;
    const restockNeed = !check.stocked && !quarryAshoreBlocked
      ? resolveOriginPortRestockNeed(
          app.quests.active,
          app.quests.trackedKey,
          liveStowage,
          currentPort,
          null,
          passage,
        )
      : null;
    const aboardDocked = Boolean(
      app.tacsim?.isAboardShip && app.tacsim?.ambient?.docked,
    );
    return {
      check,
      restockNeed,
      aboardDocked,
    };
  });

  function isQuestReadingMatch(
    r: { family: string | null },
    family: string,
  ): boolean {
    if (!questMining || questMining.mineDone) return false;
    return (
      matchesQuestOre(r.family) ||
      family.toLowerCase() === questMining.recommendedFamily.toLowerCase()
    );
  }

  const orderedReadings = $derived.by(() => {
    if (!block) return [];
    if (!questMining || questMining.mineDone) return block.readings;
    const direct: typeof block.readings = [];
    const familyOnly: typeof block.readings = [];
    const rest: typeof block.readings = [];
    const famMatch = block.family.toLowerCase() === questMining.recommendedFamily.toLowerCase();
    for (const r of block.readings) {
      if (matchesQuestOre(r.family)) direct.push(r);
      else if (famMatch) familyOnly.push(r);
      else rest.push(r);
    }
    return [...direct, ...familyOnly, ...rest];
  });

  const firstQuestReading = $derived.by(() => {
    if (!questMining || questMining.mineDone || !block || q.mode === "ground") return null;
    return orderedReadings.find((r) => isQuestReadingMatch(r, block.family)) ?? null;
  });

  function isHighlightedQuestSite(s: {
    venue: string;
    best_family: string | null;
  }): boolean {
    if (!questMining || questMining.mineDone) return false;
    return (
      matchesQuestOre(s.best_family) ||
      (recommendedQuestSite !== null && recommendedQuestSite.venue === s.venue)
    );
  }

  const orderedGroundSites = $derived.by(() => {
    if (!groundBlock) return [];
    if (!questMining || questMining.mineDone) return groundBlock.sites;
    const direct: typeof groundBlock.sites = [];
    const recommended: typeof groundBlock.sites = [];
    const rest: typeof groundBlock.sites = [];
    for (const s of groundBlock.sites) {
      if (matchesQuestOre(s.best_family)) direct.push(s);
      else if (recommendedQuestSite !== null && recommendedQuestSite.venue === s.venue) {
        recommended.push(s);
      } else {
        rest.push(s);
      }
    }
    return [...direct, ...recommended, ...rest];
  });

  // The player's claims, the blocks of the site on the screen, and where their rigs are.
  $effect(() => app.portFeeds.show(OPERATIONS_FEED, ["claims"], OWN_CLAIMS));
  $effect(() => app.portFeeds.show(OPERATIONS_FEED, ["rigs"]));
  // Those with a ship or a rig at a site are told when a field opens there and when it settles.
  $effect(() => app.portFeeds.show(OPERATIONS_FEED, ["open_fields"]));
  const field = $derived(quarryOnPad ? fieldHere(app.portFeeds.view(OPERATIONS_FEED, "open_fields")) : null);
  /** Why the server would refuse this order of a rig now: what the rig does, or the field that is open here. */
  const rigBusy = (line: string): string | null => app.quests.rigBusy(line) ?? (field && isRefusedInField(line) ? field.short : null);
  /** For the button that sends this line, as `rigOrder` of the quests. */
  function rigOrder(line: string | null): { disabled?: true; "data-busy"?: string } {
    const busy = line && rigBusy(line);
    return busy ? { disabled: true, "data-busy": busy } : {};
  }
  // The map that was asked for before the landing is of no site, or of another one. So is the port that the open fields
  // came with, and a landing has no hint for them.
  let wasOnPad: boolean | null = null;
  $effect(() => {
    if (quarryOnPad && wasOnPad === false) {
      untrack(() => app.refreshQuarry());
      app.portFeeds.refresh(OPERATIONS_FEED, ["open_fields"]);
    }
    wasOnPad = quarryOnPad;
  });
  /** On the chart of the ground, the site whose blocks the player looks at. */
  let registryPick = $state("");
  const registryOf = $derived(q.mode === "ground" ? registryPick : (block?.site ?? ""));
  const registryAsks = $derived(registryOf ? claimsAt(registryOf) : null);
  $effect(() => (registryAsks ? app.portFeeds.show(OPERATIONS_FEED, ["claims"], registryAsks) : undefined));
  const claimsView = $derived(app.portFeeds.view(OPERATIONS_FEED, "claims", OWN_CLAIMS));
  const registryView = $derived(registryAsks ? app.portFeeds.view(OPERATIONS_FEED, "claims", registryAsks) : null);
  const refreshClaims = (): void => app.portFeeds.refresh(OPERATIONS_FEED, ["claims"]);
  const ownClaims = $derived(claimsView.state === "data" ? claimFacts(claimsView.data) : null);
  const claims = $derived(ownClaims?.claims ?? []);
  const places = $derived.by(() => {
    const rigs = app.portFeeds.view(OPERATIONS_FEED, "rigs");
    return rigPlaces(rigs.state === "data" ? rigs.data : null);
  });
  // What a stake and a contest ask goes by what the rigs have read and by where the ship is. Each is on the map.
  const mapGoesBy = $derived(JSON.stringify([block?.site, block?.readings.map((r) => r.target), block?.rigs.map((r) => r.cell)]));
  let mapWas: string | null = null;
  $effect(() => {
    if (mapWas !== null && mapWas !== mapGoesBy) refreshClaims();
    mapWas = mapGoesBy;
  });
  let groundSiteFilter = $state<GroundSiteFilter>("all");
  let sortSitesByYield = $state(false);
  const myClaimsSiteCount = $derived(
    filterGroundSites(orderedGroundSites, "mine", claims).length,
  );
  const filteredGroundSites = $derived(
    filterGroundSites(orderedGroundSites, groundSiteFilter, claims),
  );
  const groundSiteYieldAnalysis = $derived.by(() => {
    if (q.mode !== "ground" || !groundBlock) return null;
    return evaluateGroundChartSites(
      filteredGroundSites,
      groundBlock.family_word || groundBlock.family || q.family,
      app.tacsim?.trade,
      liveStowage,
    );
  });
  const displayedGroundSites = $derived.by(() => {
    if (!sortSitesByYield || !groundSiteYieldAnalysis || groundSiteYieldAnalysis.ranked.length === 0) {
      return filteredGroundSites;
    }
    const rankedSites = groundSiteYieldAnalysis.ranked.map((r) => r.site);
    const seen = new Set(rankedSites.map((s) => s.letter));
    const tail = filteredGroundSites.filter((s) => !seen.has(s.letter));
    return [...rankedSites, ...tail];
  });
  const washFamilyOreMarket = $derived.by(() => {
    if (q.mode !== "ground" || !groundBlock) return null;
    return resolveWashFamilyOreMarket(
      groundBlock.family_word || groundBlock.family || q.family,
      app.tacsim?.trade,
      liveStowage,
    );
  });
  const washFamilyComparison = $derived.by(() => {
    if (q.mode !== "ground" || !groundBlock) return null;
    return compareGroundWashFamilies(
      groundBlock.families,
      groundBlock.family_word || groundBlock.family || q.family,
      app.tacsim?.trade,
      liveStowage,
    );
  });
  function selectGroundWashFamily(family: string): void {
    const fam = family.trim().toLowerCase();
    if (!fam) return;
    app.quarry.family = fam;
    app.refreshQuarry();
  }
  const siteOreMarket = $derived.by(() => {
    if (q.mode === "ground" || !block) return null;
    // The ore of a pocket is the least of what a core brings up at a site with echoes.
    if (block.echoes) return null;
    return resolveSurfaceReadingOreMarket(
      null,
      block.family,
      app.tacsim?.trade,
      liveStowage,
      surfacePipeline?.hopperT ?? 0,
      surfacePipeline?.hopperCapT ?? 0,
    );
  });
  const topValueSurfaceReading = $derived.by(() => {
    if (q.mode === "ground" || !block || block.readings.length === 0) return null;
    let best: {
      reading: (typeof block.readings)[number];
      market: NonNullable<ReturnType<typeof resolveSurfaceReadingOreMarket>>;
      score: number;
    } | null = null;
    for (const r of block.readings) {
      if (!r?.target || r.hint) continue;
      const mkt = resolveSurfaceReadingOreMarket(r.family, block.family, app.tacsim?.trade, liveStowage);
      if (!mkt || mkt.bestBidMinor <= 0) continue;
      const mult = r.grade === "rich" ? 1.5 : r.grade === "fair" ? 1.0 : 0.6;
      const score = mkt.bestBidMinor * mult;
      if (
        !best ||
        score > best.score ||
        (score === best.score && (r.m ?? Infinity) < (best.reading.m ?? Infinity))
      ) {
        best = { reading: r, market: mkt, score };
      }
    }
    if (!best) return null;
    if (bestSurfaceReading && best.reading.target === bestSurfaceReading.reading.target) {
      return null;
    }
    return best;
  });

  function normalizeCanonicalFamilyWord(raw: string | null | undefined): string {
    const low = (raw ?? "").trim().toLowerCase();
    if (low.startsWith("metal")) return "metals";
    if (low.startsWith("volatil") || low.startsWith("ice")) return "volatiles";
    if (low.startsWith("carbon")) return "carbon";
    if (low.startsWith("strat")) return "strategic";
    return "";
  }

  let siteReadingFilter = $state<SiteReadingGradeFilter>("all");
  $effect(() => {
    void block?.site;
    void block?.family;
    siteReadingFilter = "all";
  });
  const siteReadingPortfolio = $derived.by(() => {
    if (q.mode === "ground" || !block || block.readings.length === 0) return null;
    return summarizeSiteReadingPortfolio(block.readings, (r) => isQuestReadingMatch(r, block.family));
  });
  const filteredOrderedReadings = $derived(
    filterSiteReadingsByGrade(orderedReadings, siteReadingFilter),
  );
  const activeSurfaceRig = $derived.by(() => {
    if (q.mode === "ground" || !block || block.rigs.length === 0) return null;
    return block.rigs.find((r) => r.slot === q.selectedRig) ?? block.rigs[0] ?? null;
  });
  // One that is not on the map is in the bay or on another site, and only the list of rigs says which.
  const placeOf = (rig: { mark: string; cell: unknown }): string | undefined => (rig.cell === null ? places.get(rig.mark) : "ground");
  const activeRigPlace = $derived(activeSurfaceRig ? placeOf(activeSurfaceRig) : undefined);
  const activeRigInBay = $derived(activeRigPlace === "bay");
  const autoFillPlanTargets = $derived.by((): string[] => {
    if (q.mode === "ground" || !block) return [];
    const pool = filteredOrderedReadings.length > 0 ? filteredOrderedReadings : orderedReadings;
    return rankSiteAutoFillTargets(pool, (r) => isQuestReadingMatch(r, block.family), 4);
  });
  const autoFillPlanCommand = $derived.by((): string | null => {
    if (!surfacePipeline || autoFillPlanTargets.length === 0) return null;
    const csv = autoFillPlanTargets.join(",");
    const fam = normalizeCanonicalFamilyWord(block?.family || block?.family_word);
    const body = fam ? `plan ${csv} family=${fam} go` : `plan ${csv} go`;
    return rigPrefill(surfacePipeline.rigSlot, body);
  });

  // Review B-144: Server has no 25% battery floor for core/drill/plan; only block on full hopper or 0% dead battery.
  const surfaceDrillBlockedReason = $derived(
    surfacePipeline?.hopperFull
      ? "Hopper full — unload or recover rig first"
      : surfacePipeline && surfacePipeline.chargePct <= 0
        ? "Battery depleted (0%) — recover rig to recharge"
        : null,
  );
  const fleetExtractionSummary = $derived.by(() => {
    if (q.mode === "ground" || !block || block.rigs.length === 0) return null;
    let fleetLoadedT = 0;
    let fleetCapT = 0;
    for (const rig of block.rigs) {
      const hopper = rigHopper(rig);
      fleetLoadedT += hopper?.loadedT ?? 0;
      fleetCapT += hopper?.capT ?? 0;
    }
    if (fleetCapT <= 0) return null;
    const maxHoldT =
      liveStowage && liveStowage.cargoMaxKg > 0
        ? Math.round(liveStowage.cargoMaxKg / 1000)
        : 0;
    const usedHoldT = liveStowage ? Math.floor(Math.max(0, liveStowage.cargoKg) / 1000) : 0;
    const freeHoldT = maxHoldT > 0 ? Math.max(0, maxHoldT - usedHoldT) : 0;
    const unitCapT =
      surfacePipeline && surfacePipeline.hopperCapT > 0
        ? surfacePipeline.hopperCapT
        : fleetCapT;
    const remToFillT = Math.max(0, freeHoldT - fleetLoadedT);
    const estLoadsToFill =
      remToFillT > 0 && unitCapT > 0 ? Math.ceil(remToFillT / unitCapT) : 0;
    const mixWorths = block.rigs.flatMap((rig) => rig.hopper_worth_cr ?? []);
    const fleetValueCr = mixWorths.length > 0
      ? mixWorths.reduce((sum, worth) => sum + worth, 0)
      : siteOreMarket && siteOreMarket.bestBidMinor > 0 && fleetLoadedT > 0
        ? Math.round(oreSaleMinor(siteOreMarket, fleetLoadedT) / 100)
        : 0;
    return {
      fleetLoadedT,
      fleetCapT,
      freeHoldT,
      estLoadsToFill,
      fleetValueCr,
    };
  });
  const targetSite = $derived(
    recommendedQuestSite ??
      orderedGroundSites.find((s) => !s.here && s.passage_ic_secs !== null) ??
      orderedGroundSites.find((s) => !s.here) ??
      null,
  );
  /** The site that the player picked last. What it is stands over the list. */
  let pickedSite = $state("");
  const chosenSite = $derived(orderedGroundSites.find((s) => s.venue === pickedSite) ?? targetSite ?? orderedGroundSites[0]);
  function pickSite(venue: string): void {
    if (quarryPlanBlock) return;
    pickedSite = venue;
    prefill(`+ship/plan ${venue}`);
  }
  const sitePort = $derived((atBerth && q.mode === "ground" && targetSite?.venue) || null);
  $effect(() => showPassages(app.portFeeds, [returnPort, expeditionPort, sitePort]));
  const groundShipPreflight = $derived.by(() => {
    if (q.mode !== "ground" || !groundBlock || !liveStowage) return null;
    const haveFuelT = Math.floor(Math.max(0, liveStowage.propellantKg ?? 0) / 1000);
    const tankMaxT = Math.round(Math.max(0, liveStowage.propellantMaxKg ?? 0) / 1000);
    const haveStoresD = Math.max(0, Math.floor(liveStowage.provisionsCrewDays ?? 0));
    const cargoT = Math.floor(Math.max(0, liveStowage.cargoKg ?? 0) / 1000);
    const cargoMaxT = Math.round(Math.max(0, liveStowage.cargoMaxKg ?? 0) / 1000);
    const to = sitePort ? { to: sitePort } : null;
    const dest = { questTitle: "", portId: targetSite?.venue ?? "", portLabel: targetSite?.site ?? "" };
    const check = targetSite && atBerth ? departureCheck(dest, null, liveStowage, passageFor(app.portFeeds, to), app.quests?.rigs) : null;
    const settledPad = Boolean(app.tacsim?.ambient?.settledPad);
    const aboardDocked = Boolean(
      app.tacsim?.isAboardShip && app.tacsim?.ambient?.docked && !settledPad,
    );
    return {
      targetSite,
      check,
      haveFuelT,
      tankMaxT,
      haveStoresD,
      cargoT,
      cargoMaxT,
      stocked: check?.stocked ?? (haveFuelT > 0 && haveStoresD > 0),
      settledPad,
      aboardDocked,
    };
  });

  function selectQuestWash(): void {
    if (!questMining) return;
    app.quarry.family = questMining.recommendedFamily;
    app.refreshQuarry();
  }

  function openQuestGroundChart(): void {
    if (!questMining) return;
    app.quarry.mode = "ground";
    app.quarry.family = questMining.recommendedFamily;
    app.refreshQuarry();
  }

  const quarryActionBarFocus = $derived.by((): { text: string; tone: "default" | "ready" | "warn" | "quest" | "recover" } => {
    if (questMiningHoldState === "recover") {
      return { text: `Hopper Loaded · Recover Rig (${app.quests.recoverRigCommand})`, tone: "recover" };
    }
    if (questMiningHoldState === "stowed" && questReturnDest) {
      if (quarryPlanBlock) {
        return { text: `Ore Stowed · ${quarryPlanBlock.label}`, tone: "warn" };
      }
      return { text: `Ore Stowed · Return → ${questReturnDest.portLabel}`, tone: "ready" };
    }
    if (q.mode === "ground") {
      return { text: `Ground Chart · ${(q.family || "carbon").toUpperCase()} Wash`, tone: "quest" };
    }
    const siteLabel = block?.site || "Surface Site";
    return { text: `Site: ${siteLabel} · Rig #${q.selectedRig ?? 1}`, tone: "default" };
  });

  // Wave 191: Unified WoW-style bottom Surface Rig numbered action bar (`[1]`–`[8]`, click-to-prefill)
  const quarryActionSlots = $derived.by((): ContextActionSlot[] => {
    const rig = q.selectedRig ?? 1;
    const retDest = questReturnDest;
    const drill = drillOrder(block, rig, oreWanted(questMining));
    const canReturn = Boolean(retDest && questMiningHoldState !== "recover");
    const padAct = padStep?.command ?? null;
    // On a pad the rule of the pad says what is next.
    const next = !questMining || padStep ? null : !questMining.scanDone ? "scan" : !questMining.soundDone ? "sound" : !questMining.mineDone ? "mine" : null;
    const slots: ContextActionSlot[] = [
      padStep && padAct
        ? { id: "rig.pad", label: padStep.label, title: padAct, tone: "quest", badge: "Next", onTrigger: () => prefill(padAct) }
        : {
            id: "rig.scan",
            label: "Scan Site",
            title: rigPrefill(rig, "scan go"),
            tone: next === "scan" ? "quest" : "default",
            badge: questMining?.scanDone ? "Done" : next === "scan" ? "Next" : undefined,
            onTrigger: () => prefill(rigPrefill(rig, "scan go")),
          },
      {
        id: "rig.sound",
        label: "Sound Pocket",
        title: rigPrefill(rig, "sound go"),
        tone: next === "sound" ? "quest" : "default",
        badge: questMining?.soundDone ? "Done" : next === "sound" ? "Next" : undefined,
        onTrigger: () => prefill(rigPrefill(rig, "sound go")),
      },
      {
        id: "rig.mine",
        label: "Core / Drill",
        title: surfaceDrillBlockedReason ?? drill,
        tone: surfaceDrillBlockedReason
          ? "warn"
          : next === "mine"
            ? "quest"
            : "ready",
        badge: surfacePipeline?.hopperFull
          ? "Full"
          : surfacePipeline?.lowBattery
            ? "Low Bat"
            : questMining?.mineDone
              ? "Done"
              : next === "mine"
                ? "Next"
                : undefined,
        disabled: surfaceDrillBlockedReason !== null,
        onTrigger: () => {
          if (!surfaceDrillBlockedReason) prefill(drill);
        },
      },
      {
        id: "rig.claim",
        label: "Stake Claim",
        title: "+claim/stake",
        onTrigger: () => prefill("+claim/stake"),
      },
      {
        id: "rig.unload",
        label: "Unload Hopper",
        title: rigPrefill(rig, "unload"),
        tone: surfacePipeline?.hopperFull ? "warn" : "default",
        badge: surfacePipeline?.hopperFull ? "Full" : undefined,
        onTrigger: () => prefill(rigPrefill(rig, "unload")),
      },
      {
        id: "rig.recover",
        label: "Ramp Recover",
        title: rigPrefill(rig, "recover go"),
        tone: questMiningHoldState === "recover" || surfacePipeline?.lowBattery ? "recover" : "default",
        badge: surfacePipeline?.lowBattery ? "Low Bat" : undefined,
        onTrigger: () => prefill(rigPrefill(rig, "recover go")),
      },
      canReturn && retDest
        ? {
            id: "rig.return",
            label: `Sail → ${retDest.portLabel}`,
            title: quarryPlanBlock?.reason ?? `+ship/plan ${retDest.portId}`,
            tone: quarryPlanBlock ? "warn" : "ready",
            badge: quarryPlanBlock?.label,
            disabled: quarryPlanBlock !== null,
            onTrigger: () => {
              if (!quarryPlanBlock) prefill(`+ship/plan ${retDest.portId}`);
            },
          }
        : q.mode === "ground"
          ? {
              id: "rig.site",
              label: "Site Map",
              title: "Switch to surface site map",
              onTrigger: () => {
                app.quarry.mode = "site";
                app.refreshQuarry();
              },
            }
          : {
              id: "rig.ground",
              label: "Planet Map",
              title: "Switch to planetary ground chart",
              onTrigger: () => {
                app.quarry.mode = "ground";
                app.refreshQuarry();
              },
            },
      {
        id: "rig.exit",
        label: "Exit Bay",
        title: "+tv/bay out",
        onTrigger: () => prefill("+tv/bay out"),
      },
    ];
    // The title is the line that the button sends.
    return slots.map((slot) => {
      const busy = rigBusy(slot.title ?? "");
      return busy ? { ...slot, badge: busy, tone: "default", disabled: true } : slot;
    });
  });

  /** The paint clock (ms): ticks each second while one of the viewer's rigs has a leg. */
  let now = $state(Date.now());
  $effect(() => {
    if (!moving) {
      return;
    }
    const timer = setInterval(() => {
      now = Date.now();
    }, 1000);
    return () => clearInterval(timer);
  });

  let flat = $state(false);

  /** The site rows, row 0 the south edge, the viewer's rigs placed at the reckoned instant. */
  const rows = $derived(site && block ? placedRows(site, icNow(block, q.siteAt, now)) : []);
  const CELL = 14;
  const SQUARES = new Set([",", "^", "=", "_", " ", "O"]);

  /** The ground's 2:1 picture: the 56 × 28 provinces, each as tall as it is wide in degrees,
   * north at the top (the grid's row 0 is the south edge). */
  const GW = 896;
  const GH = 448;
  const groundRows = $derived(ground ? expandRows({ ...ground.grid, units: [] }) : []);
  const flatRows = $derived(
    groundBlock && ground ? groundPrintRows(groundBlock, ground.grid.height) : [],
  );
  const soundingPins = $derived.by(() => {
    if (!block || !site) return [];
    const all = projectSoundingPins(block, site.grid.width, site.grid.height);
    if (siteReadingFilter === "all") return all;
    return all.filter((p) =>
      siteReadingFilter === "rich"
        ? p.grade.grade === "rich"
        : p.grade.grade === "rich" || p.grade.grade === "fair",
    );
  });
  let renewCycleIndex = $state(0);
  // Wave OB: Surface Mining Depth, Click-to-Queue Route Planner, Mind-Sealed Launch, Field Recovery & Claim Contestation state.
  let queuedPlanTargets = $state<string[]>([]);
  let surfaceMineFamilyDraft = $state<string>("auto");
  let surfaceMineCyclesDraft = $state<string>("");
  let surfaceMindDraft = $state<string>("");
  let surfaceMindOrgDraft = $state<string>("");
  let surfaceRecoveryTargetDraft = $state<string>("");
  const twice = secondPress(() => app);

  function togglePlanTarget(target: string): void {
    const tok = target.trim().toUpperCase();
    if (!tok) return;
    if (queuedPlanTargets.includes(tok)) {
      queuedPlanTargets = queuedPlanTargets.filter((t) => t !== tok);
    } else if (queuedPlanTargets.length < 12) {
      queuedPlanTargets = [...queuedPlanTargets, tok];
    }
  }

  function prefillTwice(cmd: string | null): void {
    if (cmd && twice.press(cmd)) prefill(cmd);
  }
  const renewableClaims = $derived(claims.filter(canRenew));
  const activeRenewClaim = $derived(
    renewableClaims.length > 0 ? renewableClaims[renewCycleIndex % renewableClaims.length] : null,
  );
  /** The claim that wants the most work. */
  const priorityUnworkedClaim = $derived(
    claims
      .filter((c) => !canRenew(c) && c.floorT > c.workedT)
      .reduce<(typeof claims)[number] | null>((best, c) => (best === null || c.floorT - c.workedT > best.floorT - best.workedT ? c : best), null),
  );
  const claimsWorkSummary = $derived.by(() => {
    if (claims.length === 0) return null;
    const remainingFloorT = claims.reduce((sum, c) => sum + Math.max(0, c.floorT - c.workedT), 0);
    const refMarket = siteOreMarket ?? washFamilyOreMarket;
    const estFloorWorkCr =
      remainingFloorT > 0 && refMarket && refMarket.bestBidMinor > 0
        ? Math.round(oreSaleMinor(refMarket, remainingFloorT) / 100)
        : 0;
    return { claimCount: claims.length, renewableCount: renewableClaims.length, remainingFloorT, estFloorWorkCr };
  });
  const rigFleetStatus = $derived(
    summarizeRigFleetStatus(block?.rigs, q.selectedRig ?? block?.addressed ?? 1),
  );
  const rigFleetTriage = $derived(summarizeGroundRigFleetTriage(block?.rigs, places));
  const activeRegistrySiteSlug = $derived(
    block?.site
      ? block.site.toLowerCase().replace(/\s+/g, "_")
      : groundBlock?.sites[0]?.venue ?? "commons",
  );
  // A plan is for one rig at one site.
  const planFor = $derived(`${q.selectedRig ?? 1} ${activeRegistrySiteSlug}`);
  $effect(() => {
    void planFor;
    queuedPlanTargets = [];
  });

  function prefill(line: string): void {
    // The marks on the map are no buttons that could be off, so a line says why.
    const busy = app.quests.rigBusyLine(line) ?? (field && isRefusedInField(line) ? field.line : null);
    if (busy) app.toast(busy);
    else app.focusComposer(line);
  }

  /** Sends an act on a claim. The press before it named the block and the fee, so it does not wait in the input line. */
  function sendClaim(command: string): void {
    app.press(command);
    refreshClaims();
  }

  function clickCell(fx: number, fy: number): void {
    if (!block) {
      return;
    }
    const cell = siteCellOf(block, fx, fy);
    if (cell) {
      prefill(rigPrefill(q.selectedRig, `drive ${cell[0]},${cell[1]}`));
    }
  }

  function pickRig(slot: number): void {
    app.quarry.rig = slot;
    app.refreshQuarry();
  }
</script>

<div class="quarry-shell">
{#if field}<p class="field-open" role="status" aria-label="open field">{field.line}</p>{/if}
<div class="quarry">
  <div class="rigs">
    <h3>rigs</h3>
    {#if !block}
      <p class="muted">{site?.grid.title || (q.refused ? "The map the server sent did not read." : "No map yet: r asks the server.")}</p>
    {:else}
      {#if rigFleetTriage}
        <div
          class="fleet-triage-bar"
          class:clear={rigFleetTriage.allClear}
          class:urgent={rigFleetTriage.nextAction?.tone === "danger"}
          role="status"
          aria-label="surface fleet triage"
        >
          <span class="ft-summary">{rigFleetTriage.statusSummary}</span>
          {#if rigFleetTriage.nextAction}
            <button
              type="button"
              class="ft-btn {rigFleetTriage.nextAction.tone}"
              title={`Prefill ${rigFleetTriage.nextAction.command}`}
              {...rigOrder(rigFleetTriage.nextAction.command)}
              onclick={() => prefill(rigFleetTriage.nextAction!.command)}
            >
              {rigFleetTriage.nextAction.label}
            </button>
          {/if}
        </div>
      {/if}
      <ul>
        {#each block.rigs as r (r.slot)}
          {@const status = rigFleetStatus.bySlot.get(r.slot)}
          <li class="rig-item" class:rig-alert={Boolean(status?.needsAttention)}>
            <button
              type="button"
              class="rig"
              class:on={q.selectedRig === r.slot}
              class:alert-low={Boolean(status?.isLowBattery)}
              class:alert-full={Boolean(status?.isHopperFull && !status?.isLowBattery)}
              onclick={() => pickRig(r.slot)}
            >
              {r.line}
            </button>
            {#if status}
              {@const rigPlace = placeOf(r)}
              <div class="rig-vitals-strip">
                {#if rigPlace === "away"}
                  <span class="rig-pill away">Away</span>
                {:else if rigPlace === "bay"}
                  <span class="rig-pill bay">In Bay</span>
                  <button
                    type="button"
                    class="mini-pin-btn launch"
                    title={`Prefill ${rigPrefill(r.slot, "launch go")}`}
                    {...rigOrder(rigPrefill(r.slot, "launch go"))}
                    onclick={() => prefill(rigPrefill(r.slot, "launch go"))}
                  >
                    Launch
                  </button>
                {/if}
                <span class="rig-pill" class:warn={status.isLowBattery}>Bat {status.chargePct}%</span>
                {#if status.hopperCapT > 0}
                  <span class="rig-pill" class:full={status.isHopperFull}>
                    Hopper {status.hopperLoadedT}/{status.hopperCapT}t
                  </span>
                {:else}
                  <span class="rig-pill">Hopper unknown</span>
                {/if}
                {#if r.cell !== null && status.hopperLoadedT > 0}
                  <button
                    type="button"
                    class="mini-pin-btn warn"
                    title={`Prefill ${rigPrefill(r.slot, "dump")}`}
                    {...rigOrder(rigPrefill(r.slot, "dump"))}
                    onclick={() => prefill(rigPrefill(r.slot, "dump"))}
                  >
                    Dump
                  </button>
                {/if}
                {#if rigPlace === "bay" && status.hopperLoadedT > 0}
                  <button
                    type="button"
                    class="mini-pin-btn"
                    title={`Prefill ${rigPrefill(r.slot, "unload go")}`}
                    {...rigOrder(rigPrefill(r.slot, "unload go"))}
                    onclick={() => prefill(rigPrefill(r.slot, "unload go"))}
                  >
                    Unload
                  </button>
                {/if}
                {#if r.cell !== null && (status.needsAttention || status.isHopperFull)}
                  <button
                    type="button"
                    class="mini-pin-btn warn"
                    title={`Prefill ${rigPrefill(r.slot, "recover go")}`}
                    {...rigOrder(rigPrefill(r.slot, "recover go"))}
                    onclick={() => prefill(rigPrefill(r.slot, "recover go"))}
                  >
                    Recover
                  </button>
                {/if}
              </div>
            {/if}
            {#if r.run}
              <div class="sub rig-op-row">
                <span class="rig-op-badge run">Run {r.run.k}/{r.run.cycles}</span>
                <span>{r.run.text}</span>
                <button
                  type="button"
                  class="mini-pin-btn warn"
                  disabled={r.run.stop}
                  title={r.run.stop ? "Stop already queued for current cycle" : `Prefill ${rigPrefill(r.slot, "mine stop")}`}
                  onclick={() => {
                    if (!r.run?.stop) prefill(rigPrefill(r.slot, "mine stop"));
                  }}
                >
                  {r.run.stop ? "Stopping..." : "Stop Run"}
                </button>
              </div>
            {/if}
            {#if r.contents && r.contents.length > 0}
              <div class="sub" role="status" aria-label={`hopper of rig ${r.slot}`}>
                {hopperWords(r.contents)}{#if r.hopper_worth_cr !== null}{" "}· about {r.hopper_worth_cr} cr{/if}
              </div>
            {/if}
            {#if r.find}
              <div class="rig-find" role="status" aria-label={`find of rig ${r.slot}`}>
                <strong>{r.find.title}</strong>
                {#each r.find.lines as line, li (li)}<p>{line}</p>{/each}
              </div>
            {/if}
            {#if r.ask}
              {@const yes = r.ask.yes}
              <div class="sub rig-op-row" role="group" aria-label={`next core of rig ${r.slot}`}>
                <span>{r.ask.text}</span>
                <button
                  type="button"
                  class="sp-auto-btn ready"
                  disabled={yes === null}
                  title={yes ?? r.ask.text}
                  {...rigOrder(yes)}
                  onclick={() => yes && app.press(yes)}
                >
                  {deeperLabel(r.ask)}
                </button>
              </div>
            {/if}
            {#if r.queued}<div class="sub">{r.queued}</div>{/if}
            {#if r.plan}
              <div class="sub rig-op-row">
                <span class="rig-op-badge plan">Plan {r.plan.step}/{r.plan.steps} · {r.plan.state}</span>
                <span>{r.plan.text}</span>
                <button
                  type="button"
                  class="mini-pin-btn warn"
                  title={`Prefill ${rigPrefill(r.slot, "plan clear")}`}
                  onclick={() => prefill(rigPrefill(r.slot, "plan clear"))}
                >
                  {r.plan.state === "ended" ? "Strike Plan" : "Clear Plan"}
                </button>
              </div>
            {/if}
          </li>
        {/each}
      </ul>
      {#if block.hold}<p class="muted">{block.hold.line}</p>{/if}
    {/if}
  </div>

  <div class="map">
    {#if questMining}
      <div
        class="quest-mining-pill"
        class:recover={questMiningHoldState === "recover"}
        class:stowed={questMiningHoldState === "stowed"}
        role="status"
        aria-label="quest mining checklist"
      >
        <div class="qm-head">
          <span class="qm-tag">{#if questMiningHoldState === "recover"}[RECOVER RIG FIRST]{:else if questMiningHoldState === "stowed"}[ORE HOLD READY]{:else}[QUEST]{/if}{#if questMiningStep !== null}{" "}Step {tourStep(questMiningStep)}{/if}</span>
          <strong>{questMining.questTitle}</strong>
          {#if questMiningHoldState === "stowed" && questReturnDest && !padStep}
            <button
              type="button"
              class="qm-action"
              disabled={quarryPlanBlock !== null}
              title={quarryPlanBlock?.reason ?? `Prefill +ship/plan ${questReturnDest.portId}`}
              onclick={() => {
                if (!quarryPlanBlock) prefill(`+ship/plan ${questReturnDest.portId}`);
              }}
            >
              Return: {questReturnDest.portLabel}
            </button>
          {:else}
            {#if questMiningHoldState === "recover" && !padStep}
              <button type="button" class="qm-action" {...rigOrder(app.quests.recoverRigCommand)} onclick={() => prefill(app.quests.recoverRigCommand)}>Next: Recover Rig First</button>
            {:else if rigStep?.command}
              <button type="button" class="qm-action" title={`Prefill ${rigStep.command}`} {...rigOrder(rigStep.command)} onclick={() => prefill(rigStep.command!)}>
                Next: {rigStep.label}
              </button>
            {/if}
            {#if rigStep?.line}<span role="status" aria-label="rig on the pad">{rigStep.line}</span>{/if}
            {#if firstQuestReading && !padStep}
              <button
                type="button"
                class="qm-plan"
                title={`Prefill ${rigPrefill(q.selectedRig, `drive ${firstQuestReading.target}`)}`}
                {...rigOrder(rigPrefill(q.selectedRig, `drive ${firstQuestReading.target}`))}
                onclick={() => prefill(rigPrefill(q.selectedRig, `drive ${firstQuestReading.target}`))}
              >
                Drive: {firstQuestReading.target}
              </button>
            {/if}
            {#if questReturnDest && questMiningHoldState !== "recover" && !padStep}
              <button
                type="button"
                class="qm-return"
                disabled={quarryPlanBlock !== null}
                title={quarryPlanBlock?.reason ?? `Prefill +ship/plan ${questReturnDest.portId}`}
                onclick={() => {
                  if (!quarryPlanBlock) prefill(`+ship/plan ${questReturnDest.portId}`);
                }}
              >
                Return: {questReturnDest.portLabel}
              </button>
            {:else if recommendedQuestSite && !padStep}
              <button
                type="button"
                class="qm-plan"
                disabled={quarryPlanBlock !== null}
                title={quarryPlanBlock?.reason ?? `Prefill +ship/plan ${recommendedQuestSite.venue}`}
                onclick={() => {
                  if (!quarryPlanBlock) prefill(`+ship/plan ${recommendedQuestSite.venue}`);
                }}
              >
                Plan: {recommendedQuestSite.site}
              </button>
            {:else if q.mode !== "ground" && !block}
              <button
                type="button"
                class="qm-plan"
                onclick={openQuestGroundChart}
              >
                View Ground
              </button>
            {/if}
            {#if questExpeditionPreflight?.restockNeed && !quarryHullWrecked && !quarryDockingActive && !quarryUnderWay}
              {#if questExpeditionPreflight.aboardDocked}
                <button
                  type="button"
                  class="qm-action"
                  title="Prefill +ship/leave"
                  onclick={() => prefill("+ship/leave")}
                >
                  Step Ashore (+ship/leave)
                </button>
              {:else}
                <button
                  type="button"
                  class="qm-action"
                  title="Prefill +market/list"
                  onclick={() => prefill("+market/list")}
                >
                  Restock {questExpeditionPreflight.restockNeed.commoditySlug === "provisions"
                    ? "Provisions"
                    : "Propellant"} ({questExpeditionPreflight.restockNeed.roomName})
                </button>
              {/if}
            {/if}
          {/if}
          <button type="button" class="qm-wash" onclick={selectQuestWash}>
            {questMining.recommendedFamily.toUpperCase()} wash
          </button>
        </div>
        <div class="qm-steps">
          <span class:done={questMining.scanDone}>{questMining.scanDone ? "[✓]" : "[ ]"} Scan Site</span>
          <span class:done={questMining.soundDone}>{questMining.soundDone ? "[✓]" : "[ ]"} Sound Pocket</span>
          <span class:done={questMining.mineDone}>{questMining.mineDone ? "[✓]" : "[ ]"} Mine {questMining.targetOreSlug}</span>
          {#if questMiningHoldQty !== null}
            <span class:done={questMiningHoldQty > 0}>
              · Hold: {questMiningHoldQty}t {questMining.targetOreSlug.replaceAll("_", " ")}
              {#if questMiningHoldState === "stowed"}
                [ORE HOLD READY]
              {:else if questMiningHoldState === "recover"}
                [RECOVER RIG FIRST]
              {/if}
            </span>
          {/if}
          {#if questReturnPreflight}
            <span
              class="qm-preflight"
              aria-label="quarry return preflight"
            >
              · <PassageCheck check={questReturnPreflight} dest={questReturnDest?.portLabel ?? ""} />{#if !questReturnPreflight.stocked && app.tacsim?.ambient?.settledPad && questReturnDest}{" "}· Surface pad (no market) — restock at {questReturnDest.portLabel}{/if}
            </span>
          {:else if questExpeditionPreflight}
            <span
              class="qm-preflight"
              aria-label="quarry expedition preflight"
            >
              · <PassageCheck check={questExpeditionPreflight.check} dest={expedition?.portLabel ?? ""} restock={questExpeditionPreflight.restockNeed} aboard={questExpeditionPreflight.aboardDocked} />{#if !questExpeditionPreflight.check.stocked && !questExpeditionPreflight.restockNeed && quarryAshoreBlockReason}{" "}· {quarryAshoreBlockReason}{/if}
            </span>
          {/if}
        </div>
        {#if questMiningPrepActions.length > 0 && questMiningHoldState !== "stowed"}
          <div class="qm-prep" aria-label="quest prospecting prep actions">
            <span class="qm-prep-label">Prep:</span>
            {#each questMiningPrepActions as act (act.command)}
              <button
                type="button"
                class="qm-prep-btn"
                title={`Prefill ${act.command}`}
                onclick={() => prefill(act.command)}
              >
                {act.label}
              </button>
            {/each}
          </div>
        {/if}
      </div>
    {/if}
    {#if q.mode === "ground"}
      {#if !ground || !groundBlock}
        <p class="muted pad">{ground?.grid.title || "No ground chart yet: r asks the server."}</p>
      {:else}
        {#if groundShipPreflight}
          <div
            class="ground-ship-bar"
            class:warn={!groundShipPreflight.stocked || groundShipPreflight.check?.passage.canDepart === null}
            role="status"
            aria-label="ground chart ship readiness"
          >
            <div class="gsb-copy">
              <span class="gsb-vitals">
                Fuel {groundShipPreflight.haveFuelT}{#if groundShipPreflight.tankMaxT > 0}/{groundShipPreflight.tankMaxT}{/if}t · Stores {groundShipPreflight.haveStoresD}d · Hold {groundShipPreflight.cargoT}{#if groundShipPreflight.cargoMaxT > 0}/{groundShipPreflight.cargoMaxT}{/if}t
              </span>
              {#if groundShipPreflight.targetSite}
                <span class="gsb-target">
                  {#if groundShipPreflight.check}<PassageCheck check={groundShipPreflight.check} dest={groundShipPreflight.targetSite.site} />{:else}→ {groundShipPreflight.targetSite.site}{/if}
                </span>
              {/if}
            </div>
            <div class="gsb-btns">
              {#if !groundShipPreflight.stocked && !groundShipPreflight.settledPad && !quarryHullWrecked && !quarryDockingActive && !quarryUnderWay}
                <button
                  type="button"
                  class="gsb-btn warn"
                  onclick={() => prefill(groundShipPreflight.aboardDocked ? "+ship/leave" : "+market/list")}
                >
                  {groundShipPreflight.aboardDocked ? "Step Ashore (Refuel)" : "Restock Supplies"}
                </button>
              {/if}
              {#if groundShipPreflight.targetSite}
                <button
                  type="button"
                  class="gsb-btn"
                  class:warn={!quarryDepartBlock && !groundShipPreflight.stocked}
                  disabled={quarryDepartBlock !== null}
                  title={quarryDepartBlock?.reason ?? `Prefill +ship/undock ${groundShipPreflight.targetSite.venue}`}
                  onclick={() => {
                    if (!quarryDepartBlock) prefill(`+ship/undock ${groundShipPreflight.targetSite!.venue}`);
                  }}
                >
                  {#if quarryDepartBlock}
                    {quarryDepartBlock.label}
                  {:else if !groundShipPreflight.stocked}
                    {groundShipPreflight.check?.tag ?? "[SHORT]"} Undock
                  {:else}
                    Undock: {groundShipPreflight.targetSite.site}
                  {/if}
                </button>
              {/if}
            </div>
          </div>
        {/if}
        {#if washFamilyComparison && washFamilyComparison.options.length > 0}
          <div class="wash-family-strip" role="group" aria-label="mineral wash families">
            {#each washFamilyComparison.options as opt (opt.family)}
              <button
                type="button"
                class="wash-fam-pill"
                class:active={opt.isActive}
                class:best={opt.isBest && !opt.isActive}
                aria-pressed={opt.isActive}
                title={`${opt.oreLabel} · ${opt.quote ? `Best bid ${formatMinorCredits(opt.quote.bestBidMinor)}/t at ${opt.quote.bestPortLabel}` : "No bid now"}`}
                onclick={() => selectGroundWashFamily(opt.family)}
              >
                <span>{opt.label}</span>
                <span class="wf-price">{opt.quote ? `${Math.round(opt.quote.bestBidMinor / 100)}cr/t` : "no bid now"}</span>
                {#if opt.isBest}<span class="wf-best-tag">Best</span>{/if}
              </button>
            {/each}
          </div>
        {/if}
        {#if washFamilyOreMarket}
          <div class="wash-market-bar" role="status" aria-label="wash family ore market">
            <span class="wm-tag">{washFamilyOreMarket.oreLabel}</span>
            <span>
              Best bid: <strong>{formatMinorCredits(washFamilyOreMarket.bestBidMinor)}/t</strong> at <strong>{washFamilyOreMarket.bestPortLabel}</strong> ({washFamilyOreMarket.isLiveBulletin ? "daily" : "ref"})
            </span>
            {#if washFamilyOreMarket.freeHoldTonnes > 0 && washFamilyOreMarket.estFullHoldMinor > 0}
              <span class="wm-hold">
                · Free Hold ({washFamilyOreMarket.freeHoldTonnes}t) ≈ <strong>{formatMinorCredits(washFamilyOreMarket.estFullHoldMinor)}</strong>
              </span>
            {/if}
            {#if washFamilyComparison?.bestBeatsActive && washFamilyComparison.best}
              <button
                type="button"
                class="wash-best-btn"
                title={`Switch ground survey wash to ${washFamilyComparison.best.label} (${formatMinorCredits(washFamilyComparison.best.quote.bestBidMinor)}/t @ ${washFamilyComparison.best.quote.bestPortLabel})`}
                onclick={() => selectGroundWashFamily(washFamilyComparison.best!.family)}
              >
                Best Wash: {washFamilyComparison.best.label} (+{Math.round(washFamilyComparison.deltaOverActiveMinor / 100)}cr/t)
              </button>
            {:else if washFamilyComparison?.best && washFamilyComparison.options.length > 1}
              <span class="wm-top-pill">Top Paying Wash</span>
            {/if}
          </div>
        {/if}
        {#if groundSiteYieldAnalysis?.bestHop}
          {@const bestHop = groundSiteYieldAnalysis.bestHop}
          <div class="best-ground-site-bar" role="status" aria-label="best ground yield site">
            <span>
              <strong>Best Yield Site:</strong> {bestHop.site.site} ({bestHop.oreLabel} · {Math.round(bestHop.bestBidMinor / 100)}cr/t · ~{Math.round(bestHop.estHoldGrossMinor / 100)}cr hold{#if bestHop.creditsPerFuelTonne > 0}{" "}· {bestHop.creditsPerFuelTonne}cr/fuel t{/if})
            </span>
            {#if !bestHop.site.here && bestHop.site.venue}
              <button
                type="button"
                class="best-site-plan-btn"
                disabled={quarryPlanBlock !== null}
                title={quarryPlanBlock?.reason ?? `Prefill +ship/plan ${bestHop.site.venue}`}
                onclick={() => {
                  if (!quarryPlanBlock) prefill(`+ship/plan ${bestHop.site.venue}`);
                }}
              >
                {quarryPlanBlock ? quarryPlanBlock.label : `Plan Best: ${bestHop.site.site}`}
              </button>
            {/if}
          </div>
        {/if}
        <h2>{ground.grid.title}</h2>
        {#if flat}
          <pre class="flat" aria-label="the flat ground chart">{flatRows.join("\n")}</pre>
        {:else}
          <svg viewBox="0 0 {GW} {GH}" role="img" aria-label="the ground chart">
            {#each groundRows as row, y (y)}
              {#each row as glyph, x (x)}
                <rect
                  x={(x * GW) / ground.grid.width}
                  y={((ground.grid.height - 1 - y) * GH) / ground.grid.height}
                  width={GW / ground.grid.width}
                  height={GH / ground.grid.height}
                  fill={glyphColour(glyph)}
                />
              {/each}
            {/each}
            {#each groundBlock.ports as p (p.glyph)}
              {@const at = groundPoint(p, GW, GH)}
              <circle cx={at.x} cy={at.y} r="6" fill="#f2c94c" />
              <text x={at.x + 8} y={at.y - 6} fill="#f2c94c" font-size="13">{p.glyph} {p.port}</text>
            {/each}
            {#each groundBlock.sites as s (s.letter)}
              {@const at = groundPoint(s, GW, GH)}
              {@const isQuestSite = isHighlightedQuestSite(s)}
              {@const siteGrade = yieldBadge(s.best_grade, s.best_grade_low)}
              {#if isQuestSite}
                <circle cx={at.x} cy={at.y} r="8" fill="none" stroke="#f2c94c" stroke-width="2" />
              {:else if siteGrade.grade !== "unknown"}
                <circle cx={at.x} cy={at.y} r="7" fill="none" stroke={siteGrade.color} stroke-width="1.5" opacity="0.85" />
              {/if}
              <circle cx={at.x} cy={at.y} r="4" fill={s.here ? "#ffffff" : isQuestSite ? "#f2c94c" : siteGrade.color} />
              <text
                x={at.x + 6}
                y={at.y + 14}
                fill={isQuestSite ? "#f2c94c" : "#9fc4d8"}
                font-size="12"
                role="button"
                tabindex={quarryPlanBlock ? -1 : 0}
                aria-disabled={quarryPlanBlock ? "true" : undefined}
                onclick={() => pickSite(s.venue)}
                onkeydown={(e) => {
                  if (e.key === "Enter") pickSite(s.venue);
                }}
              >{s.letter} {s.site}{isQuestSite ? " [!]" : ""}</text>
            {/each}
          </svg>
        {/if}
        <div class="toggles">
          <button type="button" class:on={!flat} onclick={() => (flat = false)}>picture</button>
          <button type="button" class:on={flat} onclick={() => (flat = true)}>flat map</button>
          <span class="muted">{groundBlock.footer}</span>
        </div>
        <p class="legend muted">{ground.grid.legend.map(([g, l]) => `${g} ${l}`).join("  ")}</p>
      {/if}
    {:else if !site || !block}
      <p class="muted pad">{site?.grid.title || "No map yet: r asks the server."}</p>
      {#if site}<p class="muted pad">z: the ground chart</p>{/if}
    {:else}
      {#if surfacePipeline}
        <div class="surface-pipeline-strip" role="region" aria-label="surface prospecting pipeline">
          <div class="sp-stages">
            {#each surfacePipeline.stages as stg, si (stg.idx)}
              {#if si > 0}<span class="sp-arrow" aria-hidden="true">→</span>{/if}
              <button
                type="button"
                class="sp-step"
                class:done={stg.done}
                class:active={stg.active && !stg.urgent}
                class:urgent={stg.urgent}
                title={`Prefill ${stg.command}`}
                {...rigOrder(stg.command)}
                onclick={() => prefill(stg.command)}
              >
                {#if stg.done}✓{:else if stg.active}▸{/if}{" "}{stg.label}
              </button>
            {/each}
          </div>
          <span class="sp-telemetry">
            Rig {surfacePipeline.rigSlot} · Hopper {#if surfacePipeline.hopperUnread}unknown{:else}{surfacePipeline.hopperT}{#if surfacePipeline.hopperCapT > 0}/{surfacePipeline.hopperCapT}{/if}t{/if} · Battery {surfacePipeline.chargePct}%
          </span>
          {#if fleetExtractionSummary}
            <span class="sp-fleet-est" role="status" aria-label="fleet extraction estimator">
              Fleet Hoppers: {fleetExtractionSummary.fleetLoadedT}/{fleetExtractionSummary.fleetCapT}t{#if fleetExtractionSummary.fleetValueCr > 0}{" "}(~{fleetExtractionSummary.fleetValueCr}cr){/if}{#if fleetExtractionSummary.freeHoldT > 0}{#if fleetExtractionSummary.estLoadsToFill > 0}{" "}· ~{fleetExtractionSummary.estLoadsToFill} {fleetExtractionSummary.estLoadsToFill === 1 ? "load" : "loads"} to fill {fleetExtractionSummary.freeHoldT}t hold{:else}{" "}· Hold fill ready ({fleetExtractionSummary.freeHoldT}t free){/if}{/if}
            </span>
          {/if}
          {#if surfacePipeline.hopperFull}
            <span class="sp-alert full" role="alert">Hopper Full — Unload/Recover</span>
          {/if}
          {#if surfacePipeline.lowBattery}
            <span class="sp-alert low-bat" role="alert">Low Battery ({surfacePipeline.chargePct}%) — Return to Pad</span>
          {/if}
          {#each rigFleetStatus.inactiveAlerts as otherAlert (otherAlert.slot)}
            <button
              type="button"
              class="sp-fleet-alert"
              aria-label={`switch to rig ${otherAlert.slot} alert`}
              onclick={() => pickRig(otherAlert.slot)}
            >
              Rig #{otherAlert.slot}: {otherAlert.alertText} — Switch
            </button>
          {/each}
          {#if bestSurfaceReading}
            <button
              type="button"
              class="sp-drive-btn"
              class:quest={bestSurfaceReading.isQuest}
              class:rich={!bestSurfaceReading.isQuest && bestSurfaceReading.grade.grade === "rich"}
              aria-label="drive to nearest ore pocket"
              title={`Prefill ${rigPrefill(surfacePipeline.rigSlot, `drive ${bestSurfaceReading.reading.target}`)}`}
              {...rigOrder(rigPrefill(surfacePipeline.rigSlot, `drive ${bestSurfaceReading.reading.target}`))}
              onclick={() => prefill(rigPrefill(surfacePipeline.rigSlot, `drive ${bestSurfaceReading.reading.target}`))}
            >
              {bestSurfaceReading.buttonLabel}
            </button>
          {/if}
          {#if topValueSurfaceReading}
            <button
              type="button"
              class="sp-drive-btn top-value"
              aria-label="drive to highest value ore pocket"
              title={`Prefill ${rigPrefill(surfacePipeline.rigSlot, `drive ${topValueSurfaceReading.reading.target}`)}`}
              {...rigOrder(rigPrefill(surfacePipeline.rigSlot, `drive ${topValueSurfaceReading.reading.target}`))}
              onclick={() =>
                prefill(rigPrefill(surfacePipeline.rigSlot, `drive ${topValueSurfaceReading.reading.target}`))}
            >
              Drive Top Value ({topValueSurfaceReading.market.oreLabel} · {Math.round(topValueSurfaceReading.market.bestBidMinor / 100)}cr/t)
            </button>
          {/if}
          {#if activeSurfaceRig?.plan || activeSurfaceRig?.run || (activeRigPlace === "ground" && autoFillPlanCommand) || activeRigInBay || (!activeRigInBay && surfacePipeline.hopperT > 0)}
            <div class="sp-auto-ops" role="group" aria-label="surface automation controls">
              {#if activeRigInBay}
                <button
                  type="button"
                  class="sp-auto-btn launch"
                  title={`Prefill ${rigPrefill(surfacePipeline.rigSlot, "launch go")}`}
                  {...rigOrder(rigPrefill(surfacePipeline.rigSlot, "launch go"))}
                  onclick={() => prefill(rigPrefill(surfacePipeline.rigSlot, "launch go"))}
                >
                  Launch Rig #{surfacePipeline.rigSlot}
                </button>
              {/if}
              {#if activeSurfaceRig?.plan}
                <button
                  type="button"
                  class="sp-auto-btn warn"
                  title={`Prefill ${rigPrefill(surfacePipeline.rigSlot, "plan clear")}`}
                  onclick={() => prefill(rigPrefill(surfacePipeline.rigSlot, "plan clear"))}
                >
                  {activeSurfaceRig.plan.state === "ended" ? "Strike Plan" : "Clear Plan"} ({activeSurfaceRig.plan.step}/{activeSurfaceRig.plan.steps})
                </button>
              {:else if activeRigPlace === "ground" && autoFillPlanCommand}
                <button
                  type="button"
                  class="sp-auto-btn"
                  class:ready={!block.echoes}
                  disabled={surfacePipeline.chargePct <= 0}
                  title={surfacePipeline.chargePct <= 0
                    ? "Battery depleted (0%) — recover rig to recharge before filing fill plan"
                    : surfacePipeline.lowBattery
                      ? `Low battery (${surfacePipeline.chargePct}%) — server checks exact charge; ${autoFillPlanCommand}`
                      : `Prefill ${autoFillPlanCommand}`}
                  onclick={() => {
                    if (surfacePipeline.chargePct > 0 && autoFillPlanCommand) prefill(autoFillPlanCommand);
                  }}
                >
                  {block.echoes ? "Plan (plain ore)" : "Auto-Fill Plan"} ({autoFillPlanTargets.join(",")})
                </button>
              {/if}
              {#if activeSurfaceRig?.run}
                <button
                  type="button"
                  class="sp-auto-btn danger"
                  disabled={activeSurfaceRig.run.stop}
                  title={activeSurfaceRig.run.stop
                    ? "Stop already queued after current cycle"
                    : `Prefill ${rigPrefill(surfacePipeline.rigSlot, "mine stop")}`}
                  onclick={() => {
                    if (!activeSurfaceRig.run?.stop) prefill(rigPrefill(surfacePipeline.rigSlot, "mine stop"));
                  }}
                >
                  {activeSurfaceRig.run.stop ? "Stopping..." : "Stop Run"} ({activeSurfaceRig.run.k}/{activeSurfaceRig.run.cycles})
                </button>
              {/if}
              {#if activeRigPlace === "ground" && surfacePipeline.hopperT > 0}
                <button
                  type="button"
                  class="sp-auto-btn dump"
                  title={`Prefill ${rigPrefill(surfacePipeline.rigSlot, "dump")}`}
                  {...rigOrder(rigPrefill(surfacePipeline.rigSlot, "dump"))}
                  onclick={() => prefill(rigPrefill(surfacePipeline.rigSlot, "dump"))}
                >
                  Dump Spoil ({surfacePipeline.hopperT}t)
                </button>
              {/if}
            </div>
          {/if}
        </div>
      {/if}
      {#if !questMining && surfacePipeline && (sandboxBestPayout || surfacePipeline.hopperT > 0)}
        <div class="sandbox-payout-strip" role="status" aria-label="sandbox prospector cargo return">
          <div class="sps-copy">
            {#if sandboxBestPayout}
              <span class="sps-cargo">
                Stowed Cargo: <strong>{sandboxBestPayout.payout.itemSummary}</strong> · Est. ~{Math.round(sandboxBestPayout.payout.estGrossMinor / 100)}cr at <strong>{sandboxBestPayout.payout.destLabel}</strong>
              </span>
            {/if}
            {#if surfacePipeline.hopperT > 0}
              <span class="sps-hopper-warn">
                Rig Hopper: {surfacePipeline.hopperT}t — recover rig before undocking
              </span>
            {/if}
          </div>
          <div class="sps-btns">
            {#if surfacePipeline.hopperT > 0}
              <button
                type="button"
                class="gsb-btn warn"
                {...rigOrder(rigPrefill(surfacePipeline.rigSlot, "recover go"))}
                onclick={() => prefill(rigPrefill(surfacePipeline.rigSlot, "recover go"))}
              >
                Recover Rig
              </button>
            {:else if sandboxBestPayout}
              <button
                type="button"
                class="gsb-btn"
                disabled={quarryPlanBlock !== null}
                title={quarryPlanBlock?.reason ?? `Prefill +ship/plan ${sandboxBestPayout.portId}`}
                onclick={() => {
                  if (!quarryPlanBlock) prefill(`+ship/plan ${sandboxBestPayout.portId}`);
                }}
              >
                {quarryPlanBlock ? quarryPlanBlock.label : `Return: ${sandboxBestPayout.payout.destLabel}`}
              </button>
            {/if}
          </div>
        </div>
      {/if}
      <h2>{site.grid.title}</h2>
      <svg
        viewBox="0 0 {site.grid.width * CELL} {site.grid.height * CELL}"
        role="img"
        aria-label="the site map"
      >
        {#each rows as row, y (y)}
          {#each row as glyph, x (x)}
            {@const top = (site.grid.height - 1 - y) * CELL}
            <rect
              x={x * CELL}
              y={top}
              width={CELL}
              height={CELL}
              fill={glyphColour(SQUARES.has(glyph) ? glyph : ",")}
              role="button"
              tabindex="-1"
              onclick={() => clickCell(x, y)}
              onkeydown={(e) => e.key === "Enter" && clickCell(x, y)}
            />
            {#if !SQUARES.has(glyph)}
              <text
                x={x * CELL + CELL / 2}
                y={top + CELL - 3}
                text-anchor="middle"
                font-size="11"
                fill={glyphColour(glyph)}
                pointer-events="none">{glyph}</text>
            {/if}
          {/each}
        {/each}
        {#each block.marks.letters as [fx, fy, letter] (`${fx},${fy}`)}
          <rect
            x={fx * CELL}
            y={(site.grid.height - 1 - fy) * CELL}
            width={CELL}
            height={CELL}
            fill="none"
            stroke="#5c6670"
            stroke-dasharray="2 2"
            pointer-events="none"
          ><title>block {letter}</title></rect>
        {/each}
        {#if block.marks.hull}
          <rect
            x={block.marks.hull[0] * CELL - 2}
            y={(site.grid.height - 1 - block.marks.hull[1]) * CELL - 2}
            width={CELL + 4}
            height={CELL + 4}
            fill="none"
            stroke="#f2c94c"
            stroke-width="2"
            pointer-events="none"
          ><title>your hull</title></rect>
        {/if}
        {#each soundingPins as pin (`${pin.fx},${pin.fy}:${pin.target}`)}
          {@const cx = pin.fx * CELL + CELL / 2}
          {@const cy = (site.grid.height - 1 - pin.fy) * CELL + CELL / 2}
          <g
            class="sounding-pin"
            data-sounding-pin={pin.target}
            data-yield-grade={pin.grade.grade}
            role="button"
            tabindex="0"
            aria-label={`Sounding pin ${pin.target} (${pin.grade.label})`}
            onclick={() => prefill(rigPrefill(q.selectedRig, `drive ${pin.target}`))}
            onkeydown={(e) => e.key === "Enter" && prefill(rigPrefill(q.selectedRig, `drive ${pin.target}`))}
          >
            <polygon
              points={`${cx},${cy - 7} ${cx + 7},${cy} ${cx},${cy + 7} ${cx - 7},${cy}`}
              fill={pin.grade.color}
              fill-opacity="0.28"
              stroke={pin.grade.color}
              stroke-width="1.6"
            />
            <circle cx={cx} cy={cy} r="2.2" fill={pin.grade.color} />
            <title>{pin.grade.label} · {pin.line}</title>
          </g>
        {/each}
      </svg>
      <p class="legend muted">{site.grid.legend.map(([g, l]) => `${g} ${l}`).join("  ")}</p>
    {/if}
  </div>

  <div class="side">
    {#if q.mode === "ground"}
      <div class="sites-head-row">
        <h3>
          sites{#if groundSiteFilter !== "all" && groundBlock}{" "}({filteredGroundSites.length}/{orderedGroundSites.length}){/if}
        </h3>
        {#if groundBlock}
          <div class="site-filter-chips" role="group" aria-label="ground site filters">
            {#each [
              { id: "all" as const, label: "All" },
              { id: "open" as const, label: "Open" },
              { id: "rich" as const, label: "Rich" },
              {
                id: "mine" as const,
                label: myClaimsSiteCount > 0 ? `My Claims (${myClaimsSiteCount})` : "My Claims",
              },
            ] as opt (opt.id)}
              <button
                type="button"
                class="mini-pin-btn"
                class:mine={groundSiteFilter === opt.id}
                aria-pressed={groundSiteFilter === opt.id}
                onclick={() => (groundSiteFilter = opt.id)}
              >
                {opt.label}
              </button>
            {/each}
            <button
              type="button"
              class="mini-pin-btn"
              class:best-sort={sortSitesByYield}
              aria-pressed={sortSitesByYield}
              onclick={() => (sortSitesByYield = !sortSitesByYield)}
            >
              Best Yield
            </button>
          </div>
        {/if}
      </div>
      {#if groundBlock}
        {#if chosenSite}<PlaceText name={chosenSite.site} place={chosenSite.about} />{/if}
        {#if displayedGroundSites.length === 0 && orderedGroundSites.length > 0}
          <p class="muted">
            No sites match this filter.
            <button type="button" class="mini-pin-btn" onclick={() => (groundSiteFilter = "all")}>
              Show All
            </button>
          </p>
        {:else}
        <ul>
          {#each displayedGroundSites as s (s.letter)}
            {@const isQuestSite = isHighlightedQuestSite(s)}
            {@const siteClaim = matchGroundSiteClaim(s, claims)}
            {@const siteTel = groundPassage(s)}
            {@const siteEval = groundSiteYieldAnalysis?.byLetter.get(s.letter) ?? null}
            {@const isBestSite = Boolean(
              displayedGroundSites.length >= 2 &&
                groundSiteYieldAnalysis?.bestOverall?.site.letter === s.letter,
            )}
            {@const siteLowFuel = Boolean(
              !s.here &&
                liveStowage &&
                siteTel &&
                siteTel.burnTonnes > 0 &&
                Math.floor(Math.max(0, liveStowage.propellantKg ?? 0) / 1000) < siteTel.burnTonnes,
            )}
            <li>
              <button
                type="button"
                class="row"
                class:quest-match={isQuestSite}
                disabled={quarryPlanBlock !== null}
                title={quarryPlanBlock?.reason ?? `Prefill +ship/plan ${s.venue}`}
                onclick={() => pickSite(s.venue)}
              >
                {#if isQuestSite}<span class="qm-badge">[QUEST]</span>{" "}{/if}{#if isBestSite}<span class="best-site-badge">Best Yield</span>{" "}{/if}{#if siteClaim}<span class="site-claim-pill" class:renew={canRenew(siteClaim)}>My Claim: Blk {siteClaim.block} · {canRenew(siteClaim) ? "Renew Ready" : `-${Math.max(0, siteClaim.floorT - siteClaim.workedT)}t`}</span>{" "}{/if}{s.letter} {s.site}{s.passage ? `: ${s.passage}` : ""}
              </button>
              <div class="sub site-sub-row">
                <span>
                  {s.best_line}{#if siteTel?.realEta}{" "}· {siteTel.realEta}{/if}{#if siteEval && siteEval.bestBidMinor > 0}{" "}· <span class="site-yield-pill">{Math.round(siteEval.bestBidMinor / 100)}cr/t{#if siteEval.creditsPerFuelTonne > 0}{" "}· {siteEval.creditsPerFuelTonne}cr/fuel t{/if}</span>{/if}{#if siteLowFuel}{" "}· <span class="site-low-fuel">Low fuel ({Math.floor(Math.max(0, liveStowage?.propellantKg ?? 0) / 1000)}/{siteTel?.burnTonnes}t)</span>{/if}
                </span>
                {#if !s.here && s.venue}
                  <button
                    type="button"
                    class="site-undock-btn"
                    class:warn={!quarryDepartBlock && siteLowFuel}
                    disabled={quarryDepartBlock !== null}
                    title={quarryDepartBlock?.reason ?? `Prefill +ship/undock ${s.venue}`}
                    onclick={() => {
                      if (!quarryDepartBlock) prefill(`+ship/undock ${s.venue}`);
                    }}
                  >
                    {quarryDepartBlock ? quarryDepartBlock.label : siteLowFuel ? "Low Fuel" : "Undock"}
                  </button>
                {/if}
              </div>
            </li>
          {/each}
        </ul>
        {/if}
        <pre class="lines">{groundBlock.lines.join("\n")}</pre>
      {/if}
    {:else if block}
      <h3>readings, {block.family}</h3>
      {#if siteOreMarket}
        <div class="site-ore-market-bar" role="status" aria-label="site ore market value">
          <span>
            <strong>{siteOreMarket.oreLabel}</strong> · {Math.round(siteOreMarket.bestBidMinor / 100)}cr/t @ {siteOreMarket.bestPortLabel}
          </span>
          {#if siteOreMarket.estHopperLoadedMinor > 0 && surfacePipeline}
            <span class="som-pill">
              Hopper ({surfacePipeline.hopperT}t): ~{Math.round(siteOreMarket.estHopperLoadedMinor / 100)}cr
            </span>
          {:else if siteOreMarket.estFullHopperMinor > 0 && surfacePipeline}
            <span class="som-pill">
              Full {surfacePipeline.hopperCapT}t Hopper: ~{Math.round(siteOreMarket.estFullHopperMinor / 100)}cr
            </span>
          {/if}
          {#if siteOreMarket.estFullHoldMinor > 0}
            <span class="som-pill hold">
              Free Hold ({siteOreMarket.freeHoldTonnes}t): ~{Math.round(siteOreMarket.estFullHoldMinor / 100)}cr
            </span>
          {/if}
        </div>
      {/if}
      {#if block.readings.length === 0}
        {#if block.no_readings}<p class="muted">{block.no_readings}</p>{/if}
      {:else}
        {#if siteReadingPortfolio}
          <div class="reading-portfolio-bar" role="status" aria-label="site pocket portfolio summary">
            <span class="rp-summary">{siteReadingPortfolio.summaryText}</span>
            {#if siteReadingPortfolio.totalCount >= 2 && (siteReadingPortfolio.richCount > 0 || siteReadingPortfolio.fairCount > 0)}
              <div class="rp-filters" role="group" aria-label="filter site readings by yield">
                <button
                  type="button"
                  class="rp-chip"
                  class:on={siteReadingFilter === "all"}
                  aria-pressed={siteReadingFilter === "all"}
                  onclick={() => (siteReadingFilter = "all")}
                >
                  All ({siteReadingPortfolio.totalCount})
                </button>
                <button
                  type="button"
                  class="rp-chip"
                  class:on={siteReadingFilter === "rich_fair"}
                  aria-pressed={siteReadingFilter === "rich_fair"}
                  onclick={() => (siteReadingFilter = "rich_fair")}
                >
                  Rich+ ({siteReadingPortfolio.richCount + siteReadingPortfolio.fairCount})
                </button>
                <button
                  type="button"
                  class="rp-chip"
                  class:on={siteReadingFilter === "rich"}
                  aria-pressed={siteReadingFilter === "rich"}
                  onclick={() => (siteReadingFilter = "rich")}
                >
                  Rich ({siteReadingPortfolio.richCount})
                </button>
              </div>
            {/if}
          </div>
        {/if}
        {#if filteredOrderedReadings.length === 0}
          <p class="muted">No readings match the selected yield filter.</p>
        {:else}
        <ul>
          {#each filteredOrderedReadings as r, i (i)}
            {@const isQuestReading = isQuestReadingMatch(r, block.family)}
            {@const rGrade = badgeOf(r)}
            {@const rMarket = r.hint ? null : resolveSurfaceReadingOreMarket(r.family, block.family, app.tacsim?.trade, liveStowage)}
            <li class="reading-row-item">
              <button
                type="button"
                class="row"
                class:quest-match={isQuestReading}
                {...rigOrder(rigPrefill(q.selectedRig, `drive ${r.target}`))}
                onclick={() => prefill(rigPrefill(q.selectedRig, `drive ${r.target}`))}
              >
                <span class="grade-pill" style={`border-color: ${rGrade.color}; color: ${rGrade.color}`}>{rGrade.label}</span>{" "}
                {#if isQuestReading}<span class="qm-badge">[QUEST]</span>{" "}{/if}{r.line}{#if rMarket}{" "}<span class="reading-val-pill">{rMarket.oreLabel} {Math.round(rMarket.bestBidMinor / 100)}cr/t @ {rMarket.bestPortLabel}</span>{/if}
              </button>
              <div class="reading-quick-btns">
                <button
                  type="button"
                  class="mini-pin-btn"
                  title={`Prefill ${rigPrefill(q.selectedRig, `drive ${r.target}`)}`}
                  {...rigOrder(rigPrefill(q.selectedRig, `drive ${r.target}`))}
                  onclick={() => prefill(rigPrefill(q.selectedRig, `drive ${r.target}`))}
                >
                  Drive
                </button>
                {#if isValidSurfacePlanAddress(r.target)}
                  <button
                    type="button"
                    class="mini-pin-btn"
                    class:mine={queuedPlanTargets.includes(r.target.trim().toUpperCase())}
                    title={`Queue ${r.target} into custom +tv/${q.selectedRig ?? 1} plan`}
                    onclick={() => togglePlanTarget(r.target)}
                  >
                    {queuedPlanTargets.includes(r.target.trim().toUpperCase()) ? "Queued" : block.echoes ? "+Plan (plain ore)" : "+Plan"}
                  </button>
                  <!-- `mine` takes no address and works where the rig stands. A plan drives to this reading first. -->
                  {@const mineHere = formatSurfaceRoutePlanCommand(
                    q.selectedRig,
                    [r.target],
                    normalizeCanonicalFamilyWord(block.family || block.family_word),
                    true,
                  )}
                  {#if !block.echoes}
                    <button
                      type="button"
                      class="mini-pin-btn mine"
                      disabled={surfaceDrillBlockedReason !== null}
                      title={surfaceDrillBlockedReason ?? `Prefill a plan for this reading alone: ${mineHere}`}
                      onclick={() => {
                        if (!surfaceDrillBlockedReason) prefill(mineHere);
                      }}
                    >
                      Mine
                    </button>
                  {/if}
                {/if}
              </div>
            </li>
          {/each}
        </ul>
        {/if}
      {/if}
      {#if block}
        {@const activeSlot = q.selectedRig ?? 1}
        {@const surfaceMindLaunchCmd = formatSurfaceMindLaunchCommand(activeSlot, surfaceMindDraft, surfaceMindOrgDraft, true)}
        {@const scrapWreckCmd = formatSurfaceFieldRecoveryCommand(activeSlot, "scrap", surfaceRecoveryTargetDraft, true)}
        {@const forgetSiteCmd = formatSurfaceForgetCommand(activeRegistrySiteSlug, true)}
        {@const parsedCycles = block.echoes ? NaN : Number.parseInt(surfaceMineCyclesDraft, 10)}
        {@const planGoCmd = formatSurfaceRoutePlanCommand(activeSlot, queuedPlanTargets, surfaceMineFamilyDraft, true)}
        {@const planPreviewCmd = formatSurfaceRoutePlanCommand(activeSlot, queuedPlanTargets, surfaceMineFamilyDraft, false)}
        <section class="claims-portfolio surface-depth-panel" aria-label="surface mining depth and field recovery">
          <div class="claims-head">
            <h3>Rig {activeSlot} Ops &amp; Recovery</h3>
            <div class="claims-toolbar">
              <button
                type="button"
                class="mini-pin-btn"
                title={formatSurfaceQuietSoundCommand(activeSlot, true)}
                {...rigOrder(formatSurfaceQuietSoundCommand(activeSlot, true))}
                onclick={() => prefill(formatSurfaceQuietSoundCommand(activeSlot, true))}
              >
                Quiet Sound
              </button>
              <button
                type="button"
                class="mini-pin-btn"
                title={formatSurfaceQuietAlertsCommand(true)}
                onclick={() => prefill(formatSurfaceQuietAlertsCommand(true))}
              >
                Mute Thumps
              </button>
              <button
                type="button"
                class="mini-pin-btn"
                title={formatSurfaceQuietAlertsCommand(false)}
                onclick={() => prefill(formatSurfaceQuietAlertsCommand(false))}
              >
                Hear Thumps
              </button>
              <button
                type="button"
                class="mini-pin-btn"
                title={formatSurfacePlanShowCommand(activeSlot)}
                onclick={() => prefill(formatSurfacePlanShowCommand(activeSlot))}
              >
                Show Plan
              </button>
              <button
                type="button"
                class="mini-pin-btn"
                title={formatSurfacePermissionsCommand(activeSlot, false)}
                onclick={() => prefill(formatSurfacePermissionsCommand(activeSlot, false))}
              >
                Lease Perms
              </button>
            </div>
          </div>

          {#if queuedPlanTargets.length > 0}
            <div class="claims-toolbar" aria-label="queued surface route plan">
              <span class="muted">Plan ({queuedPlanTargets.length}): <strong>{queuedPlanTargets.join(", ")}</strong></span>
              <button
                type="button"
                class="mini-pin-btn"
                onclick={() => { if (planPreviewCmd) prefill(planPreviewCmd); }}
              >
                Preview Plan
              </button>
              <button
                type="button"
                class="mini-pin-btn mine"
                onclick={() => { if (planGoCmd) prefill(planGoCmd); }}
              >
                {block.echoes ? "Run Plan (plain ore)" : "Run Plan"}
              </button>
              <button
                type="button"
                class="mini-pin-btn warn"
                onclick={() => { queuedPlanTargets = []; }}
              >
                Clear Queue
              </button>
            </div>
          {/if}

          <div class="claims-toolbar" aria-label="targeted multi-cycle mining">
            <select class="mini-pin-btn" aria-label="mine ore family" bind:value={surfaceMineFamilyDraft}>
              <option value="auto">Ore: Auto</option>
              <option value="metals">metals</option>
              <option value="volatiles">volatiles</option>
              <option value="carbon">carbon</option>
              <option value="strategic">strategic</option>
            </select>
            {#if !block.echoes}
              <select class="mini-pin-btn" aria-label="mine cycles" bind:value={surfaceMineCyclesDraft}>
                <option value="">Cycles: Max</option>
                <option value="1">1 cycle</option>
                <option value="2">2 cycles</option>
                <option value="4">4 cycles</option>
                <option value="8">8 cycles</option>
              </select>
            {/if}
            <button
              type="button"
              class="mini-pin-btn mine"
              disabled={surfaceDrillBlockedReason !== null}
              title={surfaceDrillBlockedReason ??
                formatSurfaceTargetedMineCommand(activeSlot, surfaceMineFamilyDraft, Number.isFinite(parsedCycles) ? parsedCycles : null, true)}
              {...rigOrder(rigPrefill(activeSlot, "mine go"))}
              onclick={() => {
                if (surfaceDrillBlockedReason) return;
                prefill(
                  formatSurfaceTargetedMineCommand(
                    activeSlot,
                    surfaceMineFamilyDraft,
                    Number.isFinite(parsedCycles) ? parsedCycles : null,
                    true,
                  ),
                );
              }}
            >
              Drill Targeted
            </button>
            <button
              type="button"
              class="mini-pin-btn warn"
              onclick={() => prefill(`+tv/${activeSlot} mine stop`)}
            >
              Stop Drill
            </button>
          </div>

          <div class="claims-toolbar" aria-label="mind-sealed rig launch and posture">
            <input
              type="text"
              class="mini-pin-btn"
              aria-label="rig launch mind"
              placeholder="mind (filed:.. / draft:..)"
              bind:value={surfaceMindDraft}
            />
            <input
              type="text"
              class="mini-pin-btn"
              aria-label="rig launch org"
              placeholder="org (opt)"
              bind:value={surfaceMindOrgDraft}
            />
            <button
              type="button"
              class="mini-pin-btn mine"
              disabled={surfaceMindLaunchCmd === null}
              {...rigOrder(surfaceMindLaunchCmd)}
              onclick={() => surfaceMindLaunchCmd && prefill(surfaceMindLaunchCmd)}
            >
              Launch Sealed
            </button>
            <button
              type="button"
              class="mini-pin-btn"
              onclick={() => prefill(formatSurfacePostureCommand(activeSlot, "return"))}
            >
              Posture: Return
            </button>
            <button
              type="button"
              class="mini-pin-btn"
              onclick={() => prefill(formatSurfacePostureCommand(activeSlot, "guard"))}
            >
              Guard
            </button>
            <button
              type="button"
              class="mini-pin-btn"
              onclick={() => prefill(formatSurfacePostureCommand(activeSlot, "hold"))}
            >
              Hold
            </button>
          </div>

          <div class="claims-toolbar" aria-label="surface field recovery toolkit">
            <input
              type="text"
              class="mini-pin-btn"
              aria-label="field recovery target"
              placeholder="#unit or obj #"
              bind:value={surfaceRecoveryTargetDraft}
            />
            <button
              type="button"
              class="mini-pin-btn"
              {...rigOrder(formatSurfaceFieldRecoveryCommand(activeSlot, "tow", surfaceRecoveryTargetDraft, true))}
              onclick={() =>
                prefill(formatSurfaceFieldRecoveryCommand(activeSlot, "tow", surfaceRecoveryTargetDraft, true))}
            >
              Tow
            </button>
            <button
              type="button"
              class="mini-pin-btn"
              onclick={() => prefill(formatSurfaceFieldRecoveryCommand(activeSlot, "release", "", true))}
            >
              Release Tow
            </button>
            <button
              type="button"
              class="mini-pin-btn mine"
              onclick={() => prefill(formatSurfaceFieldRecoveryCommand(activeSlot, "load", "", true))}
            >
              Load Bay
            </button>
            <button
              type="button"
              class="mini-pin-btn"
              {...rigOrder(formatSurfaceFieldRecoveryCommand(activeSlot, "pickup", surfaceRecoveryTargetDraft, true))}
              onclick={() =>
                prefill(formatSurfaceFieldRecoveryCommand(activeSlot, "pickup", surfaceRecoveryTargetDraft, true))}
            >
              Pickup
            </button>
            <button
              type="button"
              class="mini-pin-btn warn"
              class:armed={twice.armed(scrapWreckCmd)}
              {...rigOrder(scrapWreckCmd)}
              onclick={() => prefillTwice(scrapWreckCmd)}
            >
              {twice.armed(scrapWreckCmd) ? "Confirm Scrap" : "Scrap Wreck"}
            </button>
            <button
              type="button"
              class="mini-pin-btn warn"
              class:armed={twice.armed(forgetSiteCmd)}
              onclick={() => prefillTwice(forgetSiteCmd)}
            >
              {twice.armed(forgetSiteCmd) ? "Confirm Forget" : "Forget Site"}
            </button>
          </div>
        </section>
      {/if}
      {#if block.other_rigs}<p class="muted other-rigs">{block.other_rigs}</p>{/if}
      {#if block.presence_line}<p class="muted presence">{block.presence_line}</p>{/if}
      <h3>log</h3>
      <ul>
        {#each block.log as l, i (i)}
          <li class="log">{l.text}</li>
        {/each}
      </ul>
    {/if}

    <section class="claims-portfolio" aria-label="mining claims portfolio">
      <div class="claims-head">
        <h3>
          Claims{#if ownClaims?.held && ownClaims.cap !== null}{" "}({ownClaims.held}/{ownClaims.cap}){/if}
        </h3>
        <div class="claims-toolbar">
          <button type="button" class="mini-pin-btn" onclick={refreshClaims}>Refresh Claims</button>
          {#if activeRenewClaim}
            <button
              type="button"
              class="mini-pin-btn mine"
              title={`${activeRenewClaim.renew.names} (${activeRenewClaim.renew.command})`}
              onclick={() => {
                const { command, names } = activeRenewClaim.renew;
                if (!twice.press(command, names)) return;
                sendClaim(command);
                if (renewableClaims.length >= 2) {
                  renewCycleIndex = (renewCycleIndex + 1) % renewableClaims.length;
                }
              }}
            >
              {#if renewableClaims.length >= 2}
                Renew Ready ({(renewCycleIndex % renewableClaims.length) + 1}/{renewableClaims.length}: Blk {activeRenewClaim.block})
              {:else}
                Renew Ready (Blk {activeRenewClaim.block})
              {/if}
            </button>
          {/if}
          {#if priorityUnworkedClaim}
            {@const workPlotCmd = `+ship/plan ${priorityUnworkedClaim.venue}`}
            <button
              type="button"
              class="mini-pin-btn"
              disabled={quarryPlanBlock !== null || quarryUnderWay}
              title={quarryPlanBlock?.reason ??
                (quarryUnderWay ? "Ship is already under way" : `Prefill ${workPlotCmd}`)}
              onclick={() => {
                if (!quarryPlanBlock && !quarryUnderWay) prefill(workPlotCmd);
              }}
            >
              Work Floor (Blk {priorityUnworkedClaim.block} · -{priorityUnworkedClaim.floorT - priorityUnworkedClaim.workedT}t)
            </button>
          {/if}
          {#if q.mode !== "ground" && block}
            <button type="button" class="mini-pin-btn mine" onclick={() => prefill("+claim/stake")}>
              Stake Block
            </button>
          {/if}
        </div>
      </div>

      <SecondPressLine {twice} />
      {#if claimsWorkSummary}
        <div class="claims-summary-bar" role="status" aria-label="mining claims work summary">
          {claimsWorkSummary.claimCount} {claimsWorkSummary.claimCount === 1 ? "claim" : "claims"} · {claimsWorkSummary.renewableCount} renew ready · {claimsWorkSummary.remainingFloorT}t work floor left{#if claimsWorkSummary.estFloorWorkCr > 0}{" "}(~{claimsWorkSummary.estFloorWorkCr}cr){/if}
        </div>
      {/if}

      <PortSection view={claimsView} onRefresh={refreshClaims}>
        {#snippet children(list, frame)}
          <DeskGroups groups={claimsDesk(list, frame["now_ic"])} {twice} view={claimsView} send={sendClaim} held={app.tacsim?.batch?.out} />
          <div class="claims-toolbar">
            {#each claimSites(list) as { venue, name } (venue)}
              <button
                type="button"
                class="mini-pin-btn"
                disabled={quarryPlanBlock !== null}
                title={quarryPlanBlock?.reason ?? `Prefill +ship/plan ${venue}`}
                onclick={() => prefill(`+ship/plan ${venue}`)}
              >
                Plot {name}
              </button>
            {/each}
          </div>
        {/snippet}
      </PortSection>
      {#if q.mode === "ground" && groundBlock}
        <select class="mini-pin-btn" aria-label="registry of a site" bind:value={registryPick}>
          <option value="">Registry of a Site</option>
          {#each groundBlock.sites as s (s.letter)}<option value={s.entry}>{s.site}</option>{/each}
        </select>
      {/if}
      {#if registryView}
        <PortSection view={registryView} onRefresh={refreshClaims}>
          {#snippet children(list, frame)}
            <DeskGroups groups={registryDesk(list, frame["now_ic"])} {twice} view={registryView} send={sendClaim} held={app.tacsim?.batch?.out} />
          {/snippet}
        </PortSection>
      {/if}
    </section>
  </div>
</div>
<ContextActionBar
  context="Surface Rig"
  slots={quarryActionSlots}
  focusSummary={quarryActionBarFocus.text}
  focusTone={quarryActionBarFocus.tone}
  ariaLabel="surface rig action bar"
  compact={true}
/>
</div>

<style>
  .quarry-shell {
    display: flex;
    flex-direction: column;
    height: 100%;
    min-height: 0;
  }
  .field-open {
    margin: 0;
    padding: 0.35rem 0.75rem;
    color: #fca5a5;
    font-weight: 600;
  }
  .quarry {
    display: flex;
    gap: 0.75rem;
    padding: 0.5rem 0.75rem;
    flex: 1 1 auto;
    min-height: 0;
    box-sizing: border-box;
    overflow: auto;
  }
  .rigs {
    flex: 0 0 16rem;
  }
  .map {
    flex: 1 1 32rem;
    min-width: 18rem;
  }
  .side {
    flex: 0 0 18rem;
  }
  /* The survey has long lines. They fold, so that no column goes past the edge. */
  .side:has(> .lines) {
    flex: 1 1 26rem;
    min-width: 18rem;
  }
  h2 {
    font-size: 1rem;
    margin: 0 0 0.5rem;
  }
  h3 {
    font-size: 0.85rem;
    margin: 0.5rem 0 0.25rem;
    color: var(--muted, #9aa);
  }
  ul {
    list-style: none;
    margin: 0;
    padding: 0;
  }
  li {
    margin: 0.15rem 0;
  }
  button.rig,
  button.row {
    background: none;
    border: 1px solid transparent;
    color: inherit;
    text-align: left;
    font: inherit;
    cursor: pointer;
    padding: 0.1rem 0.25rem;
    width: 100%;
  }
  button.rig.on {
    border-color: var(--accent, #6b9fd4);
    font-weight: 600;
  }
  button.rig.alert-full {
    border-color: rgba(250, 204, 21, 0.72);
    background: rgba(113, 63, 18, 0.35);
  }
  button.rig.alert-low {
    border-color: rgba(248, 113, 113, 0.78);
    background: rgba(127, 29, 29, 0.42);
  }
  .fleet-triage-bar {
    display: flex;
    flex-direction: column;
    gap: 0.3rem;
    padding: 0.35rem 0.45rem;
    margin: 0 0 0.45rem;
    border-radius: 5px;
    border: 1px solid rgba(56, 189, 248, 0.44);
    background: rgba(12, 26, 40, 0.88);
    font-size: 0.72rem;
    color: #dbeafe;
  }
  .fleet-triage-bar.clear {
    border-color: rgba(52, 211, 153, 0.5);
    background: rgba(10, 44, 34, 0.64);
  }
  .fleet-triage-bar.urgent {
    border-color: rgba(248, 113, 113, 0.65);
    background: rgba(78, 20, 22, 0.68);
  }
  .ft-summary {
    font-weight: 700;
    line-height: 1.25;
  }
  .ft-btn {
    align-self: flex-start;
    padding: 0.16rem 0.46rem;
    border-radius: 4px;
    border: 1px solid rgba(56, 189, 248, 0.65);
    background: rgba(14, 116, 144, 0.85);
    color: #f8fafc;
    font: inherit;
    font-size: 0.72rem;
    font-weight: 700;
    cursor: pointer;
  }
  .ft-btn.danger {
    border-color: rgba(248, 113, 113, 0.78);
    background: rgba(153, 27, 27, 0.9);
  }
  .ft-btn.warn {
    border-color: rgba(250, 204, 21, 0.75);
    background: rgba(146, 64, 14, 0.9);
    color: #fef3c7;
  }
  .ft-btn.launch {
    border-color: rgba(52, 211, 153, 0.75);
    background: rgba(16, 128, 84, 0.9);
  }
  .rig-vitals-strip {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.28rem;
    padding: 0.14rem 0 0.18rem 0.45rem;
    font-size: 0.72rem;
    font-family: var(--mono, monospace);
  }
  .rig-pill {
    padding: 0.03rem 0.32rem;
    border-radius: 4px;
    border: 1px solid rgba(148, 163, 184, 0.36);
    background: rgba(15, 23, 42, 0.65);
    color: #cbd5e1;
  }
  .rig-pill.full {
    color: #fde68a;
    border-color: rgba(250, 204, 21, 0.65);
    background: rgba(113, 63, 18, 0.55);
    font-weight: 700;
  }
  .rig-pill.warn {
    color: #fecaca;
    border-color: rgba(248, 113, 113, 0.72);
    background: rgba(127, 29, 29, 0.58);
    font-weight: 700;
  }
  .sp-fleet-alert {
    padding: 0.12rem 0.45rem;
    border-radius: 4px;
    border: 1px solid rgba(251, 146, 60, 0.75);
    background: rgba(124, 45, 18, 0.68);
    color: #ffedd5;
    font: inherit;
    font-size: 0.74rem;
    font-weight: 700;
    cursor: pointer;
  }
  .muted {
    color: var(--muted, #9aa);
  }
  .pad {
    padding: 0.5rem;
  }
  svg {
    width: 100%;
    height: auto;
    background: #0e1116;
  }
  .flat,
  .lines {
    font-family: var(--mono, monospace);
    font-size: 0.75rem;
    white-space: pre-wrap;
    overflow: auto;
  }
  .legend {
    font-size: 0.8rem;
  }
  .toggles {
    display: flex;
    gap: 0.5rem;
    align-items: center;
    margin-top: 0.25rem;
  }
  .toggles button.on {
    border-color: var(--accent);
    font-weight: 600;
  }
  .log {
    font-size: 0.85rem;
  }
  .quest-mining-pill {
    margin-bottom: 0.5rem;
    padding: 0.45rem 0.65rem;
    border-radius: 6px;
    border: 1px solid #d4a634;
    background: rgba(58, 44, 12, 0.88);
    color: #fff2c4;
    font-size: 0.82rem;
  }
  .quest-mining-pill.recover {
    border-color: #f87171;
    background: rgba(58, 16, 20, 0.92);
    color: #fee2e2;
  }
  .quest-mining-pill.recover .qm-tag {
    color: #fca5a5;
  }
  .quest-mining-pill.recover .qm-action {
    border-color: #f87171;
    background: #b91c1c;
    color: #fff;
  }
  .quest-mining-pill.stowed {
    border-color: #34d399;
    background: rgba(12, 46, 32, 0.9);
    color: #e6fff5;
  }
  .quest-mining-pill.stowed .qm-tag {
    color: #6ee7b7;
  }
  .qm-preflight {
    color: #fde68a;
    font-weight: 700;
  }
  .qm-head {
    display: flex;
    align-items: center;
    gap: 0.45rem;
    flex-wrap: wrap;
    margin-bottom: 0.2rem;
  }
  .qm-tag {
    color: #ffd84d;
    font-weight: 700;
    font-family: var(--mono, monospace);
  }
  .qm-wash {
    margin-left: auto;
    padding: 0.15rem 0.5rem;
    border-radius: 4px;
    border: 1px solid #f2c94c;
    background: #6c4c12;
    color: #fff;
    font: inherit;
    font-size: 0.75rem;
    font-weight: 600;
    cursor: pointer;
  }
  .qm-action {
    margin-left: auto;
    padding: 0.15rem 0.55rem;
    border-radius: 4px;
    border: 1px solid #ffd84d;
    background: #b88416;
    color: #161103;
    font: inherit;
    font-size: 0.75rem;
    font-weight: 700;
    cursor: pointer;
  }
  .qm-action + .qm-wash,
  .qm-plan + .qm-wash,
  .qm-return + .qm-wash {
    margin-left: 0;
  }
  .qm-plan {
    padding: 0.15rem 0.55rem;
    border-radius: 4px;
    border: 1px solid #ffd84d;
    background: #8a6412;
    color: #fff6d4;
    font: inherit;
    font-size: 0.75rem;
    font-weight: 700;
    cursor: pointer;
  }
  .qm-return {
    padding: 0.15rem 0.55rem;
    border-radius: 4px;
    border: 1px solid #34d399;
    background: #0d6e4c;
    color: #e6fff5;
    font: inherit;
    font-size: 0.75rem;
    font-weight: 700;
    cursor: pointer;
  }
  button.row.quest-match {
    border-color: rgba(242, 201, 76, 0.75);
    background: rgba(94, 70, 16, 0.45);
    color: #fff2c4;
    border-radius: 4px;
  }
  .qm-badge {
    color: #ffd84d;
    font-weight: 700;
    font-family: var(--mono, monospace);
    font-size: 0.74rem;
  }
  .qm-steps {
    display: flex;
    gap: 0.85rem;
    flex-wrap: wrap;
    font-family: var(--mono, monospace);
    font-size: 0.78rem;
  }
  .qm-steps .done {
    color: #6ee7a8;
  }
  .qm-prep {
    display: flex;
    align-items: center;
    gap: 0.35rem;
    flex-wrap: wrap;
    margin-top: 0.3rem;
    padding-top: 0.25rem;
    border-top: 1px solid rgba(212, 166, 52, 0.35);
    font-size: 0.74rem;
  }
  .qm-prep-label {
    color: #ffd84d;
    font-weight: 700;
    font-family: var(--mono, monospace);
  }
  .qm-prep-btn {
    padding: 0.1rem 0.45rem;
    border-radius: 4px;
    border: 1px solid rgba(242, 201, 76, 0.65);
    background: rgba(88, 64, 14, 0.72);
    color: #fff6d4;
    font: inherit;
    font-size: 0.72rem;
    font-weight: 600;
    cursor: pointer;
  }
  .qm-prep-btn:hover {
    background: rgba(132, 96, 20, 0.85);
  }
  .ground-ship-bar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    flex-wrap: wrap;
    gap: 0.4rem 0.65rem;
    margin-bottom: 0.45rem;
    padding: 0.35rem 0.55rem;
    border-radius: 6px;
    border: 1px solid rgba(56, 189, 248, 0.42);
    background: rgba(8, 28, 40, 0.9);
    color: #e0f2fe;
    font-family: var(--mono, monospace);
    font-size: 0.74rem;
  }
  .ground-ship-bar.warn {
    border-color: rgba(251, 191, 36, 0.6);
    background: rgba(46, 28, 8, 0.78);
    color: #fef3c7;
  }
  .gsb-copy {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 0.45rem;
    min-width: 0;
  }
  .gsb-vitals {
    color: #bae6fd;
  }
  .gsb-btns {
    display: flex;
    align-items: center;
    gap: 0.35rem;
    flex: none;
  }
  .gsb-btn {
    padding: 0.14rem 0.52rem;
    border-radius: 4px;
    border: 1px solid #38bdf8;
    background: #0c4a6e;
    color: #e0f2fe;
    font: inherit;
    font-size: 0.72rem;
    font-weight: 700;
    cursor: pointer;
  }
  .gsb-btn.warn {
    border-color: #fbbf24;
    background: #78350f;
    color: #fef3c7;
  }
  .rig-find {
    margin: 0.25rem 0;
    padding: 0.35rem 0.5rem;
    border-radius: 4px;
    border: 1px solid #e879f9;
    background: rgba(60, 16, 72, 0.6);
    font-size: 0.76rem;
  }
  .rig-find p {
    margin: 0.2rem 0 0;
  }
  .site-sub-row {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.35rem;
  }
  .site-low-fuel {
    color: #fbbf24;
    font-weight: 700;
  }
  .site-undock-btn {
    padding: 0.08rem 0.4rem;
    border-radius: 4px;
    border: 1px solid rgba(52, 211, 153, 0.55);
    background: rgba(13, 110, 76, 0.5);
    color: #dcfce7;
    font: inherit;
    font-size: 0.68rem;
    font-weight: 700;
    cursor: pointer;
    flex: none;
  }
  .site-undock-btn.warn {
    border-color: rgba(251, 191, 36, 0.65);
    background: rgba(120, 53, 15, 0.65);
    color: #fef3c7;
  }
  /* Wave D (P4): Tactile 4-Stage Surface Prospecting Pipeline Strip */
  .surface-pipeline-strip {
    display: flex;
    justify-content: space-between;
    align-items: center;
    flex-wrap: wrap;
    gap: 0.45rem;
    padding: 0.38rem 0.6rem;
    margin: 0 0 0.45rem;
    border-radius: 6px;
    border: 1px solid rgba(56, 189, 248, 0.35);
    background: rgba(8, 18, 30, 0.92);
    font-size: 0.78rem;
  }
  .sp-stages {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 0.3rem;
  }
  .sp-arrow {
    color: #64748b;
    font-size: 0.75rem;
  }
  .sp-step {
    border-radius: 4px;
    padding: 0.16rem 0.5rem;
    font: inherit;
    font-size: 0.74rem;
    font-weight: 700;
    cursor: pointer;
    border: 1px solid rgba(100, 116, 139, 0.45);
    background: rgba(15, 23, 42, 0.85);
    color: #94a3b8;
  }
  .sp-step.done {
    border-color: rgba(52, 211, 153, 0.65);
    background: rgba(16, 74, 52, 0.55);
    color: #6ee7b7;
  }
  .sp-step.active {
    border-color: rgba(251, 191, 36, 0.85);
    background: rgba(146, 64, 14, 0.62);
    color: #fef3c7;
  }
  .sp-step.urgent {
    border-color: rgba(248, 113, 113, 0.85);
    background: rgba(153, 27, 27, 0.75);
    color: #fee2e2;
  }
  .sp-telemetry {
    font-family: var(--mono, monospace);
    font-size: 0.73rem;
    color: #7dd3fc;
  }
  .sp-alert {
    padding: 0.1rem 0.45rem;
    border-radius: 999px;
    font-size: 0.7rem;
    font-weight: 800;
  }
  .sp-alert.full {
    background: rgba(146, 64, 14, 0.78);
    border: 1px solid rgba(251, 191, 36, 0.85);
    color: #fef3c7;
  }
  .sp-alert.low-bat {
    background: rgba(153, 27, 27, 0.82);
    border: 1px solid rgba(248, 113, 113, 0.85);
    color: #fee2e2;
  }
  .sp-drive-btn {
    border-radius: 4px;
    padding: 0.16rem 0.55rem;
    font: inherit;
    font-size: 0.74rem;
    font-weight: 700;
    cursor: pointer;
    border: 1px solid rgba(56, 189, 248, 0.65);
    background: rgba(14, 62, 88, 0.82);
    color: #e0f2fe;
  }
  .sp-drive-btn.rich {
    border-color: rgba(52, 211, 153, 0.8);
    background: rgba(12, 82, 56, 0.82);
    color: #d1fae5;
  }
  .sp-drive-btn.quest {
    border-color: rgba(251, 191, 36, 0.88);
    background: rgba(146, 64, 14, 0.78);
    color: #fef3c7;
  }
  .sandbox-payout-strip {
    display: flex;
    justify-content: space-between;
    align-items: center;
    flex-wrap: wrap;
    gap: 0.45rem;
    padding: 0.34rem 0.6rem;
    margin: 0 0 0.45rem;
    border-radius: 6px;
    border: 1px solid rgba(52, 211, 153, 0.4);
    background: rgba(8, 28, 26, 0.9);
    font-size: 0.76rem;
  }
  .sps-copy {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.5rem;
  }
  .sps-cargo {
    color: #a7f3d0;
  }
  .sps-hopper-warn {
    color: #fcd34d;
    font-weight: 700;
  }
  .sps-btns {
    display: flex;
    align-items: center;
    gap: 0.35rem;
  }
  .wash-family-strip {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.35rem;
    margin: 0 0 0.35rem;
  }
  .wash-fam-pill {
    display: inline-flex;
    align-items: center;
    gap: 0.32rem;
    padding: 0.2rem 0.5rem;
    border-radius: 5px;
    border: 1px solid rgba(100, 116, 139, 0.42);
    background: rgba(15, 23, 42, 0.85);
    color: #cbd5e1;
    font: inherit;
    font-size: 0.72rem;
    font-weight: 700;
    cursor: pointer;
  }
  .wash-fam-pill:hover {
    border-color: rgba(56, 189, 248, 0.72);
    color: #f8fafc;
  }
  .wash-fam-pill.active {
    border-color: rgba(56, 189, 248, 0.9);
    background: rgba(14, 74, 110, 0.9);
    color: #f0f9ff;
  }
  .wash-fam-pill.best {
    border-color: rgba(250, 204, 21, 0.75);
    background: rgba(66, 48, 12, 0.78);
    color: #fef3c7;
  }
  .wf-price {
    color: #86efac;
    font-weight: 600;
  }
  .wf-best-tag {
    font-size: 0.62rem;
    font-weight: 800;
    padding: 0.02rem 0.3rem;
    border-radius: 3px;
    background: rgba(234, 179, 8, 0.26);
    color: #fde047;
    text-transform: uppercase;
  }
  .wash-best-btn {
    margin-left: auto;
    padding: 0.16rem 0.5rem;
    border-radius: 4px;
    border: 1px solid rgba(250, 204, 21, 0.72);
    background: rgba(113, 63, 18, 0.86);
    color: #fef3c7;
    font: inherit;
    font-size: 0.72rem;
    font-weight: 700;
    cursor: pointer;
  }
  .wash-best-btn:hover {
    background: rgba(146, 64, 14, 0.95);
  }
  .wm-top-pill {
    margin-left: auto;
    font-size: 0.68rem;
    font-weight: 800;
    padding: 0.06rem 0.42rem;
    border-radius: 4px;
    background: rgba(20, 83, 45, 0.78);
    color: #86efac;
  }
  .wash-market-bar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.45rem;
    padding: 0.3rem 0.6rem;
    margin: 0 0 0.4rem;
    border-radius: 6px;
    border: 1px solid rgba(56, 189, 248, 0.34);
    background: rgba(8, 22, 34, 0.9);
    font-size: 0.76rem;
    color: #dbeafe;
  }
  .wm-tag {
    font-size: 0.66rem;
    font-weight: 800;
    padding: 0.06rem 0.4rem;
    border-radius: 4px;
    background: rgba(146, 64, 14, 0.78);
    color: #fef3c7;
  }
  .wm-hold {
    color: #86efac;
  }
  .sites-head-row {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.35rem;
    flex-wrap: wrap;
  }
  .site-filter-chips {
    display: inline-flex;
    align-items: center;
    gap: 0.25rem;
  }

  /* Wave M: Sounding Pins, Yield Pills, and Mining Claims Portfolio */
  .sounding-pin {
    cursor: pointer;
  }
  .reading-row-item {
    display: flex;
    flex-direction: column;
    gap: 0.2rem;
    margin-bottom: 0.25rem;
  }
  .grade-pill {
    display: inline-block;
    padding: 0 0.3rem;
    border-radius: 3px;
    border: 1px solid currentColor;
    font-size: 0.68rem;
    font-weight: 700;
    margin-right: 0.2rem;
  }
  .reading-quick-btns,
  .claims-toolbar {
    display: flex;
    flex-wrap: wrap;
    gap: 0.25rem;
  }
  .mini-pin-btn {
    border-radius: 3px;
    padding: 0.1rem 0.42rem;
    font: inherit;
    font-size: 0.7rem;
    font-weight: 700;
    cursor: pointer;
    border: 1px solid rgba(56, 189, 248, 0.45);
    background: rgba(15, 32, 52, 0.88);
    color: #e0f2fe;
  }
  .rig-op-row {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 0.3rem;
    margin-top: 0.16rem;
  }
  .rig-op-badge {
    font-size: 0.65rem;
    font-weight: 800;
    padding: 0.04rem 0.34rem;
    border-radius: 3px;
  }
  .rig-op-badge.run {
    background: rgba(14, 116, 144, 0.72);
    color: #cffafe;
  }
  .rig-op-badge.plan {
    background: rgba(21, 128, 61, 0.72);
    color: #dcfce7;
  }
  .sp-auto-ops {
    display: inline-flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 0.3rem;
  }
  .sp-auto-btn {
    border-radius: 4px;
    padding: 0.14rem 0.48rem;
    font: inherit;
    font-size: 0.71rem;
    font-weight: 700;
    cursor: pointer;
    border: 1px solid rgba(56, 189, 248, 0.5);
    background: rgba(15, 32, 52, 0.88);
    color: #e2e8f0;
  }
  .sp-auto-btn.ready {
    border-color: rgba(52, 211, 153, 0.65);
    background: rgba(6, 78, 59, 0.82);
    color: #d1fae5;
  }
  .sp-auto-btn.warn {
    border-color: rgba(251, 191, 36, 0.65);
    background: rgba(120, 53, 15, 0.82);
    color: #fef3c7;
  }
  .sp-auto-btn.danger {
    border-color: rgba(248, 113, 113, 0.7);
    background: rgba(127, 29, 29, 0.84);
    color: #fee2e2;
  }
  .sp-auto-btn.launch,
  .mini-pin-btn.launch {
    border-color: rgba(52, 211, 153, 0.78);
    background: rgba(6, 95, 70, 0.9);
    color: #ecfdf5;
  }
  .sp-auto-btn.dump {
    border-color: rgba(249, 115, 22, 0.65);
    background: rgba(124, 45, 18, 0.84);
    color: #ffedd5;
  }
  .rig-pill.bay {
    background: rgba(30, 58, 138, 0.75);
    color: #dbeafe;
  }
  .sp-auto-btn:disabled {
    opacity: 0.48;
    cursor: not-allowed;
  }
  .mini-pin-btn.mine {
    border-color: rgba(52, 211, 153, 0.65);
    background: rgba(12, 68, 48, 0.75);
    color: #a7f3d0;
  }
  .mini-pin-btn.warn {
    border-color: rgba(248, 113, 113, 0.65);
    background: rgba(110, 26, 26, 0.75);
    color: #fecaca;
  }
  .claims-portfolio {
    margin-top: 0.6rem;
    padding-top: 0.5rem;
    border-top: 1px solid rgba(71, 85, 105, 0.5);
    display: flex;
    flex-direction: column;
    gap: 0.35rem;
  }
  .claims-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.35rem;
    flex-wrap: wrap;
    font-size: 0.76rem;
  }
  .site-ore-market-bar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.35rem;
    padding: 0.32rem 0.48rem;
    margin-bottom: 0.4rem;
    border-radius: 5px;
    border: 1px solid rgba(52, 211, 153, 0.48);
    background: rgba(8, 38, 30, 0.62);
    color: #d1fae5;
    font-size: 0.74rem;
  }
  .som-pill {
    font-family: var(--font-mono);
    font-size: 0.68rem;
    font-weight: 700;
    padding: 0.06rem 0.34rem;
    border-radius: 4px;
    border: 1px solid rgba(251, 191, 36, 0.5);
    background: rgba(92, 56, 12, 0.48);
    color: #fde68a;
  }
  .som-pill.hold {
    border-color: rgba(56, 189, 248, 0.5);
    background: rgba(12, 54, 82, 0.52);
    color: #bae6fd;
  }
  .reading-val-pill {
    display: inline-block;
    font-family: var(--font-mono);
    font-size: 0.66rem;
    font-weight: 700;
    padding: 0.02rem 0.3rem;
    border-radius: 4px;
    border: 1px solid rgba(52, 211, 153, 0.48);
    background: rgba(6, 78, 59, 0.46);
    color: #6ee7b7;
  }
  .reading-portfolio-bar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 0.35rem;
    padding: 0.32rem 0.48rem;
    margin-bottom: 0.4rem;
    border-radius: 5px;
    border: 1px solid rgba(251, 191, 36, 0.42);
    background: rgba(36, 26, 8, 0.62);
    color: #fef3c7;
    font-size: 0.72rem;
  }
  .rp-summary {
    font-weight: 600;
  }
  .rp-filters {
    display: flex;
    flex-wrap: wrap;
    gap: 0.25rem;
  }
  .rp-chip {
    font-family: var(--font-mono);
    font-size: 0.66rem;
    font-weight: 700;
    padding: 0.1rem 0.36rem;
    border-radius: 4px;
    border: 1px solid rgba(148, 163, 184, 0.4);
    background: rgba(15, 23, 42, 0.78);
    color: #cbd5e1;
    cursor: pointer;
  }
  .rp-chip.on {
    border-color: rgba(251, 191, 36, 0.78);
    background: rgba(120, 53, 15, 0.72);
    color: #fef08a;
  }
  .sp-drive-btn.top-value {
    border-color: rgba(250, 204, 21, 0.72);
    background: rgba(113, 63, 18, 0.88);
    color: #fef08a;
  }
  .best-ground-site-bar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 0.45rem;
    padding: 0.34rem 0.56rem;
    margin-bottom: 0.42rem;
    border-radius: 5px;
    border: 1px solid rgba(250, 204, 21, 0.55);
    background: rgba(78, 52, 10, 0.52);
    color: #fef3c7;
    font-size: 0.75rem;
  }
  .best-site-plan-btn {
    border-radius: 4px;
    padding: 0.18rem 0.52rem;
    font: inherit;
    font-size: 0.72rem;
    font-weight: 800;
    cursor: pointer;
    border: 1px solid rgba(250, 204, 21, 0.75);
    background: rgba(133, 77, 14, 0.9);
    color: #fef9c3;
  }
  .best-site-plan-btn:disabled {
    opacity: 0.48;
    cursor: not-allowed;
  }
  .best-site-badge {
    display: inline-block;
    padding: 0 0.3rem;
    border-radius: 3px;
    background: rgba(161, 98, 7, 0.78);
    color: #fef08a;
    font-size: 0.66rem;
    font-weight: 800;
  }
  .site-yield-pill {
    color: #6ee7b7;
    font-family: var(--font-mono);
    font-weight: 700;
  }
  .mini-pin-btn.best-sort {
    border-color: rgba(250, 204, 21, 0.72);
    background: rgba(113, 63, 18, 0.85);
    color: #fef08a;
  }
  .mini-pin-btn:disabled {
    opacity: 0.48;
    cursor: not-allowed;
  }
  .sp-fleet-est {
    font-family: var(--font-mono);
    font-size: 0.7rem;
    font-weight: 700;
    padding: 0.08rem 0.38rem;
    border-radius: 4px;
    border: 1px solid rgba(56, 189, 248, 0.45);
    background: rgba(12, 46, 72, 0.65);
    color: #bae6fd;
  }
  .claims-summary-bar {
    padding: 0.24rem 0.45rem;
    border-radius: 4px;
    border: 1px solid rgba(56, 189, 248, 0.35);
    background: rgba(14, 34, 54, 0.72);
    color: #bae6fd;
    font-family: var(--font-mono);
    font-size: 0.71rem;
    font-weight: 700;
  }
  .mini-pin-btn.warn.armed {
    border-color: rgba(248, 113, 113, 0.9);
    background: rgba(153, 27, 27, 0.92);
    color: #fee2e2;
    font-weight: 800;
  }
  .site-claim-pill {
    display: inline-block;
    padding: 0 0.3rem;
    border-radius: 3px;
    background: rgba(146, 64, 14, 0.86);
    color: #fef3c7;
    font-size: 0.66rem;
    font-weight: 800;
  }
  .site-claim-pill.renew {
    background: rgba(16, 102, 74, 0.9);
    color: #a7f3d0;
  }
</style>
