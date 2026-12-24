import { describe, expect, it } from "vitest";
import { passageOf } from "../fixtures/passages";
import { passageOfView } from "../tacsim/passage";
import {
  QUESTS_FEED,
  QuestsStore,
  buildGuidedTourRoadmap,
  evaluateQuestStowageReadiness,
  evaluateRefitHoldReadiness,
  departureCheck,
  extractActiveTradeNeeds,
  extractQuestSuggestedAction,
  extractSurfaceMiningPrepActions,
  formatQuestHoldReadinessSummary,
  GUIDED_TOUR_KEYS,
  inferStationPortFromRoomEntry,
  matchesQuestTradeRow,
  needsOriginPortProcurement,
  needsSurfaceExpeditionBoarding,
  parseQuestMarkers,
  resolveContextualTradeNeed,
  resolveOriginPortRestockNeed,
  resolveQuestPreflightDestination,
  resolveQuestShipTargetCompartment,
  resolveStowageObjectiveRoom,
  sortRoomQuestMarkers,
} from "./quests.svelte";

describe("QuestsStore", () => {
  it("parses the marks over people with their symbols", () => {
    const markers = parseQuestMarkers([
      {
        npc_id: "#42",
        npc_name: "Maren Halvorsen",
        marker: "available",
        quest_key: "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
        title: "First Papers at the Registry",
        category: "guided",
        count: 1,
      },
      {
        npc_id: "#18",
        npc_name: "Ilse Oduya-Brandt",
        marker: "turn_in",
        quest_key: "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
        title: "First Papers at the Registry",
        category: "guided",
        count: 1,
      },
    ]);
    expect(markers).toHaveLength(2);
    expect(markers[0]?.symbol).toBe("!");
    expect(markers[1]?.marker).toBe("turn_in");
    expect(markers[1]?.symbol).toBe("?");
  });

  it("applies tacsim.quests keyframe, auto-tracks active quests, and drives dialog/log state", () => {
    expect(QUESTS_FEED).toBe("tacsim.quests");
    const store = new QuestsStore();
    store.applyMarks({ room_id: "#12", marks: [
        {
          npc_id: "#42",
          npc_name: "Maren Halvorsen",
          marker: "available",
          quest_key: "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
          title: "First Papers at the Registry",
          category: "guided",
          count: 1,
        },
      ] });
    store.applyFrame({
      schema: 1,
      room_id: "#12",
      room_name: "Port Watch Arrivals",
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel",
          title: "Stock the Locker and Tanks",
          category: "guided",
          introduction: "Buy provisions and fuel.",
          reward_summary: "Guided Tour Step 2/7",
          giver_id: "#18",
          giver_name: "Ilse Oduya-Brandt",
          turn_in_id: "#18",
          turn_in_name: "Ilse Oduya-Brandt",
          turn_in_here: false,
          allow_restart: true,
          ready_to_finish: false,
          next_step: "Buy at least 10 provisions at Ceres Co-op Chandlery",
          next_instructions: "Use +market/list and +market/quote.",
          next_room_entry: "room.c08_chandlery",
          next_room_name: "Co-op Chandlery",
          next_objective_ready: true,
          can_check_now: true,
          can_finish_now: false,
          check_cmd: "+quest/check #18=tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel",
          finish_cmd: "+quest/finish #18=tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel",
          abandon_cmd: "+quest/abandon #18=tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel",
          checkpoints: [
            {
              id: "buy_provisions",
              title: "Buy provisions",
              instructions: "Buy 10 provisions",
              room_entry: "room.c08_chandlery",
              room_name: "Co-op Chandlery",
              checked: false,
              live_ready: true,
              detail_text: null,
            },
          ],
        },
      ],
      available: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
          title: "First Papers at the Registry",
          category: "guided",
          introduction: "Enroll in the Co-op.",
          reward_summary: "Guided Tour Step 1/7",
          giver_id: "#42",
          giver_name: "Maren Halvorsen",
          turn_in_id: "#18",
          turn_in_name: "Ilse Oduya-Brandt",
          allow_restart: true,
          accept_cmd: "+quest/accept #42=123.abc",
          decline_cmd: "+quest/decline #42=123.abc",
          checkpoints: [],
        },
      ],
      completed: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_00",
          title: "Arrived at Ceres",
          category: "guided",
          giver_name: "Maren Halvorsen",
          turn_in_name: "Maren Halvorsen",
          completion: "Done.",
          reward_summary: "Intro",
          completed_at_utc: 1700000000,
        },
      ],
    });

    expect(store.loaded).toBe(true);
    expect(store.trackedQuest?.key).toBe("tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel");
    expect(store.badgeCount).toBe(2);
    expect(store.completed).toHaveLength(1);

    store.openNpcDialog("#42");
    expect(store.dialogOpen).toBe(true);
    expect(store.dialogNpcId).toBe("#42");
    expect(store.dialogQuestKey).toBe("tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll");

    store.openLog("completed");
    expect(store.dialogOpen).toBe(false);
    expect(store.logOpen).toBe(true);
    expect(store.logTab).toBe("completed");

    store.reset();
    expect(store.loaded).toBe(false);
    expect(store.active).toHaveLength(0);
    expect(store.roomMarkers).toHaveLength(0);
  });

  it("extracts active trade needs, corridor destination ports, and surface mining checklists", () => {
    const store = new QuestsStore();

    // 1. Step 2: Buy 10 provisions -> Buy 5 propellant
    store.applyFrame({
      schema: 1,
      room_id: "#18",
      room_name: "Co-op Chandlery",
      available: [],
      completed: [],
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel",
          title: "Stock the Locker and Tanks",
          checkpoints: [
            {
              id: "buy_provisions",
              title: "Buy at least 10 provisions at Ceres Co-op Chandlery",
              instructions: "Request quote for 10 provisions.",
              checked: false,
              live_ready: false,
            },
            {
              id: "buy_propellant",
              title: "Buy at least 5 tonnes of propellant at Ceres Exchange Hall",
              instructions: "Request quote for 5 propellant.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    expect(store.activeTradeNeed).toEqual({
      questTitle: "Stock the Locker and Tanks",
      checkpointTitle: "Buy at least 10 provisions at Ceres Co-op Chandlery",
      commoditySlug: "provisions",
      targetQuantity: 10,
      wantsBuy: true,
      wantsSell: false,
    });
    expect(
      matchesQuestTradeRow(
        store.activeTradeNeed,
        { goodId: "tacsim:provisions", itemName: "Provisions" },
        false,
      ),
    ).toBe(true);
    expect(
      matchesQuestTradeRow(
        store.activeTradeNeed,
        { goodId: "tacsim:provisions", itemName: "Provisions" },
        true,
      ),
    ).toBe(false);
    expect(store.surfaceMiningStatus).toBeNull();

    // 2. Step 3: Buy 5t metals and deliver to Stickney Yards -> both buy & sell metals + Stickney destination
    store.applyFrame({
      schema: 1,
      room_id: "#17",
      room_name: "Exchange Hall",
      available: [],
      completed: [],
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
          title: "Metals Down the Corridor",
          checkpoints: [
            {
              id: "deliver_metals",
              title: "Buy 5 tonnes of metals at Ceres and deliver them to Stickney Yards",
              instructions: "Check +ship/plan stickney, fly to Stickney Yards, and run +market/sell.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    expect(store.activeTradeNeed?.commoditySlug).toBe("metals");
    expect(store.activeTradeNeed?.targetQuantity).toBe(5);
    expect(store.activeTradeNeed?.wantsBuy).toBe(true);
    expect(store.activeTradeNeed?.wantsSell).toBe(true);
    expect(store.activeDestinationPort).toEqual({
      questTitle: "Metals Down the Corridor",
      portId: "stickney",
      portLabel: "Stickney Yards",
    });

    // 3. Step 6: Scan / Sound / Mine carbon_ore -> surface mining checklist (and NO trade banner)
    store.applyFrame({
      schema: 1,
      room_id: "#30",
      room_name: "Freeport Commons",
      available: [],
      completed: [],
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
          title: "Scan, Sound, and Mine a Landing Site",
          next_step: "Sound a detected mineral pocket on the surface",
          checkpoints: [
            {
              id: "scan_landing_site",
              title: "Complete a surface scan at a Ceres landing site",
              instructions: "Run +tv/1 scan go.",
              checked: true,
              live_ready: true,
            },
            {
              id: "sound_mineral_pocket",
              title: "Sound a detected mineral pocket on the surface",
              instructions: "Run +tv/1 sound go.",
              checked: false,
              live_ready: false,
            },
            {
              id: "mine_carbon_ore",
              title: "Mine at least 1 tonne of carbon ore on the surface",
              instructions: "Run +tv/1 mine go on carbon_ore.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    expect(store.activeTradeNeed).toBeNull();
    expect(store.surfaceMiningStatus).toEqual({
      questTitle: "Scan, Sound, and Mine a Landing Site",
      targetOreSlug: "carbon_ore",
      recommendedFamily: "carbon",
      hasScanStep: true,
      scanDone: true,
      hasSoundStep: true,
      soundDone: false,
      hasMineStep: true,
      mineDone: false,
      recoverRig: false,
      recoverCommand: "+tv/1 recover go",
      nextStepText: "Sound a detected mineral pocket on the surface",
    });
  });

  it("emits post-hydration quest milestones (accepted, ready, completed) without firing on initial load", () => {
    const store = new QuestsStore();
    // Initial hydration must never fire toasts
    expect(
      store.applyFrame({
        schema: 1,
        room_id: "#10",
        room_name: "Arrivals",
        available: [],
        active: [],
        completed: [],
      }),
    ).toEqual([]);

    // Accepting fires "accepted"
    expect(
      store.applyFrame({
        schema: 1,
        room_id: "#10",
        room_name: "Arrivals",
        available: [],
        active: [{ key: "q.enroll", title: "First Papers", ready_to_finish: false }],
        completed: [],
      }),
    ).toEqual([{ kind: "accepted", key: "q.enroll", title: "First Papers" }]);

    // Becoming ready fires "ready"
    expect(
      store.applyFrame({
        schema: 1,
        room_id: "#10",
        room_name: "Registry",
        available: [],
        active: [{ key: "q.enroll", title: "First Papers", ready_to_finish: true }],
        completed: [],
      }),
    ).toEqual([{ kind: "ready", key: "q.enroll", title: "First Papers" }]);

    // Turning in fires "completed"
    expect(
      store.applyFrame({
        schema: 1,
        room_id: "#10",
        room_name: "Registry",
        available: [],
        active: [],
        completed: [{ key: "q.enroll", title: "First Papers" }],
      }),
    ).toEqual([{ kind: "completed", key: "q.enroll", title: "First Papers" }]);

    // Reset clears hydration state cleanly
    store.reset();
    expect(
      store.applyFrame({
        schema: 1,
        room_id: "#10",
        room_name: "Registry",
        available: [],
        active: [],
        completed: [{ key: "q.enroll", title: "First Papers" }],
      }),
    ).toEqual([]);
  });

  it("computes 7-step guided tour progress and extracts verified suggested commands", () => {
    const store = new QuestsStore();
    store.applyFrame({
      schema: 1,
      room_id: "#12",
      room_name: "Registry & Co-op Desk",
      available: [],
      completed: [
        { key: "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll", title: "Step 1" },
        { key: "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel", title: "Step 2" },
        { key: "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery", title: "Step 3" },
        { key: "tacsim.quests.guided_onboarding/quest.guide_04_return_haul", title: "Step 4" },
      ],
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector",
          title: "Refit the Dray for Surface Mining",
          category: "guided",
          next_step: "Run +coop/refit prospector at Registry & Co-op Desk",
          checkpoints: [
            {
              id: "refit_dray_p",
              title: "Refit your Dray into a Dray-P prospector",
              instructions: "Stand at Registry and run +coop/refit prospector.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });

    expect(store.guidedTourProgress).toEqual({
      completed: 4,
      total: 7,
      currentStep: 5,
      currentTitle: "Refit the Dray for Surface Mining",
      allDone: false,
    });
    expect(store.suggestedAction).toEqual({
      label: "Refit Dray-P",
      command: "+coop/refit prospector",
    });

    // Step 1 Co-op enrollment suggests +coop/enroll
    store.applyFrame({
      schema: 1,
      room_id: "#12",
      room_name: "Registry & Co-op Desk",
      available: [],
      completed: [],
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
          title: "First Papers at the Registry",
          category: "guided",
          checkpoints: [
            {
              id: "enroll_coop",
              title: "Enroll in the Belt Co-op",
              instructions: "Run +coop/enroll <ship name> at the Registry.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    expect(store.suggestedAction).toEqual({
      label: "Enroll Co-op",
      command: "+coop/enroll ",
    });
  });

  it("evaluates stowage readiness across propellant, provisions, and hold cargo lots", () => {
    const stowage = {
      propellantKg: 5400,
      provisionsCrewDays: 8,
      cargoLines: [
        { good: "tacsim:metals", label: "Metals", qty: 3 },
        { good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 2 },
      ],
    };
    expect(
      evaluateQuestStowageReadiness(
        {
          questTitle: "Fuel",
          checkpointTitle: "Buy 5 propellant",
          commoditySlug: "propellant",
          targetQuantity: 5,
          wantsBuy: true,
          wantsSell: false,
        },
        stowage,
      ),
    ).toEqual({
      commoditySlug: "propellant",
      label: "PROPELLANT",
      currentQty: 5,
      targetQty: 5,
      unit: "t",
      ready: true,
      gaugeKind: "propellant",
    });

    expect(
      evaluateQuestStowageReadiness(
        {
          questTitle: "Provisions",
          checkpointTitle: "Buy 10 provisions",
          commoditySlug: "provisions",
          targetQuantity: 10,
          wantsBuy: true,
          wantsSell: false,
        },
        stowage,
      ),
    ).toEqual({
      commoditySlug: "provisions",
      label: "PROVISIONS",
      currentQty: 8,
      targetQty: 10,
      unit: "d",
      ready: false,
      gaugeKind: "provisions",
    });

    expect(
      evaluateQuestStowageReadiness(
        {
          questTitle: "Metals",
          checkpointTitle: "Buy 5 metals",
          commoditySlug: "metals",
          targetQuantity: 5,
          wantsBuy: true,
          wantsSell: true,
        },
        stowage,
      ),
    ).toEqual({
      commoditySlug: "metals",
      label: "METALS",
      currentQty: 3,
      targetQty: 5,
      unit: "u",
      ready: false,
      gaugeKind: "cargo",
    });
  });

  it("evaluates Dray-P refit empty-hold readiness (propellant OK) and surface mining prep/recovery chips", () => {
    expect(
      evaluateRefitHoldReadiness({
        cargoKg: 2000,
        propellantKg: 12000,
        provisionsCrewDays: 5,
        cargoLines: [{ qty: 2 }],
      }),
    ).toEqual({
      cargoEmpty: false,
      cargoKg: 2000,
      provisionsCrewDays: 5,
      propellantTonnes: 12,
      ready: false,
    });

    // Empty cargo + empty provisions is ready even with propellant still in the tank
    expect(
      evaluateRefitHoldReadiness({
        cargoKg: 0,
        propellantKg: 15000,
        provisionsCrewDays: 0,
        cargoLines: [],
      }),
    ).toEqual({
      cargoEmpty: true,
      cargoKg: 0,
      provisionsCrewDays: 0,
      propellantTonnes: 15,
      ready: true,
    });

    const beforeScan = extractSurfaceMiningPrepActions({
      questTitle: "Scan, Sound, and Mine",
      targetOreSlug: "carbon_ore",
      recommendedFamily: "carbon",
      hasScanStep: true,
      scanDone: false,
      hasSoundStep: true,
      soundDone: false,
      hasMineStep: true,
      mineDone: false,
      recoverRig: false,
      recoverCommand: "+tv/1 recover go",
      nextStepText: "Scan site",
    });
    expect(beforeScan.map((a) => a.command)).toEqual(["+license", "+tv/lease", "+chart/ground"]);

    const midMining = extractSurfaceMiningPrepActions(
      {
        questTitle: "Scan, Sound, and Mine",
        targetOreSlug: "carbon_ore",
        recommendedFamily: "carbon",
        hasScanStep: true,
        scanDone: true,
        hasSoundStep: true,
        soundDone: false,
        hasMineStep: true,
        mineDone: false,
        recoverRig: false,
        recoverCommand: "+tv/1 recover go",
        nextStepText: "Sound pocket",
      },
      2,
    );
    expect(midMining.map((a) => a.command)).toEqual(["+chart/ground", "+tv/2 recover go"]);

    const afterMine = extractSurfaceMiningPrepActions({
      questTitle: "Scan, Sound, and Mine",
      targetOreSlug: "carbon_ore",
      recommendedFamily: "carbon",
      hasScanStep: true,
      scanDone: true,
      hasSoundStep: true,
      soundDone: true,
      hasMineStep: true,
      mineDone: true,
      recoverRig: true,
      recoverCommand: "+tv/1 recover go",
      nextStepText: "Recover rig",
    });
    expect(afterMine.map((a) => a.command)).toEqual(["+tv/1 recover go"]);
  });

  it("infers corridor port from station room prefix and routes docked ships to airlock when objective is ashore", () => {
    expect(inferStationPortFromRoomEntry("room.c08_chandlery")).toBe("ceres");
    expect(inferStationPortFromRoomEntry("room.p07_receiving")).toBe("stickney");
    expect(inferStationPortFromRoomEntry("room.l01_berth_gallery")).toBe("luna");
    expect(inferStationPortFromRoomEntry("room.d02_concourse")).toBe("deimos");
    expect(inferStationPortFromRoomEntry("room.t04_deck")).toBe("titan");
    expect(inferStationPortFromRoomEntry("room.welcome_hall")).toBeNull();

    const store = new QuestsStore();
    store.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
          title: "Metals Down the Corridor",
          next_room_entry: "room.p07_receiving",
          checkpoints: [
            {
              id: "deliver_metals",
              title: "Deliver 5t metals to Stickney Yards",
              instructions: "Check +ship/plan stickney and sell at Receiving.",
              room_entry: "room.p07_receiving",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    // Still docked at Ceres -> bridge to fly to Stickney
    expect(resolveQuestShipTargetCompartment(store.active, store.trackedKey, "ceres")).toBe("bridge");
    // Docked at Stickney -> airlock to cycle ashore and sell!
    expect(resolveQuestShipTargetCompartment(store.active, store.trackedKey, "stickney")).toBe("airlock");
  });

  it("evaluates Sailing Plan pre-flight readiness for propellant, provisions, and required quest cargo", () => {
    const dest = { questTitle: "Metals Down the Corridor", portId: "stickney", portLabel: "Stickney Yards" };
    const need = {
      questTitle: "Metals Down the Corridor",
      checkpointTitle: "Deliver 5t metals",
      commoditySlug: "metals",
      targetQuantity: 5,
      wantsBuy: true,
      wantsSell: true,
    };
    const unknown = passageOfView({ state: "loading" });
    const missing = departureCheck(dest, need, {
      propellantKg: 10_000,
      provisionsCrewDays: 0,
      cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 3 }],
    }, unknown);
    expect(missing).toEqual({
      tag: "[CARGO MISSING]",
      supplies: "Fuel 10 t · Provisions 0 d",
      passage: unknown,
      propellantTonnes: 10,
      propellantOk: true,
      provisionsDays: 0,
      provisionsOk: false,
      cargoRequired: true,
      cargoNeedsBuy: true,
      cargoLabel: "metals",
      cargoQty: 3,
      cargoTarget: 5,
      cargoOk: false,
      stocked: false,
    });

    const ready = departureCheck(dest, need, {
      propellantKg: 15_000,
      provisionsCrewDays: 12,
      cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 5 }],
    }, unknown);
    expect(ready?.stocked).toBe(true);
    expect(ready?.cargoOk).toBe(true);

    // Non-cargo destination (e.g. return haul without trade cargo need) checks propellant & stores only
    const noCargo = departureCheck(dest, null, {
      propellantKg: 8_000,
      provisionsCrewDays: 6,
      cargoLines: [],
    }, unknown);
    expect(noCargo?.cargoRequired).toBe(false);
    expect(noCargo?.stocked).toBe(true);

    // What the server says of the passage goes before what the client could count (53a B-574).
    const hold = { propellantKg: 42_000, provisionsCrewDays: 10, cargoLines: [] };
    const short = departureCheck(dest, null, hold, passageOf("stickney", { burn_t: 59, crew_days: 10 }, 42, 10));
    expect(short).toMatchObject({ tag: "[FUEL SHORT]", supplies: "Fuel 42/59 t (17 t short) · Provisions 10/10 d", stocked: false });
  });

  it("detects when a cross-port buy+deliver quest requires local Exchange procurement before boarding", () => {
    const store = new QuestsStore();
    store.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
          title: "Metals Down the Corridor",
          next_room_entry: "room.p07_receiving",
          checkpoints: [
            {
              id: "deliver_metals",
              title: "Buy 5 tonnes of metals at Ceres and deliver them to Stickney Yards",
              instructions: "Buy metals at Ceres Exchange Hall, then fly to Stickney and +market/sell.",
              room_entry: "room.p07_receiving",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    // Hold lacks 5t metals -> must visit local Exchange first
    expect(
      needsOriginPortProcurement(store.active, store.trackedKey, {
        propellantKg: 10_000,
        provisionsCrewDays: 10,
        cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 2 }],
      }),
    ).toBe(true);
    // Aboard ship docked at Ceres (origin port) without 5t metals -> airlock (disembark & buy cargo first!)
    expect(
      resolveQuestShipTargetCompartment(store.active, store.trackedKey, "ceres", false, null, {
        propellantKg: 10_000,
        provisionsCrewDays: 10,
        cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 2 }],
      }),
    ).toBe("airlock");
    // Docked at unrelated port (Deimos) without 5t metals -> bridge (fly to origin/destination, don't disembark at Deimos)
    expect(
      resolveQuestShipTargetCompartment(store.active, store.trackedKey, "deimos", false, null, {
        propellantKg: 10_000,
        provisionsCrewDays: 10,
        cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 2 }],
      }),
    ).toBe("bridge");
    // Hold has 5t metals -> ready to head to Berth Gallery & board ship (and aboard ship -> bridge to fly to Stickney!)
    expect(
      needsOriginPortProcurement(store.active, store.trackedKey, {
        propellantKg: 10_000,
        provisionsCrewDays: 10,
        cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 5 }],
      }),
    ).toBe(false);
    expect(
      resolveQuestShipTargetCompartment(store.active, store.trackedKey, "ceres", false, null, {
        propellantKg: 10_000,
        provisionsCrewDays: 10,
        cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 5 }],
      }),
    ).toBe("bridge");
    // Unloaded stowage -> false (preserves default cross-port berth routing)
    expect(needsOriginPortProcurement(store.active, store.trackedKey, null)).toBe(false);

    // Sell-only quest (Step 7 carbon_ore) does NOT redirect to origin Exchange
    store.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_07_sell_mined_ore",
          title: "Deliver Your Mined Ore to Market",
          next_room_entry: "room.p11_service",
          checkpoints: [
            {
              id: "sell_carbon_ore",
              title: "Sell at least 1 tonne of carbon ore at Stickney Yards",
              instructions: "Fly to Stickney Yards and +market/sell.",
              room_entry: "room.p11_service",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    expect(
      needsOriginPortProcurement(store.active, store.trackedKey, {
        propellantKg: 10_000,
        provisionsCrewDays: 10,
        cargoLines: [],
      }),
    ).toBe(false);
  });

  it("routes Step 6 surface expeditions to Berth Gallery ashore, Bridge while docked at station, Bay on settled pad, Bridge post-mine, and Airlock back at Ceres", () => {
    const store = new QuestsStore();
    store.observeRigStatus({ rig: { slot: 1, state: "out" } });
    store.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
          title: "Scan, Sound, and Mine a Landing Site",
          next_room_entry: "room.c07_exchange",
          checkpoints: [
            { id: "scan_landing_site", title: "Surface scan", instructions: "+tv/1 scan go", room_entry: "room.c07_exchange", checked: false, live_ready: false },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "+tv/1 mine go", room_entry: "room.c07_exchange", checked: false, live_ready: false },
          ],
        },
      ],
    });
    // Ashore -> must board ship for expedition
    expect(needsSurfaceExpeditionBoarding(store.active, store.trackedKey)).toBe(true);
    // Aboard Dray-P still docked at Ceres station -> bridge (fly to surface site first!)
    expect(resolveQuestShipTargetCompartment(store.active, store.trackedKey, "ceres", false)).toBe("bridge");
    // Aboard Dray-P settled on a surface landing pad -> bay (launch & operate rig!)
    expect(resolveQuestShipTargetCompartment(store.active, store.trackedKey, "ceres", true)).toBe("bay");

    // Once carbon_ore is mined (mineDone = true)
    store.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
          title: "Scan, Sound, and Mine a Landing Site",
          next_room_entry: "room.c07_exchange",
          checkpoints: [
            { id: "scan_landing_site", title: "Surface scan", instructions: "+tv/1 scan go", room_entry: "room.c07_exchange", checked: true, live_ready: true },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "+tv/1 mine go", room_entry: "room.c07_exchange", checked: true, live_ready: true },
          ],
        },
      ],
    });
    expect(needsSurfaceExpeditionBoarding(store.active, store.trackedKey)).toBe(false);
    // Still on surface pad without stowage -> bridge (backward-compatible default)
    expect(resolveQuestShipTargetCompartment(store.active, store.trackedKey, null, true)).toBe("bridge");
    // Still on surface pad with live stowage showing 0 carbon_ore -> bay (recover rig first!)
    expect(
      resolveQuestShipTargetCompartment(store.active, store.trackedKey, null, true, null, {
        propellantKg: 10_000,
        provisionsCrewDays: 6,
        cargoLines: [],
      }),
    ).toBe("bay");
    // Once rig is recovered and 1t carbon_ore is stowed -> flips to bridge!
    expect(
      resolveQuestShipTargetCompartment(store.active, store.trackedKey, null, true, null, {
        propellantKg: 10_000,
        provisionsCrewDays: 6,
        cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1 }],
      }),
    ).toBe("bridge");
    // Docked back at Ceres Freeport -> airlock (+ship/leave to turn in to Rosalind!)
    expect(resolveQuestShipTargetCompartment(store.active, store.trackedKey, "ceres", false)).toBe("airlock");
    // Turn-in port destination fallback guides Sailing Plan / Solar Orrery back to Ceres Freeport until standing with Rosalind
    expect(store.activeDestinationPort).toEqual({
      questTitle: "Scan, Sound, and Mine a Landing Site",
      portId: "ceres",
      portLabel: "Ceres Freeport",
    });

    // Once standing in Rosalind's room (turn_in_here: true) -> no corridor sailing destination banner
    store.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
          title: "Scan, Sound, and Mine a Landing Site",
          next_room_entry: "room.c07_exchange",
          turn_in_here: true,
          ready_to_finish: true,
          can_finish_now: true,
          checkpoints: [
            { id: "scan_landing_site", title: "Surface scan", instructions: "+tv/1 scan go", room_entry: "room.c07_exchange", checked: true, live_ready: true },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "+tv/1 mine go", room_entry: "room.c07_exchange", checked: true, live_ready: true },
          ],
        },
      ],
    });
    expect(store.activeDestinationPort).toBeNull();
  });

  it("builds a 7-step Guided Corridor Tour roadmap with completed, active, available, and upcoming states", () => {
    const store = new QuestsStore();
    store.applyFrame({
      schema: 1,
      completed: [
        { key: "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll", title: "Step 1" },
        { key: "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel", title: "Step 2" },
      ],
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
          title: "Metals Down the Corridor",
          ready_to_finish: true,
          checkpoints: [],
        },
      ],
      available: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_04_return_haul",
          title: "A Return Load for Ceres",
          checkpoints: [],
        },
      ],
    });
    const roadmap = buildGuidedTourRoadmap(store.active, store.available, store.completed);
    expect(roadmap).toHaveLength(7);
    expect(roadmap[0]).toMatchObject({ step: 1, shortLabel: "Co-op Charter", status: "completed", readyToTurnIn: false });
    expect(roadmap[1]).toMatchObject({ step: 2, shortLabel: "Locker & Tanks", status: "completed" });
    expect(roadmap[2]).toMatchObject({ step: 3, shortLabel: "Metals Haul", status: "active", readyToTurnIn: true });
    expect(roadmap[3]).toMatchObject({ step: 4, shortLabel: "Return Load", status: "available" });
    expect(roadmap[4]).toMatchObject({ step: 5, shortLabel: "Dray-P Refit", status: "upcoming" });
    expect(roadmap[5]).toMatchObject({ step: 6, shortLabel: "Surface Mining", status: "upcoming" });
    expect(roadmap[6]).toMatchObject({ step: 7, shortLabel: "Sell Mined Ore", status: "upcoming" });
    expect(store.guidedTourRoadmap).toEqual(roadmap);
    // Active/available present -> nextGuidedOffer is null
    expect(store.nextGuidedOffer).toBeNull();

    // Between steps (Steps 1–3 complete, no active or room offers) -> points straight to Step 4 Jonas at Stickney Receiving
    store.applyFrame({
      schema: 1,
      completed: [
        { key: "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll", title: "Step 1" },
        { key: "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel", title: "Step 2" },
        { key: "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery", title: "Step 3" },
      ],
      active: [],
      available: [],
    });
    expect(store.nextGuidedOffer).toMatchObject({
      step: 4,
      shortLabel: "Return Load",
      giverLabel: "Jonas Achterberg-Nkemelu",
      giverRoomEntry: "room.p07_receiving",
      giverRoomName: "Receiving Counter",
    });

    // Fresh character (0 completed) -> null so non-guided worlds stay quiet
    store.applyFrame({ schema: 1, completed: [], active: [], available: [] });
    expect(store.nextGuidedOffer).toBeNull();
  });

  it("resolves multi-item Step 2 trade needs by venue book & live stowage and narrows loaded delivery runs to SELL", () => {
    const store = new QuestsStore();
    store.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel",
          title: "Stock the Locker and Tanks",
          checkpoints: [
            {
              id: "buy_provisions",
              title: "Buy at least 10 provisions at Ceres Co-op Chandlery",
              instructions: "Buy 10 provisions.",
              checked: false,
              live_ready: false,
            },
            {
              id: "buy_propellant",
              title: "Buy at least 5 tonnes of propellant at Ceres Exchange Hall",
              instructions: "Buy 5 propellant.",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    const needs = extractActiveTradeNeeds(store.active, store.trackedKey);
    expect(needs.map((n) => n.commoditySlug)).toEqual(["provisions", "propellant"]);

    // At Exchange Hall (only propellant listed), picks propellant even before provisions bought
    const atExchange = resolveContextualTradeNeed(
      needs,
      { propellantKg: 0, provisionsCrewDays: 0, cargoLines: [] },
      [{ goodId: "tacsim:propellant", itemName: "reaction mass" }],
      [],
    );
    expect(atExchange?.commoditySlug).toBe("propellant");
    expect(atExchange?.targetQuantity).toBe(5);

    // Once 10 provisions are loaded, advances to propellant even with empty book
    const afterProvisions = resolveContextualTradeNeed(needs, {
      propellantKg: 0,
      provisionsCrewDays: 10,
      cargoLines: [],
    });
    expect(afterProvisions?.commoditySlug).toBe("propellant");

    // Dual buy+sell Step 3 narrowed to SELL-only once 5t metals are in hold
    const step3Needs = [
      {
        questTitle: "Metals Down the Corridor",
        checkpointTitle: "Deliver 5t metals",
        commoditySlug: "metals",
        targetQuantity: 5,
        wantsBuy: true,
        wantsSell: true,
      },
    ];
    const unloaded = resolveContextualTradeNeed(step3Needs, {
      propellantKg: 10_000,
      provisionsCrewDays: 10,
      cargoLines: [],
    });
    expect(unloaded?.wantsBuy).toBe(true);
    expect(unloaded?.wantsSell).toBe(true);

    const loaded = resolveContextualTradeNeed(step3Needs, {
      propellantKg: 10_000,
      provisionsCrewDays: 10,
      cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 5 }],
    });
    expect(loaded?.wantsBuy).toBe(false);
    expect(loaded?.wantsSell).toBe(true);
  });

  it("prioritizes room markers and computes live turn-in / available urgency badges", () => {
    const store = new QuestsStore();
    store.applyMarks({ marks: [
        { npc_id: "#1", npc_name: "In Progress", marker: "in_progress", quest_key: "q1", title: "WIP" },
        { npc_id: "#2", npc_name: "Offer NPC", marker: "available", quest_key: "q2", title: "Offer" },
        { npc_id: "#3", npc_name: "Turn-In NPC", marker: "turn_in", quest_key: "q3", title: "Done" },
      ] });
    store.applyFrame({
      schema: 1,
      active: [{ key: "q1", title: "WIP", can_finish_now: false, checkpoints: [] }],
      available: [{ key: "q2", title: "Offer", checkpoints: [] }],
      completed: [],
    });

    expect(store.prioritizedRoomMarkers.map((m) => m.marker)).toEqual([
      "turn_in",
      "available",
      "in_progress",
    ]);
    expect(sortRoomQuestMarkers(store.roomMarkers).map((m) => m.npcId)).toEqual(["#3", "#2", "#1"]);
    expect(store.hasTurnInHere).toBe(true);
    expect(store.hasAvailableHere).toBe(true);

    // Without turn_in marker or canFinishNow -> only available urgency
    store.applyMarks({ marks: [
        { npc_id: "#2", npc_name: "Offer NPC", marker: "available", quest_key: "q2", title: "Offer" },
      ] });
    store.applyFrame({
      schema: 1,
      active: [],
      available: [{ key: "q2", title: "Offer", checkpoints: [] }],
      completed: [],
    });
    expect(store.hasTurnInHere).toBe(false);
    expect(store.hasAvailableHere).toBe(true);
  });

  it("prioritizes guided tour quest on auto-track and synchronizes all selectors atomically when cycling tracked quests", () => {
    const store = new QuestsStore();
    store.applyFrame({
      schema: 1,
      active: [
        {
          key: "q.side_deimos",
          title: "Deliver Water Ice to Deimos",
          category: "optional",
          next_room_entry: "room.d02_concourse",
          checkpoints: [
            {
              id: "deliver_water_ice",
              title: "Deliver 3t water ice to Voltaire Anchorage",
              instructions: "Run +ship/plan deimos and +market/sell water_ice.",
              room_entry: "room.d02_concourse",
              checked: false,
              live_ready: false,
            },
          ],
        },
        {
          key: GUIDED_TOUR_KEYS[5],
          title: "Scan, Sound, and Mine a Landing Site",
          category: "guided",
          next_room_entry: "room.c07_exchange",
          checkpoints: [
            {
              id: "scan_landing_site",
              title: "Surface scan",
              instructions: "+tv/1 scan go",
              room_entry: "room.c07_exchange",
              checked: false,
              live_ready: false,
            },
            {
              id: "mine_carbon_ore",
              title: "Mine 1t carbon_ore",
              instructions: "+tv/1 mine go",
              room_entry: "room.c07_exchange",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
      available: [],
      completed: [],
    });

    // Auto-track prefers Guided Step 6 even though side job is at index 0
    expect(store.trackedKey).toBe(GUIDED_TOUR_KEYS[5]);
    expect(store.surfaceMiningStatus?.targetOreSlug).toBe("carbon_ore");
    expect(needsSurfaceExpeditionBoarding(store.active, store.trackedKey)).toBe(true);
    expect(resolveQuestShipTargetCompartment(store.active, store.trackedKey, null, true)).toBe("bay");

    // Cycle to side job -> selectors flip atomically to Deimos flight + water_ice trade
    expect(store.cycleTracked()).toBe("q.side_deimos");
    expect(store.trackedQuest?.key).toBe("q.side_deimos");
    expect(store.activeDestinationPort?.portId).toBe("deimos");
    expect(store.activeTradeNeeds[0]?.commoditySlug).toBe("water_ice");
    expect(needsSurfaceExpeditionBoarding(store.active, store.trackedKey)).toBe(false);
    expect(resolveQuestShipTargetCompartment(store.active, store.trackedKey, "ceres", false)).toBe("bridge");

    // Cycle wraps back cleanly to Guided Step 6
    expect(store.cycleTracked()).toBe(GUIDED_TOUR_KEYS[5]);
    expect(store.trackedQuest?.key).toBe(GUIDED_TOUR_KEYS[5]);
  });

  it("walks all 7 guided onboarding steps end-to-end from Maren Arrivals offer through Corridor Captain mastery", () => {
    const store = new QuestsStore();
    const done: Array<{ key: string; title: string }> = [];

    // Step 1: Maren [!] at Port Watch Arrivals -> Enroll in Co-op -> Ilse [?]
    store.applyMarks({ room_id: "#10", marks: [
        {
          npc_id: "#101",
          npc_name: "Maren Halvorsen",
          marker: "available",
          quest_key: GUIDED_TOUR_KEYS[0],
          title: "First Papers at the Registry",
        },
      ] });
    store.applyFrame({
      schema: 1,
      room_id: "#10",
      room_name: "Port Watch Arrivals",
      active: [],
      available: [
        {
          key: GUIDED_TOUR_KEYS[0],
          title: "First Papers at the Registry",
          category: "guided",
          giver_id: "#101",
          giver_name: "Maren Halvorsen",
          turn_in_id: "#102",
          turn_in_name: "Ilse Oduya-Brandt",
          allow_restart: true,
          accept_cmd: "+quest/accept #101 tok1",
          checkpoints: [],
        },
      ],
      completed: done,
    });
    expect(store.hasAvailableHere).toBe(true);
    expect(store.guidedTourProgress?.completed).toBe(0);
    expect(store.guidedTourProgress?.currentStep).toBe(1);

    const m1 = store.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[0],
          title: "First Papers at the Registry",
          category: "guided",
          next_room_entry: "room.c05_registry",
          checkpoints: [
            {
              id: "enroll_coop",
              title: "Enroll in the Co-op",
              instructions: "Run +coop/enroll <vessel> at Registry.",
              room_entry: "room.c05_registry",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
      available: [],
      completed: done,
    });
    expect(m1.some((m) => m.kind === "accepted" && m.key === GUIDED_TOUR_KEYS[0])).toBe(true);
    expect(store.suggestedAction?.command).toBe("+coop/enroll ");

    done.push({ key: GUIDED_TOUR_KEYS[0]!, title: "First Papers at the Registry" });
    const m1Done = store.applyFrame({ schema: 1, active: [], available: [], completed: [...done] });
    expect(m1Done.some((m) => m.kind === "completed" && m.key === GUIDED_TOUR_KEYS[0])).toBe(true);
    expect(store.nextGuidedOffer?.step).toBe(2);

    // Step 2: Buy 10 provisions & 5t propellant
    store.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[1],
          title: "Stock the Locker and Tanks",
          category: "guided",
          checkpoints: [
            { id: "buy_provisions", title: "Buy 10 provisions", instructions: "Buy 10 provisions.", checked: false, live_ready: false },
            { id: "buy_propellant", title: "Buy 5t propellant", instructions: "Buy 5t propellant.", checked: false, live_ready: false },
          ],
        },
      ],
      available: [],
      completed: [...done],
    });
    const step2Half = formatQuestHoldReadinessSummary(store.trackedQuest, {
      cargoKg: 0,
      propellantKg: 1000,
      provisionsCrewDays: 10,
      cargoLines: [],
    });
    expect(step2Half?.tag).toBe("[HOLD]");
    expect(step2Half?.text).toContain("PROPELLANT: 1/5 t");
    expect(step2Half?.text).toContain("PROVISIONS 10/10d OK");
    done.push({ key: GUIDED_TOUR_KEYS[1]!, title: "Stock the Locker and Tanks" });

    // Step 3: Buy 5t metals at Ceres & deliver to Stickney Yards
    store.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[2],
          title: "Metals Down the Corridor",
          category: "guided",
          next_room_entry: "room.p07_receiving",
          checkpoints: [
            {
              id: "deliver_metals",
              title: "Deliver 5t metals to Stickney Yards",
              instructions: "Buy 5t metals at Ceres, +ship/plan stickney, and +market/sell.",
              room_entry: "room.p07_receiving",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
      available: [],
      completed: [...done],
    });
    expect(
      needsOriginPortProcurement(store.active, store.trackedKey, {
        propellantKg: 10_000,
        provisionsCrewDays: 10,
        cargoLines: [],
      }),
    ).toBe(true);
    expect(store.activeDestinationPort?.portId).toBe("stickney");
    expect(resolveQuestShipTargetCompartment(store.active, store.trackedKey, "stickney", false)).toBe("airlock");
    done.push({ key: GUIDED_TOUR_KEYS[2]!, title: "Metals Down the Corridor" });

    // Step 4: Return 2t industrial_parts to Ceres Chandlery
    store.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[3],
          title: "A Return Load for Ceres",
          category: "guided",
          next_room_entry: "room.c08_chandlery",
          checkpoints: [
            {
              id: "return_industrial_parts",
              title: "Return 2t industrial parts to Ceres Freeport",
              instructions: "Buy 2t industrial_parts, +ship/plan ceres, and +market/sell at Chandlery.",
              room_entry: "room.c08_chandlery",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
      available: [],
      completed: [...done],
    });
    expect(store.activeDestinationPort?.portId).toBe("ceres");
    const step4Loaded = resolveContextualTradeNeed(store.activeTradeNeeds, {
      propellantKg: 10_000,
      provisionsCrewDays: 10,
      cargoLines: [{ good: "tacsim:industrial_parts", label: "Industrial Parts", qty: 2 }],
    });
    expect(step4Loaded?.wantsBuy).toBe(false);
    expect(step4Loaded?.wantsSell).toBe(true);
    done.push({ key: GUIDED_TOUR_KEYS[3]!, title: "A Return Load for Ceres" });

    // Step 5: Empty hold & refit Dray to Dray-P prospector
    store.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[4],
          title: "Refit the Dray for Surface Mining",
          category: "guided",
          next_room_entry: "room.c05_registry",
          checkpoints: [
            {
              id: "refit_dray_p",
              title: "Refit Dray into Dray-P",
              instructions: "Empty cargo and stores and run +coop/refit prospector.",
              room_entry: "room.c05_registry",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
      available: [],
      completed: [...done],
    });
    expect(store.suggestedAction?.command).toBe("+coop/refit prospector");
    expect(
      formatQuestHoldReadinessSummary(store.trackedQuest, {
        cargoKg: 0,
        propellantKg: 10_000,
        provisionsCrewDays: 0,
        cargoLines: [],
      })?.tag,
    ).toBe("[READY]");
    done.push({ key: GUIDED_TOUR_KEYS[4]!, title: "Refit the Dray for Surface Mining" });

    // Step 6: Land at Ceres site, scan/sound/mine carbon_ore, recover & return to Ceres
    store.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[5],
          title: "Scan, Sound, and Mine a Landing Site",
          category: "guided",
          next_room_entry: "room.c07_exchange",
          checkpoints: [
            { id: "scan_landing_site", title: "Surface scan", instructions: "+tv/1 scan go", checked: false, live_ready: false },
            { id: "sound_mineral_pocket", title: "Sound pocket", instructions: "+tv/1 sound go", checked: false, live_ready: false },
            { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", instructions: "+tv/1 mine go", checked: false, live_ready: false },
          ],
        },
      ],
      available: [],
      completed: [...done],
    });
    expect(store.surfaceMiningStatus?.recommendedFamily).toBe("carbon");
    expect(resolveQuestShipTargetCompartment(store.active, store.trackedKey, "ceres", false)).toBe("bridge");
    expect(resolveQuestShipTargetCompartment(store.active, store.trackedKey, null, true)).toBe("bay");
    done.push({ key: GUIDED_TOUR_KEYS[5]!, title: "Scan, Sound, and Mine a Landing Site" });

    // Step 7: Sell mined carbon_ore at Stickney Service Counter -> 7/7 Corridor Captain mastery
    store.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[6],
          title: "Deliver Your Mined Ore to Market",
          category: "guided",
          next_room_entry: "room.p11_service",
          checkpoints: [
            {
              id: "sell_carbon_ore",
              title: "Sell 1t carbon_ore at Stickney Yards",
              instructions: "Run +ship/plan stickney and +market/sell carbon_ore.",
              room_entry: "room.p11_service",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
      available: [],
      completed: [...done],
    });
    expect(store.activeDestinationPort?.portId).toBe("stickney");
    expect(store.activeTradeNeeds[0]?.commoditySlug).toBe("carbon_ore");
    expect(store.activeTradeNeeds[0]?.wantsBuy).toBe(false);
    expect(store.activeTradeNeeds[0]?.wantsSell).toBe(true);

    done.push({ key: GUIDED_TOUR_KEYS[6]!, title: "Deliver Your Mined Ore to Market" });
    store.applyFrame({ schema: 1, active: [], available: [], completed: [...done] });
    expect(store.guidedTourProgress).toMatchObject({ completed: 7, total: 7, allDone: true });
    expect(store.nextGuidedOffer).toBeNull();
  });

  it("emits checkpoint, abandon (restartable), and 7/7 Corridor Captain milestones post-hydration", () => {
    const store = new QuestsStore();
    // Initial hydration (Step 2 active, both checkpoints incomplete) -> 0 milestones
    expect(
      store.applyFrame({
        schema: 1,
        active: [
          {
            key: GUIDED_TOUR_KEYS[1],
            title: "Stock the Locker and Tanks",
            allow_restart: true,
            checkpoints: [
              { id: "buy_provisions", title: "Buy 10 provisions", checked: false, live_ready: false },
              { id: "buy_propellant", title: "Buy 5t propellant", checked: false, live_ready: false },
            ],
          },
        ],
        completed: [{ key: GUIDED_TOUR_KEYS[0], title: "Step 1" }],
      }),
    ).toEqual([]);

    // 1. Mid-quest checkpoint completion -> emits "checkpoint" milestone
    const cpMilestones = store.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[1],
          title: "Stock the Locker and Tanks",
          allow_restart: true,
          checkpoints: [
            { id: "buy_provisions", title: "Buy 10 provisions", checked: true, live_ready: true },
            { id: "buy_propellant", title: "Buy 5t propellant", checked: false, live_ready: false },
          ],
        },
      ],
      completed: [{ key: GUIDED_TOUR_KEYS[0], title: "Step 1" }],
    });
    expect(cpMilestones).toEqual([
      {
        kind: "checkpoint",
        key: GUIDED_TOUR_KEYS[1],
        title: "Stock the Locker and Tanks",
        detail: "Buy 10 provisions",
        step: 2,
      },
    ]);

    // 2. Abandoning Step 2 (removed from active without appearing in completed) -> emits "abandoned" with restartable + exact guided giver/room
    const abandonMilestones = store.applyFrame({
      schema: 1,
      active: [],
      completed: [{ key: GUIDED_TOUR_KEYS[0], title: "Step 1" }],
    });
    expect(abandonMilestones).toEqual([
      {
        kind: "abandoned",
        key: GUIDED_TOUR_KEYS[1],
        title: "Stock the Locker and Tanks",
        step: 2,
        restartable: true,
        restartHint: "Ilse Oduya-Brandt in Registry & Co-op Desk",
      },
    ]);

    // 2b. Completing Step 5 emits nextStepHint pointing to Rosalind in Exchange Hall (Step 6/7)
    store.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[4],
          title: "Refit the Dray for Surface Mining",
          turn_in_name: "Rosalind Qureshi-Mbeki",
          next_room_name: "Exchange Hall",
          ready_to_finish: false,
          checkpoints: [],
        },
      ],
      completed: GUIDED_TOUR_KEYS.slice(0, 4).map((k, i) => ({ key: k, title: `Step ${i + 1}` })),
    });
    const readyMilestones = store.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[4],
          title: "Refit the Dray for Surface Mining",
          turn_in_name: "Rosalind Qureshi-Mbeki",
          next_room_name: "Exchange Hall",
          ready_to_finish: true,
          checkpoints: [],
        },
      ],
      completed: GUIDED_TOUR_KEYS.slice(0, 4).map((k, i) => ({ key: k, title: `Step ${i + 1}` })),
    });
    expect(readyMilestones).toEqual([
      {
        kind: "ready",
        key: GUIDED_TOUR_KEYS[4],
        title: "Refit the Dray for Surface Mining",
        step: 5,
        turnInHint: "Rosalind Qureshi-Mbeki (Exchange Hall)",
      },
    ]);
    const step5Done = store.applyFrame({
      schema: 1,
      active: [],
      available: [
        {
          key: GUIDED_TOUR_KEYS[5],
          title: "Scan, Sound, and Mine a Landing Site",
          giver_name: "Rosalind Qureshi-Mbeki",
        },
      ],
      completed: GUIDED_TOUR_KEYS.slice(0, 5).map((k, i) => ({
        key: k,
        title: i === 4 ? "Refit the Dray for Surface Mining" : `Step ${i + 1}`,
      })),
    });
    expect(step5Done).toEqual([
      {
        kind: "completed",
        key: GUIDED_TOUR_KEYS[4],
        title: "Refit the Dray for Surface Mining",
        step: 5,
        nextStepHint: "Next (6/7): Speak with Rosalind Qureshi-Mbeki here",
      },
    ]);

    // 3. Completing Step 7 after Steps 1-6 -> emits "completed" with tourAllDone: true
    store.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[6],
          title: "Deliver Your Mined Ore to Market",
          checkpoints: [],
        },
      ],
      completed: GUIDED_TOUR_KEYS.slice(0, 6).map((k, i) => ({ key: k, title: `Step ${i + 1}` })),
    });
    const finalMilestones = store.applyFrame({
      schema: 1,
      active: [],
      completed: GUIDED_TOUR_KEYS.map((k, i) => ({
        key: k,
        title: i === 6 ? "Deliver Your Mined Ore to Market" : `Step ${i + 1}`,
      })),
    });
    expect(finalMilestones).toEqual([
      {
        kind: "completed",
        key: GUIDED_TOUR_KEYS[6],
        title: "Deliver Your Mined Ore to Market",
        step: 7,
        tourAllDone: true,
      },
    ]);
  });

  it("routes Step 7 & Step 4 origin-port restock to canonical provisions/propellant desks until stocked, never at destination", () => {
    const store = new QuestsStore();
    store.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[6],
          title: "Deliver Your Mined Ore to Market",
          next_room_entry: "room.p11_service",
          checkpoints: [
            {
              id: "sell_carbon_ore",
              title: "Sell 1t carbon_ore at Stickney Yards",
              instructions: "Stock provisions and propellant, check +ship/plan stickney, and +market/sell carbon_ore.",
              room_entry: "room.p11_service",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    const oreOnly = {
      cargoKg: 1000,
      propellantKg: 10_000,
      provisionsCrewDays: 0,
      cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1 }],
    };
    const noFuel = {
      cargoKg: 1000,
      propellantKg: 0,
      provisionsCrewDays: 10,
      cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1 }],
    };
    const fullyStocked = {
      cargoKg: 1000,
      propellantKg: 10_000,
      provisionsCrewDays: 10,
      cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1 }],
    };

    // At Ceres with 1t carbon_ore & 0d provisions -> routes to Co-op Chandlery & suggests Stock Provisions
    expect(resolveOriginPortRestockNeed(store.active, store.trackedKey, oreOnly, "ceres")).toMatchObject({
      commoditySlug: "provisions",
      roomEntry: "room.c08_chandlery",
      roomName: "Co-op Chandlery",
    });
    expect(resolveStowageObjectiveRoom(store.active, store.trackedKey, oreOnly, "ceres")).toBe(
      "room.c08_chandlery",
    );
    expect(extractQuestSuggestedAction(store.trackedQuest, oreOnly, "ceres")).toEqual({
      label: "Stock Provisions (+market/list)",
      command: "+market/list",
    });

    // Provisions stocked, propellant 0 -> routes to Exchange Hall & suggests Stock Propellant
    expect(resolveStowageObjectiveRoom(store.active, store.trackedKey, noFuel, "ceres")).toBe(
      "room.c07_exchange",
    );
    expect(extractQuestSuggestedAction(store.trackedQuest, noFuel, "ceres")).toEqual({
      label: "Stock Propellant (+market/list)",
      command: "+market/list",
    });

    // Both stocked -> null (flips cleanly to Berth Gallery + Plan Stickney Yards)
    expect(resolveStowageObjectiveRoom(store.active, store.trackedKey, fullyStocked, "ceres")).toBeNull();
    expect(extractQuestSuggestedAction(store.trackedQuest, fullyStocked, "ceres")).toEqual({
      label: "Plan Stickney Yards",
      command: "+ship/plan stickney",
    });

    // Already docked at destination Stickney -> NEVER interrupts selling even if stores hit 0d on arrival
    expect(resolveOriginPortRestockNeed(store.active, store.trackedKey, oreOnly, "stickney")).toBeNull();
    expect(resolveStowageObjectiveRoom(store.active, store.trackedKey, oreOnly, "stickney")).toBeNull();

    // Step 4 at Stickney with 2t industrial_parts stowed & 0d provisions -> routes to Yard Commissary (room.p09_commissary)
    store.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[3],
          title: "A Return Load for Ceres",
          next_room_entry: "room.c08_chandlery",
          checkpoints: [
            {
              id: "return_industrial_parts",
              title: "Haul 2t industrial_parts back to Ceres",
              instructions: "Buy 2t industrial_parts at Stickney, check +ship/plan ceres, sell at Ceres.",
              room_entry: "room.c08_chandlery",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    const partsNoStores = {
      cargoKg: 2000,
      propellantKg: 10_000,
      provisionsCrewDays: 0,
      cargoLines: [{ good: "tacsim:industrial_parts", label: "Industrial Parts", qty: 2 }],
    };
    expect(resolveStowageObjectiveRoom(store.active, store.trackedKey, partsNoStores, "stickney")).toBe(
      "room.p09_commissary",
    );
    const partsNoFuel = { ...partsNoStores, provisionsCrewDays: 10, propellantKg: 0 };
    expect(resolveStowageObjectiveRoom(store.active, store.trackedKey, partsNoFuel, "stickney")).toBe(
      "room.p08_exchange",
    );

    // Aboard ship docked at Stickney (origin port) with 2t industrial_parts & 0d stores or 0t fuel -> airlock (+ship/leave)
    expect(
      resolveQuestShipTargetCompartment(store.active, store.trackedKey, "stickney", false, null, partsNoStores),
    ).toBe("airlock");
    expect(
      resolveQuestShipTargetCompartment(store.active, store.trackedKey, "stickney", false, null, partsNoFuel),
    ).toBe("airlock");
    // Unrelated port (Deimos) or settled surface pad -> bridge
    expect(
      resolveQuestShipTargetCompartment(store.active, store.trackedKey, "deimos", false, null, partsNoStores),
    ).toBe("bridge");
    expect(
      resolveQuestShipTargetCompartment(store.active, store.trackedKey, "stickney", true, null, partsNoStores),
    ).toBe("bridge");
    // Once fuel & stores are stocked -> flips cleanly to bridge!
    const partsReady = { ...partsNoStores, provisionsCrewDays: 10, propellantKg: 10_000 };
    expect(
      resolveQuestShipTargetCompartment(store.active, store.trackedKey, "stickney", false, null, partsReady),
    ).toBe("bridge");
  });

  it("guides Step 6 pre-expedition restock at Ceres after Step 5 refit (wayfinding, boarding, airlock & suggested CTA)", () => {
    const store = new QuestsStore();
    store.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[5],
          title: "Scan, Sound, and Mine a Landing Site",
          next_room_entry: "room.c07_exchange",
          checkpoints: [
            {
              id: "scan_landing_site",
              title: "Complete a surface scan at a Ceres landing site",
              instructions: "Run +tv/1 scan go.",
              room_entry: "room.c07_exchange",
              checked: false,
              live_ready: false,
            },
            {
              id: "mine_carbon_ore",
              title: "Mine 1t carbon_ore",
              instructions: "Run +tv/1 mine go.",
              room_entry: "room.c07_exchange",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    const dryStores = { cargoKg: 0, propellantKg: 12_000, provisionsCrewDays: 0, cargoLines: [] };
    const dryFuel = { cargoKg: 0, propellantKg: 0, provisionsCrewDays: 10, cargoLines: [] };
    const stocked = { cargoKg: 0, propellantKg: 12_000, provisionsCrewDays: 10, cargoLines: [] };

    // 1. Just refitted in Step 5 (0d stores at Ceres) -> routes to Co-op Chandlery, defers boarding, airlock if aboard
    expect(resolveOriginPortRestockNeed(store.active, store.trackedKey, dryStores, "ceres")).toMatchObject({
      commoditySlug: "provisions",
      roomEntry: "room.c08_chandlery",
      roomName: "Co-op Chandlery",
    });
    expect(resolveStowageObjectiveRoom(store.active, store.trackedKey, dryStores, "ceres")).toBe(
      "room.c08_chandlery",
    );
    expect(needsSurfaceExpeditionBoarding(store.active, store.trackedKey, dryStores, "ceres")).toBe(false);
    expect(extractQuestSuggestedAction(store.trackedQuest, dryStores, "ceres")).toEqual({
      label: "Stock Provisions (+market/list)",
      command: "+market/list",
    });
    expect(
      resolveQuestShipTargetCompartment(store.active, store.trackedKey, "ceres", false, null, dryStores),
    ).toBe("airlock");

    // 2. Dry propellant at Ceres -> routes to Exchange Hall & suggests Stock Propellant
    expect(resolveStowageObjectiveRoom(store.active, store.trackedKey, dryFuel, "ceres")).toBe(
      "room.c07_exchange",
    );
    expect(needsSurfaceExpeditionBoarding(store.active, store.trackedKey, dryFuel, "ceres")).toBe(false);
    expect(extractQuestSuggestedAction(store.trackedQuest, dryFuel, "ceres")).toEqual({
      label: "Stock Propellant (+market/list)",
      command: "+market/list",
    });
    expect(
      resolveQuestShipTargetCompartment(store.active, store.trackedKey, "ceres", false, null, dryFuel),
    ).toBe("airlock");

    // 3. On a surface landing site (commons / settledPad) -> never interrupts mining even if stores hit 0
    expect(resolveOriginPortRestockNeed(store.active, store.trackedKey, dryStores, "commons")).toBeNull();
    expect(
      resolveQuestShipTargetCompartment(store.active, store.trackedKey, "ceres", true, null, dryStores),
    ).toBe("bay");

    // 4. Stocked at Ceres -> flips cleanly back to Berth Gallery boarding, Bridge & Scan Site
    expect(resolveOriginPortRestockNeed(store.active, store.trackedKey, stocked, "ceres")).toBeNull();
    expect(needsSurfaceExpeditionBoarding(store.active, store.trackedKey, stocked, "ceres")).toBe(true);
    expect(extractQuestSuggestedAction(store.trackedQuest, stocked, "ceres")).toEqual({
      label: "Scan Site",
      command: "+tv/1 scan go",
    });
    expect(
      resolveQuestShipTargetCompartment(store.active, store.trackedKey, "ceres", false, null, stocked),
    ).toBe("bridge");
  });

  it("guards between-steps cross-port nextGuidedOffer transits with origin restock desks and airlock routing", () => {
    const store = new QuestsStore();
    store.applyFrame({
      schema: 1,
      completed: GUIDED_TOUR_KEYS.slice(0, 3).map((key, i) => ({ key, title: `Step ${i + 1}` })),
      active: [],
      available: [],
    });
    const next = store.nextGuidedOffer;
    expect(next?.step).toBe(4);
    expect(next?.giverRoomEntry).toBe("room.p07_receiving");

    const dryStores = { cargoKg: 0, propellantKg: 12_000, provisionsCrewDays: 0, cargoLines: [] };
    const dryFuel = { cargoKg: 0, propellantKg: 0, provisionsCrewDays: 10, cargoLines: [] };
    const stocked = { cargoKg: 0, propellantKg: 12_000, provisionsCrewDays: 10, cargoLines: [] };

    // 1. At Ceres needing to sail to Stickney for Step 4 with 0d stores -> Co-op Chandlery & airlock
    expect(resolveOriginPortRestockNeed([], null, dryStores, "ceres", next)).toMatchObject({
      commoditySlug: "provisions",
      roomEntry: "room.c08_chandlery",
      roomName: "Co-op Chandlery",
    });
    expect(resolveStowageObjectiveRoom([], null, dryStores, "ceres", next)).toBe("room.c08_chandlery");
    expect(resolveQuestShipTargetCompartment([], null, "ceres", false, next, dryStores)).toBe("airlock");

    // 2. Dry fuel at Ceres -> Exchange Hall & airlock
    expect(resolveStowageObjectiveRoom([], null, dryFuel, "ceres", next)).toBe("room.c07_exchange");
    expect(resolveQuestShipTargetCompartment([], null, "ceres", false, next, dryFuel)).toBe("airlock");

    // 3. Already at Stickney (giver's port) -> no restock needed; aboard still routes to airlock to meet Jonas
    expect(resolveOriginPortRestockNeed([], null, dryStores, "stickney", next)).toBeNull();
    expect(resolveStowageObjectiveRoom([], null, dryStores, "stickney", next)).toBeNull();
    expect(resolveQuestShipTargetCompartment([], null, "stickney", false, next, dryStores)).toBe("airlock");

    // 4. Stocked at Ceres -> no restock needed; aboard routes cleanly to bridge
    expect(resolveOriginPortRestockNeed([], null, stocked, "ceres", next)).toBeNull();
    expect(resolveQuestShipTargetCompartment([], null, "ceres", false, next, stocked)).toBe("bridge");
  });

  it("guards Step 7 sell-only carbon_ore delivery when 0t ore is stowed instead of suggesting premature Stickney departure", () => {
    const store = new QuestsStore();
    store.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[6],
          title: "Deliver Your Mined Ore to Market",
          next_room_entry: "room.p11_service",
          checkpoints: [
            {
              id: "sell_carbon_ore",
              title: "Sell at least 1 tonne of carbon ore at Stickney Yards",
              instructions: "Check +ship/plan stickney and +market/sell carbon_ore.",
              room_entry: "room.p11_service",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
      available: [],
      completed: [],
    });
    const emptyHold = { cargoKg: 0, propellantKg: 12_000, provisionsCrewDays: 10, cargoLines: [] };
    const oreStowed = {
      cargoKg: 1000,
      propellantKg: 12_000,
      provisionsCrewDays: 10,
      cargoLines: [{ good: "tacsim:carbon_ore", label: "Carbon Ore", qty: 1 }],
    };

    expect(extractQuestSuggestedAction(store.trackedQuest, emptyHold, "ceres")).toEqual({
      label: "Recover Rig / Load Ore (+tv/1 recover go)",
      command: "+tv/1 recover go",
    });
    expect(extractQuestSuggestedAction(store.trackedQuest, oreStowed, "ceres")).toEqual({
      label: "Plan Stickney Yards",
      command: "+ship/plan stickney",
    });
    // Already arrived at Stickney Yards with 1t carbon_ore -> Sell Cargo (+market/list), no stale departure preflight
    expect(extractQuestSuggestedAction(store.trackedQuest, oreStowed, "stickney")).toEqual({
      label: "Sell Cargo (+market/list)",
      command: "+market/list",
    });
    expect(resolveQuestPreflightDestination(store.trackedQuest, "stickney", false)).toBeNull();
  });

  it("switches suggested action to Sell Cargo and suppresses departure preflight once docked at the destination station", () => {
    const store = new QuestsStore();
    store.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[2],
          title: "Metals Down the Corridor",
          next_room_entry: "room.p07_receiving",
          checkpoints: [
            {
              id: "deliver_metals",
              title: "Buy 5 tonnes of metals at Ceres and deliver them to Stickney Yards",
              instructions: "Buy 5t metals, +ship/plan stickney, then +market/sell at Stickney.",
              room_entry: "room.p07_receiving",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    const metalsStowed = {
      cargoKg: 5000,
      propellantKg: 2000,
      provisionsCrewDays: 0,
      cargoLines: [{ good: "tacsim:metals", label: "Metals", qty: 5 }],
    };
    // Still at origin (Ceres) with 0d provisions -> Stock Provisions + preflight points to Stickney
    expect(extractQuestSuggestedAction(store.trackedQuest, metalsStowed, "ceres")).toEqual({
      label: "Stock Provisions (+market/list)",
      command: "+market/list",
    });
    expect(resolveQuestPreflightDestination(store.trackedQuest, "ceres", false)?.portId).toBe(
      "stickney",
    );
    // Arrived at Stickney Yards -> Sell Cargo (+market/list) and no stale departure preflight
    expect(extractQuestSuggestedAction(store.trackedQuest, metalsStowed, "stickney")).toEqual({
      label: "Sell Cargo (+market/list)",
      command: "+market/list",
    });
    expect(resolveQuestPreflightDestination(store.trackedQuest, "stickney", false)).toBeNull();

    // Step 4 return haul (industrial_parts Stickney -> Ceres):
    // Still at Stickney with 2t industrial_parts + fuel/stores -> Plan Ceres Freeport + preflight to Ceres
    store.applyFrame({
      schema: 1,
      active: [
        {
          key: GUIDED_TOUR_KEYS[3],
          title: "A Return Load for Ceres",
          next_room_entry: "room.c08_chandlery",
          checkpoints: [
            {
              id: "return_industrial_parts",
              title: "Haul 2 tonnes of industrial parts from Stickney back to Ceres",
              instructions: "Buy 2t industrial_parts, +ship/plan ceres, then +market/sell at Ceres.",
              room_entry: "room.c08_chandlery",
              checked: false,
              live_ready: false,
            },
          ],
        },
      ],
    });
    const partsStowed = {
      cargoKg: 2000,
      propellantKg: 10_000,
      provisionsCrewDays: 5,
      cargoLines: [{ good: "tacsim:industrial_parts", label: "Industrial Parts", qty: 2 }],
    };
    expect(extractQuestSuggestedAction(store.trackedQuest, partsStowed, "stickney")).toEqual({
      label: "Plan Ceres Freeport",
      command: "+ship/plan ceres",
    });
    expect(resolveQuestPreflightDestination(store.trackedQuest, "stickney", false)?.portId).toBe(
      "ceres",
    );
    // Back at Ceres Freeport -> Sell Cargo (+market/list), no stale departure preflight
    expect(extractQuestSuggestedAction(store.trackedQuest, partsStowed, "ceres")).toEqual({
      label: "Sell Cargo (+market/list)",
      command: "+market/list",
    });
    expect(resolveQuestPreflightDestination(store.trackedQuest, "ceres", false)).toBeNull();
  });

  it("sends a captain home to record a passage that is done and paid (B-568)", () => {
    const store = new QuestsStore();
    store.applyFrame({
      schema: 1,
      active: [
        {
          key: "tacsim.quests.safe_passage/quest.ma_safe_passage",
          title: "See her safely there",
          next_step: "Record this step at The Slack Line, Ceres Freeport (+quest/check)",
          next_room_entry: "room.c10_slack_line",
          next_room_name: "The Slack Line",
          checkpoints: [
            {
              id: "paid_arrival",
              title: "Bring Nadia to Stickney and settle the fare",
              instructions: "Read +ship/plan stickney and prepare your ship. Then return to Ma in the Slack Line.",
              room_entry: "room.c10_slack_line",
              checked: false,
              live_ready: true,
            },
          ],
        },
      ],
      available: [],
      completed: [],
    });
    expect(store.activeDestinationPort?.portId).toBe("ceres");
    expect(extractQuestSuggestedAction(store.trackedQuest, null, "stickney")).toEqual({
      label: "Plan Ceres Freeport",
      command: "+ship/plan ceres",
    });
    expect(resolveQuestShipTargetCompartment(store.active, null, "stickney")).toBe("bridge");
    expect(resolveQuestShipTargetCompartment(store.active, null, "ceres")).toBe("airlock");
  });

  it("parses and sorts passenger ($) and crew_hire (#) room markers below quest markers", () => {
    const store = new QuestsStore();
    store.applyMarks({ marks: [
        { npc_id: "#10", npc_name: "Tomas Lindholm", marker: "crew_hire", title: "Available for crew (mining)" },
        { npc_id: "#11", npc_name: "Nadia Okafor-Sato", marker: "passenger", title: "Seeking paid passage to Stickney Yards" },
        { npc_id: "#12", npc_name: "Ilse Oduya-Brandt", marker: "available", quest_key: "q.test", title: "Test Quest" },
      ] });
    store.applyFrame({
      schema: 1,
      active: [],
      available: [],
      completed: [],
    });
    const sorted = sortRoomQuestMarkers(store.roomMarkers);
    expect(sorted.map((m) => [m.npcId, m.marker, m.symbol])).toEqual([
      ["#12", "available", "!"],
      ["#11", "passenger", "$"],
      ["#10", "crew_hire", "#"],
    ]);
  });
});
