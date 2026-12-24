// @vitest-environment jsdom
import fs from "node:fs";
import path from "node:path";
import { describe, expect, it, vi } from "vitest";
import * as THREE from "three";
import { TacsimStage3D } from "./stage3d";
import { decodeTacsimRoomAmbient, parseNeighborhoodPack, parseShipUnitJson } from "./spatial";

function readRepoContent(rel: string): string {
  const full = path.resolve(process.cwd(), "..", "crates", "tacsim", "content", rel);
  return fs.readFileSync(full, "utf8");
}

function makeMockRenderer() {
  return {
    setPixelRatio: () => {},
    setSize: () => {},
    render: () => {},
    dispose: vi.fn(),
    toneMapping: 0 as unknown as THREE.ToneMapping,
    toneMappingExposure: 1,
  };
}

describe("Review B-170 / B-210 / T-24: Stage3D Bridge Holo-Tank and geometry disposal", () => {
  it("classifies hostile/undetected torpedoes as inbound, paints locked neutral as neutral non-threat, and disposes holoTetherGeo/holoPdcRingGeo", () => {
    const ceres = parseNeighborhoodPack(
      readRepoContent("atlas/neighborhood.ceres_freeport.json"),
      "neighborhood.ceres_freeport",
    );
    const drayP = parseShipUnitJson(readRepoContent("units/dray_p.json"), "tacsim.unit.dray_p");
    const canvas = document.createElement("canvas");
    const renderer = makeMockRenderer();
    const stage = new TacsimStage3D(canvas, {
      onSendCommand: () => {},
      onPhysicalLocationChanged: () => {},
      onFocusedPromptChanged: () => {},
      onInteractableTriggered: () => {},
      isUiBlockingInput: () => false,
      createRenderer: () => renderer,
    });

    const intern = stage as unknown as {
      holotankContactsGroup: THREE.Group | null;
      holotankStatusBanner: { lastText: string } | null;
      holoBlipGeo: THREE.BufferGeometry;
      holoTetherGeo: THREE.BufferGeometry;
      holoPdcRingGeo: THREE.BufferGeometry;
    };

    // Enter bridge so holotankContactsGroup is built
    stage.syncWorldState({
      stationPack: ceres,
      shipTemplate: drayP,
      isAboardShip: true,
      serverStationRoomEntry: null,
      serverShipCompartment: "bridge",
      roomRevision: 1,
      ambient: decodeTacsimRoomAmbient(null),
      berthDockedHulls: [],
      berthOwnHullName: "Dray",
      berthOwnHullDockedHere: false,
      visibleActors: [],
      actorSpeech: {},
      actorComposing: {},
      stowageCargoKg: 0,
      holotankLockSolution: "weapons_hot",
      holotankLeadFlightMs: 6000,
      holotankData: {
        range_km: 100,
        pdc_range_km: 15,
        lock: "cust_1",
        contacts: [
          { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0, kind: "ship" },
          // Neutral ship INSIDE PDC envelope with relative velocity — must NOT show [In PDC], weapons_hot tether, or lead pip
          {
            id: "cust_1",
            label: "Customs Cutter",
            kind: "ship",
            relation: "neutral",
            locked: true,
            x_km: 8,
            y_km: 0,
            z_km: 0,
            vx_kms: 0.4,
            vy_kms: 0.1,
            vz_kms: 0,
          },
        ],
        torpedoes: [
          // B-12: Hostile torpedo aimed at wingman 40 km away (distToObs > 1 km) must stay INBOUND threat
          {
            id: "t_wing",
            relation: "hostile",
            x_km: 10,
            y_km: 0,
            z_km: 0,
            target_x_km: 40,
            target_y_km: 0,
            target_z_km: 0,
            tti_s: 9,
          },
          // B-12: Undetected torpedo whose target_pos equals torp pos (far from obs) must stay INBOUND threat
          {
            id: "t_undet",
            x_km: 12,
            y_km: 0,
            z_km: 0,
            target_x_km: 12,
            target_y_km: 0,
            target_z_km: 0,
            tti_s: 14,
          },
          // Friendly outbound torpedo
          {
            id: "t_ally",
            relation: "friendly",
            x_km: 15,
            y_km: 5,
            z_km: 0,
            target_x_km: 60,
            target_y_km: 5,
            target_z_km: 0,
            tti_s: 20,
          },
        ],
      },
    });

    const children = intern.holotankContactsGroup?.children ?? [];
    const tether = children.find((c) => c.userData["holoKind"] === "lock_tether");
    expect(tether).toBeDefined();
    expect(tether?.userData["tetherState"]).toBe("neutral");

    // Neutral lock must suppress ballistic lead pip & [In PDC]
    const leadPip = children.find((c) => c.userData["holoKind"] === "ballistic_lead_pip");
    expect(leadPip).toBeUndefined();
    const statusText = intern.holotankStatusBanner?.lastText ?? "";
    expect(statusText).toContain("Lock Customs Cutter [Neutral]");
    expect(statusText).not.toContain("[In PDC]");

    // 2 inbound threats (t_wing + t_undet) and 1 outbound (t_ally) + PDC alert from t_wing/t_undet inside 15 km
    expect(statusText).toContain("3 Torps (2 In/1 Out)");
    expect(statusText).toContain("[PDC Alert]");

    // B-210: dispose() must dispose holoTetherGeo & holoPdcRingGeo as well as holoBlipGeo
    const blipSpy = vi.spyOn(intern.holoBlipGeo, "dispose");
    const tetherSpy = vi.spyOn(intern.holoTetherGeo, "dispose");
    const pdcSpy = vi.spyOn(intern.holoPdcRingGeo, "dispose");
    stage.dispose();
    expect(blipSpy).toHaveBeenCalledTimes(1);
    expect(tetherSpy).toHaveBeenCalledTimes(1);
    expect(pdcSpy).toHaveBeenCalledTimes(1);
    expect(renderer.dispose).toHaveBeenCalledTimes(1);
  });
});

describe("faults of the scenes that players reported (docs/design/53a)", () => {
  function makeStage() {
    const stage = new TacsimStage3D(document.createElement("canvas"), {
      onSendCommand: () => {},
      onPhysicalLocationChanged: () => {},
      onFocusedPromptChanged: () => {},
      onInteractableTriggered: () => {},
      isUiBlockingInput: () => false,
      createRenderer: makeMockRenderer,
    });
    return stage as unknown as {
      stationRoot: THREE.Group;
      buildStationWorld(pack: ReturnType<typeof parseNeighborhoodPack>, sig: string): void;
      buildOrbitalTransitStage(): void;
      orbitalPlumeMesh: THREE.Mesh<THREE.ConeGeometry, THREE.MeshBasicMaterial>;
      dispose(): void;
    };
  }

  it("ends the walls of a lower room inside the slab of the floor above (B-563)", () => {
    const id = "neighborhood.ceres_freeport";
    const stage = makeStage();
    stage.buildStationWorld(parseNeighborhoodPack(readRepoContent(`atlas/${id}.json`), id), id);
    // A wall is 0.26 m thick. The freight deck, at 0 m, lies wholly under the public deck, at 6 m; the top deck is at 10.5 m.
    const tops = stage.stationRoot.children.flatMap((o) => {
      const box = (o as THREE.Mesh).geometry;
      if (!(box instanceof THREE.BoxGeometry)) return [];
      const { width, height, depth } = box.parameters;
      return height > 1 && (width === 0.26 || depth === 0.26) ? [Number((o.position.y + height / 2).toFixed(3))] : [];
    });
    // Two rooms of the public deck lie under the top deck, and the others keep their full height.
    expect([...new Set(tops)].sort((a, b) => a - b)).toEqual([5.95, 10.45, 10.5, 14]);
    stage.dispose();
  });

  it("fades the drive flame to nothing at its tip (B-567)", () => {
    const stage = makeStage();
    stage.buildOrbitalTransitStage();
    const { geometry, material } = stage.orbitalPlumeMesh;
    expect(material.blending).toBe(THREE.AdditiveBlending);
    const ramp = (material.map as THREE.DataTexture).image.data as Uint8Array;
    expect([...ramp.slice(0, 3)]).toEqual([255, 255, 255]);
    expect([...ramp.slice(-4, -1)]).toEqual([0, 0, 0]);
    // The last row of the map lies at v = 1, and that is the tip.
    const { position, uv } = geometry.attributes as Record<string, THREE.BufferAttribute>;
    for (let i = 0; i < uv!.count; i++) expect(uv!.getY(i) === 1).toBe(position!.getY(i) > 0);
    stage.dispose();
  });
});
