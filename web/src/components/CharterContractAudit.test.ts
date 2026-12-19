// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render } from "@testing-library/svelte";
import NpcStudio from "./NpcStudio.svelte";
import { emptyCatalog } from "$lib/content/store";
import type { JsonValue } from "$lib/proto";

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
});
