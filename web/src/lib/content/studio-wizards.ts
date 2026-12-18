// One-Click Content Creation Wizards for Stations (+ companion Cast NPCs),
// Ships & Combat Units, Storefront Bundles, and Components/Recipes.
// Generates schema-faithful JSON ready to edit visually and stage into a PR.
import type { JsonValue } from "../proto";
import { newPackRegistrationSnippet, type StudioSubTab } from "./store";

export type StationArchetype =
  | "orbital_hub"
  | "mining_outpost"
  | "drydock_bay"
  | "relay_platform";

export type UnitArchetype =
  | "bulk_hauler"
  | "corvette"
  | "line_tank"
  | "scout_recon"
  | "assault_biped"
  | "drone";

export type ComponentArchetype = "weapon" | "sensor_ecm" | "space_mount" | "recipe";

export interface WizardGeneratedFile {
  id: string;
  repoPath: string;
  tab: StudioSubTab;
  doc: JsonValue;
  registrationSnippet: string;
}

export interface WizardResult {
  primary: WizardGeneratedFile;
  companions: WizardGeneratedFile[];
  summary: string;
}

export function sanitizeSlug(raw: string, fallback = "custom_entry"): string {
  const cleaned = raw
    .trim()
    .toLowerCase()
    .replace(/[^a-z0-9_]+/g, "_")
    .replace(/^_+|_+$/g, "");
  return cleaned || fallback;
}

/** Generate a complete multi-deck Station Neighborhood + optional companion Cast NPC pack. */
export function buildNewStationDraft(opts: {
  slug: string;
  name: string;
  archetype: StationArchetype;
  decks: number;
  includeStarterCast?: boolean;
}): WizardResult {
  const slug = sanitizeSlug(opts.slug, "new_station");
  const stationName = opts.name.trim() || slug;
  const deckCount = Math.max(1, Math.min(3, Math.round(opts.decks || 1)));
  const packId = `neighborhood.${slug}`;
  const repoPath = `atlas/neighborhood.${slug}.json`;
  const structureId = `structure.${slug}_hub`;

  const deckNamesByArchetype: Record<StationArchetype, string[]> = {
    orbital_hub: ["Docking Concourse", "Public Exchange Deck", "Command & Registry"],
    mining_outpost: ["Surface Landing Pad", "Assay & Ore Locker", "Operations Loft"],
    drydock_bay: ["Slipway Apron", "Fabrication Gallery", "Yard Foreman Deck"],
    relay_platform: ["Berth Airlock", "Signal Core Deck", "Sensor Cupola"],
  };
  const deckNames = deckNamesByArchetype[opts.archetype];

  const floors = Array.from({ length: deckCount }, (_, idx) => ({
    index: idx,
    name: deckNames[idx] ?? `Deck ${idx + 1}`,
    z_offset_m: idx * 5,
    height_m: 4.5,
  }));

  const entries: Record<string, unknown> = {
    [structureId]: {
      kind: "structure",
      def: {
        name: stationName,
        setting: opts.archetype === "mining_outpost" ? "surface" : "station",
        floors,
      },
    },
  };

  const firstRoomPerDeck: string[] = [];
  const roomSpecs: Array<Array<{ suffix: string; name: string; kind: string; rect: [[number, number], [number, number]] }>> = [
    [
      { suffix: "berth", name: `${stationName} Berth`, kind: "circulation", rect: [[100, 100], [130, 125]] },
      { suffix: "concourse", name: `${stationName} Concourse`, kind: "circulation", rect: [[135, 100], [170, 125]] },
      { suffix: "exchange", name: `${stationName} Storefront`, kind: "indoor", rect: [[175, 100], [205, 125]] },
    ],
    [
      { suffix: "gallery", name: "Upper Gallery", kind: "circulation", rect: [[135, 100], [170, 125]] },
      { suffix: "registry", name: "Registry & Dispatch", kind: "indoor", rect: [[175, 100], [205, 125]] },
    ],
    [
      { suffix: "ops", name: "Operations Overlook", kind: "indoor", rect: [[135, 100], [175, 125]] },
    ],
  ];

  for (let d = 0; d < deckCount; d++) {
    const specs = roomSpecs[d] ?? [
      { suffix: `deck_${d}_hall`, name: `Deck ${d + 1} Hall`, kind: "circulation", rect: [[135, 100], [170, 125]] },
    ];
    let prevRoomId: string | null = null;
    for (const sp of specs) {
      const rid = `room.${slug}_${sp.suffix}`;
      if (!firstRoomPerDeck[d]) firstRoomPerDeck[d] = rid;
      entries[rid] = {
        kind: "room",
        def: {
          name: sp.name,
          kind: sp.kind,
          structure: structureId,
          floor: d,
          footprint: { rect: sp.rect },
          short_desc: `${sp.name} aboard ${stationName}.`,
          desc: `${sp.name} on ${floors[d]?.name ?? "Deck 1"} of ${stationName}. Clean deck plates, clear signage, and sealed bulkheads.`,
          details: {
            board: `Station status board for ${stationName}.`,
          },
        },
      };
      if (prevRoomId) {
        const fwd = `exit.${prevRoomId.replace("room.", "")}_to_${sp.suffix}`;
        const rev = `exit.${sp.suffix}_to_${prevRoomId.replace("room.", "")}`;
        entries[fwd] = {
          kind: "exit",
          def: { from: prevRoomId, to: rid, names: ["east", "e"], portal_mode: "door" },
        };
        entries[rev] = {
          kind: "exit",
          def: { from: rid, to: prevRoomId, names: ["west", "w"], portal_mode: "door" },
        };
      }
      prevRoomId = rid;
    }
    if (d > 0) {
      const lower = firstRoomPerDeck[d - 1]!;
      const upper = firstRoomPerDeck[d]!;
      entries[`exit.lift_${d - 1}_to_${d}`] = {
        kind: "exit",
        def: { from: lower, to: upper, names: ["up", "u", "lift"], portal_mode: "lift", dz_m: 5 },
      };
      entries[`exit.lift_${d}_to_${d - 1}`] = {
        kind: "exit",
        def: { from: upper, to: lower, names: ["down", "d", "lift"], portal_mode: "lift", dz_m: -5 },
      };
    }
  }

  // Add storefront exchange manifold in the first deck's storefront room
  const storefrontRoom = `room.${slug}_exchange`;
  entries[`item.${slug}_manifold`] = {
    kind: "item",
    def: {
      name: `${stationName} Exchange Manifold`,
      room: storefrontRoom,
      desc: `Public trade terminal and manifest printer serving ${stationName}.`,
    },
  };

  const stationDoc: JsonValue = {
    manifest: {
      id: packId,
      version: 1,
      kind: "neighborhood",
      requires: [],
    },
    entries: entries as JsonValue,
  };

  const companions: WizardGeneratedFile[] = [];
  if (opts.includeStarterCast !== false) {
    const castPackId = `tacsim.cast.${slug}`;
    const castRepoPath = `cast/${slug}.json`;
    const castDoc: JsonValue = {
      manifest: {
        id: castPackId,
        version: 1,
        kind: "campaign_seed",
        requires: [{ id: packId, version: 1 }],
      },
      entries: {
        [`npc.${slug}_dockmaster`]: {
          kind: "npc",
          def: {
            name: `${stationName} Dockmaster`,
            tier: "major",
            room_pack: packId,
            room: firstRoomPerDeck[0] ?? storefrontRoom,
            interfaces: ["quest", "help"],
            command_refs: ["+ship", "+quest"],
            tags: ["corridor_trade", `port_${slug}`],
            profile: {
              persona: `Calm, exacting berthing officer keeping traffic orderly at ${stationName}.`,
              background: `Has overseen docking manifests and berth clearances at ${stationName} for a decade.`,
              speech_style: "Crisp, practical, and attentive to mass and clearance schedules.",
              goals: ["Keep berths clear and manifests accurate."],
              knows: [`${stationName} berth traffic, deck layout, and corridor routes.`],
              does_not_know: ["Sealed military fleet movement orders."],
              fallback: ["Berth log is open on my slate; give me a moment."],
            },
          },
        },
        [`npc.${slug}_factor`]: {
          kind: "npc",
          def: {
            name: `${stationName} Trade Factor`,
            tier: "minor",
            room_pack: packId,
            room: storefrontRoom,
            interfaces: ["help"],
            command_refs: ["+market"],
            tags: ["corridor_trade", `port_${slug}`],
            profile: {
              persona: `Straight-dealing commodity broker managing the storefront terminal at ${stationName}.`,
              background: `Tracks spot asks, bids, and freight rates across the solar corridor.`,
              speech_style: "Direct and numbers-focused.",
              goals: ["Quote fair spot prices and settle cargo tallies promptly."],
              knows: [`${stationName} storefront bids, asks, and local stock.`],
              does_not_know: ["Private syndicate ledgers."],
              fallback: ["Check the board for live quotes; I settle in credits only."],
            },
          },
        },
      },
    };
    companions.push({
      id: castPackId,
      repoPath: castRepoPath,
      tab: "npcs",
      doc: castDoc,
      registrationSnippet: newPackRegistrationSnippet(castPackId, castRepoPath),
    });
  }

  return {
    primary: {
      id: packId,
      repoPath,
      tab: "stations",
      doc: stationDoc,
      registrationSnippet: newPackRegistrationSnippet(packId, repoPath),
    },
    companions,
    summary: `Generated ${deckCount}-deck ${opts.archetype} station ${stationName} (${repoPath})${companions.length > 0 ? " + starter Cast NPCs" : ""}.`,
  };
}

/** Generate a complete Ship or Combat Unit design pack (`units/<slug>.json`). */
export function buildNewUnitDraft(opts: {
  slug: string;
  label: string;
  archetype: UnitArchetype;
}): WizardResult {
  const slug = sanitizeSlug(opts.slug, "custom_unit");
  const label = opts.label.trim() || slug;
  const packId = `tacsim.pack.${slug}`;
  const repoPath = `units/${slug}.json`;
  const unitId = `tacsim.unit.${slug}`;

  const isShip = opts.archetype === "bulk_hauler" || opts.archetype === "corvette";
  const unitClass =
    opts.archetype === "bulk_hauler"
      ? "hauler"
      : opts.archetype === "corvette"
        ? "capital"
        : opts.archetype === "assault_biped"
          ? "walker"
          : opts.archetype === "drone"
            ? "drone"
            : "armour";

  const sections = isShip
    ? [
        {
          id: "bow",
          facets: [
            { id: "front", armor: opts.archetype === "corvette" ? 180 : 90 },
            { id: "side", armor: opts.archetype === "corvette" ? 140 : 70 },
          ],
          internals: opts.archetype === "corvette" ? 420 : 280,
          consequences: ["sensor_degraded"],
        },
        {
          id: "midships",
          facets: [
            { id: "side", armor: opts.archetype === "corvette" ? 160 : 80 },
            { id: "top", armor: opts.archetype === "corvette" ? 120 : 60 },
          ],
          internals: opts.archetype === "corvette" ? 560 : 420,
          consequences: ["hold_breach"],
        },
        {
          id: "stern",
          facets: [
            { id: "rear", armor: opts.archetype === "corvette" ? 130 : 60 },
            { id: "side", armor: opts.archetype === "corvette" ? 120 : 60 },
          ],
          internals: opts.archetype === "corvette" ? 380 : 260,
          consequences: ["drive_damaged"],
        },
      ]
    : [
        {
          id: "hull",
          facets: [
            { id: "front", armor: opts.archetype === "scout_recon" ? 60 : opts.archetype === "drone" ? 25 : 140 },
            { id: "side", armor: opts.archetype === "scout_recon" ? 40 : opts.archetype === "drone" ? 20 : 95 },
            { id: "rear", armor: opts.archetype === "scout_recon" ? 30 : opts.archetype === "drone" ? 15 : 55 },
          ],
          internals: opts.archetype === "drone" ? 60 : 180,
          consequences: ["mobility_loss"],
        },
        {
          id: "turret",
          facets: [
            { id: "front", armor: opts.archetype === "scout_recon" ? 50 : opts.archetype === "drone" ? 20 : 150 },
            { id: "side", armor: opts.archetype === "scout_recon" ? 35 : opts.archetype === "drone" ? 15 : 100 },
            { id: "rear", armor: opts.archetype === "scout_recon" ? 25 : opts.archetype === "drone" ? 10 : 60 },
          ],
          internals: opts.archetype === "drone" ? 40 : 120,
          consequences: ["weapons_offline"],
        },
      ];

  const mainSection = sections[0]!.id;
  const turretSection = sections[sections.length > 1 ? 1 : 0]!.id;
  const components: Array<Record<string, unknown>> = [
    {
      id: "primary_weapon",
      section: turretSection,
      role: {
        kind: "weapon",
        weapon:
          opts.archetype === "scout_recon" || opts.archetype === "drone"
            ? "tacsim.weapon.autocannon_30"
            : "tacsim.weapon.cannon_105",
      },
    },
    {
      id: "main_sensor",
      section: turretSection,
      role: {
        kind: "sensor",
        sensor:
          opts.archetype === "scout_recon"
            ? "tacsim.sensor.thermal_mk1"
            : "tacsim.sensor.visual_mk1",
      },
    },
    {
      id: "core_unit",
      section: mainSection,
      role: { kind: "core", core: "tacsim.core.class_1" },
    },
    {
      id: "power_plant",
      section: mainSection,
      role: {
        kind: "plant",
        plant:
          opts.archetype === "corvette"
            ? "tacsim.plant.capital_mk1"
            : opts.archetype === "bulk_hauler"
              ? "tacsim.plant.hauler_mk1"
              : opts.archetype === "assault_biped"
                ? "tacsim.plant.walker_mk1"
                : "tacsim.plant.vehicle_mk1",
      },
    },
  ];

  const def: Record<string, unknown> = {
    label,
    class: unitClass,
    sensor_height_cm: isShip ? 400 : opts.archetype === "assault_biped" ? 360 : 180,
    sections,
    components,
    note: `Created via Content Studio Unit Wizard (${opts.archetype}).`,
  };

  if (isShip) {
    def.logistics = {
      dry_mass_t: opts.archetype === "corvette" ? 240 : 140,
      propellant_t: opts.archetype === "corvette" ? 120 : 80,
      drive: {
        law: {
          flip: {
            accel_mg: opts.archetype === "corvette" ? 1200 : 500,
            exhaust_kms: opts.archetype === "corvette" ? 450 : 320,
            landing_accel_mg: 400,
          },
        },
      },
      stowage: {
        hold: {
          accepts: ["stow.bulk"],
          limits: {
            "si.mass_kg": opts.archetype === "corvette" ? 25000 : 100000,
            "si.volume_l": opts.archetype === "corvette" ? 30000 : 120000,
          },
        },
      },
    };
    def.interior = {
      rooms: [
        { id: "bridge", name: "Bridge", kind: "walkable", short_desc: `${label} command bridge.` },
        { id: "deck", name: "Main Deck", kind: "walkable", short_desc: `${label} central passage.` },
        { id: "engineering", name: "Engineering", kind: "walkable", short_desc: `${label} reactor and drive bay.` },
      ],
      exits: [
        { from: "bridge", to: "deck", names: ["aft"] },
        { from: "deck", to: "bridge", names: ["fore"] },
        { from: "deck", to: "engineering", names: ["aft"] },
        { from: "engineering", to: "deck", names: ["fore"] },
      ],
    };
  } else {
    def.mobility = {
      max_speed_cms: opts.archetype === "scout_recon" ? 2200 : opts.archetype === "drone" ? 1600 : 1400,
      turn_rate_mdeg_s: opts.archetype === "scout_recon" ? 45000 : 30000,
    };
  }

  const doc: JsonValue = {
    manifest: {
      id: packId,
      version: 1,
      kind: "rules_definition",
      requires: [],
    },
    entries: {
      [unitId]: {
        kind: "unit",
        def: def as JsonValue,
      },
    },
  };

  return {
    primary: {
      id: packId,
      repoPath,
      tab: "units",
      doc,
      registrationSnippet: newPackRegistrationSnippet(packId, repoPath),
    },
    companions: [],
    summary: `Generated ${opts.archetype} design ${label} (${repoPath}).`,
  };
}

/** Generate a standalone Weapon, Sensor/ECM, Space Mount, or Industry Recipe pack. */
export function buildNewComponentDraft(opts: {
  slug: string;
  label: string;
  archetype: ComponentArchetype;
}): WizardResult {
  const slug = sanitizeSlug(opts.slug, "custom_component");
  const label = opts.label.trim() || slug;
  const packId = `tacsim.pack.${slug}`;
  const folder =
    opts.archetype === "weapon"
      ? "weapons"
      : opts.archetype === "sensor_ecm"
        ? "sensors"
        : opts.archetype === "space_mount"
          ? "space"
          : "industry";
  const repoPath = `${folder}/${slug}.json`;

  let entryId = `tacsim.weapon.${slug}`;
  let kind = "weapon";
  let def: Record<string, unknown> = {};

  if (opts.archetype === "weapon") {
    entryId = `tacsim.weapon.${slug}`;
    kind = "weapon";
    def = {
      label,
      delivery: "direct",
      mount: { section: "turret", facet: "front" },
      bands: [
        { max_range_cm: 120000, dispersion_mrad: 3 },
        { max_range_cm: 240000, dispersion_mrad: 6 },
      ],
      cycle_ms: 8000,
      ammunition: "tacsim.ammunition.he_105",
      burst_rounds: 1,
      muzzle_speed_cms: 110000,
      heat_per_shot: 0,
      note: "Authored via Content Studio Component Wizard.",
    };
  } else if (opts.archetype === "sensor_ecm") {
    entryId = `tacsim.sensor.${slug}`;
    kind = "sensor";
    def = {
      label,
      max_range_cells: 1,
      max_attenuation: 0,
      classify_after_ms: 0,
      sees_wrecks: false,
      share_range_cells: 0,
      signature: [],
      emission: null,
      jamming: { radius_cells: 8, attenuation_cost: 30, signature_permille: 140 },
      note: "Authored via Content Studio Component Wizard.",
    };
  } else if (opts.archetype === "space_mount") {
    entryId = `tacsim.space_mount.${slug}`;
    kind = "space_mount";
    def = {
      label,
      family: {
        laser: {
          base_damage: 35,
          falloff_half_m: 30000,
          max_range_m: 140000,
          defence_range_m: 45000,
          heat_per_shot_permille: 140,
          modes: { offence: { cycle_ms: 5000 }, defence: { cycle_ms: 4000 } },
        },
      },
      note: "Authored via Content Studio Component Wizard.",
    };
  } else {
    entryId = slug;
    kind = "recipe";
    def = {
      label,
      inputs: [{ commodity: "structural_alloys", units: 4 }],
      outputs: [{ commodity: "industrial_parts", units: 4 }],
      work_units: 6,
      output_lots: "pooled",
      requires: ["tacsim.works"],
    };
  }

  const doc: JsonValue = {
    manifest: {
      id: packId,
      version: 1,
      kind: "rules_definition",
      requires: [],
    },
    entries: {
      [entryId]: { kind, def: def as JsonValue },
    },
  };

  return {
    primary: {
      id: packId,
      repoPath,
      tab: "components",
      doc,
      registrationSnippet: newPackRegistrationSnippet(packId, repoPath),
    },
    companions: [],
    summary: `Generated ${opts.archetype} pack ${label} (${repoPath}).`,
  };
}
