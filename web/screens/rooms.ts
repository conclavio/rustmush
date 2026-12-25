// The rooms that the pictures are taken in. A port feed does not send a room, so these are made up from the content of
// the station, in the shape of `RoomView`.
import type { Frame } from "../src/lib/fixtures/recordedAnswers";

const text = (words: string): Frame[] => [{ text: words }];
const person = (id: string, name: string, kind = "player"): Frame => ({ id, name, kind });

const EXCHANGE: Frame = {
  id: "#110",
  name: "Exchange Hall",
  desc: text(
    "Brass rails and a wall of quote boards. Factors lean over the pit and call prices in three languages, and the " +
      "newest lots glow amber until somebody takes them.",
  ),
  contents: [
    person("#3", "Bob"),
    person("#4", "Carol"),
    person("#325", 'Yusra "Ma" Petrossian', "npc"),
    person("#805", "Nadia Okafor-Sato", "npc"),
    person("#900", "Quote board", "thing"),
  ],
  exits: [
    { name: "Concourse", aliases: ["w"] },
    { name: "Chandlery", aliases: ["n"] },
    { name: "Tycho Outfitters", aliases: ["e"] },
  ],
  ambient: {
    atlas: { pack: "neighborhood.ceres_freeport", entry: "room.c07_exchange" },
    occupants: { players: ["#3", "#4"], npcs: ["#325", "#805"], things: ["#900"], dormant: [] },
    ic_time: { text: "14:20, 12 March 2350" },
  },
};

/** The bridge of a ship that lies at Ceres. */
const BRIDGE: Frame = {
  id: "#201",
  name: "Salt Moth — Bridge",
  desc: text("Two couches face the forward glass. The helm is on the left, and the chart table folds out of the wall."),
  contents: [person("#3", "Bob")],
  exits: [{ name: "Companionway", aliases: ["d"] }],
  ambient: {
    tacsim: {
      mode: "interior",
      unit: "tacsim.unit.dray",
      room: "bridge",
      hull_id: "#200",
      hull_name: "Salt Moth",
      port: "ceres",
      docked: true,
      class: "Dray",
    },
    occupants: { players: ["#3"], npcs: [], things: [], dormant: [] },
  },
};

/** The same bridge on the way. */
const UNDER_WAY: Frame = {
  ...BRIDGE,
  ambient: { tacsim: { mode: "interior", unit: "tacsim.unit.dray", room: "bridge", hull_id: "#200", hull_name: "Salt Moth", docked: false, class: "Dray" } },
};

const SIMULATOR: Frame = {
  id: "#130",
  name: "Simulator Lobby",
  desc: text("Eight pods stand in two rows under blue light. A board above them lists who waits for a match."),
  contents: [person("#3", "Bob")],
  exits: [{ name: "Welcome Hall", aliases: ["o"] }],
  ambient: { atlas: { pack: "neighborhood.ooc_area", entry: "room.simulator_lobby" } },
};

export const ROOMS = { exchange: EXCHANGE, bridge: BRIDGE, underWay: UNDER_WAY, simulator: SIMULATOR };
export type RoomName = keyof typeof ROOMS;
