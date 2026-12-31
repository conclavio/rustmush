// The parts around the windows: the sign-in, the characters, the main screen and what lies over it.
import type { Capture } from "../hand";

export const AROUND: Capture[] = [
  { id: "login", room: null },
  {
    id: "login-refused",
    room: null,
    go: async (hand) => {
      await hand.type(/account/i, "ann");
      await hand.type(/password/i, "example");
      await hand.keys("Enter");
    },
  },
  { id: "login-register", room: null, go: (hand) => hand.press(/register|create|new account/i) },
  {
    id: "characters",
    room: null,
    before: () => {
      const { app } = window.screens;
      app.account = "ann";
      app.characters = [{ key: 7, name: "Ann" }, { key: 8, name: "Bix" }, { key: 9, name: "Corva" }];
      app.screen = "chars";
    },
  },
  { id: "main-log" },
  { id: "main-bridge", room: "bridge" },
  {
    id: "main-under-way",
    room: "underWay",
    before: () => {
      const { cases } = window.screens.fixture("voyage_strip.json") as { cases: { name: string; ship: object }[] };
      const { ship } = cases.find(({ name }) => name === "on the first leg")!;
      const trade = window.screens.frames["port.trade"]!;
      trade["ship"] = { ...(trade["ship"] as object), ...ship, hull_id: "#200", hull_name: "Salt Moth" };
    },
  },
  {
    id: "rig-progress",
    room: "bridge",
    soon: true,
    go: async (hand) => {
      await hand.page.evaluate(() => {
        const rig = { hull: 200, operator: 7, run: null };
        window.screens.tell("room", {
          id: "#205",
          name: "Salt Moth — Vehicle Bay",
          desc: [{ text: "Two cradles stand over the stern ramp." }],
          contents: [],
          exits: [{ name: "Cargo Hold", aliases: ["u"] }],
          ambient: {
            ic_time: { unix: 10600, hour: 14, minute: 20, season: "spring", time_of_day: "day" },
            tacsim: {
              mode: "interior", unit: "tacsim.unit.dray_p", room: "bay", class: "Dray-P", hull_id: "#200", hull_name: "Salt Moth",
              port: "ahuna_port", docked: true, settled_pad: true, rigs: [{ slot: 1, state: "out" }, { slot: 2, state: "bay" }],
            },
          },
        });
        window.screens.push("tv.status", {
          rig: { ...rig, tv: 301, slot: 1, state: "out", doing: { kind: "mine", started_ic: 10000, due_ic: 12400, k: 2, cycles: 4, ore: "carbon ore" } },
        });
        window.screens.push("tv.status", { rig: { ...rig, tv: 302, slot: 2, state: "bay", doing: { kind: "unload", started_ic: 10300, due_ic: 10900 } } });
      });
      await hand.settle();
    },
  },
  { id: "main-simulator", room: "simulator" },
  {
    id: "main-input",
    go: async (hand) => {
      await hand.keys("Enter");
      await hand.page.keyboard.type("say The berth is paid until Friday. Load the ore first, and then the crates.");
      await hand.settle();
    },
  },
  { id: "main-palette", go: (hand) => hand.keys("Control+k") },
  {
    id: "main-palette-search",
    go: async (hand) => {
      await hand.keys("Control+k");
      await hand.page.keyboard.type("market");
      await hand.settle();
    },
  },
  { id: "main-key-help", go: (hand) => hand.keys("?") },
  {
    id: "main-toasts",
    soon: true,
    go: async (hand) => {
      await hand.page.evaluate(() => {
        window.screens.app.toast("Copied.");
        window.screens.notice("market", "warn", "Order #44 filled at Stickney Yards.");
      });
      await hand.settle();
    },
  },
  {
    id: "main-notifications",
    go: async (hand) => {
      await hand.page.evaluate(() => {
        window.screens.notice("market", "warn", "Order #44 filled at Stickney Yards.");
        window.screens.notice("ship", "info", "The Salt Moth has cleared for Ceres Freeport.");
      });
      // The toasts lie over the bell until they go.
      await hand.page.clock.runFor(13_000);
      await hand.press("notifications");
    },
  },
  { id: "main-ask-confirm", go: (hand) => hand.page.evaluate(() => window.screens.ask("confirm", "Seal the outcome of this scene?")) },
  { id: "main-ask-text", go: (hand) => hand.page.evaluate(() => window.screens.ask("text", "Name this scene.")) },
  {
    id: "main-disconnected",
    go: (hand) => hand.page.evaluate(() => window.screens.tell("disconnect", { reason: [{ text: "Somebody signed in with this character elsewhere." }] })),
  },
  { id: "main-3d-station", go: (hand) => hand.press("3D VIEW") },
  { id: "quests-log", go: (hand) => hand.press(/^Quest Log/) },
  { id: "quests-offer", go: (hand) => hand.page.evaluate(() => window.screens.app.quests.openNpcDialog("#325")) },
];
