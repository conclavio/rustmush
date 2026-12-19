// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import TacsimMinimap from "./TacsimMinimap.svelte";
import type { AtlasNeighborhoodPack, ShipUnitTemplate } from "$lib/tacsim/spatial";

function makePack(): AtlasNeighborhoodPack {
  return {
    packId: "test_port",
    name: "Test Port",
    floors: new Map([[0, { index: 0, name: "Main", zOffsetM: 0, heightM: 3.5 }]]),
    rooms: new Map([
      [
        "concourse",
        {
          entryId: "concourse",
          name: "Concourse",
          shortDesc: "Hub",
          desc: "Hub",
          floorIndex: 0,
          minX: 0,
          minY: 0,
          maxX: 10,
          maxY: 10,
          lighting: "day",
          details: {},
        },
      ],
    ]),
    exits: [],
    features: [],
    seedNpcs: [],
    seedItems: [],
  };
}

function makeShip(): ShipUnitTemplate {
  return {
    unitId: "dray",
    label: "Phoenix",
    compartments: new Map([
      [
        "bridge",
        {
          id: "bridge",
          name: "Bridge",
          shortDesc: "Helm",
          desc: "Helm",
          localCenter: { x: 0, y: 0, z: 0 },
          localSize: { x: 4, y: 3, z: 4 },
          details: {},
        },
      ],
    ]),
    exits: [],
  };
}

describe("TacsimMinimap Orbital Radar", () => {
  it("renders orbital radar telemetry, zoom controls, vectors, mode toggle, and blip click commands", async () => {
    const onCmd = vi.fn();
    render(TacsimMinimap, {
      props: {
        stationPack: makePack(),
        shipTemplate: makeShip(),
        isAboardShip: true,
        activeRoomEntry: null,
        activeShipCompartment: "bridge",
        orbitalRadarActive: true,
        orbitalLockId: "raider_1",
        orbitalLockFacet: "rear",
        orbitalYawDeg: 45,
        orbitalLeadFlightMs: 6000,
        orbitalHolotank: {
          range_km: 100,
          pdc_range_km: 15,
          contacts: [
            {
              id: "self",
              you: true,
              x_km: 0,
              y_km: 0,
              z_km: 0,
              vx_kms: 0,
              vy_kms: 0.3,
              vz_kms: 0,
              ax_mps2: 14.7,
              ay_mps2: 4.9,
              az_mps2: 0,
            },
            {
              id: "raider_1",
              label: "Corsair",
              relation: "hostile",
              x_km: 10,
              y_km: 20,
              z_km: 8,
              vx_kms: -0.12,
              vy_kms: -0.04,
              locked: true,
            },
            { id: "hulk_1", label: "Dray Wreck", kind: "derelict", relation: "neutral", x_km: -18, y_km: -12, z_km: 0 },
            { id: "ore_9", label: "Silicate", kind: "rock", x_km: -30, y_km: 15, z_km: 0 },
          ],
          torpedoes: [
            {
              id: "torp_in",
              x_km: 9,
              y_km: 0,
              z_km: 0,
              target_x_km: 0,
              target_y_km: 0,
              target_z_km: 0,
              tti_s: 5,
            },
            {
              id: "torp_out",
              x_km: 4,
              y_km: 8,
              z_km: 0,
              target_x_km: 10,
              target_y_km: 20,
              target_z_km: 8,
              tti_s: 12,
            },
          ],
        },
        onCmd,
      },
    });

    // Header shows scale, live hostile tally, outbound & incoming salvo counts + TTI, and PDC alert badge
    const header = document.querySelector(".mm-title");
    expect(header?.textContent).toContain("Orbital Radar (100 km)");
    expect(header?.textContent).toContain("1 Foe");
    expect(header?.textContent).toContain("1 Hulk");
    expect(screen.getByLabelText("orbital radar locked target").textContent).toContain("Lock Corsair");
    expect(header?.textContent).toContain("1 Out T-12s");
    expect(header?.textContent).toContain("1 In T-5s");
    expect(header?.textContent).toContain("1.6G");
    expect(header?.textContent).toContain("[PDC Alert]");

    // SVG renders N/E/S/W compass bezel, own prograde vector, own burn vector, torpedo trajectory vector, and PDC alert ring
    const cardinals = [...document.querySelectorAll(".mm-cardinal")].map((el) => el.textContent);
    expect(cardinals).toEqual(["N", "E", "S", "W"]);
    expect(document.querySelector(".mm-own-vel")).not.toBeNull();
    expect(document.querySelector(".mm-own-accel")).not.toBeNull();
    expect(document.querySelector(".mm-torp-vec")).not.toBeNull();
    expect(document.querySelector(".mm-pdc-ring")?.getAttribute("data-pdc-alert")).toBe("true");
    expect(document.querySelector(".mm-blip-vel")).not.toBeNull();
    // Wave CL: Spinal boresight ±6° aim cone renders (off-bore at yaw 45° vs bearing ~63°)
    const spinalCone = document.querySelector(".mm-spinal-cone");
    expect(spinalCone).not.toBeNull();
    expect(spinalCone?.getAttribute("data-on-bore")).toBe("false");
    // Wave DE: Locked orbital radar blip displays strike-band tag (`[Aft]`)
    expect(document.querySelector(".mm-blip-lbl.locked")?.textContent).toBe("Corsair [Aft]");
    // Wave CR: Non-coplanar contact (z_km: 8) renders above-ecliptic ▲ indicator on orbital radar
    const altTag = document.querySelector('.mm-blip-alt[data-alt="above"]');
    expect(altTag?.textContent).toBe("▲");
    // Wave CY: Concentric range-ring distance scale ticks render and update on zoom
    expect([...document.querySelectorAll(".mm-ring-lbl")].map((el) => el.textContent)).toEqual([
      "33k",
      "67k",
      "100k",
    ]);

    // Zoom in (+ -> 50 km) and back out (− -> 100 km)
    await fireEvent.click(screen.getByRole("button", { name: "Zoom radar in" }));
    await tick();
    expect(document.querySelector(".mm-title")?.textContent).toContain("Orbital Radar (50 km)");
    expect([...document.querySelectorAll(".mm-ring-lbl")].map((el) => el.textContent)).toEqual([
      "17k",
      "33k",
      "50k",
    ]);
    await fireEvent.click(screen.getByRole("button", { name: "Zoom radar out" }));
    await tick();
    expect(document.querySelector(".mm-title")?.textContent).toContain("Orbital Radar (100 km)");

    // Wave FN: Zoom radar buttons disable at min (0.5x) and max (4x) bounds
    const zoomInBtn = screen.getByRole("button", { name: "Zoom radar in" }) as HTMLButtonElement;
    const zoomOutBtn = screen.getByRole("button", { name: "Zoom radar out" }) as HTMLButtonElement;
    expect(zoomInBtn.disabled).toBe(false);
    expect(zoomOutBtn.disabled).toBe(false);
    await fireEvent.click(zoomOutBtn);
    await tick();
    expect(zoomOutBtn.disabled).toBe(true);
    await fireEvent.click(zoomInBtn);
    await fireEvent.click(zoomInBtn);
    await fireEvent.click(zoomInBtn);
    await tick();
    expect(zoomInBtn.disabled).toBe(true);
    expect(zoomOutBtn.disabled).toBe(false);
    await fireEvent.click(zoomOutBtn);
    await fireEvent.click(zoomOutBtn);
    await tick();

    // Clicking hostile contact emits +tac/lock; clicking rock emits +helm/approach
    await fireEvent.click(screen.getByRole("button", { name: "Lock Corsair" }));
    expect(onCmd).toHaveBeenLastCalledWith("+tac/lock raider_1");
    // Wave CU: Ballistic lead pip renders on moving locked contact and slews nose on click
    expect(document.querySelector(".mm-lead-line")).not.toBeNull();
    await fireEvent.click(screen.getByRole("button", { name: "Slew nose to ballistic lead intercept" }));
    expect(onCmd.mock.calls.at(-1)?.[0]).toMatch(/^\+helm\/heading \d+,-?\d+$/);
    await fireEvent.click(screen.getByRole("button", { name: "Approach Silicate" }));
    expect(onCmd).toHaveBeenLastCalledWith("+helm/approach ore_9");

    // Mode toggle switches cleanly between Orbital Radar and Ship Deckplan
    await fireEvent.click(screen.getByRole("button", { name: "Toggle orbital radar and deckplan" }));
    await tick();
    expect(document.querySelector(".mm-title")?.textContent).toContain("Phoenix · Deckplan");
    expect(screen.getByRole("img", { name: "ship interior deckplan" })).toBeTruthy();

    await fireEvent.click(screen.getByRole("button", { name: "Toggle orbital radar and deckplan" }));
    await tick();
    expect(screen.getByRole("img", { name: "orbital tactical radar" })).toBeTruthy();
  });

  it("Wave FV: surfaces [In PDC] on orbital radar locked header and aria states on mode/collapse buttons", async () => {
    render(TacsimMinimap, {
      props: {
        stationPack: makePack(),
        shipTemplate: makeShip(),
        isAboardShip: true,
        activeRoomEntry: null,
        activeShipCompartment: "bridge",
        orbitalRadarActive: true,
        orbitalLockId: "raider_pdc",
        orbitalHolotank: {
          range_km: 100,
          pdc_range_km: 15,
          contacts: [
            { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0 },
            { id: "raider_pdc", label: "Corsair", relation: "hostile", locked: true, x_km: 8, y_km: 6, z_km: 0 },
          ],
        },
        onCmd: vi.fn(),
      },
    });
    await tick();
    expect(screen.getByLabelText("orbital radar locked target").textContent).toContain("Lock Corsair [In PDC]");
    const modeBtn = screen.getByRole("button", { name: "Toggle orbital radar and deckplan" });
    const collapseBtn = screen.getByRole("button", { name: "Collapse minimap" });
    expect(modeBtn.getAttribute("aria-pressed")).toBe("true");
    expect(collapseBtn.getAttribute("aria-expanded")).toBe("true");
    await fireEvent.click(modeBtn);
    await tick();
    expect(modeBtn.getAttribute("aria-pressed")).toBe("false");
  });

  it("Wave GB: suppresses rock approach click when orbitalDryDv is true while keeping ship locks clickable", async () => {
    const onCmd = vi.fn();
    render(TacsimMinimap, {
      props: {
        stationPack: makePack(),
        shipTemplate: makeShip(),
        isAboardShip: true,
        activeRoomEntry: null,
        activeShipCompartment: "bridge",
        orbitalRadarActive: true,
        orbitalDryDv: true,
        orbitalHolotank: {
          range_km: 100,
          contacts: [
            { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0 },
            { id: "raider_gb", label: "Corsair", relation: "hostile", x_km: 12, y_km: 0, z_km: 0 },
          ],
          rocks: [{ id: "ore_gb", label: "Silicate", x_km: -15, y_km: 0, z_km: 0 }],
        },
        onCmd,
      },
    });
    await tick();
    const rockBlip = screen.getByRole("button", { name: "Approach Silicate" });
    expect(rockBlip.getAttribute("aria-disabled")).toBe("true");
    await fireEvent.click(rockBlip);
    expect(onCmd).not.toHaveBeenCalled();

    const shipBlip = screen.getByRole("button", { name: "Lock Corsair" });
    await fireEvent.click(shipBlip);
    expect(onCmd).toHaveBeenCalledWith("+tac/lock raider_gb");
  });

  it("Wave GO: surfaces [0 dV] badge in Orbital Radar header when orbitalDryDv is true", async () => {
    const view = render(TacsimMinimap, {
      props: {
        stationPack: makePack(),
        shipTemplate: makeShip(),
        isAboardShip: true,
        activeRoomEntry: null,
        activeShipCompartment: "bridge",
        orbitalRadarActive: true,
        orbitalDryDv: true,
        orbitalHolotank: {
          range_km: 100,
          contacts: [
            { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0 },
            { id: "raider_go", label: "Corsair", relation: "hostile", x_km: 15, y_km: 0, z_km: 0 },
          ],
          rocks: [{ id: "R9", label: "Silicate", x_km: -12, y_km: 0, z_km: 0 }],
        },
        onCmd: vi.fn(),
      },
    });
    await tick();
    expect(document.querySelector(".mm-title")?.textContent).toContain("[0 dV]");
    expect(document.querySelector('.mm-radar-blip[data-dry-dv="true"]')).not.toBeNull();

    await view.rerender({
      stationPack: makePack(),
      shipTemplate: makeShip(),
      isAboardShip: true,
      activeRoomEntry: null,
      activeShipCompartment: "bridge",
      orbitalRadarActive: true,
      orbitalDryDv: false,
      orbitalHolotank: {
        range_km: 100,
        contacts: [
          { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0 },
          { id: "raider_go", label: "Corsair", relation: "hostile", x_km: 15, y_km: 0, z_km: 0 },
        ],
        rocks: [{ id: "R9", label: "Silicate", x_km: -12, y_km: 0, z_km: 0 }],
      },
      onCmd: vi.fn(),
    });
    await tick();
    expect(document.querySelector(".mm-title")?.textContent).not.toContain("[0 dV]");
  });

  it("Wave HH: Orbital Radar suppresses ballistic lead pip and strike band tag on locked derelict", async () => {
    render(TacsimMinimap, {
      props: {
        stationPack: makePack(),
        shipTemplate: makeShip(),
        isAboardShip: true,
        activeRoomEntry: null,
        activeShipCompartment: "bridge",
        orbitalRadarActive: true,
        orbitalLockId: "hulk_hh",
        orbitalLockFacet: "rear",
        orbitalLeadFlightMs: 5000,
        orbitalHolotank: {
          range_km: 100,
          lock: "hulk_hh",
          contacts: [
            { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0, vx_kms: 0, vy_kms: 0, vz_kms: 0 },
            { id: "hulk_hh", label: "Drifter", kind: "derelict", relation: "neutral", locked: true, x_km: 20, y_km: 0, z_km: 0, vx_kms: 0, vy_kms: 0.4, vz_kms: 0 },
          ],
        },
        onCmd: vi.fn(),
      },
    });
    await tick();
    expect(document.querySelector(".mm-lead-line")).toBeNull();
    expect(document.querySelector(".mm-lead-pip")).toBeNull();
    const lbl = document.querySelector(".mm-blip-lbl.locked")?.textContent ?? "";
    expect(lbl).toContain("Drifter");
    expect(lbl).not.toContain("[REAR]");
  });

  it("Wave HO: Orbital Radar suppresses spinal cone on-bore highlight and tags header [Hulk]/[Ally] on non-threat locks", async () => {
    const view = render(TacsimMinimap, {
      props: {
        stationPack: makePack(),
        shipTemplate: makeShip(),
        isAboardShip: true,
        activeRoomEntry: null,
        activeShipCompartment: "bridge",
        orbitalRadarActive: true,
        orbitalYawDeg: 0,
        orbitalLockId: "hulk_ho",
        orbitalHolotank: {
          range_km: 100,
          lock: "hulk_ho",
          contacts: [
            { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0 },
            { id: "hulk_ho", label: "Drifter", kind: "derelict", relation: "hostile", locked: true, x_km: 20, y_km: 0, z_km: 0 },
          ],
        },
        onCmd: vi.fn(),
      },
    });
    await tick();
    expect(document.querySelector(".mm-spinal-cone")?.getAttribute("data-on-bore")).toBe("false");
    expect(screen.getByLabelText("orbital radar locked target").textContent).toContain("Lock Drifter [Hulk]");

    await view.rerender({
      stationPack: makePack(),
      shipTemplate: makeShip(),
      isAboardShip: true,
      activeRoomEntry: null,
      activeShipCompartment: "bridge",
      orbitalRadarActive: true,
      orbitalYawDeg: 0,
      orbitalLockId: "ally_ho",
      orbitalHolotank: {
        range_km: 100,
        lock: "ally_ho",
        contacts: [
          { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0 },
          { id: "ally_ho", label: "Escort", kind: "ship", relation: "friendly", locked: true, x_km: 20, y_km: 0, z_km: 0 },
        ],
      },
      onCmd: vi.fn(),
    });
    await tick();
    expect(document.querySelector(".mm-spinal-cone")?.getAttribute("data-on-bore")).toBe("false");
    expect(screen.getByLabelText("orbital radar locked target").textContent).toContain("Lock Escort [Ally]");
  });

  it("Wave HX: Orbital Radar tags lock line, lock ring, and header with derelict/friendly data-kind for non-threat styling", async () => {
    const view = render(TacsimMinimap, {
      props: {
        stationPack: makePack(),
        shipTemplate: makeShip(),
        isAboardShip: true,
        activeRoomEntry: null,
        activeShipCompartment: "bridge",
        orbitalRadarActive: true,
        orbitalLockId: "hulk_hx",
        orbitalHolotank: {
          range_km: 100,
          lock: "hulk_hx",
          contacts: [
            { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0 },
            { id: "hulk_hx", label: "Drifter", kind: "derelict", relation: "hostile", locked: true, x_km: 20, y_km: 0, z_km: 0 },
          ],
        },
        onCmd: vi.fn(),
      },
    });
    await tick();
    expect(document.querySelector(".mm-lock-line")?.getAttribute("data-kind")).toBe("derelict");
    expect(document.querySelector(".mm-blip-lock")?.getAttribute("data-kind")).toBe("derelict");
    expect(screen.getByLabelText("orbital radar locked target").getAttribute("data-lock-kind")).toBe("derelict");

    await view.rerender({
      stationPack: makePack(),
      shipTemplate: makeShip(),
      isAboardShip: true,
      activeRoomEntry: null,
      activeShipCompartment: "bridge",
      orbitalRadarActive: true,
      orbitalLockId: "ally_hx",
      orbitalHolotank: {
        range_km: 100,
        lock: "ally_hx",
        contacts: [
          { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0 },
          { id: "ally_hx", label: "Escort", kind: "ship", relation: "friendly", locked: true, x_km: 20, y_km: 0, z_km: 0 },
        ],
      },
      onCmd: vi.fn(),
    });
    await tick();
    expect(document.querySelector(".mm-lock-line")?.getAttribute("data-kind")).toBe("friendly");
    expect(document.querySelector(".mm-blip-lock")?.getAttribute("data-kind")).toBe("friendly");
    expect(screen.getByLabelText("orbital radar locked target").getAttribute("data-lock-kind")).toBe("friendly");
  });

  it("Wave IM: active 6-DOF docking disables Orbital Radar blip and ballistic lead-pip clicks", async () => {
    const onCmd = vi.fn();
    const baseProps = {
      stationPack: makePack(),
      shipTemplate: makeShip(),
      isAboardShip: true,
      activeRoomEntry: null,
      activeShipCompartment: "bridge",
      orbitalRadarActive: true,
      orbitalLockId: "raider_im",
      orbitalLeadFlightMs: 5000,
      orbitalHolotank: {
        range_km: 100,
        lock: "raider_im",
        contacts: [
          { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0, vx_kms: 0, vy_kms: 0, vz_kms: 0 },
          { id: "raider_im", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 20, y_km: 0, z_km: 0, vx_kms: 0, vy_kms: 0.5, vz_kms: 0 },
        ],
      },
      onCmd,
    };

    const view = render(TacsimMinimap, { props: { ...baseProps, orbitalDockingActive: true } });
    await tick();

    const blip = screen.getByRole("button", { name: "Lock Corsair" });
    const leadPip = screen.getByRole("button", { name: "Slew nose to ballistic lead intercept" });
    expect(blip.getAttribute("aria-disabled")).toBe("true");
    expect(leadPip.getAttribute("aria-disabled")).toBe("true");

    await fireEvent.click(blip);
    await fireEvent.click(leadPip);
    await fireEvent.keyDown(blip, { key: "Enter" });
    await fireEvent.keyDown(leadPip, { key: "Enter" });
    expect(onCmd).not.toHaveBeenCalled();

    await view.rerender({ ...baseProps, orbitalDockingActive: false });
    await tick();
    await fireEvent.click(screen.getByRole("button", { name: "Lock Corsair" }));
    expect(onCmd).toHaveBeenCalledWith("+tac/lock raider_im");
    await fireEvent.click(screen.getByRole("button", { name: "Slew nose to ballistic lead intercept" }));
    expect(onCmd.mock.calls.some((c) => typeof c[0] === "string" && c[0].startsWith("+helm/heading "))).toBe(true);
  });

  it("Wave IY: Orbital Radar surfaces [Docking] header cue during 6-DOF approach and tags locked rocks [Rock] without strike band", async () => {
    render(TacsimMinimap, {
      props: {
        stationPack: makePack(),
        shipTemplate: makeShip(),
        isAboardShip: true,
        activeRoomEntry: null,
        activeShipCompartment: "bridge",
        orbitalRadarActive: true,
        orbitalDockingActive: true,
        orbitalLockId: "rock_iy",
        orbitalLockFacet: "rear",
        orbitalHolotank: {
          range_km: 100,
          pdc_range_km: 20,
          lock: "rock_iy",
          contacts: [
            { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0 },
            { id: "rock_iy", label: "Vein Alpha", kind: "rock", locked: true, x_km: 6, y_km: 0, z_km: 0 },
          ],
        },
        onCmd: vi.fn(),
      },
    });
    await tick();
    expect(document.querySelector(".mm-title")?.textContent).toContain("[Docking]");
    expect(screen.getByLabelText("orbital radar locked target").textContent).toContain("Lock Vein Alpha [Rock]");
    expect(screen.getByLabelText("orbital radar locked target").textContent).not.toContain("[In PDC]");
    expect(document.querySelector(".mm-blip-lbl.locked")?.textContent).toBe("Vein Alpha");
  });

  it("Wave JE: Orbital Radar tooltips explain docking lockouts and 0 dV rock blocks on blips and ballistic lead pip", async () => {
    const baseProps = {
      stationPack: makePack(),
      shipTemplate: makeShip(),
      isAboardShip: true,
      activeRoomEntry: null,
      activeShipCompartment: "bridge",
      orbitalRadarActive: true,
      orbitalLockId: "raider_je",
      orbitalLeadFlightMs: 5000,
      orbitalHolotank: {
        range_km: 100,
        lock: "raider_je",
        contacts: [
          { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0, vx_kms: 0, vy_kms: 0, vz_kms: 0 },
          { id: "raider_je", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 20, y_km: 0, z_km: 0, vx_kms: 0, vy_kms: 0.5, vz_kms: 0 },
        ],
        rocks: [{ id: "ore_je", label: "Silicate", x_km: -12, y_km: 0, z_km: 0 }],
      },
      onCmd: vi.fn(),
    };

    const view = render(TacsimMinimap, { props: { ...baseProps, orbitalDockingActive: true, orbitalDryDv: false } });
    await tick();
    expect(screen.getByRole("button", { name: "Lock Corsair" }).querySelector("title")?.textContent).toBe(
      "6-DOF docking approach active — abort dock first",
    );
    expect(
      screen.getByRole("button", { name: "Slew nose to ballistic lead intercept" }).querySelector("title")?.textContent,
    ).toBe("6-DOF docking approach active — abort dock first");

    await view.rerender({ ...baseProps, orbitalDockingActive: false, orbitalDryDv: true });
    await tick();
    expect(screen.getByRole("button", { name: "Approach Silicate" }).querySelector("title")?.textContent).toBe(
      "Out of propellant (0 m/s dV)",
    );
    expect(screen.getByRole("button", { name: "Lock Corsair" }).querySelector("title")?.textContent).toBe(
      "+tac/lock raider_je",
    );
  });

  it("Wave JL: live orbitalLockId overrides stale holotank locked:true without double-locking, and Deck up/down disable at floor bounds", async () => {
    // 1. Live orbitalLockId (hulk_jl) overrides stale locked:true on raider_jl
    const radar = render(TacsimMinimap, {
      props: {
        stationPack: makePack(),
        shipTemplate: makeShip(),
        isAboardShip: true,
        activeRoomEntry: null,
        activeShipCompartment: "bridge",
        orbitalRadarActive: true,
        orbitalYawDeg: 0,
        orbitalLockId: "hulk_jl",
        orbitalLeadFlightMs: 5000,
        orbitalHolotank: {
          range_km: 100,
          pdc_range_km: 15,
          contacts: [
            { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0, vx_kms: 0, vy_kms: 0, vz_kms: 0 },
            { id: "raider_jl", label: "Corsair", relation: "hostile", locked: true, x_km: 10, y_km: 0, z_km: 0, vx_kms: 0, vy_kms: 0.5, vz_kms: 0 },
            { id: "hulk_jl", label: "Drifter", kind: "derelict", relation: "neutral", x_km: -14, y_km: 8, z_km: 0 },
          ],
        },
        onCmd: vi.fn(),
      },
    });
    await tick();
    expect(document.querySelectorAll(".mm-blip-lock")).toHaveLength(1);
    expect(screen.getByLabelText("orbital radar locked target").textContent).toContain("Lock Drifter [Hulk]");
    expect(screen.getByLabelText("orbital radar locked target").textContent).not.toContain("[In PDC]");
    expect(document.querySelector(".mm-spinal-cone")?.getAttribute("data-on-bore")).toBe("false");
    expect(document.querySelector(".mm-lead-pip")).toBeNull();
    radar.unmount();

    // 2. Multi-deck station minimap disables Deck down on lowest deck and Deck up on highest deck
    const multiPack = makePack();
    multiPack.floors.set(1, { index: 1, name: "Upper", zOffsetM: 3.5, heightM: 3.5 });
    multiPack.rooms.set("upper_hub", {
      entryId: "upper_hub",
      name: "Upper Hub",
      shortDesc: "Upper",
      desc: "Upper",
      floorIndex: 1,
      minX: 0,
      minY: 0,
      maxX: 10,
      maxY: 10,
      lighting: "day",
      details: {},
    });
    const st = render(TacsimMinimap, {
      props: {
        stationPack: multiPack,
        shipTemplate: makeShip(),
        isAboardShip: false,
        activeRoomEntry: "concourse",
        activeShipCompartment: null,
        onCmd: vi.fn(),
      },
    });
    await tick();
    const deckUp = screen.getByRole("button", { name: "Deck up" }) as HTMLButtonElement;
    const deckDown = screen.getByRole("button", { name: "Deck down" }) as HTMLButtonElement;
    expect(deckDown.disabled).toBe(true);
    expect(deckUp.disabled).toBe(false);
    await fireEvent.click(deckUp);
    await tick();
    expect(deckUp.disabled).toBe(true);
    expect(deckDown.disabled).toBe(false);
    st.unmount();
  });

  it("Wave JQ: wrecked ship hull tags Orbital Radar [Wreck], suppresses In PDC/on-bore/lead pip, and blocks blip clicks", async () => {
    const onCmd = vi.fn();
    const baseProps = {
      stationPack: makePack(),
      shipTemplate: makeShip(),
      isAboardShip: true,
      activeRoomEntry: null,
      activeShipCompartment: "bridge",
      orbitalRadarActive: true,
      orbitalYawDeg: 0,
      orbitalLockId: "raider_jq",
      orbitalLeadFlightMs: 5000,
      orbitalHolotank: {
        range_km: 100,
        pdc_range_km: 15,
        lock: "raider_jq",
        contacts: [
          { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0, vx_kms: 0, vy_kms: 0, vz_kms: 0 },
          { id: "raider_jq", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 10, y_km: 0, z_km: 0, vx_kms: 0, vy_kms: 0.5, vz_kms: 0 },
        ],
      },
      onCmd,
    };

    const view = render(TacsimMinimap, { props: { ...baseProps, orbitalHullWrecked: true } });
    await tick();

    expect(document.querySelector(".mm-wreck-alert")?.textContent).toBe("[Wreck]");
    expect(screen.getByLabelText("orbital radar locked target").textContent).not.toContain("[In PDC]");
    expect(document.querySelector(".mm-spinal-cone")?.getAttribute("data-on-bore")).toBe("false");
    expect(document.querySelector(".mm-lead-pip")).toBeNull();

    const blip = screen.getByRole("button", { name: "Lock Corsair" });
    expect(blip.getAttribute("aria-disabled")).toBe("true");
    expect(blip.getAttribute("data-wrecked")).toBe("true");
    await fireEvent.click(blip);
    await fireEvent.keyDown(blip, { key: "Enter" });
    expect(onCmd).not.toHaveBeenCalled();

    // Recovering hull restores [In PDC], spinal on-bore, lead pip, and blip clicks
    await view.rerender({ ...baseProps, orbitalHullWrecked: false });
    await tick();
    expect(document.querySelector(".mm-wreck-alert")).toBeNull();
    expect(screen.getByLabelText("orbital radar locked target").textContent).toContain("[In PDC]");
    expect(document.querySelector(".mm-spinal-cone")?.getAttribute("data-on-bore")).toBe("true");
    expect(document.querySelector(".mm-lead-pip")).not.toBeNull();
    await fireEvent.click(screen.getByRole("button", { name: "Lock Corsair" }));
    expect(onCmd).toHaveBeenCalledWith("+tac/lock raider_jq");
  });

  it("Wave KH: Orbital Radar suppresses PDC Alert & lock sightline on wreck, tags deckplan [Docking]/[Wreck], and blocks ship deckplan clicks while docking", async () => {
    const onCmd = vi.fn();
    const shipTwo = makeShip();
    shipTwo.compartments.set("engineering", {
      id: "engineering",
      name: "Engineering",
      shortDesc: "Drive Bay",
      desc: "Drive Bay",
      localCenter: { x: 0, y: 0, z: -8 },
      localSize: { x: 4, y: 3, z: 4 },
      details: {},
    });
    shipTwo.exits.push({
      from: "bridge",
      to: "engineering",
      forwardLabel: "Aft",
      forwardCommand: "aft",
      reverseLabel: "Fore",
      reverseCommand: "fore",
    });
    const baseProps = {
      stationPack: makePack(),
      shipTemplate: shipTwo,
      isAboardShip: true,
      activeRoomEntry: null,
      activeShipCompartment: "bridge",
      orbitalRadarActive: true,
      orbitalYawDeg: 0,
      orbitalLockId: "raider_kh",
      orbitalHolotank: {
        range_km: 100,
        pdc_range_km: 15,
        lock: "raider_kh",
        contacts: [
          { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0 },
          { id: "raider_kh", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 10, y_km: 0, z_km: 0 },
        ],
        torpedoes: [
          { id: "torp_kh", relation: "hostile", x_km: 8, y_km: 0, z_km: 0, tti_s: 12 },
        ],
      },
      onCmd,
    };

    // 1. Healthy baseline: PDC Alert, lock sightline, and spinal on-bore active
    const view = render(TacsimMinimap, { props: { ...baseProps, orbitalHullWrecked: false, orbitalDockingActive: false } });
    await tick();
    expect(document.querySelector(".mm-pdc-alert")?.textContent).toBe("[PDC Alert]");
    expect(document.querySelector(".mm-pdc-ring")?.getAttribute("data-pdc-alert")).toBe("true");
    expect(document.querySelector(".mm-lock-line")).not.toBeNull();
    expect(document.querySelector(".mm-spinal-cone")?.getAttribute("data-on-bore")).toBe("true");

    // 2. Wrecked hull suppresses [PDC Alert], red PDC alert ring, and lock sightline
    await view.rerender({ ...baseProps, orbitalHullWrecked: true, orbitalDockingActive: false });
    await tick();
    expect(document.querySelector(".mm-pdc-alert")).toBeNull();
    expect(document.querySelector(".mm-pdc-ring")?.getAttribute("data-pdc-alert")).toBe("false");
    expect(document.querySelector(".mm-lock-line")).toBeNull();

    // 3. Active docking tags Ship Deckplan [Docking] and blocks ship deckplan compartment clicks
    await view.rerender({ ...baseProps, orbitalRadarActive: false, orbitalHullWrecked: false, orbitalDockingActive: true });
    await tick();
    expect(document.querySelector(".mm-title")?.textContent).toContain("[Docking]");
    const engComp = screen.getByRole("button", { name: "Move to Engineering" });
    expect(engComp.getAttribute("aria-disabled")).toBe("true");
    expect(engComp.querySelector("title")?.textContent).toContain("6-DOF docking approach active");
    await fireEvent.click(engComp);
    await fireEvent.keyDown(engComp, { key: "Enter" });
    expect(onCmd).not.toHaveBeenCalled();

    // 4. Clearing docking re-enables deckplan compartment click, and wrecked ship tags Ship Deckplan [Wreck]
    await view.rerender({ ...baseProps, orbitalRadarActive: false, orbitalHullWrecked: true, orbitalDockingActive: false });
    await tick();
    expect(document.querySelector(".mm-title")?.textContent).toContain("[Wreck]");
    await fireEvent.click(screen.getByRole("button", { name: "Move to Engineering" }));
    expect(onCmd).toHaveBeenCalledWith("goto aft");
  });

  it("Wave KV: suppresses Orbital Radar strike-band/In PDC/on-bore during docking, own burn G-load/vector on wreck, and deckplan quest beacon while docking", async () => {
    const shipTwo = makeShip();
    shipTwo.compartments.set("airlock", {
      id: "airlock",
      name: "Airlock",
      shortDesc: "Lock",
      desc: "Lock",
      localCenter: { x: 4, y: 0, z: 0 },
      localSize: { x: 3, y: 3, z: 3 },
      details: {},
    });
    const baseProps = {
      stationPack: makePack(),
      shipTemplate: shipTwo,
      isAboardShip: true,
      activeRoomEntry: null,
      activeShipCompartment: "bridge",
      questShipCompartment: "airlock",
      orbitalRadarActive: true,
      orbitalYawDeg: 0,
      orbitalLockId: "raider_kv",
      orbitalLockFacet: "rear",
      orbitalHolotank: {
        range_km: 100,
        pdc_range_km: 18,
        lock: "raider_kv",
        contacts: [
          {
            id: "self",
            you: true,
            x_km: 0,
            y_km: 0,
            z_km: 0,
            ax_mps2: 14.7,
            ay_mps2: 0,
            az_mps2: 0,
          },
          {
            id: "raider_kv",
            label: "Corsair",
            kind: "ship",
            relation: "hostile",
            locked: true,
            x_km: 10,
            y_km: 0,
            z_km: 0,
          },
        ],
      },
      onCmd: vi.fn(),
    };

    // 1. Healthy baseline shows [In PDC], spinal on-bore, strike-band [Aft], burn G-load & accel vector
    const view = render(TacsimMinimap, {
      props: { ...baseProps, orbitalDockingActive: false, orbitalHullWrecked: false },
    });
    await tick();
    expect(screen.getByLabelText("orbital radar locked target").textContent).toContain("[In PDC]");
    expect(document.querySelector(".mm-spinal-cone")?.getAttribute("data-on-bore")).toBe("true");
    expect(document.querySelector(".mm-blip-lbl.locked")?.textContent).toContain("[Aft]");
    expect(document.querySelector(".mm-burn-hdr")).not.toBeNull();
    expect(document.querySelector(".mm-own-accel")).not.toBeNull();

    // 2. Active 6-DOF docking suppresses [In PDC], spinal on-bore, and strike-band [Aft]
    await view.rerender({ ...baseProps, orbitalDockingActive: true, orbitalHullWrecked: false });
    await tick();
    expect(screen.getByLabelText("orbital radar locked target").textContent).not.toContain("[In PDC]");
    expect(document.querySelector(".mm-spinal-cone")?.getAttribute("data-on-bore")).toBe("false");
    expect(document.querySelector(".mm-blip-lbl.locked")?.textContent).not.toContain("[Aft]");

    // 3. Ship Deckplan suppresses walkable quest compartment beacon during active 6-DOF docking
    await view.rerender({
      ...baseProps,
      orbitalRadarActive: false,
      orbitalDockingActive: true,
      orbitalHullWrecked: false,
    });
    await tick();
    expect(document.querySelector(".mm-quest-dot")).toBeNull();

    // 4. Wrecked ship suppresses own burn G-load, burn vector, and strike-band [Aft] on Orbital Radar
    await view.rerender({
      ...baseProps,
      orbitalRadarActive: true,
      orbitalDockingActive: false,
      orbitalHullWrecked: true,
    });
    await tick();
    expect(document.querySelector(".mm-burn-hdr")).toBeNull();
    expect(document.querySelector(".mm-own-accel")).toBeNull();
    expect(document.querySelector(".mm-blip-lbl.locked")?.textContent).not.toContain("[Aft]");
  });

  it("Wave LF: suppresses [PDC Alert] badge and red PDC ring during active 6-DOF docking", async () => {
    const baseProps = {
      stationPack: makePack(),
      shipTemplate: makeShip(),
      isAboardShip: true,
      activeRoomEntry: null,
      activeShipCompartment: "bridge",
      orbitalRadarActive: true,
      orbitalLockId: "raider_lf",
      orbitalLockFacet: "rear",
      orbitalHolotank: {
        range_km: 40,
        pdc_range_km: 15,
        contacts: [
          { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0 },
          { id: "raider_lf", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 8, y_km: 0, z_km: 0 },
          { id: "torp_lf", label: "Torp-1", kind: "torpedo", relation: "hostile", incoming: true, x_km: 6, y_km: 0, z_km: 0, tti_s: 5 },
        ],
      },
      onCmd: vi.fn(),
    };

    const view = render(TacsimMinimap, { props: { ...baseProps, orbitalDockingActive: false, orbitalHullWrecked: false } });
    await tick();
    expect(document.querySelector(".mm-pdc-alert")?.textContent).toContain("[PDC Alert]");
    expect(document.querySelector(".mm-pdc-ring")?.getAttribute("data-pdc-alert")).toBe("true");

    await view.rerender({ ...baseProps, orbitalDockingActive: true, orbitalHullWrecked: false });
    await tick();
    expect(document.querySelector(".mm-pdc-alert")).toBeNull();
    expect(document.querySelector(".mm-pdc-ring")?.getAttribute("data-pdc-alert")).toBe("false");
  });

  it("Wave LJ: Orbital Radar suppresses locked target reticle ring (.mm-blip-lock) when ship hull is wrecked", async () => {
    const baseProps = {
      stationPack: makePack(),
      shipTemplate: makeShip(),
      isAboardShip: true,
      activeRoomEntry: null,
      activeShipCompartment: "bridge",
      orbitalRadarActive: true,
      orbitalLockId: "raider_lj",
      orbitalLockFacet: "rear",
      orbitalHolotank: {
        range_km: 40,
        pdc_range_km: 15,
        contacts: [
          { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0 },
          { id: "raider_lj", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 8, y_km: 0, z_km: 0 },
        ],
      },
      onCmd: vi.fn(),
    };

    const view = render(TacsimMinimap, { props: { ...baseProps, orbitalHullWrecked: false } });
    await tick();
    expect(document.querySelector(".mm-blip-lock")).not.toBeNull();

    await view.rerender({ ...baseProps, orbitalHullWrecked: true });
    await tick();
    expect(document.querySelector(".mm-blip-lock")).toBeNull();
  });

  it("Wave LQ: Orbital Radar suppresses burn G-load, acceleration vector, lock tether, and lock ring during active 6-DOF docking", async () => {
    const baseProps = {
      stationPack: makePack(),
      shipTemplate: makeShip(),
      isAboardShip: true,
      activeRoomEntry: null,
      activeShipCompartment: "bridge",
      orbitalRadarActive: true,
      orbitalLockId: "raider_lq",
      orbitalLockFacet: "rear",
      orbitalHolotank: {
        range_km: 50,
        pdc_range_km: 15,
        contacts: [
          { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0, ax_mps2: 18, ay_mps2: 0, az_mps2: 0 },
          { id: "raider_lq", label: "Corsair", kind: "ship", relation: "hostile", locked: true, x_km: 8, y_km: 0, z_km: 0 },
        ],
      },
      onCmd: vi.fn(),
    };

    const view = render(TacsimMinimap, { props: { ...baseProps, orbitalDockingActive: false } });
    await tick();
    expect(document.querySelector(".mm-burn-hdr")).not.toBeNull();
    expect(document.querySelector(".mm-own-accel")).not.toBeNull();
    expect(document.querySelector(".mm-lock-line")).not.toBeNull();
    expect(document.querySelector(".mm-blip-lock")).not.toBeNull();

    await view.rerender({ ...baseProps, orbitalDockingActive: true });
    await tick();
    expect(document.querySelector(".mm-burn-hdr")).toBeNull();
    expect(document.querySelector(".mm-own-accel")).toBeNull();
    expect(document.querySelector(".mm-lock-line")).toBeNull();
    expect(document.querySelector(".mm-blip-lock")).toBeNull();
  });

  it("Review PR4 (B-47, B-48, B-49): torpedo dot ignores clicks, sub-10km rings show decimals (2.7k/5.3k/8k), clamped contacts show rim marker, and auto-radar resets across transitions", async () => {
    const baseProps = {
      stationPack: makePack(),
      shipTemplate: makeShip(),
      isAboardShip: true,
      activeRoomEntry: null,
      activeShipCompartment: "bridge",
      orbitalRadarActive: true,
      orbitalHolotank: {
        range_km: 8,
        contacts: [
          { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
          { id: "A", name: "Rock A", kind: "rock", x_km: 3, y_km: 0, z_km: 0 },
          { id: "far_1", label: "Far Raider", kind: "ship", relation: "hostile", x_km: 24, y_km: 0, z_km: 0 },
        ],
        torpedoes: [
          { id: "t_1", relation: "hostile", x_km: 3, y_km: 0, z_km: 0, target_x_km: 0, target_y_km: 0, target_z_km: 0, tti_s: 6 },
        ],
      },
      onCmd: vi.fn(),
    };

    const view = render(TacsimMinimap, { props: baseProps });
    await tick();

    // B-48: 8 km range prints 2.7k, 5.3k, 8k
    const ringLabels = Array.from(document.querySelectorAll(".mm-ring-lbl")).map((el) => el.textContent);
    expect(ringLabels).toEqual(["2.7k", "5.3k", "8k"]);

    // B-47: torpedo dot carries pointer-events: none class
    const torpDot = document.querySelector(".mm-blip-dot[data-kind='torpedo_in']");
    expect(torpDot?.classList.contains("mm-torp-dot")).toBe(true);

    // B-49: beyond-range contact pinned to rim has data-clamped="true" and rim marker ring
    const clampedDot = document.querySelector(".mm-blip-dot[data-clamped='true']");
    expect(clampedDot).not.toBeNull();
    expect(document.querySelector(".mm-blip-clamped")).not.toBeNull();

    // B-49: manual toggle to Deck clears when orbitalRadarActive transitions off -> on
    await fireEvent.click(screen.getByLabelText("Toggle orbital radar and deckplan"));
    await tick();
    expect(screen.queryByLabelText("orbital tactical radar")).toBeNull();
    await view.rerender({ ...baseProps, orbitalRadarActive: false });
    await tick();
    await view.rerender({ ...baseProps, orbitalRadarActive: true });
    await tick();
    expect(screen.getByLabelText("orbital tactical radar")).toBeTruthy();
  });
});
