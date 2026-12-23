// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render } from "@testing-library/svelte";
import NpcStudio from "./NpcStudio.svelte";
import { emptyCatalog } from "$lib/content/store";
import type { JsonValue } from "$lib/proto";
import type { StagedWorkspaceFile } from "$lib/content/workspace-pr";

describe("NpcStudio Crew Offer & Passenger Charter Contract Audit (PR 54)", () => {
  it("parses shipped crew_offer and passenger fare-band entries, and flags inverted/unfunded fares, which the author must settle", async () => {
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
    const { queryByRole, getByTestId } = render(NpcStudio, {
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

    for (const name of [/Repair Charter/i, /Seed Missing/i, /Heal/i]) {
      expect(queryByRole("button", { name })).toBeNull();
    }
  });

  it("shows the charter bar and offers no full heal", async () => {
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
    const { getByTestId, queryByTestId } = render(NpcStudio, {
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
    expect(bar.textContent).toContain("Charter advice score:");
    expect(bar.textContent).toContain("Review 7 charter audit finding(s).");
    expect(queryByTestId("charter-heal-full-btn")).toBeNull();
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
    expect(bar.textContent).toContain("Charter portfolio advice score");
    expect(bar.textContent).toContain("2/2 packs");
    expect(bar.textContent).toContain("100% return");
    await fireEvent.click(getByTestId("copy-charter-portfolio-md-btn"));
    expect(getByTestId("charter-portfolio-copy-note").textContent).toContain("Charter Portfolio (.md)");
  });
});
