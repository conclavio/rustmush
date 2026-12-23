// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen } from "@testing-library/svelte";
import StudioWizardModal from "./StudioWizardModal.svelte";
import { emptyCatalog, type CatalogData } from "$lib/content/store";

function sampleCatalog(): CatalogData {
  return {
    ...emptyCatalog(),
    packs: [
      {
        id: "neighborhood.phobos_station",
        repo_path: "atlas/neighborhood.phobos_station.json",
        family: "stations",
        kind: "neighborhood",
        version: 1,
        entry_count: 4,
        latched_version: null,
        retired: false,
      },
      {
        id: "tacsim.lane.ceres_phobos",
        repo_path: "lane/ceres_phobos.json",
        family: "corridor",
        kind: "campaign_seed",
        version: 1,
        entry_count: 2,
        latched_version: null,
        retired: false,
      },
    ],
    stations: [
      {
        pack_id: "neighborhood.phobos_station",
        name: "Phobos Station",
        version: 1,
        latched_version: null,
        rooms: [
          {
            id: "room.phobos_exchange",
            name: "Phobos Exchange",
            zone: "public",
            tags: [],
            details: [],
          },
        ],
      },
    ],
    ports: [
      {
        id: "phobos_port",
        venue: "phobos_station",
        location: "phobos_station",
        area: "neighborhood.phobos_station",
        rooms: {},
        orgs: [],
        vendors: [],
      },
    ],
    goods: [
      {
        id: "structural_alloys",
        label: "Structural Alloys",
        family: "metals",
        class: "manufactured",
        ledger_unit: "t",
        quote_unit: "t",
        stowage: "stow.bulk",
        measures: {},
        reference_major: 720,
      },
      {
        id: "water",
        label: "Water Ice",
        family: "volatiles",
        class: "raw",
        ledger_unit: "t",
        quote_unit: "t",
        stowage: "stow.bulk",
        measures: {},
        reference_major: 140,
      },
    ],
    units: [
      {
        pack_id: "tacsim.pack.strider_mk2",
        repo_path: "units/strider_mk2.json",
        unit_id: "tacsim.unit.strider_mk2",
        label: "Strider Walker",
        class: "walker",
        is_ship: false,
        total_armor: 800,
        total_internals: 300,
        section_count: 6,
        sections: ["head", "torso", "left_arm", "right_arm", "left_leg", "right_leg"],
        weapon_count: 2,
        weapon_slots: ["laser_arm", "missile_pod"],
        interior_room_count: 0,
        dry_mass_t: 45,
      },
    ],
  };
}

describe("StudioWizardModal.svelte", () => {
  it("generates a new station + companion cast bundle on submit", async () => {
    const onGenerate = vi.fn();
    render(StudioWizardModal, { onGenerate, onClose: vi.fn() });

    expect(screen.getByLabelText("New Content Creation Wizard")).toBeTruthy();
    expect(screen.getByText(/Publish the region first, then the station, then its cast/)).toBeTruthy();
    await fireEvent.click(screen.getByRole("button", { name: /Generate & Stage/i }));
    expect(onGenerate).toHaveBeenCalledTimes(1);
    const res = onGenerate.mock.calls[0]![0];
    expect(res.summary).toContain(
      "region.vesta_outpost, neighborhood.vesta_outpost, tacsim.cast.vesta_outpost",
    );
    expect(res.primary.repoPath).toContain("atlas/neighborhood.");
    // B-203: the station brings its own ground, and does not stand on the Ceres Freeport's.
    expect(res.companions).toHaveLength(2);
    expect(res.primary.doc.entries.neighborhood.def.region).toBe("region.vesta_outpost");
  });

  it("leaves out the companion Region Biome pack when the Region checkbox is cleared and updates live pre-stage quality preview", async () => {
    const onGenerate = vi.fn();
    render(StudioWizardModal, { onGenerate, onClose: vi.fn() });
    // One deck: the wizard joins two with the `lift` mode, which the atlas refuses (53a, B-016).
    await fireEvent.input(screen.getByLabelText(/Decks/), { target: { value: "1" } });

    const preview = screen.getByTestId("wizard-quality-preview");
    expect(preview.textContent).toContain("Grade A");
    expect(preview.textContent).toContain("3/3 audited");
    expect(preview.textContent).toContain("Refs A");

    await fireEvent.click(screen.getByLabelText(/Region Biome pack/i));
    expect(screen.getByTestId("wizard-quality-preview").textContent).toContain("2/2 audited");

    await fireEvent.click(screen.getByRole("button", { name: /Generate & Stage/i }));
    expect(onGenerate).toHaveBeenCalledTimes(1);
    const res = onGenerate.mock.calls[0]![0];
    expect(res.companions).toHaveLength(1);
    expect(res.companions[0].repoPath).toContain("cast/");
  });

  it("switches to Ship / Unit domain and generates a unit pack", async () => {
    const onGenerate = vi.fn();
    render(StudioWizardModal, { onGenerate, onClose: vi.fn() });

    await fireEvent.click(screen.getByRole("button", { name: "New Ship / Unit" }));
    await fireEvent.click(screen.getByRole("button", { name: /Generate & Stage/i }));
    expect(onGenerate).toHaveBeenCalledTimes(1);
    const res = onGenerate.mock.calls[0]![0];
    expect(res.primary.repoPath).toContain("units/");
  });

  it("switches to New Unit Look domain (and supports initialDomain='look') to stage a fitted look + sprite sheet", async () => {
    const onGenerate = vi.fn();
    render(StudioWizardModal, {
      initialDomain: "look",
      onGenerate,
      onClose: vi.fn(),
    });

    expect(screen.getByLabelText("Bound Unit ID")).toBeTruthy();
    await fireEvent.click(screen.getByRole("button", { name: /Generate & Stage/i }));
    expect(onGenerate).toHaveBeenCalledTimes(1);
    const res = onGenerate.mock.calls[0]![0];
    expect(res.primary.tab).toBe("looks");
    expect(res.primary.repoPath).toBe("crates/mush-pixel/looks/vanguard_tank.json");
    expect((res.primary.doc as { units?: string[] }).units).toEqual([
      "tacsim.unit.vanguard_tank",
    ]);
  });

  it("supports multi-good storefront bundles, live catalog station sync, and duplicate-good guards", async () => {
    const onGenerate = vi.fn();
    const onSubmitStorefront = vi.fn();
    render(StudioWizardModal, {
      initialDomain: "storefront",
      catalog: sampleCatalog(),
      onGenerate,
      onSubmitStorefront,
      onClose: vi.fn(),
    });

    // Syncing station slug to phobos_station auto-fills port + room from live catalog
    const stationInput = screen.getByLabelText("Station Slug") as HTMLInputElement;
    await fireEvent.input(stationInput, { target: { value: "phobos_station" } });
    expect((screen.getByLabelText("Port Entry ID") as HTMLInputElement).value).toBe("phobos_port");
    expect((screen.getByLabelText("Room Entry ID") as HTMLInputElement).value).toBe(
      "room.phobos_exchange",
    );

    // Add a second commodity row (picks unstocked catalog commodity "water" with ref price 140)
    await fireEvent.click(screen.getByRole("button", { name: "+ Add Commodity" }));
    const good2 = screen.getByLabelText("Commodity ID 2") as HTMLInputElement;
    expect(good2.value).toBe("water");

    // Duplicate commodity disables Generate button
    await fireEvent.input(good2, { target: { value: "structural_alloys" } });
    const submitBtn = screen.getByRole("button", { name: /Generate & Stage/i }) as HTMLButtonElement;
    expect(submitBtn.disabled).toBe(true);

    // Fix commodity #2 back to water and submit via onSubmitStorefront
    await fireEvent.input(good2, { target: { value: "water" } });
    expect(submitBtn.disabled).toBe(false);
    await fireEvent.click(submitBtn);
    expect(onSubmitStorefront).toHaveBeenCalledTimes(1);
    const spec = onSubmitStorefront.mock.calls[0]![0];
    expect(spec.stationSlug).toBe("phobos_station");
    expect(spec.portId).toBe("phobos_port");
    expect(spec.goods).toHaveLength(2);
    expect(spec.goods.map((g: { good: string }) => g.good)).toEqual([
      "structural_alloys",
      "water",
    ]);
  });

  it("prefills Unit Look fields from a selected live catalog unit", async () => {
    const onGenerate = vi.fn();
    render(StudioWizardModal, {
      initialDomain: "look",
      catalog: sampleCatalog(),
      onGenerate,
      onClose: vi.fn(),
    });

    const picker = screen.getByLabelText("Prefill from Catalog Unit") as HTMLSelectElement;
    await fireEvent.change(picker, { target: { value: "tacsim.unit.strider_mk2" } });
    await fireEvent.click(screen.getByRole("button", { name: /Generate & Stage/i }));

    expect(onGenerate).toHaveBeenCalledTimes(1);
    const res = onGenerate.mock.calls[0]![0];
    expect(res.primary.repoPath).toBe("crates/mush-pixel/looks/strider_mk2.json");
    const doc = res.primary.doc as { units?: string[]; doll?: { view?: string } };
    expect(doc.units).toEqual(["tacsim.unit.strider_mk2"]);
    expect(doc.doll?.view).toBe("upright");
  });

  it("displays live Storefront Bundle Economics preview and auto-tunes capital & room/port bindings in 1 click (PR 230)", async () => {
    render(StudioWizardModal, {
      initialDomain: "storefront",
      catalog: sampleCatalog(),
      onGenerate: vi.fn(),
      onSubmitStorefront: vi.fn(),
      onClose: vi.fn(),
    });

    // Switch station slug to phobos_station then break room + capital so Auto-Tune appears
    await fireEvent.input(screen.getByLabelText("Station Slug"), { target: { value: "phobos_station" } });
    await fireEvent.input(screen.getByLabelText("Room Entry ID"), { target: { value: "room.nonexistent" } });
    const previewBefore = screen.getByTestId("storefront-bundle-economics-preview");
    expect(previewBefore.textContent).toContain("1e/");

    await fireEvent.click(screen.getByTestId("storefront-autotune-btn"));
    expect((screen.getByLabelText("Room Entry ID") as HTMLInputElement).value).toBe("room.phobos_exchange");
    expect(screen.getByTestId("storefront-bundle-economics-preview").textContent).toContain("Grade A 100%");
  });

  it("B-019, B-021: offers no corridor and no raider wizard, and says why when one is asked for", async () => {
    render(StudioWizardModal, {
      initialDomain: "corridor",
      onGenerate: vi.fn(),
      onClose: vi.fn(),
    });
    expect(screen.queryByRole("button", { name: "New Solar Corridor" })).toBeNull();
    expect(screen.queryByRole("button", { name: "New Raider Encounters" })).toBeNull();
    expect(screen.getByTestId("wizard-unoffered").textContent).toContain("lane/ceres_phobos.json");

    await fireEvent.click(screen.getByRole("button", { name: "New Quest Pack" }));
    expect(screen.queryByTestId("wizard-unoffered")).toBeNull();
  });

  it("B-202: the preview is advice, and never says that a pack is ready", async () => {
    render(StudioWizardModal, { onGenerate: vi.fn(), onClose: vi.fn(), catalog: sampleCatalog() });
    expect(screen.getByTestId("wizard-quality-preview").textContent).toContain(
      "Advice only, not checked by the server",
    );
    await fireEvent.click(screen.getByRole("button", { name: "Storefront Bundle (3 Files)" }));
    expect(screen.getByTestId("storefront-bundle-economics-preview").textContent).toContain(
      "Advice only, not checked by the server",
    );
  });

  it("B-022: a quest looks at a detail that the chosen room has, and is blocked in a room with none", async () => {
    const onGenerate = vi.fn();
    const catalog = sampleCatalog();
    catalog.stations[0]!.rooms.push({
      id: "room.phobos_lounge",
      name: "Phobos Lounge",
      zone: "public",
      tags: [],
      details: ["tide clock", "bar"],
    });
    render(StudioWizardModal, { initialDomain: "quest", onGenerate, onClose: vi.fn(), catalog });

    const room = screen.getByLabelText("Checkpoint Room ID") as HTMLInputElement;
    const submit = screen.getByRole("button", { name: /Generate & Stage/i }) as HTMLButtonElement;
    expect(room.value).toBe("room.phobos_lounge");
    await fireEvent.click(submit);
    const entries = onGenerate.mock.calls[0]![0].primary.doc.entries;
    expect(entries["quest.freeport_dispatch_arrival"].def.checkpoints[0].detail).toBe("tide clock");

    await fireEvent.input(room, { target: { value: "room.phobos_exchange" } });
    expect(submit.disabled).toBe(true);
    await fireEvent.change(screen.getByLabelText("Quest Arc Archetype"), {
      target: { value: "trade_delivery" },
    });
    expect(submit.disabled).toBe(false);
  });

  it("switches to New Quest Pack domain, displays Grade A 100% pre-stage preview, and stages quests pack (PR 238)", async () => {
    const onGenerate = vi.fn();
    render(StudioWizardModal, {
      onGenerate,
      onClose: vi.fn(),
      catalog: sampleCatalog(),
    });

    await fireEvent.click(screen.getByRole("button", { name: "New Quest Pack" }));
    expect(screen.getByLabelText("Quest Arc Archetype")).toBeTruthy();
    expect(screen.getByTestId("wizard-quality-preview").textContent).toContain("Grade A (100%");

    // The catalog does not know this station, so the author names the detail.
    await fireEvent.input(screen.getByLabelText("Station Pack ID"), {
      target: { value: "neighborhood.ceres_freeport" },
    });
    await fireEvent.change(screen.getByLabelText("Quest Arc Archetype"), {
      target: { value: "branching_choice_arc" },
    });
    await fireEvent.click(screen.getByRole("button", { name: /Generate & Stage/i }));
    expect(onGenerate).toHaveBeenCalledTimes(1);
    const res = onGenerate.mock.calls[0]![0];
    expect(res.primary.tab).toBe("quests");
    expect(res.primary.repoPath).toBe("quests/freeport_dispatch.json");
    expect(res.primary.id).toBe("tacsim.quests.freeport_dispatch");
    expect(res.summary).toContain("3 quests");
  });

  it("switches to New Tactical Arena domain, displays Grade A 100% pre-stage preview, and stages arena pack (PR 243)", async () => {
    const onGenerate = vi.fn();
    render(StudioWizardModal, {
      onGenerate,
      onClose: vi.fn(),
      catalog: sampleCatalog(),
    });

    await fireEvent.click(screen.getByRole("button", { name: "New Tactical Arena" }));
    expect(screen.getByLabelText("Arena Archetype")).toBeTruthy();
    expect(screen.getByTestId("wizard-quality-preview").textContent).toContain("Grade A (100%");

    await fireEvent.change(screen.getByLabelText("Arena Archetype"), {
      target: { value: "twin_ridge_assault" },
    });
    await fireEvent.click(screen.getByRole("button", { name: /Generate & Stage/i }));
    expect(onGenerate).toHaveBeenCalledTimes(1);
    const res = onGenerate.mock.calls[0]![0];
    expect(res.primary.tab).toBe("components");
    expect(res.primary.repoPath).toBe("arenas/dust_basin.json");
    expect(res.primary.id).toBe("tacsim.pack.dust_basin");
    expect(res.summary).toContain("6v6");
  });

  it("switches to New Cast Pack domain, pre-fills live catalog station/rooms for Grade A 100% preview, and stages cast pack (PR 254)", async () => {
    const onGenerate = vi.fn();
    render(StudioWizardModal, {
      onGenerate,
      onClose: vi.fn(),
      catalog: sampleCatalog(),
    });

    await fireEvent.click(screen.getByRole("button", { name: "New Cast Pack" }));
    expect(screen.getByLabelText("Cast Pack Archetype")).toBeTruthy();
    expect(screen.getByTestId("wizard-quality-preview").textContent).toContain("Grade A (100%");

    await fireEvent.change(screen.getByLabelText("Cast Pack Archetype"), {
      target: { value: "trade_consortium" },
    });
    expect(screen.getByTestId("wizard-quality-preview").textContent).toContain("Grade A (100%");

    await fireEvent.click(screen.getByRole("button", { name: /Generate & Stage/i }));
    expect(onGenerate).toHaveBeenCalledTimes(1);
    const res = onGenerate.mock.calls[0]![0];
    expect(res.primary.tab).toBe("npcs");
    expect(res.primary.repoPath).toMatch(/^cast\/.+\.json$/);
    expect(res.summary).toContain("3 cast members, 1 lore pool");
  });

  it("switches to New Region Biome domain, previews Grade A 100%, and stages atlas region pack (PR 257)", async () => {
    const onGenerate = vi.fn();
    render(StudioWizardModal, {
      onGenerate,
      onClose: vi.fn(),
      catalog: sampleCatalog(),
    });

    await fireEvent.click(screen.getByRole("button", { name: "New Region Biome" }));
    expect(screen.getByLabelText("Region Biome Archetype")).toBeTruthy();
    expect(screen.getByTestId("wizard-quality-preview").textContent).toContain("Grade A (100%");

    await fireEvent.change(screen.getByLabelText("Region Biome Archetype"), {
      target: { value: "canyon_ice_shelf" },
    });
    expect(screen.getByTestId("wizard-quality-preview").textContent).toContain("Grade A (100%");

    await fireEvent.click(screen.getByRole("button", { name: /Generate & Stage/i }));
    expect(onGenerate).toHaveBeenCalledTimes(1);
    const res = onGenerate.mock.calls[0]![0];
    expect(res.primary.tab).toBe("stations");
    expect(res.primary.repoPath).toBe("atlas/region.vesta_basin.json");
    expect(res.summary).toContain("2 localities");
  });

  it("switches to New Mind Doctrine domain, previews Grade A 100%, and stages 3-file triad (PR 261)", async () => {
    const onGenerate = vi.fn();
    render(StudioWizardModal, {
      onGenerate,
      onClose: vi.fn(),
      catalog: sampleCatalog(),
    });

    await fireEvent.click(screen.getByRole("button", { name: "New Mind Doctrine" }));
    expect(screen.getByLabelText("Mind Doctrine Archetype")).toBeTruthy();
    expect(screen.getByTestId("wizard-quality-preview").textContent).toContain("Grade A (100%");

    await fireEvent.change(screen.getByLabelText("Mind Doctrine Archetype"), {
      target: { value: "command_overwatch" },
    });
    expect(screen.getByTestId("wizard-quality-preview").textContent).toContain("Grade A (100%");

    await fireEvent.click(screen.getByRole("button", { name: /Generate & Stage/i }));
    expect(onGenerate).toHaveBeenCalledTimes(1);
    const res = onGenerate.mock.calls[0]![0];
    expect(res.primary.tab).toBe("components");
    expect(res.primary.repoPath).toBe("minds/house/iron_picket.manifest.json");
    expect(res.companions).toHaveLength(2);
    expect(res.summary).toContain("Class III, 4500 ops, 4 presets, 3 files");
  });

  it("B-388: opens for the room, port or unit that it is given", async () => {
    const catalog = sampleCatalog();
    catalog.stations[0]!.rooms.push({ id: "room.phobos_berth", name: "Berth", zone: "public", tags: [], details: [] });
    const place = {
      label: "", reason: "", stationPackId: "neighborhood.phobos_station", stationSlug: "phobos_station",
      roomId: "room.phobos_berth", portId: "phobos_port", unitId: "",
    };
    const value = (label: string | RegExp) => (screen.getByLabelText(label) as HTMLInputElement).value;
    const props = { catalog, onGenerate: vi.fn(), onClose: vi.fn() };
    const shop = render(StudioWizardModal, { ...props, initialDomain: "storefront", place: { ...place, domain: "storefront" } });
    expect(value("Station Slug")).toBe("phobos_station");
    expect(document.querySelector<HTMLInputElement>('[list="wiz-port-ids"]')!.value).toBe("phobos_port");
    expect(document.querySelector<HTMLInputElement>('[list="wiz-room-ids"]')!.value).toBe("room.phobos_berth");
    shop.unmount();
    render(StudioWizardModal, {
      ...props, initialDomain: "look", place: { ...place, domain: "look", unitId: "tacsim.unit.strider_mk2" },
    });
    expect(value("Prefill from Catalog Unit")).toBe("tacsim.unit.strider_mk2");
  });

  it("B-405: a look for an unarmed unit has no mounts, also after an armed unit was chosen", async () => {
    const catalog = sampleCatalog();
    catalog.units.push({ ...catalog.units[0]!, unit_id: "tacsim.unit.hauler", label: "Hauler", class: "ship", sections: ["hull"], weapon_count: 0, weapon_slots: [] });
    const onGenerate = vi.fn();
    render(StudioWizardModal, { initialDomain: "look", catalog, onGenerate, onClose: vi.fn() });
    const picker = screen.getByLabelText("Prefill from Catalog Unit") as HTMLSelectElement;
    await fireEvent.change(picker, { target: { value: "tacsim.unit.strider_mk2" } });
    await fireEvent.change(picker, { target: { value: "tacsim.unit.hauler" } });
    await fireEvent.click(screen.getByRole("button", { name: /Generate & Stage/i }));
    const doc = onGenerate.mock.calls[0]![0].primary.doc;
    expect(doc.weapons).toBeUndefined();
    expect(JSON.stringify(doc.sprites)).toContain('"front"');
    expect(JSON.stringify(doc.sprites)).not.toContain("muzzles");
  });
});
