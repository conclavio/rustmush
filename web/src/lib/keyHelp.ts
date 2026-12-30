/**
 * **The key table of the web client** (doc 53 unit CL.11). The help on `?` prints it, below the keys of the screen that is
 * open, which come from the table of that screen. `keyHelp.test.ts` reads the code that takes the keys, and fails for one
 * that is not here. The keys of the bridge are the same on all three clients (`fixtures/space/bridge_keys.json`).
 */
export interface KeyRow {
  /** The names that `KeyboardEvent.key` gives, or `KeyW` as `w`. */
  readonly keys: readonly string[];
  /** How the help writes them. Without it the names stand there. */
  readonly shows?: string;
  readonly does: string;
}
export interface KeyGroup {
  readonly title: string;
  readonly rows: readonly KeyRow[];
}

const row = (keys: string, does: string, shows?: string): KeyRow => ({
  keys: keys.split(" ").map((key) => (key === "Space" ? " " : key)),
  does,
  shows,
});

export const KEY_HELP = {
  everywhere: {
    title: "Everywhere",
    rows: [
      row("0 1 2 3 4 5 6 7 8 9", "switch screens (Alt+digit from the box); 0 is the cockpit", "0–9"),
      row("Enter", "open the box"),
      row('" : ; \\ + /', "open the box with that character typed"),
      row("k", "the command palette, from anywhere", "Ctrl+K"),
      row("?", "these keys"),
      row("F10", "the mind workshop"),
      row("g G", "the top and the bottom of the text", "g, G"),
      row("ArrowUp ArrowDown PageUp PageDown Tab", "scroll the text, and go to the next pane", "Up, Down, PgUp, PgDn, Tab"),
    ],
  },
  box: {
    title: "In the box",
    rows: [
      row("Enter", "send the line; an empty line closes the box"),
      row("Escape", "leave the box and keep the draft", "Esc"),
      row("ArrowUp ArrowDown", "the lines that you sent before, or the rows of the palette", "Up, Down"),
      row("Tab", "complete the command, or take the row of the palette"),
      row("?", "in the palette: the help of the row"),
      row("Alt", "do what the key does outside the box", "Alt+key"),
    ],
  },
  window: {
    title: "In a window",
    rows: [
      row("Escape", "close it", "Esc"),
      row("Tab", "the next button or field"),
      row("Enter Space", "press the button that has the focus. An act that spends or ends something asks for a second press", "Enter, Space"),
    ],
  },
  walking: {
    title: "In the 3D view",
    rows: [
      row("w a s d ArrowUp ArrowLeft ArrowDown ArrowRight", "walk", "W A S D, arrows"),
      row("Shift", "run"),
      row("e", "use what you stand at", "E"),
      row("i I", "what you carry", "I"),
      row("1 2 3 4 5 6 7 8", "the numbered buttons below the view", "1–8"),
    ],
  },
  bridge: {
    title: "On the bridge",
    rows: [
      row("Space F1", "fire the lasers", "Space, F1"),
      row("t T F2", "launch torpedoes", "T, F2"),
      row("f F F3", "fire the railguns", "F, F3"),
      row("g G", "fire everything that is ready", "G"),
      row("r R", "scan", "R"),
      row("p P", "point defense: auto or manual", "P"),
      row("k K", "the next emissions posture", "K"),
      row("w W", "more thrust, while you fly her by hand", "W"),
      row("s S", "less thrust, while you fly her by hand", "S"),
      row("x X", "cut the thrust", "X"),
      row("u U", "leave the corridor for free flight", "U"),
      row("o O", "point the ship along her course", "O"),
      row("b B", "point the ship against her course", "B"),
      row("j J", "point the ship at your lock, or ahead of a hostile one that moves", "J"),
      row("h H", "match speed with the rock, or with your lock in an encounter", "H"),
      row("y Y", "approach the rock or a locked derelict, or intercept your lock", "Y"),
      row("Tab", "lock the next contact, with Shift the previous one"),
      row("v V", "the next view", "V"),
      row("z Z = - _", "the zoom of the holotank", "Z, =, -"),
      row(", . a A d D", "turn the holotank, or look to the side", ", . or A D"),
    ],
  },
  docking: {
    title: "While she docks",
    rows: [
      row("w W s S a A d D", "slide the ship up, down, left and right", "W S A D"),
      row("ArrowUp ArrowDown ArrowLeft ArrowRight", "turn her nose", "arrows"),
      row("q Q e E", "roll left and right", "Q, E"),
      row("r R f F", "close faster and slower", "R, F"),
      row("x X", "the dampeners on or off", "X"),
      row("Backspace", "break off the docking"),
    ],
  },
  picture: {
    title: "In the picture of a match",
    rows: [
      row("ArrowLeft ArrowRight a d", "turn", "Left, Right, a, d"),
      row("w s", "faster and slower", "w, s"),
      row("x", "all stop"),
      row(", . q e", "look to the side", ", . or q e"),
      row("c", "look ahead"),
      row("Space", "hold the heading"),
      row("v", "the next view"),
      row("+ = - _", "zoom", "+, -"),
      row("t T", "lock the next and the previous contact", "t, T"),
      row("g", "fire a volley"),
      row("! @ # $", "fire one gun. The first press on a neutral or a friendly says what it is, and the second fires", "Shift+1–4"),
      row("f F", "open or hold fire, and the standing fire rule", "f, F"),
      row("l", "the standing lock rule"),
      row("n", "scan the lock"),
      row("m", "the emissions posture"),
      row("b", "the optics"),
      row("z P", "start up", "z, P"),
      row("y N", "answer an order: wilco, or negative", "y, N"),
      row("F1 F2 F3 F4 F5 F6", "open the box with an order: F1 for all, the others for that slot. It sends nothing", "F1–F6"),
      row("Tab", "open the box with a lock on the next hostile"),
      row("p", "ask for the frame again"),
    ],
  },
  replay: {
    title: "In a replay",
    rows: [
      row("Space", "play and pause"),
      row("ArrowLeft ArrowRight", "go back and forward by five seconds, with Shift by one", "Left, Right"),
      row("< >", "slower and faster", "<, >"),
      row("g G", "the unit with the most hits", "g"),
      row("[ ]", "the hit before and the next one", "[, ]"),
      row("w W", "the next wreck and the one before", "w, W"),
      row("r 0 Home", "back to the start", "r, 0, Home"),
      row("End R", "to the end", "End, R"),
      row("Tab", "the next unit, with Shift the one before"),
      row("v V", "the next view", "v"),
      row("z + = Z - _", "zoom in and out", "z, + and Z, -"),
      row("q e c", "look left, right and ahead", "q, e, c"),
    ],
  },
} as const satisfies Record<string, KeyGroup>;

export type KeyGroupId = keyof typeof KEY_HELP;
export const shownKeys = (row: KeyRow): string => row.shows ?? row.keys.map((key) => (key === " " ? "Space" : key)).join(" ");
