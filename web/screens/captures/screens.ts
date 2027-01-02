// The screens of the strip at the top.
import type { Capture, Hand } from "../hand";

export const SCREENS: Capture[] = [
  { id: "sheet-pilot", go: (hand) => hand.screen("sheet") },
  { id: "mail-inbox", go: (hand) => hand.screen("mail") },
  {
    id: "mail-sent",
    go: async (hand) => {
      await hand.screen("mail");
      await hand.page.getByLabel("mail folder").selectOption("sent");
      await hand.settle();
    },
  },
  {
    id: "mail-compose",
    go: async (hand) => {
      await hand.screen("mail");
      await hand.press("Compose");
    },
  },
  {
    id: "channels-list",
    go: async (hand) => {
      await hand.screen("channels");
      await hand.press(/Public/);
    },
  },
  {
    id: "rolls-recent",
    go: async (hand) => {
      await hand.page.evaluate(() => window.screens.roll());
      await hand.screen("rolls");
    },
  },
  { id: "unit-sections", go: (hand) => hand.screen("unit") },
  {
    id: "unit-damage",
    go: async (hand) => {
      await hand.screen("unit");
      await hand.keys("t");
    },
  },
  { id: "actions-list", go: (hand) => hand.screen("actions") },
  { id: "llm-dashboard", go: (hand) => hand.screen("llm") },
  { id: "chart-sky", go: (hand) => hand.screen("chart") },
  { id: "quarry-site", go: (hand) => hand.screen("quarry") },
  {
    id: "quarry-ground",
    go: async (hand) => {
      await hand.screen("quarry");
      await hand.keys("z", "z");
    },
  },
  {
    id: "quarry-claims",
    before: () => {
      // The Registry of one site has that site alone.
      const one = window.screens.sample("port_operations.json");
      const claims = one["claims"] as Record<"rows" | "sites", { venue: string }[]>;
      for (const list of ["rows", "sites"] as const) claims[list] = claims[list].filter(({ venue }) => venue === "ahuna");
      window.screens.named["site"] = one;
    },
    go: async (hand) => {
      await hand.screen("quarry");
      await hand.keys("z", "z");
      await hand.page.getByLabel("registry of a site").selectOption({ label: "Ahuna Flank" });
      await hand.settle();
      await hand.show(hand.region("The Registry at Ahuna Flank"));
      await hand.show(hand.region("mining claims portfolio"));
    },
  },
  { id: "mind-market", go: (hand) => hand.screen("market") },
  {
    id: "mind-buy",
    go: async (hand) => {
      await hand.screen("market");
      await hand.keys("b");
    },
  },
  {
    id: "mind-market-closed",
    before: () => {
      const { frames, fixture } = window.screens;
      frames["mind.market"] = fixture("market/closed_market.json");
      frames["mind.holdings"] = fixture("market/closed_holdings.json");
    },
    go: (hand) => hand.screen("market"),
  },
  { id: "mind-workshop", go: (hand) => hand.press("minds") },
  {
    id: "mind-workshop-draft",
    go: async (hand) => {
      await hand.press("minds");
      await hand.press(/night watch/);
    },
  },
  { id: "cockpit-seat", go: seat },
  {
    id: "cockpit-picture",
    go: async (hand) => {
      await seat(hand);
      await hand.press("Show the picture");
    },
  },
  { id: "space-bridge", room: "underWay", before: () => {
    for (const name of ["cockpit", "holotank"]) window.screens.frames[`space.${name}`] = window.screens.fixture(`space/space_${name}.json`);
  }, go: helm },
  { id: "space-waiting", room: "underWay", before: () => {
    const holotank = window.screens.fixture("space/space_holotank.json") as { contacts: Record<string, unknown>[]; torpedoes: unknown[] };
    holotank.torpedoes = [];
    Object.assign(holotank.contacts.find((contact) => !contact["you"])!, { id: "raider.14.1", kind: "derelict", label: "Belt Raider", locked: false });
    window.screens.frames["space.cockpit"] = window.screens.fixture("space/space_cockpit_waiting.json");
    window.screens.frames["space.holotank"] = holotank;
  }, go: helm },
  { id: "space-docking", room: "bridge", before: () => {
    for (const name of ["cockpit", "holotank", "docking"]) window.screens.frames[`space.${name}`] = window.screens.fixture(`space/space_${name}.json`);
  }, go: async (hand) => {
    await helm(hand);
    await hand.page.evaluate(() => window.screens.push("space.docking", window.screens.fixture("space/space_docking.json")));
    await hand.settle();
  } },
  {
    id: "replay-match",
    go: async (hand) => {
      await hand.page.evaluate(() => {
        const { screens } = window;
        screens.frames["arena.replay"] = screens.fixture("replay/replay.json");
        screens.push("arena.replay", screens.fixture("replay/replay_window.json"));
        screens.push("arena.map", screens.fixture("cockpit/arena_map.json"));
      });
      await hand.settle();
      await hand.screen("cockpit");
    },
  },
];

/** The player sits in a tank of the simulator. */
async function seat(hand: Hand): Promise<void> {
  await hand.page.evaluate(() => {
    const { screens } = window;
    screens.push("arena.map", screens.fixture("cockpit/arena_map.json"));
    screens.push("arena.cockpit", screens.fixture("cockpit/cockpit_frame.json"));
  });
  await hand.settle();
  await hand.screen("cockpit");
}

/** The player takes the helm of their ship. */
async function helm(hand: Hand): Promise<void> {
  await hand.press("3D VIEW");
  await hand.press(/Take Bridge Helm/);
}
