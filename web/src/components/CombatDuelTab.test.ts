// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/svelte";
import type { ContentStudioRpc } from "$lib/content/rpc";
import { emptyCatalog } from "$lib/content/store";
import type { JsonValue } from "$lib/proto";
import ShipUnitStudio from "./ShipUnitStudio.svelte";
import { buildNewUnitDraft } from "$lib/content/studio-wizards";

describe("ShipUnitStudio Combat Duel & TTK tab", () => {
  it("switches to Combat Duel & TTK tab and renders breach, TTK, and space torpedo screen estimator", async () => {
    const corvette = buildNewUnitDraft({
      slug: "test_corvette",
      label: "Test Corvette",
      archetype: "corvette",
    });

    render(ShipUnitStudio, {
      documentJson: corvette.primary.doc,
      onChange: vi.fn(),
    });

    await fireEvent.click(screen.getByRole("button", { name: /Combat Duel/i }));
    expect(screen.getByLabelText("Combat duel and time-to-kill simulator")).toBeTruthy();
    expect(screen.getByText(/Warship Screen \(Stops Salvo\)/i)).toBeTruthy();
  });

  it("marks a gun no pack describes, and scores it once the server's and the staged packs give its figures", async () => {
    const unitDoc = JSON.parse(
      JSON.stringify(
        buildNewUnitDraft({ slug: "test_tank", label: "Test Tank", archetype: "line_tank" }).primary.doc,
      ).replaceAll("tacsim.weapon.cannon_105", "tacsim.weapon.cannon_120"),
    ) as JsonValue;
    const gunPack: JsonValue = {
      manifest: { id: "tacsim.pack.cannon_120", version: 1 },
      entries: {
        "tacsim.weapon.cannon_120": {
          kind: "weapon",
          def: {
            label: "120 mm cannon",
            delivery: "direct",
            bands: [{ max_range_cm: 300000, dispersion_mrad: 3 }],
            cycle_ms: 20000,
            ammunition: "tacsim.ammunition.he_120",
            burst_rounds: 1,
            muzzle_speed_cms: 100000,
            heat_per_shot: 0,
          },
        },
      },
    };
    const ammoPack: JsonValue = {
      manifest: { id: "tacsim.pack.he_120", version: 1 },
      entries: {
        "tacsim.ammunition.he_120": {
          kind: "ammunition",
          def: { label: "120 mm HE", damage: 200, penetration_class: "he", count_per_load: 20 },
        },
      },
    };
    const props = { documentJson: unitDoc, onChange: vi.fn() };
    const { rerender } = render(ShipUnitStudio, props);
    await fireEvent.click(screen.getByRole("button", { name: /Combat Duel/i }));
    const duel = screen.getByLabelText("Combat duel and time-to-kill simulator");
    expect(duel.textContent).toContain("not simulated: no pack gives its figures");

    const request = vi.fn(async ({ id }: { op: string; id: string }) => ({
      status: "document",
      content: id === "tacsim.pack.he_120" ? ammoPack : null,
    }));
    const pack = (id: string, repo_path: string) => ({
      id, repo_path, family: "components", kind: "rules_definition", version: 1,
      entry_count: 1, latched_version: null, retired: false,
    });
    await rerender({
      ...props,
      rpc: { request } as unknown as ContentStudioRpc,
      catalog: {
        ...emptyCatalog(),
        packs: [pack("tacsim.pack.he_120", "ammunition/he_120.json"), pack("tacsim.pack.dray", "units/dray.json")],
      },
      stagedFiles: [
        {
          id: "tacsim.pack.cannon_120", repoPath: "weapons/cannon_120.json", baselineDoc: null,
          currentDoc: gunPack, checked: true, digest: null, refusals: [], cascade: false,
          latchedVersion: null, preserveHistorical: false,
        },
      ],
    });
    await waitFor(() => expect(duel.textContent).toContain("120 mm cannon"));
    expect(duel.textContent).not.toContain("not simulated");
    expect(request.mock.calls.map(([r]) => r.id)).toEqual(["tacsim.pack.he_120"]);
  });
});
