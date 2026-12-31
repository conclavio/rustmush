import { describe, expect, it } from "vitest";
import fixture from "../fixtures/trade_twin_parity.json";
import type { StowageSnapshot } from "./spatial";
import {
  computeSaleNetProceeds,
  estimateDestinationCargoNetPnl,
  evaluateCargoRefiningOpportunity,
  evaluateHaulPostReadiness,
  evaluateOrbitalMiningClusters,
  evaluatePersonalListingBookAudit,
  evaluatePersonalPostPricing,
  getOwnedHoldCostBasis,
  resolveGoodReferencePriceMinor,
  resolveImportDutyReferencePriceMinor,
  type GoodItemDef,
  type MarketBulletinSnapshot,
} from "./tradePlans";

function makeStowage(
  cargoLines: StowageSnapshot["cargoLines"],
  charterLocked = false,
  vaultId: number | null = 101,
): StowageSnapshot {
  const totalKg = cargoLines.reduce((s, l) => s + l.massKg, 0);
  return {
    vaultId,
    charterLocked,
    cargoKg: totalKg,
    cargoMaxKg: 100_000,
    cargoL: totalKg,
    cargoMaxL: 120_000,
    propellantKg: 40_000,
    propellantMaxKg: 80_000,
    provisionsCrewDays: 60,
    provisionsMaxCrewDays: 120,
    cargoLines,
    supplyLines: [],
  };
}

describe("Review T-11: Shared Web/Unity Trade Twin Parity Fixtures", () => {
  it("matches .50 midpoint rounding for post pricing, listing audit, and cost basis (B-88, B-79)", () => {
    const f = fixture.rounding_half_up;
    const stowage = makeStowage([
      {
        good: f.good,
        label: "Metals",
        category: "trade",
        unit: "t",
        stowage: "stow.bulk",
        qty: f.hold_qty,
        unitMassKg: 1000,
        unitVolumeL: 400,
        massKg: f.hold_qty * 1000,
        volumeL: f.hold_qty * 400,
        referenceMinor: 20_000,
        note: "",
        avgCostMinor: null,
        avgCostText: null,
        totalCostMinor: null,
        totalCostText: null,
        costSource: "unknown",
      },
    ]);
    const trade = {
      venueId: f.venue,
      asks: [
        {
          listingId: 501,
          side: "ask" as const,
          goodId: f.good,
          itemName: "Metals",
          vendorName: "Ceres House",
          venue: f.venue,
          quantity: 50,
          unit: "t",
          unitPriceMinor: f.best_ask_minor,
          unitPriceText: `${(f.best_ask_minor / 100).toFixed(2)}cr`,
          funded: true,
        },
      ],
      bids: [
        {
          listingId: 502,
          side: "bid" as const,
          goodId: f.good,
          itemName: "Metals",
          vendorName: "Ceres House",
          venue: f.venue,
          quantity: 50,
          unit: "t",
          unitPriceMinor: f.best_bid_minor,
          unitPriceText: `${(f.best_bid_minor / 100).toFixed(2)}cr`,
          funded: true,
        },
      ],
      marketBulletins: null,
    };

    const hint = evaluatePersonalPostPricing(f.good, f.draft_price_cr, trade, stowage);
    expect(hint).not.toBeNull();
    expect(hint!.matchAskCr).toBe(f.expected_match_ask_cr);
    expect(hint!.undercutAskCr).toBe(f.expected_undercut_ask_cr);
    expect(hint!.matchBidCr).toBe(f.expected_match_bid_cr);
    expect(hint!.competitivenessKind).toBe(f.expected_competitiveness_kind);
    expect(hint!.competitivenessText ?? "").not.toMatch(/instant fill/i);
    expect(hint!.competitivenessText ?? "").toMatch(/sell into bid/i);
    expect(hint!.estHoldProceedsMinor).toBe(f.expected_est_hold_proceeds_minor);

    const audit = evaluatePersonalListingBookAudit(
      {
        listingId: f.audit_listing_id,
        side: "ask",
        goodId: f.good,
        unitPriceMinor: Math.round(Number.parseFloat(f.audit_my_price_text) * 100),
        venue: f.venue,
      },
      trade,
    );
    expect(audit).not.toBeNull();
    expect(audit!.statusKind).toBe(f.expected_audit_status_kind);
    expect(audit!.suggestedRepriceCr).toBe(f.expected_audit_suggested_reprice_cr);

    const basisStowage = makeStowage(
      f.cost_basis_lots.map((lot) => ({
        good: f.good,
        label: "Metals",
        category: "trade",
        unit: "t",
        stowage: "stow.bulk",
        qty: lot.qty,
        unitMassKg: 1000,
        unitVolumeL: 400,
        massKg: lot.qty * 1000,
        volumeL: lot.qty * 400,
        referenceMinor: 20_000,
        note: "",
        avgCostMinor: lot.avg_cost_minor,
        avgCostText: `${(lot.avg_cost_minor / 100).toFixed(2)}cr`,
        totalCostMinor: lot.avg_cost_minor * lot.qty,
        totalCostText: `${((lot.avg_cost_minor * lot.qty) / 100).toFixed(2)}cr`,
        costSource: "purchased",
      })),
    );
    const basis = getOwnedHoldCostBasis(basisStowage, f.good);
    expect(basis).not.toBeNull();
    expect(basis!.avgCostMinor).toBe(f.expected_avg_cost_minor);
  });

  it("clamps cost basis to costed tonnes, caps by bid_qty, and deducts Co-op share on chartered holds (B-89, B-80, B-78, B-139)", () => {
    const f = fixture.mixed_cost_basis_and_bid_qty_cap;
    const bulletins: MarketBulletinSnapshot = {
      publishedIcDay: 10,
      publishedIcSecs: 0,
      ageIcHours: 1,
      cadence: "daily",
      byGood: {
        [f.good]: [
          {
            venue: f.dest_port,
            portId: f.dest_port,
            portName: "Stickney Yards",
            bestBidMinor: f.bid_minor,
            bestBidText: `${(f.bid_minor / 100).toFixed(2)}cr`,
            bidQty: f.bid_qty,
            bestAskMinor: null,
            bestAskText: null,
            askQty: 0,
            isCurrentPort: false,
          },
        ],
      },
    };
    const lots: StowageSnapshot["cargoLines"] = [
      {
        good: f.good,
        label: "Metals",
        category: "trade",
        unit: "t",
        stowage: "stow.bulk",
        qty: f.costed_qty,
        unitMassKg: 1000,
        unitVolumeL: 400,
        massKg: f.costed_qty * 1000,
        volumeL: f.costed_qty * 400,
        referenceMinor: f.reference_minor,
        note: "",
        avgCostMinor: f.costed_avg_minor,
        avgCostText: `${(f.costed_avg_minor / 100).toFixed(2)}cr`,
        totalCostMinor: f.costed_avg_minor * f.costed_qty,
        totalCostText: `${((f.costed_avg_minor * f.costed_qty) / 100).toFixed(2)}cr`,
        costSource: "purchased",
      },
      {
        good: f.good,
        label: "Metals",
        category: "trade",
        unit: "t",
        stowage: "stow.bulk",
        qty: f.uncosted_qty,
        unitMassKg: 1000,
        unitVolumeL: 400,
        massKg: f.uncosted_qty * 1000,
        volumeL: f.uncosted_qty * 400,
        referenceMinor: f.reference_minor,
        note: "",
        avgCostMinor: null,
        avgCostText: null,
        totalCostMinor: null,
        totalCostText: null,
        costSource: "unknown",
      },
    ];

    const unchartered = estimateDestinationCargoNetPnl(
      f.dest_port,
      makeStowage(lots, false),
      bulletins,
    );
    expect(unchartered).not.toBeNull();
    expect(unchartered!.payout.estGrossMinor).toBe(f.expected_unchartered.est_gross_minor);
    expect(unchartered!.matchedCostBasisMinor).toBe(f.expected_unchartered.matched_cost_basis_minor);
    expect(unchartered!.netPnlMinor).toBe(f.expected_unchartered.net_pnl_minor);

    const chartered = estimateDestinationCargoNetPnl(
      f.dest_port,
      makeStowage(lots, true),
      bulletins,
    );
    expect(chartered).not.toBeNull();
    expect(chartered!.payout.estGrossMinor).toBe(f.expected_chartered.est_gross_minor);
    expect(chartered!.matchedCostBasisMinor).toBe(f.expected_chartered.matched_cost_basis_minor);
    expect(chartered!.netPnlMinor).toBe(f.expected_chartered.net_pnl_minor);
  });

  it("matches server sale proceeds deductions across all fixture cases (B-78, B-83)", () => {
    for (const c of fixture.sale_proceeds_cases) {
      const res = computeSaleNetProceeds({
        unitPriceMinor: c.unit_price_minor,
        quantity: c.quantity,
        referenceMinor: c.reference_minor,
        charterLocked: c.charter_locked,
        isPersonal: c.is_personal,
        importDutyPermille: c.import_duty_permille,
      });
      expect(res.grossMinor, c.name).toBe(c.expected_gross_minor);
      expect(res.coopShareMinor, c.name).toBe(c.expected_coop_share_minor);
      expect(res.venueCutMinor, c.name).toBe(c.expected_venue_cut_minor);
      expect(res.venueLevyMinor, c.name).toBe(c.expected_venue_levy_minor);
      expect(res.importDutyMinor, c.name).toBe(c.expected_import_duty_minor);
      expect(res.netProceedsMinor, c.name).toBe(c.expected_net_proceeds_minor);
    }
  });

  it("matches exact recipes-v2.json single-input refining ratios and lot sizes (B-81)", () => {
    for (const c of fixture.refining_cases) {
      const opp = evaluateCargoRefiningOpportunity(c.good, c.qty, null);
      if (!c.supported) {
        expect(opp, c.good).toBeNull();
      } else {
        expect(opp, `${c.good} x${c.qty}`).not.toBeNull();
        expect(opp!.outputSlug).toBe(c.output);
        expect(opp!.ratioIn).toBe(c.ratio_in);
        expect(opp!.ratioOut).toBe(c.ratio_out);
        expect(opp!.convertibleInputQty).toBe(c.convertible_in);
        expect(opp!.refinedOutputQty).toBe(c.refined_out);
        expect(opp!.needsMoreForLot).toBe(c.needs_more);
      }
    }
  });

  it("enforces the 20 t Port Locker capacity cap in haul readiness (B-82)", () => {
    for (const c of fixture.haul_locker_cap_cases) {
      const stowage = makeStowage(
        [
          {
            good: "metals",
            label: "Metals",
            category: "trade",
            unit: "t",
            stowage: "stow.bulk",
            qty: c.hold_qty,
            movableQty: c.hold_qty,
            unitMassKg: 1000,
            unitVolumeL: 400,
            massKg: c.hold_qty * 1000,
            volumeL: c.hold_qty * 400,
            referenceMinor: 20_000,
            note: "",
            avgCostMinor: null,
            avgCostText: null,
            totalCostMinor: null,
            totalCostText: null,
            costSource: "unknown",
          },
        ],
        false,
        101,
      );
      const r = evaluateHaulPostReadiness(
        c.haul_qty,
        "metals",
        "stickney",
        500,
        {
          venueId: "ceres",
          hullPort: "ceres",
          creditsMinor: 500_000,
          asks: [],
          bids: [],
          marketBulletins: null,
          locker: {
            open: true,
            venue: "ceres",
            vaultId: 202,
            massKg: c.locker_used_kg,
            massLimitKg: c.locker_limit_kg,
            volumeL: 0,
            volumeLimitL: 40_000,
            rateText: "0.00cr",
            rateMinor: 0,
            arrearsText: "0.00cr",
            arrearsMinor: 0,
            items: [],
          },
        },
        stowage,
      );
      expect(r, c.name).not.toBeNull();
      expect(r!.isReady, c.name).toBe(c.expected_ready);
      expect(r!.blockerKind, c.name).toBe(c.expected_blocker_kind);
      if (c.expected_quick_fix_empty) {
        expect(r!.quickFixCommand, c.name).toBeNull();
      } else {
        expect(r!.quickFixCommand, c.name).toBe(c.expected_quick_fix_command);
      }
    }
  });

  it("matches server proceeds.rs vs import_duty.rs reference price precedence (B-198) and caps cluster payout by bid_qty (B-203)", () => {
    for (const c of fixture.reference_price_precedence_cases) {
      const goodsById = new Map<string, GoodItemDef>([
        [
          c.good,
          {
            id: c.good,
            label: c.good,
            goodClass: "ore",
            ledgerUnit: "t",
            stowage: "stow.ore",
            massKgPerUnit: 1000,
            volumeLPerUnit: 500,
            isConsumable: false,
            referencePriceCr: c.goods_json_ref_cr,
          },
        ],
      ]);
      // A lot of the good is aboard, with the price of the catalog that the feed gives it.
      const lot = c.hold_lot_reference_minor;
      const aboard = lot === null ? null : { cargoLines: [{ good: c.good, label: c.good, referenceMinor: lot }] };
      const coopRef = resolveGoodReferencePriceMinor(c.good, aboard, goodsById);
      const dutyRef = resolveImportDutyReferencePriceMinor(c.good, null, goodsById);
      expect(coopRef, c.name).toBe(c.expected_coop_ref_minor);
      expect(dutyRef, c.name).toBe(c.expected_duty_ref_minor);
      const res = computeSaleNetProceeds({
        unitPriceMinor: c.sale_unit_minor,
        quantity: c.quantity,
        referenceMinor: coopRef,
        dutyReferenceMinor: dutyRef,
        charterLocked: true,
        coopSharePermille: c.pilot_share_permille ?? undefined,
        importDutyPermille: c.import_duty_permille,
      });
      expect(res.coopShareMinor, c.name).toBe(c.expected_coop_share_minor);
      expect(res.importDutyMinor, c.name).toBe(c.expected_import_duty_minor);
    }

    // Review B-203: Cluster dossier caps strategic_ore payout by Stickney's 12t bid_qty.
    const clusters = evaluateOrbitalMiningClusters(
      {
        marketBulletins: {
          publishedIcDay: 10,
          publishedIcSecs: 0,
          ageIcHours: 1,
          cadence: "daily",
          byGood: {
            strategic_ore: [
              {
                venue: "stickney",
                portId: "stickney",
                portName: "Stickney Yards",
                bestBidMinor: 70_000,
                bestBidText: "700.00cr",
                bidQty: 12,
                bestAskMinor: null,
                bestAskText: null,
                askQty: 0,
                isCurrentPort: false,
              },
            ],
          },
        },
      },
      makeStowage([], false),
    );
    const kirkwood = clusters.find((cl) => cl.clusterId === "kirkwood_gap_3_1");
    expect(kirkwood).toBeDefined();
    expect(kirkwood!.freeHoldTonnes).toBe(100);
    expect(kirkwood!.estFullHoldMinor).toBe(70_000 * 12);
  });
});
