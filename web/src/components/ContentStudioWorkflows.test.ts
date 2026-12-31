// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, waitFor } from "@testing-library/svelte";
import ContentStudio from "./ContentStudio.svelte";
import type { GameApp } from "$lib/game.svelte";
import type { ContentStudioRequest, ContentStudioResponse, JsonValue } from "$lib/proto";

function createStudioMockApp(
  responder: (req: ContentStudioRequest) => ContentStudioResponse,
  roomView: unknown = null,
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
    app: { client, session: { character: null }, roomView } as unknown as GameApp,
    requests,
  };
}

const STATION_DOC: JsonValue = {
  manifest: {
    id: "neighborhood.ceres_freeport",
    version: 4,
    kind: "neighborhood",
    requires: [],
    digest: "0".repeat(64),
  },
  entries: {
    "structure.hub": {
      kind: "structure",
      def: { floors: [{ index: 0, name: "Main Deck", height_m: 4, z_offset_m: 0 }] },
    },
    "room.c01_berth": {
      kind: "room",
      def: {
        name: "Berth Gallery",
        short_desc: "Gallery.",
        desc: "A quiet berth gallery with docked freighters visible beyond the glass.",
        kind: "indoor",
        markers: ["port.dock"],
        surface: { floor: ["structure.hub", 0] },
        footprint: { rect: [[100, 100], [130, 120]] },
        details: {},
      },
    },
  },
};

const UNIT_DOC: JsonValue = {
  manifest: { id: "tacsim.unit.line_tank", version: 1, kind: "rules_definition", requires: [] },
  entries: {
    "tacsim.unit.line_tank": {
      kind: "unit",
      def: {
        label: "Line Tank",
        mobility: { kind: "tracked", max_speed_cm_s: 1200 },
        sections: [{ id: "hull", internals: 200, facets: [{ id: "front", armor: 300 }] }],
        components: [],
      },
    },
  },
};

function makeCatalogResponse(): ContentStudioResponse {
  return {
    status: "catalog",
    catalog: {
      ports: [],
      stations: [
        {
          pack_id: "neighborhood.ceres_freeport",
          version: 4,
          latched_version: 4,
          rooms: [{ id: "room.c01_berth", name: "Berth Gallery", zone: "", tags: [], details: [] }],
        },
      ],
      npcs: [],
      lore_pools: [],
      goods: [],
      units: [
        {
          pack_id: "tacsim.unit.line_tank",
          repo_path: "units/line_tank.json",
          unit_id: "tacsim.unit.line_tank",
          label: "Line Tank",
          class: "armour",
          is_ship: false,
          total_armor: 300,
          total_internals: 200,
          section_count: 1,
          weapon_count: 0,
          interior_room_count: 0,
          dry_mass_t: 45,
        },
      ],
      looks: [],
      models: [],
      interfaces: ["hire"],
      command_refs: ["+sortie"],
      space_clusters: [],
      outer_bodies: [],
      packs: [
        {
          id: "neighborhood.ceres_freeport",
          repo_path: "atlas/neighborhood.ceres_freeport.json",
          family: "station",
          kind: "neighborhood",
          version: 4,
          entry_count: 2,
          latched_version: 4,
          retired: false,
        },
        {
          id: "tacsim.unit.line_tank",
          repo_path: "units/line_tank.json",
          family: "unit",
          kind: "rules_definition",
          version: 1,
          entry_count: 1,
          latched_version: 1,
          retired: false,
        },
      ],
    },
  };
}

describe("ContentStudio full user workflows", () => {
  it("clones an active pack, stages it in Workspace, checks, and publishes with cascade handling", async () => {
    globalThis.localStorage?.clear();
    let checkCalls = 0;
    const { app, requests } = createStudioMockApp((req) => {
      if (req.op === "catalog") return makeCatalogResponse();
      if (req.op === "read") {
        if (req.id === "tacsim.unit.line_tank") {
          return {
            status: "document",
            id: req.id,
            repo_path: "units/line_tank.json",
            latched_version: 1,
            retired: false,
            content: JSON.parse(JSON.stringify(UNIT_DOC)) as JsonValue,
          };
        }
        return {
          status: "document",
          id: "neighborhood.ceres_freeport",
          repo_path: "atlas/neighborhood.ceres_freeport.json",
          latched_version: 4,
          retired: false,
          content: JSON.parse(JSON.stringify(STATION_DOC)) as JsonValue,
        };
      }
      if (req.op === "check") {
        checkCalls++;
        return {
          status: "checked",
          id: req.id,
          repo_path: req.id.includes("unit") ? "units/line_tank.json" : "atlas/neighborhood.ceres_freeport.json",
          refusals: [],
          digest: "a".repeat(64),
          pack: req.content,
          cascade: checkCalls === 1 ? [{ id: "tacsim.cast.ceres_freeport", repo_path: "cast/ceres_freeport.json" }] : [],
        };
      }
      if (req.op === "publish") {
        return {
          status: "published",
          id: req.id,
          version: 5,
          summary: `Published ${req.id} v5 to live world.`,
          refusals: [],
          pack: req.content,
        };
      }
      return { status: "error", code: "unsupported", message: "unsupported" };
    });

    const { getByRole, getByPlaceholderText, getByText } = render(ContentStudio, { props: { app } });

    await waitFor(() => {
      expect(requests.some((r) => r.op === "read")).toBe(true);
    });

    // Switch to Ships & Units tab -> loads unit pack
    await fireEvent.click(getByRole("tab", { name: /Ships & Units/i }));
    await waitFor(() => {
      expect(requests.some((r) => r.op === "read" && r.id === "tacsim.unit.line_tank")).toBe(true);
    });

    // Open Clone Active bar and stage a cloned unit
    await fireEvent.click(getByRole("button", { name: "Clone Active" }));
    const slugInput = getByPlaceholderText(/new_slug/i);
    await fireEvent.input(slugInput, { target: { value: "line_tank_mk2" } });
    await fireEvent.input(getByPlaceholderText(/Optional display label/i), {
      target: { value: "Line Tank Mk2" },
    });
    await fireEvent.click(getByRole("button", { name: "Stage Cloned File" }));

    await waitFor(() => {
      expect(getByRole("tab", { name: /Workspace & PR \(1\)/i })).toBeTruthy();
    });

    // Live check status pill shows "Modified · Unchecked" and clicking it triggers Check & Sign!
    const statusPill = getByRole("button", { name: /Server check status: Modified · Unchecked/i });
    expect(statusPill.getAttribute("data-check-status")).toBe("unchecked");
    await fireEvent.click(statusPill);
    await waitFor(() => {
      expect(getByText(/Cascade notice:/i)).toBeTruthy();
      expect(getByRole("button", { name: "Review in PR Workspace" })).toBeTruthy();
      expect(getByRole("button", { name: "Open tacsim.cast.ceres_freeport" })).toBeTruthy();
      expect(getByRole("button", { name: /Server check status: Server Checked \(aaaaaaaa\)/i })).toBeTruthy();
    });

    // Publish to Running World -> invokes publish RPC and shows status banner
    await fireEvent.click(getByRole("button", { name: "Publish to Running World" }));
    await waitFor(() => {
      expect(requests.some((r) => r.op === "publish")).toBe(true);
      expect(getByText(/Published .* to live world/i)).toBeTruthy();
    });

    // Switch to Workspace tab, run Check & Sign All, then Revert All
    await fireEvent.click(getByRole("tab", { name: /Workspace & PR/i }));
    const checkAllBtn = getByRole("button", { name: /Check & Sign All/i });
    await fireEvent.click(checkAllBtn);
    await waitFor(() => {
      expect(checkCalls).toBeGreaterThanOrEqual(2);
    });

    await fireEvent.click(getByRole("button", { name: /Revert All/i }));
    await waitFor(() => {
      expect(getByRole("tab", { name: /Workspace & PR \(0\)/i })).toBeTruthy();
    });
    vi.restoreAllMocks();
  });

  it("displays refusal alerts, handles invalid raw JSON edits, and runs New Content Wizard + in-world room shortcut", async () => {
    globalThis.localStorage?.clear();
    const { app, requests } = createStudioMockApp(
      (req) => {
        if (req.op === "catalog") return makeCatalogResponse();
        if (req.op === "read") {
          return {
            status: "document",
            id: req.id,
            repo_path: "atlas/neighborhood.ceres_freeport.json",
            latched_version: 4,
            retired: false,
            content: JSON.parse(JSON.stringify(STATION_DOC)) as JsonValue,
          };
        }
        if (req.op === "check") {
          return {
            status: "checked",
            id: req.id,
            repo_path: "atlas/neighborhood.ceres_freeport.json",
            refusals: ["room.c01_berth: footprint out of bounds"],
            digest: "",
            pack: req.content,
            cascade: [],
          };
        }
        return { status: "error", code: "unsupported", message: "unsupported" };
      },
      {
        name: "Berth Gallery",
        exits: [],
        contents: [],
      },
    );

    const { getByRole, getByText, container } = render(ContentStudio, { props: { app } });

    await waitFor(() => {
      expect(requests.some((r) => r.op === "read")).toBe(true);
    });

    // In-world shortcut chip renders for current room and can be clicked
    const roomChip = getByRole("button", { name: /Edit Current Room: Berth Gallery/i });
    await fireEvent.click(roomChip);

    // Check & Sign surfacing server refusals renders refusal alert list
    await waitFor(() => expect(getByRole("button", { name: /^Download for Repo \(atlas/ })).toBeTruthy());
    await fireEvent.click(getByRole("button", { name: "Check & Sign" }));
    await waitFor(() => {
      expect(getByText(/Validation refusals \(1\)/i)).toBeTruthy();
      expect(getByText(/footprint out of bounds/i)).toBeTruthy();
    });

    // Invalid raw JSON shows parse error alert without crashing
    await fireEvent.click(getByText("Show Raw JSON"));
    const rawBox = container.querySelector("textarea.json-textarea") as HTMLTextAreaElement;
    await fireEvent.input(rawBox, { target: { value: "{ broken json" } });
    expect(container.querySelector(".banner.error")).toBeTruthy();

    // Open New Content Wizard and close it via button
    await fireEvent.click(getByRole("button", { name: "New Content Wizard" }));
    expect(getByRole("button", { name: "Close Wizard" })).toBeTruthy();
    await fireEvent.click(getByRole("button", { name: "Close Wizard" }));
    expect(getByRole("button", { name: "New Content Wizard" })).toBeTruthy();
    vi.restoreAllMocks();
  });
});
