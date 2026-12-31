// @vitest-environment jsdom
/** A ship on the pad of a landing site: the ground is asked for, every window has the same next act, and none leads ashore. */
import { readFileSync } from "node:fs";
import { resolve } from "node:path";

import { cleanup, fireEvent, render, screen } from "@testing-library/svelte";
import { afterEach, expect, it, vi } from "vitest";
import * as THREE from "three";

import { RecordedServer } from "$lib/fixtures/recordedServer";
import { decodeTacsimRoomAmbient, parseNeighborhoodPack, parseShipUnitJson } from "$lib/tacsim/spatial";
import { TacsimStage3D, type WorldInteractable3D } from "$lib/tacsim/stage3d";
import QuestTrackerPanel from "./QuestTrackerPanel.svelte";
import TacsimPortModals from "./TacsimPortModals.svelte";
import TacsimSceneDeck from "./TacsimSceneDeck.svelte";

afterEach(cleanup);

const content = (path: string): string => readFileSync(resolve(process.cwd(), "../crates/tacsim/content", path), "utf8");
const quest = JSON.parse(content("quests/guided_onboarding.json")).entries["quest.guide_06_surface_mining"].def;
const LINE = "You are on the pad at Ahuna Flank. The crew stays aboard. Work the rig from the vehicle bay.";

const roomOf = (comp: string, rigs?: object[]) => ({
  id: `#${comp}`, name: `Salt Moth - ${comp}`, desc: [], contents: [], exits: [],
  ambient: {
    tacsim: {
      mode: "interior", hull_id: "#411", hull_name: "Salt Moth", unit: "tacsim.unit.dray_p", room: comp,
      docked: true, settled_pad: true, port: "ahuna_port", rigs,
    },
  },
});

function landed(comp: string, rigs: object[] | undefined, done = 0) {
  const server = new RecordedServer();
  server.frames["site.map"] = null;
  server.deliver("hello", { proto: 1, server: "test", features: [], panels: ["port.trade", "tacsim.quests", "site.map", "tv.status"] });
  server.deliver("panel", {
    feed: "tacsim.quests", kind: "keyframe",
    data: {
      schema: 1, available: [], completed: [],
      active: [{
        ...quest, key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining", next_room_entry: "room.c07_exchange",
        checkpoints: quest.checkpoints.map((step: object, at: number) => ({ ...step, checked: false, live_ready: at < done })),
      }],
    },
  });
  server.deliver("room", roomOf(comp, rigs));
  return server;
}

const maps = (server: RecordedServer): unknown[] => server.asked.filter(({ feed }) => feed === "site.map").map(({ params }) => params);

it("asks for the ground by the ore of the quest, and again when a rig has moved", () => {
  const server = landed("bay", [{ slot: 1, state: "bay" }], 1);
  expect(maps(server)).toContainEqual({ view: "drive", family: "carbon" });
  const before = maps(server).length;
  server.deliver("panel", { feed: "tv.status", kind: "keyframe", data: { rig: { slot: 1, state: "out" } } });
  expect(maps(server).length).toBeGreaterThan(before);
  expect(server.app.quests.rigs).toEqual([{ slot: 1, state: "out" }]);
  // The begin of an act changes nothing on the ground.
  const asked = maps(server).length;
  const doing = { kind: "scan", started_ic: 0, due_ic: 600 };
  server.deliver("panel", { feed: "tv.status", kind: "keyframe", data: { rig: { slot: 1, state: "out", doing } } });
  expect(maps(server).length).toBe(asked);
  server.deliver("panel", { feed: "tv.status", kind: "keyframe", data: { rig: { slot: 1, state: "out", doing: null } } });
  expect(maps(server).length).toBe(asked + 1);
});

it("offers the act of the pad in the tracker, on the bar and in the bay window, and no way ashore", async () => {
  const onCmd = vi.fn();
  const { app } = landed("airlock", [{ slot: 1, state: "bay" }]);
  render(QuestTrackerPanel, { props: { app, onCmd } });
  render(TacsimSceneDeck, { props: { app, onCmd } });
  const lock = screen.getByRole("status", { name: "outer lock" });
  expect(lock.textContent).toContain("Outer lock sealed");
  expect(lock.textContent).toContain(LINE);
  expect(screen.getByRole("button", { name: "[Q] Launch and Scan" })).toBeTruthy();
  expect(screen.getByRole("button", { name: "Go to Bridge" })).toBeTruthy();

  app.tacsim.openModal("rig");
  render(TacsimPortModals, { props: { app, onCmd } });
  await fireEvent.click(await screen.findByRole("button", { name: "Launch and Scan (+tv/1 scan go)" }));
  expect(onCmd).toHaveBeenCalledWith("+tv/1 scan go");
  const words = document.body.textContent ?? "";
  expect(words).not.toMatch(/ship\/leave|step ashore|disembark|refuel|restock|cycle ashore|ahuna_port|lease/i);
});

it("leads from the helm to the bay before anything else", () => {
  const { app } = landed("bridge", [{ slot: 1, state: "bay" }]);
  app.tacsim.view3dOpen = true;
  app.tacsim.sitAtBridgeHelm();
  render(TacsimSceneDeck, { props: { app, onCmd: vi.fn() } });
  const labels = [...document.querySelectorAll("button")].map((b) => b.textContent?.trim() ?? "");
  const bay = labels.findIndex((label) => label.includes("[Q] Go to Vehicle Bay"));
  expect(bay).toBeGreaterThan(-1);
  expect(bay).toBeLessThan(labels.findIndex((label) => label.includes("Plan ")));
  expect(document.body.textContent).not.toMatch(/ship\/leave|refuel/i);
});

it("flies home for a rig when none is aboard", () => {
  const { app } = landed("bridge", []);
  render(QuestTrackerPanel, { props: { app, onCmd: vi.fn() } });
  expect(screen.getByRole("button", { name: "Fly Home for a Rig" })).toBeTruthy();
  expect(document.body.textContent).toContain("No rig aboard. Lease one in the Exchange Hall at Ceres.");
});

it("asks for a rig that is out before the flight home, also with ore in the hold", () => {
  const shown = (state: string) => {
    const { app } = landed("bridge", [{ slot: 1, state }], 3);
    app.tacsim.ambient.ownStowage = {
      cargoKg: 1000, cargoMaxKg: 40_000, cargoL: 0, cargoMaxL: 0, propellantKg: 9000, propellantMaxKg: 90_000, provisionsCrewDays: 9, provisionsMaxCrewDays: 90,
      cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1, unit: "t", massKg: 1000 }],
    };
    app.tacsim.view3dOpen = true;
    app.tacsim.sitAtBridgeHelm();
    app.paletteQuery("/");
    render(QuestTrackerPanel, { props: { app, onCmd: vi.fn() } });
    render(TacsimSceneDeck, { props: { app, onCmd: vi.fn() } });
    const depart = screen.getByRole<HTMLButtonElement>("button", { name: /^(Recover Rig First|Depart →.*)$/ });
    const tag = /\[RECOVER RIG FIRST\]|\[ORE HOLD READY\]/.exec(document.body.textContent ?? "")?.[0];
    const says = [tag, depart.disabled, app.paletteEntries.some((e) => e.questAction?.kind === "step" && e.questAction.command === "+ship/plan ceres")];
    cleanup();
    return says;
  };
  expect(shown("out")).toEqual(["[RECOVER RIG FIRST]", true, false]);
  expect(shown("bay")).toEqual(["[ORE HOLD READY]", false, true]);
});

it("seals the hatch of the walk, which leads to the bay", () => {
  const stage = new TacsimStage3D(document.createElement("canvas"), {
    onSendCommand: () => {}, onPhysicalLocationChanged: () => {}, onFocusedPromptChanged: () => {}, onInteractableTriggered: () => {},
    isUiBlockingInput: () => false,
    createRenderer: () => ({ setPixelRatio() {}, setSize() {}, render() {}, dispose() {}, toneMapping: 0 as THREE.ToneMapping, toneMappingExposure: 1 }),
  });
  const sync = (settled_pad: boolean) =>
    stage.syncWorldState({
      stationPack: parseNeighborhoodPack(content("atlas/neighborhood.ceres_freeport.json"), "neighborhood.ceres_freeport"),
      shipTemplate: parseShipUnitJson(content("units/dray_p.json"), "tacsim.unit.dray_p"),
      isAboardShip: true, serverStationRoomEntry: null, serverShipCompartment: "airlock", roomRevision: 1,
      ambient: decodeTacsimRoomAmbient({ ...roomOf("airlock"), ambient: { tacsim: { ...roomOf("airlock").ambient.tacsim, settled_pad } } } as never),
      berthDockedHulls: [], berthOwnHullName: "Salt Moth", berthOwnHullDockedHere: false, visibleActors: [], actorSpeech: {}, actorComposing: {}, stowageCargoKg: 0, holotankData: null,
    });
  const hatch = () => (stage as unknown as { airlockLeaveWi: WorldInteractable3D }).airlockLeaveWi;
  sync(true);
  expect(hatch()).toMatchObject({ title: "Outer lock sealed", actionOrKey: "ui:goto_bay" });
  expect(hatch().subtitle).toContain(LINE);
  sync(false);
  expect(hatch()).toMatchObject({ title: "Disembark Salt Moth Ashore", actionOrKey: "+ship/leave" });
  stage.dispose();
});
