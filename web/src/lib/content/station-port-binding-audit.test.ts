import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import { emptyCatalog } from "./store";
import { extractStationBlueprint } from "./station-layout-editor";
import {
  auditStationPortBindings,
  repairStationPortBindings,
} from "./station-port-binding-audit";

function makeSampleCatalog() {
  const cat = emptyCatalog();
  cat.ports = [
    {
      id: "ceres_port",
      venue: "Ceres Freeport",
      location: "ceres_freeport",
      area: "neighborhood.ceres_freeport",
      gallery: "neighborhood.ceres_freeport.room.c01_berth_gallery",
      rooms: {
        arrivals: "neighborhood.ceres_freeport.room.c03_arrivals",
        exchange: "neighborhood.ceres_freeport.room.c07_exchange",
        spine: "neighborhood.ceres_freeport.room.c15_maintenance",
      },
      orgs: ["freeport_exchange"],
      vendors: ["freeport_exchange", "occator"],
    },
  ];
  return cat;
}

describe("auditStationPortBindings & repairStationPortBindings", () => {
  it("passes cleanly when gallery carries port.dock and all port roles exist and connect", () => {
    const doc: JsonValue = {
      manifest: { id: "neighborhood.ceres_freeport", version: 1, kind: "campaign_seed" },
      entries: {
        "structure.hub": {
          kind: "structure",
          def: { floors: [{ index: 1, name: "Public Deck", z_offset_m: 6, height_m: 4 }] },
        },
        "room.c01_berth_gallery": {
          kind: "room",
          def: {
            name: "Berth Gallery",
            short_desc: "Gallery.",
            desc: "Berth gallery.",
            markers: ["port.dock"],
            surface: { floor: ["structure.hub", 1] },
            footprint: { rect: [[0, 0], [20, 20]] },
          },
        },
        "room.c03_arrivals": {
          kind: "room",
          def: {
            name: "Arrivals",
            short_desc: "Arrivals.",
            desc: "Arrivals.",
            surface: { floor: ["structure.hub", 1] },
            footprint: { rect: [[25, 0], [45, 20]] },
          },
        },
        "room.c07_exchange": {
          kind: "room",
          def: {
            name: "Exchange",
            short_desc: "Exchange.",
            desc: "Exchange.",
            surface: { floor: ["structure.hub", 1] },
            footprint: { rect: [[50, 0], [70, 20]] },
          },
        },
        "room.c15_maintenance": {
          kind: "room",
          def: {
            name: "Maintenance Spine",
            short_desc: "Spine.",
            desc: "Spine.",
            access: "staff",
            surface: { floor: ["structure.hub", 1] },
            footprint: { rect: [[75, 0], [95, 20]] },
          },
        },
        "exit.a": {
          kind: "exit",
          def: { from: "room.c01_berth_gallery", to: "room.c03_arrivals", names: ["In;in", "Out;out"] },
        },
        "exit.b": {
          kind: "exit",
          def: { from: "room.c03_arrivals", to: "room.c07_exchange", names: ["Exchange;x", "Arrivals;w"] },
        },
      },
    };
    const bp = extractStationBlueprint(doc);
    const cat = makeSampleCatalog();
    const rep = auditStationPortBindings(bp, cat);
    expect(rep.matchedPortId).toBe("ceres_port");
    expect(rep.vendorCount).toBe(2);
    expect(rep.errorCount).toBe(0);
    expect(rep.warningCount).toBe(0);
    expect(rep.bindingScore).toBe(100);
    expect(repairStationPortBindings(doc, bp, cat).fixedCount).toBe(0);
  });

  it("flags missing gallery dock marker, missing role room, and repairs both in one click", () => {
    const broken: JsonValue = {
      manifest: { id: "neighborhood.ceres_freeport", version: 1, kind: "campaign_seed" },
      entries: {
        "structure.hub": {
          kind: "structure",
          def: { floors: [{ index: 1, name: "Public Deck", z_offset_m: 6, height_m: 4 }] },
        },
        "room.c01_berth_gallery": {
          kind: "room",
          def: {
            name: "Berth Gallery",
            short_desc: "Gallery.",
            desc: "Berth gallery.",
            surface: { floor: ["structure.hub", 1] },
            footprint: { rect: [[0, 0], [20, 20]] },
          },
        },
        "room.c03_arrivals": {
          kind: "room",
          def: {
            name: "Arrivals",
            short_desc: "Arrivals.",
            desc: "Arrivals.",
            surface: { floor: ["structure.hub", 1] },
            footprint: { rect: [[25, 0], [45, 20]] },
          },
        },
        "exit.a": {
          kind: "exit",
          def: { from: "room.c01_berth_gallery", to: "room.c03_arrivals", names: ["In;in", "Out;out"] },
        },
      },
    };
    const bp = extractStationBlueprint(broken);
    const cat = makeSampleCatalog();
    const before = auditStationPortBindings(bp, cat);
    const codes = new Set(before.findings.map((f) => f.code));
    expect(codes.has("GALLERY_MISSING_DOCK_MARKER")).toBe(true);
    expect(codes.has("MISSING_PORT_ROLE_ROOM")).toBe(true);
    expect(before.missingRoles).toBe(2);

    const { doc: fixed, fixedCount } = repairStationPortBindings(broken, bp, cat);
    expect(fixedCount).toBe(3);

    const afterBp = extractStationBlueprint(fixed);
    const after = auditStationPortBindings(afterBp, cat);
    expect(after.errorCount).toBe(0);
    expect(after.warningCount).toBe(0);
    expect(after.bindingScore).toBe(100);
    expect(after.galleryHasDockMarker).toBe(true);

    // Qualified exit room refs traverse cleanly during port reachability audit
    const qualifiedExitDoc: JsonValue = {
      manifest: { id: "neighborhood.ceres_freeport", version: 1, kind: "neighborhood" },
      entries: {
        "structure.hub": { kind: "structure", def: { floors: [{ index: 1, name: "Public", z_offset_m: 6, height_m: 4 }] } },
        "room.c01_berth_gallery": {
          kind: "room",
          def: { name: "Berth", markers: ["port.dock"], surface: { floor: ["structure.hub", 1] }, footprint: { rect: [[0, 0], [20, 20]] } },
        },
        "room.c03_arrivals": {
          kind: "room",
          def: { name: "Arrivals", surface: { floor: ["structure.hub", 1] }, footprint: { rect: [[20, 0], [40, 20]] } },
        },
        "room.c07_exchange": {
          kind: "room",
          def: { name: "Exchange", surface: { floor: ["structure.hub", 1] }, footprint: { rect: [[40, 0], [60, 20]] } },
        },
        "room.c15_maintenance": {
          kind: "room",
          def: { name: "Spine", access: "staff", surface: { floor: ["structure.hub", 1] }, footprint: { rect: [[60, 0], [80, 20]] } },
        },
        "exit.q1": {
          kind: "exit",
          def: {
            from: "neighborhood.ceres_freeport.room.c01_berth_gallery",
            to: "neighborhood.ceres_freeport.room.c03_arrivals",
            names: ["In;in", "Out;out"],
          },
        },
        "exit.q2": {
          kind: "exit",
          def: {
            from: "neighborhood.ceres_freeport.room.c03_arrivals",
            to: "neighborhood.ceres_freeport.room.c07_exchange",
            names: ["Exchange;x", "Arrivals;w"],
          },
        },
      },
    };
    const qRep = auditStationPortBindings(extractStationBlueprint(qualifiedExitDoc), cat);
    expect(qRep.unreachableRoles).toBe(0);
    expect(qRep.bindingScore).toBe(100);

    // Scaffolding into a 0-room station promotes the first scaffolded room as anchor and wires all roles
    const emptyStation: JsonValue = {
      manifest: { id: "neighborhood.ceres_freeport", version: 1, kind: "neighborhood" },
      entries: {
        "structure.hub": { kind: "structure", def: { floors: [{ index: 1, name: "Public", z_offset_m: 6, height_m: 4 }] } },
      },
    };
    const emptyBp = extractStationBlueprint(emptyStation);
    const { doc: scaffolded, fixedCount: scFixes } = repairStationPortBindings(emptyStation, emptyBp, cat);
    expect(scFixes).toBe(4);
    const afterEmpty = auditStationPortBindings(extractStationBlueprint(scaffolded), cat);
    expect(afterEmpty.errorCount).toBe(0);
    expect(afterEmpty.unreachableRoles).toBe(0);
    expect(afterEmpty.bindingScore).toBe(100);
  });
});
