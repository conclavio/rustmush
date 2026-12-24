// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, waitFor } from "@testing-library/svelte";
import ContentStudio from "./ContentStudio.svelte";
import type { GameApp } from "$lib/game.svelte";
import type { ContentStudioRequest, ContentStudioResponse, JsonValue } from "$lib/proto";
import { buildTabDocumentPickerList, inferStudioTabForPack, type PackSummary } from "$lib/content/store";
import { buildPreflightPrFiles } from "$lib/content/workspace-pr";

function createMockApp(
  responder: (req: ContentStudioRequest) => ContentStudioResponse,
): { app: GameApp; requests: ContentStudioRequest[] } {
  const listeners = new Map<string, Array<(env: unknown) => void>>();
  const requests: ContentStudioRequest[] = [];
  let nextId = 1;
  const client = {
    on(event: string, cb: (env: unknown) => void) {
      const list = listeners.get(event) ?? [];
      list.push(cb);
      listeners.set(event, list);
      return () => {
        const cur = listeners.get(event) ?? [];
        listeners.set(
          event,
          cur.filter((fn) => fn !== cb),
        );
      };
    },
    invoke(payload: { service: string; request: ContentStudioRequest }) {
      const id = nextId++;
      requests.push(payload.request);
      const response: ContentStudioResponse =
        payload.request.op === "read" && payload.request.id.startsWith("repository/")
          ? { status: "error", code: "not_found", message: "The repository holds no other text." }
          : responder(payload.request);
      queueMicrotask(() => {
        for (const cb of listeners.get("invoke_result") ?? []) {
          cb({
            d: {
              id,
              result: {
                service: payload.service,
                result: response,
              },
            },
          });
        }
      });
      return id;
    },
  };
  return {
    app: { client, session: { character: null }, roomView: null } as unknown as GameApp,
    requests,
  };
}

describe("ContentStudio shell routing, workspace sync, and shortcuts", () => {
  it("infers owning tabs for shipped and newly staged packs and merges staged files into picker", () => {
    const packs: PackSummary[] = [
      {
        id: "neighborhood.ceres_freeport",
        repo_path: "atlas/neighborhood.ceres_freeport.json",
        family: "corridor",
        kind: "neighborhood",
        version: 4,
        entry_count: 10,
        latched_version: 4,
        retired: false,
      },
      {
        id: "tacsim.crew.ceres",
        repo_path: "crew/ceres.json",
        family: "npc",
        kind: "campaign_seed",
        version: 1,
        entry_count: 2,
        latched_version: 1,
        retired: false,
      },
    ];

    expect(inferStudioTabForPack("neighborhood.vesta_outpost", "atlas\\neighborhood.vesta_outpost.json")).toBe(
      "stations",
    );
    expect(inferStudioTabForPack("tacsim.unit.clipper_mk1", "units/clipper_mk1.json")).toBe("units");
    expect(inferStudioTabForPack("look.vanguard", "crates/mush-pixel/looks/vanguard.json")).toBe("looks");
    expect(inferStudioTabForPack("tacsim.quests.demo", "quests/demo.json")).toBe("quests");
    expect(inferStudioTabForPack("tacsim.crew.ceres", "", "", packs)).toBe("npcs");
    expect(inferStudioTabForPack("tacsim.relay.luna", "relays/luna.json")).toBe("corridor");
    expect(inferStudioTabForPack("tacsim.weapons.rail", "weapons/rail.json")).toBe("components");

    const merged = buildTabDocumentPickerList(
      packs,
      [
        { id: "neighborhood.vesta_outpost", repoPath: "atlas/neighborhood.vesta_outpost.json" },
        { id: "tacsim.crew.ceres", repoPath: "crew/ceres.json" },
      ],
      "stations",
    );
    expect(merged.map((m) => m.id)).toEqual([
      "neighborhood.vesta_outpost",
      "neighborhood.ceres_freeport",
    ]);
    expect(merged[0]?.isNew).toBe(true);
    expect(merged[1]?.staged).toBe(false);

    const preflight = buildPreflightPrFiles([
      {
        id: "tacsim.passengers.stickney",
        repoPath: "passengers/stickney.json",
        baselineDoc: { version: 2 },
        currentDoc: { version: 3 },
        checked: true,
        digest: "abc",
        refusals: [],
        cascade: false,
        latchedVersion: 2,
        preserveHistorical: true,
      },
    ]);
    expect(preflight.map((p) => p.path)).toEqual([
      "crates/tacsim/content/passengers/stickney.json",
      "crates/tacsim/content/passengers/stickney_v2.json",
    ]);
  });

  it("syncs Undo/Redo with workspace, handles Ctrl+S/Ctrl+Z/Escape, and jumps from Workspace back to owning tab", async () => {
    globalThis.localStorage?.clear();
    const baseDoc: JsonValue = {
      manifest: { id: "tacsim.crew.ceres", version: 1, kind: "campaign_seed", requires: [] },
      entries: {
        "npc.kessler": {
          kind: "npc",
          def: {
            name: "Kessler",
            room: "room.c10_slack_line",
            room_pack: "neighborhood.ceres_freeport",
            profile: { persona: "Steady veteran." },
          },
        },
      },
    };

    const { app, requests } = createMockApp((req) => {
      if (req.op === "catalog") {
        return {
          status: "catalog",
          catalog: {
            ports: [],
            stations: [],
            npcs: [],
            lore_pools: [],
            goods: [],
            units: [],
            looks: [],
            models: [],
            interfaces: ["hire"],
            command_refs: ["+sortie"],
            space_clusters: [],
            outer_bodies: [],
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
            ],
          },
        };
      }
      if (req.op === "read") {
        return {
          status: "document",
          id: "tacsim.crew.ceres",
          repo_path: "crew/ceres.json",
          latched_version: 1,
          retired: false,
          content: JSON.parse(JSON.stringify(baseDoc)) as JsonValue,
        };
      }
      if (req.op === "check") {
        return {
          status: "checked",
          id: req.id,
          repo_path: "crew/ceres.json",
          refusals: [],
          digest: "0123456789abcdef0123456789abcdef",
          pack: req.content,
          cascade: [],
        };
      }
      return { status: "error", code: "unsupported", message: "unsupported" };
    });

    const { getByRole, getByText, container } = render(ContentStudio, { props: { app } });

    await waitFor(() => {
      expect(requests.some((r) => r.op === "read")).toBe(true);
    });

    // Show Raw JSON and edit Kessler -> Kessler-II
    await fireEvent.click(getByText("Show Raw JSON"));
    const rawBox = container.querySelector("textarea.json-textarea") as HTMLTextAreaElement;
    expect(rawBox).toBeTruthy();
    await fireEvent.input(rawBox, {
      target: { value: rawBox.value.replace("Kessler", "Kessler-II") },
    });

    // Undo via Undo button: B-70 unstages the zero-diff file back to clean baseline and clears autosave
    await fireEvent.click(getByRole("button", { name: "Undo" }));
    const autosaveAfterUndo = globalThis.localStorage?.getItem(
      "rustmush.content_studio.workspace_autosave.v1",
    );
    expect(autosaveAfterUndo).toBeNull();
    expect(getByRole("tab", { name: /Workspace & PR \(0\)/ })).toBeTruthy();

    // Redo via Ctrl+Y: Kessler-II is re-staged into workspace autosave (separate from explicit snapshots)
    await fireEvent.keyDown(window, { key: "y", ctrlKey: true });
    const autosaveAfterRedo = globalThis.localStorage?.getItem(
      "rustmush.content_studio.workspace_autosave.v1",
    );
    expect(autosaveAfterRedo).toContain("Kessler-II");

    // Ctrl+S triggers Check & Sign
    await fireEvent.keyDown(window, { key: "s", ctrlKey: true });
    await waitFor(() => {
      expect(requests.some((r) => r.op === "check")).toBe(true);
    });

    // Switch to Workspace tab, then click Open on staged file -> switches back to NPCs tab!
    await fireEvent.click(getByRole("tab", { name: /Workspace & PR/ }));
    expect(getByRole("tab", { name: /Workspace & PR/ }).getAttribute("aria-selected")).toBe("true");
    await fireEvent.click(getByRole("button", { name: "Open" }));
    expect(getByRole("tab", { name: /NPCs & Cast/ }).getAttribute("aria-selected")).toBe("true");

    // Open Global Search via Ctrl+K and close via Escape
    await fireEvent.keyDown(window, { key: "k", ctrlKey: true });
    expect(getByRole("dialog", { name: /Global cross-pack search/i })).toBeTruthy();
    await fireEvent.keyDown(window, { key: "Escape" });
    expect(container.querySelector('[role="dialog"]')).toBeNull();
    vi.restoreAllMocks();
  });
});
