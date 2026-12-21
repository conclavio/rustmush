<script lang="ts">
  // One-Click Content Creation Wizard modal for generating new Stations,
  // Ships / Combat Units, Unit Looks, Components / Recipes, and Storefronts
  // directly into the Workspace.
  import { onMount } from "svelte";
  import {
    buildNewArenaDraft,
    buildNewCastPackDraft,
    buildNewComponentDraft,
    buildNewCorridorDraft,
    buildNewEncounterDraft,
    buildNewLookDraft,
    buildNewMindDoctrineDraft,
    buildNewQuestPackDraft,
    buildNewRegionBiomeDraft,
    buildNewStationDraft,
    buildNewUnitDraft,
    previewWizardDraftQuality,
    sanitizeSlug,
    type ArenaArchetype,
    type CastPackArchetype,
    type ComponentArchetype,
    type CorridorArchetype,
    type EncounterArchetype,
    type MindDoctrineArchetype,
    type QuestPackArchetype,
    type RegionBiomeArchetype,
    type StationArchetype,
    type UnitArchetype,
    type WizardResult,
  } from "$lib/content/studio-wizards";
  import {
    analyzeStorefrontBundleEconomics,
    autoTuneStorefrontBundleSpec,
    buildStorefrontBundleDraft,
    validateStorefrontBundle,
    type StorefrontBundleSpec,
    type StorefrontGoodSpec,
  } from "$lib/content/storefront-bundle";
  import type { CatalogData } from "$lib/content/store";
  import { fullRepoPath, type StagedWorkspaceFile } from "$lib/content/workspace-pr";

  export type WizardDomain =
    | "station"
    | "unit"
    | "look"
    | "component"
    | "storefront"
    | "corridor"
    | "quest"
    | "arena"
    | "encounter"
    | "cast"
    | "region"
    | "mind";

  interface GoodDraftRow {
    id: number;
    good: string;
    askPriceMajor: number;
    stockQty: number;
    bidPriceMajor: number;
    intakeQty: number;
  }

  const FALLBACK_GOODS = [
    "structural_alloys",
    "industrial_parts",
    "water",
    "carbon_ore",
    "ration_packs",
    "propellant_slush",
  ];

  const FACTION_OPTIONS = [
    "company",
    "syndicate",
    "coop",
    "guild",
    "authority",
    "independent",
  ];

  let {
    onGenerate,
    onSubmitStorefront,
    onClose,
    initialDomain = "station",
    catalog,
    stagedFiles = [],
  }: {
    onGenerate: (result: WizardResult) => void;
    onSubmitStorefront?: (spec: StorefrontBundleSpec) => void | Promise<void>;
    onClose: () => void;
    initialDomain?: WizardDomain;
    catalog?: CatalogData;
    stagedFiles?: ReadonlyArray<Pick<StagedWorkspaceFile, "id" | "repoPath">>;
  } = $props();

  let domain = $state<WizardDomain>("station");
  let slug = $state<string>("vesta_outpost");
  let title = $state<string>("Vesta Outpost");
  let stationArchetype = $state<StationArchetype>("orbital_hub");
  let decks = $state<number>(2);
  let includeStarterCast = $state<boolean>(true);
  let includeRegionPack = $state<boolean>(false);
  let unitArchetype = $state<UnitArchetype>("corvette");
  let componentArchetype = $state<ComponentArchetype>("weapon");

  // Solar Corridor fields
  let corridorArchetype = $state<CorridorArchetype>("belt_trade_spur");
  let corridorOriginName = $state<string>("Vesta Anchor");
  let corridorTerminusName = $state<string>("Pallas Terminus");
  let corridorIncludeMiningSite = $state<boolean>(true);

  // Quest Pack fields
  let questArchetype = $state<QuestPackArchetype>("station_onboarding");
  let questStationPackId = $state<string>("neighborhood.ceres_freeport");
  let questRoomEntry = $state<string>("room.c07_exchange");
  let questGiverNpc = $state<string>("npc.petrossian");
  let questGiverNpcPack = $state<string>("neighborhood.ceres_freeport");
  let questDestination = $state<string>("ceres");

  // Tactical Arena fields
  let arenaArchetype = $state<ArenaArchetype>("crossroads_skirmish");
  let arenaUnitId = $state<string>("tacsim.unit.line_tank");
  let arenaHoldSeconds = $state<number>(120);

  // Frontier Raider Encounter fields
  let encounterArchetype = $state<EncounterArchetype>("frontier_skirmish");
  let encounterSitePortId = $state<string>("ahuna_port");
  let encounterCarrierUnit = $state<string>("tacsim.unit.dray");
  let encounterPrimaryHullUnit = $state<string>("tacsim.unit.line_tank");
  let encounterHeavyHullUnit = $state<string>("tacsim.unit.heavy_mk1");

  // Standalone Cast Pack fields
  let castArchetype = $state<CastPackArchetype>("station_operations");
  let castStationPackId = $state<string>("neighborhood.ceres_freeport");
  let castPrimaryRoom = $state<string>("room.c04_concourse");
  let castSecondaryRoom = $state<string>("room.c06_exchange");

  // Region Biome fields
  let regionArchetype = $state<RegionBiomeArchetype>("regolith_crater_basin");
  let regionBody = $state<string>("vesta");
  let regionResolutionCm = $state<number>(1000);

  // Mind Doctrine Triad fields
  let mindArchetype = $state<MindDoctrineArchetype>("skirmish_picket");
  let mindPublisher = $state<string>("house");

  // Unit Look fields
  let lookUnitId = $state<string>("tacsim.unit.vanguard_tank");
  let lookShortCode = $state<string>("VGD");
  let lookSpriteKind = $state<"vehicle" | "walker" | "drone">("vehicle");
  let lookSectionsText = $state<string>("hull, turret");
  let lookWeaponsText = $state<string>("cannon_105, coax_mg");
  let lookIncludeSprites = $state<boolean>(true);

  // Storefront 3-file bundle fields
  let sfStationSlug = $state<string>("ceres_freeport");
  let sfPortId = $state<string>("ceres_port");
  let sfRoomId = $state<string>("room.c10_slack_line");
  let sfClerkName = $state<string>("Tamsin Sato");
  let sfCapitalMajor = $state<number>(60000);
  let sfFaction = $state<string>("company");
  let nextGoodRowId = 2;
  let sfGoods = $state<GoodDraftRow[]>([
    {
      id: 1,
      good: "structural_alloys",
      askPriceMajor: 720,
      stockQty: 240,
      bidPriceMajor: 0,
      intakeQty: 120,
    },
  ]);

  const stationChoices = $derived(
    (catalog?.stations ?? []).map((s) => ({
      slug: s.pack_id.replace(/^neighborhood\./, ""),
      packId: s.pack_id,
      name: s.name ?? s.pack_id,
      rooms: s.rooms ?? [],
    })),
  );
  const matchedStation = $derived(
    stationChoices.find((s) => s.slug === sanitizeSlug(sfStationSlug, "")) ?? null,
  );
  const portChoices = $derived(catalog?.ports ?? []);
  const goodChoices = $derived(catalog?.goods ?? []);
  const unitChoices = $derived(catalog?.units ?? []);
  const npcChoices = $derived(catalog?.npcs ?? []);
  const matchedQuestStation = $derived(
    stationChoices.find((s) => s.packId === questStationPackId.trim()) ?? null,
  );

  function buildStorefrontSpec(): StorefrontBundleSpec {
    const goods: StorefrontGoodSpec[] = sfGoods.map((row) => ({
      good: row.good,
      askPriceMajor: row.askPriceMajor,
      stockQty: row.stockQty,
      bidPriceMajor: row.bidPriceMajor > 0 ? row.bidPriceMajor : undefined,
      intakeQty: row.bidPriceMajor > 0 ? row.intakeQty : undefined,
    }));
    return {
      stationSlug: sfStationSlug,
      portId: sfPortId,
      roomId: sfRoomId,
      vendorSlug: slug,
      orgName: title,
      clerkName: sfClerkName,
      capitalMajor: sfCapitalMajor,
      faction: sfFaction,
      goods,
    };
  }

  const storefrontValidation = $derived(
    domain === "storefront" ? validateStorefrontBundle(buildStorefrontSpec()) : null,
  );
  const storefrontEconomics = $derived(
    domain === "storefront"
      ? analyzeStorefrontBundleEconomics(buildStorefrontSpec(), catalog ?? null)
      : null,
  );

  function applyStorefrontAutoTune(): void {
    const res = autoTuneStorefrontBundleSpec(buildStorefrontSpec(), catalog ?? null);
    if (!res.changed) return;
    sfPortId = res.tunedSpec.portId;
    sfRoomId = res.tunedSpec.roomId;
    sfCapitalMajor = res.tunedSpec.capitalMajor;
    sfGoods = res.tunedSpec.goods.map((g, idx) => ({
      id: sfGoods[idx]?.id ?? nextGoodRowId++,
      good: g.good,
      askPriceMajor: g.askPriceMajor,
      stockQty: g.stockQty,
      bidPriceMajor: g.bidPriceMajor ?? 0,
      intakeQty: g.intakeQty ?? 120,
    }));
  }

  const targetFiles = $derived.by(() => {
    const existingIds = new Set<string>([
      ...(catalog?.packs ?? []).map((p) => p.id),
      ...stagedFiles.map((f) => f.id),
    ]);
    const existingPaths = new Set<string>([
      ...(catalog?.packs ?? []).map((p) => fullRepoPath(p.repo_path)),
      ...stagedFiles.map((f) => fullRepoPath(f.repoPath)),
    ]);
    const isExisting = (id: string, repoPath: string): boolean =>
      existingIds.has(id) || existingPaths.has(fullRepoPath(repoPath));
    const clean = sanitizeSlug(
      slug,
      domain === "station"
        ? "new_station"
        : domain === "unit"
          ? "custom_unit"
          : domain === "look"
            ? "custom_look"
            : domain === "storefront"
              ? "belt_factor"
              : domain === "corridor"
                ? "vesta_ceres_spur"
                : domain === "quest"
                  ? "freeport_dispatch"
                  : domain === "arena"
                    ? "dust_basin"
                    : domain === "encounter"
                      ? "belt_raiders"
                      : domain === "cast"
                        ? "vesta_hub"
                        : domain === "region"
                          ? "vesta_basin"
                          : domain === "mind"
                            ? "iron_picket"
                            : "custom_component",
    );
    if (domain === "station") {
      const files = [
        {
          id: `neighborhood.${clean}`,
          repoPath: `atlas/neighborhood.${clean}.json`,
          exists: isExisting(`neighborhood.${clean}`, `atlas/neighborhood.${clean}.json`),
        },
      ];
      if (includeStarterCast) {
        files.push({
          id: `tacsim.cast.${clean}`,
          repoPath: `cast/${clean}.json`,
          exists: isExisting(`tacsim.cast.${clean}`, `cast/${clean}.json`),
        });
      }
      if (includeRegionPack) {
        files.push({
          id: `region.${clean}`,
          repoPath: `atlas/region.${clean}.json`,
          exists: isExisting(`region.${clean}`, `atlas/region.${clean}.json`),
        });
      }
      return files;
    }
    if (domain === "unit") {
      return [
        {
          id: `tacsim.pack.${clean}`,
          repoPath: `units/${clean}.json`,
          exists: isExisting(`tacsim.pack.${clean}`, `units/${clean}.json`),
        },
      ];
    }
    if (domain === "look") {
      const rp = `crates/mush-pixel/looks/${clean}.json`;
      return [{ id: rp, repoPath: rp, exists: isExisting(rp, rp) }];
    }
    if (domain === "storefront") {
      const st = sanitizeSlug(sfStationSlug, "ceres_freeport");
      const stId = `neighborhood.${st}`;
      const castId = `tacsim.cast.${st}`;
      const laneId = "tacsim.lane.ceres_phobos";
      return [
        { id: stId, repoPath: `atlas/${stId}.json`, exists: isExisting(stId, `atlas/${stId}.json`) },
        { id: castId, repoPath: `cast/${st}.json`, exists: isExisting(castId, `cast/${st}.json`) },
        { id: laneId, repoPath: "lane/ceres_phobos.json", exists: isExisting(laneId, "lane/ceres_phobos.json") },
      ];
    }
    if (domain === "corridor") {
      return [
        {
          id: `tacsim.lane.${clean}`,
          repoPath: `lane/${clean}.json`,
          exists: isExisting(`tacsim.lane.${clean}`, `lane/${clean}.json`),
        },
      ];
    }
    if (domain === "quest") {
      return [
        {
          id: `tacsim.quests.${clean}`,
          repoPath: `quests/${clean}.json`,
          exists: isExisting(`tacsim.quests.${clean}`, `quests/${clean}.json`),
        },
      ];
    }
    if (domain === "arena") {
      return [
        {
          id: `tacsim.pack.${clean}`,
          repoPath: `arenas/${clean}.json`,
          exists: isExisting(`tacsim.pack.${clean}`, `arenas/${clean}.json`),
        },
      ];
    }
    if (domain === "encounter") {
      return [
        {
          id: `tacsim.field.${clean}`,
          repoPath: `field/${clean}.json`,
          exists: isExisting(`tacsim.field.${clean}`, `field/${clean}.json`),
        },
      ];
    }
    if (domain === "cast") {
      return [
        {
          id: `tacsim.cast.${clean}`,
          repoPath: `cast/${clean}.json`,
          exists: isExisting(`tacsim.cast.${clean}`, `cast/${clean}.json`),
        },
      ];
    }
    if (domain === "region") {
      return [
        {
          id: `region.${clean}`,
          repoPath: `atlas/region.${clean}.json`,
          exists: isExisting(`region.${clean}`, `atlas/region.${clean}.json`),
        },
      ];
    }
    if (domain === "mind") {
      return [
        {
          id: `tacsim.mind.${clean}`,
          repoPath: `minds/house/${clean}.manifest.json`,
          exists: isExisting(`tacsim.mind.${clean}`, `minds/house/${clean}.manifest.json`),
        },
        {
          id: `tacsim.mind.${clean}.envelope`,
          repoPath: `minds/house/${clean}.envelope.json`,
          exists: isExisting(`tacsim.mind.${clean}.envelope`, `minds/house/${clean}.envelope.json`),
        },
        {
          id: `tacsim.mind.${clean}.script`,
          repoPath: `minds/house/${clean}.rhai`,
          exists: isExisting(`tacsim.mind.${clean}.script`, `minds/house/${clean}.rhai`),
        },
      ];
    }
    const folder =
      componentArchetype === "recipe"
        ? "industry"
        : componentArchetype === "sensor_ecm"
          ? "sensors"
          : componentArchetype === "space_mount"
            ? "space"
            : "weapons";
    return [
      {
        id: `tacsim.pack.${clean}`,
        repoPath: `${folder}/${clean}.json`,
        exists: isExisting(`tacsim.pack.${clean}`, `${folder}/${clean}.json`),
      },
    ];
  });

  const hasNonStorefrontCollision = $derived(
    domain !== "storefront" && targetFiles.some((f) => f.exists),
  );

  const wizardQualityPreview = $derived.by(() => {
    if (domain === "storefront") return null;
    try {
      let result: WizardResult;
      if (domain === "station") {
        result = buildNewStationDraft({
          slug,
          name: title,
          archetype: stationArchetype,
          decks,
          includeStarterCast,
          includeRegionPack,
        });
      } else if (domain === "unit") {
        result = buildNewUnitDraft({
          slug,
          label: title,
          archetype: unitArchetype,
        });
      } else if (domain === "look") {
        const secs = lookSectionsText
          .split(",")
          .map((s) => s.trim())
          .filter(Boolean);
        const weps = lookWeaponsText
          .split(",")
          .map((s) => s.trim())
          .filter(Boolean);
        result = buildNewLookDraft({
          slug,
          label: title,
          shortCode: lookShortCode,
          unitId: lookUnitId,
          spriteKind: lookSpriteKind,
          sections: secs.length > 0 ? secs : ["hull"],
          weaponSlots: weps,
          includeStarterSprites: lookIncludeSprites,
        });
      } else if (domain === "corridor") {
        result = buildNewCorridorDraft({
          slug,
          label: title,
          archetype: corridorArchetype,
          originName: corridorOriginName,
          terminusName: corridorTerminusName,
          includeMiningSite: corridorIncludeMiningSite,
        });
      } else if (domain === "quest") {
        result = buildNewQuestPackDraft({
          slug,
          label: title,
          archetype: questArchetype,
          stationPackId: questStationPackId,
          roomEntry: questRoomEntry,
          giverNpc: questGiverNpc,
          giverNpcPack: questGiverNpcPack,
          destination: questDestination,
        });
      } else if (domain === "arena") {
        result = buildNewArenaDraft({
          slug,
          label: title,
          archetype: arenaArchetype,
          unitId: arenaUnitId,
          holdSeconds: arenaHoldSeconds,
        });
      } else if (domain === "encounter") {
        result = buildNewEncounterDraft({
          slug,
          label: title,
          archetype: encounterArchetype,
          sitePortId: encounterSitePortId,
          carrierUnit: encounterCarrierUnit,
          primaryHullUnit: encounterPrimaryHullUnit,
          heavyHullUnit: encounterHeavyHullUnit,
        });
      } else if (domain === "cast") {
        result = buildNewCastPackDraft({
          slug,
          label: title,
          archetype: castArchetype,
          stationPackId: castStationPackId,
          primaryRoom: castPrimaryRoom,
          secondaryRoom: castSecondaryRoom,
        });
      } else if (domain === "region") {
        result = buildNewRegionBiomeDraft({
          slug,
          label: title,
          archetype: regionArchetype,
          body: regionBody,
          groundResolutionCm: regionResolutionCm,
        });
      } else if (domain === "mind") {
        result = buildNewMindDoctrineDraft({
          slug,
          label: title,
          archetype: mindArchetype,
          publisher: mindPublisher,
        });
      } else {
        result = buildNewComponentDraft({
          slug,
          label: title,
          archetype: componentArchetype,
        });
      }
      return previewWizardDraftQuality(result, catalog ?? null);
    } catch {
      return null;
    }
  });

  function addStorefrontGood(): void {
    const used = new Set(sfGoods.map((g) => g.good.trim().toLowerCase()));
    const catPick = goodChoices.find((g) => !used.has(g.id.toLowerCase()));
    const fallbackPick = FALLBACK_GOODS.find((id) => !used.has(id));
    const goodId = catPick?.id ?? fallbackPick ?? `custom_good_${nextGoodRowId}`;
    const ask =
      catPick && catPick.reference_major > 0
        ? Math.max(10, Math.round(catPick.reference_major))
        : 320;
    sfGoods = [
      ...sfGoods,
      {
        id: nextGoodRowId++,
        good: goodId,
        askPriceMajor: ask,
        stockQty: 120,
        bidPriceMajor: 0,
        intakeQty: 120,
      },
    ];
  }

  function removeStorefrontGood(rowId: number): void {
    if (sfGoods.length <= 1) return;
    sfGoods = sfGoods.filter((g) => g.id !== rowId);
  }

  function syncStationDefaults(nextSlug: string): void {
    sfStationSlug = nextSlug;
    const clean = sanitizeSlug(nextSlug, "");
    if (!clean) return;
    const matchPort = portChoices.find(
      (p) => p.area === `neighborhood.${clean}` || p.location === clean || p.venue === clean,
    );
    if (matchPort) sfPortId = matchPort.id;
    const matchStation = stationChoices.find((s) => s.slug === clean);
    if (matchStation && matchStation.rooms.length > 0) {
      const preferred =
        matchStation.rooms.find(
          (r) =>
            r.id.includes("exchange") ||
            r.id.includes("concourse") ||
            r.id.includes("slack_line") ||
            r.name.toLowerCase().includes("exchange"),
        ) ?? matchStation.rooms[0];
      if (preferred) sfRoomId = preferred.id;
    }
  }

  function prefillLookFromUnit(unitId: string): void {
    const unit = unitChoices.find((u) => u.unit_id === unitId);
    if (!unit) return;
    lookUnitId = unit.unit_id;
    const derivedSlug = sanitizeSlug(unit.unit_id.replace(/^tacsim\.unit\./, ""), "unit_look");
    slug = derivedSlug;
    title = unit.label || derivedSlug;
    const badgeChars = derivedSlug.replace(/[^a-z0-9]/g, "").slice(0, 3).toUpperCase();
    lookShortCode = badgeChars || "UNT";
    lookSpriteKind =
      unit.class === "walker" ? "walker" : unit.class === "drone" ? "drone" : "vehicle";
    if (unit.sections && unit.sections.length > 0) {
      lookSectionsText = unit.sections.join(", ");
    }
    if (unit.weapon_slots && unit.weapon_slots.length > 0) {
      lookWeaponsText = unit.weapon_slots.join(", ");
    }
  }

  function switchDomain(next: WizardDomain): void {
    domain = next;
    if (next === "station") {
      slug = "vesta_outpost";
      title = "Vesta Outpost";
    } else if (next === "unit") {
      slug = "clipper_mk1";
      title = "Clipper Fast Hauler";
    } else if (next === "look") {
      slug = "vanguard_tank";
      title = "Vanguard Tank";
      lookUnitId = "tacsim.unit.vanguard_tank";
      lookShortCode = "VGD";
      lookSpriteKind = "vehicle";
      lookSectionsText = "hull, turret";
      lookWeaponsText = "cannon_105, coax_mg";
      lookIncludeSprites = true;
    } else if (next === "storefront") {
      slug = "belt_alloys_factor";
      title = "Belt Alloys Factor";
    } else if (next === "corridor") {
      slug = "vesta_pallas_spur";
      title = "Vesta-Pallas Trade Spur";
      corridorOriginName = "Vesta Anchor";
      corridorTerminusName = "Pallas Terminus";
      corridorArchetype = "belt_trade_spur";
      corridorIncludeMiningSite = true;
    } else if (next === "quest") {
      slug = "freeport_dispatch";
      title = "Freeport Dispatch";
      questArchetype = "station_onboarding";
      const firstStation = stationChoices[0];
      questStationPackId = firstStation?.packId ?? "neighborhood.ceres_freeport";
      questRoomEntry = firstStation?.rooms[0]?.id ?? "room.c07_exchange";
      const questGiver = npcChoices.find((n) => n.interfaces.includes("quest")) ?? npcChoices[0];
      questGiverNpc = questGiver?.entry_id ?? "npc.petrossian";
      questGiverNpcPack = questGiver?.room_pack || questStationPackId;
      questDestination = "ceres";
    } else if (next === "arena") {
      slug = "dust_basin";
      title = "Dust Basin";
      arenaArchetype = "crossroads_skirmish";
      arenaUnitId = "tacsim.unit.line_tank";
      arenaHoldSeconds = 120;
    } else if (next === "encounter") {
      slug = "belt_raiders";
      title = "Belt Raiders";
      encounterArchetype = "frontier_skirmish";
      encounterSitePortId = portChoices[0]?.id ?? "ahuna_port";
      const firstShip = unitChoices.find((u) => u.is_ship);
      encounterCarrierUnit = firstShip?.unit_id ?? unitChoices[0]?.unit_id ?? "tacsim.unit.dray";
      const firstGround = unitChoices.find((u) => !u.is_ship);
      encounterPrimaryHullUnit =
        firstGround?.unit_id ?? unitChoices[0]?.unit_id ?? "tacsim.unit.line_tank";
      const firstHeavy = unitChoices.find(
        (u) => !u.is_ship && (u.unit_id.includes("heavy") || u.total_armor >= 1200),
      );
      encounterHeavyHullUnit =
        firstHeavy?.unit_id ??
        (unitChoices.length > 0 ? encounterPrimaryHullUnit : "tacsim.unit.heavy_mk1");
    } else if (next === "cast") {
      const staffedPacks = new Set(npcChoices.map((n) => n.room_pack));
      const targetStation =
        stationChoices.find((s) => !staffedPacks.has(s.packId)) ?? stationChoices[0];
      const stSlug = targetStation?.slug ?? "vesta_hub";
      slug = stSlug;
      title = targetStation?.name || "Vesta Hub";
      castArchetype = "station_operations";
      castStationPackId = targetStation?.packId ?? "neighborhood.ceres_freeport";
      castPrimaryRoom = targetStation?.rooms[0]?.id ?? "room.c04_concourse";
      castSecondaryRoom = targetStation?.rooms[1]?.id ?? castPrimaryRoom;
    } else if (next === "region") {
      slug = "vesta_basin";
      title = "Vesta Basin";
      regionArchetype = "regolith_crater_basin";
      regionBody = "vesta";
      regionResolutionCm = 1000;
    } else if (next === "mind") {
      slug = "iron_picket";
      title = "Iron Picket";
      mindArchetype = "skirmish_picket";
      mindPublisher = "house";
    } else {
      slug = "rail_75";
      title = "75 mm railgun";
    }
  }

  onMount(() => {
    if (initialDomain !== "station") {
      switchDomain(initialDomain);
    }
  });

  function parseCsvList(raw: string): string[] {
    return raw
      .split(",")
      .map((s) => s.trim())
      .filter((s) => s.length > 0);
  }

  function submitWizard(): void {
    if (hasNonStorefrontCollision) return;
    if (domain === "station") {
      onGenerate(
        buildNewStationDraft({
          slug,
          name: title,
          archetype: stationArchetype,
          decks,
          includeStarterCast,
          includeRegionPack,
        }),
      );
    } else if (domain === "unit") {
      onGenerate(
        buildNewUnitDraft({
          slug,
          label: title,
          archetype: unitArchetype,
        }),
      );
    } else if (domain === "look") {
      const sections = parseCsvList(lookSectionsText);
      const weaponSlots = parseCsvList(lookWeaponsText);
      onGenerate(
        buildNewLookDraft({
          slug,
          label: title,
          unitId: lookUnitId.trim() || undefined,
          shortCode: lookShortCode.trim() || undefined,
          sections: sections.length > 0 ? sections : undefined,
          weaponSlots: weaponSlots.length > 0 ? weaponSlots : undefined,
          spriteKind: lookSpriteKind,
          includeStarterSprites: lookIncludeSprites,
        }),
      );
    } else if (domain === "storefront") {
      if (storefrontValidation && !storefrontValidation.ok) return;
      const spec = buildStorefrontSpec();
      if (onSubmitStorefront) {
        void onSubmitStorefront(spec);
      } else {
        onGenerate(buildStorefrontBundleDraft(spec));
      }
    } else if (domain === "corridor") {
      onGenerate(
        buildNewCorridorDraft({
          slug,
          label: title,
          archetype: corridorArchetype,
          originName: corridorOriginName,
          terminusName: corridorTerminusName,
          includeMiningSite: corridorIncludeMiningSite,
        }),
      );
    } else if (domain === "quest") {
      onGenerate(
        buildNewQuestPackDraft({
          slug,
          label: title,
          archetype: questArchetype,
          stationPackId: questStationPackId,
          roomEntry: questRoomEntry,
          giverNpc: questGiverNpc,
          giverNpcPack: questGiverNpcPack,
          destination: questDestination,
        }),
      );
    } else if (domain === "arena") {
      onGenerate(
        buildNewArenaDraft({
          slug,
          label: title,
          archetype: arenaArchetype,
          unitId: arenaUnitId,
          holdSeconds: arenaHoldSeconds,
        }),
      );
    } else if (domain === "encounter") {
      onGenerate(
        buildNewEncounterDraft({
          slug,
          label: title,
          archetype: encounterArchetype,
          sitePortId: encounterSitePortId,
          carrierUnit: encounterCarrierUnit,
          primaryHullUnit: encounterPrimaryHullUnit,
          heavyHullUnit: encounterHeavyHullUnit,
        }),
      );
    } else if (domain === "cast") {
      onGenerate(
        buildNewCastPackDraft({
          slug,
          label: title,
          archetype: castArchetype,
          stationPackId: castStationPackId,
          primaryRoom: castPrimaryRoom,
          secondaryRoom: castSecondaryRoom,
        }),
      );
    } else if (domain === "region") {
      onGenerate(
        buildNewRegionBiomeDraft({
          slug,
          label: title,
          archetype: regionArchetype,
          body: regionBody,
          groundResolutionCm: regionResolutionCm,
        }),
      );
    } else if (domain === "mind") {
      onGenerate(
        buildNewMindDoctrineDraft({
          slug,
          label: title,
          archetype: mindArchetype,
          publisher: mindPublisher,
        }),
      );
    } else {
      onGenerate(
        buildNewComponentDraft({
          slug,
          label: title,
          archetype: componentArchetype,
        }),
      );
    }
  }
</script>

<div class="wizard-card" role="dialog" aria-label="New Content Creation Wizard">
  <div class="wiz-head">
    <strong>New Content Creation Wizard</strong>
    <button type="button" class="mini-btn" onclick={onClose}>Close</button>
  </div>

  <div class="wiz-tabs">
    <button
      type="button"
      class="pill"
      class:active={domain === "station"}
      onclick={() => switchDomain("station")}
    >
      New Station + Cast
    </button>
    <button
      type="button"
      class="pill"
      class:active={domain === "unit"}
      onclick={() => switchDomain("unit")}
    >
      New Ship / Unit
    </button>
    <button
      type="button"
      class="pill"
      class:active={domain === "look"}
      onclick={() => switchDomain("look")}
    >
      New Unit Look
    </button>
    <button
      type="button"
      class="pill"
      class:active={domain === "component"}
      onclick={() => switchDomain("component")}
    >
      New Component / Recipe
    </button>
    <button
      type="button"
      class="pill"
      class:active={domain === "storefront"}
      onclick={() => switchDomain("storefront")}
    >
      Storefront Bundle (3 Files)
    </button>
    <button
      type="button"
      class="pill"
      class:active={domain === "corridor"}
      onclick={() => switchDomain("corridor")}
    >
      New Solar Corridor
    </button>
    <button
      type="button"
      class="pill"
      class:active={domain === "quest"}
      onclick={() => switchDomain("quest")}
    >
      New Quest Pack
    </button>
    <button
      type="button"
      class="pill"
      class:active={domain === "arena"}
      onclick={() => switchDomain("arena")}
    >
      New Tactical Arena
    </button>
    <button
      type="button"
      class="pill"
      class:active={domain === "encounter"}
      onclick={() => switchDomain("encounter")}
    >
      New Raider Encounters
    </button>
    <button
      type="button"
      class="pill"
      class:active={domain === "cast"}
      onclick={() => switchDomain("cast")}
    >
      New Cast Pack
    </button>
    <button
      type="button"
      class="pill"
      class:active={domain === "region"}
      onclick={() => switchDomain("region")}
    >
      New Region Biome
    </button>
    <button
      type="button"
      class="pill"
      class:active={domain === "mind"}
      onclick={() => switchDomain("mind")}
    >
      New Mind Doctrine
    </button>
  </div>

  <div class="wiz-grid">
    <label class="field-label">
      <span>Slug (file &amp; pack id)</span>
      <input type="text" bind:value={slug} />
    </label>
    <label class="field-label">
      <span>Display Name / Label</span>
      <input type="text" bind:value={title} />
    </label>

    {#if domain === "station"}
      <label class="field-label">
        <span>Station Archetype</span>
        <select bind:value={stationArchetype}>
          <option value="orbital_hub">Orbital Hub</option>
          <option value="mining_outpost">Mining Outpost</option>
          <option value="drydock_bay">Drydock Bay</option>
          <option value="relay_platform">Relay Platform</option>
        </select>
      </label>
      <label class="field-label">
        <span>Decks (1–3)</span>
        <input type="number" min="1" max="3" bind:value={decks} />
      </label>
      <label class="checkbox-row">
        <input type="checkbox" bind:checked={includeStarterCast} />
        <span>Also generate companion starter Cast NPCs (Dockmaster + Trade Factor)</span>
      </label>
      <label class="checkbox-row">
        <input type="checkbox" bind:checked={includeRegionPack} />
        <span>Also generate companion Region Biome pack (atlas/region.&lt;slug&gt;.json)</span>
      </label>
    {:else if domain === "unit"}
      <label class="field-label">
        <span>Unit / Ship Archetype</span>
        <select bind:value={unitArchetype}>
          <option value="bulk_hauler">Bulk Hauler Ship (Dray class)</option>
          <option value="corvette">Customs Corvette (Capital)</option>
          <option value="line_tank">Line Tank (Armored)</option>
          <option value="scout_recon">Scout Recon Vehicle</option>
          <option value="assault_biped">Assault Biped Walker</option>
          <option value="drone">Automated Drone</option>
        </select>
      </label>
    {:else if domain === "look"}
      {#if unitChoices.length > 0}
        <label class="field-label full-row">
          <span>Prefill from Catalog Unit</span>
          <select
            aria-label="Prefill from Catalog Unit"
            value={unitChoices.some((u) => u.unit_id === lookUnitId) ? lookUnitId : ""}
            onchange={(e) => {
              const v = (e.currentTarget as HTMLSelectElement).value;
              if (v) prefillLookFromUnit(v);
            }}
          >
            <option value="">-- Select a unit to auto-fill sections &amp; weapon slots --</option>
            {#each unitChoices as u (u.unit_id)}
              <option value={u.unit_id}>{u.label} ({u.unit_id})</option>
            {/each}
          </select>
        </label>
      {/if}
      <label class="field-label">
        <span>Bound Unit ID</span>
        <input type="text" list="wiz-unit-ids" bind:value={lookUnitId} />
      </label>
      <datalist id="wiz-unit-ids">
        {#each unitChoices as u (u.unit_id)}
          <option value={u.unit_id}>{u.label}</option>
        {/each}
      </datalist>
      <label class="field-label">
        <span>Short Map Badge (1–4 chars)</span>
        <input type="text" maxlength="4" bind:value={lookShortCode} />
      </label>
      <label class="field-label">
        <span>Silhouette &amp; Sprite Archetype</span>
        <select bind:value={lookSpriteKind}>
          <option value="vehicle">Tracked / Wheeled Vehicle (top view)</option>
          <option value="walker">Biped Walker (upright view)</option>
          <option value="drone">Automated Drone (top view)</option>
        </select>
      </label>
      <label class="field-label">
        <span>Paper-Doll Sections (comma-separated)</span>
        <input type="text" bind:value={lookSectionsText} />
      </label>
      <label class="field-label">
        <span>Weapon Muzzle Slots (comma-separated)</span>
        <input type="text" bind:value={lookWeaponsText} />
      </label>
      <label class="checkbox-row">
        <input type="checkbox" bind:checked={lookIncludeSprites} />
        <span>Also generate starter 4-facing sprite sheet synced to weapon muzzles</span>
      </label>
    {:else if domain === "storefront"}
      <label class="field-label">
        <span>Station Slug</span>
        <input
          type="text"
          list="wiz-station-slugs"
          value={sfStationSlug}
          oninput={(e) => syncStationDefaults((e.currentTarget as HTMLInputElement).value)}
        />
      </label>
      <datalist id="wiz-station-slugs">
        {#each stationChoices as st (st.packId)}
          <option value={st.slug}>{st.name}</option>
        {/each}
      </datalist>
      <label class="field-label">
        <span>Port Entry ID</span>
        <input type="text" list="wiz-port-ids" bind:value={sfPortId} />
      </label>
      <datalist id="wiz-port-ids">
        {#each portChoices as p (p.id)}
          <option value={p.id}>{p.location || p.venue}</option>
        {/each}
      </datalist>
      <label class="field-label">
        <span>Room Entry ID</span>
        <input type="text" list="wiz-room-ids" bind:value={sfRoomId} />
      </label>
      <datalist id="wiz-room-ids">
        {#if matchedStation}
          {#each matchedStation.rooms as rm (rm.id)}
            <option value={rm.id}>{rm.name}</option>
          {/each}
        {/if}
      </datalist>
      <label class="field-label">
        <span>Signatory Clerk Name</span>
        <input type="text" bind:value={sfClerkName} />
      </label>
      <label class="field-label">
        <span>Starting Capital (cr)</span>
        <input type="number" min="1000" step="1000" bind:value={sfCapitalMajor} />
      </label>
      <label class="field-label">
        <span>Faction</span>
        <select bind:value={sfFaction}>
          {#each FACTION_OPTIONS as fac (fac)}
            <option value={fac}>{fac}</option>
          {/each}
        </select>
      </label>

      <div class="goods-box">
        <div class="goods-head">
          <span>Stocked Commodities ({sfGoods.length})</span>
          <button type="button" class="mini-btn" onclick={addStorefrontGood}>
            + Add Commodity
          </button>
        </div>
        <datalist id="wiz-good-ids">
          {#each goodChoices as g (g.id)}
            <option value={g.id}>{g.label} (ref {g.reference_major} cr)</option>
          {/each}
        </datalist>
        {#each sfGoods as row, idx (row.id)}
          <div class="good-row">
            <label class="field-label">
              <span>Commodity #{idx + 1}</span>
              <input
                type="text"
                aria-label={`Commodity ID ${idx + 1}`}
                list="wiz-good-ids"
                bind:value={row.good}
              />
            </label>
            <label class="field-label">
              <span>Ask (cr)</span>
              <input
                type="number"
                min="1"
                aria-label={`Ask Price ${idx + 1}`}
                bind:value={row.askPriceMajor}
              />
            </label>
            <label class="field-label">
              <span>Stock Qty</span>
              <input
                type="number"
                min="1"
                aria-label={`Stock Qty ${idx + 1}`}
                bind:value={row.stockQty}
              />
            </label>
            <label class="field-label">
              <span>Bid (0 = off)</span>
              <input
                type="number"
                min="0"
                aria-label={`Bid Price ${idx + 1}`}
                bind:value={row.bidPriceMajor}
              />
            </label>
            {#if row.bidPriceMajor > 0}
              <label class="field-label">
                <span>Intake Qty</span>
                <input
                  type="number"
                  min="1"
                  aria-label={`Intake Qty ${idx + 1}`}
                  bind:value={row.intakeQty}
                />
              </label>
            {/if}
            <button
              type="button"
              class="mini-btn danger-btn"
              title="Remove commodity"
              aria-label={`Remove Commodity ${idx + 1}`}
              disabled={sfGoods.length <= 1}
              onclick={() => removeStorefrontGood(row.id)}
            >
              ×
            </button>
          </div>
        {/each}
      </div>

      {#if storefrontValidation}
        <div class="bundle-preview">
          <span>
            Links: <code>{storefrontValidation.storefrontItemRef}</code> + <code>{storefrontValidation.signatoryNpcRef}</code>
          </span>
          {#if !storefrontValidation.ok}
            <strong class="bundle-err">
              {storefrontValidation.errors[0]}
              {#if storefrontValidation.errors.length > 1}
                (+{storefrontValidation.errors.length - 1} more)
              {/if}
            </strong>
          {/if}
        </div>
      {/if}
    {:else if domain === "corridor"}
      <label class="field-label">
        <span>Corridor Archetype</span>
        <select bind:value={corridorArchetype}>
          <option value="belt_trade_spur">Belt Trade Spur (2.36–2.77 AU)</option>
          <option value="outer_mining_loop">Outer Mining Loop (5.15–5.45 AU)</option>
          <option value="patrol_escort_lane">Patrol Escort Lane (1.52–2.15 AU)</option>
        </select>
      </label>
      <label class="field-label">
        <span>Origin Port Name</span>
        <input type="text" bind:value={corridorOriginName} />
      </label>
      <label class="field-label">
        <span>Terminus Port Name</span>
        <input type="text" bind:value={corridorTerminusName} />
      </label>
      <label class="checkbox-row">
        <input type="checkbox" bind:checked={corridorIncludeMiningSite} />
        <span>Include 16-block orbital mining claims site (A–D commons, E–P open)</span>
      </label>
    {:else if domain === "quest"}
      <label class="field-label">
        <span>Quest Arc Archetype</span>
        <select bind:value={questArchetype}>
          <option value="station_onboarding">Station Onboarding Chain (2 quests)</option>
          <option value="trade_delivery">Trade &amp; Survey Chain (2 quests)</option>
          <option value="branching_choice_arc">Branching Choice Arc (3 quests, 2 branches)</option>
        </select>
      </label>
      <label class="field-label">
        <span>Station Pack ID</span>
        <input type="text" list="wiz-quest-station-packs" bind:value={questStationPackId} />
      </label>
      <datalist id="wiz-quest-station-packs">
        {#each stationChoices as st (st.packId)}
          <option value={st.packId}>{st.name}</option>
        {/each}
      </datalist>
      <label class="field-label">
        <span>Checkpoint Room ID</span>
        <input type="text" list="wiz-quest-rooms" bind:value={questRoomEntry} />
      </label>
      <datalist id="wiz-quest-rooms">
        {#if matchedQuestStation}
          {#each matchedQuestStation.rooms as rm (rm.id)}
            <option value={rm.id}>{rm.name}</option>
          {/each}
        {/if}
      </datalist>
      <label class="field-label">
        <span>Giver NPC Entry ID</span>
        <input type="text" list="wiz-quest-npcs" bind:value={questGiverNpc} />
      </label>
      <datalist id="wiz-quest-npcs">
        {#each npcChoices as npc (npc.entry_id)}
          <option value={npc.entry_id}>{npc.name}</option>
        {/each}
      </datalist>
      <label class="field-label">
        <span>Destination Tag</span>
        <input type="text" bind:value={questDestination} />
      </label>
    {:else if domain === "arena"}
      <label class="field-label">
        <span>Arena Archetype</span>
        <select bind:value={arenaArchetype}>
          <option value="crossroads_skirmish">Crossroads Skirmish (256x256, 4v4)</option>
          <option value="twin_ridge_assault">Twin Ridge Assault (256x256, 6v6)</option>
          <option value="proving_duel_ground">Proving Duel Ground (128x128, 2v2)</option>
        </select>
      </label>
      <label class="field-label">
        <span>Spawn Unit ID</span>
        <input type="text" list="wiz-arena-units" bind:value={arenaUnitId} />
      </label>
      <datalist id="wiz-arena-units">
        {#each unitChoices as u (u.unit_id)}
          <option value={u.unit_id}>{u.label}</option>
        {/each}
      </datalist>
      <label class="field-label">
        <span>Hold Objective Duration (s)</span>
        <input type="number" min="10" max="3600" step="10" bind:value={arenaHoldSeconds} />
      </label>
    {:else if domain === "encounter"}
      <label class="field-label">
        <span>Encounter Archetype</span>
        <select bind:value={encounterArchetype}>
          <option value="frontier_skirmish">Frontier Skirmish (2 waves, 5 hulls)</option>
          <option value="convoy_interdiction">Convoy Interdiction (3 waves, 9 hulls)</option>
          <option value="heavy_raider_gauntlet">Heavy Raider Gauntlet (3 waves, 13 hulls)</option>
        </select>
      </label>
      <label class="field-label">
        <span>Target Frontier Port ID</span>
        <input type="text" list="wiz-encounter-ports" bind:value={encounterSitePortId} />
      </label>
      <datalist id="wiz-encounter-ports">
        {#each portChoices as p (p.id)}
          <option value={p.id}>{p.location || p.venue}</option>
        {/each}
      </datalist>
      <label class="field-label">
        <span>Carrier Hull Unit ID</span>
        <input type="text" list="wiz-encounter-units" bind:value={encounterCarrierUnit} />
      </label>
      <label class="field-label">
        <span>Primary Raider Hull Unit ID</span>
        <input type="text" list="wiz-encounter-units" bind:value={encounterPrimaryHullUnit} />
      </label>
      <label class="field-label">
        <span>Heavy Raider Hull Unit ID</span>
        <input type="text" list="wiz-encounter-units" bind:value={encounterHeavyHullUnit} />
      </label>
      <datalist id="wiz-encounter-units">
        {#each unitChoices as u (u.unit_id)}
          <option value={u.unit_id}>{u.label}</option>
        {/each}
      </datalist>
    {:else if domain === "cast"}
      <label class="field-label">
        <span>Cast Pack Archetype</span>
        <select bind:value={castArchetype}>
          <option value="station_operations">Station Operations (Dockmaster + Dispatcher + Quartermaster)</option>
          <option value="trade_consortium">Trade Consortium (Chief Factor + Ore Assayer + Manifest Clerk)</option>
          <option value="frontier_garrison">Frontier Garrison (Watch Commander + Patrol Warden + Liaison)</option>
        </select>
      </label>
      <label class="field-label">
        <span>Target Station Pack ID</span>
        <input type="text" list="wiz-cast-stations" bind:value={castStationPackId} />
      </label>
      <datalist id="wiz-cast-stations">
        {#each stationChoices as st (st.packId)}
          <option value={st.packId}>{st.name}</option>
        {/each}
      </datalist>
      <label class="field-label">
        <span>Primary Hub Room ID</span>
        <input type="text" bind:value={castPrimaryRoom} />
      </label>
      <label class="field-label">
        <span>Secondary Room ID</span>
        <input type="text" bind:value={castSecondaryRoom} />
      </label>
    {:else if domain === "region"}
      <label class="field-label">
        <span>Region Biome Archetype</span>
        <select bind:value={regionArchetype}>
          <option value="regolith_crater_basin">Regolith Crater Basin (0.64 km2, surface)</option>
          <option value="orbital_belt_cluster">Orbital Belt Cluster (0.16 km2, orbital)</option>
          <option value="canyon_ice_shelf">Canyon Ice Shelf (0.60 km2, surface)</option>
        </select>
      </label>
      <label class="field-label">
        <span>Celestial Body ID</span>
        <input type="text" bind:value={regionBody} />
      </label>
      <label class="field-label">
        <span>Ground Resolution (cm)</span>
        <input type="number" min="50" max="10000" step="50" bind:value={regionResolutionCm} />
      </label>
    {:else if domain === "mind"}
      <label class="field-label">
        <span>Mind Doctrine Archetype</span>
        <select bind:value={mindArchetype}>
          <option value="skirmish_picket">Skirmish Picket (Class I · 1500 ops · 2 presets)</option>
          <option value="armored_vanguard">Armored Vanguard (Class II · 3000 ops · 3 presets)</option>
          <option value="command_overwatch">Command Overwatch (Class III · 4500 ops · 4 presets)</option>
        </select>
      </label>
      <label class="field-label">
        <span>Publisher Namespace</span>
        <input type="text" bind:value={mindPublisher} />
      </label>
    {:else}
      <label class="field-label">
        <span>Component Kind</span>
        <select bind:value={componentArchetype}>
          <option value="weapon">Ground / Vehicle Weapon</option>
          <option value="sensor_ecm">ECM Jamming Pod</option>
          <option value="space_mount">Space Turret Laser Mount</option>
          <option value="recipe">Industry Crafting Recipe</option>
        </select>
      </label>
    {/if}
  </div>

  <div class="target-preview" aria-label="Target workspace files">
    <span class="preview-label">Staged files ({targetFiles.length}):</span>
    {#each targetFiles as f (f.repoPath)}
      <span class="file-chip" class:patch={f.exists}>
        <code>{f.repoPath}</code>
        <em>{f.exists ? (domain === "storefront" ? "patch" : "exists") : "new"}</em>
      </span>
    {/each}
    {#if hasNonStorefrontCollision}
      <strong class="bundle-err">
        Target pack or path already exists in catalog or workspace — choose a unique slug.
      </strong>
    {/if}
    {#if wizardQualityPreview}
      <span class="file-chip" data-testid="wizard-quality-preview">
        Pre-Stage Gate: Grade {wizardQualityPreview.rollup.overallGrade} ({wizardQualityPreview.rollup.overallScore}% · {wizardQualityPreview.rollup.auditedFiles}/{wizardQualityPreview.rollup.totalFiles} audited · {wizardQualityPreview.rollup.totalErrors}e/{wizardQualityPreview.rollup.totalWarnings}w · Refs {wizardQualityPreview.crossPack.grade})
      </span>
    {/if}
    {#if storefrontEconomics}
      <span class="file-chip" data-testid="storefront-bundle-economics-preview">
        {storefrontEconomics.summary}
      </span>
      {#if storefrontEconomics.autoFixableCount > 0}
        <button
          type="button"
          class="mini-btn"
          data-testid="storefront-autotune-btn"
          onclick={applyStorefrontAutoTune}
        >
          Auto-Tune Prices &amp; Capital ({storefrontEconomics.autoFixableCount})
        </button>
      {/if}
    {/if}
  </div>

  <div class="wiz-foot">
    <button
      type="button"
      class="primary"
      disabled={hasNonStorefrontCollision || (storefrontValidation !== null && !storefrontValidation.ok)}
      onclick={submitWizard}
    >
      Generate &amp; Stage into Workspace
    </button>
  </div>
</div>

<style>
  .wizard-card {
    background: #141a24;
    border: 1px solid #58a6ff;
    border-radius: 6px;
    padding: 10px;
    margin: 6px 10px;
    display: flex;
    flex-direction: column;
    gap: 8px;
  }
  .wiz-head,
  .wiz-tabs,
  .wiz-foot {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    flex-wrap: wrap;
  }
  .wiz-tabs {
    justify-content: flex-start;
  }
  .wiz-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(180px, 1fr));
    gap: 8px;
  }
  .field-label {
    display: flex;
    flex-direction: column;
    gap: 3px;
    font-size: 11px;
    color: #8b949e;
  }
  .field-label input,
  .field-label select {
    background: #0d1117;
    color: #e6edf3;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 4px 6px;
    font-size: 12px;
  }
  .checkbox-row {
    display: flex;
    align-items: center;
    gap: 6px;
    font-size: 11px;
    color: #c9d1d9;
    grid-column: 1 / -1;
  }
  .pill,
  .mini-btn {
    background: #21262d;
    border: 1px solid #30363d;
    color: #c9d1d9;
    border-radius: 999px;
    padding: 3px 9px;
    font-size: 11px;
    cursor: pointer;
  }
  .pill.active {
    background: rgba(56, 139, 253, 0.18);
    border-color: #58a6ff;
    color: #79c0ff;
  }
  .primary {
    background: #238636;
    border: 1px solid #2ea043;
    color: #ffffff;
    border-radius: 4px;
    padding: 4px 10px;
    font-size: 11.5px;
    font-weight: 600;
    cursor: pointer;
  }
  .bundle-preview {
    grid-column: 1 / -1;
    display: flex;
    flex-direction: column;
    gap: 3px;
    font-size: 11px;
    color: #79c0ff;
    background: rgba(88, 166, 255, 0.08);
    border: 1px solid rgba(88, 166, 255, 0.3);
    border-radius: 4px;
    padding: 5px 7px;
  }
  .bundle-err {
    color: #ff7b72;
  }
  .full-row {
    grid-column: 1 / -1;
  }
  .goods-box {
    grid-column: 1 / -1;
    display: flex;
    flex-direction: column;
    gap: 6px;
    background: #0d1117;
    border: 1px solid #30363d;
    border-radius: 5px;
    padding: 7px;
  }
  .goods-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    font-size: 11px;
    color: #c9d1d9;
    font-weight: 600;
  }
  .good-row {
    display: grid;
    grid-template-columns: minmax(140px, 1.5fr) repeat(auto-fit, minmax(84px, 1fr)) auto;
    gap: 6px;
    align-items: end;
  }
  .danger-btn {
    border-color: rgba(248, 81, 73, 0.45);
    color: #ff7b72;
    padding: 4px 8px;
  }
  .danger-btn:disabled,
  .primary:disabled {
    opacity: 0.45;
    cursor: not-allowed;
  }
  .target-preview {
    display: flex;
    align-items: center;
    gap: 6px;
    flex-wrap: wrap;
    font-size: 11px;
    color: #8b949e;
  }
  .preview-label {
    font-weight: 600;
  }
  .file-chip {
    display: inline-flex;
    align-items: center;
    gap: 4px;
    background: #0d1117;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 2px 6px;
    color: #c9d1d9;
  }
  .file-chip.patch {
    border-color: #d29922;
  }
  .file-chip em {
    font-style: normal;
    font-size: 10px;
    color: #58a6ff;
  }
  .file-chip.patch em {
    color: #e3b341;
  }
</style>
