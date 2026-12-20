import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import { extractStationBlueprint, validateStationBlueprint } from "./station-layout-editor";
import {
  analyzeStationDetailReadiness,
  auditStationDetails,
  healStationDetails,
  seedMissingStationDetails,
} from "./station-detail-audit";

const SAMPLE_STATION: JsonValue = {
  manifest: { id: "neighborhood.test_hub", version: 1, kind: "campaign_seed" },
  entries: {
    "structure.hub": {
      kind: "structure",
      def: {
        name: "Test Hub",
        floors: [{ index: 1, name: "Concourse", z_offset_m: 0, height_m: 4 }],
      },
    },
    "room.concourse": {
      kind: "room",
      def: {
        name: "Main Concourse",
        short_desc: "Central concourse",
        desc: "Wide riveted concourse corridor connecting berths and exchange counters.",
        kind: "exchange",
        access: "public",
        structure: "structure.hub",
        floor: 1,
        rect: [0, 0, 20, 20],
        details: {},
      },
    },
    "room.dock": {
      kind: "room",
      def: {
        name: "Berth 1 Airlock",
        short_desc: "Docking lock",
        desc: "Heavy umbilical collar.",
        kind: "docking",
        access: "public",
        structure: "structure.hub",
        floor: 1,
        rect: [20, 0, 40, 20],
        details: {
          seal: "Too short",
        },
      },
    },
    "item.exchange_stall": {
      kind: "item",
      def: {
        name: "Freeport Alloy Counter",
        desc: "Stock manifold",
        room: "room.concourse",
      },
    },
  },
};

describe("station-detail-audit", () => {
  it("flags empty rooms, storefront detail gaps, and short detail stubs, then seeds starter details", () => {
    const bp = extractStationBlueprint(SAMPLE_STATION);
    expect(bp).not.toBeNull();
    const rep = auditStationDetails(bp);
    expect(rep.totalRooms).toBe(2);
    expect(rep.emptyRoomCount).toBe(1);
    expect(rep.coveragePct).toBe(50);
    expect(rep.findings.some((f) => f.code === "EMPTY_ROOM_DETAILS")).toBe(true);
    expect(rep.findings.some((f) => f.code === "STOREFRONT_MISSING_DETAIL")).toBe(true);
    expect(rep.findings.some((f) => f.code === "SHORT_DETAIL_PROSE")).toBe(true);

    const { updated, seededRoomCount, addedDetailCount } = seedMissingStationDetails(
      SAMPLE_STATION,
      bp!,
    );
    expect(seededRoomCount).toBe(1);
    expect(addedDetailCount).toBe(2);

    const after = auditStationDetails(extractStationBlueprint(updated));
    expect(after.emptyRoomCount).toBe(0);
    expect(after.coveragePct).toBe(100);
    expect(after.totalDetails).toBe(3);

    // Canonical mush-atlas markers, byte limits, self-loop/empty exit checks, and blank detail keys
    const invalidAtlas: JsonValue = {
      manifest: { id: "neighborhood.bad_atlas", version: 1, kind: "neighborhood" },
      entries: {
        "structure.hub": { kind: "structure", def: { floors: [{ index: 0, name: "D0", z_offset_m: 0, height_m: 4 }] } },
        "room.a": {
          kind: "room",
          def: {
            name: "Repair Workshop",
            short_desc: "s".repeat(260),
            desc: "Solid hull workshop with spare drives and benches.",
            markers: ["port.dock", "port.dock", "bogus.marker"],
            surface: { floor: ["structure.hub", 0] },
            footprint: { rect: [[0, 0], [20, 20]] },
            details: { "   ": "Blank keyword detail should be flagged." },
          },
        },
        "exit.loop": {
          kind: "exit",
          def: { from: "room.a", to: "room.a", names: [] },
        },
      },
    };
    const badBp = extractStationBlueprint(invalidAtlas)!;
    const layoutIssues = validateStationBlueprint(badBp);
    expect(layoutIssues.some((i) => i.code === "invalid_room_marker")).toBe(true);
    expect(layoutIssues.some((i) => i.code === "duplicate_room_marker")).toBe(true);
    expect(layoutIssues.some((i) => i.code === "short_desc_too_long")).toBe(true);
    expect(layoutIssues.some((i) => i.code === "self_loop_exit")).toBe(true);
    expect(layoutIssues.some((i) => i.code === "empty_exit_names")).toBe(true);
    expect(auditStationDetails(badBp).findings.some((f) => f.code === "EMPTY_DETAIL_KEYWORD")).toBe(true);
  });

  it("drops blank keywords, seeds emptied rooms, clamps multi-byte UTF-8, and heals idempotently", () => {
    const doc: JsonValue = {
      manifest: { id: "neighborhood.utf8_detail", version: 1, kind: "neighborhood" },
      entries: {
        "structure.hub": {
          kind: "structure",
          def: { name: "Hub", floors: [{ index: 0, name: "Deck 0", z_offset_m: 0, height_m: 4 }] },
        },
        "room.only_blank": {
          kind: "room",
          def: {
            name: "Signal Vault",
            kind: "vault",
            short_desc: "",
            desc: "Reinforced chamber.",
            surface: { floor: ["structure.hub", 0] },
            footprint: { rect: [[0, 0], [15, 15]] },
            details: { "   ": "Only had a blank key" },
          },
        },
        "room.utf8_long": {
          kind: "room",
          def: {
            name: "Archive Bay",
            kind: "archive",
            short_desc: "Archive",
            desc: "Deep station archive room.",
            surface: { floor: ["structure.hub", 0] },
            footprint: { rect: [[20, 0], [35, 15]] },
            details: {
              ledger: "é".repeat(4200),
            },
          },
        },
      },
    };
    const bp = extractStationBlueprint(doc)!;
    const before = analyzeStationDetailReadiness(bp);
    expect(before.needsHealing).toBe(true);
    expect(before.overflowDetailCount).toBe(1);
    expect(before.emptyKeywordCount).toBe(1);

    const res = healStationDetails(doc, bp);
    expect(res.healed).toBe(true);
    expect(res.blankKeywordsDropped).toBe(1);
    expect(res.emptyRoomsSeeded).toBe(1);
    expect(res.longDetailsClamped).toBe(1);

    const afterBp = extractStationBlueprint(res.doc)!;
    const after = analyzeStationDetailReadiness(afterBp);
    expect(after.needsHealing).toBe(false);
    expect(after.readinessScore).toBe(100);
    expect(after.readinessGrade).toBe("A");
    const ledger = (
      res.doc as { entries: { "room.utf8_long": { def: { details: { ledger: string } } } } }
    ).entries["room.utf8_long"].def.details.ledger;
    expect(new TextEncoder().encode(ledger).length).toBeLessThanOrEqual(8192);
    expect(ledger.endsWith("...")).toBe(true);

    const second = healStationDetails(res.doc, afterBp);
    expect(second.healed).toBe(false);
    expect(second.doc).toBe(res.doc);
  });
});
