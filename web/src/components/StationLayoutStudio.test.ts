// @vitest-environment jsdom
import { afterEach, describe, expect, it, vi } from "vitest";
import { type RenderResult, cleanup, fireEvent, render, waitFor } from "@testing-library/svelte";
import { SUITE_SCOPE_NOTE } from "$lib/content/shipped-guns";
import { parseCatalog } from "$lib/content/store";
import type { JsonValue } from "$lib/proto";
import StationLayoutStudio from "./StationLayoutStudio.svelte";

/** A 300 m square hull: the ground every station here stands on. */
const HULL = [[0, 0], [300, 0], [300, 300], [0, 300]];

function makeStationDoc(): JsonValue {
  return {
    manifest: {
      id: "neighborhood.ceres_freeport",
      kind: "neighborhood",
      version: 4,
      requires: [{ id: "region.ceres_freeport", version: 1 }],
      digest: "0".repeat(64),
    },
    entries: {
      neighborhood: {
        kind: "neighborhood",
        def: {
          name: "Ceres Freeport",
          region: "region.ceres_freeport",
          locality: "locality.ceres_freeport",
          setting: "station",
          footprint: HULL,
          room_budget: { target: 4, maximum: 8 },
        },
      },
      "site.freeport_hub": {
        kind: "site",
        def: { name: "Freeport Hub", site_kind: "site.transit", footprint: HULL },
      },
      "structure.freeport_hub": {
        kind: "structure",
        def: {
          site: "site.freeport_hub",
          footprint: HULL,
          floors: [
            { index: 0, name: "Freight Deck", height_m: 6, z_offset_m: 0 },
            { index: 1, name: "Public Deck", height_m: 4.5, z_offset_m: 6 },
          ],
        },
      },
      "room.c01_berth": {
        kind: "room",
        def: {
          name: "Visiting Berth Gallery",
          short_desc: "Gallery over berths.",
          desc: "Long gallery.",
          kind: "indoor",
          markers: ["port.dock"],
          surface: { floor: ["structure.freeport_hub", 1] },
          footprint: { rect: [[110, 110], [210, 125]] },
          details: {},
        },
      },
      "room.c03_arrivals": {
        kind: "room",
        def: {
          name: "Port Watch Arrivals",
          short_desc: "Arrivals hall.",
          desc: "Customs desk.",
          kind: "indoor",
          surface: { floor: ["structure.freeport_hub", 1] },
          footprint: { rect: [[110, 125], [140, 150]] },
          details: {},
        },
      },
      "exit.c01_c03": {
        kind: "exit",
        def: {
          from: "room.c01_berth",
          to: "room.c03_arrivals",
          names: ["Arrivals <N>;n", "Berth <S>;s"],
          portal: { mode: "door" },
        },
      },
    },
  };
}

describe("StationLayoutStudio component", () => {
  it("renders multi-deck blueprint rooms, allows deck creation, and emits structured mutations", async () => {
    const onChange = vi.fn();
    const { getByText, getByPlaceholderText } = render(StationLayoutStudio, {
      props: {
        documentJson: makeStationDoc(),
        catalog: null,
        rpc: null,
        onChange,
      },
    });

    expect(getByText("Deck 1: Public Deck (+6m)")).toBeTruthy();
    expect(getByText("Visiting Berth Gallery")).toBeTruthy();
    expect(getByText("Port Watch Arrivals")).toBeTruthy();

    // Add a new deck via toolbar
    const deckInput = getByPlaceholderText("New deck name");
    await fireEvent.input(deckInput, { target: { value: "Office Deck" } });
    await fireEvent.click(getByText("+ Deck"));
    expect(onChange).toHaveBeenCalledTimes(1);
    const updatedDoc = onChange.mock.calls[0]?.[0] as Record<string, unknown>;
    const entries = updatedDoc.entries as Record<string, Record<string, unknown>>;
    const structDef = entries["structure.freeport_hub"]?.def as Record<string, unknown>;
    expect((structDef.floors as unknown[]).length).toBe(3);

    // Add a counter feature to selected room
    await fireEvent.click(getByText("Add Counter"));
    expect(onChange).toHaveBeenCalledTimes(2);
  });

  it("previews room drags without spamming Undo history and jumps across decks via room selector", async () => {
    const doc = makeStationDoc() as Record<string, unknown>;
    const entries = doc.entries as Record<string, unknown>;
    entries["room.c00_cargo"] = {
      kind: "room",
      def: {
        name: "Freight Vault",
        short_desc: "Cargo hold.",
        desc: "Lower freight vault.",
        kind: "indoor",
        surface: { floor: ["structure.freeport_hub", 0] },
        footprint: { rect: [[110, 110], [160, 130]] },
        details: {},
      },
    };

    const onChange = vi.fn();
    const { container, getByLabelText, getByText } = render(StationLayoutStudio, {
      props: {
        documentJson: doc as JsonValue,
        catalog: null,
        rpc: null,
        onChange,
      },
    });

    const svg = container.querySelector("svg.blueprint-svg") as SVGSVGElement;
    expect(svg).toBeTruthy();
    svg.getBoundingClientRect = () =>
      ({
        left: 0,
        top: 0,
        width: 200,
        height: 200,
        right: 200,
        bottom: 200,
        x: 0,
        y: 0,
        toJSON: () => ({}),
      }) as DOMRect;

    const firstRoomGroup = container.querySelector("g.room-group") as SVGGElement;
    expect(firstRoomGroup).toBeTruthy();

    // Pointer down + 3 pointer moves must NOT invoke onChange mid-drag
    await fireEvent.pointerDown(firstRoomGroup, { clientX: 50, clientY: 50 });
    await fireEvent.pointerMove(svg, { clientX: 65, clientY: 50 });
    await fireEvent.pointerMove(svg, { clientX: 80, clientY: 50 });
    await fireEvent.pointerMove(svg, { clientX: 95, clientY: 50 });
    expect(onChange).toHaveBeenCalledTimes(0);

    // Releasing commits exactly ONE edit for the whole drag
    await fireEvent.pointerUp(svg);
    expect(onChange).toHaveBeenCalledTimes(1);

    // Jump to Freight Vault on Deck 0 via cross-deck quick jump
    const jumpSelect = getByLabelText("Jump to room across decks") as HTMLSelectElement;
    await fireEvent.change(jumpSelect, { target: { value: "room.c00_cargo" } });
    expect(getByText("Freight Vault")).toBeTruthy();
  });

  it("duplicates rooms without copying port.dock, renames/removes empty decks, and edits storefront manifolds inline", async () => {
    const doc = makeStationDoc() as Record<string, unknown>;
    const entries = doc.entries as Record<string, unknown>;
    entries["item.berth_manifold"] = {
      kind: "item",
      def: {
        name: "Berth Manifold",
        desc: "Cargo transfer desk.",
        room: "room.c01_berth",
      },
    };

    let currentDoc = doc as JsonValue;
    const onChange = vi.fn((next: JsonValue) => {
      currentDoc = next;
    });

    const { getByRole, getByLabelText, rerender } = render(StationLayoutStudio, {
      props: {
        documentJson: currentDoc,
        catalog: null,
        rpc: null,
        onChange,
      },
    });

    // Duplicate room.c01_berth -> creates room.c01_berth_copy without port.dock
    await fireEvent.click(getByRole("button", { name: "Duplicate Room" }));
    const dupEntries = (currentDoc as { entries: Record<string, { def: { name: string; markers?: string[] } }> }).entries;
    expect(dupEntries["room.c01_berth_copy"]).toBeTruthy();
    expect(dupEntries["room.c01_berth_copy"]!.def.name).toBe("Visiting Berth Gallery (Copy)");
    expect(dupEntries["room.c01_berth_copy"]!.def.markers).toBeUndefined();

    // Edit storefront manifold name inline before re-rendering
    await fireEvent.change(getByLabelText("Manifold item.berth_manifold name"), {
      target: { value: "Dockside Exchange Manifold" },
    });
    const mfEntries = (currentDoc as { entries: Record<string, { def: { name: string } }> }).entries;
    expect(mfEntries["item.berth_manifold"]!.def.name).toBe("Dockside Exchange Manifold");

    // Switch to empty Deck 0 (Freight Deck), rename it, then remove it
    await rerender({ documentJson: currentDoc, catalog: null, rpc: null, onChange });
    await fireEvent.click(getByRole("tab", { name: /Deck 0: Freight Deck/i }));
    await fireEvent.change(getByLabelText("Active deck name"), {
      target: { value: "Lower Cargo Deck" },
    });
    const renamedStruct = (
      currentDoc as { entries: Record<string, { def: { floors: Array<{ index: number; name: string }> } }> }
    ).entries["structure.freeport_hub"]!.def;
    expect(renamedStruct.floors.find((f) => f.index === 0)?.name).toBe("Lower Cargo Deck");

    await rerender({ documentJson: currentDoc, catalog: null, rpc: null, onChange });
    const removeDeckBtn = getByRole("button", { name: "Remove Deck" }) as HTMLButtonElement;
    expect(removeDeckBtn.disabled).toBe(false);
    await fireEvent.click(removeDeckBtn);
    const prunedStruct = (
      currentDoc as { entries: Record<string, { def: { floors: Array<{ index: number }> } }> }
    ).entries["structure.freeport_hub"]!.def;
    expect(prunedStruct.floors.some((f) => f.index === 0)).toBe(false);
  });

  it("adds/removes room look details, storefront manifolds, companion NPCs, and port vendor quotes over RPC", async () => {
    let currentDoc = makeStationDoc();
    const onChange = vi.fn((next: JsonValue) => {
      currentDoc = next;
    });
    const onCompanionChange = vi.fn();
    const onStatus = vi.fn();

    const castDoc: JsonValue = {
      manifest: { id: "tacsim.cast.ceres_freeport", kind: "campaign_seed", version: 1, requires: [] },
      entries: {
        "npc.kessler": {
          kind: "npc",
          def: {
            name: "Kessler",
            tier: "minor",
            room_pack: "neighborhood.ceres_freeport",
            room: "room.c01_berth",
            profile: { persona: "Harbor veteran." },
          },
        },
      },
    };
    const laneDoc: JsonValue = {
      manifest: { id: "tacsim.lane.ceres_phobos", kind: "campaign_seed", version: 55, requires: [] },
      entries: {
        ceres_port: {
          kind: "port",
          def: {
            location: "ceres_freeport",
            area: "neighborhood.ceres_freeport",
            venue: "neighborhood.ceres_freeport",
            orgs: [{ id: "freeport_exchange", capital_major: 100000 }],
            vendors: [
              {
                org: "freeport_exchange",
                storefront: "neighborhood.ceres_freeport.room.c01_berth",
                signatory: "neighborhood.ceres_freeport.npc.kessler",
                stock: [{ good: "metals", qty: 50, grade: 50, issue: 1 }],
                asks: [{ good: "metals", price_major: 210, boards: ["exchange"] }],
                bids: [],
              },
            ],
          },
        },
      },
    };

    const rpc = {
      request: vi.fn(async (req: { op: string; id?: string; content?: JsonValue }) => {
        if (req.op === "read" && req.id === "tacsim.cast.ceres_freeport") {
          return { status: "document", id: req.id, repo_path: "cast/ceres_freeport.json", latched_version: 1, retired: false, content: castDoc };
        }
        if (req.op === "read" && req.id === "tacsim.lane.ceres_phobos") {
          return { status: "document", id: req.id, repo_path: "lane/ceres_phobos.json", latched_version: 55, retired: false, content: laneDoc };
        }
        if (req.op === "check") {
          return { status: "checked", id: req.id ?? "", repo_path: "", refusals: [], digest: "a".repeat(64), pack: req.content, cascade: [] };
        }
        if (req.op === "publish") {
          return { status: "published", id: req.id ?? "", version: 2, summary: `Published ${req.id}.`, refusals: [], pack: req.content };
        }
        return { status: "error", code: "not_found", message: "missing" };
      }),
    };

    const { getByRole, getByPlaceholderText, getAllByText, rerender } = render(StationLayoutStudio, {
      props: {
        documentJson: currentDoc,
        catalog: null,
        rpc: rpc as never,
        onChange,
        onCompanionChange,
        companionRevisionOf: () => 1,
        onCompanionPublished: () => true,
        onStatus,
      },
    });

    // Add a look detail and then remove it
    await fireEvent.input(getByPlaceholderText("Detail keyword"), { target: { value: "viewport" } });
    await fireEvent.input(getByPlaceholderText("Examine prose"), { target: { value: "Armored portside glass." } });
    await fireEvent.click(getByRole("button", { name: "Add Detail" }));
    const withDetail = (currentDoc as { entries: Record<string, { def: { details: Record<string, string> } }> }).entries["room.c01_berth"]!.def.details;
    expect(withDetail.viewport).toBe("Armored portside glass.");

    await rerender({ documentJson: currentDoc, catalog: null, rpc: rpc as never, onChange, onCompanionChange, onStatus });
    // Add a storefront manifold item
    await fireEvent.input(getByPlaceholderText("Manifold name"), { target: { value: "Ore Counter" } });
    await fireEvent.input(getByPlaceholderText("Description"), { target: { value: "Weighing manifold." } });
    await fireEvent.click(getByRole("button", { name: "Add Manifold" }));
    expect(Object.keys((currentDoc as { entries: Record<string, unknown> }).entries).some((k) => k.startsWith("item."))).toBe(true);

    // Switch to NPCs tab, add a new NPC to selected room, and publish Cast pack
    await fireEvent.click(getByRole("button", { name: /NPCs \(/i }));
    await fireEvent.input(getByPlaceholderText("e.g. Mira Chen"), { target: { value: "Mira Chen" } });
    await fireEvent.input(getByPlaceholderText("Role & temperament..."), { target: { value: "Sharp customs clerk." } });
    await fireEvent.click(getByRole("button", { name: "Add NPC to Room" }));
    expect(onCompanionChange).toHaveBeenCalled();

    const publishCastBtn = getByRole("button", { name: "Publish Cast Pack" });
    await fireEvent.click(publishCastBtn);
    expect(rpc.request).toHaveBeenCalledWith(expect.objectContaining({ op: "publish", id: "tacsim.cast.ceres_freeport" }));

    // Switch to Storefronts tab, add a storefront vendor to selected room, and publish Lane pack
    await fireEvent.click(getByRole("button", { name: /Storefronts \(/i }));
    await fireEvent.click(getByRole("button", { name: "Add Storefront to Selected Room" }));
    expect(getAllByText(/freeport_exchange/i).length).toBeGreaterThanOrEqual(2);
    const publishLaneBtn = getByRole("button", { name: "Publish Lane Pack" });
    await fireEvent.click(publishLaneBtn);
    expect(rpc.request).toHaveBeenCalledWith(expect.objectContaining({ op: "publish", id: "tacsim.lane.ceres_phobos" }));
  });

  it("wires cross-deck exits with portal mode, one-way flag, rubber-band preview, and reassigns NPCs and storefront vendors across rooms", async () => {
    const doc = makeStationDoc() as Record<string, unknown>;
    const entries = doc.entries as Record<string, unknown>;
    entries["room.c00_cargo"] = {
      kind: "room",
      def: {
        name: "Freight Vault",
        short_desc: "Cargo hold.",
        desc: "Lower freight vault.",
        kind: "indoor",
        surface: { floor: ["structure.freeport_hub", 0] },
        footprint: { rect: [[110, 110], [160, 130]] },
        details: {},
      },
    };
    entries["item.arrivals_manifold"] = {
      kind: "item",
      def: {
        name: "Arrivals Manifold",
        desc: "Customs trade desk.",
        room: "room.c03_arrivals",
      },
    };

    let currentDoc = doc as JsonValue;
    const onChange = vi.fn((next: JsonValue) => {
      currentDoc = next;
    });
    const companionUpdates: Array<{ packId: string; repoPath: string; doc: JsonValue }> = [];
    const onCompanionChange = vi.fn((packId: string, repoPath: string, nextDoc: JsonValue) => {
      companionUpdates.push({ packId, repoPath, doc: nextDoc });
    });

    const castDoc: JsonValue = {
      manifest: { id: "tacsim.cast.ceres_freeport", kind: "campaign_seed", version: 1, requires: [] },
      entries: {
        "npc.kessler": {
          kind: "npc",
          def: {
            name: "Kessler",
            tier: "minor",
            room_pack: "neighborhood.ceres_freeport",
            room: "room.c01_berth",
            profile: { persona: "Harbor veteran." },
          },
        },
        "npc.chen": {
          kind: "npc",
          def: {
            name: "Mira Chen",
            tier: "minor",
            room_pack: "neighborhood.ceres_freeport",
            room: "room.c03_arrivals",
            profile: { persona: "Customs inspector." },
          },
        },
      },
    };
    const laneDoc: JsonValue = {
      manifest: { id: "tacsim.lane.ceres_phobos", kind: "campaign_seed", version: 55, requires: [] },
      entries: {
        ceres_port: {
          kind: "port",
          def: {
            location: "ceres_freeport",
            area: "neighborhood.ceres_freeport",
            venue: "neighborhood.ceres_freeport",
            orgs: [{ id: "freeport_exchange", capital_major: 100000 }],
            vendors: [
              {
                org: "freeport_exchange",
                storefront: "neighborhood.ceres_freeport.room.c01_berth",
                signatory: "neighborhood.ceres_freeport.npc.kessler",
                stock: [{ good: "metals", qty: 50, grade: 50, issue: 1 }],
                asks: [{ good: "metals", price_major: 210, boards: ["exchange"] }],
                bids: [{ good: "water", price_major: 9, intake: 100, boards: ["exchange"] }],
              },
            ],
          },
        },
      },
    };
    const rpc = {
      request: vi.fn(async (req: { op: string; id?: string }) => {
        if (req.op === "read" && req.id === "tacsim.cast.ceres_freeport") {
          return { status: "document", id: req.id, repo_path: "cast/ceres_freeport.json", latched_version: 1, retired: false, content: castDoc };
        }
        if (req.op === "read" && req.id === "tacsim.lane.ceres_phobos") {
          return { status: "document", id: req.id, repo_path: "lane/ceres_phobos.json", latched_version: 55, retired: false, content: laneDoc };
        }
        return { status: "error", code: "not_found", message: "missing" };
      }),
    };
    const catalog = {
      packs: [
        { id: "tacsim.cast.ceres_freeport", repo_path: "cast/ceres_freeport.json", kind: "campaign_seed", version: 1, latched_version: 1, retired: false },
        { id: "tacsim.lane.ceres_phobos", repo_path: "lane/ceres_phobos.json", kind: "campaign_seed", version: 55, latched_version: 55, retired: false },
      ],
      npcs: [],
      units: [],
      stations: [],
      ports: [],
      quests: [],
    };

    const { container, getByRole, getByLabelText, getByTestId, findByLabelText } = render(StationLayoutStudio, {
      props: {
        documentJson: currentDoc,
        catalog: catalog as never,
        rpc: rpc as never,
        onChange,
        onCompanionChange,
      },
    });

    // 1. Arm Connect Exit wiring bar, preview rubber-band line, and wire cross-deck one-way hatch
    await fireEvent.click(getByRole("button", { name: "Connect Exit" }));
    expect(getByTestId("connect-exit-bar")).toBeTruthy();

    const svg = container.querySelector("svg.blueprint-svg") as SVGSVGElement;
    svg.getBoundingClientRect = () =>
      ({ left: 0, top: 0, width: 200, height: 200, right: 200, bottom: 200, x: 0, y: 0, toJSON: () => ({}) }) as DOMRect;
    await fireEvent.pointerMove(svg, { clientX: 120, clientY: 80 });
    expect(getByTestId("connect-exit-preview")).toBeTruthy();

    await fireEvent.change(getByLabelText("Connect exit portal mode"), { target: { value: "hatch" } });
    await fireEvent.click(getByLabelText("One-way exit"));
    await fireEvent.change(getByLabelText("Connect exit target room"), { target: { value: "room.c00_cargo" } });

    const createdExit = (
      currentDoc as { entries: Record<string, { def: { from: string; to: string; names: string[]; portal: { mode: string; dz_m: number; at: unknown[] } } }> }
    ).entries["exit.c01_berth_c00_cargo"]?.def;
    expect(createdExit).toBeTruthy();
    expect(createdExit!.from).toBe("room.c01_berth");
    expect(createdExit!.to).toBe("room.c00_cargo");
    expect(createdExit!.names.length).toBe(1);
    expect(createdExit!.portal.mode).toBe("hatch");
    expect(createdExit!.portal.dz_m).toBe(-6);
    expect(Array.isArray(createdExit!.portal.at)).toBe(true);

    // 2. NPCs tab: show all station NPCs, move npc.kessler to room.c03_arrivals, then remove npc.chen
    await fireEvent.click(getByRole("button", { name: /NPCs \(/i }));
    await fireEvent.click(getByLabelText("Show all station NPCs"));
    const moveKessler = (await findByLabelText("Move NPC npc.kessler to room")) as HTMLSelectElement;
    await fireEvent.change(moveKessler, { target: { value: "room.c03_arrivals" } });

    const latestCastAfterMove = companionUpdates[companionUpdates.length - 1]!.doc as {
      entries: Record<string, { def: { room: string } }>;
    };
    expect(latestCastAfterMove.entries["npc.kessler"]!.def.room).toBe("room.c03_arrivals");

    await fireEvent.click(getByLabelText("Remove NPC npc.chen"));
    const latestCastAfterRemove = companionUpdates[companionUpdates.length - 1]!.doc as {
      entries: Record<string, unknown>;
    };
    expect(latestCastAfterRemove.entries["npc.chen"]).toBeUndefined();

    // 3. Storefronts tab: reassign vendor room (auto-resolving to item.arrivals_manifold), signatory, stock, add ask, remove
    await fireEvent.click(getByRole("button", { name: /Storefronts \(/i }));
    const vendorRoomSelect = (await findByLabelText("Vendor freeport_exchange room")) as HTMLSelectElement;
    await fireEvent.change(vendorRoomSelect, { target: { value: "room.c03_arrivals" } });
    const laneAfterRoom = companionUpdates[companionUpdates.length - 1]!.doc as {
      entries: { ceres_port: { def: { vendors: Array<{ storefront: string; signatory: string; stock: Array<{ qty: number }>; asks: Array<{ good: string }> }> } } };
    };
    expect(laneAfterRoom.entries.ceres_port.def.vendors[0]!.storefront).toBe(
      "neighborhood.ceres_freeport.item.arrivals_manifold",
    );

    await fireEvent.change(getByLabelText("Vendor freeport_exchange signatory"), { target: { value: "npc.kessler" } });
    await fireEvent.click(getByRole("button", { name: "Edit Quotes" }));
    await fireEvent.change(getByLabelText("Vendor freeport_exchange stock metals"), { target: { value: "250" } });
    await fireEvent.click(getByRole("button", { name: "+ Ask" }));
    const laneAfterQuotes = companionUpdates[companionUpdates.length - 1]!.doc as {
      entries: { ceres_port: { def: { vendors: Array<{ stock: Array<{ good: string; qty: number }>; asks: Array<{ good: string }> }> } } };
    };
    expect(laneAfterQuotes.entries.ceres_port.def.vendors[0]!.stock[0]!.qty).toBe(250);
    expect(laneAfterQuotes.entries.ceres_port.def.vendors[0]!.asks.length).toBe(2);

    await fireEvent.click(getByLabelText("Remove vendor freeport_exchange"));
    const laneAfterRemove = companionUpdates[companionUpdates.length - 1]!.doc as {
      entries: { ceres_port: { def: { vendors: unknown[] } } };
    };
    expect(laneAfterRemove.entries.ceres_port.def.vendors.length).toBe(0);
  });

  it("renders multi-deck isometric elevation with vertical shafts, jumps on slab click, and shows walk distance/time", async () => {
    const doc = makeStationDoc() as Record<string, unknown>;
    const entries = doc.entries as Record<string, unknown>;
    entries["room.c00_cargo"] = {
      kind: "room",
      def: {
        name: "Freight Vault",
        short_desc: "Cargo hold.",
        desc: "Lower freight vault.",
        kind: "indoor",
        surface: { floor: ["structure.freeport_hub", 0] },
        footprint: { rect: [[110, 110], [160, 130]] },
        details: {},
      },
    };
    entries["exit.c03_c00_stair"] = {
      kind: "exit",
      def: {
        from: "room.c03_arrivals",
        to: "room.c00_cargo",
        names: ["Down <D>;down", "Up <U>;up"],
        portal: { mode: "stair", dz_m: -6 },
      },
    };

    const { container, getByLabelText, getByTestId, getByText } = render(StationLayoutStudio, {
      props: {
        documentJson: doc as JsonValue,
        catalog: null,
        rpc: null,
        onChange: vi.fn(),
      },
    });

    // Toggle 3D Deck Stack overview
    await fireEvent.click(getByLabelText("Toggle multi-deck isometric overview"));
    expect(getByTestId("station-isometric-stack")).toBeTruthy();
    expect(getByTestId("iso-deck-shaft")).toBeTruthy();

    // Select a cross-deck walk route from Berth (D1) to Freight Vault (D0)
    const fromSelect = container.querySelectorAll(".walk-pick select")[0] as HTMLSelectElement;
    const toSelect = container.querySelectorAll(".walk-pick select")[1] as HTMLSelectElement;
    await fireEvent.change(fromSelect, { target: { value: "room.c01_berth" } });
    await fireEvent.change(toSelect, { target: { value: "room.c00_cargo" } });

    const readout = getByTestId("station-walk-route-readout").textContent ?? "";
    expect(readout).toContain("2 hops");
    expect(readout).toContain("1 deck");
    expect(readout).toMatch(/\d+(\.\d+)?m/);
    expect(readout).toMatch(/~\d+(\.\d+)?s/);

    // Clicking the Freight Vault isometric slab jumps directly to Deck 0
    const cargoPoly = container.querySelector('polygon[data-room-id="room.c00_cargo"]') as SVGPolygonElement;
    expect(cargoPoly).toBeTruthy();
    await fireEvent.click(cargoPoly);
    expect(getByText("Freight Vault")).toBeTruthy();
  });

  it("stamps vertical_core multi-deck lift wing and preserves single port.dock on dock_airlock", async () => {
    const doc = makeStationDoc() as JsonValue;
    const onChange = vi.fn();
    const { getByLabelText, getByRole } = render(StationLayoutStudio, {
      props: {
        documentJson: doc,
        catalog: null,
        rpc: null,
        onChange,
      },
    });

    const wingSelect = getByLabelText("Wing template") as HTMLSelectElement;
    await fireEvent.change(wingSelect, { target: { value: "vertical_core" } });
    await fireEvent.click(getByRole("button", { name: "Stamp Wing" }));
    expect(onChange).toHaveBeenCalledTimes(1);
    const vDoc = onChange.mock.calls[0]![0] as {
      entries: Record<string, { kind: string; def: { floors?: unknown[]; portal?: { mode?: string } } }>;
    };
    expect(vDoc.entries["structure.freeport_hub"]?.def.floors?.length).toBe(3);
    const liftExit = Object.values(vDoc.entries).find(
      (e) => e.kind === "exit" && e.def.portal?.mode === "ladder",
    );
    expect(liftExit).toBeTruthy();

    await fireEvent.change(wingSelect, { target: { value: "dock_airlock" } });
    await fireEvent.click(getByRole("button", { name: "Stamp Wing" }));
    const dDoc = onChange.mock.calls[1]![0] as {
      entries: Record<string, { kind: string; def: { markers?: string[] } }>;
    };
    const dockRooms = Object.values(dDoc.entries).filter(
      (e) => e.kind === "room" && (e.def.markers ?? []).includes("port.dock"),
    );
    expect(dockRooms).toHaveLength(1);
  });

  it("simulates emergency evacuation safety, detects trapped rooms, and wires an escape hatch once the author accepts", async () => {
    const doc = makeStationDoc() as Record<string, unknown>;
    const entries = doc.entries as Record<string, unknown>;
    entries["room.isolated_vault"] = {
      kind: "room",
      def: {
        name: "Isolated Vault",
        short_desc: "Sealed vault.",
        desc: "No exit.",
        kind: "indoor",
        surface: { floor: ["structure.freeport_hub", 1] },
        footprint: { rect: [[180, 100], [200, 120]] },
        details: {},
      },
    };
    const onChange = vi.fn();
    const { getByTestId, getByRole, rerender } = render(StationLayoutStudio, {
      props: { documentJson: doc as JsonValue, catalog: null, rpc: null, onChange },
    });

    const pill = getByTestId("station-evac-pill");
    expect(pill.textContent).toContain("1 trapped");
    await fireEvent.click(pill);
    const drawer = getByTestId("station-evac-drawer");
    expect(drawer.textContent).toContain("Trapped (no egress route)");

    await fireEvent.click(getByRole("button", { name: /Add Emergency Escape Hatch \(room\.isolated_vault\)/i }));
    // It shows its changes first (Q-53-21).
    expect(onChange).not.toHaveBeenCalled();
    await fireEvent.click(getByTestId("heal-accept-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);
    const fixedDoc = onChange.mock.calls[0]![0] as JsonValue;

    await rerender({ documentJson: fixedDoc, catalog: null, rpc: null, onChange });
    expect(getByTestId("station-evac-pill").textContent).toContain("Evac 100% (max");
    expect(getByTestId("station-evac-pill").textContent).not.toContain("trapped");
  });

  it("plans occupancy auto-rebalance for unstaffed storefronts and applies moves to cast pack in one click", async () => {
    const doc = makeStationDoc() as Record<string, unknown>;
    const entries = doc.entries as Record<string, unknown>;
    entries["item.market_kiosk"] = {
      kind: "item",
      def: { name: "Market Kiosk", room: "room.c03_arrivals" },
    };
    const castDoc: JsonValue = {
      manifest: { id: "tacsim.cast.ceres_freeport", kind: "campaign_seed", version: 1, requires: [] },
      entries: {
        "npc.a": { kind: "npc", def: { name: "Clerk A", tier: "minor", room_pack: "neighborhood.ceres_freeport", room: "room.c01_berth", profile: { persona: "A." } } },
        "npc.b": { kind: "npc", def: { name: "Clerk B", tier: "minor", room_pack: "neighborhood.ceres_freeport", room: "room.c01_berth", profile: { persona: "B." } } },
      },
    };
    const rpc = {
      request: vi.fn(async (req: { op: string; id?: string }) => {
        if (req.op === "read" && req.id === "tacsim.cast.ceres_freeport") {
          return { status: "document", id: req.id, repo_path: "cast/ceres_freeport.json", latched_version: 1, retired: false, content: castDoc };
        }
        return { status: "error", code: "not_found", message: "missing" };
      }),
    };
    const catalog = {
      packs: [{ id: "tacsim.cast.ceres_freeport", repo_path: "cast/ceres_freeport.json", kind: "campaign_seed", version: 1, latched_version: 1, retired: false }],
      npcs: [],
      units: [],
      stations: [],
      ports: [],
      quests: [],
    };
    const companionUpdates: Array<{ packId: string; doc: JsonValue }> = [];
    const { getByRole, findByTestId } = render(StationLayoutStudio, {
      props: {
        documentJson: doc as JsonValue,
        catalog: catalog as never,
        rpc: rpc as never,
        onChange: vi.fn(),
        onCompanionChange: (packId, _repoPath, nextDoc) => companionUpdates.push({ packId, doc: nextDoc }),
      },
    });

    await fireEvent.click(getByRole("button", { name: /Occupancy /i }));
    const banner = await findByTestId("station-occupancy-rebalance");
    expect(banner.textContent).toContain("Rebalance Plan:");
    expect(banner.textContent).toContain("1 move(s)");

    await fireEvent.click(getByRole("button", { name: "Auto-Rebalance Cast (1)" }));
    expect(companionUpdates.length).toBeGreaterThan(0);
    const updatedCast = companionUpdates[companionUpdates.length - 1]!.doc as {
      entries: Record<string, { def: { room: string } }>;
    };
    expect(updatedCast.entries["npc.a"]!.def.room).toBe("room.c03_arrivals");
  });

  it("B-156: asks again before the rebalance moves a major NPC", async () => {
    const doc = makeStationDoc() as unknown as { entries: Record<string, unknown> };
    doc.entries["item.market_kiosk"] = {
      kind: "item",
      def: { name: "Market Kiosk", desc: "Kiosk.", room: "room.c03_arrivals" },
    };
    const npc = (name: string) => ({
      kind: "npc",
      def: { name, tier: "major", room_pack: "neighborhood.ceres_freeport", room: "room.c01_berth" },
    });
    const castDoc: JsonValue = {
      manifest: { id: "tacsim.cast.ceres_freeport", kind: "campaign_seed", version: 1, requires: [] },
      entries: { "npc.a": npc("Clerk A"), "npc.b": npc("Clerk B") },
    };
    const onCompanionChange = vi.fn();
    const onStatus = vi.fn();
    const view = render(StationLayoutStudio, {
      props: {
        documentJson: doc as unknown as JsonValue,
        catalog: null,
        stagedFiles: [
          {
            id: "tacsim.cast.ceres_freeport",
            repoPath: "cast/ceres_freeport.json",
            baselineDoc: castDoc,
            currentDoc: castDoc,
            checked: false,
            digest: null,
            refusals: [],
            cascade: false,
            latchedVersion: 1,
            preserveHistorical: false,
          },
        ],
        rpc: null,
        onChange: vi.fn(),
        onCompanionChange,
        onStatus,
      },
    });
    await fireEvent.click(view.getByRole("button", { name: /Occupancy /i }));
    await fireEvent.click(view.getByRole("button", { name: "Auto-Rebalance Cast (1)" }));
    expect(onCompanionChange).not.toHaveBeenCalled();
    expect(view.getByText(/Press again to move Clerk A \(major\)/)).toBeTruthy();
    await fireEvent.click(view.getByRole("button", { name: "Confirm Rebalance" }));
    expect(onCompanionChange).toHaveBeenCalledTimes(1);
    expect(onStatus).toHaveBeenCalledWith(expect.stringContaining("Rebalanced 1 NPC(s)"));
  });

  it("cuts overlong room prose once the author accepts, and keeps a banned term", async () => {
    const doc = makeStationDoc() as {
      entries: Record<string, { def: { desc: string; short_desc: string } }>;
    };
    doc.entries["room.c01_berth"]!.def.desc = "You see a warp ship docked on gravity plating.";
    doc.entries["room.c03_arrivals"]!.def.short_desc = "A".repeat(270);

    const onChange = vi.fn();
    const onStatus = vi.fn();
    const { getByRole, getByTestId, queryByTestId, rerender } = render(StationLayoutStudio, {
      props: { documentJson: doc as unknown as JsonValue, catalog: null, rpc: null, onChange, onStatus },
    });

    await fireEvent.click(getByRole("button", { name: /Prose /i }));
    await fireEvent.click(getByTestId("station-prose-cut-btn"));
    // The change is shown first (Q-53-21).
    expect(onChange).not.toHaveBeenCalled();
    expect(getByTestId("heal-preview").textContent).toContain("short_desc");
    expect(getByTestId("heal-preview").textContent).not.toContain("warp");
    await fireEvent.click(getByTestId("heal-accept-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);
    expect(onStatus).toHaveBeenCalledWith("Cut 1 overlong text(s) in 1 room(s).");
    const fixedDoc = onChange.mock.calls[0]![0] as {
      entries: Record<string, { def: { desc: string; short_desc: string } }>;
    };
    expect(fixedDoc.entries["room.c03_arrivals"]!.def.short_desc).toBe("A".repeat(256));
    // The server only warns of a banned term, so the author finds the word (B-055).
    expect(fixedDoc.entries["room.c01_berth"]!.def.desc).toBe("You see a warp ship docked on gravity plating.");

    await rerender({ documentJson: fixedDoc as unknown as JsonValue, catalog: null, rpc: null, onChange, onStatus });
    expect(getByRole("button", { name: /^Prose \d+%/ })).toBeTruthy();
    expect(queryByTestId("station-prose-cut-btn")).toBeNull();
  });

  it("renders structural resilience choke/bridge drawer and wires a redundant bypass corridor once the author accepts", async () => {
    const doc = makeStationDoc() as {
      entries: Record<string, unknown>;
    };
    doc.entries["room.c04_concourse"] = {
      kind: "room",
      def: {
        name: "Concourse",
        kind: "indoor",
        short_desc: "Central concourse.",
        desc: "Central concourse hall.",
        surface: { floor: ["structure.hub", 1] },
        footprint: { rect: [[140, 20], [180, 60]] },
      },
    };
    doc.entries["exit.c03_c04"] = {
      kind: "exit",
      def: {
        from: "room.c03_arrivals",
        to: "room.c04_concourse",
        names: ["east", "west"],
        portal: { mode: "door" },
      },
    };

    const onChange = vi.fn();
    const onStatus = vi.fn();
    const { getByTestId, rerender } = render(StationLayoutStudio, {
      props: {
        documentJson: doc as unknown as JsonValue,
        catalog: null,
        rpc: null,
        onChange,
        onStatus,
      },
    });

    await fireEvent.click(getByTestId("station-resilience-pill"));
    const drawer = getByTestId("station-resilience-drawer");
    expect(drawer.textContent).toContain("Structural Resilience:");
    expect(drawer.textContent).toContain("Choke Room:");

    await fireEvent.click(getByTestId("station-link-bypass-btn"));
    // It shows its changes first (Q-53-21).
    expect(onChange).not.toHaveBeenCalled();
    await fireEvent.click(getByTestId("heal-accept-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);
    expect(onStatus).toHaveBeenCalledWith(expect.stringContaining("Linked bypass corridor"));

    const nextDoc = onChange.mock.calls[0]![0] as JsonValue;
    await rerender({ documentJson: nextDoc, catalog: null, rpc: null, onChange, onStatus });
    expect(getByTestId("station-resilience-pill").textContent).toContain("0 chokes");
  });

  it("renders unified Station Release Gate pill, drawer, and heals multi-pillar defects once the author accepts", async () => {
    const doc = makeStationDoc() as {
      entries: Record<string, { kind: string; def: Record<string, unknown> }>;
    };
    doc.entries["room.c01_berth"]!.def.desc = "Freighters lie along the berth, and hoses run over the deck. ".repeat(300);
    doc.entries["room.c01_berth"]!.def.details = {};
    doc.entries["room.orphan_bay"] = {
      kind: "room",
      def: {
        name: "Orphan Bay",
        short_desc: "A bay on its own.",
        desc: "Tiny.",
        kind: "indoor",
        surface: { floor: ["structure.freeport_hub", 1] },
        footprint: { rect: [[210, 100], [235, 125]] },
        details: {},
      },
    };

    const onChange = vi.fn();
    const onStatus = vi.fn();
    const { getByRole, getByTestId, getByText, queryByTestId, rerender } = render(StationLayoutStudio, {
      props: {
        documentJson: doc as unknown as JsonValue,
        catalog: null,
        rpc: null,
        onChange,
        onStatus,
      },
    });

    const pill = getByTestId("station-release-gate-pill");
    expect(pill.textContent).toContain("Station advice (");
    await fireEvent.click(pill);
    const drawer = getByTestId("station-release-gate-drawer");
    expect(drawer.textContent).toContain("errors found");

    // Both full heals show their changes first, and apply nothing until the author accepts (Q-53-21).
    for (const id of ["station-drawer-heal-full-btn", "station-heal-full-btn"]) {
      await fireEvent.click(getByTestId(id));
      expect(onChange).not.toHaveBeenCalled();
      expect(getByTestId("heal-preview").textContent).toContain("room.c01_berth");
      if (id === "station-drawer-heal-full-btn") await fireEvent.click(getByTestId("heal-cancel-btn"));
    }
    await fireEvent.click(getByTestId("heal-accept-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);
    expect(onStatus).toHaveBeenCalledWith(expect.stringContaining("Healed station"));

    const healedDoc = onChange.mock.calls[0]![0] as JsonValue;
    await rerender({ documentJson: healedDoc, catalog: null, rpc: null, onChange, onStatus });
    expect(getByTestId("station-release-gate-pill").textContent).toContain("0 err");
    expect(getByTestId("station-release-gate-drawer").textContent).toContain("no error found here");
    expect(queryByTestId("station-heal-full-btn")).toBeNull();
    // Short descriptions are the author's to write, so no button offers to (B-055).
    expect(healedDoc).toMatchObject({ entries: { "room.orphan_bay": { def: { desc: "Tiny." } } } });
    await fireEvent.click(getByRole("button", { name: /^Prose \d+%/ }));
    expect(getByText(/description is very short \(5 chars\)/)).toBeTruthy();
    expect(queryByTestId("station-prose-cut-btn")).toBeNull();
  });

  it("renders multi-deck geometry health pill and packs overlapping decks once the author accepts", async () => {
    const doc = makeStationDoc() as {
      entries: Record<string, { kind: string; def: Record<string, unknown> }>;
    };
    doc.entries["room.overlap_bay"] = {
      kind: "room",
      def: {
        name: "Overlap Bay",
        short_desc: "Overlapping bay.",
        desc: "A room overlapping the berth gallery.",
        kind: "indoor",
        surface: { floor: ["structure.freeport_hub", 1] },
        footprint: { rect: [[120, 112], [160, 130]] },
      },
    };
    doc.entries["room.freight_isolated"] = {
      kind: "room",
      def: {
        name: "Isolated Freight Bay",
        short_desc: "Lower freight bay.",
        desc: "Isolated freight deck room.",
        kind: "indoor",
        surface: { floor: ["structure.freeport_hub", 0] },
        footprint: { rect: [[0, 0], [30, 20]] },
      },
    };
    const onChange = vi.fn();
    const onStatus = vi.fn();
    const { getByTestId, queryByTestId, rerender } = render(StationLayoutStudio, {
      props: {
        documentJson: doc as unknown as JsonValue,
        catalog: null,
        rpc: null,
        onChange,
        onStatus,
      },
    });

    expect(getByTestId("station-geometry-pill").textContent).toContain("Geo ");
    await fireEvent.click(getByTestId("station-geometry-repair-btn"));
    expect(onChange).not.toHaveBeenCalled();
    await fireEvent.click(getByTestId("heal-accept-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);
    expect(onStatus).toHaveBeenCalledWith(expect.stringContaining("Repaired station geometry"));

    const repairedDoc = onChange.mock.calls[0]![0] as JsonValue;
    await rerender({ documentJson: repairedDoc, catalog: null, rpc: null, onChange, onStatus });
    expect(getByTestId("station-geometry-pill").textContent).toContain("Geo 100%");
    expect(queryByTestId("station-geometry-repair-btn")).toBeNull();
  });

  it("renders Catalog Station Atmosphere benchmark strip inside the Examine Details drawer", async () => {
    const doc = makeStationDoc() as JsonValue;
    const catalog = {
      packs: [],
      ports: [],
      quests: [],
      units: [],
      looks: [],
      models: [],
      goods: [],
      interfaces: [],
      command_refs: [],
      lore_pools: [],
      space_clusters: [],
      outer_bodies: [],
      stations: [
        {
          pack_id: "neighborhood.ceres_freeport",
          name: "Ceres Freeport",
          category: "station",
          version: 4,
          latched_version: 4,
          items: [],
          rooms: [
            { id: "room.c01", name: "Berth", zone: "docks", tags: [], markers: ["port.dock"], details: ["d1", "d2", "d3"] },
          ],
        },
        {
          pack_id: "neighborhood.empty_depot",
          name: "Empty Depot",
          category: "surface_site",
          version: 1,
          latched_version: null,
          items: [],
          rooms: [
            { id: "room.r1", name: "Pad", zone: "surface", tags: [], markers: [], details: [] },
          ],
        },
      ],
      npcs: [
        {
          pack_id: "tacsim.cast.ceres",
          entry_id: "npc.kessler",
          name: "Kessler",
          room_pack: "neighborhood.ceres_freeport",
          room: "room.c01",
          tier: "minor",
          role: "station",
          interfaces: [],
          command_refs: [],
          tags: [],
          quest_count: 0,
          code_bound: false,
          code_bindings: [],
          latched: false,
        },
      ],
    };

    const { getByRole, getByTestId } = render(StationLayoutStudio, {
      props: {
        documentJson: doc,
        catalog: catalog as never,
        rpc: null,
        onChange: vi.fn(),
      },
    });

    await fireEvent.click(getByRole("button", { name: /Details /i }));
    const atmosBar = getByTestId("catalog-station-atmosphere-bar");
    expect(atmosBar.textContent).toContain("Catalog Atmosphere 50%");
    expect(atmosBar.textContent).toContain("1 flagship / 0 solid / 0 sparse / 1 hollow");
    expect(atmosBar.textContent).toContain("Top: neighborhood.ceres_freeport");
    expect(atmosBar.textContent).toContain("Needs polish: neighborhood.empty_depot");
  });

  it("shows its scores as advice, with no letter and no claim that a station is ready (B-154)", async () => {
    const writeText = vi.fn(async (_text: string) => {});
    vi.stubGlobal("navigator", { clipboard: { writeText } });
    const catalog = parseCatalog({
      ports: [{ id: "ceres", venue: "Ceres", location: "ceres", area: "neighborhood.ceres_freeport", gallery: "neighborhood.ceres_freeport.room.c01_berth", rooms: {}, orgs: [], vendors: [] }],
      stations: [{ pack_id: "neighborhood.ceres_freeport", version: 4, latched_version: 4, rooms: [] }],
    });
    const { container, getByTestId, getByRole } = render(StationLayoutStudio, {
      props: { documentJson: makeStationDoc(), catalog, rpc: null, onChange: vi.fn() },
    });
    for (const id of ["station-release-gate-pill", "station-evac-pill", "station-resilience-pill"]) {
      await fireEvent.click(getByTestId(id));
    }
    await fireEvent.click(getByRole("button", { name: /^Details /i }));
    await fireEvent.click(getByRole("button", { name: /^Port Roles /i }));
    await fireEvent.click(getByTestId("copy-station-portfolio-md-btn"));
    for (const id of [
      "station-release-gate-drawer",
      "station-evac-drawer",
      "station-resilience-drawer",
      "station-detail-readiness-bar",
      "catalog-station-atmosphere-bar",
      "station-port-access-readiness-bar",
      "catalog-station-portfolio-bar",
      "station-geometry-pill",
    ]) {
      expect(getByTestId(id).textContent).toMatch(/\d%/);
    }
    const shown = [container.textContent, getByTestId("station-geometry-pill").title, writeText.mock.calls[0]![0]].join("\n");
    expect(shown.split(SUITE_SCOPE_NOTE)).toHaveLength(3); // On the bar and in the copy (B-172).
    expect(shown).not.toMatch(/\bGrade\b|ready for|release-ready|\b[A-F] \(\d+%|\([A-F]\)/i);
    vi.unstubAllGlobals();
  });

  it("renders Multi-Pack Station Portfolio bar across active station + staged cast pack and copies Markdown (PR 273)", async () => {
    const stDoc: JsonValue = {
      manifest: {
        id: "neighborhood.test_pad",
        kind: "neighborhood",
        version: 1,
        requires: [{ id: "region.test_pad", version: 1 }],
      },
      entries: {
        neighborhood: {
          kind: "neighborhood",
          def: {
            name: "Test Pad",
            region: "region.test_pad",
            locality: "locality.test_pad",
            setting: "station",
            footprint: HULL,
            room_budget: { target: 4, maximum: 8 },
          },
        },
        "room.berth_1": {
          kind: "room",
          def: {
            name: "Berth One",
            short_desc: "A docking apron.",
            desc: "A quiet docking apron beneath pressurized bulkheads and gantry cranes.",
            surface: "ground",
            footprint: { rect: [[0, 0], [20, 20]] },
            markers: ["port.dock"],
            details: { gantry: "Heavy overhead rails span the bay." },
          },
        },
      },
    };
    const castDoc: JsonValue = {
      manifest: { id: "tacsim.cast.test_pad", kind: "campaign_seed", version: 1, requires: [] },
      entries: {
        "npc.harbor_boss": {
          kind: "npc",
          def: {
            name: "Harbor Boss",
            room_pack: "neighborhood.test_pad",
            room: "room.berth_1",
          },
        },
      },
    };

    const stagedFiles = [
      {
        id: "tacsim.cast.test_pad",
        repoPath: "cast/test_pad.json",
        baselineDoc: castDoc,
        currentDoc: castDoc,
        checked: true,
        digest: "c1",
        refusals: [],
        cascade: false,
        latchedVersion: 1,
        preserveHistorical: false,
      },
    ];

    const { getByTestId } = render(StationLayoutStudio, {
      props: {
        documentJson: stDoc,
        catalog: null,
        stagedFiles,
        rpc: null,
        onChange: vi.fn(),
      },
    });

    const bar = getByTestId("catalog-station-portfolio-bar");
    expect(bar.textContent).toContain("Station portfolio advice score: 100%");
    expect(bar.textContent).toContain("1/1 stations clear");
    expect(bar.textContent).toContain("1/1 cast placed");

    await fireEvent.click(getByTestId("copy-station-portfolio-md-btn"));
    expect(getByTestId("station-portfolio-copy-note").textContent).toMatch(/Station Portfolio \(\.md\)/);
  });
});

describe("StationLayoutStudio companion packs", () => {
  afterEach(cleanup);

  const FREEPORT_CAST = "tacsim.cast.ceres_freeport";
  const LUNA_CAST = "tacsim.cast.luna_yard";
  const LANE = "tacsim.lane.ceres_phobos";
  type Reply = Record<string, unknown>;

  const castDocOf = (id: string, name: string): JsonValue => ({
    manifest: { id, kind: "campaign_seed", version: 7, requires: [] },
    entries: {
      "npc.kessler": {
        kind: "npc",
        def: {
          name,
          tier: "minor",
          room_pack: id.replace("tacsim.cast.", "neighborhood."),
          room: "room.c01_berth",
          profile: { persona: "Harbor veteran." },
        },
      },
    },
  });
  const documentReply = (id: string, content: JsonValue, path: string): Reply => ({
    status: "document",
    id,
    repo_path: path,
    latched_version: 7,
    retired: false,
    content,
  });
  const catalogOf = (...packs: Array<[string, string]>) =>
    parseCatalog({ packs: packs.map(([id, repo_path]) => ({ id, repo_path, version: 7 })) } as JsonValue);
  const stationOf = (id: string): JsonValue => {
    const doc = makeStationDoc() as { manifest: { id: string } };
    doc.manifest.id = id;
    return doc as unknown as JsonValue;
  };

  /** A server whose replies are sent by hand, in any order. */
  function heldRpc(repository: Record<string, JsonValue> = {}) {
    const held: Array<{ op: string; id: string; reply: (r: Reply) => void }> = [];
    return {
      held,
      request: vi.fn((req: { op: string; id: string }) => {
        // `repository/<id>` asks for the text that a pull request is compared with.
        const [, asked] = req.id.split(/^repository\//);
        if (asked !== undefined) {
          const text = repository[asked];
          return Promise.resolve<Reply>(
            text === undefined
              ? { status: "error", code: "not_found", message: "The repository holds no other text." }
              : documentReply(asked, text, ""),
          );
        }
        return new Promise<Reply>((reply) => held.push({ op: req.op, id: req.id, reply }));
      }),
      async answer(id: string, r: Reply): Promise<void> {
        const at = held.findIndex((h) => h.id === id);
        expect(at, `a request for ${id}`).toBeGreaterThanOrEqual(0);
        held.splice(at, 1)[0]!.reply(r);
        await new Promise((done) => setTimeout(done, 0));
      },
    };
  }

  const addNpc = async (view: Pick<RenderResult<typeof StationLayoutStudio>, "getByPlaceholderText" | "getByRole">, name: string): Promise<void> => {
    await fireEvent.input(view.getByPlaceholderText("e.g. Mira Chen"), { target: { value: name } });
    await fireEvent.click(view.getByRole("button", { name: "Add NPC to Room" }));
  };

  it("B-013: shows the staged cast and lane instead of the server's text", async () => {
    const rpc = heldRpc();
    const staged = {
      id: FREEPORT_CAST,
      repoPath: "cast/ceres_freeport.json",
      baselineDoc: castDocOf(FREEPORT_CAST, "Kessler"),
      currentDoc: castDocOf(FREEPORT_CAST, "Kessler Staged"),
      checked: false,
      digest: null,
      refusals: [],
      cascade: false,
      latchedVersion: 7,
      preserveHistorical: false,
    };
    const onCompanionChange = vi.fn();
    const props = {
      documentJson: makeStationDoc(),
      catalog: catalogOf([FREEPORT_CAST, "cast/ceres_freeport.json"], [LANE, "lane/ceres_phobos.json"]),
      rpc: rpc as never,
      onChange: vi.fn(),
      onCompanionChange,
    };
    const view = render(StationLayoutStudio, { props: { ...props, stagedFiles: [staged] } });
    await fireEvent.click(view.getByRole("button", { name: /NPCs \(/i }));
    expect(view.getByText("Kessler Staged")).toBeTruthy();
    expect(rpc.held.map((h) => h.id)).toEqual([LANE]);

    await addNpc(view, "Mira Chen");
    const sent = onCompanionChange.mock.calls[0]!;
    expect(JSON.stringify(sent[2])).toContain("Kessler Staged");

    // An edit made elsewhere in the studio reaches the open tab too.
    const elsewhere = { ...staged, currentDoc: castDocOf(FREEPORT_CAST, "Kessler Batch") };
    await view.rerender({ ...props, stagedFiles: [elsewhere] });
    expect(view.getByText("Kessler Batch")).toBeTruthy();
  });

  it("B-050 & B-054: keeps NPC edits off until the cast is read, then sends its baseline with them", async () => {
    const rpc = heldRpc();
    const onCompanionChange = vi.fn();
    const view = render(StationLayoutStudio, {
      props: {
        documentJson: makeStationDoc(),
        catalog: catalogOf([FREEPORT_CAST, "cast/ceres_freeport.json"], [LANE, "lane/ceres_phobos.json"]),
        rpc: rpc as never,
        onChange: vi.fn(),
        onCompanionChange,
      },
    });
    await fireEvent.click(view.getByRole("button", { name: /NPCs \(/i }));
    const addButton = view.getByRole("button", { name: "Add NPC to Room" }) as HTMLButtonElement;
    expect(addButton.disabled).toBe(true);
    await addNpc(view, "Mira Chen");
    expect(onCompanionChange).not.toHaveBeenCalled();

    await rpc.answer(FREEPORT_CAST, { status: "error", code: "timeout", message: "No answer." });
    expect(view.getByRole("alert").textContent).toContain("No answer.");
    expect(addButton.disabled).toBe(true);
    await addNpc(view, "Mira Chen");
    expect(onCompanionChange).not.toHaveBeenCalled();

    await fireEvent.click(view.getByRole("button", { name: "Retry Cast Pack" }));
    const shipped = castDocOf(FREEPORT_CAST, "Kessler");
    await rpc.answer(FREEPORT_CAST, documentReply(FREEPORT_CAST, shipped, "cast/ceres_freeport.json"));
    expect(addButton.disabled).toBe(false);
    await addNpc(view, "Mira Chen");
    const [id, path, doc, loaded] = onCompanionChange.mock.calls[0]!;
    expect([id, path]).toEqual([FREEPORT_CAST, "cast/ceres_freeport.json"]);
    expect(Object.keys((doc as { entries: object }).entries)).toHaveLength(2);
    expect(loaded).toEqual({ baselineDoc: shipped, latchedVersion: 7 });
  });

  it("B-051 & B-052: an edit keeps the NPC's room, and an NPC of another pack is read only", async () => {
    const rpc = heldRpc();
    const onCompanionChange = vi.fn();
    const onOpenPack = vi.fn();
    const crew = "tacsim.crew.ceres";
    const view = render(StationLayoutStudio, {
      props: {
        documentJson: makeStationDoc(),
        catalog: parseCatalog({
          packs: [{ id: FREEPORT_CAST, repo_path: "cast/ceres_freeport.json", version: 7 }],
          // The crew pack uses the entry id that the cast uses too.
          npcs: [
            {
              pack_id: crew,
              entry_id: "npc.kessler",
              name: "Kessler Crew",
              tier: "major",
              role: "crew",
              room_pack: "neighborhood.ceres_freeport",
              room: "room.c03_arrivals",
              interfaces: [],
              command_refs: [],
            },
          ],
        } as JsonValue),
        rpc: rpc as never,
        onChange: vi.fn(),
        onCompanionChange,
        onOpenPack,
      },
    });
    await rpc.answer(
      FREEPORT_CAST,
      documentReply(FREEPORT_CAST, castDocOf(FREEPORT_CAST, "Kessler"), "cast/ceres_freeport.json"),
    );
    await fireEvent.click(view.getByText("Port Watch Arrivals"));
    await fireEvent.click(view.getByRole("button", { name: /NPCs \(/i }));
    await fireEvent.click(view.getByRole("checkbox", { name: "Show all station NPCs" }));

    // One Edit, one mover and one Remove: the crew pack's NPC has only a way to that pack.
    expect(view.getByText("Kessler Crew")).toBeTruthy();
    expect(view.getAllByRole("button", { name: "Edit" })).toHaveLength(1);
    expect(view.getAllByRole("button", { name: "Remove NPC npc.kessler" })).toHaveLength(1);
    await fireEvent.click(view.getByRole("button", { name: "Open Pack" }));
    expect(onOpenPack).toHaveBeenCalledWith(crew);

    await fireEvent.click(view.getByRole("button", { name: "Edit" }));
    await fireEvent.input(view.getByPlaceholderText("e.g. Mira Chen"), { target: { value: "Kessler Edited" } });
    await fireEvent.click(view.getByRole("button", { name: "Update NPC in Cast" }));
    const def = onCompanionChange.mock.calls[0]![2].entries["npc.kessler"].def;
    expect([def.name, def.room]).toEqual(["Kessler Edited", "room.c01_berth"]);
  });

  it("B-052: an edit begun at one station is not saved into the cast of the next", async () => {
    const rpc = heldRpc();
    const onCompanionChange = vi.fn();
    const props = {
      catalog: catalogOf(
        [FREEPORT_CAST, "cast/ceres_freeport.json"],
        [LUNA_CAST, "cast/luna_yard.json"],
        [LANE, "lane/ceres_phobos.json"],
      ),
      rpc: rpc as never,
      onChange: vi.fn(),
      onError: vi.fn(),
      onCompanionChange,
    };
    const view = render(StationLayoutStudio, { props: { ...props, documentJson: makeStationDoc() } });
    await rpc.answer(
      FREEPORT_CAST,
      documentReply(FREEPORT_CAST, castDocOf(FREEPORT_CAST, "Kessler"), "cast/ceres_freeport.json"),
    );
    await fireEvent.click(view.getByRole("button", { name: /NPCs \(/i }));
    await fireEvent.click(view.getByRole("button", { name: "Edit" }));
    const name = () => view.getByPlaceholderText("e.g. Mira Chen") as HTMLInputElement;
    expect(name().value).toBe("Kessler");

    // The cast is read again without them: there is nothing to update.
    const empty = { ...(castDocOf(FREEPORT_CAST, "Kessler") as object), entries: {} } as JsonValue;
    const gone = {
      id: FREEPORT_CAST, repoPath: "cast/ceres_freeport.json", baselineDoc: null, currentDoc: empty, checked: false,
      digest: null, refusals: [], cascade: false, latchedVersion: null, preserveHistorical: false,
    };
    await view.rerender({ ...props, documentJson: makeStationDoc(), stagedFiles: [gone] });
    await fireEvent.click(view.getByRole("button", { name: "Update NPC in Cast" }));
    expect(onCompanionChange).not.toHaveBeenCalled();
    expect(props.onError).toHaveBeenCalledWith(`npc.kessler is not in ${FREEPORT_CAST}, so there is nothing to update.`);

    // Another station: the form is empty, and it adds.
    await view.rerender({ ...props, documentJson: stationOf("neighborhood.luna_yard"), stagedFiles: [] });
    expect(name().value).toBe("");
    expect(view.queryByRole("button", { name: "Update NPC in Cast" })).toBeNull();
    expect(view.getByRole("button", { name: "Add NPC to Room" })).toBeTruthy();
  });

  it("B-155: names what loses its room, and asks again before it deletes one", async () => {
    const rpc = heldRpc();
    const onChange = vi.fn();
    const view = render(StationLayoutStudio, {
      props: {
        documentJson: makeStationDoc(),
        catalog: catalogOf([FREEPORT_CAST, "cast/ceres_freeport.json"]),
        rpc: rpc as never,
        onChange,
      },
    });
    await rpc.answer(
      FREEPORT_CAST,
      documentReply(FREEPORT_CAST, castDocOf(FREEPORT_CAST, "Kessler"), "cast/ceres_freeport.json"),
    );
    await fireEvent.click(view.getByText("Visiting Berth Gallery"));
    await fireEvent.click(view.getByRole("button", { name: "Delete Room" }));
    expect(onChange).not.toHaveBeenCalled();
    expect(view.getByText(/people left without a room: Kessler/)).toBeTruthy();
    await fireEvent.click(view.getByRole("button", { name: "Confirm Delete" }));
    expect(onChange.mock.calls[0]![0].entries["room.c01_berth"]).toBeUndefined();
  });

  it("B-049: writes a new station's cast to its own file", async () => {
    const rpc = heldRpc();
    const onCompanionChange = vi.fn();
    const props = {
      catalog: catalogOf([FREEPORT_CAST, "cast/ceres_freeport.json"], [LANE, "lane/ceres_phobos.json"]),
      rpc: rpc as never,
      onChange: vi.fn(),
      onCompanionChange,
    };
    const view = render(StationLayoutStudio, { props: { ...props, documentJson: makeStationDoc() } });
    await fireEvent.click(view.getByRole("button", { name: /NPCs \(/i }));
    await rpc.answer(
      FREEPORT_CAST,
      documentReply(FREEPORT_CAST, castDocOf(FREEPORT_CAST, "Kessler"), "cast/ceres_freeport.json"),
    );
    expect(view.getByText("Kessler")).toBeTruthy();

    // This station has no cast pack yet, so the first NPC starts one, once the server has said so.
    await view.rerender({ ...props, documentJson: stationOf("neighborhood.luna_yard") });
    expect(view.queryByText("Kessler")).toBeNull();
    await addNpc(view, "Mira Chen");
    expect(onCompanionChange).not.toHaveBeenCalled();
    await rpc.answer(LUNA_CAST, { status: "error", code: "not_found", message: "Unknown document." });
    await addNpc(view, "Mira Chen");
    const [id, path, doc] = onCompanionChange.mock.calls[0]!;
    expect([id, path]).toEqual([LUNA_CAST, "cast/luna_yard.json"]);
    expect(JSON.stringify(doc)).not.toContain("Kessler");
  });

  it("B-050: opens a cast that was published live, though the catalog does not list it", async () => {
    const rpc = heldRpc();
    const onCompanionChange = vi.fn();
    const view = render(StationLayoutStudio, {
      props: {
        documentJson: stationOf("neighborhood.luna_yard"),
        catalog: catalogOf([LANE, "lane/ceres_phobos.json"]),
        rpc: rpc as never,
        onChange: vi.fn(),
        onCompanionChange,
      },
    });
    await fireEvent.click(view.getByRole("button", { name: /NPCs \(/i }));
    await rpc.answer(LUNA_CAST, documentReply(LUNA_CAST, castDocOf(LUNA_CAST, "Okafor"), "cast/luna_yard.json"));
    expect(view.getByText("Okafor")).toBeTruthy();
    await addNpc(view, "Mira Chen");
    expect(JSON.stringify(onCompanionChange.mock.calls[0]![2])).toContain("Okafor");
  });

  it("B-044: compares an edit of a live publish with the repository's text", async () => {
    const shipped = castDocOf(FREEPORT_CAST, "Kessler Shipped");
    const rpc = heldRpc({ [FREEPORT_CAST]: shipped });
    const onCompanionChange = vi.fn();
    const view = render(StationLayoutStudio, {
      props: { documentJson: makeStationDoc(), catalog: null, rpc: rpc as never, onChange: vi.fn(), onCompanionChange },
    });
    await fireEvent.click(view.getByRole("button", { name: /NPCs \(/i }));
    await rpc.answer(
      FREEPORT_CAST,
      documentReply(FREEPORT_CAST, castDocOf(FREEPORT_CAST, "Kessler Live"), "cast/ceres_freeport.json"),
    );
    await addNpc(view, "Mira Chen");
    expect(JSON.stringify(onCompanionChange.mock.calls[0]![2])).toContain("Kessler Live");
    expect(onCompanionChange.mock.calls[0]![3]).toMatchObject({ baselineDoc: shipped });
  });

  it("B-049: drops a slow cast reply once another station is open", async () => {
    const rpc = heldRpc();
    const props = {
      catalog: catalogOf(
        [FREEPORT_CAST, "cast/ceres_freeport.json"],
        [LUNA_CAST, "cast/luna_yard.json"],
        [LANE, "lane/ceres_phobos.json"],
      ),
      rpc: rpc as never,
      onChange: vi.fn(),
    };
    const view = render(StationLayoutStudio, { props: { ...props, documentJson: makeStationDoc() } });
    await fireEvent.click(view.getByRole("button", { name: /NPCs \(/i }));
    await view.rerender({ ...props, documentJson: stationOf("neighborhood.luna_yard") });
    await rpc.answer(LUNA_CAST, documentReply(LUNA_CAST, castDocOf(LUNA_CAST, "Okafor"), "cast/luna_yard.json"));
    await rpc.answer(
      FREEPORT_CAST,
      documentReply(FREEPORT_CAST, castDocOf(FREEPORT_CAST, "Kessler"), "cast/ceres_freeport.json"),
    );
    expect(view.getByText("Okafor")).toBeTruthy();
    expect(view.queryByText("Kessler")).toBeNull();
  });

  it("B-048: keeps an NPC added while the cast pack was on its way to the world", async () => {
    const rpc = heldRpc();
    let revision = 0;
    const onCompanionChange = vi.fn(() => void (revision += 1));
    const onStatus = vi.fn();
    const view = render(StationLayoutStudio, {
      props: {
        documentJson: makeStationDoc(),
        catalog: catalogOf([FREEPORT_CAST, "cast/ceres_freeport.json"], [LANE, "lane/ceres_phobos.json"]),
        rpc: rpc as never,
        onChange: vi.fn(),
        onCompanionChange,
        companionRevisionOf: () => revision,
        onCompanionPublished: (
          _id: string, _path: string, _pack: JsonValue, _digest: string | null, _cascade: JsonValue[], sent: number,
        ) => sent === revision,
        onStatus,
      },
    });
    await fireEvent.click(view.getByRole("button", { name: /NPCs \(/i }));
    await rpc.answer(
      FREEPORT_CAST,
      documentReply(FREEPORT_CAST, castDocOf(FREEPORT_CAST, "Kessler"), "cast/ceres_freeport.json"),
    );
    await addNpc(view, "Mira Chen");
    const first = (onCompanionChange.mock.calls[0] as unknown[])[2] as JsonValue;
    await fireEvent.click(view.getByRole("button", { name: "Publish Cast Pack" }));
    await rpc.answer(FREEPORT_CAST, {
      status: "checked", id: FREEPORT_CAST, repo_path: "", refusals: [], digest: "a", pack: first, cascade: [],
    });
    await addNpc(view, "Late Arrival");
    await rpc.answer(FREEPORT_CAST, {
      status: "published", id: FREEPORT_CAST, version: 8, summary: "Published.", refusals: [], pack: first,
    });
    await waitFor(() => expect(onStatus).toHaveBeenCalledWith(expect.stringContaining("later edits are kept")));
    expect(view.getByText("Late Arrival")).toBeTruthy();
    expect(view.getByRole("button", { name: "Publish Cast Pack" })).toBeTruthy();
  });
});
