// @vitest-environment jsdom
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/svelte";
import {
  buildStagedPrFiles,
  computeSha256Hex,
  formatBaselineForHash,
  type StagedWorkspaceFile,
} from "$lib/content/workspace-pr";
import ContentStudio from "./ContentStudio.svelte";
import type { ContentStudioRequest, ContentStudioResponse, JsonValue } from "$lib/proto";
import type { GameApp } from "$lib/game.svelte";

interface PendingInvoke {
  id: number;
  request: ContentStudioRequest;
}

class FakeStudioClient {
  nextId = 1;
  handlers = new Set<(env: { d: { id: number; result: { service: string; result: ContentStudioResponse } } }) => void>();
  invokes: PendingInvoke[] = [];
  autoRespond: ((req: ContentStudioRequest) => ContentStudioResponse | null) | null = null;

  on(
    event: string,
    fn: (env: { d: { id: number; result: { service: string; result: ContentStudioResponse } } }) => void,
  ): () => void {
    if (event === "invoke_result") this.handlers.add(fn);
    return () => this.handlers.delete(fn);
  }

  invoke(payload: { service: string; request: ContentStudioRequest }): number {
    const id = this.nextId++;
    this.invokes.push({ id, request: payload.request });
    let auto = this.autoRespond?.(payload.request) ?? null;
    if (!auto && payload.request.op === "read" && payload.request.id.startsWith("repository/")) {
      auto = { status: "error", code: "not_found", message: "The repository holds no other text." };
    }
    if (auto) {
      queueMicrotask(() => this.reply(id, auto));
    }
    return id;
  }

  reply(id: number, result: ContentStudioResponse): void {
    for (const h of this.handlers) {
      h({ d: { id, result: { service: "content_studio", result } } });
    }
  }
}

function makeFakeApp(client: FakeStudioClient): GameApp {
  return {
    client,
    roomView: null,
  } as unknown as GameApp;
}

const SAMPLE_CATALOG: JsonValue = {
  packs: [
    {
      id: "tacsim.crew.ceres",
      repo_path: "crew/ceres.json",
      family: "npc",
      kind: "campaign_seed",
      version: 1,
      entry_count: 1,
      latched_version: 1,
      retired: false,
    },
    {
      id: "tacsim.pack.corvette",
      repo_path: "units/corvette.json",
      family: "unit",
      kind: "rules_pack",
      version: 2,
      entry_count: 1,
      latched_version: 2,
      retired: false,
    },
  ],
  stations: [],
  npcs: [
    {
      pack_id: "tacsim.crew.ceres",
      entry_id: "npc.kessler",
      name: "Kessler",
      room_pack: "neighborhood.ceres_freeport",
      room: "room.c05_registry",
      tier: "minor",
      role: "crew",
      interfaces: [],
      command_refs: [],
      tags: [],
      quest_count: 0,
      code_bound: false,
      code_bindings: [],
      latched: true,
    },
  ],
  lore_pools: [],
  goods: [],
  units: [],
  looks: [],
  models: [],
  ports: [],
  interfaces: [],
  command_refs: [],
  space_clusters: [],
  outer_bodies: [],
  audit: {
    checked_packs: 2,
    error_count: 0,
    warning_count: 0,
    drift_count: 0,
    findings: [],
    drift: [],
  },
};

const CREW_DOC: JsonValue = {
  manifest: { id: "tacsim.crew.ceres", version: 1, kind: "campaign_seed", digest: "0".repeat(64), requires: [] },
  entries: {
    "npc.kessler": {
      kind: "npc",
      def: { name: "Kessler", tier: "minor", room_pack: "neighborhood.ceres_freeport", room: "room.c05_registry" },
    },
  },
};

const UNIT_DOC: JsonValue = {
  manifest: { id: "tacsim.pack.corvette", version: 2, kind: "rules_pack", digest: "0".repeat(64), requires: [] },
  entries: {
    "tacsim.unit.corvette": {
      kind: "unit",
      def: { label: "Corvette", class: "ship" },
    },
  },
};

const FRIGATE_DOC = JSON.parse(JSON.stringify(UNIT_DOC).replaceAll("corvette", "frigate")) as JsonValue;

describe("ContentStudio.svelte", () => {
  beforeEach(() => {
    globalThis.localStorage?.clear();
  });

  afterEach(() => {
    cleanup();
    globalThis.localStorage?.clear();
  });

  it("B-70: reverts zero-diff staged file when Undo returns document to its baseline", async () => {
    const client = new FakeStudioClient();
    client.autoRespond = (req) => {
      if (req.op === "catalog") return { status: "catalog", catalog: SAMPLE_CATALOG };
      if (req.op === "read" && req.id === "tacsim.crew.ceres") {
        return {
          status: "document",
          id: "tacsim.crew.ceres",
          repo_path: "crew/ceres.json",
          content: CREW_DOC,
          latched_version: 1,
          retired: false,
        };
      }
      return null;
    };

    render(ContentStudio, { props: { app: makeFakeApp(client) } });
    await waitFor(() => expect(screen.getByText(/Workspace & PR \(0\)/)).toBeTruthy());

    await fireEvent.click(screen.getByRole("button", { name: "Show Raw JSON" }));
    const textarea = document.querySelector("textarea.json-textarea") as HTMLTextAreaElement;
    expect(textarea).toBeTruthy();

    const edited = JSON.parse(JSON.stringify(CREW_DOC)) as Record<string, unknown>;
    ((edited.entries as Record<string, { def: { name: string } }>)["npc.kessler"]!.def.name) = "Kessler Mk2";
    await fireEvent.input(textarea, { target: { value: JSON.stringify(edited, null, 2) } });
    await waitFor(() => expect(screen.getByText(/Workspace & PR \(1\)/)).toBeTruthy());

    // Undo restores baseline and unstages the zero-diff entry cleanly
    await fireEvent.click(screen.getByRole("button", { name: "Undo" }));
    await waitFor(() => expect(screen.getByText(/Workspace & PR \(0\)/)).toBeTruthy());
  });

  it("B-72: ignores late check reply from another pack after switching to a staged pack", async () => {
    const client = new FakeStudioClient();
    let pendingCheckId = 0;
    client.autoRespond = (req) => {
      if (req.op === "catalog") return { status: "catalog", catalog: SAMPLE_CATALOG };
      if (req.op === "read" && req.id === "tacsim.crew.ceres") {
        return {
          status: "document",
          id: "tacsim.crew.ceres",
          repo_path: "crew/ceres.json",
          content: CREW_DOC,
          latched_version: 1,
          retired: false,
        };
      }
      if (req.op === "read" && req.id === "tacsim.pack.corvette") {
        return {
          status: "document",
          id: "tacsim.pack.corvette",
          repo_path: "units/corvette.json",
          content: UNIT_DOC,
          latched_version: 2,
          retired: false,
        };
      }
      if (req.op === "check") {
        return null; // hold check reply to simulate network latency
      }
      return null;
    };

    render(ContentStudio, { props: { app: makeFakeApp(client) } });
    await waitFor(() =>
      expect(screen.getByRole("button", { name: "Download for Repo (crew/ceres.json)" })).toBeTruthy(),
    );

    await fireEvent.click(screen.getByRole("button", { name: "Show Raw JSON" }));
    const textarea = document.querySelector("textarea.json-textarea") as HTMLTextAreaElement;
    const editedCrew = JSON.parse(JSON.stringify(CREW_DOC)) as Record<string, unknown>;
    ((editedCrew.entries as Record<string, { def: { name: string } }>)["npc.kessler"]!.def.name) = "Kessler Edited";
    await fireEvent.input(textarea, { target: { value: JSON.stringify(editedCrew, null, 2) } });

    // Start Check & Sign on crew pack
    await fireEvent.click(screen.getByRole("button", { name: "Check & Sign" }));
    const checkInvoke = client.invokes.find((i) => i.request.op === "check");
    expect(checkInvoke).toBeDefined();
    pendingCheckId = checkInvoke!.id;

    // Switch immediately to Units tab (loads tacsim.pack.corvette)
    await fireEvent.click(screen.getByRole("tab", { name: /Ships & Units/ }));
    await waitFor(() =>
      expect(screen.getByRole("button", { name: "Download for Repo (units/corvette.json)" })).toBeTruthy(),
    );

    // Now deliver late check reply for crew pack -> must NOT overwrite active Corvette document
    client.reply(pendingCheckId, {
      status: "checked",
      id: "tacsim.crew.ceres",
      repo_path: "crew/ceres.json",
      refusals: [],
      pack: editedCrew as JsonValue,
      digest: "1111222233334444",
      cascade: [],
    });

    await waitFor(() => {
      const currentTextarea = document.querySelector("textarea.json-textarea") as HTMLTextAreaElement;
      expect(currentTextarea.value).toContain("tacsim.pack.corvette");
      expect(currentTextarea.value).not.toContain("Kessler Edited");
    });
  });

  it("B-68 & B-116: refuses cloning onto an existing catalog slug and auto-restores autosaved workspace on mount", async () => {
    const client = new FakeStudioClient();
    client.autoRespond = (req) => {
      if (req.op === "catalog") return { status: "catalog", catalog: SAMPLE_CATALOG };
      if (req.op === "read" && req.id === "tacsim.crew.ceres") {
        return {
          status: "document",
          id: "tacsim.crew.ceres",
          repo_path: "crew/ceres.json",
          content: CREW_DOC,
          latched_version: 1,
          retired: false,
        };
      }
      if (req.op === "read" && req.id === "tacsim.pack.corvette") {
        return {
          status: "document",
          id: "tacsim.pack.corvette",
          repo_path: "units/corvette.json",
          content: UNIT_DOC,
          latched_version: 2,
          retired: false,
        };
      }
      return null;
    };

    const first = render(ContentStudio, { props: { app: makeFakeApp(client) } });
    await waitFor(() =>
      expect(screen.getByRole("button", { name: "Download for Repo (crew/ceres.json)" })).toBeTruthy(),
    );

    // Switch to Corvette and attempt to clone onto existing slug "corvette" -> refused (B-68)
    await fireEvent.click(screen.getByRole("tab", { name: /Ships & Units/ }));
    await waitFor(() =>
      expect(screen.getByRole("button", { name: "Download for Repo (units/corvette.json)" })).toBeTruthy(),
    );
    await fireEvent.click(screen.getByRole("button", { name: "Clone Active" }));
    const cloneSlugInput = screen.getByPlaceholderText(/new_slug/);
    await fireEvent.input(cloneSlugInput, { target: { value: "corvette" } });
    await fireEvent.click(screen.getByRole("button", { name: "Stage Cloned File" }));
    await waitFor(() => expect(screen.getByRole("alert").textContent).toContain("already exists"));
    expect(screen.getByText(/Workspace & PR \(0\)/)).toBeTruthy();

    // Clone with a unique slug succeeds and autosaves to localStorage (B-116)
    await fireEvent.input(cloneSlugInput, { target: { value: "corvette_escort" } });
    await fireEvent.click(screen.getByRole("button", { name: "Stage Cloned File" }));
    await waitFor(() => expect(screen.getByText(/Workspace & PR \(1\)/)).toBeTruthy());

    // Unmount and remount: autosaved workspace is restored automatically without overwriting explicit snapshots
    first.unmount();
    render(ContentStudio, { props: { app: makeFakeApp(client) } });
    await waitFor(() => expect(screen.getByText(/Workspace & PR \(1\)/)).toBeTruthy());
  });

  it("says when a gun pack could not be read, and reads it again on a press", async () => {
    const client = new FakeStudioClient();
    let ammoReads = 0;
    const catalog = {
      ...(SAMPLE_CATALOG as Record<string, JsonValue>),
      packs: [
        ...((SAMPLE_CATALOG as { packs: JsonValue[] }).packs),
        {
          id: "tacsim.pack.he_105", repo_path: "ammunition/he_105.json", family: "component",
          kind: "rules_definition", version: 1, entry_count: 1, latched_version: null, retired: false,
        },
      ],
    };
    client.autoRespond = (req) => {
      if (req.op === "catalog") return { status: "catalog", catalog };
      if (req.op !== "read" || req.id.startsWith("repository/")) return null;
      if (req.id === "tacsim.pack.he_105" && ++ammoReads === 1) {
        return { status: "error", code: "timeout", message: "No answer." };
      }
      return {
        status: "document", id: req.id, repo_path: "units/corvette.json", content: UNIT_DOC,
        latched_version: null, retired: false,
      };
    };
    render(ContentStudio, { props: { app: makeFakeApp(client) } });
    await waitFor(() => expect(ammoReads).toBe(1));
    await fireEvent.click(screen.getByRole("tab", { name: /Ships & Units/ }));
    await waitFor(() => expect(screen.getByTestId("gun-packs-unread")).toBeTruthy());
    await fireEvent.click(screen.getByRole("button", { name: "Read them again" }));
    await waitFor(() => expect(ammoReads).toBe(2));
    await waitFor(() => expect(screen.queryByTestId("gun-packs-unread")).toBeNull());
  });

  // --- 53a, unit CS.7: the workspace keeps the author's work ---

  const AUTOSAVE_KEY = "rustmush.content_studio.workspace_autosave.v1";

  const answerReads = (docs: Record<string, [string, JsonValue]>, catalog: JsonValue = SAMPLE_CATALOG) =>
    (req: ContentStudioRequest): ContentStudioResponse | null => {
      if (req.op === "catalog") return { status: "catalog", catalog };
      if (req.op !== "read") return null;
      const doc = docs[req.id];
      if (!doc) return { status: "error", code: "not_found", message: `Unknown document ${req.id}.` };
      return {
        status: "document", id: req.id, repo_path: doc[0], content: doc[1], latched_version: 1, retired: false,
      };
    };
  const SAMPLE_DOCS: Record<string, [string, JsonValue]> = {
    "tacsim.crew.ceres": ["crew/ceres.json", CREW_DOC],
    "tacsim.pack.corvette": ["units/corvette.json", UNIT_DOC],
  };
  const rawEditor = (): HTMLTextAreaElement =>
    document.querySelector("textarea.json-textarea") as HTMLTextAreaElement;
  const crewNamed = (name: string): string => JSON.stringify(CREW_DOC, null, 2).replace('"Kessler"', JSON.stringify(name));
  const openRawCrew = async (client: FakeStudioClient): Promise<void> => {
    render(ContentStudio, { props: { app: makeFakeApp(client) } });
    await waitFor(() =>
      expect(screen.getByRole("button", { name: "Download for Repo (crew/ceres.json)" })).toBeTruthy(),
    );
    await fireEvent.click(screen.getByRole("button", { name: "Show Raw JSON" }));
  };
  const lastInvoke = (client: FakeStudioClient, op: string): PendingInvoke =>
    client.invokes.filter((i) => i.request.op === op).at(-1)!;
  const stagedInStorage = (): Array<{ id: string; checked: boolean; currentDoc: JsonValue; baselineDoc: JsonValue | null }> =>
    JSON.parse(globalThis.localStorage.getItem(AUTOSAVE_KEY) ?? '{"files":[]}').files;

  it("B-048: keeps what was typed while a check or a publish was on its way", async () => {
    for (const [button, op, reply] of [
      ["Check & Sign", "check", { status: "checked", digest: "1".repeat(64), cascade: [] }],
      ["Publish to Running World", "publish", { status: "published", version: 2, summary: "Published." }],
    ] as const) {
      globalThis.localStorage.clear();
      const client = new FakeStudioClient();
      client.autoRespond = answerReads(SAMPLE_DOCS);
      await openRawCrew(client);
      await fireEvent.input(rawEditor(), { target: { value: crewNamed("First") } });
      await fireEvent.click(screen.getByRole("button", { name: button }));
      const sent = lastInvoke(client, op);
      await fireEvent.input(rawEditor(), { target: { value: crewNamed("Second") } });
      client.reply(sent.id, {
        ...reply, id: "tacsim.crew.ceres", repo_path: "crew/ceres.json", refusals: [], pack: JSON.parse(crewNamed("First")),
      } as unknown as ContentStudioResponse);
      await waitFor(() => expect(screen.getByText(/changed while it was checked|later edits are kept/)).toBeTruthy());
      expect(rawEditor().value, op).toBe(crewNamed("Second"));
      expect(stagedInStorage()[0], op).toMatchObject({ checked: false, currentDoc: JSON.parse(crewNamed("Second")) });
      cleanup();
    }
  });

  const undo = () => screen.getByRole("button", { name: "Undo" }) as HTMLButtonElement;
  const texts = () => stagedInStorage().map((f) => JSON.stringify(f.currentDoc));

  /** Open the studio with the crew and a unit staged, both of which name Kessler. */
  async function openTwoStaged(alsoFrigate = false): Promise<FakeStudioClient> {
    const unit = JSON.parse(JSON.stringify(UNIT_DOC).replace('"label":"', '"label":"Kessler ')) as JsonValue;
    const file = (id: string, repoPath: string, doc: JsonValue) => ({
      id, repoPath, baselineDoc: null, currentDoc: doc, checked: false, digest: null, refusals: [],
      cascade: false, latchedVersion: null, preserveHistorical: false,
    });
    globalThis.localStorage.setItem(
      AUTOSAVE_KEY,
      JSON.stringify({
        schema: 1,
        kind: "rustmush_content_workspace_snapshot",
        files: [
          file("tacsim.crew.ceres", "crew/ceres.json", CREW_DOC),
          file("tacsim.pack.corvette", "units/corvette.json", unit),
          ...(alsoFrigate ? [file("tacsim.pack.frigate", "units/frigate.json", FRIGATE_DOC)] : []),
        ],
      }),
    );
    const client = new FakeStudioClient();
    client.autoRespond = answerReads(SAMPLE_DOCS);
    await openRawCrew(client);
    return client;
  }

  async function renameKessler(fileFilter = ""): Promise<void> {
    await fireEvent.click(screen.getByRole("button", { name: "Global Search (Ctrl+K)" }));
    await fireEvent.click(screen.getByTestId("toggle-refactor-mode-btn"));
    await fireEvent.input(screen.getByLabelText("Refactor find text"), { target: { value: "Kessler" } });
    await fireEvent.input(screen.getByLabelText("Refactor replace text"), { target: { value: "Varga" } });
    await fireEvent.input(screen.getByLabelText("Refactor file filter"), { target: { value: fileFilter } });
    await fireEvent.click(screen.getByTestId("apply-refactor-btn"));
  }

  it("B-159: Undo takes a batch edit back in every pack, also in those that are not open", async () => {
    await openTwoStaged();
    await fireEvent.input(rawEditor(), { target: { value: crewNamed("Kessler Two") } });
    const before = texts();
    expect(before).toHaveLength(2);

    await renameKessler();
    expect(texts().every((t) => t.includes("Varga") && !t.includes("Kessler"))).toBe(true);

    // An edit after the batch goes first, then the batch as a whole, then the edit before it.
    await fireEvent.input(rawEditor(), { target: { value: crewNamed("Later") } });
    await fireEvent.click(undo());
    expect(rawEditor().value).toContain("Varga Two");
    await fireEvent.click(undo());
    expect(texts()).toEqual(before);
    expect(rawEditor().value).toBe(crewNamed("Kessler Two"));
    expect((screen.getByRole("button", { name: "Redo" }) as HTMLButtonElement).disabled).toBe(true);
    await fireEvent.click(undo());
    expect(rawEditor().value).toBe(crewNamed("Kessler"));

    // A batch over other packs only: an edit made after it in the open pack still goes first.
    await fireEvent.input(screen.getByLabelText("Refactor file filter"), { target: { value: "units" } });
    await fireEvent.click(screen.getByTestId("apply-refactor-btn"));
    await fireEvent.input(rawEditor(), { target: { value: crewNamed("Later") } });
    await fireEvent.click(undo());
    expect(rawEditor().value).toBe(crewNamed("Kessler"));
    expect(texts()[1]).toContain("Varga");
    await fireEvent.click(undo());
    expect(texts()[1]).toBe(before[1]);
  });

  it("B-159: a check does not split a batch edit, and Undo refuses to take half of it back", async () => {
    const client = await openTwoStaged();
    const before = texts();
    /** The server's answer: signed, under a new version, with the keys in its own order. */
    const sign = async (id: string, change: (doc: Record<string, unknown>) => void = () => {}) => {
      const sent = lastInvoke(client, "check");
      const { manifest, ...rest } = stagedInStorage().find((f) => f.id === id)!.currentDoc as Record<string, unknown>;
      const pack = { ...rest, manifest: { ...(manifest as object), version: 9, digest: "1".repeat(64) } };
      change(pack);
      client.reply(sent.id, {
        status: "checked", id, repo_path: "crew/ceres.json", refusals: [], pack, digest: "1".repeat(64), cascade: [],
      } as unknown as ContentStudioResponse);
      await waitFor(() => expect(stagedInStorage().find((f) => f.id === id)!.checked).toBe(true));
    };
    await renameKessler();
    await fireEvent.click(screen.getByRole("button", { name: "Check & Sign" }));
    await sign("tacsim.crew.ceres");
    await fireEvent.click(undo());
    expect(texts()).toEqual(before);

    // Something else changed the crew since: neither pack goes back, and the message names the crew.
    await fireEvent.click(screen.getByTestId("apply-refactor-btn"));
    await fireEvent.click(screen.getByRole("button", { name: "Check & Sign" }));
    await sign("tacsim.crew.ceres", (doc) => (doc.note = "changed"));
    const now = texts();
    await fireEvent.click(undo());
    expect(texts()).toEqual(now);
    expect(screen.getByText(/cannot take the batch edit back: tacsim\.crew\.ceres changed/)).toBeTruthy();
  });

  it("B-159: Undo passes a batch that changed since, and takes the batch before it back whole", async () => {
    for (const editBetween of [false, true]) {
      await openTwoStaged(true);
      const before = texts();
      await renameKessler();
      const renamed = texts();
      if (editBetween) await fireEvent.input(rawEditor(), { target: { value: crewNamed("Later") } });
      // The second batch is in the frigate only, which then goes back to its old text.
      await fireEvent.input(screen.getByLabelText("Refactor find text"), { target: { value: "Corvette" } });
      await fireEvent.input(screen.getByLabelText("Refactor replace text"), { target: { value: "Frigate" } });
      await fireEvent.input(screen.getByLabelText("Refactor file filter"), { target: { value: "frigate" } });
      await fireEvent.click(screen.getByTestId("apply-refactor-btn"));
      expect(texts()[1]).toBe(renamed[1]);
      expect(texts()[2]).not.toBe(before[2]);
      await fireEvent.click(screen.getByRole("tab", { name: /Workspace & PR/ }));
      await fireEvent.click(screen.getAllByRole("button", { name: "Revert" })[2]!);
      expect(texts()).toHaveLength(2);

      await fireEvent.click(undo());
      if (editBetween) {
        expect(texts()).toEqual(renamed.slice(0, 2));
        expect(screen.getByText(/Left the last batch edit in place: tacsim\.pack\.frigate changed/)).toBeTruthy();
        await fireEvent.click(undo());
      }
      expect(texts()).toEqual(before.slice(0, 2));
      expect(undo().disabled).toBe(true);
      cleanup();
    }
  });

  it("a file that only followed a reverted one leaves with it, and the studio names it", async () => {
    globalThis.localStorage.clear();
    const client = new FakeStudioClient();
    client.autoRespond = answerReads(SAMPLE_DOCS);
    await openRawCrew(client);
    await fireEvent.input(rawEditor(), { target: { value: crewNamed("Varga") } });
    await fireEvent.click(screen.getByRole("button", { name: "Check & Sign" }));
    const pack = JSON.parse(crewNamed("Varga")) as { manifest: { version: number } };
    const shipped = pack.manifest.version;
    pack.manifest.version = shipped + 1;
    const follower = (version: number, pin: number): JsonValue => ({
      manifest: { id: "tacsim.quests.follower", version, requires: [{ id: "tacsim.crew.ceres", version: pin }] },
      entries: {},
    });
    client.reply(lastInvoke(client, "check").id, {
      status: "checked", id: "tacsim.crew.ceres", repo_path: "crew/ceres.json", refusals: [], pack, digest: "1".repeat(64),
      cascade: [{
        id: "tacsim.quests.follower", repo_path: "quests/follower.json", version: 2, digest: "2".repeat(64),
        pack: follower(2, shipped + 1), baseline: follower(1, shipped),
      }],
    } as unknown as ContentStudioResponse);
    await waitFor(() => expect(stagedInStorage()).toHaveLength(2));
    await fireEvent.click(screen.getByRole("tab", { name: /Workspace & PR/ }));
    await fireEvent.click(screen.getAllByRole("button", { name: "Revert" })[0]!);
    expect(stagedInStorage()).toEqual([]);
    expect(screen.getByText(/Reverted crew\/ceres\.json\..*left too: quests\/follower\.json/)).toBeTruthy();
  });

  it("B-159: a batch edit can still be undone after an edit elsewhere and another pack opened", async () => {
    await openTwoStaged();
    const before = texts();
    await renameKessler("units");
    await fireEvent.input(rawEditor(), { target: { value: crewNamed("Later") } });
    await fireEvent.click(screen.getByRole("tab", { name: /Units/ }));
    await waitFor(() => expect(rawEditor().value).toContain("Varga"));
    await fireEvent.click(undo());
    expect(texts()[1]).toBe(before[1]);
    expect(texts()[0]).toContain("Later");
  });

  it("B-048: does not sign, publish or write over raw text that does not parse yet", async () => {
    const client = new FakeStudioClient();
    client.autoRespond = answerReads(SAMPLE_DOCS);
    await openRawCrew(client);
    await fireEvent.input(rawEditor(), { target: { value: crewNamed("First") } });
    await fireEvent.click(screen.getByRole("button", { name: "Check & Sign" }));
    const sent = lastInvoke(client, "check");
    const half = crewNamed("Second").slice(0, -1);
    await fireEvent.input(rawEditor(), { target: { value: half } });
    client.reply(sent.id, {
      status: "checked", id: "tacsim.crew.ceres", repo_path: "crew/ceres.json", refusals: [],
      pack: JSON.parse(crewNamed("First")), digest: "1".repeat(64), cascade: [],
    });
    await waitFor(() => expect(screen.getByText(/changed while it was checked/)).toBeTruthy());
    expect(rawEditor().value).toBe(half);

    const before = client.invokes.length;
    await fireEvent.click(screen.getByRole("button", { name: "Check & Sign" }));
    await fireEvent.click(screen.getByRole("button", { name: "Publish to Running World" }));
    await fireEvent.keyDown(window, { key: "s", ctrlKey: true });
    expect(client.invokes.length).toBe(before);
    expect(screen.getByRole("alert").textContent).toContain("JSON syntax");
    expect(rawEditor().value).toBe(half);
  });

  it("B-046: keeps a saved workspace that it cannot read, and says so", async () => {
    globalThis.localStorage.setItem(AUTOSAVE_KEY, '{"files": [{"id": "half a sna');
    const client = new FakeStudioClient();
    client.autoRespond = answerReads(SAMPLE_DOCS);
    await openRawCrew(client);
    expect(screen.getByRole("alert").textContent).toContain("could not be restored");

    // The next edit saves its own workspace, and the old text is still there.
    await fireEvent.input(rawEditor(), { target: { value: crewNamed("Second") } });
    expect(stagedInStorage()).toHaveLength(1);
    const kept = Object.keys(globalThis.localStorage).filter((k) => k.startsWith(`${AUTOSAVE_KEY}.unreadable.`));
    expect(kept).toHaveLength(1);
    expect(globalThis.localStorage.getItem(kept[0]!)).toBe('{"files": [{"id": "half a sna');

    // It is still offered after another reload.
    cleanup();
    await openRawCrew(client);
    expect(screen.getByRole("alert").textContent).toContain("could not be restored");

    await fireEvent.click(screen.getByRole("button", { name: "Discard Saved Text" }));
    expect(globalThis.localStorage.getItem(kept[0]!)).toBeNull();
    expect(screen.queryByRole("alert")).toBeNull();
  });

  it("B-046: says when the browser cannot save the workspace", async () => {
    const client = new FakeStudioClient();
    client.autoRespond = answerReads(SAMPLE_DOCS);
    await openRawCrew(client);
    const full = vi.spyOn(Storage.prototype, "setItem").mockImplementation(() => {
      throw new Error("The quota has been exceeded.");
    });
    try {
      await fireEvent.input(rawEditor(), { target: { value: crewNamed("Second") } });
      expect(screen.getByRole("alert").textContent).toContain("quota has been exceeded");
    } finally {
      full.mockRestore();
    }
    await fireEvent.input(rawEditor(), { target: { value: crewNamed("Third") } });
    expect(screen.queryByRole("alert")).toBeNull();
  });

  const STATION = "neighborhood.ceres_freeport";
  const CAST = "tacsim.cast.ceres_freeport";
  const STATION_DOC: JsonValue = {
    manifest: { id: STATION, kind: "neighborhood", version: 4, requires: [], digest: "0".repeat(64) },
    entries: {
      "structure.hub": {
        kind: "structure",
        def: { floors: [{ index: 1, name: "Public Deck", height_m: 4.5, z_offset_m: 0 }] },
      },
      "room.c01_berth": {
        kind: "room",
        def: {
          name: "Berth Gallery", short_desc: "Gallery.", desc: "Long gallery.", kind: "indoor",
          surface: { floor: ["structure.hub", 1] }, footprint: { rect: [[0, 0], [20, 20]] }, details: {},
        },
      },
    },
  };
  const CAST_DOC: JsonValue = {
    manifest: { id: CAST, kind: "campaign_seed", version: 7, requires: [], digest: "0".repeat(64) },
    entries: {
      "npc.kessler": {
        kind: "npc",
        def: { name: "Kessler", tier: "minor", room_pack: STATION, room: "room.c01_berth", profile: { persona: "Old." } },
      },
    },
  };
  const packRow = (id: string, repo_path: string, version: number) => ({
    id, repo_path, family: "station", kind: "campaign_seed", version, entry_count: 1, latched_version: version, retired: false,
  });

  const STATION_CATALOG = {
    ...(SAMPLE_CATALOG as Record<string, JsonValue>),
    packs: [
      ...((SAMPLE_CATALOG as { packs: JsonValue[] }).packs),
      { ...packRow(STATION, "atlas/neighborhood.ceres_freeport.json", 4), kind: "neighborhood" },
      packRow(CAST, "cast/ceres_freeport.json", 7),
    ],
  } as JsonValue;
  const STATION_DOCS: Record<string, [string, JsonValue]> = {
    ...SAMPLE_DOCS,
    [STATION]: ["atlas/neighborhood.ceres_freeport.json", STATION_DOC],
    [CAST]: ["cast/ceres_freeport.json", CAST_DOC],
  };
  const STATION_READS = answerReads(STATION_DOCS, STATION_CATALOG);
  const openStation = async (): Promise<void> => {
    await fireEvent.click(screen.getByRole("tab", { name: /Stations/ }));
    await waitFor(() => expect(screen.getByRole("button", { name: /^NPCs \(/ })).toBeTruthy());
    await fireEvent.click(screen.getByRole("button", { name: /^NPCs \(/ }));
    await waitFor(() => expect(screen.getByText("Kessler")).toBeTruthy());
  };
  const addNpc = async (name: string): Promise<void> => {
    await fireEvent.input(screen.getByPlaceholderText("e.g. Mira Chen"), { target: { value: name } });
    await fireEvent.click(screen.getByRole("button", { name: "Add NPC to Room" }));
  };
  const openDocument = async (id: string, path: string): Promise<void> => {
    await fireEvent.change(screen.getByLabelText("Document:"), { target: { value: id } });
    await waitFor(() => expect(screen.getByRole("button", { name: `Download for Repo (${path})` })).toBeTruthy());
  };

  it("downloads the edited file alone, and names the copy that keeps the old version", async () => {
    const client = new FakeStudioClient();
    const reads = answerReads(SAMPLE_DOCS);
    client.autoRespond = (req) =>
      req.op === "check"
        ? { status: "checked", id: req.id, repo_path: "crew/ceres.json", refusals: [], pack: req.content, digest: "1".repeat(64), cascade: [] }
        : reads(req);
    const saved: string[] = [];
    const click = vi.spyOn(HTMLAnchorElement.prototype, "click").mockImplementation(function (this: HTMLAnchorElement) {
      saved.push(this.download);
    });
    vi.stubGlobal("URL", Object.assign(URL, { createObjectURL: () => "blob:x", revokeObjectURL: () => {} }));
    try {
      await openRawCrew(client);
      await fireEvent.click(screen.getByRole("checkbox", { name: /keep historical/ }));
      await fireEvent.click(screen.getByRole("button", { name: "Download for Repo (crew/ceres.json)" }));
      await waitFor(() => expect(screen.getByText(/cp crew\/ceres\.json crew\/ceres-v\d+\.json/)).toBeTruthy());
      expect(saved).toEqual(["ceres.json"]);
    } finally {
      click.mockRestore();
      vi.unstubAllGlobals();
    }
  });

  it("B-048: a pack published from the map keeps what was edited in another tab meanwhile", async () => {
    // Edited before the check's reply, and between that and the reply to the publish.
    for (const editBefore of ["check", "publish"] as const) {
      globalThis.localStorage.clear();
      const client = new FakeStudioClient();
      client.autoRespond = STATION_READS;
      await openRawCrew(client);
      await openStation();
      await addNpc("Mira Chen");
      const staged = (): JsonValue => stagedInStorage().find((f) => f.id === CAST)!.currentDoc;
      const sentDoc = staged();
      const later = JSON.stringify(sentDoc).replace("Mira Chen", "Mira Later");
      const editInTab = async (): Promise<void> => {
        await fireEvent.click(screen.getByRole("tab", { name: /NPCs & Cast/ }));
        await openDocument(CAST, "cast/ceres_freeport.json");
        await fireEvent.input(rawEditor(), { target: { value: later } });
      };
      const settle = (): Promise<void> => new Promise((done) => setTimeout(done, 0));

      await fireEvent.click(screen.getByRole("button", { name: "Publish Cast Pack" }));
      if (editBefore === "check") await editInTab();
      client.reply(lastInvoke(client, "check").id, {
        status: "checked", id: CAST, repo_path: "cast/ceres_freeport.json", refusals: [], pack: sentDoc, digest: "1".repeat(64), cascade: [],
      });
      await settle();
      const published = client.invokes.filter((i) => i.request.op === "publish");
      expect(published, editBefore).toHaveLength(editBefore === "check" ? 0 : 1);
      if (editBefore === "publish") {
        await editInTab();
        client.reply(published[0]!.id, { status: "published", id: CAST, version: 7, refusals: [], summary: "Published.", pack: sentDoc });
        await settle();
        expect(screen.getByText(/later edits are kept/)).toBeTruthy();
      }
      expect(staged(), editBefore).toEqual(JSON.parse(later));
      expect(JSON.parse(rawEditor().value), editBefore).toEqual(JSON.parse(later));
      cleanup();
    }
  });

  it("B-048: half-typed raw JSON outlives another tab and a reload, and Undo drops it", async () => {
    const client = new FakeStudioClient();
    client.autoRespond = answerReads(SAMPLE_DOCS);
    await openRawCrew(client);
    await fireEvent.input(rawEditor(), { target: { value: crewNamed("First") } });
    const half = crewNamed("Second").slice(0, -1);
    await fireEvent.input(rawEditor(), { target: { value: half } });

    await fireEvent.click(screen.getByRole("tab", { name: /Ships & Units/ }));
    await waitFor(() => expect(rawEditor().value).toContain("tacsim.pack.corvette"));
    // A check of everything must not sign the pack without the text that the author typed.
    await fireEvent.click(screen.getByRole("tab", { name: /Workspace & PR/ }));
    await fireEvent.click(screen.getAllByRole("button", { name: /Check & Sign All|Check All/ })[0]!);
    await waitFor(() => expect(screen.getByRole("alert").textContent).toContain("does not parse yet"));
    expect(client.invokes.some((i) => i.request.op === "check")).toBe(false);
    await fireEvent.click(screen.getByRole("tab", { name: /NPCs & Cast/ }));
    await waitFor(() => expect(rawEditor().value).toBe(half));

    cleanup();
    render(ContentStudio, { props: { app: makeFakeApp(client) } });
    await waitFor(() => expect(rawEditor()?.value).toBe(half));

    // A form edit would throw the text away, or be thrown away by it.
    await fireEvent.click(screen.getByRole("button", { name: /\+ Crew|\+ New Crew|Add Crew/ }));
    expect(screen.getByRole("alert").textContent).toContain("JSON syntax");
    expect(rawEditor().value).toBe(half);
    await fireEvent.click(screen.getByRole("button", { name: "Undo" }));
    expect(rawEditor().value).toBe(crewNamed("First"));
    expect(globalThis.localStorage.getItem(AUTOSAVE_KEY)).not.toContain("raw_drafts");
  });

  it("B-046: two studio windows keep each other's edits", async () => {
    const open = (): { view: ReturnType<typeof within>; editor: () => HTMLTextAreaElement } => {
      const client = new FakeStudioClient();
      client.autoRespond = answerReads(SAMPLE_DOCS);
      const { container } = render(ContentStudio, { props: { app: makeFakeApp(client) } });
      return {
        view: within(container),
        editor: () => container.querySelector("textarea.json-textarea") as HTMLTextAreaElement,
      };
    };
    const show = async (w: ReturnType<typeof open>, tab: RegExp, text: string): Promise<void> => {
      await fireEvent.click(w.view.getByRole("tab", { name: tab }));
      await waitFor(() => expect(w.editor().value).toContain(text));
    };
    const windows = [open(), open()] as const;
    const [one, two] = windows;
    for (const w of windows) {
      await waitFor(() => expect(w.view.getByRole("button", { name: "Download for Repo (crew/ceres.json)" })).toBeTruthy());
      await fireEvent.click(w.view.getByRole("button", { name: "Show Raw JSON" }));
    }
    const unitNamed = (label: string): string => JSON.stringify(UNIT_DOC).replace('"Corvette"', JSON.stringify(label));
    const textOf = (id: string): string => JSON.stringify(stagedInStorage().find((f) => f.id === id)?.currentDoc);

    // No storage event has come yet when the second window saves its first edit.
    await fireEvent.input(one.editor(), { target: { value: crewNamed("Window One") } });
    await show(two, /Ships & Units/, "tacsim.pack.corvette");
    await fireEvent.input(two.editor(), { target: { value: unitNamed("Window Two") } });
    expect(textOf("tacsim.crew.ceres")).toContain("Window One");
    expect(textOf("tacsim.pack.corvette")).toContain("Window Two");

    // The event brings the first window up to date, also with the document it has open.
    const announce = (): boolean => window.dispatchEvent(new StorageEvent("storage", { key: AUTOSAVE_KEY }));
    announce();
    await waitFor(() => expect(one.view.getByText(/Workspace & PR \(2\)/)).toBeTruthy());
    await show(two, /NPCs & Cast/, "Window One");
    await fireEvent.input(two.editor(), { target: { value: crewNamed("Two Again") } });
    announce();
    await waitFor(() => expect(one.editor().value).toContain("Two Again"));

    // Both change the same pack at once: each text is kept, and the author is told.
    await fireEvent.input(one.editor(), { target: { value: crewNamed("From One") } });
    await fireEvent.input(two.editor(), { target: { value: crewNamed("From Two") } });
    expect(textOf("tacsim.crew.ceres")).toContain("From Two");
    expect(two.view.getByRole("alert").textContent).toContain("Another studio window changed the same files");
    const kept = Object.keys(globalThis.localStorage).filter((k) => k.startsWith(`${AUTOSAVE_KEY}.other_window.`));
    expect(kept).toHaveLength(1);
    expect(globalThis.localStorage.getItem(kept[0]!)).toContain("From One");
  });

  it("B-044: an edit of a live publish is compared with the repository's text in a pull request", async () => {
    const client = new FakeStudioClient();
    const reads = answerReads(SAMPLE_DOCS);
    const live = JSON.parse(crewNamed("Live")) as JsonValue;
    client.autoRespond = (req) => {
      if (req.op === "read" && req.id === "repository/tacsim.crew.ceres") return reads({ ...req, id: "tacsim.crew.ceres" });
      const res = reads(req);
      return res?.status === "document" ? { ...res, content: live } : res;
    };
    await openRawCrew(client);
    expect(JSON.parse(rawEditor().value)).toEqual(live);
    expect(screen.getByText(/It was never merged/)).toBeTruthy();
    await fireEvent.input(rawEditor(), { target: { value: crewNamed("Edited") } });
    expect(stagedInStorage()[0]).toMatchObject({ baselineDoc: CREW_DOC });
  });

  it("B-044: after a merge, takes the base branch's text and sends the next edit against it", async () => {
    const path = "crates/tacsim/content/crew/ceres.json";
    const client = new FakeStudioClient();
    client.autoRespond = answerReads(SAMPLE_DOCS);
    await openRawCrew(client);
    await fireEvent.input(rawEditor(), { target: { value: crewNamed("Third") } });

    // The author's "Second" was merged, but the server still reads out the text that it was built with.
    const merged = JSON.parse(crewNamed("Second")) as JsonValue;
    const sent: Array<{ files: Array<{ baseline_sha256?: string; content: string }> }> = [];
    const expected = await computeSha256Hex(formatBaselineForHash(path, merged));
    const fetchFn = vi.spyOn(globalThis, "fetch").mockImplementation(async (_url, init) => {
      const payload = JSON.parse(String(init!.body)) as (typeof sent)[number];
      sent.push(payload);
      const stale = payload.files[0]!.baseline_sha256 !== expected;
      const body = stale
        ? { error: "The base branch has changed.", files: [{ path, status: "upstream_drift", base_content: crewNamed("Second") }] }
        : { ok: true, dry_run: true, branch: "b", base_branch: "main", files_changed: [path], diff: "+x" };
      return new Response(JSON.stringify(body), { status: stale ? 409 : 200 });
    });
    try {
      await fireEvent.click(screen.getByRole("tab", { name: /Workspace & PR/ }));
      const preview = screen.getByRole("button", { name: /Preview Server Diff/ });
      await fireEvent.click(preview);
      await fireEvent.click(await screen.findByRole("button", { name: "Compare With Base Branch" }));
      expect(screen.getByText(/Your text is unchanged/)).toBeTruthy();
      expect(stagedInStorage()[0]).toMatchObject({ baselineDoc: merged, currentDoc: JSON.parse(crewNamed("Third")) });
      await fireEvent.click(preview);
      await waitFor(() => expect(screen.getAllByText(/Dry-run diff generated/).length).toBeGreaterThan(0));
      expect(sent).toHaveLength(2);
      expect(sent[1]!.files[0]!.content).toContain("Third");

      // Later edits start from the base branch's text too, also once this one is reverted.
      await fireEvent.click(screen.getByRole("button", { name: "Revert" }));
      await fireEvent.click(screen.getByRole("tab", { name: /NPCs & Cast/ }));
      expect(rawEditor().value).toContain("Second");
      await fireEvent.input(rawEditor(), { target: { value: crewNamed("Fourth") } });
      expect(stagedInStorage()[0]).toMatchObject({ baselineDoc: merged });
    } finally {
      fetchFn.mockRestore();
    }
  });

  it("B-048: no other tool changes a pack while its raw JSON is half typed", async () => {
    const client = new FakeStudioClient();
    client.autoRespond = STATION_READS;
    await openRawCrew(client);
    await openStation();
    await addNpc("Okafor");
    await fireEvent.click(screen.getByRole("tab", { name: /NPCs & Cast/ }));
    await openDocument(CAST, "cast/ceres_freeport.json");
    const typed = JSON.stringify(CAST_DOC).replace("Kessler", "Typed");
    await fireEvent.input(rawEditor(), { target: { value: typed } });
    await fireEvent.input(rawEditor(), { target: { value: typed.slice(0, -1) } });
    const before = stagedInStorage();

    await fireEvent.click(screen.getByRole("tab", { name: /Stations/ }));
    await waitFor(() => expect(screen.getByRole("button", { name: /^NPCs \(/ })).toBeTruthy());
    await fireEvent.click(screen.getByRole("button", { name: /^NPCs \(/ }));
    await waitFor(() => expect(screen.getByText("Typed")).toBeTruthy());
    await addNpc("Mira Chen");
    expect(screen.getByRole("alert").textContent).toContain("raw JSON that does not parse yet");
    expect(screen.queryByText("Mira Chen")).toBeNull();
    await fireEvent.click(screen.getByRole("button", { name: "Publish Cast Pack" }));
    expect(client.invokes.some((i) => i.request.op === "check")).toBe(false);

    await fireEvent.click(screen.getByRole("button", { name: "New Content Wizard" }));
    await fireEvent.click(screen.getByRole("button", { name: /Storefront Bundle/ }));
    await fireEvent.input(screen.getByLabelText("Station Slug"), { target: { value: "ceres_freeport" } });
    await fireEvent.click(screen.getByRole("button", { name: /Generate & Stage/i }));
    await waitFor(() => expect(screen.getByRole("alert").textContent).toContain("raw JSON that does not parse yet"));
    expect(stagedInStorage()).toEqual(before);
  });

  it("B-048: no prune of unchanged files drops half-typed raw JSON", async () => {
    const doc: JsonValue = { ...(CREW_DOC as Record<string, JsonValue>), kind: "mind_script" };
    const client = new FakeStudioClient();
    client.autoRespond = answerReads({ ...SAMPLE_DOCS, "tacsim.crew.ceres": ["crew/ceres.json", doc] });
    await openRawCrew(client);
    // A new line stages the pack with the text that it was loaded with.
    const same = `${JSON.stringify(doc, null, 2)}\n`;
    const half = `${same}"new_entry": {`;
    await fireEvent.input(rawEditor(), { target: { value: same } });
    await fireEvent.input(rawEditor(), { target: { value: half } });
    await fireEvent.click(screen.getByRole("tab", { name: /Workspace & PR/ }));
    const before = globalThis.localStorage.getItem(AUTOSAVE_KEY);
    expect(before).toContain("new_entry");
    for (const name of [/^Prune Unchanged/, /^Auto-Fix Ready Issues/, /^Prepare PR Workspace/, /^Prepare PR$/]) {
      await fireEvent.click(screen.getAllByRole("button", { name })[0]!);
      expect(globalThis.localStorage.getItem(AUTOSAVE_KEY), String(name)).toBe(before);
      expect(screen.getByRole("alert").textContent).toContain("raw JSON that does not parse yet");
    }
    await fireEvent.click(screen.getByRole("tab", { name: /NPCs & Cast/ }));
    await waitFor(() => expect(rawEditor().value).toBe(half));
  });

  it("Heal All shows its change, applies it when accepted, and one press takes it back (Q-53-21)", async () => {
    const quest = (prerequisite: JsonValue): JsonValue => ({
      kind: "quest",
      def: { npc: "npc.a", title: "A", introduction: "B", completion: "C", destination: "ceres", prerequisite, checkpoints: [] },
    });
    const doc: JsonValue = {
      manifest: { id: "tacsim.crew.ceres", version: 1, kind: "campaign_seed", requires: [] },
      entries: { "quest.one": quest("open"), "quest.two": quest({ completed: { quest: "quest.one" } }) },
    };
    const client = new FakeStudioClient();
    client.autoRespond = answerReads({ ...SAMPLE_DOCS, "tacsim.crew.ceres": ["crew/ceres.json", doc] });
    await openRawCrew(client);
    await fireEvent.input(rawEditor(), { target: { value: `${JSON.stringify(doc, null, 2)}\n` } });
    await fireEvent.click(screen.getByRole("tab", { name: /Workspace & PR/ }));

    await fireEvent.click(screen.getByTestId("workspace-heal-all-btn"));
    expect(screen.getByTestId("heal-preview").textContent).toContain("tacsim.crew.ceres/quest.one");
    expect(stagedInStorage()[0]!.currentDoc).toEqual(doc);

    await fireEvent.click(screen.getByTestId("heal-accept-btn"));
    expect(JSON.stringify(stagedInStorage()[0]!.currentDoc)).toContain("tacsim.crew.ceres/quest.one");

    await fireEvent.click(screen.getByRole("button", { name: "Undo" }));
    expect(stagedInStorage()[0]!.currentDoc).toEqual(doc);
  });

  it("B-047: a publish from the map brings its cascade, and one without a check does not sign", async () => {
    const client = new FakeStudioClient();
    client.autoRespond = STATION_READS;
    await openRawCrew(client);
    await openStation();
    await addNpc("Mira Chen");
    const sent = stagedInStorage().find((f) => f.id === CAST)!.currentDoc;
    const dependent = { manifest: { id: "tacsim.dep", version: 3, requires: [{ id: CAST, version: 7 }] }, entries: {} };
    const settle = (): Promise<void> => new Promise((done) => setTimeout(done, 0));
    await fireEvent.click(screen.getByRole("button", { name: "Publish Cast Pack" }));
    client.reply(lastInvoke(client, "check").id, {
      status: "checked", id: CAST, repo_path: "cast/ceres_freeport.json", refusals: [], pack: sent, digest: "1".repeat(64),
      cascade: [{ id: "tacsim.dep", repo_path: "cast/dep.json", version: 3, digest: "2".repeat(64), pack: dependent, baseline: dependent }],
    });
    await settle();
    client.reply(lastInvoke(client, "publish").id, {
      status: "published", id: CAST, version: 7, refusals: [], summary: "Published.", pack: sent,
    });
    await settle();
    expect(stagedInStorage().map((f) => [f.id, f.checked]).sort()).toEqual([[CAST, true], ["tacsim.dep", true]]);

    // The server raised the version, so the pack is not the one that was checked.
    await addNpc("Tomas Reyes");
    const edited = stagedInStorage().find((f) => f.id === CAST)!.currentDoc as { manifest: Record<string, JsonValue> };
    const raised = { ...edited, manifest: { ...edited.manifest, version: 8 } };
    await fireEvent.click(screen.getByRole("button", { name: "Publish Cast Pack" }));
    client.reply(lastInvoke(client, "check").id, {
      status: "checked", id: CAST, repo_path: "cast/ceres_freeport.json", refusals: [], pack: edited, digest: "3".repeat(64), cascade: [],
    });
    await settle();
    client.reply(lastInvoke(client, "publish").id, {
      status: "published", id: CAST, version: 8, refusals: [], summary: "Published.", pack: raised,
    });
    await settle();
    expect(stagedInStorage().find((f) => f.id === CAST)).toMatchObject({ checked: false, currentDoc: raised });

    // From the editor no check is sent first, so the answer cannot name the packs that must be raised.
    await fireEvent.click(screen.getByRole("tab", { name: /NPCs & Cast/ }));
    await openDocument("tacsim.crew.ceres", "crew/ceres.json");
    await fireEvent.input(rawEditor(), { target: { value: crewNamed("Live") } });
    await fireEvent.click(screen.getByRole("button", { name: "Publish to Running World" }));
    client.reply(lastInvoke(client, "publish").id, {
      status: "published", id: "tacsim.crew.ceres", version: 2, refusals: [], summary: "Out.", pack: JSON.parse(crewNamed("Live")),
    });
    await waitFor(() => expect(screen.getByText("Out.")).toBeTruthy());
    expect(stagedInStorage().find((f) => f.id === "tacsim.crew.ceres")).toMatchObject({ checked: false });
  });

  it("B-046: keeps one copy of the other window's text when the browser cannot save", async () => {
    const client = new FakeStudioClient();
    client.autoRespond = answerReads(SAMPLE_DOCS);
    await openRawCrew(client);
    await fireEvent.input(rawEditor(), { target: { value: crewNamed("Mine") } });
    const theirs = globalThis.localStorage.getItem(AUTOSAVE_KEY)!.replaceAll("Mine", "Theirs");
    globalThis.localStorage.setItem(AUTOSAVE_KEY, theirs);
    const save = Storage.prototype.setItem;
    const clock = vi.spyOn(Date, "now");
    // Nearly full: the small copy fits and the workspace does not.
    const full = vi.spyOn(Storage.prototype, "setItem").mockImplementation(function (this: Storage, key, text) {
      if (key === AUTOSAVE_KEY) throw new Error("The quota has been exceeded.");
      save.call(this, key, text);
    });
    try {
      for (const [at, name] of ["Mine 2", "Mine 3", "Mine 4"].entries()) {
        clock.mockReturnValue(1_000 + at);
        await fireEvent.input(rawEditor(), { target: { value: crewNamed(name) } });
      }
    } finally {
      full.mockRestore();
      clock.mockRestore();
    }
    expect(Object.keys(globalThis.localStorage).filter((k) => k.includes(".other_window."))).toHaveLength(1);
    expect(rawEditor().value).toContain("Mine 4");
  });

  it("B-050: the storefront wizard keeps a cast that was published live, and stops when a read fails", async () => {
    // The catalog lists neither the station nor its cast, as after a live publish that was not merged.
    const run = async (reads: (req: ContentStudioRequest) => ContentStudioResponse | null): Promise<void> => {
      globalThis.localStorage.clear();
      const client = new FakeStudioClient();
      client.autoRespond = reads;
      await openRawCrew(client);
      await fireEvent.click(screen.getByRole("button", { name: "New Content Wizard" }));
      await fireEvent.click(screen.getByRole("button", { name: /Storefront Bundle/ }));
      await fireEvent.input(screen.getByLabelText("Station Slug"), { target: { value: "ceres_freeport" } });
      await fireEvent.click(screen.getByRole("button", { name: /Generate & Stage/i }));
    };
    const docs = answerReads(STATION_DOCS);
    await run(docs);
    await waitFor(() => expect(stagedInStorage().map((f) => f.id)).toContain(CAST));
    const cast = stagedInStorage().find((f) => f.id === CAST)!;
    expect(cast.baselineDoc).toEqual(CAST_DOC);
    expect(JSON.stringify(cast.currentDoc)).toContain('"Kessler"');
    cleanup();

    await run((req) =>
      req.op === "read" && req.id === CAST ? { status: "error", code: "timeout", message: "No answer." } : docs(req),
    );
    await waitFor(() => expect(screen.getByRole("alert").textContent).toContain("could not be loaded (No answer.)"));
    expect(stagedInStorage()).toEqual([]);
  });

  it("a slow assist reply does not change the pack or the NPC opened meanwhile", async () => {
    const twoNpcs = JSON.parse(JSON.stringify(CREW_DOC)) as { entries: Record<string, { kind: string; def: Record<string, string> }> };
    twoNpcs.entries["npc.okafor"] = { kind: "npc", def: { ...twoNpcs.entries["npc.kessler"]!.def, name: "Okafor" } };
    const client = new FakeStudioClient();
    client.autoRespond = answerReads({ ...SAMPLE_DOCS, "tacsim.crew.ceres": ["crew/ceres.json", twoNpcs as unknown as JsonValue] });
    await openRawCrew(client);
    const answer = (patch: JsonValue): void =>
      client.reply(lastInvoke(client, "assist").id, { status: "assisted", patch, model: "m", prompt_hash: "0".repeat(16) });
    const names = (): Record<string, string> =>
      Object.fromEntries(
        Object.entries((stagedInStorage().find((f) => f.id === "tacsim.crew.ceres")!.currentDoc as typeof twoNpcs).entries)
          .map(([id, e]) => [id, e.def.name!]),
      );

    // Another NPC of the same pack: the patch goes to the one that it was asked for.
    await fireEvent.click(screen.getByRole("button", { name: "Apply Brief to Kessler" }));
    const cards = [...document.querySelectorAll<HTMLElement>(".npc-card")];
    await fireEvent.click(cards.find((c) => c.textContent?.includes("Okafor"))!);
    expect(document.querySelector(".npc-card.selected")?.textContent).toContain("Okafor");
    answer({ name: "Kessler Drafted" });
    await waitFor(() => expect(names()).toEqual({ "npc.kessler": "Kessler Drafted", "npc.okafor": "Okafor" }));

    // Another pack: the draft is dropped, and the author is told.
    await fireEvent.click(screen.getByRole("button", { name: "LLM Draft New NPC" }));
    await fireEvent.click(screen.getByRole("tab", { name: /Ships & Units/ }));
    await waitFor(() => expect(rawEditor().value).toContain("tacsim.pack.corvette"));
    answer({ slug: "late", name: "Late" });
    await waitFor(() => expect(screen.getByRole("alert").textContent).toContain("it was dropped"));
    expect(stagedInStorage().map((f) => f.id)).toEqual(["tacsim.crew.ceres"]);
    expect(rawEditor().value).toBe(JSON.stringify(UNIT_DOC, null, 2));
  });

  it("B-013 & B-054: an NPC added on the map outlives another tab and a reload, with its baseline", async () => {
    const client = new FakeStudioClient();
    client.autoRespond = STATION_READS;

    const first = render(ContentStudio, { props: { app: makeFakeApp(client) } });
    await waitFor(() => expect(screen.getByRole("button", { name: "Download for Repo (crew/ceres.json)" })).toBeTruthy());
    await openStation();
    await addNpc("Mira Chen");
    expect(stagedInStorage()[0]).toMatchObject({ id: CAST, baselineDoc: CAST_DOC });

    await fireEvent.click(screen.getByRole("tab", { name: /Workspace & PR/ }));
    await openStation();
    expect(screen.getByText("Mira Chen")).toBeTruthy();

    first.unmount();
    render(ContentStudio, { props: { app: makeFakeApp(client) } });
    await waitFor(() => expect(screen.getByRole("button", { name: "Download for Repo (crew/ceres.json)" })).toBeTruthy());
    await openStation();
    expect(screen.getByText("Mira Chen")).toBeTruthy();
    await addNpc("Second Hand");
    const names = Object.values((stagedInStorage()[0]!.currentDoc as { entries: Record<string, { def: { name: string } }> }).entries)
      .map((e) => e.def.name);
    expect(names.sort()).toEqual(["Kessler", "Mira Chen", "Second Hand"]);
  });

  it("B-047: Check & Sign All goes on until a whole chain of dependents is signed", async () => {
    const pack = (id: string, version: number, requires: Array<[string, number]>, note = ""): JsonValue => ({
      manifest: { id, version, kind: "campaign_seed", digest: "0".repeat(64), requires: requires.map(([r, v]) => ({ id: r, version: v })) },
      entries: { note },
    });
    const file = (id: string, baselineDoc: JsonValue, currentDoc: JsonValue) => ({
      id, repoPath: `cast/${id}.json`, baselineDoc, currentDoc, checked: false, digest: null, refusals: [],
      cascade: false, latchedVersion: null, preserveHistorical: false,
    });
    // `mid` is not staged and arrives with the answer for `z_root`, after `a_top` was put in the queue.
    globalThis.localStorage.setItem(AUTOSAVE_KEY, JSON.stringify({
      schema: 1,
      kind: "rustmush_content_workspace_snapshot",
      files: [
        file("z_root", pack("z_root", 1, []), pack("z_root", 2, [])),
        file("a_top", pack("a_top", 5, [["mid", 1]]), pack("a_top", 5, [["mid", 1]], "edited")),
      ],
    }));
    const client = new FakeStudioClient();
    const reads = answerReads(SAMPLE_DOCS);
    const asked: string[] = [];
    client.autoRespond = (req) => {
      if (req.op !== "check") return reads(req);
      asked.push(req.id);
      return {
        status: "checked", id: req.id, repo_path: `cast/${req.id}.json`, refusals: [], pack: req.content, digest: `d-${req.id}`,
        cascade: req.id === "z_root"
          ? [{ id: "mid", repo_path: "cast/mid.json", version: 2, digest: "d-mid", pack: pack("mid", 2, [["z_root", 2]]), baseline: pack("mid", 1, [["z_root", 1]]) }]
          : [],
      };
    };
    render(ContentStudio, { props: { app: makeFakeApp(client) } });
    await waitFor(() => expect(screen.getByRole("button", { name: "Download for Repo (crew/ceres.json)" })).toBeTruthy());
    await fireEvent.click(screen.getByRole("tab", { name: /Workspace & PR/ }));
    await fireEvent.click(screen.getAllByRole("button", { name: /Check & Sign All|Check All/ })[0]!);
    await waitFor(() => expect(screen.getByText(/Batch Check complete/)).toBeTruthy());

    expect(asked[0]).toBe("a_top");
    expect(asked.at(-1)).toBe("a_top");
    const staged = stagedInStorage();
    expect(staged.map((f) => [f.id, f.checked]).sort()).toEqual([["a_top", true], ["mid", true], ["z_root", true]]);
    const top = staged.find((f) => f.id === "a_top")!.currentDoc as { manifest: { version: number; requires: unknown } };
    expect(top.manifest).toMatchObject({ version: 6, requires: [{ id: "mid", version: 2 }] });
  });

  /** Check the open crew pack. The answer names one dependent, and refuses the pack if `refusal` is given. */
  async function checkCrew(client: FakeStudioClient, refusal?: string): Promise<void> {
    await fireEvent.click(screen.getByRole("button", { name: "Check & Sign" }));
    const sent = lastInvoke(client, "check");
    const dependent = { manifest: { id: "tacsim.dep", version: 3, requires: [] }, entries: {} };
    client.reply(sent.id, {
      status: "checked", id: "tacsim.crew.ceres", repo_path: "crew/ceres.json", refusals: refusal ? [refusal] : [],
      pack: (sent.request as { content: JsonValue }).content, digest: "1".repeat(64),
      cascade: [{ id: "tacsim.dep", repo_path: "cast/dep.json", version: 3, digest: "2".repeat(64), pack: dependent, baseline: dependent }],
    } as unknown as ContentStudioResponse);
    await waitFor(() => expect(screen.getByText(/Cascade notice/)).toBeTruthy());
  }
  const checkPill = () => document.querySelector("[data-check-status]")!.getAttribute("data-check-status");

  it("B-382: a staged pack opens without the cascade notice and the status of the pack before it", async () => {
    const client = await openTwoStaged();
    await checkCrew(client);
    expect(screen.getByText(/^Signed crew\/ceres\.json/)).toBeTruthy();
    await fireEvent.click(screen.getByRole("tab", { name: /Ships & Units/ }));
    await waitFor(() => expect(rawEditor().value).toContain("tacsim.pack.corvette"));
    expect(screen.queryByText(/Cascade notice/)).toBeNull();
    expect(screen.queryByText(/^Signed/)).toBeNull();
  });

  it("B-386: a pack that is reverted, generated or changed in a batch shows no check of its older text", async () => {
    const noCheckShown = (pill: string): void => {
      expect(checkPill()).toBe(pill);
      expect(screen.queryByText(/Canonical SHA-256/)).toBeNull();
      expect(screen.queryByText(/Cascade notice/)).toBeNull();
      expect(screen.queryByText("no such room")).toBeNull();
    };
    const checkEdited = async (): Promise<FakeStudioClient> => {
      globalThis.localStorage.clear();
      const client = new FakeStudioClient();
      client.autoRespond = answerReads(SAMPLE_DOCS);
      await openRawCrew(client);
      await fireEvent.input(rawEditor(), { target: { value: crewNamed("Kessler Two") } });
      await checkCrew(client, "no such room");
      expect(checkPill()).toBe("refused");
      expect(screen.getByText(/Canonical SHA-256/)).toBeTruthy();
      return client;
    };
    await checkEdited();
    await fireEvent.click(screen.getByRole("tab", { name: /Workspace & PR/ }));
    // The dependent is listed first.
    await fireEvent.click(screen.getAllByRole("button", { name: "Revert" })[1]!);
    noCheckShown("clean");
    cleanup();

    await checkEdited();
    await fireEvent.click(screen.getByRole("button", { name: "New Content Wizard" }));
    await fireEvent.click(screen.getByRole("button", { name: /Generate & Stage/i }));
    noCheckShown("unchecked");
    cleanup();

    await checkEdited();
    await renameKessler();
    noCheckShown("unchecked");
    cleanup();

    // An edit keeps the refusals, which the author works through. Undo and Redo show another text.
    const client = await checkEdited();
    await fireEvent.input(rawEditor(), { target: { value: crewNamed("Kessler Three") } });
    expect(screen.queryByText(/Canonical SHA-256/)).toBeNull();
    expect(screen.queryByText(/Cascade notice/)).toBeNull();
    expect(screen.getByText("no such room")).toBeTruthy();
    await fireEvent.click(undo());
    noCheckShown("unchecked");
    await checkCrew(client, "no such room");
    await fireEvent.click(screen.getByRole("button", { name: "Redo" }));
    noCheckShown("unchecked");
  });

  it("B-386: a field edited in a form drops the digest and the cascade of the check before it", async () => {
    const client = await openTwoStaged();
    await checkCrew(client);
    expect(screen.getByText(/Canonical SHA-256/)).toBeTruthy();
    await fireEvent.input(screen.getByLabelText(/^Display Name/), { target: { value: "Kessler Four" } });
    expect(checkPill()).toBe("unchecked");
    expect(screen.queryByText(/Canonical SHA-256/)).toBeNull();
    expect(screen.queryByText(/Cascade notice/)).toBeNull();
  });

  it("B-387: a reconciled version collision keeps the old version as a -vN copy, and Undo drops it", async () => {
    const catalog = JSON.parse(JSON.stringify(SAMPLE_CATALOG)) as { audit: { drift: JsonValue[] } };
    catalog.audit.drift.push({
      pack_id: "tacsim.crew.ceres", repo_path: "crew/ceres.json", shipped_version: 1, live_version: 2, status: "version_drift",
    });
    const client = new FakeStudioClient();
    client.autoRespond = answerReads(SAMPLE_DOCS, catalog as unknown as JsonValue);
    await openRawCrew(client);
    await fireEvent.input(rawEditor(), { target: { value: crewNamed("Varga") } });
    await fireEvent.click(screen.getByRole("tab", { name: /Workspace & PR/ }));
    await fireEvent.click(screen.getByTestId("reconcile-drift-btn"));
    const paths = () => buildStagedPrFiles(stagedInStorage() as unknown as StagedWorkspaceFile[]).map((f) => f.path.split("/").pop());
    expect(stagedInStorage()[0]!.currentDoc).toMatchObject({ manifest: { version: 3 } });
    expect(paths()).toEqual(["ceres.json", "ceres-v1.json"]);
    expect((screen.getByLabelText(/keep historical/) as HTMLInputElement).checked).toBe(true);
    await fireEvent.click(undo());
    expect(paths()).toEqual(["ceres.json"]);
  });

  it("B-388: a quick-create button opens the wizard for its own room, also while another one is open", async () => {
    const room = (id: string, name: string) => ({ id, name, zone: "public", tags: [], details: ["price board"] });
    const catalog = {
      ...(SAMPLE_CATALOG as Record<string, JsonValue>),
      stations: [
        { pack_id: "neighborhood.aaa", name: "Aaa", version: 1, latched_version: null, rooms: [room("room.a", "Room A")] },
        { pack_id: "neighborhood.vesta", name: "Vesta", version: 1, latched_version: null, rooms: [room("room.v1", "Dock"), room("room.v2", "Mess")] },
      ],
    } as JsonValue;
    const client = new FakeStudioClient();
    client.autoRespond = answerReads(SAMPLE_DOCS, catalog);
    const app = { client, roomView: { name: "Mess", contents: [], ambient: {} } } as unknown as GameApp;
    render(ContentStudio, { props: { app } });
    await fireEvent.click(await screen.findByRole("button", { name: "New Content Wizard" }));
    await fireEvent.click(await screen.findByTestId("inworld-quick-create-quest"));
    expect((screen.getByLabelText("Checkpoint Room ID") as HTMLInputElement).value).toBe("room.v2");
    expect(document.querySelector<HTMLInputElement>('[list="wiz-quest-station-packs"]')!.value).toBe("neighborhood.vesta");
  });
});
