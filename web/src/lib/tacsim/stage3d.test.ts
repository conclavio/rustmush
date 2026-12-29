// @vitest-environment jsdom
import fs from "node:fs";
import path from "node:path";
import { describe, expect, it, vi } from "vitest";
import * as THREE from "three";
import { TacsimStage3D } from "./stage3d";
import { computePackGeometrySignature, decodeTacsimRoomAmbient, parseNeighborhoodPack, parseShipUnitJson } from "./spatial";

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

const COASTING = [{ kind: "burn", untilIcSecs: 100 }, { kind: "coast", untilIcSecs: 900 }, { kind: "brake", untilIcSecs: 1_000 }] as const;

describe("the outside view of a ship (CL.32)", () => {
  it("lights the drive on a passage, at a departure and by the throttle, and not for a ship that stopped", () => {
    const stage = new TacsimStage3D(document.createElement("canvas"), {
      onSendCommand: () => {},
      onPhysicalLocationChanged: () => {},
      onFocusedPromptChanged: () => {},
      onInteractableTriggered: () => {},
      isUiBlockingInput: () => false,
      createRenderer: makeMockRenderer,
    });
    const intern = stage as unknown as { orbitalPlumeMesh: THREE.Mesh; stepOrbitalTransit(dt: number): void };
    const id = "neighborhood.ceres_freeport";
    const lit = (burning: boolean, departureStartedAtMs: number | null, progress01 = 0): boolean => {
      stage.syncWorldState({
        stationPack: parseNeighborhoodPack(readRepoContent(`atlas/${id}.json`), id),
        shipTemplate: parseShipUnitJson(readRepoContent("units/dray.json"), "tacsim.unit.dray"),
        isAboardShip: true,
        serverStationRoomEntry: null,
        serverShipCompartment: "bridge",
        ambient: decodeTacsimRoomAmbient(null),
        visibleActors: [],
        actorSpeech: {},
        actorComposing: {},
        stowageCargoKg: 0,
        holotankData: null,
        orbitalMode: { active: true, departureStartedAtMs, destination: null, progress01, phases: COASTING, burning },
      });
      intern.stepOrbitalTransit(0.1);
      return intern.orbitalPlumeMesh.visible;
    };
    expect([lit(true, null), lit(false, null), lit(false, Date.now()), lit(false, null)]).toEqual([true, false, true, false]);
    // It is dark while she coasts, and burns again when she brakes.
    expect([lit(true, null, 0.05), lit(true, null, 0.5), lit(true, null, 0.95)]).toEqual([true, false, true]);
    stage.dispose();
  });
});

describe("B-570: a room with a window has a view", () => {
  type Wi = { kind: string; title: string; actionOrKey: string; detailBody?: string; worldPos: THREE.Vector3; meshTargets: THREE.Object3D[] };
  type Intern = {
    stationRoot: THREE.Group;
    interactables: Wi[];
    wallObstacles: THREE.Box3[];
    viewPlanets: THREE.Mesh[];
    atlasToWorld(ax: number, y: number, ay: number): THREE.Vector3;
    onFrame(nowMs: number): void;
  };

  function stand(pack: ReturnType<typeof parseNeighborhoodPack>, room: string) {
    const stage = new TacsimStage3D(document.createElement("canvas"), {
      onSendCommand: () => {},
      onPhysicalLocationChanged: () => {},
      onFocusedPromptChanged: () => {},
      onInteractableTriggered: () => {},
      isUiBlockingInput: () => false,
      createRenderer: () => makeMockRenderer(),
    });
    stage.syncWorldState({
      stationPack: pack,
      shipTemplate: parseShipUnitJson(readRepoContent("units/dray_p.json"), "tacsim.unit.dray_p"),
      isAboardShip: false,
      serverStationRoomEntry: room,
      serverShipCompartment: null,
      roomRevision: 1,
      ambient: decodeTacsimRoomAmbient(null),
      visibleActors: [],
      actorSpeech: {},
      actorComposing: {},
      stowageCargoKg: 0,
      holotankData: null,
    } as unknown as Parameters<TacsimStage3D["syncWorldState"]>[0]);
    return { stage, intern: stage as unknown as Intern };
  }

  /** What a line from inside the room at (ax, ay) to the outside meets first. */
  function firstHit(intern: Intern, from: THREE.Vector3, to: THREE.Vector3): THREE.Mesh | undefined {
    intern.stationRoot.updateMatrixWorld(true);
    const meshes: THREE.Object3D[] = [];
    intern.stationRoot.traverse((o) => {
      const mat = (o as THREE.Mesh).material as THREE.Material | undefined;
      if ((o as THREE.Mesh).isMesh && !mat?.transparent) meshes.push(o);
    });
    const ray = new THREE.Raycaster(from, to.clone().sub(from).normalize());
    return ray.intersectObjects(meshes, false)[0]?.object as THREE.Mesh | undefined;
  }

  it("shows Mars through the two windows of the Yard Observation Gallery and labels the view", () => {
    const pack = parseNeighborhoodPack(readRepoContent("atlas/neighborhood.stickney_yards.json"), "neighborhood.stickney_yards");
    const { stage, intern } = stand(pack, "room.p12_observation");
    const [mars, ...more] = intern.viewPlanets;
    expect(more).toHaveLength(0);

    // From the middle of the room the eye reaches Mars through each window, and rock beside them.
    const eye = intern.atlasToWorld(188.5, 7 + 1.7, 167.5);
    expect(firstHit(intern, eye, intern.atlasToWorld(184, 7 + 3, 180))?.name).toBe("WindowViewPlanet");
    expect(firstHit(intern, eye, intern.atlasToWorld(193, 7 + 3, 180))?.name).toBe("WindowViewPlanet");
    expect(firstHit(intern, eye, intern.atlasToWorld(188.5, 7 + 3, 180))?.name).toBe("");
    const angle = 2 * Math.asin(75 / eye.distanceTo(mars!.position)) * THREE.MathUtils.RAD2DEG;
    expect(angle).toBeGreaterThan(38);
    expect(angle).toBeLessThan(46);
    expect((mars!.material as THREE.MeshStandardMaterial).map).not.toBeNull();
    // Glass stops the player as a wall does.
    const glass = intern.atlasToWorld(184, 8, 180);
    expect(intern.wallObstacles.some((b) => b.containsPoint(glass))).toBe(true);

    // It turns, but slowly.
    const before = mars!.rotation.y;
    vi.stubGlobal("requestAnimationFrame", () => 0);
    intern.onFrame(performance.now() + 50);
    vi.unstubAllGlobals();
    expect(mars!.rotation.y).toBeGreaterThan(before);
    expect(mars!.rotation.y - before).toBeLessThan(0.001);

    // All four details can be looked at. None stands on a console.
    const seen = intern.interactables.filter((wi) => wi.worldPos.z < intern.atlasToWorld(0, 0, 179).z && wi.worldPos.x > intern.atlasToWorld(177, 0, 0).x);
    expect(seen.map((wi) => wi.actionOrKey).sort()).toEqual(["look Guard pad", "look Mars", "look drydocks", "look refinery"]);
    for (const wi of seen) expect(wi.meshTargets.every((m) => (m as THREE.Sprite).isSprite)).toBe(true);
    stage.dispose();
  });

  it("gives the same to a window in any wall of any port, and keeps the berth gallery as it was", () => {
    const doc = JSON.parse(readRepoContent("atlas/neighborhood.voltaire_anchorage.json"));
    const room = Object.entries<{ kind: string; def: { footprint: { rect: number[][] }; surface: unknown; details?: object } }>(doc.entries)
      .find(([id, e]) => e.kind === "room" && !id.includes("berth"))!;
    const [[x0, y0], [, y1]] = room[1].def.footprint.rect as [[number, number], [number, number]];
    doc.entries["feature.window_test"] = {
      kind: "feature",
      def: {
        feature_kind: "window", polyline: [[x0, y0 + 1], [x0, y1 - 1]], room: room[0],
        surface: room[1].def.surface, z_range: [0.8, 3], blocks: { movement: true, sight: false },
      },
    };
    const id = "neighborhood.voltaire_anchorage";
    const plain = stand(parseNeighborhoodPack(readRepoContent("atlas/neighborhood.voltaire_anchorage.json"), id), room[0]);
    expect(plain.intern.viewPlanets).toHaveLength(0);
    const plaques = (i: Intern) => i.interactables.filter((wi) => wi.kind === "plaque" && wi.meshTargets.some((m) => (m as THREE.Mesh).isMesh)).length;
    const details = Object.keys(room[1].def.details ?? {}).length;
    const pack = parseNeighborhoodPack(JSON.stringify(doc), id);
    const { stage, intern } = stand(pack, room[0]);
    expect(intern.viewPlanets).toHaveLength(1);
    // Outside the west wall.
    expect(intern.viewPlanets[0]!.position.x).toBeLessThan(intern.atlasToWorld(x0 - 100, 0, 0).x);
    expect((intern.viewPlanets[0]!.material as THREE.MeshStandardMaterial).map).not.toBeNull();
    // Only the room with the window changes its consoles.
    expect(details).toBeGreaterThan(0);
    expect(plaques(plain.intern) - plaques(intern)).toBeLessThanOrEqual(details);
    expect(plaques(intern)).toBeGreaterThan(0);

    // A pack that arrives later with a window builds the station again.
    const before = parseNeighborhoodPack(readRepoContent("atlas/neighborhood.voltaire_anchorage.json"), id);
    expect(computePackGeometrySignature(pack)).not.toBe(computePackGeometrySignature(before));
    plain.stage.dispose();
    stage.dispose();
  });
});
