// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import StationLayoutStudio from "./StationLayoutStudio.svelte";

const TEST_STATION = {
  manifest: { id: "neighborhood.walk_test", version: 1, kind: "campaign_seed", digest: "0".repeat(64) },
  entries: {
    "struct.main": {
      kind: "structure",
      def: { name: "Walk Hub", floors: [{ index: 0, name: "Deck 0", z_offset_m: 0, height_m: 4 }] },
    },
    "room.berth": {
      kind: "room",
      def: { name: "Berth", surface: { floor: ["struct.main", 0] }, markers: ["port.dock"], footprint: { rect: [[0, 0], [20, 20]] } },
    },
    "room.vault": {
      kind: "room",
      def: { name: "One-Way Vault", surface: { floor: ["struct.main", 0] }, footprint: { rect: [[25, 0], [45, 20]] } },
    },
    "exit.berth_to_vault": {
      kind: "exit",
      def: { from: "room.berth", to: "room.vault", names: ["east"] },
    },
  },
};

describe("StationLayoutStudio Walkability & Pathfinder", () => {
  it("displays walkability score, shortest path, and repairs asymmetric 1-way exit once the author accepts", async () => {
    const onChange = vi.fn();
    const { getByLabelText, getByRole, getByTestId } = render(StationLayoutStudio, {
      documentJson: TEST_STATION,
      onChange,
    });

    const bar = getByLabelText("Station walkability and pathfinder controls");
    expect(bar.textContent).toContain("Walkability");
    expect(bar.textContent).toContain("2/2 reachable");

    const fixBtn = getByRole("button", { name: /Fix 1-Way Exit/ });
    await fireEvent.click(fixBtn);
    expect(onChange).not.toHaveBeenCalled();
    await fireEvent.click(getByTestId("heal-accept-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = onChange.mock.calls[0]![0] as {
      entries: Record<string, { kind: string; def: { from: string; to: string; names: string[] } }>;
    };
    const exitEntries = Object.values(updated.entries).filter((e) => e.kind === "exit");
    // B-73: Repair upgrades the existing 1-way exit in-place into a canonical 2-name pair without duplicating it
    expect(exitEntries).toHaveLength(1);
    expect(exitEntries[0]!.def.from).toBe("room.berth");
    expect(exitEntries[0]!.def.to).toBe("room.vault");
    expect(exitEntries[0]!.def.names).toHaveLength(2);
    expect(exitEntries[0]!.def.names[1]).toBe("west");
  });
});
