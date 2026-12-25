/** The recover command names the rig that is out, and not always rig 1 (53a B-469). */
import { readdirSync, readFileSync } from "node:fs";
import { resolve } from "node:path";

import { describe, expect, it } from "vitest";
import { contextualQuickActions } from "../tacsim/spatial";
import {
  extractActiveSurfaceMiningStatus,
  extractQuestSuggestedAction,
  extractSurfaceMiningPrepActions,
  formatQuestHoldReadinessSummary,
  GUIDED_TOUR_KEYS,
  QuestsStore,
} from "./quests.svelte";

const HOLD = { cargoKg: 0, propellantKg: 10_000, provisionsCrewDays: 10, cargoLines: [] };
const mined = {
  schema: 1,
  active: [{ key: GUIDED_TOUR_KEYS[5], title: "Mine", checkpoints: [{ id: "scan_landing_site", title: "Scan", checked: true, live_ready: true }, { id: "mine_carbon_ore", title: "Mine 1t carbon_ore", checked: true, live_ready: true }] }],
};
const tell = (store: QuestsStore, slot: number, state: string): void => store.observeRigStatus({ rig: { slot, state } });

describe("the recover command", () => {
  it("names the rig that is out, in every place that offers it", () => {
    const store = new QuestsStore();
    store.applyFrame(mined);
    tell(store, 2, "out");
    const quest = store.active[0]!;
    const mining = extractActiveSurfaceMiningStatus([quest], quest.key)!;
    expect(mining.recoverRig).toBe(true);
    expect(store.recoverRigCommand).toBe("+tv/2 recover go");
    expect(extractSurfaceMiningPrepActions(mining)).toEqual([{ label: "Recover Rig", command: "+tv/2 recover go" }]);
    expect(extractQuestSuggestedAction(quest, HOLD)?.command).toBe("+tv/2 recover go");
    expect(formatQuestHoldReadinessSummary(quest, HOLD)?.text).toContain("(+tv/2 recover go)");
    const slots = contextualQuickActions("bay", true, false, undefined, undefined, { needsRigRecovery: true, recoverCommand: store.recoverRigCommand });
    expect(slots[0]).toMatchObject({ label: "[!] Recover Rig 2", action: "+tv/2 recover go" });
  });

  it("comes before a step that is verified away from the person who takes the quest in", () => {
    for (const [here, recover] of [[false, true], [true, false]] as const) {
      const store = new QuestsStore();
      const checkpoints = [{ id: "mine_carbon_ore", title: "Mine 1t carbon_ore", checked: false, live_ready: true }];
      store.applyFrame({ schema: 1, active: [{ ...mined.active[0], can_check_now: true, turn_in_here: here, checkpoints }] });
      tell(store, 2, "out");
      const quest = store.active[0]!;
      expect(extractActiveSurfaceMiningStatus([quest], quest.key)?.recoverRig).toBe(recover);
      expect(formatQuestHoldReadinessSummary(quest, HOLD)?.tag === "[RECOVER RIG FIRST]").toBe(recover);
      // With the rig home, the step can be verified.
      tell(store, 2, "bay");
      expect(extractActiveSurfaceMiningStatus([store.active[0]!], quest.key)?.recoverRig).toBe(false);
    }
  });

  it("follows the rigs as they go out and come home", () => {
    const store = new QuestsStore();
    store.applyFrame(mined);
    tell(store, 3, "parked");
    tell(store, 2, "out");
    expect(store.active[0]?.rigOut).toBe(2);
    // A parked rig cannot drive home.
    tell(store, 1, "parked");
    expect(store.recoverRigCommand).toBe("+tv/2 recover go");
    tell(store, 1, "out");
    expect(store.recoverRigCommand).toBe("+tv/1 recover go");
    tell(store, 1, "bay");
    tell(store, 2, "bay");
    expect(store.recoverRigCommand).toBe("+tv/3 recover go");
    // A new quest frame keeps it.
    store.applyFrame(mined);
    expect(store.active[0]?.rigOut).toBe(3);
    tell(store, 3, "bay");
    expect(store.active[0]?.rigOut).toBeNull();
    tell(store, 2, "out");
    store.reset();
    expect(store.recoverRigCommand).toBe("+tv/1 recover go");
  });

  it("is written out nowhere in the client", () => {
    const src = resolve(process.cwd(), "src");
    const files = (readdirSync(src, { recursive: true }) as string[]).filter((file) => /\.(?:ts|svelte)$/.test(file) && !file.endsWith(".test.ts"));
    expect(files.length).toBeGreaterThan(100);
    expect(files.filter((file) => readFileSync(resolve(src, file), "utf8").includes("+tv/1 recover"))).toEqual([]);
  });
});
