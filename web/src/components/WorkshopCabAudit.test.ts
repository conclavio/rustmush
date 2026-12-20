// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render } from "@testing-library/svelte";
import CatalogStudio from "./CatalogStudio.svelte";
import type { JsonValue } from "$lib/proto";

describe("CatalogStudio Workshop Tariff & Cab Template Auditors (PR 47)", () => {
  it("renders Fleet Battle-Damage Turnaround Simulator and clamps bay ceiling overshoot in one click", async () => {
    const tariffDoc: JsonValue = {
      version: 1,
      tariff: {
        cost_per_structural_point_repair: 100,
        duration_ic_per_structural_point_repair: 36,
        base_cost_reconstruct_section: 80000,
        base_duration_ic_reconstruct_section: 28800,
        cost_repair_component: 20000,
        duration_ic_repair_component: 7200,
        labor_cost_replace_component: 50000,
        duration_ic_replace_component: 14400,
        cost_per_ammo_round: 25,
        duration_ic_rearm_component: 1800,
        min_multiplier_permille: 500,
        max_multiplier_permille: 2500,
      },
    };
    const onChange = vi.fn();
    const { getByRole, getByTestId } = render(CatalogStudio, {
      props: { documentJson: tariffDoc, catalog: null, onChange },
    });

    const box = getByTestId("workshop-tariff-audit");
    expect(box.textContent).toContain("Line Tank (Combat Turnaround)");
    expect(box.textContent).toContain("EXCEEDS_BAY_CEILING");

    await fireEvent.click(getByRole("button", { name: /Clamp to Bay Ceiling/i }));
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = (onChange.mock.calls[0]?.[0] ?? {}) as Record<
      string,
      Record<string, number>
    >;
    expect(updated.tariff?.max_multiplier_permille).toBe(2000);
  });

  it("renders Cab Template Fleet Coverage Audit and repairs duplicate assignment and payload ceiling", async () => {
    const cabDoc: JsonValue = {
      version: 1,
      templates: {
        tank_cab: {
          applies: ["tacsim.unit.line_tank", "tacsim.unit.biped_mk1"],
          logistics: { berths: 2, occupant_allowance_kg: 100, payload_ceiling_kg: 150 },
          interior: { space: "cab", store: "locker", rooms: [{ id: "cab" }, { id: "locker" }] },
        },
        walker_cab: {
          applies: ["tacsim.unit.biped_mk1"],
          logistics: { berths: 1, occupant_allowance_kg: 100, payload_ceiling_kg: 220 },
          interior: { space: "cab", store: "locker", rooms: [{ id: "cab" }, { id: "locker" }] },
        },
      },
    };
    const onChange = vi.fn();
    const { getByRole, getByTestId } = render(CatalogStudio, {
      props: { documentJson: cabDoc, catalog: null, onChange },
    });

    const box = getByTestId("cab-templates-audit");
    expect(box.textContent).toContain("DUPLICATE_UNIT_ASSIGNMENT");
    expect(box.textContent).toContain("PAYLOAD_UNDER_OCCUPANT");

    await fireEvent.click(
      getByRole("button", { name: /Repair Conflicts & Payload/i }),
    );
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = (onChange.mock.calls[0]?.[0] ?? {}) as Record<
      string,
      Record<string, Record<string, unknown>>
    >;
    const walkerApplies = updated.templates?.walker_cab?.applies as string[] | undefined;
    const tankLogi = updated.templates?.tank_cab?.logistics as Record<string, number> | undefined;
    expect(walkerApplies).toEqual([]);
    expect(tankLogi?.payload_ceiling_kg).toBe(320);
  });

  it("renders workshop tariff & cab fleet readiness bars and executes 1-click full compliance healers", async () => {
    const brokenTariff: JsonValue = {
      version: 2,
      tariff: {
        cost_per_structural_point_repair: 100,
        duration_ic_per_structural_point_repair: 36,
        base_cost_reconstruct_section: 80000,
        base_duration_ic_reconstruct_section: 28800,
        cost_repair_component: 0,
        duration_ic_repair_component: 7200,
        labor_cost_replace_component: 50000,
        duration_ic_replace_component: 14400,
        cost_per_ammo_round: 25,
        min_multiplier_permille: 1200,
        max_multiplier_permille: 2500,
      },
    };
    const onTariffChange = vi.fn();
    const { getByTestId: getTariffById, unmount } = render(CatalogStudio, {
      props: { documentJson: brokenTariff, catalog: null, onChange: onTariffChange },
    });
    expect(getTariffById("workshop-tariff-readiness-bar").textContent).toContain("Tariff Readiness Grade F");
    await fireEvent.click(getTariffById("workshop-heal-tariff-btn"));
    expect(onTariffChange).toHaveBeenCalledTimes(1);
    const healedTariff = (onTariffChange.mock.calls[0]?.[0] ?? {}) as {
      version: number;
      tariff: { max_multiplier_permille: number; duration_ic_rearm_component: number };
    };
    expect(healedTariff.version).toBe(1);
    expect(healedTariff.tariff.max_multiplier_permille).toBe(2000);
    expect(healedTariff.tariff.duration_ic_rearm_component).toBe(1800);
    unmount();

    const brokenCab: JsonValue = {
      version: 2,
      templates: {
        tank_cab: {
          applies: ["tacsim.unit.line_tank", "tacsim.unit.biped_mk1"],
          logistics: { berths: 2, occupant_allowance_kg: 100, payload_ceiling_kg: 150 },
          interior: { space: "cab", store: "locker", rooms: [] },
        },
      },
    };
    const onCabChange = vi.fn();
    const { getByTestId: getCabById } = render(CatalogStudio, {
      props: { documentJson: brokenCab, catalog: null, onChange: onCabChange },
    });
    expect(getCabById("cab-templates-readiness-bar").textContent).toContain("Cab Fleet Readiness Grade");
    await fireEvent.click(getCabById("cab-heal-full-btn"));
    expect(onCabChange).toHaveBeenCalledTimes(1);
    const healedCab = (onCabChange.mock.calls[0]?.[0] ?? {}) as {
      version: number;
      templates: {
        armour_cab: { applies: string[] };
        walker_cab: { applies: string[] };
        tank_cab?: unknown;
      };
    };
    expect(healedCab.version).toBe(1);
    expect(healedCab.templates.tank_cab).toBeUndefined();
    expect(healedCab.templates.armour_cab.applies).toEqual(["tacsim.unit.line_tank"]);
    expect(healedCab.templates.walker_cab.applies).toEqual(["tacsim.unit.biped_mk1"]);
  });
});
