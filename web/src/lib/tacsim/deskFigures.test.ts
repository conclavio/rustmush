// The figures on the trade desks' cards (review 53a, unit T-1). A rule of the game is read from the shipped
// content or from the server's source, so a figure that changes there fails here.

import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";

import {
  analyzeRefiningMargins,
  buildBayRefitPartsPlan,
  buildBidVsAskNetProceedsAdvisor,
  buildCoopDormancyAndReleaseGuard,
  buildCorridorPassengerDirectoryAdvisor,
  buildCrewPayrollBurnAdvisor,
  buildExportFaucetDemandSinkAdvisor,
  buildFuelBunkeringAdvisor,
  buildGovernedCoreDieChainAdvisor,
  buildGroundMunitionsRefitAdvisor,
  buildGroundWeaponMountCraftAdvisor,
  buildHeavyRecoveryFleetAdvisor,
  buildHullResaleReadinessAdvisor,
  buildHullSelfSmeltAdvisor,
  buildIndustryQueueTracker,
  buildJobAndTradeStackPlan,
  buildModuleCraftVsBuyAdvisor,
  buildMunitionsRestockPlan,
  buildOrbitalClusterMiningPlanner,
  buildOreHaulPipelinePlan,
  buildPassengerBerthEconomicsAdvisor,
  buildPolityCustomsDutyAdvisor,
  buildPowerPlantWorksAdvisor,
  buildProcessMillFeedstockAdvisor,
  buildRecipeProcurementPlan,
  buildRelayTrunkCoverageAtlas,
  buildRigLeaseVsBuildAdvisor,
  buildSalvagePortfolioAdvisor,
  buildSensorEwRefitAdvisor,
  buildShipyardHullCommissionScheduler,
  buildSpaceOrdnanceReadinessAdvisor,
  buildSupplyChainBottleneckAdvisor,
  buildSurfaceMiningSiteDirectoryAdvisor,
  buildTwoStageRelayChainPlanner,
  buildWorkshopLaborScheduleAdvisor,
  buildWorkshopLaborTariffSchedule,
  buildWorkshopTariffAuditor,
  evaluateAndRankJobBoardCards,
  parseBayLines,
  parseCoopStatementLines,
  parseIndustryOrderLines,
  parseJobBoardLines,
  parseSalvageDeskLines,
  SHIPPED_MUNITIONS,
} from "./economy";
import { portRef, postedBid } from "./reference";
import {
  compareGroundWashFamilies,
  decodePortTradeFeed,
  emptyPortTradeSnapshot,
  evaluateOrbitalOreHoldReturn,
  evaluateSailingPlanPnl,
  evaluateWorksRecipeMargin,
  getSpectralOreFamilyOptions,
  oreSaleMinor,
  personalListingFeeMinor,
  resolveSpectralOreMarket,
  resolveWashFamilyOreMarket,
} from "./tradePlans";

const read = (path: string): string => readFileSync(resolve(__dirname, "../../../../crates/tacsim", path), "utf8");
const content = <T>(path: string): T => JSON.parse(read(`content/${path}`)) as T;

interface ShippedGood {
  id: string;
  label: string;
  measures: { "si.mass_kg"?: number; "si.volume_l"?: number };
  reference_major: number;
}
interface ShippedBid {
  good: string;
  price_major: number;
  intake: number;
  refresh?: { per_ic_day: number; cap: number };
}
interface ShippedPort {
  location: string;
  venue: string;
  vendors?: { asks?: { good: string; price_major: number }[]; bids?: ShippedBid[] }[];
  workshop?: { multiplier_permille: number };
  site?: { blocks?: Record<string, { worked_permille?: number }> };
}

const GOODS = content<{ goods: ShippedGood[] }>("market/goods.json").goods;
const LANE = content<{ entries: Record<string, { kind: string; def: ShippedPort }> }>(
  "lane/ceres_phobos.json",
).entries;
const PORTS = Object.values(LANE)
  .filter((entry) => entry.kind === "port")
  .map((entry) => entry.def);
const portAt = (venue: string): ShippedPort => PORTS.find((port) => port.venue === venue)!;
const bidsAt = (venue: string, good: string): ShippedBid[] =>
  (portAt(venue).vendors ?? []).flatMap((vendor) => vendor.bids ?? []).filter((bid) => bid.good === good);

/** The passage to Stickney in the chart that the server's own test writes: 4.1 days, so 5 crew-days. */
const TO_STICKNEY = { port: "ceres", to: { stickney: { secs: 356_451, soloDays: 5 } } };

const FRAME = JSON.parse(readFileSync(resolve(__dirname, "../fixtures/port/port_trade.json"), "utf8")) as Record<string, unknown>;

/** One haul on the job board, in the server's own words, against a hold with `kg` and `liters` free. */
const haul = (label: string, qty: number, kg: number, liters: number) =>
  evaluateAndRankJobBoardCards({
    cards: parseJobBoardLines([
      `Haul: carry ${qty} ${label} to Stickney Yards. Pays 100.00cr, bond 10.00cr.`,
      "  due today; posted by Station. Take it: +haul/accept 7",
    ]),
    hasHoldCapacity: true,
    freeHoldKg: kg,
    freeHoldL: liters,
    freeTankKg: kg,
    availCreditsMinor: 1_000_000,
  }).cards[0]!.economics;

describe("the size of a good", () => {
  it("is the shipped one while the goods feed is not read (B-230)", () => {
    const sized = GOODS.filter((good) => good.measures["si.mass_kg"] && good.id !== "provisions" && !good.id.endsWith("_ore"));
    expect(sized.length).toBeGreaterThan(25);
    for (const { label, measures } of sized) {
      const kg = measures["si.mass_kg"]!;
      const liters = measures["si.volume_l"]!;
      expect(haul(label, 1, kg, liters).fitsHold, label).toBe(true);
      expect(haul(label, 1, kg - 1, liters).fitsHold, `${label}, a kilogram short`).toBe(false);
      if (label !== "reaction mass") {
        expect(haul(label, 1, kg, liters - 1).fitsHold, `${label}, a liter short`).toBe(false);
      }
    }
    for (const munition of SHIPPED_MUNITIONS) {
      const good = GOODS.find((g) => g.id === munition.goodId)!;
      expect([munition.massKg, munition.volumeL, munition.referenceMinor], munition.goodId).toEqual([
        good.measures["si.mass_kg"],
        good.measures["si.volume_l"],
        good.reference_major * 100,
      ]);
    }
  });

  it("is not made up for a good that no table has (B-230)", () => {
    const kit = GOODS.find((good) => good.id === "tacsim.hull_kit.dray")!;
    expect(kit.measures).toEqual({});
    expect(haul(kit.label, 1, 5_000, 5_000)).toMatchObject({ hasHoldCheck: false, haulTonnes: 0, holdFitText: "Fit not known" });
  });
});

describe("the workshop cards", () => {
  const JAMMED = [
    "Line Tank (#44) stands in a workshop.",
    "  hull      intact     100/100",
    "      cannon    jammed",
  ];

  it("give a rate only where there is a workshop (B-232, B-239)", () => {
    for (const { venue, workshop } of PORTS) {
      const rate = workshop?.multiplier_permille ?? 0;
      const tariff = buildWorkshopLaborTariffSchedule({ venueId: venue });
      const schedule = buildWorkshopLaborScheduleAdvisor({ venueId: venue });
      expect([tariff.localMultiplierPermille, schedule.localMultiplierPermille], venue).toEqual([rate, rate]);
      expect([tariff.status === "no_workshop", schedule.status === "no_workshop"], venue).toEqual([!workshop, !workshop]);
      if (!workshop) expect(`${tariff.statusLabel} ${schedule.statusLabel}`, venue).toBe("No Workshop Here No Workshop Here");
    }
    const away = buildWorkshopLaborScheduleAdvisor({ venueId: "isidis" }, parseBayLines(JAMMED));
    expect(away).toMatchObject({ status: "no_workshop", estimatedLocalLaborMinor: 0, estimatedStickneyLaborMinor: 20_000 });
    expect(away.advisoryNote).toContain("about 200cr at Stickney");
  });

  it("bill a jammed part as a repair, on both cards (B-239)", () => {
    const bay = parseBayLines(JAMMED);
    const schedule = buildWorkshopLaborScheduleAdvisor({ venueId: "ceres" }, bay);
    expect(schedule).toMatchObject({ damagedComponentsCount: 1, estimatedLocalLaborMinor: 24_000 });
    expect(buildWorkshopTariffAuditor(bay).damagedComponentsCount).toBe(1);
  });
});

describe("the cards on the port here", () => {
  it("name no trunk and no rate where there is no port (B-232, B-233, B-239)", () => {
    // In flight the server sends no venue and no docked port.
    const flight = decodePortTradeFeed(
      { ...FRAME, venue: null, port_name: null, aboard_docked_port: null, listings: [] }, new Map(), emptyPortTradeSnapshot(),
    );
    for (const trade of [flight, null]) {
      const relay = buildRelayTrunkCoverageAtlas(trade);
      expect(relay).toMatchObject({ localPortId: "", isLocalPortCovered: false, status: "no_port", statusLabel: "No Port Here" });
      for (const card of [buildWorkshopLaborTariffSchedule(trade), buildWorkshopLaborScheduleAdvisor(trade)]) {
        expect(card).toMatchObject({ localPortId: "", localMultiplierPermille: 0, status: "no_workshop", statusLabel: "No Port Here" });
      }
    }
  });
});

describe("the reference cards", () => {
  it("say that the fixed trunk is live only where a relay covers the port (B-233)", () => {
    const nodes = content<{
      entries: { network: { def: { nodes: Record<string, { coverage: { pack: string }[] }> } } };
    }>("relays/luna_ceres.json").entries.network.def.nodes;
    const covered = new Set(Object.values(nodes).flatMap((node) => node.coverage.map((room) => room.pack)));
    const live = PORTS.filter((port) => covered.has(`neighborhood.${port.location}`)).map((port) => port.venue);
    expect(live).not.toHaveLength(0);
    for (const { venue } of PORTS) {
      expect(buildRelayTrunkCoverageAtlas({ venueId: venue }).isLocalPortCovered, venue).toBe(live.includes(venue));
    }
  });

  it("count each whole day begun of the leg as a day of stores (B-234)", () => {
    const card = buildCorridorPassengerDirectoryAdvisor({ venueId: "ceres", passages: TO_STICKNEY });
    expect(card.directTransitDays).toBe(5);
    expect(card.localTraveler!.provisionsCostMinor).toBe(5 * 1_000);
    expect(card.advisoryNote).toContain("5d provisions");
  });

  it("give each mill the intake, the refill and the source price that content has (B-237)", () => {
    const card = buildProcessMillFeedstockAdvisor({ venueId: "ceres" });
    for (const row of card.rows) {
      const shipped = bidsAt(row.portId, row.feedstockSlug).map((bid) => [
        bid.price_major * 100, bid.intake, bid.refresh?.per_ic_day ?? 0,
      ]);
      expect(shipped, row.id).toContainEqual([row.effectiveBidMinor, row.intakeCap, row.refreshPerIcDay]);
      const asks = PORTS.flatMap((port) => port.vendors ?? [])
        .flatMap((vendor) => vendor.asks ?? [])
        .filter((ask) => ask.good === row.feedstockSlug && ask.price_major * 100 !== row.effectiveBidMinor);
      expect(asks.map((ask) => ask.price_major * 100), row.id).toContain(row.sourceAskMinor);
    }
    // The volatiles bid at Stickney is the best spread left once metals sell for less than they cost.
    const flat = buildProcessMillFeedstockAdvisor({
      venueId: "ceres",
      asks: ["metals", "carbon_feedstock"].map((goodId, i) => ({ listingId: i, goodId, unitPriceMinor: 90_000, quantity: 5 })),
    } as Parameters<typeof buildProcessMillFeedstockAdvisor>[0]);
    expect(flat.topArbitrageRow).toMatchObject({ id: "stickney_volatiles", dailySpreadValueMinor: 0 });
    expect(flat.advisoryNote).toContain("takes 9,600 t, no refill");
  });

  it("quote no fee for ungoverning a core, which a shop sets itself (B-306)", () => {
    const card = buildGovernedCoreDieChainAdvisor({ venueId: "ceres", creditsMinor: 400_000 });
    expect(card.status).toBe("class_i_funded");
    expect(card.advisoryNote).not.toMatch(/ungovern/i);
  });
});

describe("the mining site card", () => {
  const card = (creditsMinor: number, license?: string) =>
    buildSurfaceMiningSiteDirectoryAdvisor({ venueId: "ceres", creditsMinor }, license);

  it("counts the license until a valid one is read (B-240, B-280)", () => {
    const unread = card(200_000);
    expect(unread.status).toBe("commons_starter");
    expect(unread.affordableCount).toBe(2);
    expect(unread.advisoryNote).toContain("license is not read yet");
    expect(card(200_000, "active").status).toBe("open_claim_ready");
    expect(card(450_000).status).toBe("open_claim_ready");
    expect(card(700_000)).toMatchObject({ status: "open_claim_ready", affordableCount: 6 });
    expect(card(950_000).status).toBe("bonded_tier_ready");
  });

  it("says that every block of the Freeport Commons is 40% worked (B-240)", () => {
    const blocks = Object.values(portAt("commons").site!.blocks!);
    expect(blocks.length).toBeGreaterThan(4);
    const commons = card(0).rows.find((row) => row.portWord === "commons")!;
    for (const block of blocks) expect(block.worked_permille).toBe(commons.preWorkedPct * 10);
    expect(commons.note).toMatch(/^Every block 40%/);
    expect(card(0).advisoryNote).toContain("every block 40% worked");
  });
});

describe("the customs card", () => {
  const claim = {
    site: "kerwan_floor", block: "A", untilText: "140 IC days", workedT: 0, floorT: 50, workedPct: 0,
    canRenew: false, plotCommand: "", renewCommand: "", releaseCommand: "",
  };

  it("keeps its warning on strategic ore whatever claims the player holds (B-241)", () => {
    const trade = { stowage: { cargoLines: [{ good: "strategic_ore", qty: 2 }] } };
    const card = buildPolityCustomsDutyAdvisor(trade, "active", [claim] as Parameters<typeof buildPolityCustomsDutyAdvisor>[2]);
    expect(card).toMatchObject({ status: "restricted_risk", restrictedStatus: "verify_papers", statusLabel: "Claim Not Checked" });
    expect(buildPolityCustomsDutyAdvisor(trade, "active", []).statusLabel).toBe("Need Strategic Claim");
  });

  it("counts cargo and the locker, and not the ship's own tank and stores (B-279)", () => {
    const card = buildPolityCustomsDutyAdvisor({
      stowage: {
        cargoLines: [{ good: "propellant", qty: 4 }],
        supplyLines: [{ good: "propellant", qty: 30 }, { good: "provisions", qty: 9 }],
      },
      locker: { items: [{ good: "propellant", qty: 3 }] },
    } as Parameters<typeof buildPolityCustomsDutyAdvisor>[0]);
    // 7 t at 40 cr, 5% of it.
    expect(card).toMatchObject({ isidisDutiableUnits: 7, isidisImportDutyMinor: 1_400 });
    expect(card.rows).toHaveLength(1);
  });
});

describe("the hull resale card", () => {
  it("is not ready for a player with no hull (B-281)", () => {
    const none = buildHullResaleReadinessAdvisor({ venueId: "ceres", hullId: null });
    expect(none).toMatchObject({ status: "blocked", statusLabel: "1 Resale Blocker(s)" });
    expect(none.gates[0]).toMatchObject({ gateId: "hull_known", passed: false, detail: "No ship of yours is here." });
    expect(none.advisoryNote).not.toContain("#<hull>");
    expect(buildHullResaleReadinessAdvisor({ venueId: "ceres", hullId: "#77" }).statusLabel).toBe("Ready to List");
  });
});

describe("the bid versus ask card", () => {
  const COOP = parseCoopStatementLines([
    "The Slack Water (FPC-D-04-01).",
    "Charter: in force.",
    "Terms: stake 25,000.00cr; 250‰ of trading margin; buyout 90,000.00cr.",
  ]);
  const card = (charterLocked: boolean, hold: number, locker: number, statement: typeof COOP | null = COOP) =>
    buildBidVsAskNetProceedsAdvisor(
      {
        venueId: "ceres",
        stowage: { charterLocked, cargoLines: hold > 0 ? [{ good: "metal_ore", qty: hold }] : [] },
        locker: { items: locker > 0 ? [{ good: "metal_ore", qty: locker }] : [] },
        bids: [{ listingId: 1, goodId: "metal_ore", unitPriceMinor: 7_000, quantity: 240, funded: true }],
        asks: [{ listingId: 2, goodId: "metal_ore", unitPriceMinor: 9_100, quantity: 5 }],
      },
      statement,
    ).rows[0]!;

  it("takes the Co-op's share from the program's price, of the goods in its own hold (B-235)", () => {
    const shipped = (LANE["ceres_port"]!.def as unknown as { programme: { reference_minor: Record<string, number> } }).programme;
    const share = (unit: number, qty: number) => ((unit - shipped.reference_minor["metal_ore"]!) * qty * 250) / 1_000;
    // 20 t at 70 cr, and the same at the 90 cr that undercuts the ask: 1% of that is above the least listing fee.
    expect(card(true, 20, 0).netBidTotalMinor).toBe(140_000 - share(7_000, 20));
    expect(card(true, 20, 0).netSuggestedAskTotalMinor).toBe(180_000 - 9_000 - share(9_000, 20));
    expect(card(true, 5, 15).netBidTotalMinor).toBe(140_000 - share(7_000, 5));
    expect(card(false, 20, 0).netBidTotalMinor).toBe(140_000);
  });

  it("takes the share from a chartered hold before +coop is read, and while a buyout waits (B-235)", () => {
    // The server's flag is of every charter that takes a share, and the program's own share is 25%.
    expect(read("src/port/ship.rs")).toMatch(/let charter_locked =\s*vault\.is_some_and\(\|v\| crate::port::proceeds::is_chartered_hold/);
    const programme = (LANE["ceres_port"]!.def as unknown as { programme: { share_permille: number } }).programme;
    expect(programme.share_permille).toBe(250);
    const inForce = card(true, 20, 0);
    expect(card(true, 20, 0, null)).toEqual(inForce);
    expect(card(true, 20, 0, { ...COOP, charterStatus: "buyout_pending" } as typeof COOP)).toEqual(inForce);
  });

  it("compares the bid and the ask for no more than the bids take (B-041)", () => {
    const plan = (good: string, qty: number, bids: [number, number][], askMinor: number) =>
      buildBidVsAskNetProceedsAdvisor({
        venueId: "stickney",
        stowage: { cargoLines: [{ good, qty }] },
        bids: bids.map(([unitPriceMinor, quantity], i) => ({ listingId: i + 1, goodId: good, unitPriceMinor, quantity, funded: true })),
        asks: [{ listingId: 9, goodId: good, unitPriceMinor: askMinor, quantity: 50 }],
      });
    // One tonne at 900 cr, and the rest at 200 cr.
    const metals = plan("metals", 50, [[90_000, 1], [20_000, 4_000]], 30_000);
    expect(metals.rows[0]).toMatchObject({ bidTakesQty: 50, netBidTotalMinor: 90_000 + 49 * 20_000, decision: "post_ask_wins" });
    expect(metals.advisoryNote).not.toContain("take only");
    const ore = plan("strategic_ore", 86, [[70_000, 12]], 84_100);
    const net = 12 * 84_000 - 10_080 - 30_240 - 10_080;
    expect(ore.rows[0]).toMatchObject({ quantity: 86, bidTakesQty: 12, netBidTotalMinor: 840_000, netSuggestedAskTotalMinor: net });
    expect(ore.advisoryNote).toContain("The bids here take only 12 of 86 strategic_ore, and the figures are for those.");
    expect(plan("metals", 5, [[90_000, 0]], 30_000).rows[0]!.decision).toBe("no_bid_post_ask");
  });

  it("counts the least listing fee (B-235)", () => {
    const floor = Number(/LISTING_FLOOR_CR: u64 = (\d+);/.exec(read("src/port/berth.rs"))![1]) * 100;
    expect([0, 1, floor * 100, floor * 200].map(personalListingFeeMinor)).toEqual([0, floor, floor, floor * 2]);
    // 4 t at 90 cr: 10 cr to list, not 3.60 cr, and 4% at the sale.
    expect(card(false, 4, 0).netSuggestedAskTotalMinor).toBe(36_000 - floor - 1_440);
  });
});

describe("the part craft card", () => {
  const rows = (bids: object[] = []) =>
    buildModuleCraftVsBuyAdvisor({ venueId: "ceres", bids } as Parameters<typeof buildModuleCraftVsBuyAdvisor>[0]);
  const bid = bidsAt("ceres", "tacsim.part.sensor.ecm_mk1")[0]!;

  it("sells a batch only into what the bid takes, and says how the rest goes (B-236)", () => {
    const pods = rows().rows.find((row) => row.recipeId === "pod_ecm")!;
    expect(pods).toMatchObject({ outputQty: 10, sellableQty: bid.intake, dockmasterBuybackUnitMinor: bid.price_major * 100 });
    expect(pods.batchBuybackMarginMinor).toBe(bid.intake * bid.price_major * 100 - pods.inputCostMinor);
    const live = (quantity: number) =>
      rows([{ listingId: 1, goodId: "tacsim.part.sensor.ecm_mk1", unitPriceMinor: bid.price_major * 100, quantity, funded: true }]);
    expect(live(2).rows.find((row) => row.recipeId === "pod_ecm")!.sellableQty).toBe(2);
    expect(bid.refresh!.per_ic_day).toBe(1);
    expect(live(bid.intake).advisoryNote).toContain(`The Dockmaster buys ${bid.intake} of 10 now, then 1 an IC day.`);
  });

  it("says that a Dockmaster buys here only when a bid is on the board (B-236)", () => {
    const buyers = PORTS.filter((port) => bidsAt(port.venue, "tacsim.part.sensor.ecm_mk1").length > 0).map((port) => port.venue);
    expect(buyers).toEqual(["ceres", "stickney"]);
    const luna = buildModuleCraftVsBuyAdvisor({ venueId: "luna", bids: [] });
    expect(luna.advisoryNote).toContain(`The Dockmasters at Ceres and Stickney each buy up to ${bid.intake}, then 1 an IC day.`);
    expect(luna.advisoryNote).not.toContain("now");
  });

  it("gives a core module no buyback, since no port buys one (B-236)", () => {
    const cores = rows().rows.filter((row) => row.family === "core");
    expect(cores).toHaveLength(3);
    for (const core of cores) {
      expect(PORTS.flatMap((port) => bidsAt(port.venue, core.outputPartId))).toHaveLength(0);
      expect(core).toMatchObject({ dockmasterBuybackUnitMinor: 0, sellableQty: 0, batchBuybackMarginMinor: -core.inputCostMinor });
    }
  });
});

describe("the orbital mining card", () => {
  const card = (bidQty: number, hullUnit = "tacsim.unit.dray_p") =>
    buildOrbitalClusterMiningPlanner({
      venueId: "ceres", hullUnit,
      bids: bidQty > 0 ? [{ listingId: 1, goodId: "strategic_ore", unitPriceMinor: 60_000, quantity: bidQty, funded: true }] : [],
    });

  it("says how much of a hold the best bid takes, and names the ore to cut (B-238)", () => {
    const { intake } = bidsAt("ceres", "strategic_ore")[0]!;
    const note = card(intake).advisoryNote;
    expect(note).toContain(`the best bid takes ${intake} t for 7,200cr`);
    expect(note).not.toContain("/ 86t hold");
    expect(note).toContain("+mine/laser B strategic: without a name the laser and the drones take metal ore");
    // Both orders take the word, and without one they take the rock's first ore.
    expect(read("src/space/mining.rs")).toMatch(/"strategic_elements" \| "strategic"/);
    expect(read("src/space/commands.rs").split("None => spec.spectral.primary_family()")).toHaveLength(3);
  });

  it("promises nothing for a hold when no bid is in view (B-238)", () => {
    expect(card(0).bestStrategicCluster).toMatchObject({ bidTakesTonnes: null, fullHoldGrossMinor: 0 });
    expect(card(0).advisoryNote).toContain("no bid in view, reference price 600cr/t");
    expect(card(0, "tacsim.unit.dray").advisoryNote).toContain("(reference price 600cr/t)");
  });
});

describe("the supply card", () => {
  const need = (...lines: string[]): number =>
    buildSupplyChainBottleneckAdvisor({ venueId: "ceres" }, parseIndustryOrderLines(["The works here: 4 slots, 1 free.", ...lines]))
      .materials.find((row) => row.goodSlug === "metals")?.requiredQty ?? 0;
  const QUOTE = "structural_alloys x4: bill 20 metals; 1.5 IC days (36 work units); fee 50.00cr; booking fee 5.00cr.";

  it("counts the bill of a quote once when an order waits for the same goods (B-255)", () => {
    expect(need(QUOTE)).toBe(20);
    expect(need("  Order 21: structural_alloys x4, booked, short 20 metals.", QUOTE)).toBe(20);
    expect(need("  Order 21: fittings x1, booked, short 20 metals.", QUOTE)).toBe(40);
  });
});

describe("the cargo mix beside a haul", () => {
  const stack = (goodId: string, cargoMaxL: number, qty = 20) => {
    const good = GOODS.find((g) => g.id === goodId)!;
    return buildJobAndTradeStackPlan(
      parseJobBoardLines([
        `Haul: carry ${qty} ${good.label} to Stickney Yards (duty 40.00cr at Kirkwood). Pays 900.00cr, bond 10.00cr.`,
        "  due today; posted by Station. Take it: +haul/accept 7",
      ]),
      { venueId: "ceres", creditsMinor: 10_000_000, stowage: { cargoKg: 0, cargoMaxKg: 100_000, cargoL: 0, cargoMaxL } },
      "stickney",
    );
  };

  it("leaves the haul its own mass and its own volume (B-258)", () => {
    for (const id of ["metals", "volatiles"]) {
      const { measures } = GOODS.find((g) => g.id === id)!;
      const plan = stack(id, 120_000);
      expect(plan.reservedJobMassKg, id).toBe(20 * measures["si.mass_kg"]!);
      expect(plan.remainingCargoMix.freeVolumeL, id).toBe(120_000 - 20 * measures["si.volume_l"]!);
      expect(plan.remainingCargoMix.freeMassKg, id).toBe(80_000);
    }
  });

  it("stacks no haul that cubes out, or whose size is not known (B-258)", () => {
    expect(stack("volatiles", 27_999).matchedJobCount).toBe(0);
    expect(stack("volatiles", 28_000).matchedJobCount).toBe(1);
    expect(stack("tacsim.hull_kit.dray", 120_000, 1).matchedJobCount).toBe(0);
    // Fuel goes to the tank.
    expect(stack("propellant", 120_000).remainingCargoMix.freeVolumeL).toBe(120_000);
  });
});

describe("the fuel card", () => {
  it("offers nothing to a player with no ship (B-276)", () => {
    const ask = { id: 9, side: "ask", good: "propellant", good_label: "reaction mass", available_qty: 90, unit_price_minor: 4_000, funded: true };
    const card = (ship: unknown) =>
      buildFuelBunkeringAdvisor(decodePortTradeFeed({ ...FRAME, venue: "ceres", listings: [ask], ship }, new Map(), emptyPortTradeSnapshot()));
    expect(card(null)).toMatchObject({ verdict: "no_ship", verdictLabel: "No Ship Here", fuelMissingT: 0, buyFuelCommand: null, buyStoresCommand: null });
    expect(card(FRAME["ship"]).verdict).not.toBe("no_ship");
    // Before the first frame the ship is not known to be missing.
    expect(buildFuelBunkeringAdvisor(emptyPortTradeSnapshot()).verdict).not.toBe("no_ship");
  });
});

/** A bulletin row with a bid, and nothing for sale. */
const bidQuote = (port: string, bestBidMinor: number, bidQty: number) => ({
  venue: port, portId: port, portName: port, bestBidMinor, bidQty, bestAskMinor: null, askQty: 0, isCurrentPort: false,
});
const holdOf = (lots: Record<string, number>) => ({
  cargoKg: 0,
  cargoMaxKg: 100_000,
  cargoLines: Object.entries(lots).map(([good, qty]) => ({ good, label: good, qty })),
});

describe("the sailing plan forecast", () => {
  const sales = (bidQty: number, ...summaries: string[]) =>
    evaluateSailingPlanPnl(
      summaries.map((summary) => ({ summary, portLabel: "stickney" })),
      {
        venueId: "ceres", asks: [], bids: [], hullPort: null,
        marketBulletins: { byGood: { metals: [bidQuote("stickney", 28_000, bidQty)] } },
      } as unknown as Parameters<typeof evaluateSailingPlanPnl>[1],
      holdOf({ metals: 20 }) as unknown as Parameters<typeof evaluateSailingPlanPnl>[2],
    )!.estSellRevenueMinor;

  it("sells the same cargo once (B-333)", () => {
    expect(sales(4_000, "sell metals, all")).toBe(560_000);
    expect(sales(4_000, "sell metals, all", "sell metals, all")).toBe(560_000);
    expect(sales(4_000, "sell metals, 15 t", "sell metals, 15 t")).toBe(560_000);
  });

  it("sells no more than is aboard, and no more than the bid takes (B-333)", () => {
    expect(sales(4_000, "sell metals, 200 t")).toBe(560_000);
    expect(sales(6, "sell metals, 200 t")).toBe(168_000);
  });
});

describe("the mill's advice on the orbital ore card", () => {
  const advice = (lots: Record<string, number>, metalsWanted: number) =>
    evaluateOrbitalOreHoldReturn(
      holdOf(lots) as unknown as Parameters<typeof evaluateOrbitalOreHoldReturn>[0],
      {
        marketBulletins: {
          byGood: {
            metal_ore: [bidQuote("ceres", 7_000, 240)],
            strategic_ore: [bidQuote("stickney", 70_000, 12)],
            metals: [bidQuote("stickney", 22_000, metalsWanted)],
          },
        },
      } as unknown as Parameters<typeof evaluateOrbitalOreHoldReturn>[1],
    )!;

  it("counts what the mill adds, not what two ports add (B-334)", () => {
    // 10 t of metal ore bring 700 cr raw, or 880 cr as 4 t of metals. The strategic ore sells elsewhere either way.
    expect(advice({ strategic_ore: 12, metal_ore: 10 }, 40)).toMatchObject({
      refinedUpliftMinor: 18_000,
      recommendedWorksSummary: "Mill +180cr before works fee @ Works (1x metals)",
    });
  });

  it("does not mill for a bid that takes only a tonne (B-334)", () => {
    expect(advice({ metal_ore: 100 }, 1)).toMatchObject({ refinedUpliftMinor: 0, recommendedWorksCommand: null });
  });
});

describe("one cheap listing (B-041)", () => {
  type Trade = NonNullable<Parameters<typeof buildFuelBunkeringAdvisor>[0]>;
  const ask = (goodId: string, quantity: number, unitPriceMinor: number) => ({ listingId: quantity, goodId, quantity, unitPriceMinor });
  const askQuote = (port: string, bestAskMinor: number, askQty: number) => ({
    venue: port, portId: port, portName: port, bestBidMinor: null, bidQty: 0, bestAskMinor, askQty, isCurrentPort: false,
  });

  it("does not price a whole bill of goods", () => {
    // A tonne at 1 cr beside the house's stock at 450 cr.
    const trade: Trade = {
      venueId: "ceres",
      asks: [ask("structural_alloys", 1, 100), ask("structural_alloys", 7_000, 45_000), ask("industrial_parts", 7_000, 52_000)],
    };
    const bill = (alloys: number, parts: number) => 100 + (alloys - 1) * 45_000 + parts * 52_000;
    expect(buildRigLeaseVsBuildAdvisor(trade).prospectorRow!.buildFinishedBomMinor).toBe(bill(5, 2));
    expect(buildHullSelfSmeltAdvisor(trade).bestProspectorRow!.buyFinishedBomMinor).toBe(bill(5, 2));
    const dray = buildShipyardHullCommissionScheduler(trade).rows.find((row) => row.hullId === "dray")!;
    expect(dray.bomCostMinor).toBe(bill(dray.alloysQty, dray.partsQty));
    expect(buildHeavyRecoveryFleetAdvisor(trade).tychoCrawlerBomMinor).toBeGreaterThan(5_000_000);
  });

  it("does not price the bill of any works card", () => {
    // The only alloys here are a tonne at 1 cr. The next port has 2 t at 450 cr, and the rest is at the reference price.
    const trade: Trade = {
      venueId: "ceres", creditsMinor: 100_000,
      asks: [ask("structural_alloys", 1, 100)],
      marketBulletins: { byGood: { structural_alloys: [askQuote("stickney", 45_000, 2)] } },
    };
    const ref = (good: string) => GOODS.find((g) => g.id === good)!.reference_major * 100;
    const alloys = (qty: number) => 100 + Math.min(2, qty - 1) * 45_000 + Math.max(0, qty - 3) * ref("structural_alloys");
    const parts = ref("industrial_parts");
    const boards = ref("instrument_boards");

    const plan = buildRecipeProcurementPlan(trade, "fittings", 1)!;
    expect(plan.ingredients[0]).toMatchObject({ goodId: "structural_alloys", shortfallQty: 5, estimatedBuyCostMinor: alloys(5) });
    expect(plan).toMatchObject({ estimatedShortfallCostMinor: alloys(5) + ref("carbon_ore"), affordable: false, allLocallyBuyable: false });
    const orders = parseIndustryOrderLines(["The works here: 4 slots, 1 free.", "  Order 21: fittings x1, booked, short 5 structural_alloys."]).orders;
    expect(buildIndustryQueueTracker(orders, trade).totalEstimatedShortfallCostMinor).toBe(alloys(5));

    const hauler = buildPowerPlantWorksAdvisor(trade).rows.find((row) => row.recipeId === "plant_hauler")!;
    expect(hauler.bomCostMinor).toBe(alloys(25) + 8 * parts + 2 * ref("carbon_ore"));
    const cannon = buildGroundWeaponMountCraftAdvisor(trade).rows.find((row) => row.recipeId === "mount_105")!;
    expect(cannon.bomCostMinor).toBe(alloys(3) + parts);
    expect(buildTwoStageRelayChainPlanner(trade)).toMatchObject({
      stage1BlankBomMinor: alloys(2) + boards, stage2AdditionalBomMinor: 2 * boards, totalChainBomMinor: alloys(2) + 3 * boards,
    });
    const sale = parseSalvageDeskLines(["Hulls for sale by the recovery houses:", "#951 Escort Mk1, restored by Ceres Recovery at Ceres: 2,500.00cr."]);
    expect(buildSalvagePortfolioAdvisor(sale, trade).forSaleDeals[0]!.estNewBuildMaterialMinor).toBe(alloys(3) + parts);
    const pods = buildSensorEwRefitAdvisor({ venueId: "ceres", asks: [ask("strategic_ore", 1, 100)] }).rows.find((row) => row.shortId === "ecm_mk1")!;
    expect(pods.batchBomMinor).toBe(100 + 2 * ref("strategic_ore") + 2 * boards + 2 * parts);
  });

  it("does not price a works recipe, or the inputs of a refining batch", () => {
    const fittings = { id: "fittings", inputsSummary: "5 structural_alloys + 1 carbon_ore", outputSummary: "5 industrial_parts" };
    type Margin = NonNullable<Parameters<typeof evaluateWorksRecipeMargin>[1]>;
    const board = (...asks: ReturnType<typeof ask>[]) =>
      ({
        venueId: "ceres", asks: asks.map((row) => ({ ...row, side: "ask" })), marketBulletins: { byGood: {} },
        bids: [{ ...ask("industrial_parts", 90, 60_000), side: "bid" }],
      }) as unknown as Margin;
    const carbon = ask("carbon_ore", 90, 5_000);
    const beside = board(ask("structural_alloys", 1, 100), ask("structural_alloys", 7_000, 45_000), carbon);
    expect(evaluateWorksRecipeMargin(fittings, beside, null)!.inputValueMinor).toBe(100 + 4 * 45_000 + 5_000);
    const alone = evaluateWorksRecipeMargin(fittings, board(ask("structural_alloys", 1, 100), carbon), null)!;
    expect(alone.inputValueMinor).toBeGreaterThan(100 + 4 * 30_000);
    // Two batches in the hold take the cheap tonne once.
    const hold = holdOf({ structural_alloys: 10, carbon_ore: 2 }) as unknown as Parameters<typeof evaluateWorksRecipeMargin>[2];
    const two = evaluateWorksRecipeMargin(fittings, beside, hold)!;
    expect(two.maxBatchOutputValueMinor - two.maxBatchValueAddMinor).toBe(100 + 9 * 45_000 + 2 * 5_000);

    const alloys = (...asks: ReturnType<typeof ask>[]) =>
      analyzeRefiningMargins({ venueId: "ceres", asks }).find((row) => row.recipeId === "structural_alloys")!.buyInputCostMinor;
    expect(alloys(ask("metals", 1, 100), ask("metals", 90, 20_000))).toBe(100 + 4 * 20_000);
    expect(alloys(ask("metals", 1, 100))).toBeNull();
  });

  it("does not price a full load of ammunition", () => {
    const ref = (good: string) => GOODS.find((g) => g.id === good)!.reference_major * 100;
    const trade: Trade = { venueId: "ceres", hullUnit: "tacsim.unit.dray", asks: [ask("pd_box", 1, 100), ask("ammo_he_105", 1, 100)] };
    const boxes = buildSpaceOrdnanceReadinessAdvisor(trade).lines.find((line) => line.goodSlug === "pd_box")!;
    expect(boxes.missingUnits).toBeGreaterThan(1);
    expect(boxes.missingBuyCostMinor).toBe(100 + (boxes.missingUnits - 1) * ref("pd_box"));
    const without = buildGroundMunitionsRefitAdvisor({ venueId: "ceres" });
    expect(buildGroundMunitionsRefitAdvisor(trade).lineTankFullLoadMarketMinor).toBe(without.lineTankFullLoadMarketMinor - ref("ammo_he_105") + 100);
  });

  it("does not price the stores of a passage, or the carbon of a fittings run", () => {
    const stores: Trade = { venueId: "ceres", passages: TO_STICKNEY, asks: [ask("provisions", 1, 100), ask("provisions", 90, 1_000)] };
    expect(buildCorridorPassengerDirectoryAdvisor(stores).localTraveler!.provisionsCostMinor).toBe(100 + 4 * 1_000);
    const fare = buildPassengerBerthEconomicsAdvisor(stores).localTraveler!;
    expect(fare.extraProvisionsCostMinor).toBe(100 + (fare.estTripDays! - 1) * 1_000);
    const crew = [{}, {}] as unknown as NonNullable<Parameters<typeof buildCrewPayrollBurnAdvisor>[0]>["crew"];
    expect(buildCrewPayrollBurnAdvisor({ crew } as Parameters<typeof buildCrewPayrollBurnAdvisor>[0], stores).dailyProvisionsCostMinor).toBe(100 + 2 * 1_000);

    // 25 t of metals make 20 t of alloys, and those take 4 t of carbon ore.
    const run = (...asks: ReturnType<typeof ask>[]) =>
      buildOreHaulPipelinePlan({
        venueId: "ceres", asks, stowage: { cargoLines: [{ good: "metals", qty: 25 }] },
        bids: [{ listingId: 1, goodId: "industrial_parts", unitPriceMinor: 48_000, quantity: 100, funded: true }],
      }).find((row) => row.id === "metals_fittings_chain")!.stage2ValueMinor;
    expect(run(ask("carbon_ore", 1, 100), ask("carbon_ore", 90, 5_000))).toBe(20 * 48_000 - 100 - 3 * 5_000);
  });

  it("does not cover the shortfall of an order", () => {
    const card = (trade: Trade) =>
      buildSupplyChainBottleneckAdvisor(
        { venueId: "ceres", clearedVenues: ["stickney"], ...trade },
        parseIndustryOrderLines(["The works here: 4 slots, 1 free.", "  Order 21: fittings x1, booked, short 5 structural_alloys."]),
      );
    const here = { ...askQuote("ceres", 100, 1), isCurrentPort: true };
    const beside = card({
      asks: [ask("structural_alloys", 1, 100), ask("structural_alloys", 7_000, 45_000)],
      marketBulletins: { byGood: { structural_alloys: [here, askQuote("stickney", 45_000, 900)] } },
    });
    expect(beside.totalLocalProcurementMinor).toBe(100 + 4 * 45_000);
    // The first order is for the tonne at 1 cr, and the cost above counts it.
    expect(beside.materials[0]).toMatchObject({ coverageStatus: "buy_local", coverageLabel: "Buy 5t Local", actionCommand: "+market/buy structural_alloys 1" });
    const alone = card({
      asks: [ask("structural_alloys", 1, 100)],
      marketBulletins: { byGood: { structural_alloys: [here, askQuote("stickney", 45_000, 900)] } },
    });
    expect(alone.totalLocalProcurementMinor).toBe(100);
    expect(alone.materials[0]).toMatchObject({
      coverageStatus: "source_remote", coverageLabel: "1t Local, Rest @ stickney", localFillQty: 1, actionCommand: "+ship/plan stickney",
    });
    // The port here is no place to sail to.
    const none = card({ asks: [ask("structural_alloys", 1, 100)], marketBulletins: { byGood: { structural_alloys: [here] } } });
    expect(none.materials[0]!.coverageLabel).toBe("1t Local, Check Depth");
  });

  it("goes on to the other ports, and to the reference price past what they have", () => {
    const trade: Trade = {
      venueId: "ceres",
      asks: [ask("structural_alloys", 1, 100)],
      marketBulletins: { byGood: { structural_alloys: [askQuote("stickney", 45_000, 2)], industrial_parts: [askQuote("stickney", 52_000, 9)] } },
    };
    const reference = GOODS.find((good) => good.id === "structural_alloys")!.reference_major * 100;
    expect(buildRigLeaseVsBuildAdvisor(trade).prospectorRow!.buildFinishedBomMinor).toBe(100 + 2 * 45_000 + 2 * reference + 2 * 52_000);
  });

  it("does not price a day's trade", () => {
    const quotes = { metals: [askQuote("ceres", 100, 1), askQuote("luna", 20_000, 4_000), bidQuote("stickney", 28_000, 40)] };
    const mill = buildProcessMillFeedstockAdvisor({ venueId: "stickney", marketBulletins: { byGood: quotes } } as Trade);
    const row = mill.rows.find((r) => r.id === "stickney_metals")!;
    expect(row.sourceAskMinor).toBe(Math.round((100 + 39 * 20_000) / 40));
    const boards = { instrument_boards: [askQuote("stickney", 100, 1), askQuote("luna", 90_000, 4_000), bidQuote("deimos", 110_000, 26)] };
    const sink = buildExportFaucetDemandSinkAdvisor({ venueId: "ceres", marketBulletins: { byGood: boards } } as Trade).rows.find(
      (r) => r.goodSlug === "instrument_boards" && r.portId === "deimos",
    )!;
    expect(sink.cheapestAskMinor).toBe(Math.round((100 + (sink.perIcDay - 1) * 90_000) / sink.perIcDay));
  });

  it("does not fill the tank", () => {
    const fuel = (asks: ReturnType<typeof ask>[], elsewhere: ReturnType<typeof askQuote>[] = []) =>
      buildFuelBunkeringAdvisor({
        venueId: "stickney", clearedVenues: ["ceres"], asks,
        stowage: { propellantKg: 20_000, propellantMaxKg: 80_000, provisionsCrewDays: 120, provisionsMaxCrewDays: 120 },
        marketBulletins: { byGood: { propellant: elsewhere } },
      } as Trade);
    const mixed = fuel([ask("propellant", 1, 100), ask("propellant", 500, 6_000)]);
    // The order takes the cheapest seller that has all of it, so the tonne at 1 cr is no part of the price.
    expect(readFileSync(resolve(__dirname, "../../../../crates/mush-market/src/buy.rs"), "utf8")).toContain("No one seller here has {amount} {name}");
    expect(mixed).toMatchObject({ verdict: "bunker_now", buyFuelCommand: "+market/buy propellant 60" });
    expect(mixed.advisoryNote).toContain("all 60t (3,600cr)");
    // It asks for no more than one seller has.
    const halves = fuel([ask("propellant", 30, 6_000), ask("propellant", 31, 6_100)]);
    expect(halves).toMatchObject({ verdict: "bunker_now", buyFuelCommand: "+market/buy propellant 31" });
    expect(halves.advisoryNote).toContain("top up 31t (1,891cr, the most that one seller here has)");
    const short = fuel([ask("propellant", 1, 100), ask("propellant", 30, 5_000)], [askQuote("ceres", 4_000, 500)]);
    expect(short).toMatchObject({
      verdict: "part_here", verdictLabel: "Only 31t Here", buyFuelCommand: "+market/buy propellant 30", planCheapestFuelPortCommand: "+ship/plan ceres",
    });
    expect(short.advisoryNote).toBe(
      "Of the 60t missing, only 31t is sold here. One order takes 30t (1,500cr, the most that one seller here has). ceres asks 40cr/t.",
    );
    // A dear price is named first, also where the port is a tonne short of the need.
    for (const onSale of [59, 60]) {
      expect(fuel([ask("propellant", onSale, 12_000)], [askQuote("ceres", 4_000, 500)]), `${onSale}`).toMatchObject({
        verdict: "buy_minimum_only", verdictLabel: "Markup +200% — Buy Min", buyFuelCommand: "+market/buy propellant 20",
      });
    }
    expect(fuel([ask("propellant", 19, 12_000)], [askQuote("ceres", 4_000, 500)]).verdictLabel).toBe("Only 19t Here");
    // One tonne at 1 cr does not fill the tank.
    expect(fuel([ask("propellant", 1, 100)], [askQuote("ceres", 4_000, 500)])).toMatchObject({
      verdict: "part_here", verdictLabel: "Only 1t Here", planCheapestFuelPortCommand: "+ship/plan ceres",
    });
    const stores = buildFuelBunkeringAdvisor({
      venueId: "stickney", asks: [ask("provisions", 1, 100), ask("provisions", 90, 1_000)],
      stowage: { propellantKg: 80_000, propellantMaxKg: 80_000, provisionsCrewDays: 0, provisionsMaxCrewDays: 120 },
    } as Trade);
    expect(stores.buyStoresCommand).toBe("+market/buy provisions 90");
    expect(stores.advisoryNote).toContain("Stores need 120 crew-days (900cr for 90, the most that one seller here has).");
    // Another port's tonne at 1 cr is no cheaper place to fill 60 t.
    expect(fuel([ask("propellant", 500, 6_000)], [askQuote("ceres", 100, 1)])).toMatchObject({ verdict: "bunker_now", fuelFillSavingsMinor: 0 });
    expect(fuel([ask("propellant", 500, 6_000)], [askQuote("ceres", 4_000, 500)])).toMatchObject({ localFuelMarkupPct: 50, fuelFillSavingsMinor: 120_000 });
  });

  it("is not all that a port has, to a player aboard who reads only its bulletin", () => {
    // Stickney has 1 t at 1 cr beside 500 t at 60 cr. The bulletin prices the tonne alone.
    expect(read("src/port/bulletin.rs")).toContain("How much is on offer at `best_ask_minor`");
    const quote = (port: string, price: number, qty: number, total: number) => ({
      venue: port, port_id: port, port_name: port, best_ask_minor: price, best_ask_qty: qty, ask_qty: total, is_current_port: false,
    });
    const aboard = (good: string, price = 100) =>
      ({
        ...decodePortTradeFeed(
          {
            venue: null, port_name: null, aboard_docked_port: "stickney", balance_minor: 100_000, listings: [],
            ship: {
              hull_id: "#77", docked: true, port: "stickney_port",
              stowage: { tank_kg: 20_000, tank_limit_kg: 80_000, stores_days: 60, stores_limit_days: 120, items: [], supplies: [] },
            },
            market_bulletins: { by_good: { [good]: [quote("stickney", price, 1, 501), quote("ceres", 4_000, 500, 500)] } },
          },
          new Map(),
          emptyPortTradeSnapshot(),
        ),
        clearedVenues: ["ceres"],
      }) as Trade;
    const fuel = buildFuelBunkeringAdvisor(aboard("propellant"));
    expect(fuel).toMatchObject({ verdict: "not_read", verdictLabel: "Bulletin: 1t at 1cr/t", buyFuelCommand: null, planCheapestFuelPortCommand: null });
    expect(fuel.advisoryNote).toContain("The bulletin has 1t here at 1cr/t, its best price. What dearer sellers have is not read.");
    // Ceres is cheaper than the best price here, and so than every price here.
    expect(buildFuelBunkeringAdvisor(aboard("propellant", 12_000))).toMatchObject({ verdict: "not_read", planCheapestFuelPortCommand: "+ship/plan ceres" });
    expect(buildFuelBunkeringAdvisor(aboard("provisions")).advisoryNote).toContain("(1cr for 1, all that the bulletin prices here)");

    const orders = parseIndustryOrderLines(["The works here: 4 slots, 1 free.", "  Order 21: fittings x1, booked, short 5 structural_alloys."]);
    const supply = buildSupplyChainBottleneckAdvisor(aboard("structural_alloys"), orders);
    expect(supply.materials[0]).toMatchObject({ coverageLabel: "1t at Bulletin Price, Rest Not Read", localFillQty: 1, actionCommand: null });
    expect(supply.advisoryNote).toContain("(~1cr to buy what is priced here)");
  });

  it("does not price a restock of the magazines, or a works batch beside it", () => {
    // The rotary lacks 8 boxes. One is for sale at 1 cr.
    const bay = parseBayLines(["Escort (#88) stands in a workshop.", "  hull      intact     400/400", "      pdc_rotary  intact  0/4000 rounds"]);
    const ref = (good: string) => GOODS.find((g) => g.id === good)!.reference_major * 100;
    const restock = (...asks: ReturnType<typeof ask>[]) => {
      const plan = buildMunitionsRestockPlan({ venueId: "ceres", asks }, bay);
      return { total: plan.totalEstimatedBuyCostMinor, row: plan.rows.find((row) => row.goodId === "pd_box")! };
    };
    const inputs = [ask("structural_alloys", 9, 40_000), ask("carbon_ore", 9, 5_000), ask("volatiles", 9, 10_000)];
    const beside = restock(ask("pd_box", 1, 100), ...inputs);
    expect(beside.row).toMatchObject({ shortfallUnits: 8, buyShortfallCostMinor: 100 + 7 * ref("pd_box"), worksEstimatedCostMinor: 55_000 });
    expect(beside.total).toBe(100 + 7 * ref("pd_box"));
    // A batch is 24 boxes, and only one of them costs 1 cr.
    expect(beside.row).toMatchObject({ verdict: "ask_fee", verdictLabel: "Quote Works Fee" });
    // The works makes none from inputs that nobody here sells.
    expect(restock(ask("pd_box", 1, 100)).row).toMatchObject({ verdict: "buy_local", worksEstimatedCostMinor: null });
    expect(restock().row).toMatchObject({ verdict: "unquoted", verdictLabel: "Check Works" });
  });

  it("does not price the fuel and the stores that stay with a hull", () => {
    const trade: Trade = {
      venueId: "ceres", hullId: "#77", asks: [ask("propellant", 1, 100)],
      stowage: { propellantKg: 50_000, propellantMaxKg: 80_000, provisionsCrewDays: 30, provisionsMaxCrewDays: 120, cargoLines: [] },
    };
    const value = 100 + 49 * 4_000 + 30 * 1_000;
    const charter = parseCoopStatementLines(["Statement: the Salt Moth (FPC-D-01-01), First Captain program.", "Charter: in force."]);
    expect(buildCoopDormancyAndReleaseGuard(trade, charter)).toMatchObject({
      forfeitValueMinor: value, status: "high_forfeit_exposure", statusLabel: "Forfeit Risk 2,261cr",
    });
    const resale = buildHullResaleReadinessAdvisor(trade);
    expect(resale.fuelAndStoresForfeitMinor).toBe(value);
    expect(resale.advisoryNote).toContain("Include 2,261cr of onboard fuel/stores");
  });

  it("does not say that a good is sold here when its price is from elsewhere", () => {
    const from = "priced from the bulletin and the catalog";
    const plan = (trade: Trade) => buildRecipeProcurementPlan(trade, "fittings", 1)!.soldHere;
    const carbon = ask("carbon_ore", 9, 5_000);
    expect(plan({ venueId: "ceres" })).toBe(`None sold here, ${from}`);
    expect(plan({ venueId: "ceres", asks: [carbon] })).toBe(`Partial local stock, the rest ${from}`);
    expect(plan({ venueId: "ceres", asks: [carbon, ask("structural_alloys", 5, 45_000)] })).toBe("");
    // Aboard, the exchange is not read.
    expect(plan({ portName: "ceres" })).toBe(`Exchange not read, ${from}`);

    // The bay's parts: the works makes one only from inputs that can be had here.
    const cannon = "tacsim.part.weapon.cannon_105";
    const part = (...asks: ReturnType<typeof ask>[]) => buildBayRefitPartsPlan({ venueId: "ceres", asks }).find((row) => row.partId === cannon)!;
    expect(part(ask(cannon, 2, 2_800_000))).toMatchObject({ verdictLabel: "Buy Local", worksEstimatedCostMinor: null });
    expect(part()).toMatchObject({ verdictLabel: "Check Works", worksEstimatedCostMinor: null });
    const inputs = [ask("structural_alloys", 50, 40_000), ask("industrial_parts", 50, 45_000)];
    expect(part(ask(cannon, 2, 2_800_000), ...inputs)).toMatchObject({ verdictLabel: "Quote Works Fee" });
  });

  it("does not count more ore than the best bid takes", () => {
    const trade = {
      marketBulletins: { byGood: { strategic_ore: [bidQuote("stickney", 70_000, 12)], metal_ore: [bidQuote("ceres", 7_000, 240)] } },
    } as unknown as Parameters<typeof resolveWashFamilyOreMarket>[1];
    expect(oreSaleMinor(resolveWashFamilyOreMarket("strategic", trade, null)!, 86)).toBe(12 * 70_000);
    expect(oreSaleMinor(resolveSpectralOreMarket("M-TYPE", trade)!, 86)).toBe(12 * 70_000);
    expect(oreSaleMinor(resolveSpectralOreMarket("M-TYPE", trade)!, 5)).toBe(5 * 70_000);
    // Without a bulletin the price is the posted one, and so is what the house takes.
    const { cap } = postedBid("stickney", "strategic_ore")!;
    expect(cap).toBeLessThan(86);
    expect(oreSaleMinor(resolveSpectralOreMarket("M-TYPE", null)!, 86)).toBe(cap * 70_000);
  });

  it("has no price for a good that no port bids for once a bulletin is read", () => {
    const byGood = { metal_ore: [bidQuote("ceres", 7_000, 240)], structural_alloys: [bidQuote("deimos", 46_000, 9)], metals: [bidQuote("stickney", 28_000, 0)] };
    const trade = {
      venueId: "ceres", clearedVenues: ["stickney", "luna"], marketBulletins: { byGood },
      stowage: holdOf({ strategic_ore: 40, metals: 40, structural_alloys: 40 }),
    } as unknown as Trade & Parameters<typeof resolveWashFamilyOreMarket>[1];
    const mills = buildProcessMillFeedstockAdvisor(trade);
    expect(mills).toMatchObject({ rows: [], topArbitrageRow: null, matchedStowedRow: null, planBestMillCommand: "", statusLabel: "No Mill Bids Now" });
    const sinks = buildExportFaucetDemandSinkAdvisor(trade);
    expect(sinks.rows.map((row) => `${row.portId} ${row.goodSlug}`)).toEqual(["deimos structural_alloys"]);
    expect(sinks.matchedStowedSink!.stowedSinkValueMinor).toBe(9 * 46_000);
    expect(resolveWashFamilyOreMarket("strategic", trade, null)).toBeNull();
    // The player can still pick the ore: it has no price, and it is never the best.
    const wash = compareGroundWashFamilies(["strategic", "metals"], "strategic", trade, null)!;
    expect(wash.options.map((o) => [o.family, o.oreLabel, o.quote?.bestBidMinor ?? null])).toEqual([["strategic", "Strategic Ore", null], ["metals", "Metal Ore", 7_000]]);
    expect(wash).toMatchObject({ active: { family: "strategic" }, best: { family: "metals" }, deltaOverActiveMinor: 7_000 });
    const rock = (goods: object) =>
      getSpectralOreFamilyOptions("M-TYPE", { marketBulletins: { byGood: goods } } as unknown as typeof trade).map((o) => [o.oreSlug, o.bestBidMinor, o.isTopValue]);
    expect(rock(byGood)).toEqual([["metal_ore", 7_000, true], ["strategic_ore", 0, false]]);
    expect(rock({})).toEqual([["metal_ore", 0, false], ["strategic_ore", 0, false]]);
    // Before one is read, the posted bids stand in, each for no more than the house takes.
    const posted = buildProcessMillFeedstockAdvisor({ ...trade, marketBulletins: null });
    expect(posted.rows).toHaveLength(7);
    const cap = postedBid("stickney", "strategic_ore")!.cap;
    expect(posted.rows.find((row) => row.id === "stickney_strategic")!.stowedRevenueMinor).toBe(cap * 70_000);
  });

  it("names the posted bid that pays the most for the load while no bulletin is read", () => {
    // Stickney pays 60 cr for 20 t of carbon ore, and Titan 55 cr for 120 t.
    const market = (tonnes: number) => resolveWashFamilyOreMarket("carbon", null, null, tonnes)!;
    expect(market(100)).toMatchObject({ bestPortLabel: portRef("titan")!.name, bestBidMinor: 5_500 });
    expect(market(20)).toMatchObject({ bestPortLabel: portRef("stickney")!.name, bestBidMinor: 6_000 });
    // Milled, the 100 t are 80 t of feedstock at 380 cr, and not 5,500 cr of raw ore.
    const hold = holdOf({ carbon_ore: 100 }) as unknown as Parameters<typeof evaluateOrbitalOreHoldReturn>[0];
    expect(evaluateOrbitalOreHoldReturn(hold, null)!.refinedUpliftMinor).toBe(80 * 38_000 - 100 * 5_500);
  });
});
