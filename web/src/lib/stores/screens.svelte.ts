// Screens (interface plan I4, D-I-7, D-I-17, D-I-18, D-I-19): the
// top-level concept of the browser client. The built-ins share their names
// and digits with the TUI (1 scene, 2 sheet, 3 mail, 4 chan, 5 rolls, 7
// actions, 0 cockpit; 8 build and 9 llm are the web's own; 6 intel is the
// TUI's), and a ruleset screen registers by a panel-feed suffix so it
// appears only when the server's manifest carries the feed. One binding
// table per screen, with the same `local` / `prefill` / `run` kinds and the
// same read-only rule for `run` as the TUI (`RUN_ALLOWLIST`, checked by
// `validateScreens`).
//
// 16b cut Q.5 added the tenth digit. `0` is LAST in the strip — the order of
// the digits on a keyboard, and the same order the TUI's tab bar reads — so
// it sorts after 9 rather than before 1, and `activeDef`'s fallback is still
// the scene screen and not the cockpit.

import { COCKPIT_FEED } from "../cockpit";
import { REPLAY_FEED } from "../replay";
import { GLOBAL_KEYS, JUMP_KEYS, RESERVED_EXIT_KEYS } from "../keys";

/** **The market screen's local keys** (17g cut C3c): `b k t a l x f o` open a form
 * over the selected row, `h` flips the holdings section, `]` and `[` page the
 * focused pane. None sends: only Submit inside a form does, and what it sends
 * is one typed `MindRequest::Market` (`GameApp.submitMarket`), never a line. */
export type MarketLocal =
  | "marketBuy"
  | "marketRenew"
  | "marketOffer"
  | "marketAccept"
  | "marketPublish"
  | "marketWithdraw"
  | "marketFork"
  | "marketOrganization"
  | "marketSection"
  | "marketPageNext"
  | "marketPageFirst";

/** What a bound key does (D-I-18). `toggle` flips the active screen's own
 * layout where it has two (interface cut I8, D-I8-4). The four `picture*`
 * actions (16b cut I.2) step, focus and close the replay on screen 0 — client
 * actions over the document the client holds; nothing is sent. */
export type KeyAction =
  | {
      kind: "local";
      action:
        | "refresh"
        | "clear"
        | "who"
        | "toggle"
        | "picturePrev"
        | "pictureNext"
        | "pictureFocus"
        | "pictureClose"
        | "quarryRig"
        | "quarryZoom"
        | "quarryLayer"
        | MarketLocal;
    }
  | { kind: "prefill"; line: string }
  /** **Doc 20 cut SM.9**: open the box with `+tv/<n> <act>` for the quarry's rig (`+tv <act>`
   * with none); nothing is sent. */
  | { kind: "prefillRig"; act: string }
  | { kind: "run"; cmd: string };

export interface KeyBinding {
  key: string;
  label: string;
  action: KeyAction;
}

/** What a screen's gate may read. */
export interface GateInput {
  panels: readonly string[];
  features: readonly string[];
  /** Whether this viewer holds a cockpit seat (16b cut B.3, `T-63`, 16c
   * Q21): `true` from a match's first seated frame until the cleared one, and
   * kept across a full rehydrate (`CockpitStore.seatedOnce`). The cockpit's
   * tab is gated on it, as the TUI's is on `cockpit_seat`. */
  cockpitSeated: boolean;
  /** **Whether a replay is drawn on screen 0** (16b cut I.2): one is open and
   * no seat is held (`GameApp.pictureShown`). The cockpit's tab exists for it
   * too, and its second key table is the active one. */
  pictureOpen: boolean;
  /** **Whether that picture is a LIVE one** (16b cut I.4): the picture's own
   * table then leaves `,` `.` and `x` out — nothing steps a live picture and
   * only the server closes it. Absent reads `false`. */
  pictureLive?: boolean;
}

export interface ScreenDef {
  id: string;
  /** The hotkey digit, shared with the TUI where the screen exists there;
   * `null` for a screen on a letter hotkey (doc 19 cut A.3b, the digitless
   * policy: the ten digits are spent, so a ruleset screen past them is reached
   * by Alt+letter — a letter the active screen does not bind itself). */
  digit: number | null;
  /** The letter hotkey of a digitless screen, `a`-`z`; shared with the TUI. */
  hotkey?: string;
  label: string;
  keys: KeyBinding[];
  /** Whether the room's one-letter exits are keys here (the scene screen). */
  exitsAreKeys: boolean;
  /** Whether the server's manifest allows the screen. */
  gate: (input: GateInput) => boolean;
  /** A `.view` feed this screen renders generically (interface plan I9);
   * `undefined` for a built-in or bespoke screen. */
  viewFeed?: string;
  /** **The second layout's own bindings** (16b cut I.2): the cockpit's replay
   * steps with its own table, drawn and dispatched INSTEAD of `keys` while
   * `GateInput.pictureOpen` — because the cockpit's own keys already fill the
   * TUI's legend at the 120-column floor, and the two clients keep one table.
   * `undefined` on every other screen. */
  altKeys?: KeyBinding[];
}

/**
 * Verbs a bare key may send (D-I-18): every one reads state only.
 *
 * Three were bound first — `look`, `inventory`, `+contacts` — and the rest
 * are reserved for the screens a ruleset declares. Look-back
 * LB-16 took two off it: `@mail <n>` MARKS THE MESSAGE READ (`mush-mail`)
 * and `+orders` writes work orders, so neither belonged on a list whose
 * whole promise is that a bare key mutates nothing. `@mail` was unreachable
 * from the TUI anyway — `screen.rs` refuses any `@` Run outright — which is
 * exactly how a stale entry survives unnoticed on a hand-kept list.
 *
 * This is one of two hand-kept copies (`mush-net-ssh/src/tui/screen.rs` is
 * the other); both are pinned to the committed fixture `run-allowlist.json`
 * beside this file — by a vitest here and a Rust test there — until K8.5's
 * read-only classification can replace the hand-keeping.
 *
 * 16b cut Q.4 added the cockpit's seven, which are the seven of the twelve
 * cockpit verbs that only read: `VIEW`, `CONTACTS`, `STATUS`, `WEAPONSTATUS`,
 * `SCAN`, `RANGE` and `BEARING` all answer off the last frame the arena
 * published and stage no intent. The other five — `STARTUP`, `HEADING`,
 * `SPEED`, `LOCK`, `FIRE` — each stage one, so none of them is here and none
 * of them is a bare key: the cockpit screen only ever PREFILLS them.
 */
export const RUN_ALLOWLIST: readonly string[] = [
  "look",
  "l",
  "who",
  "inventory",
  "i",
  "+sheet",
  "+contacts",
  "+intel",
  "+actions",
  "+scene",
  "+recap",
  "help",
  "view",
  "contacts",
  "status",
  "weaponstatus",
  "scan",
  "range",
  "bearing",
  // Doc 19 cut A.3b: the chart reads the sky and plans nothing.
  "+chart",
  "+chart/map",
  // Doc 20 cut SM.4b: the site map reads the rig's site and plans nothing.
  "+tv/map",
  // Doc 20 cut SM.9: the ground chart reads the Registry's survey, the planner and your own
  // chart. Never `+tv`: its first word would admit `+tv scan go`.
  "+chart/ground",
  // Doc 20 cut SM.10: the Registry's books and your own claims, pure reads. Never `+claim`:
  // its first word would admit `+claim/stake go`.
  "+registry",
  "+claim/list",
  // Doc 20 cut SM.11 (D11): a read of the rig's fill plan. The switch form, never `+tv/plan`,
  // whose first word would admit `+tv/plan C117 go`.
  "+tv/plan/show",
];

const hasPanel = (g: GateInput, p: string): boolean => g.panels.includes(p);
const hasFeature = (g: GateInput, f: string): boolean => g.features.includes(f);
const hasSuffix = (g: GateInput, suffix: string): boolean =>
  g.panels.some((p) => p.endsWith(suffix));

export const BUILTIN_SCREENS: readonly ScreenDef[] = [
  {
    id: "scene",
    digit: 1,
    label: "scene",
    keys: [
      { key: "l", label: "look", action: { kind: "run", cmd: "look" } },
      { key: "i", label: "inventory", action: { kind: "run", cmd: "inventory" } },
      { key: "p", label: "page", action: { kind: "prefill", line: "page " } },
      { key: "r", label: "roll", action: { kind: "prefill", line: "+roll " } },
    ],
    exitsAreKeys: true,
    gate: () => true,
  },
  {
    id: "sheet",
    digit: 2,
    label: "sheet",
    keys: [{ key: "r", label: "refresh", action: { kind: "local", action: "refresh" } }],
    exitsAreKeys: false,
    gate: (g) => hasSuffix(g, ".sheet"),
  },
  {
    id: "mail",
    digit: 3,
    label: "mail",
    keys: [
      { key: "r", label: "refresh", action: { kind: "local", action: "refresh" } },
      { key: "s", label: "send", action: { kind: "prefill", line: "@mail/send " } },
    ],
    exitsAreKeys: false,
    gate: (g) => hasFeature(g, "mail") || hasPanel(g, "mail"),
  },
  {
    id: "channels",
    digit: 4,
    label: "chan",
    keys: [{ key: "r", label: "refresh", action: { kind: "local", action: "refresh" } }],
    exitsAreKeys: false,
    gate: (g) => hasPanel(g, "comsys") || hasFeature(g, "channels"),
  },
  {
    id: "rolls",
    digit: 5,
    label: "rolls",
    keys: [
      { key: "r", label: "roll", action: { kind: "prefill", line: "+roll " } },
      { key: "v", label: "refresh vitals", action: { kind: "local", action: "refresh" } },
    ],
    exitsAreKeys: false,
    gate: (g) => hasSuffix(g, ".roll"),
  },
  {
    id: "actions",
    digit: 7,
    label: "actions",
    keys: [{ key: "r", label: "refresh", action: { kind: "local", action: "refresh" } }],
    exitsAreKeys: false,
    gate: (g) => hasPanel(g, "legal.actions"),
  },
  {
    id: "build",
    digit: 8,
    label: "build",
    keys: [],
    exitsAreKeys: false,
    gate: (g) => hasFeature(g, "worldgen") || hasPanel(g, "worldgen.draft"),
  },
  {
    id: "llm",
    digit: 9,
    label: "llm",
    keys: [{ key: "r", label: "refresh", action: { kind: "local", action: "refresh" } }],
    exitsAreKeys: false,
    gate: (g) => hasPanel(g, "llm.dashboard"),
  },
  // The cockpit (16b cut Q.5; doc 16 §5), LAST in the table and last in the
  // strip, on the tenth digit the TUI gave it. **16b cut B.3** (`T-63`, 16c
  // Q21): gated on the feed AND a seat, as the TUI's tab is — it appears on a
  // match's first seated frame and goes on the cleared one, so a bystander on
  // an arena server has no tab at all rather than one that says a match
  // exists (doc 16 §1), and a pilot who leaves the tank loses it (`activeDef`
  // then falls back to the scene).
  //
  // None of the five ORDERING verbs is here: `STARTUP`, `HEADING`, `SPEED`,
  // `LOCK` and `FIRE` each stage an intent, so each is a prefill and none of
  // them is on `RUN_ALLOWLIST` — a bare key on this screen never fires a gun.
  {
    id: "cockpit",
    digit: 0,
    label: "cockpit",
    keys: [
      { key: "k", label: "lock", action: { kind: "prefill", line: "lock " } },
      { key: "f", label: "fire", action: { kind: "prefill", line: "fire " } },
      { key: "h", label: "heading", action: { kind: "prefill", line: "heading " } },
      { key: "m", label: "speed", action: { kind: "prefill", line: "speed " } },
      // `p`, pull (16b cut B.2, `B-59`): the frame asked for again, and the
      // map too when it has gone dark (`GameApp.localAction`'s cockpit arm).
      // Not `g`, which is the pane-jump key (`JUMP_KEYS`); right after `m`,
      // where the TUI puts it too.
      { key: "p", label: "pull", action: { kind: "local", action: "refresh" } },
      { key: "s", label: "scan a contact", action: { kind: "prefill", line: "scan " } },
      { key: "v", label: "view", action: { kind: "run", cmd: "view" } },
      { key: "c", label: "contacts", action: { kind: "run", cmd: "contacts" } },
      { key: "t", label: "status", action: { kind: "run", cmd: "status" } },
      { key: "w", label: "weapons", action: { kind: "run", cmd: "weaponstatus" } },
      { key: "r", label: "range", action: { kind: "run", cmd: "range" } },
      { key: "b", label: "bearing", action: { kind: "run", cmd: "bearing" } },
      { key: "n", label: "scan the lock", action: { kind: "run", cmd: "scan" } },
    ],
    exitsAreKeys: false,
    // **16b cut I.2**: a seat, OR a replay open on this screen — which only the
    // viewer who typed `SIM REPLAY` is ever pushed, so a bystander still has no
    // tab. The TUI's `screen_available` reads the same.
    gate: (g) =>
      hasPanel(g, COCKPIT_FEED) &&
      (g.cockpitSeated || (g.pictureOpen && hasPanel(g, REPLAY_FEED))),
    // The replay's own table (16b cut I.2), the TUI's five: every one a client
    // action, and `p` the pull — the document again, and the ground while dark.
    altKeys: [
      { key: ",", label: "prev", action: { kind: "local", action: "picturePrev" } },
      { key: ".", label: "next", action: { kind: "local", action: "pictureNext" } },
      { key: "u", label: "focus", action: { kind: "local", action: "pictureFocus" } },
      { key: "x", label: "close", action: { kind: "local", action: "pictureClose" } },
      { key: "p", label: "pull", action: { kind: "local", action: "refresh" } },
    ],
  },
];

/** Where a screen sits in the strip: `0` reads LAST of the digits, as it does
 * on a keyboard and in the TUI's tab bar; a letter screen after every digit,
 * in letter order. */
function stripOrder(def: ScreenDef): number {
  if (def.digit === null) {
    return 11 + (def.hotkey?.charCodeAt(0) ?? 0);
  }
  return def.digit === 0 ? 10 : def.digit;
}

/**
 * **The sky chart** (doc 19 cut A.3b; doc 19 §5): the `sky.chart` panel drawn
 * as a picture with its tables beside it, on the letter hotkey `c` — the ten
 * digits are spent (the unit screen took the last free one), so this is the
 * first digitless screen, reached by Alt+c from any screen that does not bind
 * `c` itself (the cockpit's `c` is its contacts). Registered by `GameApp` once,
 * on a hello whose manifest carries a `.chart` feed. `r` asks for the frame
 * again, `w` prefills the window verb, `m` prints the flat map in the
 * scrollback — every Run is on the allowlist.
 */
export const CHART_SCREEN: FeedScreen = {
  suffix: ".chart",
  def: {
    id: "chart",
    digit: null,
    hotkey: "c",
    label: "chart",
    keys: [
      { key: "r", label: "refresh", action: { kind: "local", action: "refresh" } },
      { key: "w", label: "window", action: { kind: "prefill", line: "+chart " } },
      { key: "m", label: "flat map", action: { kind: "run", cmd: "+chart/map" } },
    ],
    exitsAreKeys: false,
    // A FeedScreen's own gate is never consulted (`available` filters by
    // suffix alone); the manifest feed IS the gate.
    gate: () => true,
  },
};

/**
 * **The quarry** (doc 20 cut SM.9; §10, D-20-13): the hull's rigs, the site map or the body's
 * ground chart, the viewer's own readings and the log, on the letter hotkey `q` — the TUI's
 * eight keys, same keys, labels and order: `s` `d` `x` `m` prefill `+tv/<n> scan`, `drive `,
 * `sound`, `mine` (nothing is sent until the pilot adds `go`), `t` picks the next rig (the
 * digits are global keys), `z` steps drive → site → ground, `l` the ore family, `r` asks again.
 * Registered by `GameApp` once, on a hello whose manifest carries `site.map`.
 */
export const QUARRY_SCREEN: FeedScreen = {
  suffix: "site.map",
  def: {
    id: "quarry",
    digit: null,
    hotkey: "q",
    label: "quarry",
    keys: [
      { key: "s", label: "scan", action: { kind: "prefillRig", act: "scan" } },
      { key: "d", label: "drive", action: { kind: "prefillRig", act: "drive " } },
      { key: "x", label: "sound", action: { kind: "prefillRig", act: "sound" } },
      { key: "m", label: "mine", action: { kind: "prefillRig", act: "mine" } },
      { key: "t", label: "rig", action: { kind: "local", action: "quarryRig" } },
      { key: "z", label: "zoom", action: { kind: "local", action: "quarryZoom" } },
      { key: "l", label: "layer", action: { kind: "local", action: "quarryLayer" } },
      { key: "r", label: "refresh", action: { kind: "local", action: "refresh" } },
    ],
    exitsAreKeys: false,
    // A FeedScreen's own gate is never consulted (`available` filters by
    // suffix alone); the manifest feed IS the gate.
    gate: () => true,
  },
};

/**
 * **The mind market** (17g cut C3c; the C3 plan §2.5), the third letter-hotkey screen, on `m` —
 * the TUI's `MARKET_SCREEN` (`mush-net-ssh/src/tui/screen.rs`, 17g cut C3b) and its twelve keys,
 * same keys, labels and order: `b` buy, `k` renew, `t` offer, `a` accept, `l` publish, `x`
 * withdraw, `f` fork, `o` organization and `h` section are the market's own local actions, `r` asks the two pages again,
 * `]` and `[` page the focused pane. **No `run` and no `prefill`**: a bare key opens a form or
 * moves a page and sends nothing; only Submit inside a form sends, one typed
 * `MindRequest::Market` (`GameApp.submitMarket`). Registered by `GameApp` once, on a hello whose
 * manifest carries `mind.market` (17g C3a puts it in every launch format's). `m` stays the
 * chart's, the quarry's and the cockpit's own key on those screens; Alt+m reaches the market
 * from any screen that does not bind `m`.
 */
export const MARKET_SCREEN: FeedScreen = {
  suffix: "mind.market",
  def: {
    id: "market",
    digit: null,
    hotkey: "m",
    label: "market",
    keys: [
      { key: "b", label: "buy", action: { kind: "local", action: "marketBuy" } },
      { key: "k", label: "renew", action: { kind: "local", action: "marketRenew" } },
      { key: "t", label: "offer", action: { kind: "local", action: "marketOffer" } },
      { key: "a", label: "accept", action: { kind: "local", action: "marketAccept" } },
      { key: "l", label: "publish", action: { kind: "local", action: "marketPublish" } },
      { key: "x", label: "withdraw", action: { kind: "local", action: "marketWithdraw" } },
      { key: "f", label: "fork", action: { kind: "local", action: "marketFork" } },
      { key: "o", label: "organization", action: { kind: "local", action: "marketOrganization" } },
      { key: "h", label: "section", action: { kind: "local", action: "marketSection" } },
      { key: "r", label: "refresh", action: { kind: "local", action: "refresh" } },
      { key: "]", label: "next page", action: { kind: "local", action: "marketPageNext" } },
      { key: "[", label: "first page", action: { kind: "local", action: "marketPageFirst" } },
    ],
    exitsAreKeys: false,
    // A FeedScreen's own gate is never consulted (`available` filters by
    // suffix alone); the manifest feed IS the gate.
    gate: () => true,
  },
};

/** A ruleset screen: present only when a manifest feed ends with `suffix`. */
export interface FeedScreen {
  suffix: string;
  def: ScreenDef;
}

/**
 * The tactical unit screen (interface cut I8, D-I8-4): ONE screen on the
 * one free web digit, hosting both layouts — `t` flips damage/unit, where
 * the TUI has room for two screens (8 and 9). Registered by `GameApp`
 * exactly once, on a hello whose manifest carries a `.unit` feed.
 *
 * `@unit/damage` is staff-gated and mutating, so it is a Prefill and never
 * a Run — `validateScreens` would refuse the whole screen otherwise
 * (D-I-18). `+contacts` is already on `RUN_ALLOWLIST`.
 *
 * The cost of taking digit 6 here is recorded: on a server that publishes
 * both a `.unit` feed and a `.view` feed, `registerViewScreen` will be
 * refused with "no free hotkey digit". It is deterministic rather than
 * racy — this screen registers synchronously in the hello pass, before any
 * `.view` keyframe can arrive — and the follow-up is a digitless-screen
 * policy, not a re-shuffle of the built-in digits.
 */
export const UNIT_SCREEN: FeedScreen = {
  suffix: ".unit",
  def: {
    id: "unit",
    digit: 6,
    label: "unit",
    keys: [
      { key: "r", label: "refresh", action: { kind: "local", action: "refresh" } },
      { key: "t", label: "damage / unit", action: { kind: "local", action: "toggle" } },
      { key: "c", label: "contacts", action: { kind: "run", cmd: "+contacts" } },
      { key: "d", label: "damage cmd", action: { kind: "prefill", line: "@unit/damage " } },
    ],
    exitsAreKeys: false,
    // A FeedScreen's own gate is never consulted (`available` filters by
    // suffix alone); the manifest feed IS the gate.
    gate: () => true,
  },
};

/**
 * The binding-table probe (D-I-18, D-I-19): every `run` verb is on the
 * read-only list, no screen rebinds a global or jump key, the screen that
 * gives exits keys never binds a reserved exit letter, digits and ids are
 * unique. Returns the first violation, or `null`.
 */
export function validateScreens(defs: readonly ScreenDef[]): string | null {
  const ids = new Set<string>();
  const digits = new Set<number>();
  const hotkeys = new Set<string>();
  for (const s of defs) {
    if (ids.has(s.id)) {
      return `screen ${s.id} declared twice`;
    }
    ids.add(s.id);
    if (s.digit === null) {
      // Doc 19 cut A.3b: a digitless screen has one letter hotkey, never a
      // global or jump key, and no two screens share one.
      const k = s.hotkey ?? "";
      if (!/^[a-z]$/.test(k)) {
        return `screen ${s.id}: no digit and no letter hotkey`;
      }
      if (GLOBAL_KEYS.has(k) || JUMP_KEYS.has(k)) {
        return `screen ${s.id}: hotkey ${k} is a global key`;
      }
      if (hotkeys.has(k)) {
        return `screen ${s.id}: hotkey ${k} used twice`;
      }
      hotkeys.add(k);
    } else {
      // 16b cut Q.5 opened the range to the tenth digit the cockpit takes; a
      // ruleset screen still gets one of 1-9, because `freeDigit` hands out
      // nothing else.
      if (!Number.isInteger(s.digit) || s.digit < 0 || s.digit > 9) {
        return `screen ${s.id}: digit ${s.digit} is not 0-9`;
      }
      if (digits.has(s.digit)) {
        return `screen ${s.id}: digit ${s.digit} used twice`;
      }
      digits.add(s.digit);
      if (s.hotkey !== undefined) {
        return `screen ${s.id}: a digit and a hotkey both`;
      }
    }
    // Both tables (16b cut I.2), each held to every rule on its own.
    for (const table of [s.keys, s.altKeys ?? []]) {
      const err = validateTable(s, table);
      if (err !== null) {
        return err;
      }
    }
  }
  return null;
}

/** One binding table of `s` against the probe's key rules. */
function validateTable(s: ScreenDef, table: readonly KeyBinding[]): string | null {
  const keys = new Set<string>();
  for (const b of table) {
    if (GLOBAL_KEYS.has(b.key) || JUMP_KEYS.has(b.key)) {
      return `screen ${s.id}: ${b.key} rebinds a global key`;
    }
    if (s.exitsAreKeys && RESERVED_EXIT_KEYS.includes(b.key)) {
      return `screen ${s.id}: ${b.key} is reserved for exits`;
    }
    if (keys.has(b.key)) {
      return `screen ${s.id}: ${b.key} bound twice`;
    }
    keys.add(b.key);
    if (b.action.kind === "run") {
      const verb = b.action.cmd.split(/\s+/)[0] ?? "";
      // 16b cut I.2: `sim` is never a bare key, whatever the list says.
      if (verb.toLowerCase() === "sim") {
        return `screen ${s.id}: ${b.key} runs ${b.action.cmd}; sim is never a bare key`;
      }
      if (!RUN_ALLOWLIST.some((a) => a.toLowerCase() === verb.toLowerCase())) {
        return `screen ${s.id}: ${b.key} runs ${b.action.cmd}, not a read-only verb`;
      }
    }
  }
  return null;
}

export class ScreensStore {
  active = $state("scene");
  feedScreens = $state<FeedScreen[]>([]);
  /** The room's one-letter exit keys (the scene screen). */
  exits = $state<Map<string, string>>(new Map());
  /** Input mode: the composer (or another field) has focus (D-I-17). */
  inputFocused = $state(false);
  paletteOpen = $state(false);
  helpOpen = $state(false);

  /** The lowest hotkey digit 1-9 not used by a built-in or a registered
   * feed screen; `null` when all nine are taken (interface plan I9). */
  freeDigit(): number | null {
    const used = new Set<number>(
      [...BUILTIN_SCREENS.map((s) => s.digit), ...this.feedScreens.map((f) => f.def.digit)].filter(
        (d): d is number => d !== null,
      ),
    );
    for (let d = 1; d <= 9; d++) {
      if (!used.has(d)) {
        return d;
      }
    }
    return null;
  }

  /** Register a generic-view screen for a `.view` feed (interface plan I9),
   * idempotently, taking the next free digit. Returns `null` on success, a
   * reason when refused (already present, no free digit, or the probe). No
   * bespoke code: the schema in the feed drives the render. */
  registerViewScreen(feed: string): string | null {
    if (this.feedScreens.some((f) => f.def.viewFeed === feed)) {
      return null;
    }
    const digit = this.freeDigit();
    if (digit === null) {
      return "no free hotkey digit for a view screen";
    }
    const label = feed.replace(/\.view$/, "").slice(0, 10);
    const def: ScreenDef = {
      id: `view:${feed}`,
      digit,
      label,
      keys: [{ key: "r", label: "refresh", action: { kind: "local", action: "refresh" } }],
      exitsAreKeys: false,
      gate: (g) => g.panels.includes(feed),
      viewFeed: feed,
    };
    return this.registerFeedScreen({ suffix: feed, def });
  }

  /** Register a ruleset screen (I6, I8); refused when it fails the probe. */
  registerFeedScreen(fs: FeedScreen): string | null {
    const all = [...BUILTIN_SCREENS, ...this.feedScreens.map((f) => f.def), fs.def];
    const err = validateScreens(all);
    if (err !== null) {
      return err;
    }
    this.feedScreens = [...this.feedScreens, fs];
    return null;
  }

  /** The screens the manifest allows, in digit order. */
  available(gate: GateInput): ScreenDef[] {
    const feedDefs = this.feedScreens
      .filter((f) => gate.panels.some((p) => p.endsWith(f.suffix)))
      .map((f) => f.def);
    return [...BUILTIN_SCREENS.filter((s) => s.gate(gate)), ...feedDefs].sort(
      (a, b) => stripOrder(a) - stripOrder(b),
    );
  }

  /** The active screen's definition (the scene screen when the active one
   * is no longer available). */
  activeDef(gate: GateInput): ScreenDef {
    const avail = this.available(gate);
    return avail.find((s) => s.id === this.active) ?? avail[0] ?? BUILTIN_SCREENS[0]!;
  }

  /** Switch by id; `false` when the screen is not available. */
  switchTo(id: string, gate: GateInput): boolean {
    if (!this.available(gate).some((s) => s.id === id)) {
      return false;
    }
    this.active = id;
    this.helpOpen = false;
    return true;
  }

  /** Switch by hotkey digit; `false` when no available screen has it. */
  switchDigit(digit: number, gate: GateInput): boolean {
    const def = this.available(gate).find((s) => s.digit === digit);
    return def ? this.switchTo(def.id, gate) : false;
  }

  /** Switch by letter hotkey (doc 19 cut A.3b, Alt+letter); `false` when no
   * available screen has it. */
  switchHotkey(key: string, gate: GateInput): boolean {
    const def = this.available(gate).find((s) => s.digit === null && s.hotkey === key);
    return def ? this.switchTo(def.id, gate) : false;
  }

  /** **The active screen's binding table** (16b cut I.2): the second table
   * while the replay is drawn on screen 0, the screen's own otherwise — what
   * the legend and the help print and the key model dispatches. */
  activeKeys(gate: GateInput): KeyBinding[] {
    const def = this.activeDef(gate);
    if (def.altKeys !== undefined && gate.pictureOpen) {
      // 16b cut I.4: a live picture's table is `u` and `p` alone.
      return gate.pictureLive === true
        ? def.altKeys.filter((b) => ![",", ".", "x"].includes(b.key))
        : def.altKeys;
    }
    return def.keys;
  }

  /** The active screen's binding keys, for the key model. */
  bindingKeys(gate: GateInput): Set<string> {
    return new Set(this.activeKeys(gate).map((b) => b.key));
  }

  /** The active screen's binding for `key`. */
  binding(key: string, gate: GateInput): KeyBinding | null {
    return this.activeKeys(gate).find((b) => b.key === key) ?? null;
  }

  /** The exit keys the key model should honour on the active screen. */
  exitKeysFor(gate: GateInput): ReadonlyMap<string, string> {
    return this.activeDef(gate).exitsAreKeys ? this.exits : new Map();
  }

  clear(): void {
    this.active = "scene";
    this.exits = new Map();
    this.paletteOpen = false;
    this.helpOpen = false;
  }

  /**
   * Drop every registered feed screen (LB-2) — a SEPARATE seam from
   * `clear()`, and only the full game-state reset calls it.
   *
   * `clear()` deliberately keeps them: a second hello on the same character
   * re-hydrates the same manifest, and `registerFeedScreen` has no
   * idempotency of its own, so a screen dropped there would be refused with
   * "screen unit declared twice" on every re-hello.
   *
   * A character switch is the opposite case. The screens belong to the OLD
   * server's manifest: a `foo.view` screen that took digit 6 on server A
   * survives into a tactics server, where `registerFeedScreen(UNIT_SCREEN)`
   * is then refused with "digit 6 used twice" and the unit screen simply
   * never appears.
   */
  clearFeedScreens(): void {
    this.feedScreens = [];
  }
}
