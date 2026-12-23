// @vitest-environment jsdom
import { readFileSync } from "node:fs";
import path from "node:path";
import { cleanup, fireEvent, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { GameApp } from "$lib/game.svelte";
import { createEditorMap, exportGroundDraftJson } from "$lib/map-editor";
import { flatMapOf } from "$lib/content/arena-map";
import type { JsonValue } from "$lib/proto";
import MapEditorStudio from "./MapEditorStudio.svelte";

vi.mock("../lib/pixel/local", () => ({
  pixelModule: () => Promise.reject(new Error("no wasm in jsdom")),
}));

describe("MapEditorStudio (WG.4 ground.draft.v1)", () => {
  beforeEach(() => {
    vi.spyOn(HTMLCanvasElement.prototype, "getContext").mockImplementation(
      () =>
        ({
          clearRect: () => {},
          fillRect: () => {},
          strokeRect: () => {},
          beginPath: () => {},
          closePath: () => {},
          moveTo: () => {},
          lineTo: () => {},
          stroke: () => {},
          arc: () => {},
          fill: () => {},
          fillText: () => {},
          putImageData: () => {},
          setLineDash: () => {},
          save: () => {},
          restore: () => {},
          translate: () => {},
          scale: () => {},
          createImageData: (w: number, h: number) => ({
            data: new Uint8ClampedArray(w * h * 4),
            width: w,
            height: h,
          }),
          fillStyle: "",
          strokeStyle: "",
          lineWidth: 1,
          font: "",
        }) as unknown as CanvasRenderingContext2D,
    );
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  function mockApp(groundDraftFrame: Record<string, unknown> | null = null) {
    const requestGroundDraft = vi.fn();
    const stageGroundDraft = vi.fn(() => true);
    return {
      app: {
        requestGroundDraft,
        stageGroundDraft,
        groundDraftFrame,
      } as unknown as GameApp,
      requestGroundDraft,
      stageGroundDraft,
    };
  }

  it("renders ground.draft.v1 badge, toolbrushes, terrain palette, editing grid canvas, live preview, and §5 check report", async () => {
    const { app } = mockApp();
    render(MapEditorStudio, { app });
    await tick();

    expect(screen.getByText("GROUND.DRAFT.V1")).toBeTruthy();
    expect(screen.getByLabelText("map editor canvas")).toBeTruthy();
    expect(screen.getByLabelText("live 3d preview canvas")).toBeTruthy();
    expect(screen.getByText("Terrain Palette")).toBeTruthy();
    expect(screen.getByText("Tools")).toBeTruthy();
    expect(screen.getByTestId("ground-check-report")).toBeTruthy();

    // Verify no @atlas/window button exists (D-14-28)
    expect(screen.queryByRole("button", { name: /@atlas\/window/i })).toBeNull();

    // Switch preview sub-mode buttons
    const fpBtn = screen.getByRole("button", { name: /^1st-Person$/i });
    await fireEvent.click(fpBtn);
    expect(screen.getByLabelText("live 3d preview canvas")).toBeTruthy();
  });

  it("runs Relax Slopes, Despeckle, Auto-Route, and requests/stages server draft", async () => {
    const draft = exportGroundDraftJson(createEditorMap(64, 64, "mars", 8));
    const { app, requestGroundDraft, stageGroundDraft } = mockApp(
      draft as unknown as Record<string, unknown>,
    );
    render(MapEditorStudio, { app });
    await tick();

    const loadBtn = screen.getByRole("button", { name: /Load Server/i });
    await fireEvent.click(loadBtn);
    expect(requestGroundDraft).toHaveBeenCalled();

    const stageBtn = screen.getByRole("button", { name: /Stage to Server/i });
    await fireEvent.click(stageBtn);
    expect(stageGroundDraft).toHaveBeenCalled();

    const relaxBtn = screen.getByRole("button", { name: /Relax Slopes/i });
    await fireEvent.click(relaxBtn);
    await tick();
    expect(screen.getByText(/Relaxed \d+ steep cell/i)).toBeTruthy();

    const despeckleBtn = screen.getByRole("button", { name: /Despeckle/i });
    await fireEvent.click(despeckleBtn);
    await tick();
    expect(screen.getByText(/Despeckled \d+ cell/i)).toBeTruthy();

    const routeBtn = screen.getByRole("button", { name: /Auto-Route/i });
    await fireEvent.click(routeBtn);
    await tick();
    expect(screen.getByText(/Routed \d+ nodes/i)).toBeTruthy();
  });

  it("supports Procedural Generator presets, 512x512 grid + zoom controls, Hold Objective editor, and Tank Roster editor", async () => {
    const { app, requestGroundDraft } = mockApp();
    render(MapEditorStudio, { app });
    await tick();

    // 1. Server Arena selector passes arena name to requestGroundDraft
    const arenaSelect = screen.getByLabelText("Server arena draft") as HTMLSelectElement;
    await fireEvent.change(arenaSelect, { target: { value: "mars_canyon" } });
    const loadBtn = screen.getByRole("button", { name: /Load Server/i });
    await fireEvent.click(loadBtn);
    expect(requestGroundDraft).toHaveBeenCalledWith("mars_canyon");

    // 2. Procedural Generator panel generates preset maps
    expect(screen.getByTestId("procedural-generator-panel")).toBeTruthy();
    const presetSelect = screen.getByLabelText("Generator preset") as HTMLSelectElement;
    await fireEvent.change(presetSelect, { target: { value: "mars_canyon" } });
    const genBtn = screen.getByRole("button", { name: /Generate Preset/i });
    await fireEvent.click(genBtn);
    await tick();
    expect(screen.getByText(/Generated preset "mars_canyon"/i)).toBeTruthy();

    // 3. Hold Objective & Tank Roster panels (before switching to 512x512)
    expect(screen.getByTestId("hold-objective-panel")).toBeTruthy();
    expect(screen.getByTestId("tank-roster-panel")).toBeTruthy();

    const musterBtn = screen.getByRole("button", { name: /Auto-Muster Tanks/i });
    await fireEvent.click(musterBtn);
    await tick();
    expect(screen.getByText(/Mustered 12 tanks/i)).toBeTruthy();

    // 4. Zoom controls & 512x512 grid option
    const zoomInBtn = screen.getByLabelText("Zoom in");
    await fireEvent.click(zoomInBtn);
    await tick();
    const zoomResetBtn = screen.getByLabelText("Reset zoom");
    expect(zoomResetBtn.textContent).toContain("2x");

    const gridSelect = screen.getByLabelText("Grid size") as HTMLSelectElement;
    await fireEvent.change(gridSelect, { target: { value: "512" } });
    await tick();
    expect(screen.getByText(/2D Canvas \(512×512, 16Q\)/i)).toBeTruthy();
  }, 15_000);

  it("stamps a Base Hangar and links it to a MUSH neighborhood room", async () => {
    const { app } = mockApp();
    render(MapEditorStudio, { app });
    await tick();

    expect(screen.getByTestId("mush-rooms-panel")).toBeTruthy();
    const addHangarBtn = screen.getByRole("button", { name: /\+ Base Hangar/i });
    await fireEvent.click(addHangarBtn);
    await tick();
    expect(screen.getByText(/Stamped "Red Base Hangar 1"/i)).toBeTruthy();

    const presetRoomSelect = screen.getByLabelText("Quick-pick base room preset") as HTMLSelectElement;
    await fireEvent.change(presetRoomSelect, { target: { value: "2" } });
    await tick();
    const targetPackInput = screen.getByLabelText("Linked pack ID") as HTMLInputElement;
    expect(targetPackInput.value).toBe("neighborhood.ahuna_flank");
  });

  it("edits the arena of a draft in the arena panel, with one Undo for each edit", async () => {
    const { app } = mockApp();
    render(MapEditorStudio, { app });
    await tick();
    await fireEvent.change(screen.getByLabelText("Hold mode 1 radius cells"), { target: { value: "9" } });
    await tick();
    expect((screen.getByLabelText("Hold mode 1 radius cells") as HTMLInputElement).value).toBe("9");
    await fireEvent.change(screen.getByLabelText("Spawn red_1 unit"), { target: { value: "tacsim.unit.scout_mk1" } });
    await tick();
    expect((screen.getByLabelText("Spawn red_1 unit") as HTMLSelectElement).value).toBe("tacsim.unit.scout_mk1");
    await fireEvent.click(screen.getByRole("button", { name: "Undo" }));
    await tick();
    expect((screen.getByLabelText("Spawn red_1 unit") as HTMLSelectElement).value).toBe("tacsim.unit.line_tank");
    expect((screen.getByLabelText("Hold mode 1 radius cells") as HTMLInputElement).value).toBe("9");
  });
});

describe("MapEditorStudio on an arena's file (Q-53-24)", () => {
  const content = path.resolve(__dirname, "../../../crates/tacsim/content");
  const json = (name: string) => JSON.parse(readFileSync(path.join(content, name), "utf8")) as JsonValue;
  const FILE = json("arenas/mars_canyon.json");

  beforeEach(() => {
    // jsdom draws nothing.
    vi.spyOn(HTMLCanvasElement.prototype, "getContext").mockReturnValue(null);
  });
  afterEach(() => vi.restoreAllMocks());

  /** The studio as the Content Studio mounts it: an accepted edit comes back as the open file. */
  async function open(doc: JsonValue, groundDraftFrame: unknown = null, take = true, sent = true) {
    const requestGroundDraft = vi.fn(() => sent);
    const app = { requestGroundDraft, groundDraftFrame } as unknown as GameApp;
    const edits: JsonValue[] = [];
    const props = {
      app,
      arenaDoc: doc,
      onArenaChange: (next: JsonValue) => {
        edits.push(next);
        if (take) void view.rerender({ ...props, arenaDoc: next });
      },
    };
    const view = render(MapEditorStudio, props);
    await tick();
    const canvas = screen.getByLabelText("map editor canvas") as HTMLCanvasElement;
    canvas.getBoundingClientRect = () => ({ left: 0, top: 0, width: 256, height: 256 }) as DOMRect;
    /** Press on a cell, and let go on another. The canvas has the south at the bottom. */
    const drag = async (from: [number, number], to = from): Promise<void> => {
      const at = ([x, y]: [number, number]) => ({ button: 0, clientX: x + 0.5, clientY: 255.5 - y });
      await fireEvent.mouseDown(canvas, at(from));
      await fireEvent.mouseMove(canvas, at(to));
      await fireEvent.mouseUp(canvas, at(to));
      await tick();
    };
    return { edits, requestGroundDraft, drag, view, props };
  }
  const defOf = (doc: JsonValue) => Object.values((doc as any).entries as Record<string, any>)[0]!.def;
  const tool = (name: string) => fireEvent.click(screen.getByRole("button", { name }));

  it("opens the file, asks for its ground, and offers no tool that changes the ground", async () => {
    const { edits, requestGroundDraft } = await open(FILE);
    expect((screen.getByLabelText("Arena label") as HTMLInputElement).value).toBe(defOf(FILE).label);
    expect(requestGroundDraft).toHaveBeenCalledWith("mars_canyon");
    expect(screen.getByTestId("arena-file-note").textContent).toContain("flat until it is here");
    for (const name of ["Paint", "Sculpt", "Hangar / Room", "Relax Slopes", "Stage to Server", "Undo"]) {
      expect(screen.queryByRole("button", { name }), name).toBeNull();
    }
    expect(screen.queryByTestId("ground-check-report"), "flat ground says nothing of this arena").toBeNull();
    expect(edits, "to open a file does not change it").toEqual([]);
  });

  it("writes what a map tool did to the file once for each stroke, and nothing else", async () => {
    const { edits, drag } = await open(FILE);
    await tool("Tanks");
    const [tank] = defOf(FILE).tanks;
    await drag([tank.x, tank.y], [tank.x + 2, tank.y + 4]);
    const want = JSON.parse(JSON.stringify(FILE)) as JsonValue;
    Object.assign(defOf(want).tanks[0], { x: tank.x + 2, y: tank.y + 4 });
    expect(edits).toEqual([want]);

    await tool("Key Spot");
    await drag([200, 200]);
    expect(defOf(edits[1]!).key_spots.at(-1)).toEqual({ name: "Point A", x: 200, y: 200 });
    // The spot to hold stays, because the server refuses a hold without its spot.
    const held = defOf(FILE).key_spots.find((s: any) => s.name === defOf(FILE).modes[0].spot);
    await drag([held.x, held.y]);
    expect(edits).toHaveLength(2);
    expect(screen.getByText(/is the spot to hold/)).toBeTruthy();
  });

  it("writes a new label and a new muster to the file", async () => {
    const { edits } = await open(FILE, json("ground/mars_canyon.draft.json"));
    await fireEvent.input(screen.getByLabelText("Arena label"), { target: { value: "Red Gulch" } });
    const want = JSON.parse(JSON.stringify(FILE)) as JsonValue;
    defOf(want).label = "Red Gulch";
    expect(edits).toEqual([want]);
    await fireEvent.change(screen.getByLabelText("Spawn red_1 unit"), { target: { value: "tacsim.unit.scout_mk1" } });
    await fireEvent.click(screen.getByRole("button", { name: "Auto-Muster Tanks" }));
    expect(defOf(edits.at(-1)!).tanks).toHaveLength(12);
    expect(defOf(edits.at(-1)!).tanks[0].unit).toBe("tacsim.unit.line_tank");
  });

  it("hands an edit of the panel to the file, and follows an Undo of the Content Studio", async () => {
    const { edits, view, props } = await open(FILE);
    await fireEvent.change(screen.getByLabelText("Hold mode 1 hold seconds"), { target: { value: "1800" } });
    expect(defOf(edits[0]!).modes[0].hold_ms).toBe(1_800_000);
    await view.rerender({ ...props, arenaDoc: FILE });
    expect((screen.getByLabelText("Hold mode 1 hold seconds") as HTMLInputElement).value).toBe("120");
    expect(edits).toHaveLength(1);
  });

  it("takes a stroke back from the map when the file refused it", async () => {
    const { edits, drag } = await open(FILE, null, false);
    await tool("Key Spot");
    await drag([200, 200]);
    expect(edits).toHaveLength(1);
    await drag([210, 210]);
    expect(defOf(edits[1]!).key_spots, "the first is not on the map any more").toHaveLength(defOf(FILE).key_spots.length + 1);
  });

  it("lays its ground when the server sends it, and then exports the draft that the file is built from", async () => {
    const saved: Blob[] = [];
    vi.stubGlobal("URL", Object.assign(URL, { createObjectURL: (b: Blob) => `blob:${saved.push(b)}`, revokeObjectURL: () => {} }));
    await open(FILE, json("ground/mars_canyon.draft.json"));
    expect(screen.getByTestId("ground-check-report")).toBeTruthy();
    await fireEvent.click(screen.getByRole("button", { name: "Export Draft" }));
    const reader = new FileReader();
    const read = new Promise((resolve) => (reader.onload = resolve));
    reader.readAsText(saved[0]!);
    await read;
    expect(JSON.parse(String(reader.result))).toMatchObject({
      schema: "ground.draft.v1",
      id: "mars_canyon",
      biome: "mars",
      provenance: { source: "studio" },
    });
    vi.unstubAllGlobals();
  });

  it("does not take the ground of another arena", async () => {
    await open(FILE, json("ground/proving_ground.draft.json"));
    expect(screen.queryByTestId("ground-check-report")).toBeNull();
    expect(flatMapOf(FILE)!.originM).toEqual([40_000, 40_000]);
  });

  it("says why there is no ground, and offers no tool that needs it", async () => {
    // As `arena.map` answers for a draft that the server cannot make.
    const refused = (id: string) => ({ schema: "ground.draft.v1", id, error: "its tile is missing" });
    const note = () => screen.getByTestId("arena-file-note").textContent;
    await open(FILE, refused("mars_canyon"));
    expect(note()).toContain("cannot give the ground mars_canyon, so the map is flat: its tile is missing");
    for (const name of ["Export Draft", "Auto-Route", "Auto-Muster Tanks"]) {
      expect((screen.getByRole("button", { name }) as HTMLButtonElement).disabled, name).toBe(true);
    }
    cleanup();
    await open(FILE, refused("proving_ground"));
    expect(note(), "the answer about another arena").toContain("Asked the server");
    cleanup();
    await open(FILE, null, true, false);
    expect(note()).toContain("Not connected");
  });

  it("sends an author to the generator for a draft that a generator writes, and to the draft for another", async () => {
    const note = () => screen.getByTestId("arena-file-note").textContent;
    for (const id of ["proving_ground", "mars_canyon"]) {
      // The rule of `the_shipped_draft_is_this_generators_output` in crates/tacsim/tests/domain_arena/content.rs.
      expect((json(`ground/${id}.draft.json`) as any).provenance.source).toBe("generator");
      await open(json(`arenas/${id}.json`), json(`ground/${id}.draft.json`));
      expect(note()).toContain("crates/tacsim/src/ground.rs");
      expect(note()).not.toContain("Export Draft");
      cleanup();
    }
    expect((json("ground/winter_valley.draft.json") as any).provenance.source).toBe("extractor");
    await open(json("arenas/winter_valley.json"), json("ground/winter_valley.draft.json"));
    expect(note()).toContain("ground/winter_valley.draft.json");
    expect(note()).toContain("Export Draft writes it");
  });
});
