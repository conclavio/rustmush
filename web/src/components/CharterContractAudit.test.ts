// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render } from "@testing-library/svelte";
import NpcStudio from "./NpcStudio.svelte";
import { emptyCatalog } from "$lib/content/store";
import type { JsonValue } from "$lib/proto";
import type { StagedWorkspaceFile } from "$lib/content/workspace-pr";

describe("NpcStudio Crew Offer & Passenger Charter Contract Audit (PR 54)", () => {
  it("parses shipped crew_offer and passenger fare-band entries, flags inverted/unfunded fares, and repairs on click", async () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.passengers.ceres", version: 1, kind: "campaign_seed" },
      entries: {
        "npc.nadia": {
          kind: "npc",
          def: {
            name: "Nadia",
            room_pack: "neighborhood.ceres_freeport",
            room: "room.c10_slack_line",
            tier: "minor",
            profile: { command_refs: [] },
          },
        },
        "passenger.nadia": {
          kind: "passenger",
          def: {
            npc: "npc.nadia",
            origin: "ceres",
            destination: "ceres",
            opening_fare_minor: 50000,
            max_fare_minor: 40000,
            funding_minor: 35000,
          },
        },
      },
    };

    const onChange = vi.fn();
    const { getByRole, getByTestId } = render(NpcStudio, {
      props: {
        documentJson: doc,
        catalog: emptyCatalog(),
        rpc: null,
        onChange,
        onStatus: vi.fn(),
        onError: vi.fn(),
      },
    });

    const box = getByTestId("charter-contract-audit");
    expect(box.textContent).toContain("SAME_ORIGIN_DESTINATION");
    expect(box.textContent).toContain("INVERTED_FARE_BAND");
    expect(box.textContent).toContain("UNFUNDED_MAX_FARE");

    await fireEvent.click(
      getByRole("button", { name: /Repair Charter Contracts/i }),
    );
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = (onChange.mock.calls[0]?.[0] ?? {}) as Record<
      string,
      Record<string, Record<string, Record<string, unknown>>>
    >;
    const pDef = updated.entries?.["passenger.nadia"]?.def;
    expect(pDef?.destination).toBe("stickney");
    expect(pDef?.max_fare_minor).toBe(50000);
    expect(pDef?.funding_minor).toBe(50000);
  });

  it("renders unified Charter Readiness bar and runs 1-click full charter healer", async () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.charters.ui_heal", version: 1, kind: "campaign_seed" },
      entries: {
        "crew.orphan": {
          kind: "crew_offer",
          def: {
            npc: "npc.missing_pilot",
            terms: { schema: 1, port: "ghost_station", duties: ["mining"] },
          },
        },
        "npc.nadia": {
          kind: "npc",
          def: {
            name: "Nadia",
            room_pack: "neighborhood.ceres_freeport",
            room: "room.c10_slack_line",
            tier: "minor",
            profile: { command_refs: ["+passage"] },
          },
        },
        "passenger.nadia": {
          kind: "passenger",
          def: {
            npc: "npc.nadia",
            origin: "ceres",
            destination: "stickney",
            opening_fare_minor: 40000,
            max_fare_minor: 40000,
            funding_minor: 40000,
          },
        },
      },
    };

    const onChange = vi.fn();
    const cat = {
      ...emptyCatalog(),
      ports: [
        { id: "ceres", venue: "ceres", location: "ceres", area: "belt", rooms: {}, orgs: [], vendors: [] },
        { id: "stickney", venue: "stickney", location: "stickney", area: "mars", rooms: {}, orgs: [], vendors: [] },
      ],
    };
    const { getByTestId } = render(NpcStudio, {
      props: {
        documentJson: doc,
        catalog: cat,
        rpc: null,
        onChange,
        onStatus: vi.fn(),
        onError: vi.fn(),
      },
    });

    const bar = getByTestId("charter-readiness-bar");
    expect(bar.textContent).toContain("Charter Readiness:");
    const healBtn = getByTestId("charter-heal-full-btn");
    await fireEvent.click(healBtn);
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = onChange.mock.calls[0]?.[0] as {
      entries: Record<string, { kind: string; def: Record<string, unknown> }>;
    };
    expect(updated.entries["npc.missing_pilot"]?.kind).toBe("npc");
    expect(updated.entries["passenger.nadia"]?.def.max_fare_minor).toBe(60000);
    expect(updated.entries["passenger.nadia"]?.def.funding_minor).toBe(60000);
  });

  it("writes a port's venue word from Quick Move and from the passenger port lists", async () => {
    const port = (id: string, venue: string, area: string) => ({
      id, venue, location: area, area: `neighborhood.${area}`, rooms: {}, orgs: [], vendors: [],
    });
    const doc: JsonValue = {
      manifest: { id: "tacsim.passengers.ceres", version: 1, kind: "campaign_seed", requires: [] },
      entries: {
        "npc.nadia": {
          kind: "npc",
          def: { name: "Nadia", room_pack: "neighborhood.ceres_freeport", room: "room.c10_slack_line", tier: "minor", profile: {} },
        },
        "passenger.nadia": {
          kind: "passenger",
          def: { npc: "npc.nadia", origin: "ceres", destination: "stickney", opening_fare_minor: 1, max_fare_minor: 1, funding_minor: 1 },
        },
      },
    };
    const onChange = vi.fn();
    const { getByLabelText } = render(NpcStudio, {
      props: {
        documentJson: doc,
        catalog: {
          ...emptyCatalog(),
          ports: [
            port("ceres_port", "ceres", "ceres_freeport"),
            port("stickney_port", "stickney", "stickney_yards"),
            port("luna_port", "luna", "aitken_highport"),
          ],
        },
        rpc: null,
        onChange,
        onStatus: vi.fn(),
        onError: vi.fn(),
      },
    });
    const pick = async (label: RegExp, text: RegExp): Promise<unknown> => {
      const list = getByLabelText(label) as HTMLSelectElement;
      const value = [...list.options].find((option) => text.test(option.text))!.value;
      await fireEvent.change(list, { target: { value } });
      const { origin, destination } = (onChange.mock.lastCall![0] as {
        entries: Record<string, { def: Record<string, unknown> }>;
      }).entries["passenger.nadia"]!.def;
      return [origin, destination];
    };
    expect(await pick(/^Quick Move to Corridor Port/, /stickney_port/)).toEqual(["stickney", "ceres"]);
    expect(await pick(/^Origin Port/, /luna_port/)).toEqual(["luna", "stickney"]);
    expect(await pick(/^Destination Port/, /luna_port/)).toEqual(["ceres", "luna"]);
  });

  it("renders multi-pack Charter Portfolio Matrix bar across staged outbound/return passenger packs and copies Markdown", async () => {
    const outDoc: JsonValue = {
      manifest: { id: "tacsim.passengers.ceres", version: 1, kind: "campaign_seed" },
      entries: {
        "npc.nadia": { kind: "npc", def: { name: "Nadia", room_pack: "neighborhood.ceres_freeport", room: "room.c10_slack_line", tier: "minor", profile: { command_refs: ["+passage"] } } },
        "passenger.nadia": { kind: "passenger", def: { npc: "npc.nadia", origin: "ceres", destination: "stickney", opening_fare_minor: 30000, max_fare_minor: 50000, funding_minor: 50000 } },
      },
    };
    const retDoc: JsonValue = {
      manifest: { id: "tacsim.passengers.stickney", version: 2, kind: "campaign_seed" },
      entries: {
        "npc.leila": { kind: "npc", def: { name: "Leila", room_pack: "neighborhood.stickney_yards", room: "room.p10_shift_board", tier: "minor", profile: { command_refs: ["+passage"] } } },
        "passenger.leila": { kind: "passenger", def: { npc: "npc.leila", origin: "stickney", destination: "ceres", opening_fare_minor: 30000, max_fare_minor: 50000, funding_minor: 50000 } },
      },
    };
    const stagedFiles: StagedWorkspaceFile[] = [
      {
        id: "tacsim.passengers.stickney",
        repoPath: "passengers/stickney.json",
        baselineDoc: null,
        currentDoc: retDoc,
        checked: true,
        digest: "abc",
        refusals: [],
        cascade: false,
        latchedVersion: 2,
        preserveHistorical: false,
      },
    ];
    const cat = {
      ...emptyCatalog(),
      ports: [
        { id: "ceres", venue: "ceres", location: "ceres", area: "belt", rooms: {}, orgs: [], vendors: [] },
        { id: "stickney", venue: "stickney", location: "stickney", area: "mars", rooms: {}, orgs: [], vendors: [] },
      ],
    };

    const { getByTestId } = render(NpcStudio, {
      props: {
        documentJson: outDoc,
        catalog: cat,
        stagedFiles,
        rpc: null,
        onChange: vi.fn(),
        onStatus: vi.fn(),
        onError: vi.fn(),
      },
    });

    const bar = getByTestId("catalog-charter-portfolio-bar");
    expect(bar.textContent).toContain("Charter Portfolio Matrix");
    expect(bar.textContent).toContain("2/2 packs");
    expect(bar.textContent).toContain("100% return");
    await fireEvent.click(getByTestId("copy-charter-portfolio-md-btn"));
    expect(getByTestId("charter-portfolio-copy-note").textContent).toContain("Charter Portfolio (.md)");
  });
});
