import { describe, expect, it } from "vitest";
import {
  buildGroundEvadeBreakCommands,
  buildGroundStancePresetCommands,
  buildSimAiClassCommand,
  buildSimMindProfileCommand,
  buildSimQuickPresetCommands,
  classifyContactRowMeta,
  computeCompactOddsFloorPct,
  computeGroundCompassTape,
  computeOwnHullIntegrityPct,
  computeSimAiFillOptions,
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
  evaluateGroundVisorArmorQuads,
  evaluateGroundVisorObjective,
  evaluateGroundVisorOwnVitals,
  evaluateGroundVisorRangefinder,
  extractGroundVisorCombatFeedback,
  evaluateGroundVolleyPlan,
  evaluateLockedTargetDossier,
  evaluateObjectiveTelemetry,
  evaluateOwnArmorAdvisory,
  evaluatePendingDetachmentOrder,
  evaluateRangeAdvice,
  evaluateTerrainTactics,
  evaluateThermalTelemetry,
  evaluateUnscannedContactAdvisory,
  evaluateWeaponFit,
  extractIncomingHullImpact,
  filterAndSortContactRows,
  formatClockPosition,
  formatGroundWreckDebriefSummary,
  formatMatchModeBadge,
  formatOddsFloorBadge,
  formatRelativeArcBadge,
  formatShipSimLeaderBadge,
  formatSquadOrderCommand,
  formatWeaponArmedSpec,
  formatWeaponCycleCountdown,
  isGroundPowerNotOnline,
  mergeSimHistoryReplays,
  parseSimHistoryMatchLines,
  pickBestHostileContact,
  resolveSimChassisDossier,
  sampleArenaTerrainAt,
  summarizeCatchupReport,
  summarizeCombatEvents,
  summarizeDetachmentRoster,
  summarizeGroundWeaponsReadiness,
  summarizeLockedWeaponOdds,
  summarizeSectionHealthCounts,
  summarizeSensorForces,
  summarizeStandingOrder,
} from "./groundCombatTactics";
import { listLiveHostileContacts, type ArenaMap, type CockpitContact, type CockpitFrame, type CockpitNotice, type CockpitWeapon } from "$lib/cockpit";

function makeWeapon(overrides: Partial<CockpitWeapon> = {}): CockpitWeapon {
  return {
    id: "cannon",
    ready: true,
    ready_in_ms: 0,
    rounds: 14,
    rounds_max: 20,
    percent: 62,
    heat_per_shot: 25,
    bands_cm: [15_000, 35_000, 60_000],
    armed: null,
    ...overrides,
  };
}

function makeFrame(overrides: Partial<CockpitFrame> = {}): CockpitFrame {
  return {
    seated: true,
    match: 42,
    callsign: "RA",
    cell: [10, 10],
    power: "online",
    blocked: false,
    wreck: false,
    immobile: false,
    speed_kph: 20,
    heading_deg: 90,
    heat: { heat: 60, max: 100, overheated: false },
    receiver: null,
    ecm: "off",
    tempo: "engaged",
    mode: "skirmish",
    scope: "hostile",
    lock_designator: "BA",
    lock_range_m: 300,
    lock_percent: 62,
    sections: [],
    weapons: [
      makeWeapon({ id: "cannon", percent: 62, heat_per_shot: 25, bands_cm: [15_000, 35_000, 60_000] }),
      makeWeapon({
        id: "machine_gun",
        ready: true,
        rounds: 40,
        rounds_max: 500,
        percent: 24,
        heat_per_shot: 0,
        bands_cm: [12_000, 25_000],
      }),
    ],
    rules: [],
    contacts: [
      {
        designator: "BA",
        alias: null,
        class: "tank",
        bearing_deg: 137,
        relative_deg: 47,
        band: "effective",
        range_m: 300,
        age_ms: 0,
        age_s: 0,
        moving: true,
        cell: [36, 14],
        friendly: false,
        relation: "hostile",
        party: "B",
        condition: { table: 0, bands: "gyrd", age_ms: 500 },
        aspect: "rear",
        reads_dead: false,
        odds: [
          { weapon: "cannon", p_permille: 620, percent: 62 },
          { weapon: "machine_gun", p_permille: 240, percent: 24 },
        ],
        fatal: ["hull", "engine"],
      },
    ],
    scan_tables: [["engine", "hull", "tracks", "turret"]],
    notices: [],
    catchup: null,
    t_ms: 12_000,
    order: null,
    odds_floor_permille: 100,
    armed: true,
    mind: null,
    unit_type: "tacsim.unit.line_tank",
    weapons_free: true,
    max_speed_kph: 54,
    reverse_kph: 20,
    campaign: null,
    ground: [],
    rig: null,
    ...overrides,
  };
}

describe("groundCombatTactics", () => {
  it("evaluates weapon range fit across close, effective, far, and out-of-range", () => {
    const cannon = makeWeapon();
    expect(evaluateWeaponFit(cannon, 100, { heat: 20, max: 100, overheated: false }).rangeFit).toBe("close");
    expect(evaluateWeaponFit(cannon, 300, { heat: 20, max: 100, overheated: false }).rangeFit).toBe("effective");
    expect(evaluateWeaponFit(cannon, 500, { heat: 20, max: 100, overheated: false }).rangeFit).toBe("far");
    expect(evaluateWeaponFit(cannon, 650, { heat: 20, max: 100, overheated: false }).rangeFit).toBe("out_of_range");
    expect(evaluateWeaponFit(cannon, null, null).rangeLabel).toBe("Max 600m");
  });

  it("flags thermal overheat risk for hot weapons while exempting cold guns", () => {
    const hot = makeWeapon({ heat_per_shot: 35 });
    const cold = makeWeapon({ id: "mg", heat_per_shot: 0 });
    const heat = { heat: 70, max: 100, overheated: false };

    const hotFit = evaluateWeaponFit(hot, 200, heat);
    expect(hotFit.wouldOverheat).toBe(true);
    expect(hotFit.projectedHeatPct).toBe(105);

    const coldFit = evaluateWeaponFit(cold, 200, heat);
    expect(coldFit.isColdGun).toBe(true);
    expect(coldFit.wouldOverheat).toBe(false);
  });

  it("computes volley thermal projection only from ready weapons with ammo", () => {
    const weapons = [
      makeWeapon({ id: "cannon", ready: true, rounds: 10, rounds_max: 20, heat_per_shot: 30 }),
      makeWeapon({ id: "laser", ready: true, rounds: 0, rounds_max: 10, heat_per_shot: 40 }),
      makeWeapon({ id: "autocannon", ready: false, rounds: 5, rounds_max: 10, heat_per_shot: 20 }),
      makeWeapon({ id: "mg", ready: true, rounds: 100, rounds_max: 500, heat_per_shot: 0 }),
    ];
    const thermal = evaluateThermalTelemetry({ heat: 72, max: 100, overheated: false }, weapons);
    expect(thermal).not.toBeNull();
    expect(thermal?.headroom).toBe(28);
    expect(thermal?.readyVolleyHeat).toBe(30);
    expect(thermal?.volleyWouldOverheat).toBe(true);
    expect(thermal?.tone).toBe("critical");
  });

  it("builds locked target dossier with rear aspect advantage, best in-range weapon, and scan chips", () => {
    const dossier = evaluateLockedTargetDossier(makeFrame());
    expect(dossier).not.toBeNull();
    expect(dossier?.designator).toBe("BA");
    expect(dossier?.aspectLabel).toBe("Rear exposed");
    expect(dossier?.aspectTone).toBe("advantage");
    expect(dossier?.bestWeaponId).toBe("cannon");
    expect(dossier?.bestWeaponPercent).toBe(62);
    expect(dossier?.bestWeaponRangeLabel).toBe("Effective");
    expect(dossier?.fatalSections).toEqual(["hull", "engine"]);
    expect(dossier?.scanChips).toHaveLength(4);
  });

  it("summarizes high-signal combat events in reverse chronological order", () => {
    const notices: CockpitNotice[] = [
      {
        kind: "hit",
        designator: "BA",
        was: null,
        section: "turret",
        cause: null,
        refusal: null,
        order: null,
        weapon: "cannon",
        detail: null,
        friendly: false,
        spent: false,
      },
      {
        kind: "struck",
        designator: null,
        was: null,
        section: "hull",
        cause: null,
        refusal: null,
        order: null,
        weapon: null,
        detail: null,
        friendly: false,
        spent: false,
      },
      {
        kind: "kill",
        designator: "BA",
        was: null,
        section: null,
        cause: null,
        refusal: null,
        order: null,
        weapon: null,
        detail: null,
        friendly: false,
        spent: false,
      },
    ];
    const events = summarizeCombatEvents(notices);
    expect(events.map((e) => e.tone)).toEqual(["kill", "incoming", "hit"]);
    expect(events[0]?.summary).toBe("BA destroyed");
    expect(events[1]?.summary).toBe("Struck (hull)");
  });

  it("a hit on a dead section is in the event list and flashes the visor (B-317)", () => {
    const spent: CockpitNotice = {
      kind: "struck_spent",
      designator: null,
      was: null,
      section: "left_track",
      cause: null,
      refusal: null,
      order: null,
      weapon: null,
      detail: null,
      friendly: false,
      spent: true,
    };
    expect(summarizeCombatEvents([spent])).toEqual([
      { tone: "incoming", tag: "Incoming", summary: "Hit on a dead section (left_track)" },
    ]);
    expect(extractGroundVisorCombatFeedback([spent]).incomingFlash).toBe("struck");
  });

  it("the replay badge is the winner that leads the row, not a side in the reason (B-312)", () => {
    // Rows as `match_/record.rs` writes them.
    const rows = parseSimHistoryMatchLines(
      "  #12  blue won (red eliminated)  4 m 32 s  2 v 2  2026-09-24 14:02 UTC  (you flew RA)\n" +
        "  #11  red won (blue conceded)  1 m 2 s  2 v 2  2026-09-24 13:02 UTC\n" +
        "  #10  draw (both sides eliminated)  3 m 0 s  2 v 2  2026-09-24 12:02 UTC\n" +
        "  #9  aborted (the server restarted)  0 m 9 s  2 v 2  2026-09-24 11:02 UTC\n",
    );
    expect(rows.map((r) => r.badge)).toEqual(["BLUE", "RED", "MATCH", "MATCH"]);
  });

  it("computes speed presets, formats squad orders, and samples RLE arena terrain cover", () => {
    const presets = computeSpeedPresets(60, 20);
    expect(presets.map((p) => p.kph)).toEqual([-20, 30, 45, 60]);

    expect(formatSquadOrderCommand(null, "SCREEN", 135)).toBe("ORDER ALL SCREEN 135");
    expect(formatSquadOrderCommand(null, "SUPPORT")).toBe("ORDER ALL SUPPORT");
    expect(formatSquadOrderCommand("ORDER DT:7:8:9 ALL ", "WITHDRAW")).toBe(
      "ORDER DT:7:8:9 ALL WITHDRAW",
    );

    const map: ArenaMap = {
      seated: true,
      match: 42,
      surface: "proving_ground",
      cell_cm: 1000,
      width: 10,
      height: 2,
      origin_cell: [10, 10],
      rows: [
        [
          ["T", 4],
          [".", 6],
        ],
        [
          ["~", 2],
          ["^", 8],
        ],
      ],
      legend: [
        ["T", "Woods"],
        [".", "Open"],
        ["~", "Water"],
        ["^", "Ridge"],
      ],
      spots: [],
    };
    const selfCell = sampleArenaTerrainAt(map, [12, 10]);
    expect(selfCell).toEqual({ glyph: "T", name: "Woods", coverTone: "cover" });

    const frame = makeFrame({
      cell: [12, 10],
      contacts: [
        {
          ...makeFrame().contacts[0]!,
          cell: [15, 11],
        },
      ],
    });
    const terrain = evaluateTerrainTactics(map, frame);
    expect(terrain.selfTerrain?.name).toBe("Woods");
    expect(terrain.targetDesignator).toBe("BA");
    expect(terrain.targetTerrain).toEqual({ glyph: "^", name: "Ridge", coverTone: "rough" });
  });

  it("resolves simulator chassis dossiers and formats AI core class and quick-match presets", () => {
    const mech = resolveSimChassisDossier("tacsim.unit.biped_mk2");
    expect(mech.title).toBe("Biped Mk2");
    expect(mech.opticsSummary).toBe("Thermal Mk1");
    expect(resolveSimChassisDossier("unknown_chassis").id).toBe("line_tank");

    expect(buildSimAiClassCommand("0")).toBe("sim ai class 0");
    expect(buildSimAiClassCommand("ii")).toBe("sim ai class II");
    expect(buildSimAiClassCommand("III")).toBe("sim ai class III");
    expect(buildSimAiClassCommand("bogus")).toBe("sim ai class I");

    expect(buildSimQuickPresetCommands(6, "hold", 3)).toEqual(["sim ai 3", "sim mode hold"]);
    expect(buildSimQuickPresetCommands(1, "skirmish")).toEqual(["sim ai 1", "sim mode skirmish"]);
    expect(buildSimMindProfileCommand("sniper", false)).toBe("sim mind Standard profile Sniper");
    expect(buildSimMindProfileCommand("hunter", true)).toBe("sim ai mind Standard profile Hunter");
    expect(buildSimMindProfileCommand("none", true)).toBe("sim ai mind none");

    const base = makeFrame().contacts[0]!;
    const contacts = [
      { ...base, designator: "R2", friendly: true, relation: "friend" as const, range_m: 100, odds: [] },
      { ...base, designator: "B1", friendly: false, relation: "hostile" as const, range_m: 300, odds: [{ weapon: "cannon", p_permille: 450, percent: 45 }] },
      { ...base, designator: "B2", friendly: false, relation: "hostile" as const, range_m: 180, odds: [{ weapon: "cannon", p_permille: 880, percent: 88 }] },
    ];
    expect(pickBestHostileContact(contacts)).toEqual({ designator: "B2", bestOdds: 88, rangeM: 180 });
    const rows = contacts.map((c) => ({ designator: c.designator }));
    expect(filterAndSortContactRows(rows, contacts, "hostile", "odds").map((r) => r.designator)).toEqual(["B2", "B1"]);
    expect(filterAndSortContactRows(rows, contacts, "friendly", "default").map((r) => r.designator)).toEqual(["R2"]);

    const stressed = makeFrame({
      power: "off",
      immobile: true,
      heat: { heat: 95, max: 100, overheated: true },
      sections: [
        {
          id: "turret",
          condition: "crippled",
          internals: 4,
          internals_max: 10,
          facets: [{ id: "front", armor: 10, armor_max: 100 }],
        },
      ],
      weapons: [
        { ...makeFrame().weapons[0]!, id: "cannon", rounds: 0, rounds_max: 20 },
      ],
    });
    const alerts = evaluateGroundCombatAlerts(stressed);
    expect(alerts.map((a) => a.id)).toEqual([
      "power_off",
      "overheat",
      "immobile",
      "hull_critical",
      "ammo_empty",
    ]);
    expect(alerts.find((a) => a.id === "overheat")?.actionCommands).toEqual([
      "FIRE HOLD",
    ]);
    const mobileHot = evaluateGroundCombatAlerts(
      makeFrame({
        power: "online",
        immobile: false,
        heat: { heat: 95, max: 100, overheated: true },
      }),
    );
    expect(mobileHot.find((a) => a.id === "overheat")?.actionCommands).toEqual([
      "FIRE HOLD",
      "SPEED 0 QUIET",
    ]);
    expect(evaluateGroundCombatAlerts(makeFrame({ wreck: true }))).toEqual([]);

    const readiness = summarizeGroundWeaponsReadiness([
      makeWeapon({ id: "cannon", ready: true, rounds: 14, rounds_max: 20 }),
      makeWeapon({ id: "coax", ready: false, ready_in_ms: 1200, rounds: 4, rounds_max: 20 }),
      makeWeapon({ id: "missile", ready: false, ready_in_ms: 0, rounds: 0, rounds_max: 4 }),
    ]);
    expect(readiness).toEqual({
      total: 3,
      ready: 1,
      cooling: 1,
      dry: 1,
      totalRounds: 18,
      lowAmmo: true,
      summary: "1/3 ready · 1 cycling · 1 dry · 18 rds",
    });
    expect(summarizeGroundWeaponsReadiness([])).toBeNull();

    const jammedWarn = evaluateGroundCombatAlerts(
      makeFrame({ weapons: [], receiver: { budget: 70, budget_max: 100, reach_percent: 70 } }),
    );
    expect(jammedWarn).toEqual([
      { id: "sensors_jammed", severity: "warn", label: "Sensors Jammed", detail: "70% reach" },
    ]);
    const jammedCrit = evaluateGroundCombatAlerts(
      makeFrame({ weapons: [], receiver: { budget: 35, budget_max: 100, reach_percent: 35 } }),
    );
    expect(jammedCrit).toEqual([
      { id: "sensors_jammed", severity: "danger", label: "Sensors Jammed", detail: "35% reach" },
    ]);

    const objOff = evaluateObjectiveTelemetry(
      makeFrame({ cell: [10, 10], objective: { cell: [20, 10], letter: "A", radius_cells: 4 } }),
      1000,
    );
    expect(objOff).toEqual({
      label: "Obj A",
      rangeM: 100,
      bearingDeg: 90,
      onObjective: false,
      driveCommand: "DRIVE A",
      summary: "Obj A: 100m @ 090°",
    });
    const objOn = evaluateObjectiveTelemetry(
      makeFrame({ cell: [18, 10], objective: { cell: [20, 10], letter: "A", radius_cells: 4 } }),
      1000,
    );
    expect(objOn?.onObjective).toBe(true);
    expect(objOn?.summary).toBe("Obj A: On Point");
    // B-122: the server counts the square's corners, and nothing past its sides
    const at = (x: number, y: number): boolean | undefined =>
      evaluateObjectiveTelemetry(
        makeFrame({ cell: [x, y], objective: { cell: [30, 30], letter: "K", radius_cells: 5 } }),
        1000,
      )?.onObjective;
    expect(at(25, 25)).toBe(true);
    expect(at(24, 30)).toBe(false);

    const tally = summarizeSensorForces([
      { ...base, designator: "R2", friendly: true, relation: "friend", reads_dead: false },
      { ...base, designator: "B1", friendly: false, relation: "hostile", reads_dead: false },
      { ...base, designator: "B2", friendly: false, relation: "hostile", reads_dead: true },
      { ...base, designator: "X1", friendly: false, relation: "unknown", reads_dead: false },
    ]);
    expect(tally).toEqual({
      allies: 1,
      hostiles: 1,
      unknown: 1,
      total: 3,
      summary: "Sensors: 1 Ally · 1 Foe · 1 Unid",
    });
    expect(summarizeSensorForces([])).toBeNull();

    // Wave BB: Ground target range-band tactical advice
    const cannon = makeWeapon({ id: "cannon", bands_cm: [15_000, 35_000, 60_000] });
    expect(evaluateRangeAdvice([cannon], 250)).toEqual({
      label: "Range Optimal",
      tone: "optimal",
      closeMeters: 0,
    });
    expect(evaluateRangeAdvice([cannon], 480)).toEqual({
      label: "Close 130m",
      tone: "close",
      closeMeters: 130,
    });
    expect(
      evaluateRangeAdvice([makeWeapon({ rounds: 0, rounds_max: 20 })], 250),
    ).toBeNull();
    const farDossier = evaluateLockedTargetDossier(
      makeFrame({
        lock_designator: "B1",
        lock_range_m: 480,
        weapons: [cannon],
        contacts: [{ ...base, designator: "B1", range_m: 480 }],
      }),
    );
    expect(farDossier?.rangeAdvice).toBe("Close 130m");
    expect(farDossier?.rangeAdviceTone).toBe("close");

    expect(buildGroundStancePresetCommands("ambush")).toEqual([
      "EMCON off",
      "FIRE HOLD",
      "SPEED 0 QUIET",
    ]);
    expect(buildGroundStancePresetCommands("assault")).toEqual(["EMCON on", "FIRE FREE"]);

    // Wave BD: Path Blocked alert when movement is held by terrain/obstacle
    const blockedAlerts = evaluateGroundCombatAlerts(
      makeFrame({ weapons: [], blocked: true, immobile: false }),
    );
    expect(blockedAlerts).toEqual([
      {
        id: "movement_blocked",
        severity: "warn",
        label: "Path Blocked",
        detail: "Obstacle ahead",
        actionLabel: "Full Stop",
        actionCommands: ["SPEED 0 QUIET"],
      },
    ]);

    // Wave BE: Stale target sensor plot warning (>= 8s old)
    const staleDossier = evaluateLockedTargetDossier(
      makeFrame({
        lock_designator: "B1",
        contacts: [{ ...base, designator: "B1", age_s: 12 }],
      }),
    );
    expect(staleDossier?.stalePlot).toBe(true);
    const freshDossier = evaluateLockedTargetDossier(
      makeFrame({
        lock_designator: "B1",
        contacts: [{ ...base, designator: "B1", age_s: 2 }],
      }),
    );
    expect(freshDossier?.stalePlot).toBe(false);

    // Wave BF: Thermally-safe coordinated ground weapon volley
    const volleySafe = evaluateGroundVolleyPlan(
      makeFrame({
        lock_designator: "B1",
        lock_range_m: 200,
        heat: { heat: 70, max: 100, overheated: false },
        weapons: [
          makeWeapon({ id: "cannon", ready: true, percent: 82, heat_per_shot: 20, bands_cm: [15_000, 35_000, 60_000] }),
          makeWeapon({ id: "laser", ready: true, percent: 76, heat_per_shot: 25, bands_cm: [15_000, 35_000, 60_000] }),
          makeWeapon({ id: "coax", ready: true, percent: 60, heat_per_shot: 0, bands_cm: [15_000, 30_000] }),
        ],
        contacts: [{ ...base, designator: "B1", range_m: 200 }],
      }),
    );
    expect(volleySafe).toEqual({
      safeCommands: ["FIRE cannon", "FIRE coax"],
      allCommands: ["FIRE cannon", "FIRE laser", "FIRE coax"],
      safeCount: 2,
      totalCount: 3,
      wouldOverheat: true,
      label: "Safe Volley (2/3)",
    });

    // Wave BG: Detachment standing order tactical HUD badge
    expect(
      summarizeStandingOrder({
        squad: "alpha",
        objective: "ENGAGE",
        target: "B1",
        to: null,
        facing_mdeg: null,
        of: null,
        hold_fire: true,
        max_range_band: null,
        expires_in_ms: 45_000,
      }),
    ).toEqual({
      label: "Order: Engage B1 · Hold Fire · 45s",
      holdFire: true,
      expiresSec: 45,
    });
    expect(summarizeStandingOrder(null)).toBeNull();

    // Wave BH: Hull reclaim catch-up digest banner
    expect(
      summarizeCatchupReport({
        away_s: 42,
        cell_then: [10, 10],
        cell_now: [12, 11],
        power_then: "online",
        power_now: "online",
        wreck: false,
        contacts_new: ["B1", "B2"],
        contacts_lost: ["B3"],
        contacts_more: 0,
        sections: [
          {
            id: "hull",
            then: { condition: "intact", armour: 400, internals: 60 },
            now: { condition: "scarred", armour: 320, internals: 60 },
          },
        ],
        sections_more: 0,
        rounds_spent: [{ weapon: "cannon", rounds: 4 }],
        rounds_more: 0,
        machine: null,
      }),
    ).toEqual({
      awaySec: 42,
      summary: "Reclaimed after 42s away · +2/-1 contacts · 1 section changed · 4 rds spent",
      wreck: false,
    });
    expect(summarizeCatchupReport(null)).toBeNull();

    // Wave BI: Own-hull armor integrity & ±60° armor-angling recommendation
    const adv = evaluateOwnArmorAdvisory([
      {
        id: "hull",
        condition: "scarred",
        internals: 60,
        internals_max: 60,
        facets: [
          { id: "front", armor: 80, armor_max: 400 },
          { id: "left", armor: 240, armor_max: 300 },
          { id: "right", armor: 180, armor_max: 300 },
          { id: "rear", armor: 200, armor_max: 200 },
        ],
      },
    ]);
    expect(adv).toEqual({
      overallPct: 58,
      weakestFacet: "front",
      weakestPct: 20,
      critical: true,
      angleOffsetDeg: 60,
      angleLabel: "Angle Left",
      summary: "Armor 58% · Weak Front 20%",
    });

    // Wave BJ: Closest hostile threat & rear-flank ambush warning
    const flankThreat = evaluateClosestThreatAdvisory([
      { ...base, designator: "B1", range_m: 320, bearing_deg: 20, relative_deg: 15 },
      { ...base, designator: "B2", range_m: 115, bearing_deg: 190, relative_deg: 165 },
    ]);
    expect(flankThreat).toEqual({
      designator: "B2",
      rangeM: 115,
      bearingDeg: 190,
      relativeDeg: 165,
      rearOrFlank: true,
      dangerClose: true,
      label: "Threat: B2 115m @ 190° (Rear!)",
    });
    expect(evaluateClosestThreatAdvisory([])).toBeNull();

    // Wave BK: Exposed rear armor target opportunity (skips currently locked target)
    const rearOpp = evaluateExposedRearOpportunity(
      [
        { ...base, designator: "B1", range_m: 200, aspect: "rear", odds: [{ weapon: "cannon", p_permille: 820, percent: 82 }] },
        { ...base, designator: "B2", range_m: 180, aspect: "rear", odds: [{ weapon: "cannon", p_permille: 740, percent: 74 }] },
        { ...base, designator: "B3", range_m: 140, aspect: "front", odds: [{ weapon: "cannon", p_permille: 900, percent: 90 }] },
      ],
      "B1",
    );
    expect(rearOpp).toEqual({
      designator: "B2",
      rangeM: 180,
      bestOdds: 74,
      label: "Rear Exposed: B2 (180m · 74%)",
    });

    // Wave BM: Urgent pending detachment order alert evaluation
    const pendingOrd = evaluatePendingDetachmentOrder({
      id: "7",
      revision: "1",
      term: "2",
      leader_slot: 1,
      slots: [
        { slot: 1, callsign: "R1", pilot: "Lead", controller: "player", order_prefill: "ORDER DT:7:1:2 1 " },
      ],
      all_order_prefill: "ORDER DT:7:1:2 ALL ",
      my_order: { sequence: "4", from: "R1", objective: "HOLD RIDGE B", response: null },
      wilco_command: "WILCO DT:7:1 4",
      negative_command: "NEGATIVE DT:7:1 4",
    });
    expect(pendingOrd).toEqual({
      from: "R1",
      objective: "HOLD RIDGE B",
      wilcoCommand: "WILCO DT:7:1 4",
      negativeCommand: "NEGATIVE DT:7:1 4",
      label: "Pending Order (R1): HOLD RIDGE B",
    });
    expect(
      evaluatePendingDetachmentOrder({
        id: "7",
        revision: "1",
        term: "2",
        leader_slot: 1,
        slots: [],
        all_order_prefill: "ORDER DT:7:1:2 ALL ",
        my_order: { sequence: "4", from: "R1", objective: "HOLD RIDGE B", response: "wilco" },
        wilco_command: "WILCO DT:7:1 4",
        negative_command: "NEGATIVE DT:7:1 4",
      }),
    ).toBeNull();

    // Wave BN: Weapon cycle countdown & Compact odds floor badge
    expect(formatWeaponCycleCountdown({ ready: false, ready_in_ms: 2400 })).toBe("Cycling 2.4s");
    expect(formatWeaponCycleCountdown({ ready: true, ready_in_ms: 0 })).toBeNull();
    expect(formatOddsFloorBadge(350)).toBe("Floor 35%");
    expect(formatOddsFloorBadge(0)).toBeNull();
    expect(formatOddsFloorBadge(null)).toBeNull();

    // Wave BO: Unscanned / unclassified contact quick-scan advisory
    const unidPick = evaluateUnscannedContactAdvisory([
      { ...base, designator: "B1", range_m: 150, relation: "hostile", class: "line_tank", condition: null },
      { ...base, designator: "X3", range_m: 220, relation: "unknown", class: "unknown", condition: null },
    ]);
    expect(unidPick).toEqual({
      designator: "X3",
      rangeM: 220,
      unclassified: true,
      label: "Unid X3 (220m): close to identify",
    });
    const unscannedHostile = evaluateUnscannedContactAdvisory([
      { ...base, designator: "B1", range_m: 150, relation: "hostile", class: "line_tank", condition: null },
      { ...base, designator: "B2", range_m: 120, relation: "hostile", class: "line_tank", condition: { table: 0, bands: "gg", age_ms: 500 } },
    ]);
    expect(unscannedHostile).toEqual({
      designator: "B1",
      rangeM: 150,
      unclassified: false,
      label: "No reading on B1 (150m): close for a look",
    });

    // Wave BP: Crippled target finish-off opportunity (skips currently locked contact)
    const crippled = evaluateCrippledFinishOpportunity(
      [
        { ...base, designator: "B1", range_m: 170, condition: { table: 0, bands: "grrd", age_ms: 500 }, odds: [{ weapon: "cannon", p_permille: 700, percent: 70 }] },
        { ...base, designator: "B2", range_m: 210, condition: { table: 0, bands: "gyr", age_ms: 500 }, odds: [{ weapon: "cannon", p_permille: 650, percent: 65 }] },
        { ...base, designator: "B3", range_m: 120, condition: { table: 0, bands: "ggg", age_ms: 500 }, odds: [{ weapon: "cannon", p_permille: 900, percent: 90 }] },
      ],
      "B1",
    );
    expect(crippled).toEqual({
      designator: "B2",
      rangeM: 210,
      criticalSections: 1,
      bestOdds: 65,
      label: "Finish Crippled: B2 (210m · 65%)",
    });

    // Wave BQ: Ground sensor scope alert & ECM jammer posture pill
    expect(evaluateGroundScopeStatus("hostile", "on")).toEqual({
      scope: "hostile",
      tone: "hostile",
      ecmActive: true,
      label: "Scope: Hostile · ECM Jamming",
    });
    expect(evaluateGroundScopeStatus("unidentified", "off")).toEqual({
      scope: "unidentified",
      tone: "warn",
      ecmActive: false,
      label: "Scope: Unid · ECM Silent",
    });
    expect(evaluateGroundScopeStatus("clear", null)).toEqual({
      scope: "clear",
      tone: "clear",
      ecmActive: false,
      label: "Scope: Clear",
    });

    // Wave BR: Relative bearing turret arc & match mode pill
    expect(formatRelativeArcBadge(8)).toBe("Ahead");
    expect(formatRelativeArcBadge(172)).toBe("Astern");
    expect(formatRelativeArcBadge(55)).toBe("Stbd 55°");
    expect(formatRelativeArcBadge(-70)).toBe("Port 70°");
    expect(formatMatchModeBadge("skirmish")).toBe("Mode: Skirmish");
    expect(formatMatchModeBadge("range")).toBe("Mode: Range");
    expect(formatMatchModeBadge("")).toBeNull();

    // Wave BS: Ground contact row relation tone & tactical micro-badges
    expect(
      classifyContactRowMeta({
        ...base,
        relation: "hostile",
        aspect: "rear",
        moving: true,
        condition: { table: 0, bands: "gyr", age_ms: 400 },
      }),
    ).toEqual({
      relationTone: "hostile",
      isRearExposed: true,
      isCrippled: true,
      isMoving: true,
    });
    expect(
      classifyContactRowMeta({
        ...base,
        relation: "unknown",
        aspect: "rear",
        moving: false,
      }),
    ).toEqual({
      relationTone: "unknown",
      isRearExposed: false,
      isCrippled: false,
      isMoving: false,
    });
    expect(
      classifyContactRowMeta({
        ...base,
        reads_dead: true,
      }),
    ).toEqual({
      relationTone: "wreck",
      isRearExposed: false,
      isCrippled: false,
      isMoving: false,
    });

    // Wave BT: Sealed mind active profile & ROM fallback status pill
    expect(
      evaluateGroundMindStatus({
        name: "Standard Doctrine",
        card: null,
        sealedRules: [],
        profiles: ["hold", "aggressive"],
        active: 1,
        class: "II",
        core: "II",
        channels: ["helm", "sensors", "fire"],
        next_switch_ms: 99_000,
        off: false,
      }),
    ).toEqual({
      romFallback: false,
      activeProfile: "aggressive",
      classWord: "II",
      label: "Mind: aggressive (II)",
    });
    expect(
      evaluateGroundMindStatus({
        name: null,
        card: null,
        sealedRules: [],
        profiles: ["hold"],
        active: 0,
        class: "II",
        core: "II",
        channels: ["helm"],
        next_switch_ms: null,
        off: true,
      }),
    ).toEqual({
      romFallback: true,
      activeProfile: "hold",
      classWord: "II",
      label: "Mind: ROM Fallback",
    });

    // Wave BU: Ship-Sim drill leaderboard leader badge & multi-section structural health counts
    expect(
      formatShipSimLeaderBadge({
        rig_name: "Sim Pod",
        hull_name: "Phoenix",
        ship_class: "Dray",
        mode: "drill",
        active_drill: "gauntlet",
        drill_title: "Gauntlet",
        target_s: 90,
        my_best_score: 820,
        my_best_rank: 2,
        leader_pilot: "Kestrel",
        leader_score: 940,
        leader_elapsed_s: 72,
        relay_delay_s: 0,
        docked: true,
        voyage_dest: null,
        voyage_eta_s: null,
        voyage_pct: null,
        voyage_summary: null,
      }),
    ).toBe("Leader: Kestrel (940 · 01:12)");
    expect(
      summarizeSectionHealthCounts([
        { id: "hull", condition: "intact", internals: 60, internals_max: 60, facets: [] },
        { id: "turret", condition: "crippled", internals: 15, internals_max: 60, facets: [] },
        { id: "drive", condition: "destroyed", internals: 0, internals_max: 40, facets: [] },
      ]),
    ).toEqual({
      intact: 1,
      scarred: 0,
      critical: 1,
      destroyed: 1,
      total: 3,
      label: "Sections: 1/3 Intact · 1 Crit · 1 Lost",
    });

    // Wave BV: Active autopilot motor & hull posture evaluation
    expect(evaluateGroundMotorStatus({ goal: "B", outcome: null }, "guard")).toEqual({
      motorState: "active",
      motorGoal: "B",
      motorLabel: "Auto-Drive: B",
      canHold: true,
      canRelease: true,
      posture: "guard",
      postureLabel: "Posture: Guard",
    });
    expect(evaluateGroundMotorStatus({ goal: "C", outcome: "no_route" }, "hold")).toEqual({
      motorState: "no_route",
      motorGoal: "C",
      motorLabel: "No Route: C",
      canHold: false,
      canRelease: true,
      posture: "hold",
      postureLabel: "Posture: Hold",
    });
    expect(evaluateGroundMotorStatus({ goal: "B", outcome: "arrived" }, null)).toEqual({
      motorState: "arrived",
      motorGoal: "B",
      motorLabel: "Arrived: B",
      canHold: false,
      canRelease: false,
      posture: null,
      postureLabel: null,
    });
    expect(evaluateGroundMotorStatus(null, null)).toBeNull();

    // Wave BW: Hold Fire gate conflict alert when locking a target with weapons_free === false
    const holdAlerts = evaluateGroundCombatAlerts(
      makeFrame({
        power: "online",
        weapons_free: false,
        lock_designator: "B2",
        rules: [{ slot: 1, action: "fire" }],
      }),
    );
    const holdAlert = holdAlerts.find((a) => a.id === "weapons_hold_lock");
    expect(holdAlert).toEqual({
      id: "weapons_hold_lock",
      severity: "warn",
      label: "Hold Fire Active",
      detail: "1 rules gated",
      actionLabel: "Set Weapons Free",
      actionCommands: ["FIRE FREE"],
    });

    // Wave BX: Evade Break escape macro turns opposite bearing + kicks full forward throttle
    expect(buildGroundEvadeBreakCommands(45, 72)).toEqual(["HEADING 225 QUIET", "SPEED 72 QUIET"]);
    expect(buildGroundEvadeBreakCommands(200, null)).toEqual(["HEADING 20 QUIET", "SPEED 60 QUIET"]);

    // Wave BZ: Shortest reload countdown when all ground weapons are cycling
    const allCycling = summarizeGroundWeaponsReadiness([
      makeWeapon({ id: "cannon", ready: false, ready_in_ms: 3400, rounds: 10, rounds_max: 20 }),
      makeWeapon({ id: "coax", ready: false, ready_in_ms: 1800, rounds: 8, rounds_max: 20 }),
    ]);
    expect(allCycling).toEqual({
      total: 2,
      ready: 0,
      cooling: 2,
      dry: 0,
      totalRounds: 18,
      lowAmmo: false,
      nextReadyMs: 1800,
      summary: "0/2 ready · 2 cycling · next 1.8s · 18 rds",
    });

    // Wave CA: Incoming hull impact & breach classifier (breach > disabled > hit)
    const mkNotice = (kind: string, section: string | null = null): CockpitNotice => ({
      kind,
      designator: null,
      was: null,
      section,
      refusal: null,
      cause: null,
      order: null,
      weapon: null,
      detail: null,
      friendly: false,
      spent: false,
    });
    expect(extractIncomingHullImpact([mkNotice("struck", "turret")])).toEqual({
      kind: "hit",
      section: "Turret",
      label: "Impact: Turret Struck",
    });
    expect(
      extractIncomingHullImpact([mkNotice("struck", "front_hull"), mkNotice("section_lost", "drive_bay")]),
    ).toEqual({
      kind: "breach",
      section: "Drive Bay",
      label: "Breach: Drive Bay Lost!",
    });
    expect(extractIncomingHullImpact([mkNotice("disabled")])).toEqual({
      kind: "disabled",
      section: null,
      label: "Drive Disabled!",
    });
    expect(extractIncomingHullImpact([mkNotice("hit")])).toBeNull();

    // Wave CC: Live visible Ground Combat force balance (advantage / outnumbered / even)
    const mkContact = (
      designator: string,
      friendly: boolean,
      relation: "hostile" | "friend",
      dead = false,
    ): CockpitContact => ({
      designator,
      alias: null,
      class: "line_tank",
      party: friendly ? "R" : "B",
      relation,
      cell: [10, 10] as [number, number],
      range_m: 150,
      bearing_deg: 0,
      relative_deg: 0,
      band: "medium",
      aspect: "front",
      friendly,
      moving: false,
      reads_dead: dead,
      age_ms: 0,
      age_s: 0,
      condition: null,
      odds: [],
      fatal: [],
    });
    expect(
      evaluateGroundForceBalance(
        [mkContact("B1", false, "hostile"), mkContact("B2", false, "hostile")],
        false,
      ),
    ).toEqual({ ownSide: 1, hostileSide: 2, tone: "danger", label: "Outnumbered 1v2" });
    expect(
      evaluateGroundForceBalance(
        [mkContact("R2", true, "friend"), mkContact("B1", false, "hostile")],
        false,
      ),
    ).toEqual({ ownSide: 2, hostileSide: 1, tone: "advantage", label: "Odds 2v1 (Adv)" });
    expect(
      evaluateGroundForceBalance([mkContact("B1", false, "hostile")], false),
    ).toEqual({ ownSide: 1, hostileSide: 1, tone: "even", label: "Odds 1v1" });

    // Wave CD: Per-weapon armed trigger spec pill (`Auto #1 >=65% · rear · keep 2 · <=350m`)
    expect(
      formatWeaponArmedSpec({
        slot: 1,
        target: "lock",
        min_permille: 650,
        percent: 65,
        aspects: ["rear"],
        keeps: 2,
        min_range_m: null,
        max_range_m: 350,
      }),
    ).toBe("Auto #1 >=65% · rear · keep 2 · <=350m");
    expect(
      formatWeaponArmedSpec({
        slot: 2,
        target: "best",
        min_permille: 500,
        percent: 50,
        aspects: ["front", "left", "right", "rear"],
        keeps: 0,
        min_range_m: 100,
        max_range_m: 400,
      }),
    ).toBe("Auto #2 >=50% · 100-400m");
    expect(formatWeaponArmedSpec(null)).toBeNull();

    // Wave CG: Detachment squad roster composition pill (`Squad 3 (1P/1NPC/1AI) · Leader R1`)
    expect(
      summarizeDetachmentRoster({
        id: "42",
        revision: "7",
        term: "3",
        leader_slot: 1,
        all_order_prefill: "ORDER DT:42:7:3 ALL ",
        my_order: null,
        wilco_command: null,
        negative_command: null,
        slots: [
          { slot: 1, callsign: "R1", pilot: "Ada", controller: "player", order_prefill: "ORDER DT:42:7:3 1 " },
          { slot: 2, callsign: "R2", pilot: "Maren", controller: "npc", order_prefill: "ORDER DT:42:7:3 2 " },
          { slot: 3, callsign: "R3", pilot: null, controller: "automated", order_prefill: "ORDER DT:42:7:3 3 " },
        ],
      }),
    ).toBe("Squad 3 (1P/1NPC/1AI) · Leader R1");
    expect(summarizeDetachmentRoster(null)).toBeNull();

    // Wave CI: Ground Combat live ±90° heading compass tape with locked target & objective markers
    const tape = computeGroundCompassTape(90, 120, 270);
    expect(tape.headingDeg).toBe(90);
    expect(tape.headingWord).toBe("E");
    expect(tape.ticks.map((t) => t.label)).toContain("E");
    expect(tape.lockedMarker?.deltaDeg).toBe(30);
    expect(tape.lockedMarker?.clamped).toBe(false);
    expect(tape.objectiveMarker?.clamped).toBe(true);

    // Wave CJ: Aggregate own-hull structural integrity percentage & Stale Target Plot alert
    expect(
      computeOwnHullIntegrityPct([
        { id: "hull", condition: "intact", internals: 60, internals_max: 60, facets: [] },
        { id: "turret", condition: "crippled", internals: 15, internals_max: 60, facets: [] },
        { id: "drive", condition: "destroyed", internals: 0, internals_max: 40, facets: [] },
      ]),
    ).toBe(47);
    const staleAlerts = evaluateGroundCombatAlerts(
      makeFrame({
        power: "online",
        weapons_free: true,
        lock_designator: "B1",
        contacts: [{ ...mkContact("B1", false, "hostile"), age_s: 12, age_ms: 12_000 }],
      }),
    );
    expect(staleAlerts.find((a) => a.id === "stale_lock")).toEqual({
      id: "stale_lock",
      severity: "warn",
      label: "Stale Target Plot",
      detail: "B1 (12s old): close the range for a fresh look",
    });

    // Wave CK: Post-combat ground wreck debrief plain-text copy summary
    expect(
      formatGroundWreckDebriefSummary({
        matchId: 77,
        mode: "skirmish",
        kills: 2,
        hits: 6,
        misses: 4,
        elapsedSec: 75,
        heat: { heat: 82, max: 100 },
      }),
    ).toBe("Match 77 Debrief (skirmish) · Kills 2 · Hits 6/10 (60%) · Time 01:15 · Heat 82/100");
    expect(
      formatGroundWreckDebriefSummary({
        matchId: null,
        kills: 0,
        hits: 0,
        misses: 0,
        elapsedSec: null,
        heat: null,
      }),
    ).toBe("Arena Debrief · Kills 0 · Hits 0/0");

    // Wave CM: Ground vehicle throttle gauge percentage & gear state
    expect(evaluateGroundThrottleGauge(50, 54, 20, false)).toEqual({ pct: 93, gear: "flank", label: "Flank 93%" });
    expect(evaluateGroundThrottleGauge(27, 54, 20, false)).toEqual({ pct: 50, gear: "cruise", label: "Cruise 50%" });
    expect(evaluateGroundThrottleGauge(-10, 54, 20, false)).toEqual({ pct: 50, gear: "rev", label: "Reverse 50%" });
    expect(evaluateGroundThrottleGauge(0, 54, 20, false)).toEqual({ pct: 0, gear: "stop", label: "Stopped" });
    expect(evaluateGroundThrottleGauge(10, 54, 20, true)).toEqual({ pct: 0, gear: "immobile", label: "Immobile" });

    // Wave CN: Web Gunner Visor laser rangefinder & weapon readiness bar
    const cnRf = evaluateGroundVisorRangefinder(
      makeFrame({
        weapons_free: true,
        lock_designator: "B1",
        lock_range_m: 180,
        weapons: [makeWeapon({ id: "cannon", ready: true, percent: 68 })],
        contacts: [{ ...mkContact("B1", false, "hostile"), aspect: "rear", range_m: 180 }],
      }),
    );
    expect(cnRf).toEqual({
      tone: "ready",
      weaponLabel: "Ready · cannon (14/20)",
      rangefinderLabel: "Lock B1 · 180m · Hit 68% · rear",
    });
    // Wave DF: Low-ammo warning (`!`) flips Gunner Visor rangefinder tone to warn
    expect(
      evaluateGroundVisorRangefinder(
        makeFrame({
          weapons_free: true,
          weapons: [makeWeapon({ id: "cannon", ready: true, rounds: 2, rounds_max: 20 })],
        }),
      ),
    ).toMatchObject({ tone: "warn", weaponLabel: "Ready · cannon (2/20!)" });
    // Wave DG: Stale locked target plot (age_s >= 10) appends `Stale Xs` and warns gunner
    expect(
      evaluateGroundVisorRangefinder(
        makeFrame({
          weapons_free: true,
          lock_designator: "B1",
          lock_range_m: 240,
          weapons: [makeWeapon({ id: "cannon", ready: true, rounds: 14, rounds_max: 20 })],
          contacts: [{ ...mkContact("B1", false, "hostile"), age_s: 14, range_m: 240 }],
        }),
      ),
    ).toMatchObject({ tone: "warn", rangefinderLabel: expect.stringContaining("Stale 14s") });
    const cnHold = evaluateGroundVisorRangefinder(
      makeFrame({
        weapons_free: false,
        lock_designator: null,
        contacts: [mkContact("B1", false, "hostile"), mkContact("B2", false, "hostile")],
      }),
    );
    expect(cnHold).toEqual({
      tone: "warn",
      weaponLabel: "Hold Fire",
      rangefinderLabel: "No Lock · 2 Hostiles · Near B1 150m (9 o'clock) · Tab",
    });

    // Wave CO: Web Gunner Visor kinetic hitmarker & perimeter incoming-damage flash classification
    expect(
      extractGroundVisorCombatFeedback([
        { kind: "hit" },
        { kind: "kill" },
        { kind: "section_lost" },
      ]),
    ).toEqual({ hitmarker: "kill", incomingFlash: "breach" });
    expect(
      extractGroundVisorCombatFeedback([
        { kind: "target_section_lost" },
        { kind: "struck" },
      ]),
    ).toEqual({ hitmarker: "crit", incomingFlash: "struck" });
    expect(extractGroundVisorCombatFeedback([])).toEqual({ hitmarker: "none", incomingFlash: "none" });

    // Wave CQ: Per-weapon locked target hit-odds breakdown chips
    expect(
      summarizeLockedWeaponOdds(
        makeFrame({
          lock_designator: "B1",
          weapons: [
            makeWeapon({ id: "cannon", ready: true, percent: 74 }),
            makeWeapon({ id: "mg", ready: false, percent: 42 }),
          ],
          contacts: [
            {
              ...mkContact("B1", false, "hostile"),
              odds: [
                { weapon: "cannon", p_permille: 740, percent: 74 },
                { weapon: "mg", p_permille: 420, percent: 42 },
              ],
            },
          ],
        }),
      ),
    ).toEqual([
      { id: "cannon", percent: 74, ready: true, tone: "high" },
      { id: "mg", percent: 42, ready: false, tone: "mid" },
    ]);

    // Wave CT: Relative clock-face bearing callouts (`12 o'clock` / `3 o'clock` / `6 o'clock` / `9 o'clock`)
    expect(formatClockPosition(90, 90)).toBe("12 o'clock");
    expect(formatClockPosition(180, 90)).toBe("3 o'clock");
    expect(formatClockPosition(270, 90)).toBe("6 o'clock");
    expect(formatClockPosition(0, 90)).toBe("9 o'clock");
    expect(formatClockPosition(355, 0)).toBe("12 o'clock");

    // Wave CV: Web Gunner Visor own-hull integrity, heat, and throttle corner strip
    const cvHot = evaluateGroundVisorOwnVitals(
      makeFrame({
        speed_kph: 45,
        max_speed_kph: 50,
        heat: { heat: 90, max: 100, overheated: true },
        sections: [
          {
            id: "hull",
            condition: "damaged",
            internals: 20,
            internals_max: 100,
            facets: [{ id: "front", armor: 20, armor_max: 100 }],
          },
        ],
      }),
    );
    expect(cvHot).toEqual({
      hullPct: 20,
      hullTone: "danger",
      weakFacetLabel: "Weak front 20%",
      heatLabel: "Heat 90/100",
      heatTone: "danger",
      ewLabel: "ECM Off",
      ewTone: "warn",
      holdFire: false,
      rulesLabel: null,
      throttleLabel: "Flank 90%",
    });
    // Wave DD: Standing rules count & Hold Fire posture surfaced in Gunner Visor own vitals
    const ddRules = evaluateGroundVisorOwnVitals(
      makeFrame({
        weapons_free: false,
        rules: [
          { slot: 1, action: "lock" },
          { slot: 2, action: "fire" },
        ],
      }),
    );
    expect(ddRules?.holdFire).toBe(true);
    expect(ddRules?.rulesLabel).toBe("2 Rules");
    // Wave DB: Gunner Visor EW/jamming telemetry (`Jammed 42%` / `ECM On`)
    expect(
      evaluateGroundVisorOwnVitals(
        makeFrame({ receiver: { budget: 12, budget_max: 40, reach_percent: 42 } }),
      )?.ewLabel,
    ).toBe("Jammed 42%");
    expect(
      evaluateGroundVisorOwnVitals(makeFrame({ ecm: "on" }))?.ewLabel,
    ).toBe("ECM On");
    // Wave CX: Healthy armor (> 50%) omits weakest facet warning
    const cxHealthy = evaluateGroundVisorOwnVitals(
      makeFrame({
        sections: [
          {
            id: "hull",
            condition: "good",
            internals: 90,
            internals_max: 100,
            facets: [
              { id: "front", armor: 90, armor_max: 100 },
              { id: "rear", armor: 80, armor_max: 100 },
            ],
          },
        ],
      }),
    );
    expect(cxHealthy?.weakFacetLabel).toBeNull();

    // Wave CY: Gunner Visor Hold/Objective range + clock-face bearing badge
    expect(
      evaluateGroundVisorObjective(
        makeFrame({
          cell: [10, 10],
          heading_deg: 0,
          objective: { letter: "B", cell: [24, 10], radius_cells: 3 },
        }),
      ),
    ).toEqual({
      onObjective: false,
      label: "Obj B · 140m · 3 o'clock",
    });
    expect(
      evaluateGroundVisorObjective(
        makeFrame({
          cell: [23, 10],
          heading_deg: 0,
          objective: { letter: "B", cell: [24, 10], radius_cells: 3 },
        }),
      ),
    ).toEqual({
      onObjective: true,
      label: "Obj B · On Point",
    });

    // Wave DL: Gunner Visor rangefinder shows locked target Vital! / Crippled / Scarred damage status
    expect(
      evaluateGroundVisorRangefinder(
        makeFrame({
          weapons_free: true,
          lock_designator: "B1",
          lock_range_m: 180,
          scan_tables: [["hull", "reactor"]],
          contacts: [
            {
              ...mkContact("B1", false, "hostile"),
              range_m: 180,
              condition: { table: 0, bands: "gr", age_ms: 500 },
              fatal: ["reactor"],
            },
          ],
        }),
      )?.rangefinderLabel,
    ).toContain("Vital!");
    expect(
      evaluateGroundVisorRangefinder(
        makeFrame({
          weapons_free: true,
          lock_designator: "B1",
          lock_range_m: 180,
          scan_tables: [["hull", "turret"]],
          contacts: [
            {
              ...mkContact("B1", false, "hostile"),
              range_m: 180,
              condition: { table: 0, bands: "gr", age_ms: 500 },
              fatal: null,
            },
          ],
        }),
      )?.rangefinderLabel,
    ).toContain("Crippled");

    // Wave DN: Multi-weapon battery readiness counter (`[1/2]`) in Gunner Visor weapon readout
    expect(
      evaluateGroundVisorRangefinder(
        makeFrame({
          weapons_free: true,
          weapons: [
            makeWeapon({ id: "cannon", ready: true, rounds: 14, rounds_max: 20 }),
            makeWeapon({ id: "mg", ready: false, ready_in_ms: 1200, rounds: 40, rounds_max: 50 }),
          ],
        }),
      )?.weaponLabel,
    ).toBe("Ready · cannon (14/20) [1/2]");

    // Wave DO: Gunner Visor prioritizes Reactor Cold when power is off & shows Moving cue on locked moving contact
    expect(
      evaluateGroundVisorRangefinder(
        makeFrame({
          power: "off",
          weapons_free: true,
          lock_designator: "B1",
          lock_range_m: 180,
          contacts: [{ ...mkContact("B1", false, "hostile"), moving: true, range_m: 180 }],
        }),
      ),
    ).toMatchObject({
      tone: "warn",
      weaponLabel: "Reactor Cold",
      rangefinderLabel: expect.stringContaining("Moving"),
    });

    // Wave DP: Gunner Visor own vitals sets blocked flag when path is obstructed
    expect(evaluateGroundVisorOwnVitals(makeFrame({ blocked: true }))?.blocked).toBe(true);
    expect(evaluateGroundVisorOwnVitals(makeFrame({ blocked: false }))?.blocked).toBeUndefined();
    // Wave DQ: Gunner Visor own vitals surfaces ECM Off when jamming pod is silenced, and null when no ECM pod
    expect(evaluateGroundVisorOwnVitals(makeFrame({ ecm: "off" }))).toMatchObject({
      ewLabel: "ECM Off",
      ewTone: "warn",
    });
    expect(evaluateGroundVisorOwnVitals(makeFrame({ ecm: null }))?.ewLabel).toBeNull();
    // Wave DS: Locked Target Dossier exposes held hull scan age in whole seconds
    expect(
      evaluateLockedTargetDossier(
        makeFrame({
          lock_designator: "B1",
          scan_tables: [["hull", "turret"]],
          contacts: [
            {
              ...mkContact("B1", false, "hostile"),
              condition: { table: 0, bands: "gy", age_ms: 18_400 },
            },
          ],
        }),
      )?.scanAgeS,
    ).toBe(18);
    // Wave DU: Gunner Visor own vitals exposes active squad standing order label
    expect(
      evaluateGroundVisorOwnVitals(
        makeFrame({
          order: {
            squad: "ALPHA",
            objective: "engage",
            target: "B1",
            to: null,
            facing_mdeg: null,
            of: null,
            hold_fire: false,
            max_range_band: null,
            expires_in_ms: 12_000,
          },
        }),
      )?.orderLabel,
    ).toBe("Order: engage B1");
  });

  it("Wave GS: evaluateLockedTargetDossier prefers ready weapons over cycling ones and never resurrects dry/OOR weapons from contact odds", () => {
    const readySecondary = evaluateLockedTargetDossier(
      makeFrame({
        lock_designator: "BA",
        lock_range_m: 240,
        heat: { heat: 85, max: 100, overheated: false },
        weapons: [
          makeWeapon({ id: "cannon", ready: false, ready_in_ms: 3200, percent: 82, heat_per_shot: 20, bands_cm: [15_000, 35_000, 60_000] }),
          makeWeapon({ id: "coax_laser", ready: true, ready_in_ms: 0, rounds: 0, rounds_max: 0, percent: 65, heat_per_shot: 20, bands_cm: [15_000, 35_000, 50_000] }),
        ],
      }),
    );
    expect(readySecondary?.bestWeaponId).toBe("coax_laser");
    expect(readySecondary?.bestWeaponReady).toBe(true);
    expect(readySecondary?.bestWeaponWouldOverheat).toBe(true);

    const allCycling = evaluateLockedTargetDossier(
      makeFrame({
        lock_designator: "BA",
        lock_range_m: 240,
        weapons: [
          makeWeapon({ id: "cannon", ready: false, ready_in_ms: 3200, percent: 82, bands_cm: [15_000, 35_000, 60_000] }),
          makeWeapon({ id: "machine_gun", ready: false, ready_in_ms: 1400, percent: 45, bands_cm: [15_000, 35_000] }),
        ],
      }),
    );
    expect(allCycling?.bestWeaponId).toBe("cannon");
    expect(allCycling?.bestWeaponReady).toBe(false);
    expect(allCycling?.bestWeaponReadyInMs).toBe(3200);

    const allDry = evaluateLockedTargetDossier(
      makeFrame({
        lock_designator: "BA",
        lock_range_m: 240,
        weapons: [
          makeWeapon({ id: "cannon", ready: true, rounds: 0, rounds_max: 20, percent: 82, bands_cm: [15_000, 35_000, 60_000] }),
          makeWeapon({ id: "machine_gun", ready: true, rounds: 0, rounds_max: 500, percent: 45, bands_cm: [15_000, 35_000] }),
        ],
      }),
    );
    expect(allDry?.bestWeaponId).toBeNull();
  });

  it("Wave GW: evaluateGroundVisorRangefinder prioritizes ready/cycling loaded weapons over dry slots and formats wrecked/all-dry locks cleanly", () => {
    // 1. Dry missiles (ready_in_ms=0) must NOT mask loaded cycling cannon (2.4s)
    const cycVisor = evaluateGroundVisorRangefinder(
      makeFrame({
        weapons_free: true,
        weapons: [
          makeWeapon({ id: "missiles", ready: false, ready_in_ms: 0, rounds: 0, rounds_max: 6, percent: 0 }),
          makeWeapon({ id: "cannon", ready: false, ready_in_ms: 2400, rounds: 10, rounds_max: 20, percent: 72 }),
        ],
      }),
    );
    expect(cycVisor?.weaponLabel).toBe("Cycle 2.4s · cannon (10/20) [0/2]");
    expect(cycVisor?.tone).toBe("warn");

    // 2. Two ready loaded weapons -> picks highest-odds ready gun
    const bestReadyVisor = evaluateGroundVisorRangefinder(
      makeFrame({
        weapons_free: true,
        weapons: [
          makeWeapon({ id: "machine_gun", ready: true, rounds: 40, rounds_max: 500, percent: 24 }),
          makeWeapon({ id: "cannon", ready: true, rounds: 14, rounds_max: 20, percent: 81 }),
        ],
      }),
    );
    expect(bestReadyVisor?.weaponLabel).toBe("Ready · cannon (14/20) [2/2]");

    // 3. All weapons dry -> danger Empty weapon label + No Ammo rangefinder (never stale Hit %)
    const dryVisor = evaluateGroundVisorRangefinder(
      makeFrame({
        weapons_free: true,
        lock_designator: "BA",
        lock_range_m: 300,
        weapons: [
          makeWeapon({ id: "cannon", ready: true, rounds: 0, rounds_max: 20, percent: 62 }),
          makeWeapon({ id: "machine_gun", ready: true, rounds: 0, rounds_max: 500, percent: 24 }),
        ],
      }),
    );
    expect(dryVisor?.tone).toBe("danger");
    expect(dryVisor?.weaponLabel).toBe("Empty · cannon (0/20) [0/2]");
    expect(dryVisor?.rangefinderLabel).toContain("No Ammo");
    expect(dryVisor?.rangefinderLabel).not.toContain("Hit 62%");

    // 4. Locked wrecked contact omits Hit % and prompts Wreck · Tab Next
    const wreckLockVisor = evaluateGroundVisorRangefinder(
      makeFrame({
        weapons_free: true,
        lock_designator: "BA",
        lock_range_m: 300,
        contacts: [{ ...makeFrame().contacts[0]!, reads_dead: true }],
      }),
    );
    expect(wreckLockVisor?.rangefinderLabel).toContain("Wreck · Tab Next");
    expect(wreckLockVisor?.rangefinderLabel).not.toContain("Hit 62%");
  });

  it("Wave HC: suppresses weapons_hold_lock on wrecked/dry locks, emits Target Wrecked with Next Hostile, and excludes zero-round guns from cooling count", () => {
    const drySummary = summarizeGroundWeaponsReadiness([
      makeWeapon({ id: "cannon", ready: false, ready_in_ms: 2400, rounds: 0, rounds_max: 20 }),
    ]);
    expect(drySummary?.cooling).toBe(0);
    expect(drySummary?.dry).toBe(1);
    expect(drySummary?.summary).not.toContain("cycling");

    const baseContact = makeFrame().contacts[0]!;
    const wreckAlerts = evaluateGroundCombatAlerts(
      makeFrame({
        power: "online",
        weapons_free: false,
        lock_designator: "BA",
        weapons: [makeWeapon({ id: "cannon", ready: true, rounds: 10, rounds_max: 20 })],
        contacts: [
          { ...baseContact, designator: "BA", friendly: false, relation: "hostile", reads_dead: true, range_m: 200 },
          { ...baseContact, designator: "B2", friendly: false, relation: "hostile", reads_dead: false, range_m: 320 },
        ],
      }),
    );
    expect(wreckAlerts.find((a) => a.id === "weapons_hold_lock")).toBeUndefined();
    expect(wreckAlerts.find((a) => a.id === "locked_wreck")).toEqual({
      id: "locked_wreck",
      severity: "warn",
      label: "Target Wrecked",
      detail: "BA destroyed",
      actionLabel: "Next Hostile (B2)",
      actionCommands: ["LOCK B2"],
    });

    // All-dry weapons on a live lock must also suppress weapons_hold_lock
    const dryAlerts = evaluateGroundCombatAlerts(
      makeFrame({
        power: "online",
        weapons_free: false,
        lock_designator: "B2",
        weapons: [makeWeapon({ id: "cannon", ready: false, rounds: 0, rounds_max: 20 })],
        contacts: [{ ...baseContact, designator: "B2", friendly: false, relation: "hostile", reads_dead: false, range_m: 320 }],
      }),
    );
    expect(dryAlerts.find((a) => a.id === "weapons_hold_lock")).toBeUndefined();
  });

  it("Wave HE: locked wreck dossier suppresses stalePlot and criticalVitals", () => {
    const baseContact = makeFrame().contacts[0]!;
    const wreckDossier = evaluateLockedTargetDossier(
      makeFrame({
        lock_designator: "BA",
        scan_tables: [["front", "left", "right", "engine"]],
        contacts: [
          {
            ...baseContact,
            designator: "BA",
            reads_dead: true,
            age_s: 18,
            age_ms: 18_000,
            fatal: ["engine"],
            condition: { table: 0, bands: "gggd", age_ms: 1000 },
          },
        ],
      }),
    );
    expect(wreckDossier).not.toBeNull();
    expect(wreckDossier?.readsDead).toBe(true);
    expect(wreckDossier?.stalePlot).toBe(false);
    expect(wreckDossier?.criticalVitals).toEqual([]);
  });

  it("Wave HK: locked wreck dossier suppresses hitPercent, bestWeaponId, and rangeAdvice", () => {
    const baseContact = makeFrame().contacts[0]!;
    const cannon = makeWeapon({
      id: "cannon",
      ready: true,
      percent: 78,
      rounds: 10,
      rounds_max: 20,
      bands_cm: [15_000, 35_000, 60_000],
    });
    const wreckDossier = evaluateLockedTargetDossier(
      makeFrame({
        lock_designator: "BA",
        lock_range_m: 200,
        lock_percent: 78,
        weapons: [cannon],
        contacts: [{ ...baseContact, designator: "BA", reads_dead: true, range_m: 200 }],
      }),
    );
    expect(wreckDossier).not.toBeNull();
    expect(wreckDossier?.readsDead).toBe(true);
    expect(wreckDossier?.hitPercent).toBeNull();
    expect(wreckDossier?.bestWeaponId).toBeNull();
    expect(wreckDossier?.bestWeaponPercent).toBeNull();
    expect(wreckDossier?.rangeAdvice).toBeNull();
  });

  it("Wave HU: relation:'own' allies are classified as friendly across targeting, filtering, force tally, alerts, volley, visor, and locked odds", () => {
    const baseContact = makeFrame().contacts[0]!;
    const ownContact = {
      ...baseContact,
      designator: "R2",
      friendly: false,
      relation: "own" as const,
      range_m: 120,
      age_s: 15,
      age_ms: 15_000,
      odds: [{ weapon: "cannon", percent: 91, p_permille: 910 }],
    };
    const foeContact = {
      ...baseContact,
      designator: "B2",
      friendly: false,
      relation: "hostile" as const,
      range_m: 300,
      odds: [{ weapon: "cannon", percent: 55, p_permille: 550 }],
    };
    const cannon = makeWeapon({
      id: "cannon",
      ready: true,
      percent: 82,
      rounds: 12,
      rounds_max: 20,
      bands_cm: [15_000, 35_000, 60_000],
    });
    const coax = makeWeapon({
      id: "coax",
      ready: true,
      percent: 60,
      rounds: 200,
      rounds_max: 500,
      bands_cm: [15_000, 35_000],
    });

    // 1. pickBestHostileContact, filterAndSortContactRows, and summarizeSensorForces all treat relation:"own" as ally
    expect(pickBestHostileContact([ownContact, foeContact])?.designator).toBe("B2");
    const rows = [{ designator: "R2" }, { designator: "B2" }];
    expect(filterAndSortContactRows(rows, [ownContact, foeContact], "friendly", "default").map((r) => r.designator)).toEqual(["R2"]);
    expect(filterAndSortContactRows(rows, [ownContact, foeContact], "hostile", "default").map((r) => r.designator)).toEqual(["B2"]);
    const tally = summarizeSensorForces([ownContact, foeContact]);
    expect(tally?.allies).toBe(1);
    expect(tally?.hostiles).toBe(1);
    expect(tally?.unknown).toBe(0);

    // 2. Locked own/friendly contact suppresses Hold Fire, Stale Lock, Volley plan, Weapon Odds, offensive dossier fields, and visor Hit%
    const lockedOwnFrame = makeFrame({
      power: "online",
      weapons_free: false,
      lock_designator: "R2",
      lock_range_m: 120,
      lock_percent: 82,
      weapons: [cannon, coax],
      contacts: [ownContact, foeContact],
    });
    const alerts = evaluateGroundCombatAlerts(lockedOwnFrame);
    expect(alerts.find((a) => a.id === "weapons_hold_lock")).toBeUndefined();
    expect(alerts.find((a) => a.id === "stale_lock")).toBeUndefined();
    expect(evaluateGroundVolleyPlan(lockedOwnFrame)).toBeNull();
    expect(summarizeLockedWeaponOdds(lockedOwnFrame)).toEqual([]);
    const dossier = evaluateLockedTargetDossier(lockedOwnFrame);
    expect(dossier?.hitPercent).toBeNull();
    expect(dossier?.bestWeaponId).toBeNull();
    expect(dossier?.rangeAdvice).toBeNull();
    const visor = evaluateGroundVisorRangefinder(lockedOwnFrame);
    expect(visor?.rangefinderLabel).toContain("Friendly · Tab Next");
    expect(visor?.rangefinderLabel).not.toContain("Hit ");

    // 3. Locked wreck also suppresses summarizeLockedWeaponOdds, and power:"offline" emits power_off alert
    const wreckFrame = makeFrame({
      power: "offline" as unknown as CockpitFrame["power"],
      lock_designator: "B2",
      weapons: [cannon],
      contacts: [{ ...foeContact, reads_dead: true }],
    });
    expect(summarizeLockedWeaponOdds(wreckFrame)).toEqual([]);
    expect(evaluateGroundCombatAlerts(wreckFrame).find((a) => a.id === "power_off")).toBeDefined();
  });

  it("Wave HZ: computeSimAiFillOptions, parseSimHistoryMatchLines, and mergeSimHistoryReplays", () => {
    expect(computeSimAiFillOptions(3)).toEqual([1, 2, 3]);
    expect(computeSimAiFillOptions(6)).toEqual([1, 2, 4, 6]);

    const parsed = parseSimHistoryMatchLines(
      "The center's last 3 matches, newest first:\n" +
        "  #42  red wins  3m12s  4 v 4\n" +
        "  #41  blue wins [hold]  5m02s  6 v 6\n" +
        "  #99999999999999999999  invalid overflow\n" +
        "  #10  not a match line\n",
    );
    expect(parsed).toEqual([
      { matchId: 42, badge: "RED" },
      { matchId: 41, badge: "HOLD" },
    ]);

    const merged = mergeSimHistoryReplays(
      parsed,
      [
        { matchId: 45, badge: "BLUE" },
        { matchId: 40, badge: "MATCH" },
        { matchId: 39, badge: "RED" },
      ],
      4,
    );
    expect(merged.map((m) => m.matchId)).toEqual([45, 42, 41, 40]);
  });

  it("Wave IA: ground advisories skip relation:'friendly' allies across threat, rear, unscanned, and crippled checks", () => {
    const friendlyRel: CockpitContact = {
      designator: "R2",
      alias: null,
      class: "line_tank",
      party: "R",
      friendly: false,
      relation: "friendly" as unknown as CockpitContact["relation"],
      range_m: 90,
      band: "short",
      bearing_deg: 0,
      relative_deg: 0,
      aspect: "rear",
      moving: false,
      reads_dead: false,
      age_ms: 0,
      age_s: 0,
      cell: [22, 22],
      condition: { table: 0, bands: "rrd", age_ms: 0 },
      fatal: [],
      odds: [{ weapon: "cannon", percent: 95, p_permille: 950 }],
    };
    const friendlyUnscanned: CockpitContact = {
      ...friendlyRel,
      designator: "R3",
      range_m: 100,
      condition: null,
    };
    const crippledHostile: CockpitContact = {
      ...friendlyRel,
      designator: "B2",
      party: "B",
      relation: "hostile",
      range_m: 260,
      aspect: "front",
      condition: { table: 0, bands: "grg", age_ms: 0 },
      odds: [{ weapon: "cannon", percent: 70, p_permille: 700 }],
    };
    const unscannedHostile: CockpitContact = {
      ...crippledHostile,
      designator: "B3",
      range_m: 310,
      condition: null,
    };

    const contacts = [friendlyRel, friendlyUnscanned, crippledHostile, unscannedHostile];
    expect(evaluateClosestThreatAdvisory(contacts)?.designator).toBe("B2");
    expect(evaluateExposedRearOpportunity(contacts)).toBeNull();
    expect(evaluateUnscannedContactAdvisory(contacts)?.designator).toBe("B3");
    expect(evaluateCrippledFinishOpportunity(contacts)?.designator).toBe("B2");
  });

  it("Wave IB: computeCompactOddsFloorPct rounds permille up and isGroundPowerNotOnline detects off/offline/starting only", () => {
    expect(computeCompactOddsFloorPct(null)).toBe(0);
    expect(computeCompactOddsFloorPct(0)).toBe(0);
    expect(computeCompactOddsFloorPct(350)).toBe(35);
    expect(computeCompactOddsFloorPct(555)).toBe(56);
    expect(computeCompactOddsFloorPct(1200)).toBe(100);

    expect(isGroundPowerNotOnline("off")).toBe(true);
    expect(isGroundPowerNotOnline("offline")).toBe(true);
    expect(isGroundPowerNotOnline("starting")).toBe(true);
    expect(isGroundPowerNotOnline("online")).toBe(false);
    expect(isGroundPowerNotOnline("?")).toBe(false);
    expect(isGroundPowerNotOnline(null)).toBe(false);
  });

  it("Wave ID: evaluateGroundCombatAlerts emits power_starting (suppressing hold-fire) and locked_friendly with 1-click Next Hostile", () => {
    const base = makeFrame();
    const baseContact = base.contacts[0]!;
    const startingAlerts = evaluateGroundCombatAlerts(
      makeFrame({
        power: "starting",
        weapons_free: false,
        lock_designator: "B1",
        weapons: [makeWeapon({ id: "cannon", ready: true, rounds: 10, rounds_max: 10 })],
        contacts: [{ ...baseContact, designator: "B1", friendly: false, relation: "hostile", reads_dead: false, range_m: 220 }],
      }),
    );
    expect(startingAlerts.find((a) => a.id === "power_starting")).toEqual({
      id: "power_starting",
      severity: "warn",
      label: "Reactor Starting",
      detail: "Warming up",
    });
    expect(startingAlerts.find((a) => a.id === "weapons_hold_lock")).toBeUndefined();

    const allyAlerts = evaluateGroundCombatAlerts(
      makeFrame({
        power: "online",
        weapons_free: true,
        lock_designator: "R2",
        contacts: [
          { ...baseContact, designator: "R2", friendly: false, relation: "own", reads_dead: false, range_m: 110 },
          { ...baseContact, designator: "B2", friendly: false, relation: "hostile", reads_dead: false, range_m: 280 },
        ],
      }),
    );
    expect(allyAlerts.find((a) => a.id === "locked_friendly")).toEqual({
      id: "locked_friendly",
      severity: "warn",
      label: "Friendly Locked",
      detail: "R2 is allied",
      actionLabel: "Next Hostile (B2)",
      actionCommands: ["LOCK B2"],
    });
  });

  it("Wave IT: neutral contacts are excluded from hostile lock cycling, best-target, threat, rear, crippled, hostile filter, and unlocked visor optics", () => {
    const base = makeFrame();
    const proto = base.contacts[0]!;
    const neutralContact: CockpitContact = {
      ...proto,
      designator: "N1",
      party: "N",
      friendly: false,
      relation: "neutral",
      reads_dead: false,
      range_m: 60,
      bearing_deg: 90,
      relative_deg: 150,
      aspect: "rear",
      condition: { table: 0, bands: "rrd", age_ms: 0 },
      odds: [{ weapon: "cannon", percent: 95, p_permille: 950 }],
    };
    const hostileContact: CockpitContact = {
      ...proto,
      designator: "B2",
      party: "B",
      friendly: false,
      relation: "hostile",
      reads_dead: false,
      range_m: 240,
      bearing_deg: 10,
      relative_deg: 10,
      aspect: "front",
      condition: { table: 0, bands: "grg", age_ms: 0 },
      odds: [{ weapon: "cannon", percent: 72, p_permille: 720 }],
    };
    const contacts = [neutralContact, hostileContact];

    expect(listLiveHostileContacts(contacts).map((c) => c.designator)).toEqual(["B2"]);
    expect(pickBestHostileContact(contacts)?.designator).toBe("B2");
    expect(evaluateClosestThreatAdvisory(contacts)?.designator).toBe("B2");
    expect(evaluateExposedRearOpportunity(contacts)).toBeNull();
    expect(evaluateCrippledFinishOpportunity(contacts)?.designator).toBe("B2");
    expect(
      filterAndSortContactRows(
        [{ designator: "N1" }, { designator: "B2" }],
        contacts,
        "hostile",
        "default",
      ).map((r) => r.designator),
    ).toEqual(["B2"]);

    const unlockedVisor = evaluateGroundVisorRangefinder(
      makeFrame({
        lock_designator: null,
        contacts,
      }),
    );
    expect(unlockedVisor?.rangefinderLabel).toContain("B2");
    expect(unlockedVisor?.rangefinderLabel).not.toContain("N1");
  });

  it("Wave IZ: neutral ground contacts suppress dossier/volley/odds/scan advisories and surface Neutral alerts & rangefinder", () => {
    const base = makeFrame();
    const proto = base.contacts[0]!;
    const neutral: CockpitContact = {
      ...proto,
      designator: "N1",
      party: "N",
      friendly: false,
      relation: "neutral",
      reads_dead: false,
      range_m: 110,
      bearing_deg: 45,
      relative_deg: 0,
      aspect: "rear",
      condition: null,
      odds: [{ weapon: "cannon", percent: 94, p_permille: 940 }],
    };
    const hostile: CockpitContact = {
      ...proto,
      designator: "B2",
      party: "B",
      friendly: false,
      relation: "hostile",
      reads_dead: false,
      range_m: 260,
      bearing_deg: 10,
      relative_deg: 10,
      aspect: "front",
      condition: null,
      odds: [{ weapon: "cannon", percent: 70, p_permille: 700 }],
    };
    const frame = makeFrame({
      lock_designator: "N1",
      lock_range_m: 110,
      lock_percent: 94,
      weapons_free: false,
      contacts: [neutral, hostile],
      weapons: [
        {
          id: "cannon",
          ready: true,
          ready_in_ms: 0,
          rounds: 8,
          rounds_max: 12,
          heat_per_shot: 12,
          percent: 94,
          p_permille: 940,
          armed: null,
          range_m: 400,
          bands: [],
        } as unknown as CockpitFrame["weapons"][number],
      ],
    });

    const dossier = evaluateLockedTargetDossier(frame);
    expect(dossier?.bestWeaponId).toBeNull();
    expect(dossier?.rangeAdvice).toBeNull();
    expect(evaluateGroundVolleyPlan(frame)).toBeNull();
    expect(summarizeLockedWeaponOdds(frame)).toEqual([]);
    expect(evaluateUnscannedContactAdvisory([neutral, hostile])?.designator).toBe("B2");

    const alerts = evaluateGroundCombatAlerts(frame);
    expect(alerts.some((a) => a.id === "weapons_hold_lock")).toBe(false);
    const neutAlert = alerts.find((a) => a.id === "locked_neutral");
    expect(neutAlert?.label).toBe("Neutral Locked");
    expect(neutAlert?.actionCommands).toEqual(["LOCK B2"]);

    const visor = evaluateGroundVisorRangefinder(frame);
    expect(visor?.rangefinderLabel).toContain("Neutral · Tab Next");
    expect(visor?.rangefinderLabel).not.toContain("Hit 94%");
  });

  it("Wave JI: evaluateGroundForceBalance excludes civilian/noncombatant/unaligned neutral contacts from hostile count", () => {
    const contacts = [
      {
        designator: "C1",
        class: "truck",
        friendly: false,
        relation: "civilian",
        reads_dead: false,
        range_m: 90,
        bearing_deg: 45,
        relative_deg: 45,
        aspect: "front",
        condition: null,
        odds: [],
      },
      {
        designator: "U1",
        class: "crawler",
        friendly: false,
        relation: "unaligned",
        reads_dead: false,
        range_m: 140,
        bearing_deg: 120,
        relative_deg: 120,
        aspect: "front",
        condition: null,
        odds: [],
      },
    ] as unknown as CockpitFrame["contacts"];
    expect(evaluateGroundForceBalance(contacts, false)).toBeNull();
  });

  it("Wave JU: ground visor helpers zero wrecked hull vitals/quads, return Optics Offline, and show Reactor Cold on cold locks", () => {
    const sections = [
      {
        id: "hull",
        condition: "scarred",
        internals: 65,
        internals_max: 100,
        facets: [
          { id: "front", armor: 20, armor_max: 100 },
          { id: "left", armor: 80, armor_max: 100 },
          { id: "right", armor: 80, armor_max: 100 },
          { id: "rear", armor: 80, armor_max: 100 },
        ],
      },
    ];
    const hostileB1: CockpitContact = {
      ...makeFrame().contacts[0]!,
      designator: "B1",
      reads_dead: false,
      friendly: false,
      relation: "hostile",
      odds: [{ weapon: "cannon", p_permille: 820, percent: 82 }],
    };
    const wreckedFrame = makeFrame({
      wreck: true,
      power: "online",
      ecm: "on",
      weapons_free: false,
      speed_kph: 30,
      posture: "guard",
      motor: { goal: "B", outcome: null },
      rules: [{ slot: 1, action: "fire" }],
      lock_designator: "B1",
      lock_range_m: 160,
      sections,
      weapons: [makeWeapon({ id: "cannon", ready: true, percent: 82 })],
      contacts: [hostileB1],
    });

    expect(evaluateGroundVisorRangefinder(wreckedFrame)).toEqual({
      tone: "danger",
      weaponLabel: "Hull Wrecked",
      rangefinderLabel: "Hull Wrecked · Optics Offline",
    });

    const wreckedVitals = evaluateGroundVisorOwnVitals(wreckedFrame);
    expect(wreckedVitals?.hullPct).toBe(0);
    expect(wreckedVitals?.hullTone).toBe("danger");
    expect(wreckedVitals?.weakFacetLabel).toBeNull();
    expect(wreckedVitals?.ewLabel).toBeNull();
    expect(wreckedVitals?.holdFire).toBe(false);
    expect(wreckedVitals?.rulesLabel).toBeNull();
    expect(wreckedVitals?.motorLabel).toBeUndefined();
    expect(wreckedVitals?.postureLabel).toBeUndefined();
    expect(wreckedVitals?.throttleLabel).toBe("Wrecked");

    const wreckedQuads = evaluateGroundVisorArmorQuads(sections, true);
    expect(wreckedQuads.map((q) => `${q.code}:${q.pct}:${q.tone}`)).toEqual([
      "F:0:danger",
      "L:0:danger",
      "R:0:danger",
      "A:0:danger",
    ]);

    const destroyedSecQuads = evaluateGroundVisorArmorQuads(
      [{ ...sections[0]!, condition: "destroyed" }],
      false,
    );
    expect(destroyedSecQuads.every((q) => q.pct === 0 && q.tone === "danger")).toBe(true);

    const coldLockFrame = makeFrame({
      wreck: false,
      power: "off",
      lock_designator: "B1",
      lock_range_m: 160,
      weapons: [makeWeapon({ id: "cannon", ready: true, percent: 82 })],
      contacts: [hostileB1],
    });
    const coldVisor = evaluateGroundVisorRangefinder(coldLockFrame);
    expect(coldVisor?.weaponLabel).toBe("Reactor Cold");
    expect(coldVisor?.rangefinderLabel).toContain("Reactor Cold");
    expect(coldVisor?.rangefinderLabel).not.toContain("Hit 82%");
  });

  it("Wave LH: unarmed & all-dry hulls suppress Hold Fire alert, Vital! visor tag, and show Unarmed Hull / Empty on Gunner Visor", () => {
    const critHostile: CockpitContact = {
      ...makeFrame().contacts[0]!,
      designator: "B1",
      class: "Line Tank",
      friendly: false,
      relation: "hostile",
      reads_dead: false,
      range_m: 180,
      bearing_deg: 0,
      aspect: "rear",
      moving: false,
      age_ms: 500,
      age_s: 0.5,
      fatal: ["turret"],
      condition: { table: 0, bands: "gr", age_ms: 1000 },
      odds: [{ weapon: "cannon", p_permille: 840, percent: 84 }],
    };

    // 1. Explicitly unarmed hull with Hold Fire + standing lock rule: no weapons_hold_lock alert, Gunner Visor shows Unarmed Hull & Unarmed without Hit % or Vital!
    const unarmedFrame = makeFrame({
      wreck: false,
      power: "online",
      armed: false,
      weapons_free: false,
      lock_designator: "B1",
      lock_range_m: 180,
      rules: [{ slot: 1, action: "lock" }],
      weapons: [],
      scan_tables: [["hull", "turret"]],
      contacts: [critHostile],
    });
    expect(evaluateGroundCombatAlerts(unarmedFrame).find((a) => a.id === "weapons_hold_lock")).toBeUndefined();
    const unarmedVisor = evaluateGroundVisorRangefinder(unarmedFrame);
    expect(unarmedVisor?.weaponLabel).toBe("Unarmed Hull");
    expect(unarmedVisor?.tone).toBe("standby");
    expect(unarmedVisor?.rangefinderLabel).toContain("Unarmed");
    expect(unarmedVisor?.rangefinderLabel).not.toContain("Hit 84%");
    expect(unarmedVisor?.rangefinderLabel).not.toContain("Vital!");
    expect(unarmedVisor?.rangefinderLabel).toContain("Crippled");

    // 2. All-dry armed hull with Hold Fire shows Empty (not Hold Fire) and omits Vital!
    const dryHoldFrame = makeFrame({
      wreck: false,
      power: "online",
      armed: true,
      weapons_free: false,
      lock_designator: "B1",
      lock_range_m: 180,
      weapons: [makeWeapon({ id: "cannon", ready: false, rounds: 0, rounds_max: 12, percent: 84 })],
      scan_tables: [["hull", "turret"]],
      contacts: [critHostile],
    });
    const dryVisor = evaluateGroundVisorRangefinder(dryHoldFrame);
    expect(dryVisor?.weaponLabel).toContain("Empty · cannon");
    expect(dryVisor?.tone).toBe("danger");
    expect(dryVisor?.rangefinderLabel).toContain("No Ammo");
    expect(dryVisor?.rangefinderLabel).not.toContain("Vital!");
  });

  it("Wave LI: explicitly unarmed hulls return null ground volley plan and empty locked weapon odds", () => {
    const unarmedFrame = makeFrame({
      wreck: false,
      power: "online",
      armed: false,
      lock_designator: "BA",
      lock_range_m: 200,
      weapons: [
        makeWeapon({ id: "cannon", ready: true, rounds: 10, rounds_max: 12, percent: 80 }),
        makeWeapon({ id: "laser", ready: true, rounds: 0, rounds_max: 0, percent: 75 }),
      ],
    });
    expect(evaluateGroundVolleyPlan(unarmedFrame)).toBeNull();
    expect(summarizeLockedWeaponOdds(unarmedFrame)).toEqual([]);
  });

  it("Wave LK: throttle gauge and scope ECM status guard wreck, cold, and starting reactor states", () => {
    expect(evaluateGroundThrottleGauge(40, 54, 20, false, true, "online")).toEqual({
      pct: 0,
      gear: "immobile",
      label: "Wrecked",
    });
    expect(evaluateGroundThrottleGauge(40, 54, 20, false, false, "off")).toEqual({
      pct: 0,
      gear: "immobile",
      label: "Reactor Offline",
    });
    expect(evaluateGroundThrottleGauge(40, 54, 20, false, false, "starting")).toEqual({
      pct: 0,
      gear: "immobile",
      label: "Reactor Starting",
    });

    expect(evaluateGroundScopeStatus("hostile", "on", false, "online")).toMatchObject({
      ecmActive: true,
      label: "Scope: Hostile · ECM Jamming",
    });
    expect(evaluateGroundScopeStatus("hostile", "on", false, "off")).toMatchObject({
      ecmActive: false,
      label: "Scope: Hostile",
    });
    expect(evaluateGroundScopeStatus("hostile", "on", false, "starting")).toMatchObject({
      ecmActive: false,
      label: "Scope: Hostile",
    });
    expect(evaluateGroundScopeStatus("hostile", "on", true, "online")).toMatchObject({
      ecmActive: false,
      label: "Scope: Hostile",
    });
  });

  it("Wave LL: Gunner Visor own vitals guards ECM, Hold Fire, throttle, and active Auto-Drive on cold/starting/immobile/unarmed/all-dry rigs", () => {
    const coldVitals = evaluateGroundVisorOwnVitals(
      makeFrame({
        wreck: false,
        power: "off",
        immobile: false,
        speed_kph: 30,
        ecm: "on",
        weapons_free: false,
        motor: { goal: "B", outcome: null, goalCell: [12, 12] },
        weapons: [makeWeapon({ id: "cannon", ready: true, rounds: 10, rounds_max: 12 })],
      }),
    );
    expect(coldVitals?.ewLabel).toBeNull();
    expect(coldVitals?.holdFire).toBe(false);
    expect(coldVitals?.throttleLabel).toBe("Reactor Offline");
    expect(coldVitals?.motorLabel).toBeUndefined();

    const startingNoRoute = evaluateGroundVisorOwnVitals(
      makeFrame({
        wreck: false,
        power: "starting",
        ecm: "off",
        weapons_free: false,
        motor: { goal: "C", outcome: "no_route", goalCell: null },
        weapons: [makeWeapon({ id: "cannon", ready: true, rounds: 10, rounds_max: 12 })],
      }),
    );
    expect(startingNoRoute?.ewLabel).toBeNull();
    expect(startingNoRoute?.holdFire).toBe(false);
    expect(startingNoRoute?.throttleLabel).toBe("Reactor Starting");
    expect(startingNoRoute?.motorLabel).toBe("No Route: C");

    const immActive = evaluateGroundVisorOwnVitals(
      makeFrame({
        wreck: false,
        power: "online",
        immobile: true,
        motor: { goal: "B", outcome: null, goalCell: [12, 12] },
      }),
    );
    expect(immActive?.motorLabel).toBeUndefined();

    const unarmedHold = evaluateGroundVisorOwnVitals(
      makeFrame({
        wreck: false,
        power: "online",
        armed: false,
        weapons_free: false,
        weapons: [],
      }),
    );
    expect(unarmedHold?.holdFire).toBe(false);

    const dryHold = evaluateGroundVisorOwnVitals(
      makeFrame({
        wreck: false,
        power: "online",
        armed: true,
        weapons_free: false,
        weapons: [makeWeapon({ id: "cannon", ready: false, rounds: 0, rounds_max: 12 })],
      }),
    );
    expect(dryHold?.holdFire).toBe(false);
  });

  it("Wave LQ: evaluateGroundCombatAlerts suppresses Path Blocked when cold and omits FIRE HOLD from Vent on unarmed hulls", () => {
    const coldBlocked = evaluateGroundCombatAlerts(
      makeFrame({
        power: "off",
        blocked: true,
        immobile: false,
        armed: false,
        weapons: [],
        heat: { heat: 95, max: 100, overheated: true },
      }),
    );
    expect(coldBlocked.find((a) => a.id === "movement_blocked")).toBeUndefined();
    const coldUnarmedOverheat = coldBlocked.find((a) => a.id === "overheat");
    expect(coldUnarmedOverheat).toBeDefined();
    expect(coldUnarmedOverheat?.actionCommands).toBeUndefined();

    const mobileUnarmedHot = evaluateGroundCombatAlerts(
      makeFrame({
        power: "online",
        blocked: false,
        immobile: false,
        armed: false,
        weapons: [],
        heat: { heat: 95, max: 100, overheated: true },
      }),
    );
    const unarmedOverheat = mobileUnarmedHot.find((a) => a.id === "overheat");
    expect(unarmedOverheat?.actionLabel).toBe("Vent (Stop)");
    expect(unarmedOverheat?.actionCommands).toEqual(["SPEED 0 QUIET"]);

    const onlineBlocked = evaluateGroundCombatAlerts(
      makeFrame({
        power: "online",
        blocked: true,
        immobile: false,
      }),
    );
    expect(onlineBlocked.find((a) => a.id === "movement_blocked")).toBeDefined();
  });

  it("Review B-40: heat guards refuse strictly above ceiling (> max) and allow shots that land exactly on max", () => {
    const laser = makeWeapon({ id: "laser", ready: true, rounds: 10, rounds_max: 10, heat_per_shot: 20, percent: 80 });
    const atCeiling = { heat: 80, max: 100, overheated: false };
    const pastCeiling = { heat: 81, max: 100, overheated: false };

    expect(evaluateWeaponFit(laser, 200, atCeiling).wouldOverheat).toBe(false);
    expect(evaluateWeaponFit(laser, 200, pastCeiling).wouldOverheat).toBe(true);

    expect(evaluateThermalTelemetry(atCeiling, [laser])?.volleyWouldOverheat).toBe(false);
    expect(evaluateThermalTelemetry(pastCeiling, [laser])?.volleyWouldOverheat).toBe(true);

    const safeAtCeiling = evaluateGroundVolleyPlan(
      makeFrame({
        lock_designator: "B1",
        lock_range_m: 200,
        heat: atCeiling,
        weapons: [laser],
      }),
    );
    expect(safeAtCeiling?.safeCommands).toEqual(["FIRE laser"]);
    expect(safeAtCeiling?.wouldOverheat).toBe(false);
  });
});
