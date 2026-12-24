// @vitest-environment jsdom
// Doc 53 unit CS.10: each kind of file has one editor. An arena opens in the Terrain & Arena Studio from
// where its old editor was, and what only the Unit Designer could do is done from the unit editor.
import { readFileSync } from "node:fs";
import path from "node:path";
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/svelte";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { GameApp } from "$lib/game.svelte";
import { WorldgenStore } from "$lib/stores/worldgen.svelte";
import type { ContentStudioRequest, ContentStudioResponse, JsonValue, UnitDesignRequest, UnitDesignResponse } from "$lib/proto";
import { newDesignFrom, OLD_DRAFT_KEY } from "$lib/designer/unit-design";
import { PixelModule } from "$lib/pixel/wasm";
import ContentStudio from "./ContentStudio.svelte";
import WorldgenPanel from "./WorldgenPanel.svelte";
// Loaded with the file, so that a test does not wait for its compilation.
import "./MapEditorStudio.svelte";

/** The picture module, for a test that brings one. */
const picture = vi.hoisted(() => ({ module: null as unknown }));
vi.mock("../lib/pixel/local", () => ({
  localCapable: () => picture.module !== null,
  pixelModule: () => Promise.resolve(picture.module),
}));

const CRATES = path.resolve(__dirname, "../../../crates");
const json = (file: string) => JSON.parse(readFileSync(path.join(CRATES, file), "utf8")) as JsonValue;
const TANK = json("tacsim/content/units/line_tank.json");
const LOOK_ID = "crates/mush-pixel/looks/tracked_tank.json";
const LOOK = json("mush-pixel/looks/tracked_tank.json");
const ARENA = json("tacsim/content/arenas/mars_canyon.json");
const DOCS: Record<string, { repo_path: string; family: string; doc: JsonValue }> = {
  "tacsim.pack.line_tank": { repo_path: "units/line_tank.json", family: "unit", doc: TANK },
  [LOOK_ID]: { repo_path: LOOK_ID, family: "look", doc: LOOK },
  "tacsim.pack.mars_canyon": { repo_path: "arenas/mars_canyon.json", family: "component", doc: ARENA },
};
const { primary: MERGED } = newDesignFrom(TANK, LOOK, "Merged")!;
const CATALOG = {
  packs: Object.entries(DOCS).map(([id, { repo_path, family }]) => ({
    id, repo_path, family, kind: "", version: 1, entry_count: 1, latched_version: null, retired: false,
  })),
  units: [{ pack_id: "tacsim.pack.line_tank", repo_path: "units/line_tank.json", unit_id: "tacsim.unit.line_tank", label: "Line tank", class: "armour" }],
  looks: [{ id: LOOK_ID, repo_path: LOOK_ID, label: "Tracked tank", short: "TK", model: null, size_cm: [700, 250], units: (LOOK as { units: string[] }).units }],
} as unknown as JsonValue;

type Sent = { service: string; request: ContentStudioRequest | UnitDesignRequest };

/** A server that reads and checks files, and whose design registry answers `design`. */
function connect(design: UnitDesignResponse, refuse: (id: string) => string[] = () => []) {
  const handlers = new Set<(env: unknown) => void>();
  const sent: Sent[] = [];
  const answer = (request: ContentStudioRequest): ContentStudioResponse => {
    if (request.op === "catalog") return { status: "catalog", catalog: CATALOG };
    if (request.op === "check") {
      const refusals = refuse(request.id);
      return { status: "checked", id: request.id, repo_path: "", refusals, pack: refusals.length ? null : request.content, digest: null, cascade: [] };
    }
    const found = request.op === "read" ? DOCS[request.id] : undefined;
    return found && request.op === "read"
      ? { status: "document", id: request.id, repo_path: found.repo_path, content: found.doc, latched_version: null, retired: false }
      : { status: "error", code: "not_found", message: "no such text" };
  };
  const client = {
    on: (event: string, fn: (env: unknown) => void) => {
      if (event === "invoke_result") handlers.add(fn);
      return () => handlers.delete(fn);
    },
    invoke: (payload: Sent) => {
      sent.push(payload);
      const id = sent.length;
      const result = payload.service === "unit_design" ? design : answer(payload.request as ContentStudioRequest);
      queueMicrotask(() => handlers.forEach((h) => h({ d: { id, result: { service: payload.service, result } } })));
      return id;
    },
  };
  const requestGroundDraft = vi.fn();
  const app = { client, session: { character: null }, roomView: null, requestGroundDraft, groundDraftFrame: null, worldgen: new WorldgenStore() } as unknown as GameApp;
  return { app, sent, requestGroundDraft };
}

const AUTOSAVE = "rustmush.content_studio.workspace_autosave.v1";
type Staged = { id: string; repoPath: string; currentDoc: any };
const staged = (): Staged[] => JSON.parse(localStorage.getItem(AUTOSAVE) ?? '{"files":[]}').files as Staged[];
const publishedDesign = { status: "published", id: "tacsim.unit.design.probe", version: 1, refusals: [] } as unknown as UnitDesignResponse;

async function openTab(app: GameApp, tab: RegExp, file: string): Promise<void> {
  render(ContentStudio, { props: { app } });
  await waitFor(() => expect(screen.queryByText(/no such text/)).toBeTruthy());
  await fireEvent.click(screen.getByRole("tab", { name: tab }));
  await waitFor(() => expect(screen.getByRole("button", { name: `Download for Repo (${file})` })).toBeTruthy());
}

describe("each kind of file has one editor", () => {
  beforeEach(() => {
    localStorage.clear();
    // jsdom draws nothing.
    vi.spyOn(HTMLCanvasElement.prototype, "getContext").mockReturnValue(null);
  });
  afterEach(() => {
    cleanup();
    vi.restoreAllMocks();
    localStorage.clear();
    picture.module = null;
  });

  it("the build screen has one way to units, and no Unit Designer beside it", () => {
    render(WorldgenPanel, { props: { app: connect(publishedDesign).app } });
    expect(screen.getAllByRole("tab").map((t) => t.textContent?.trim())).toEqual([
      "Terrain & Arena Studio",
      "Content Studio",
      "Room Drafts (@gen)",
    ]);
  });

  it("opens an arena's file in the Terrain & Arena Studio, and stages what is edited there", async () => {
    const { app, requestGroundDraft } = connect(publishedDesign);
    await openTab(app, /Components & Goods/, "arenas/mars_canyon.json");
    expect(((await screen.findByLabelText("Arena label")) as HTMLInputElement).value).toBe("Mars Canyon");
    expect(screen.getByLabelText("map editor canvas")).toBeTruthy();
    expect(requestGroundDraft).toHaveBeenCalledWith("mars_canyon");
    expect(staged(), "to open it does not stage it").toEqual([]);

    await fireEvent.change(screen.getByLabelText("Hold mode 1 radius cells"), { target: { value: "9" } });
    const want = JSON.parse(JSON.stringify(ARENA)) as any;
    want.entries["tacsim.arena.mars_canyon"].def.modes[0].radius_cells = 9;
    await waitFor(() => expect(staged()).toHaveLength(1));
    expect(staged()[0]).toMatchObject({ id: "tacsim.pack.mars_canyon", repoPath: "arenas/mars_canyon.json", currentDoc: want });

    // The Undo of the workspace leads back, also on the map.
    await fireEvent.click(screen.getByRole("button", { name: "Undo" }));
    expect((screen.getByLabelText("Hold mode 1 radius cells") as HTMLInputElement).value).toBe("6");
    expect(staged()).toEqual([]);
  });

  async function startDesign(app: GameApp): Promise<void> {
    await openTab(app, /Ships & Units/, "units/line_tank.json");
    await fireEvent.input(screen.getByLabelText("New Design Name"), { target: { value: "Probe" } });
    await fireEvent.click(screen.getByRole("button", { name: "New Design from This Unit" }));
    await waitFor(() => expect(staged()).toHaveLength(2));
  }

  it("starts a design from the open unit with its look, and publishes both to the world's registry", async () => {
    const { app, sent } = connect(publishedDesign);
    await startDesign(app);
    expect(staged().map((f) => f.repoPath).sort()).toEqual([
      "crates/mush-pixel/looks/design_probe.json",
      "units/design_probe.json",
    ]);
    // Another part in the gun's place, and the next version.
    await fireEvent.click(screen.getByRole("button", { name: /Hardpoints & Mobility/ }));
    await fireEvent.change(screen.getByLabelText("cannon part"), { target: { value: "tacsim.weapon.autocannon_30" } });
    await fireEvent.change(screen.getByLabelText("Design Version"), { target: { value: "2" } });

    await fireEvent.click(screen.getByRole("button", { name: "Publish Design to World Registry" }));
    await waitFor(() => expect(screen.getByText(/Published tacsim.unit.design.probe@2: the game fields it after the next restart/)).toBeTruthy());
    const [unit, look] = [/units\//, /looks\//].map((p) => staged().find((f) => p.test(f.repoPath))!.currentDoc);
    const rules = unit.entries["tacsim.unit.design.probe"].def;
    expect(sent.at(-1)).toEqual({
      service: "unit_design",
      request: { op: "publish", id: "tacsim.unit.design.probe", version: 2, rules, look },
    });
    expect(rules.components.find((c: any) => c.id === "cannon").role.weapon).toBe("tacsim.weapon.autocannon_30");
    expect(look).toMatchObject({ units: ["tacsim.unit.design.probe"], label: "Probe", doll: (LOOK as any).doll });
    expect(screen.getByText(/the look was not checked against its units/), "there is no picture module here").toBeTruthy();
    // The studio's own shelf, which a restart empties, is for the other packs.
    expect(sent.some((s) => s.service === "content_studio" && s.request.op === "publish")).toBe(false);
  });

  it("shows why the registry refuses a design, and does not send one whose look the server refuses", async () => {
    const taken = { ...publishedDesign, refusals: ["tacsim.unit.design.probe@1 is already published"] } as UnitDesignResponse;
    let lookFault: string[] = [];
    const { app, sent } = connect(taken, (id) => (id.includes("looks/") ? lookFault : []));
    await startDesign(app);
    const publish = () => fireEvent.click(screen.getByRole("button", { name: "Publish Design to World Registry" }));
    await publish();
    await waitFor(() => expect(screen.getByText(/is already published/)).toBeTruthy());

    lookFault = ["the doll names a section twice"];
    const before = sent.filter((s) => s.service === "unit_design").length;
    await publish();
    await waitFor(() => expect(screen.getByText("the doll names a section twice")).toBeTruthy());
    expect(sent.filter((s) => s.service === "unit_design")).toHaveLength(before);
  });

  it("does not send a design whose look does not fit it, because the registry keeps both for good", async () => {
    const wasm = readFileSync(path.resolve(__dirname, "../lib/pixel/mush_pixel.wasm"));
    picture.module = new PixelModule((await WebAssembly.instantiate(wasm, {})).instance);
    const { app, sent } = connect(publishedDesign);
    await startDesign(app);
    const publish = () => fireEvent.click(screen.getByRole("button", { name: "Publish Design to World Registry" }));
    // A section under another name is in no doll.
    await fireEvent.click(screen.getByRole("button", { name: "Show Raw JSON" }));
    const raw = document.querySelector<HTMLTextAreaElement>("textarea.json-textarea")!;
    const design = raw.value;
    await fireEvent.input(raw, { target: { value: design.replaceAll('"turret"', '"tower"') } });
    await publish();
    await waitFor(() => expect(screen.getByText(/look: tacsim.unit.design.probe: section tower is not in Probe's doll/)).toBeTruthy());
    expect(sent.some((s) => s.service === "unit_design")).toBe(false);

    await fireEvent.input(raw, { target: { value: design } });
    await publish();
    await waitFor(() => expect(screen.getByText(/^Published tacsim.unit.design.probe@1/).textContent).not.toContain("not checked"));
    expect(sent.at(-1)!.service).toBe("unit_design");
  });

  it("publishes a design that is merged to the studio's shelf, because the registry takes no shipped unit", async () => {
    DOCS[MERGED.id] = { repo_path: MERGED.repoPath, family: "unit", doc: MERGED.doc };
    const rows = (CATALOG as any).packs as object[];
    rows.push({ ...rows[0], id: MERGED.id, repo_path: MERGED.repoPath });
    try {
      const { app, sent } = connect(publishedDesign);
      await openTab(app, /Ships & Units/, "units/line_tank.json");
      await fireEvent.change(screen.getByLabelText("Document:"), { target: { value: MERGED.id } });
      await waitFor(() => expect(screen.getByRole("button", { name: `Download for Repo (${MERGED.repoPath})` })).toBeTruthy());
      await fireEvent.click(screen.getByRole("button", { name: "Publish to Running World" }));
      await waitFor(() => expect(sent.at(-1)).toMatchObject({ service: "content_studio", request: { op: "publish", id: MERGED.id } }));
    } finally {
      delete DOCS[MERGED.id];
      rows.pop();
    }
  });

  it("opens the design that the Unit Designer kept in this browser, once and over no other file", async () => {
    const id = "tacsim.unit.design.old";
    const rules = { ...(TANK as any).entries["tacsim.unit.line_tank"].def, label: "Old" };
    const look = { ...(LOOK as object), units: [id], label: "Old" };
    const kept = JSON.stringify({ id, version: 3, rules, look });
    localStorage.setItem(OLD_DRAFT_KEY, kept);
    const { app } = connect(publishedDesign);
    render(ContentStudio, { props: { app } });
    await waitFor(() => expect(screen.getByRole("button", { name: "Download for Repo (units/design_old.json)" })).toBeTruthy());
    expect(screen.getByText(/Took over the design tacsim.unit.design.old@3/)).toBeTruthy();
    expect((screen.getByLabelText("Design Version") as HTMLInputElement).value).toBe("3");
    const [unit, drawn] = [/units\//, /looks\//].map((p) => staged().find((f) => p.test(f.repoPath))!);
    expect(unit!.currentDoc.manifest).toMatchObject({ id: "tacsim.pack.design.old", version: 3 });
    expect(unit!.currentDoc.entries).toEqual({ [id]: { kind: "unit", def: rules } });
    expect(drawn!.currentDoc).toEqual(look);
    expect(localStorage.getItem(OLD_DRAFT_KEY)).toBeNull();

    // A second one of that name does not take the place of the staged files.
    cleanup();
    localStorage.setItem(OLD_DRAFT_KEY, kept.replaceAll('"Old"', '"Other"'));
    const before = staged();
    const again = connect(publishedDesign);
    render(ContentStudio, { props: { app: again.app } });
    await waitFor(() => expect(screen.queryByText(/no such text/)).toBeTruthy());
    await new Promise((resolve) => setTimeout(resolve, 0));
    expect(screen.queryByText(/already exists/)).toBeNull();
    expect(staged()).toEqual(before);
    expect(localStorage.getItem(OLD_DRAFT_KEY)).not.toBeNull();
  });
});
