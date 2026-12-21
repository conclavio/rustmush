// @vitest-environment jsdom
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/svelte";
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
    const auto = this.autoRespond?.(payload.request) ?? null;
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
  const stagedInStorage = (): Array<{ id: string; checked: boolean; currentDoc: JsonValue; baselineDoc: JsonValue | null }> =>
    JSON.parse(globalThis.localStorage.getItem(AUTOSAVE_KEY) ?? '{"files":[]}').files;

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
});
