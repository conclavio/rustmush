import { readdirSync, readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";

import {
  analyzeRefiningMargins,
  bayPartsNeeded,
  buildBayBulkOrder,
  buildBayRefitPartsPlan,
  buildBayStripVsRepairPlan,
  buildBayTriagePlan,
  buildCargoDensityCubeOutOptimizer,
  buildCargoLiquidationPlan,
  buildDrayPBayPairingPlanner,
  buildFacilityWorkOrderRouter,
  buildFleetBayReadinessAdvisor,
  buildGroundMunitionsRefitAdvisor,
  buildGroundWeaponMountCraftAdvisor,
  buildHeavyRecoveryFleetAdvisor,
  buildHullSelfSmeltAdvisor,
  buildMiningYieldAdvisor,
  buildModuleCraftVsBuyAdvisor,
  buildMunitionsRestockPlan,
  buildOrbitalClusterMiningPlanner,
  buildOreHaulPipelinePlan,
  buildOuterSystemBodiesAtlas,
  buildPowerPlantWorksAdvisor,
  buildQuotedBayOrder,
  buildRecipeProcurementPlan,
  buildRefitPlantAndCoreBudgetAdvisor,
  buildRelayManufacturingAdvisor,
  buildRelayServiceTariffAdvisor,
  buildRigLeaseVsBuildAdvisor,
  buildSalvagePortfolioAdvisor,
  buildSensorEwRefitAdvisor,
  buildShipInteriorAndStowageAtlas,
  buildShipyardHullCommissionScheduler,
  buildSpacecraftHullComparisonMatrix,
  buildSpaceCombatMountAndScreenPlanner,
  buildSpaceOrdnanceReadinessAdvisor,
  buildSpaceOrdnanceWorksEstimator,
  buildSpaceRcsAndMagazineAtlas,
  buildTwoStageRelayChainPlanner,
  buildVendorOreIntakeSaturationAdvisor,
  buildVoyagePreflightChecklist,
  buildWorkshopThroughputOptimizer,
  buildWorksRefiningAndAmmoMatrix,
  foldBayLines,
  foldRecoveryAndContactsLines,
  parseBayLines,
  parseFacilityWorkOrderLines,
  parseRecoveryAndContactsLines,
  parseSalvageDeskLines,
  shipUnitKey,
  SHIPPED_REFIT_PARTS,
  YARD_RECIPES,
} from "./economy";
import { RULES_CARDS } from "./rulesCards";
import { BEFORE_WORKS_FEE, BULK_MATERIALS_ONLY } from "./trade";

/** The server's own source, so a sentence that changes there fails here. */
const rust = (path: string) => readFileSync(resolve(process.cwd(), "../crates", path), "utf8");
const one = (source: string, pattern: RegExp): string => {
  const found = pattern.exec(source)?.[1];
  if (!found) throw new Error(`the server no longer says ${pattern}`);
  return found;
};

const COMMAND = rust("tacsim/src/port/bay_work/command.rs");
const JOBS = rust("tacsim/src/port/bay_work/jobs.rs");
const MOD = rust("tacsim/src/port/bay_work/mod.rs");

/** `show`'s heading for a hull in a facility, and for one that no facility works on. */
const STANDS = one(COMMAND, /"(\{name\} \(#\{\}\) stands in a \{\}\{factor\}\.)"/);
const REASON = one(COMMAND, /format!\("(\{name\} \(#\{\}\): \{why\})", hull\.0\)/);
const WORKSHOP = one(JOBS, /Self::Workshop => "([^"]+)"/);
const CARRIER_BAY = one(JOBS, /Self::CarrierBay => "([^"]+)"/);
const FACTOR = one(COMMAND, /format!\("( \(at \{\}x the workshop's time\))"/).replace("{}", "2");
const AWAY = one(COMMAND, /"( away from port \(at \{\}x the workshop's time, from her hold; no fee\))"/).replace("{}", "2");
/** What the workshop says of a slot whose part its stores lack. */
const noPart = (label: string) => one(MOD, /NO_PART: &str =\s*"([^"]+)"/).replace("{part}", label.toLowerCase());

const stands = (name: string, id: number, word: string, factor = "") =>
  STANDS.replace("{name}", name).replace("{}", String(id)).replace("{}", word).replace("{factor}", factor);
const reason = (name: string, id: number, why: string) =>
  REASON.replace("{name}", name).replace("{}", String(id)).replace("{why}", why);

describe("the bay report", () => {
  it("starts again at a hull that no bay and no workshop works on (B-058)", () => {
    // Every sentence that `facility_of` gives, and what a hull off the bay's books says.
    const body = MOD.slice(MOD.indexOf("pub fn facility_of("), MOD.indexOf("fn field_over("));
    const reasons = [...body.matchAll(/ok_or\(\s*"([^"]+)"/g)].map((m) => m[1]!);
    expect(reasons).toContain("That hull is in no bay and no workshop.");
    expect(reasons.length).toBeGreaterThanOrEqual(3);
    const old = [`${stands("Phoenix", 88, WORKSHOP)}\n  Condition: damaged.\n    hull                         damaged       40/100`];
    for (const why of reasons) {
      const report = `${reason("Salt Moth", 99, why)}\n  Condition: operational.\n    hull                         intact       100/100\n  Your right: title (everything).`;
      const lines = foldBayLines(old, report);
      expect(lines, why).toEqual([report]);
      const bay = parseBayLines(lines!);
      expect(bay).toMatchObject({ hullName: "Salt Moth", hullRef: "#99", facilitySummary: why, inWorkshop: false });
      expect(bay.sections).toHaveLength(1);
    }
    // A crew list names people the same way, and is no report.
    expect(foldBayLines(old, "Mitya (#801): gunner, in the turret\n  Anya (#802): driver")).toBeNull();
  });

  it("offers a workshop's work only in a workshop, not where a carrier's bay is compared with one (B-059)", () => {
    const at = (word: string, factor = "") =>
      parseBayLines([
        `${stands("Phoenix", 88, word, factor)}\n  Condition: operational.\n    hull                         intact       100/100\n      cannon                     intact`,
      ]);
    expect(at(WORKSHOP)).toMatchObject({ inWorkshop: true, inCarrierBay: false, awayFromPort: false });
    expect(at(CARRIER_BAY, FACTOR)).toMatchObject({ inWorkshop: false, inCarrierBay: true, awayFromPort: false });
    expect(at(CARRIER_BAY, AWAY)).toMatchObject({ inWorkshop: false, inCarrierBay: true, awayFromPort: true });
    const strips = (bay: ReturnType<typeof parseBayLines>) => buildBayStripVsRepairPlan(bay, null).parts.map((p) => p.stripCommand);
    expect(strips(at(WORKSHOP))).toEqual(["+bay/strip #88=cannon"]);
    expect(strips(at(CARRIER_BAY, FACTOR))).toEqual([null]);
    expect(strips(at(CARRIER_BAY, AWAY))).toEqual([null]);
  });

  it("orders one recharge by its part, and only the kinds of work that the quote has (B-090, B-071)", () => {
    expect(one(JOBS, /format!\("(recharge) \{\} \(\{rounds\} rounds\)"/)).toBe("recharge");
    expect(one(JOBS, /Self::Rearm \{ \.\. \} \| Self::Magazine \{ \.\. \} => "([^"]+)"/)).toBe("rearm");
    const bay = parseBayLines([
      `${stands("Phoenix", 88, WORKSHOP)}\n  Condition: operational.\n` +
        "  unjam machine_gun                       15.00cr  0h30\n" +
        "  recharge laser (4 rounds)               20.00cr  0h30\n" +
        "  rearm cannon (10 rounds, 10 ammo_he_105)   30.00cr  0h30",
    ]);
    expect(bay.quotedJobs.map((job) => job.orderToken)).toEqual(["machine_gun", "laser", "cannon"]);
    const plan = buildBayTriagePlan(bay, 1_000_000, ["laser"]);
    expect(plan.selected).toMatchObject({ jobCount: 1, estimatedCostMinor: 2_000, orderCommand: "+bay/order #88=laser" });
    expect(plan.fullOverhaul.orderCommand).toBe("+bay/order #88=machine_gun,laser,cannon");

    const bulk = (...kinds: string[]) => buildBayBulkOrder(bay, "#88", kinds).command;
    expect(bulk("mend", "unjam")).toBe("+bay/order #88=unjam");
    expect(bulk("armor")).toBeNull();
    expect(bulk("rearm")).toBe("+bay/order #88=rearm");
    const charged = { ...bay, quotedJobs: bay.quotedJobs.filter((job) => job.kind === "recharge") };
    expect(buildBayBulkOrder(charged, "#88", ["rearm"]).command).toBe("+bay/order #88=rearm");
    // A report with no work in it has nothing to order.
    expect(buildBayBulkOrder({ ...bay, quotedJobs: [] }, "#88").command).toBeNull();
  });

  it("orders a reload on every card only from the report's own quote (B-071)", () => {
    // A mount that is short by less than one unit of its good gets no job, so the quote can be empty.
    expect(JOBS).toMatch(/if units == 0 \{\s*continue;/);
    const nothing = one(COMMAND, /"(  Nothing needs doing\.)"/);
    const orders = (...lines: string[]) => {
      const bay = parseBayLines([lines.join("\n")]);
      expect(bay.hasReport, lines[0]).toBe(true);
      return [
        buildQuotedBayOrder(bay, ["rearm"]),
        buildMunitionsRestockPlan(null, bay, "#7").bayRearmCommand,
        buildVoyagePreflightChecklist(null, "stickney", bay, "#7").rearmBayCommand,
        buildFleetBayReadinessAdvisor(null, bay, null, null, "#7").rearmBayCommand,
      ];
    };
    const doll = [stands("Phoenix", 90, WORKSHOP), "  Condition: operational.", "    hull                         intact       100/100"];
    expect(orders(...doll, "      machine_gun                intact 460/500 rounds", nothing)).toEqual([null, null, null, null]);
    const reload = "  rearm machine_gun (400 rounds, 4 ammo_ball_762)   100.00cr  0h30";
    expect(new Set(orders(...doll, "      machine_gun                intact 60/500 rounds", reload))).toEqual(new Set(["+bay/order #90=rearm"]));

    // The reply to a berth or to an order names no hull that a card could order for.
    const berthed = one(COMMAND, /"(\{name\} is towed out of [^"]+)"/).replace("{name}", "Phoenix");
    expect(orders(berthed)).toEqual([null, null, null, null]);
    for (const kinds of [["rearm"], ["armor"], ["mend", "unjam"]]) expect(buildQuotedBayOrder(parseBayLines([berthed]), kinds)).toBeNull();
  });
});

describe("the strip or repair card (B-059, B-067)", () => {
  const guns = ["cannon", "machine_gun", "visual_sensor"];
  const appraise = (head: string, slots: string[], ...quote: string[]) =>
    buildBayStripVsRepairPlan(
      parseBayLines([[head, "  Condition: operational.", "    hull                         damaged       40/100", ...slots.map((s) => `      ${s}  intact`), ...quote].join("\n")]),
      null,
    );
  const all = (cost: string) => `  all                                    ${cost}  9h00`;
  const armor = (cost: string) => `  armor hull                             ${cost}  9h00\n${all(cost)}`;
  const facilities = [stands("Phoenix", 88, WORKSHOP), stands("Phoenix", 88, CARRIER_BAY, FACTOR)];

  it("counts the parts of a hull in any facility, and strips them only in a workshop", () => {
    for (const head of facilities) {
      const workshop = head === facilities[0];
      const dear = appraise(head, guns, armor("35,000.00cr"));
      expect(dear, head).toMatchObject({ totalIntactPartsValueMinor: 3_950_000, verdict: "strip_first", strippableCount: workshop ? 3 : 0 });
      expect(dear.verdictNote.includes("Parts come off only in a workshop."), head).toBe(!workshop);
      expect(dear.parts.map((part) => part.stripCommand !== null), head).toEqual([workshop, workshop, workshop]);
      expect(appraise(head, guns, armor("10,000.00cr")).verdict, head).toBe("repair");
    }
  });

  it("names the slots whose part it does not know, and gives no verdict that they could turn", () => {
    for (const head of facilities) {
      const dear = appraise(head, [...guns, "power", "core"], armor("35,000.00cr"));
      expect(dear, head).toMatchObject({ totalIntactPartsValueMinor: 3_950_000, verdict: "unknown", verdictLabel: "No Verdict" });
      // More hardware makes this repair no worse, so the verdict stands.
      const cheap = appraise(head, [...guns, "power", "core"], armor("10,000.00cr"));
      expect(cheap.verdict, head).toBe("repair");
      for (const plan of [dear, cheap]) expect(plan.verdictNote, head).toContain("leaves out power, core");
    }
    // The player's own ship is known, so her plant counts.
    const own = parseBayLines([[facilities[0], "  Condition: operational.", "      power  intact", armor("29,000.00cr")].join("\n")]);
    expect(buildBayStripVsRepairPlan(own, { hullId: "#88", hullUnit: "tacsim.unit.dray" })).toMatchObject({ totalIntactPartsValueMinor: 3_000_000, verdict: "strip_first" });
  });

  it("weighs the report's own total, and gives no verdict that work with no price could turn", () => {
    // The total counts each part at its list price, in the stores or not.
    expect(MOD).toMatch(/for job in quote\.jobs\.iter_mut\(\)[^{]*\{\s*if let BayJob::Replace [^=]*= &job\.job \{\s*job\.part_minor = part_price\(/);
    expect(COMMAND).toMatch(/"all",\s*price\(ctx, BayQuote::fee_minor\(&priced\)\)/);
    const replace = (slot: string, part: string) => `  replace ${slot.padEnd(26)}         400.00cr  4h00\n    ${noPart(part)}`;
    const [workshop, bay] = [facilities[0]!, facilities[1]!];
    const wreck = appraise(workshop, ["machine_gun", "visual_sensor"], replace("cannon", "105 mm cannon mount"), replace("laser", "Laser mount, mark 1"), all("66,930.00cr"));
    expect(wreck).toMatchObject({ totalRepairCostMinor: 6_693_000, totalIntactPartsValueMinor: 1_150_000, verdict: "strip_first" });
    expect(appraise(workshop, guns, replace("laser", "Laser mount, mark 1"), all("30,400.00cr")).verdict).toBe("repair");

    // A part with no list price: the server names the slot. The plant of a corvette is one.
    expect(MOD).toMatch(/part_price\(ctx\.w, hull, component\)\s*\.ok_or_else\(\|\| NO_PART\.replace\("\{part\}", component\.as_str\(\)\)\)/);
    // Rounds that neither the hold nor the stores have, and work that a carrier's bay can not do.
    const short = one(rust("tacsim/src/port/bay_work/magazines.rs"), /SHORT_OF_ROUNDS: &str =\s*"([^"]+)"/)
      .replace("{need}", "3").replace("{good}", "pd_box").replace("{hold}", "1").replace("{store}", "0");
    const elsewhere = one(COMMAND, /"(  \{:<34\} needs a \{\})"/);
    const away = (job: string) => elsewhere.replace("{:<34}", job.padEnd(34)).replace("{}", WORKSHOP);
    for (const [head, unpriced, words] of [
      [workshop, [replace("power", "power")], "the part for power"],
      [workshop, [`  ${short}`], "the rounds that are short"],
      [bay, ["rebuild turret", "replace cannon", "replace laser"].map(away), "rebuild turret, replace cannon, replace laser"],
    ] as const) {
      const cheap = appraise(head, ["machine_gun", "visual_sensor"], armor("250.00cr"), ...unpriced);
      expect(cheap, words).toMatchObject({ totalRepairCostMinor: 25_000, verdict: "unknown", verdictLabel: "No Verdict" });
      expect(cheap.verdictNote).toContain(`leaves out ${words}: the report has no price for that`);
      // More work makes this repair no better, so the verdict stands.
      const dear = appraise(head, ["machine_gun", "visual_sensor"], armor("35,000.00cr"), ...unpriced);
      expect(dear.verdict, words).toBe("strip_first");
      expect(dear.verdictNote).toContain(`leaves out ${words}`);
    }
  });

  it("calls no hull sound or worth a repair when the report has no price or no part to weigh", () => {
    const away = appraise(stands("Phoenix", 88, CARRIER_BAY, AWAY), guns, "  armor hull                                   no fee  9h00");
    const nowhere = appraise(reason("Phoenix", 88, "That hull is in no bay and no workshop."), guns);
    for (const plan of [away, nowhere]) expect(plan).toMatchObject({ verdict: "unknown", verdictNote: "The report has no price for the damage." });
    expect(appraise(facilities[0]!, [], armor("500.00cr")).verdict).toBe("unknown");
    // The figures decide for a wreck too: she is no reason to call a cheap repair dear.
    const cheap = parseBayLines([[facilities[0], "  Condition: wreck.", ...guns.map((s) => `      ${s}  intact`), armor("2,400.00cr")].join("\n")]);
    expect(buildBayStripVsRepairPlan(cheap, null).verdict).toBe("repair");
  });
});

describe("the work-order desk (B-078)", () => {
  const WORKORDER = rust("mush-industry/src/workorder.rs");
  const PROVIDER = rust("mush-industry/src/provider.rs");
  const states = [...one(WORKORDER, /pub enum WorkOrderState \{([\s\S]*?)\n\}/).matchAll(/^ {4}([A-Z][A-Za-z]+)( \{)?/gm)].map((m) =>
    // `@wo/list` prints the state as Rust writes it, with the fields that some carry.
    m[2] ? `${m[1]} { cause: TimelineChanged }` : m[1]!,
  );
  const names = (source: string) => [...source.matchAll(/WorkOrderState::([A-Za-z]+)/g)].map((m) => m[1]!).sort();
  const desk = (state: string) => parseFacilityWorkOrderLines([`wo#1111222233334444: ${state} at facility #43, quantity 2.`]);
  const where = (rule: (row: ReturnType<typeof desk>["workOrders"][number]) => boolean) =>
    states.filter((state) => rule(desk(state).workOrders[0]!)).map((state) => state.split(" ")[0]!).sort();

  it("delivers, cancels and closes an order as the server does", () => {
    expect(states.length).toBe(9);
    const deliver = PROVIDER.slice(PROVIDER.indexOf("fn wo_deliver("));
    expect(where((row) => row.isDeliverable)).toEqual(names(one(deliver, /match order\.state\(\) \{\s*([^=]+)=> \{\}/)));
    const terminal = names(one(WORKORDER, /fn is_terminal[\s\S]*?matches!\(([\s\S]*?)\)\s*\}/));
    expect(where((row) => row.isTerminal)).toEqual(terminal);
    const done = names(one(PROVIDER, /fn cancel_cutoff\([^{]*\{\s*if \*order\.state\(\) == ([^{]+)\{/));
    expect(where((row) => !row.isCancelable)).toEqual([...terminal, ...done].sort());
    expect(where((row) => row.isDraft)).toEqual(["Draft"]);
    expect(where((row) => row.isInterrupted)).toEqual(["Interrupted"]);
  });

  it("puts a finished order's delivery first, and not one that still runs", () => {
    expect(buildFacilityWorkOrderRouter(desk("AwaitingDelivery")).priorityActionCommand).toBe("@wo/deliver wo#1111222233334444");
    for (const state of ["Running", "Ready", "Completed { commit: 1 }"])
      expect(buildFacilityWorkOrderRouter(desk(state)).priorityActionCommand, state).toBeNull();
  });
});

describe("the recovery desk (B-066)", () => {
  it("reads each refusal as the server words it, and starts again at each status", () => {
    const body = one(rust("mush-campaign/src/recovery.rs"), /pub const fn public\(self\)[^{]*\{([\s\S]*?)\n {4}\}/);
    const refusals = [...body.matchAll(/"([^"]+)"/g)].map((m) => m[1]!).filter((line) => !line.startsWith("Recovery is not enabled"));
    expect(refusals).toHaveLength(3);
    const status = "Recovery: 0 waiting, 1 loaners out, tiers [scout].";
    const eligible = "You are eligible (0 accessible operational assets).";
    for (const refusal of refusals) {
      let lines: string[] = [];
      for (const line of [status, eligible, status, refusal]) {
        const next = foldRecoveryAndContactsLines(lines, line);
        expect(next, line).not.toBeNull();
        lines = next!;
      }
      expect(parseRecoveryAndContactsLines(lines)).toMatchObject({ eligible: false, eligibilityText: refusal, accessibleAssets: null });
    }
    expect(parseRecoveryAndContactsLines([status, eligible, status])).toMatchObject({ eligible: null, eligibilityText: null });
    expect(parseRecoveryAndContactsLines([status, refusals[0]!, status, eligible])).toMatchObject({ eligible: true, eligibilityText: eligible });
  });
});

/** The shipped packs' entries of one kind, by id. */
const entries = (path: string) => (JSON.parse(rust(path)) as { entries: Record<string, { kind: string; def: any }> }).entries;

describe("the player's ship on the cards (B-062)", () => {
  // The class words that `class_word` in `port/ship.rs` sends beside the unit id.
  const ship = rust("tacsim/src/port/ship.rs");
  const word = (name: string) => one(ship, new RegExp(`const ${name}: &str = "([^"]+)"`));
  const drayP = { hullClass: word("HULL_CLASS_PROSPECTOR"), hullUnit: "tacsim.unit.dray_p" };

  it("knows a Dray-P by her unit id on every card", () => {
    expect(drayP.hullClass).toBe("Dray-P");
    expect(shipUnitKey(drayP)).toBe("dray_p");
    expect(shipUnitKey({ hullClass: drayP.hullClass })).toBe("dray_p");
    expect(shipUnitKey({ hullClass: word("HULL_CLASS"), hullUnit: "tacsim.unit.dray" })).toBe("dray");
    expect(shipUnitKey(null)).toBe("");
    expect(buildDrayPBayPairingPlanner(drayP)).toMatchObject({ isDrayP: true, status: "bay_equipped" });
    expect(buildShipInteriorAndStowageAtlas(drayP).activeEntry).toMatchObject({ hullId: "dray_p", cargoMassT: 86 });
    expect(buildSpaceRcsAndMagazineAtlas(drayP).activeEntry).toMatchObject({ fitId: "dray_p", transMmpsPerFrame: 32 });
    expect(buildSpaceOrdnanceReadinessAdvisor(drayP).fitId).toBe("dray_p");
    expect(buildOrbitalClusterMiningPlanner(drayP).isProspectorHull).toBe(true);
    expect(buildCargoDensityCubeOutOptimizer(drayP).holdCapTonnes).toBe(86);
    for (const card of [buildSpacecraftHullComparisonMatrix(drayP), buildSpaceCombatMountAndScreenPlanner(drayP)])
      expect(card.activeHullClass).toBe("dray_p");
    expect(buildOuterSystemBodiesAtlas(drayP).hullClass).toBe("dray_p");
  });
});

describe("the refit planner (B-067)", () => {
  const units = readdirSync(resolve(process.cwd(), "../crates/tacsim/content/units"))
    .flatMap((file) => Object.entries(entries(`tacsim/content/units/${file}`)))
    .filter(([, entry]) => entry.kind === "unit");
  const report = (parts: string[], quote: string[] = [], id = 88) =>
    parseBayLines([[stands("Scout", id, WORKSHOP), "  Condition: operational.", ...parts.map((p) => `      ${p}`), ...quote].join("\n")]);

  it("maps every slot of the shipped hulls to its own part, or says that it can not", () => {
    const labels = JSON.parse(rust("tacsim/content/market/goods.json"));
    const text = JSON.stringify(labels);
    for (const part of SHIPPED_REFIT_PARTS) expect(text, part.partId).toContain(`"${part.label.toLowerCase()}"`);
    let slots = 0;
    for (const [id, unit] of units)
      for (const { id: slot, role } of unit.def.components ?? []) {
        const definition: string | undefined = role.weapon ?? role.sensor ?? role.plant ?? role.core;
        if (!definition || /capital|station/.test(definition)) continue; // No yard builds these plants.
        slots += 1;
        const needed = bayPartsNeeded(report([`${slot}  destroyed`]), { hullId: "#1", hullUnit: "tacsim.unit.dray" });
        const part = definition.replace("tacsim.", "tacsim.part.");
        if (slot === "power" || slot === "core") expect(needed, `${id} ${slot}`).toEqual({ slots: new Map(), unnamed: [slot] });
        else expect(needed, `${id} ${slot}`).toEqual({ slots: new Map([[part, slot]]), unnamed: [] });
      }
    expect(slots).toBeGreaterThan(50);
  });

  it("asks for a scout car's autocannon, and reads a power plant from the workshop's words or the own ship", () => {
    const hold = { stowage: { cargoLines: [{ good: "tacsim.part.weapon.autocannon_30", qty: 1 }, { good: "tacsim.part.weapon.cannon_105", qty: 1 }] } };
    const plan = buildBayRefitPartsPlan(hold, report(["autocannon  destroyed", "machine_gun  damaged"]));
    expect(plan.filter((row) => row.neededByCurrentBay).map((row) => row.partId)).toEqual(["tacsim.part.weapon.autocannon_30"]);
    expect(plan.map((row) => row.fitCommand).filter(Boolean)).toEqual(["+bay/fit #88=autocannon tacsim.part.weapon.autocannon_30"]);

    // One label can hold another: the counter-jamming pod's has the jamming pod's in it.
    for (const part of SHIPPED_REFIT_PARTS) {
      const quoted = report([`${part.slot}  destroyed`], [`  replace ${part.slot}                          400.00cr  4h00`, `    ${noPart(part.label)}`]);
      expect(bayPartsNeeded(quoted, null), part.partId).toEqual({ slots: new Map([[part.partId, part.slot]]), unnamed: [] });
    }
    const own = { hullId: "#88", hullClass: "Dray-P", hullUnit: "tacsim.unit.dray_p" };
    expect([...bayPartsNeeded(report(["power  destroyed"]), own).slots]).toEqual([["tacsim.part.plant.hauler_mk1", "power"]]);
  });
});

describe("the fixed works and yard commands (B-064)", () => {
  it("name only recipes that a works or a yard has", () => {
    const has = { works: Object.keys(entries("tacsim/content/industry/recipes-v2.json")), yard: Object.keys(entries("tacsim/content/industry/hulls-v2.json")) };
    expect(has.yard).toContain("dray");
    for (const file of ["lib/tacsim/economy.ts", "components/TacsimPortModals.svelte", "components/TacsimSceneDeck.svelte"]) {
      const source = readFileSync(resolve(process.cwd(), "src", file), "utf8");
      for (const [, front, recipe] of source.matchAll(/\+(works|yard)\/(?:quote|order) ([a-z][a-z0-9_]*)/g))
        expect(has[front as "works" | "yard"], `${file}: +${front} ${recipe}`).toContain(recipe);
    }
  });
});

describe("a price that only the server has", () => {
  const WORKS = rust("tacsim/src/port/works.rs");
  const ask = (goodId: string, unitPriceMinor: number, quantity = 400) => ({ goodId, unitPriceMinor, quantity, funded: true });
  /** A rich player at Stickney, where every works's product pays more than its inputs. */
  const rich = {
    venueId: "stickney",
    portName: "Stickney Yards",
    hullDocked: true,
    hullPort: "stickney",
    creditsMinor: 900_000_000,
    asks: [ask("structural_alloys", 40_000), ask("industrial_parts", 40_000), ask("metal_ore", 3_000), ask("carbon_ore", 5_000), ask("volatiles", 10_000), ask("ammo_he_105", 15_000)],
    bids: [ask("metals", 30_000), ask("metal_ore", 3_000), ask("structural_alloys", 45_000)],
    stowage: { cargoMaxKg: 100_000, cargoMaxL: 120_000, cargoLines: [{ good: "metal_ore", qty: 20 }, { good: "structural_alloys", qty: 5 }, { good: "industrial_parts", qty: 5 }] },
  };
  // No card may give a verdict that the fee, or the rest of a hull's bill, can turn.
  const VERDICT = /profit|sav(?:e|ing)s?\b|% off|afford|cheaper|\bROI\b|bargain|premium price|pays back|payback|break-even|\bfunded\b|frees|\+[\d,.]+k?cr/i;

  it("is in the server's quote: a works's fee, and a hull's parts beside her bulk goods", () => {
    expect(one(WORKS, /FEE_CLAUSE: &str = "([^"]+)"/)).toBe("; fee ");
    expect(WORKS).toContain("+yard/quote <recipe>                the bill (the hull's parts included), the days, the fee and the booking fee.");
  });

  it("is missing from each craft figure, which says so and gives no verdict (B-065)", () => {
    const cards = {
      throughput: buildWorkshopThroughputOptimizer(rich),
      modules: buildModuleCraftVsBuyAdvisor(rich),
      mounts: buildGroundWeaponMountCraftAdvisor(rich),
      plants: buildPowerPlantWorksAdvisor(rich),
      ordnance: buildSpaceOrdnanceWorksEstimator(rich),
      refitPlants: buildRefitPlantAndCoreBudgetAdvisor(rich),
      ammo: buildGroundMunitionsRefitAdvisor(rich),
      pods: buildSensorEwRefitAdvisor(rich),
      blanks: buildRelayManufacturingAdvisor(rich),
      relayChain: buildTwoStageRelayChainPlanner(rich),
      relayTariff: buildRelayServiceTariffAdvisor(rich),
      reload: buildSpaceOrdnanceReadinessAdvisor(rich),
      smelt: buildHullSelfSmeltAdvisor(rich),
      refining: buildWorksRefiningAndAmmoMatrix(rich),
    };
    for (const [name, card] of Object.entries(cards)) {
      expect(card.advisoryNote, name).toContain(BEFORE_WORKS_FEE);
      expect(`${card.statusLabel} ${card.advisoryNote}`, name).not.toMatch(VERDICT);
    }
    // The rule cards that speak of a batch. The others use these words of insurance, shares and orders.
    const batches = RULES_CARDS.map((card) => ({ name: card.name, ...card.read() })).filter(
      (card) => card.asks.some((ask) => ask.command.startsWith("+works/quote")) || /\bBOM\b/.test(card.statusLabel + card.advisoryNote),
    );
    expect(batches.map((card) => card.name)).toContain("Works Refining & Ammo");
    for (const card of batches) expect(`${card.statusLabel} ${card.advisoryNote}`, card.name).not.toMatch(VERDICT);
    const intake = buildVendorOreIntakeSaturationAdvisor(rich).rows.find((row) => row.verdict === "refine_beats_bid");
    if (intake) expect(intake.verdictLabel).toContain(BEFORE_WORKS_FEE);
    expect(analyzeRefiningMargins(rich).find((row) => row.recipeId === "metals")?.verdict).toBe("ask_fee");
    expect(buildOreHaulPipelinePlan(rich).find((row) => row.id === "metal_ore_chain")?.bestStageLabel).toContain(BEFORE_WORKS_FEE);
    expect(buildMunitionsRestockPlan(rich).rows.find((row) => row.goodId === "ammo_he_105")?.verdictLabel).toBe("Quote Works Fee");
  });

  it("is no part of what a hold is worth (B-065)", () => {
    const cargo = buildCargoLiquidationPlan(rich).rows.find((row) => row.goodId === "metal_ore")!;
    expect(cargo).toMatchObject({ bestAction: "sell_local", bestValueMinor: 60_000, refinedValueMinor: 240_000 });
    const ore = buildMiningYieldAdvisor(rich).ores.find((row) => row.oreGood === "metal_ore")!;
    expect(ore.fullHoldRefinedValueMinor).toBeGreaterThan(ore.fullHoldRawValueMinor);
  });

  it("is missing from each hull figure, which says so and gives no verdict (B-073, B-074, B-086)", () => {
    const yard = buildShipyardHullCommissionScheduler(rich);
    const lease = buildRigLeaseVsBuildAdvisor(rich);
    const recovery = buildHeavyRecoveryFleetAdvisor(rich);
    for (const [name, card] of Object.entries({ yard, lease, recovery })) expect(card.advisoryNote, name).toContain(BULK_MATERIALS_ONLY);
    for (const card of [yard, lease]) expect(`${card.statusLabel} ${card.advisoryNote}`).not.toMatch(VERDICT);
    expect(recovery.statusLabel).toBe("Wrecker Lease Funded (36t Tow)");

    // The escort's bulk goods are all in the hold, and her bill still wants a part for each slot.
    const escort = buildRecipeProcurementPlan({ ...rich, stowage: { cargoLines: [{ good: "structural_alloys", qty: 5 }, { good: "industrial_parts", qty: 5 }] } }, "tv_escort")!;
    expect(escort).toMatchObject({ readinessPct: 100, isYard: true, leavesOut: BULK_MATERIALS_ONLY });
    expect(entries("tacsim/content/units/tv_escort.json")["tacsim.unit.tv_escort"]!.def.components.length).toBeGreaterThan(3);
    for (const recipe of YARD_RECIPES) expect(recipe.inputsSummary, recipe.id).toMatch(/^\d+ structural_alloys \+ \d+ industrial_parts$/);
    expect(buildRecipeProcurementPlan(rich, "metals")?.leavesOut).toBe(BEFORE_WORKS_FEE);

    const deals = buildSalvagePortfolioAdvisor(
      parseSalvageDeskLines([
        "Hulls for sale by the recovery houses:",
        "#950 Dray Freighter, restored by Ceres Recovery at Ceres: 150,000.00cr.",
        "#951 Escort Mk1, restored by Ceres Recovery at Ceres: 2,500.00cr.",
      ]),
      rich,
    ).forSaleDeals;
    expect(deals.map((deal) => [deal.hullRef, deal.estNewBuildMaterialMinor])).toEqual([["#951", 160_000], ["#950", 8_720_000]]);
    expect(JSON.stringify(deals)).not.toMatch(/verdict|bargain|premium|savings/i);
  });
});
