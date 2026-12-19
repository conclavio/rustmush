// @vitest-environment jsdom
import { afterEach, beforeEach, describe, expect, it } from "vitest";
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
});
