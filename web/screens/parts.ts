// What the parts around the port windows show, made up in the shapes that the tests of their stores use. The server has
// recorded no sample of these. The people are those of the samples. `parts.json` has what the terminal shows too.
import tradeHelpFile from "../../docs/help/trade.md?raw";
import type { Frame } from "../src/lib/fixtures/recordedAnswers";
import parts from "./parts.json";

const tradeHelp = tradeHelpFile.replaceAll("\r", "");

/** The feeds that the game offers, so that every screen has its tab. */
export const PANELS = parts.panels;

/** The rooms that the pictures are taken in, in the shape of `RoomView`. */
export type RoomName = keyof typeof parts.rooms;
export const ROOMS: Record<RoomName, Frame> = parts.rooms;

/** What the log of the main screen holds: a line of each kind that a player sees often. */
export const LOG: { t: string; d: unknown }[] = parts.log;

export const WHO: Frame[] = parts.who;
export const MAIL: Frame = parts.mail;
export const COMMANDS: Frame = parts.commands;
export const SHEET: Frame = parts.sheet;
/** The last lines of the channel that the picture of the channels shows. */
export const BACKLOG: Frame = parts.backlog;
export const ACTIONS: Frame = parts.actions;
export const ROLL: Frame = parts.roll;
/** What the feeds beside the port feeds answer with. */
export const OTHER_FEEDS: Record<string, Frame> = parts.feeds;
export const MINDS = parts.minds;
export const MIND: Frame = parts.mind;

/** What the server prints for the typed commands whose answer a window reads or shows. */
export const PRINTED: Record<string, string[]> = {
  // As `help` answers: the title is one line, and the rest of the file is one more.
  "help trade": [tradeHelp.slice(2, tradeHelp.indexOf("\n")), tradeHelp.slice(tradeHelp.indexOf("\n")).trim()],
  "+ship/posture": ["The Salt Moth holds GUARD."],
  "+tv/1 posture": ["Rig 1 holds RETURN."],
  "+ship/captives": [
    "Vale Oru (#892): held aboard the Salt Moth, fit, for 3 IC h.",
    "Wren Tao (#893): held aboard the Salt Moth, injured, for 14 IC h.",
  ],
  "+chronicle": [
    "Previously, in the chronicle:",
    "  The Dock Guild and the Co-op settled the berth fees at Ceres.",
    "  Stickney Yards reopened its second slip.  (retconned)",
  ],
};

export const DRAFT: Frame = {
  room: "#42", room_name: "The Pawn Shop", builder: "#7", model: "example-model",
  current: { desc: "A small shop." },
  proposed: {
    desc: "Shelves of other people's luck climb to the ceiling. The clerk watches your hands, not your face.",
    short_desc: "A pawn shop that watches back.", details: [], exits: [],
  },
};
