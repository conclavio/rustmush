// What the parts around the port windows show, made up in the shapes that the tests of their stores use. The server has
// recorded no sample of these. The people are those of the samples.
import tradeHelpFile from "../../docs/help/trade.md?raw";
import type { Frame } from "../src/lib/fixtures/recordedAnswers";

const tradeHelp = tradeHelpFile.replaceAll("\r", "");

/** The feeds that the game offers, so that every screen has its tab. */
export const PANELS = [
  "port.industry", "port.finance", "port.fleet", "port.operations", "port.network", "port.jobs", "port.trade",
  "port.passage", "port.plan", "party", "home", "atlas.travel", "campaign", "build", "scenes", "intel", "tactics.contacts",
  "comsys", "mail", "tacsim.sheet", "tacsim.vitals", "tacsim.content", "tacsim.marks", "tacsim.quests", "tacsim.avatar",
  "tacsim.roll", "tactics.unit", "sky.chart", "site.map", "body.ground", "mind.market", "mind.holdings", "arena.mind",
  "arena.cockpit", "arena.map", "arena.replay", "space.cockpit", "space.holotank", "space.docking", "legal.actions",
  "llm.dashboard", "worldgen.draft",
];

export const WHO: Frame[] = [
  { name: "Ann", alias: "an", idle_s: 0, conn_s: 5_400, doing: "Loading ore for Ceres", here: true, location: "Exchange Hall" },
  { name: "Bob", idle_s: 45, conn_s: 3_720, doing: "Looking for crew", here: true, location: "Exchange Hall" },
  { name: "Carol", idle_s: 900, conn_s: 86_400, doing: null, here: true, location: "Exchange Hall" },
  { name: "Dee", idle_s: 7_300, conn_s: 12_000, doing: "Away until the evening" },
];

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

const SENT_AT = 1_797_900_000;
export const MAIL: Frame = {
  folder: "inbox",
  folders: [
    { name: "inbox", count: 3, unread: 2 },
    { name: "sent", count: 2, unread: 0 },
    { name: "archive", count: 0, unread: 0 },
  ],
  entries: [
    { index: 1, id: 41, from: { id: "#3", name: "Bob" }, subject: "Your berth runs out on Friday", status: "urgent", sent_at: SENT_AT, reply_to: null },
    { index: 2, id: 44, from: { id: "#4", name: "Carol" }, subject: "Ore", status: "unread", sent_at: SENT_AT - 7_200, reply_to: null },
    { index: 3, id: 47, from: { id: "#3", name: "Bob" }, subject: "Re: Lunch", status: "read", sent_at: SENT_AT - 90_000, reply_to: 2 },
  ],
  quota: { used: 3, max: 300 },
  has_more: false, limit: 50, offset: 0, total: 3,
};

const command = (name: string, usage: string, summary: string, aliases: string[] = []): Frame => ({ name, aliases, switches: [], usage, summary });
export const COMMANDS: Frame = {
  commands: [
    command("look", "look [<thing>]", "See the room or a thing in it.", ["l"]),
    command("+market", "+market/list [<good>]", "Read the exchange and trade on it."),
    command("+ship", "+ship/orders", "What your ship does next."),
    command("+passage", "+passage/list", "People who look for a berth."),
    command("@mail", "@mail [<number>]", "Read your mail."),
  ],
  truncated: false,
};

const dots = (id: string, label: string): Frame => ({ id, label, ty: { kind: "dots", min: 1, max: 5 }, default: 1 });
const words = (id: string, label: string): Frame => ({ id, label, ty: { kind: "text", max_len: 64 }, default: "" });
export const SHEET: Frame = {
  target: "#7",
  revision: 5,
  schema: {
    ruleset: "tacsim",
    version: 1,
    sections: [
      { id: "identity", label: "Identity", layout: "list", fields: [words("name", "Name"), words("callsign", "Callsign"), words("concept", "Concept")] },
      { id: "ratings", label: "Pilot ratings", layout: { grid: { rows: 1, cols: 3 } }, fields: [dots("gunnery", "Gunnery"), dots("piloting", "Piloting"), dots("sensors", "Sensors")] },
    ],
  },
  approved: { state: "approved", approved: true },
  data: { name: "Ann Marchetti", callsign: "RA", concept: "A hauler who counts every gram", gunnery: 3, piloting: 4, sensors: 2 },
};

const channel = (name: string, alias: string, web_hex: string, seq: number, last_read: number): Frame => ({
  name, alias, title: null, gagged: false, color: { ansi: "yellow", web_hex }, seq, last_read, unread: seq - last_read, loud: false, logged: true,
});

const said = (seq: number, id: string, name: string, words: string): Frame => ({
  channel: "Public", seq, actor: { id, name }, title: null, kind: "say", text: [{ text: words }], ts: (SENT_AT + seq * 60) * 1_000,
});
/** The last lines of the channel that the picture of the channels shows. */
export const BACKLOG: Frame = {
  backlog: { channel: "Public", epoch: null, messages: [
    said(10, "#3", "Bob", "Is the lane to Stickney open?"),
    said(11, "#4", "Carol", "Since this morning. Mind the patrol at Kirkwood."),
    said(12, "#3", "Bob", "Thanks."),
  ] },
};

const offer = (id: string, verb: string, label: string, help: string): Frame => ({
  offer: id.repeat(64), subject: { kind: "self_actor" }, parameters: [], targets: { kind: "none" }, required_channels: [], presentation: { verb, label, help },
});
export const ACTIONS: Frame = {
  view: "legal.actions", schema_version: 1, generation: 1, sequence: 1,
  data: [offer("a", "brace", "Brace", "Adopt a stance until your next turn."), offer("b", "yield", "Yield", "Give up the exchange.")],
};

export const ROLL: Frame = { who: "#7", summary: "Ann rolls Piloting: 14 against 12, a success.", outcome: null };

const digest = "0".repeat(64);
export const OTHER_FEEDS: Record<string, Frame> = {
  comsys: { channels: [channel("Public", "pub", "#d1a458", 12, 9), channel("Newbie", "new", "#6bbf8a", 4, 4), channel("Traders", "tr", "#7aa2f7", 7, 7)] },
  "tacsim.vitals": {
    subject: { id: "#7", name: "Ann" },
    revision: 1,
    vitals: [
      { id: "tacsim.body", label: "Body", role: "dominant", value: { kind: "bounded", current: 8, min: 0, max: 10 }, state: "ok" },
      { id: "tacsim.fatigue", label: "Fatigue", role: "pool", value: { kind: "bounded", current: 3, min: 0, max: 10 }, state: "warn" },
    ],
  },
  "tactics.unit": {
    object: { id: "#7", name: "Atlas" },
    schema: `tacsim:unit:atlas@1#${digest}`,
    revision: 3, state: "active", record: null,
    mobility: {
      mode: "ground.biped", switching: null,
      modes: [{ id: "ground.biped", locomotion: "legged", mediums: ["ground"], tags: [], nominal_speed_cms: 640, transition_s: 0 }],
    },
    sections: [
      { id: "center_torso", condition: "ok", state: "crit", facets: [{ id: "rear", cells: ["armor"] }], slots: ["torso_hardpoint"] },
      { id: "left_leg", condition: "damaged", state: "warn", facets: [{ id: "front", cells: ["armor"] }], slots: [] },
    ],
    cells: [
      { addr: "unit/heat", label: "heat", current: 20, min: 0, max: 30, state: "ok" },
      { addr: "section/center_torso/structure", label: "structure", current: 8, min: 0, max: 8, state: "ok" },
      { addr: "facet/center_torso/rear/armor", label: "armor", current: 1, min: 0, max: 6, state: "crit" },
      { addr: "facet/left_leg/front/armor", label: "armor", current: 3, min: 0, max: 6, state: "warn" },
      { addr: "component/gauss/ammo", label: "ammo", current: 9, min: 0, max: 12, state: "ok" },
    ],
    components: [{ id: "gauss", definition: `tacsim:component:gauss@1#${digest}`, install: "slot/center_torso/torso_hardpoint", condition: "ok", state: "ok", asset: false }],
    capabilities: [{ id: "tactics.mobility", source: null }],
    counts: { sections: 2, cells: 5, components: 1, capabilities: 1 },
    truncated: false,
  },
  "llm.dashboard": {
    kill_switch_engaged: false,
    budgets: [
      { scope: "global", input_tokens: 1_200_000, output_tokens: 400_000, cost_usd: 3.1, tokens_cap: 5_000_000, cost_cap: null, tokens_remaining: 3_400_000 },
      { scope: "feature:worldgen_room", input_tokens: 900, output_tokens: 300, cost_usd: 0.22, tokens_cap: 1_000_000, cost_cap: null, tokens_remaining: 998_800 },
    ],
    top_actors: [{ obj: { id: "#7", name: "Ann" }, input_tokens: 900, output_tokens: 300, cost_usd: 0.22 }],
    top_npcs: [],
    daily_series: ["2026-12-20", "2026-12-21"].map((day, at) => ({
      day, feature: "worldgen_room", provider: "openrouter", calls: 2 + at, refusals: at, budget_trips: 0, disabled: 0, errors: 0,
      input_tokens: 400 + 500 * at, output_tokens: 150, cost_usd: 0.1 + 0.1 * at,
    })),
    recent_calls: [{
      ts: SENT_AT, feature: "worldgen_room", provider: "openrouter", model: "example-model", actor: { id: "#7", name: "Ann" }, npc: null,
      input_tokens: 120, output_tokens: 60, cost_usd: 0.01, latency_ms: 1_400, outcome: "ok",
    }],
  },
  "tacsim.quests": quests(),
};

export const DRAFT: Frame = {
  room: "#42", room_name: "The Pawn Shop", builder: "#7", model: "example-model",
  current: { desc: "A small shop." },
  proposed: {
    desc: "Shelves of other people's luck climb to the ceiling. The clerk watches your hands, not your face.",
    short_desc: "A pawn shop that watches back.", details: [], exits: [],
  },
};

/** The tour's second step under way, the first done and the third on offer. */
function quests(): Frame {
  const tour = "tacsim.quests.guided_onboarding/quest";
  const step = (id: string, title: string, checked: boolean): Frame => ({
    id, title, instructions: title, room_entry: "room.c08_chandlery", room_name: "Co-op Chandlery", checked, live_ready: checked, detail_text: null,
  });
  const giver = { giver_id: "#18", giver_name: "Ilse Oduya-Brandt", turn_in_id: "#18", turn_in_name: "Ilse Oduya-Brandt" };
  return {
    schema: 1, room_id: "#110", room_name: "Exchange Hall",
    active: [{
      key: `${tour}.guide_02_provisions_fuel`, title: "Stock the Locker and Tanks", category: "guided", ...giver,
      introduction: "Buy provisions and fuel before you leave the port.", reward_summary: "Guided Tour Step 2/7",
      turn_in_here: false, allow_restart: true, ready_to_finish: false,
      next_step: "Buy at least 5 t of propellant at Ceres Co-op Chandlery", next_instructions: "Open the exchange in the chandlery.",
      next_room_entry: "room.c08_chandlery", next_room_name: "Co-op Chandlery", next_objective_ready: false, can_check_now: true, can_finish_now: false,
      check_cmd: `+quest/check #18=${tour}.guide_02_provisions_fuel`, finish_cmd: `+quest/finish #18=${tour}.guide_02_provisions_fuel`,
      abandon_cmd: `+quest/abandon #18=${tour}.guide_02_provisions_fuel`,
      checkpoints: [step("buy_provisions", "Buy 10 provisions", true), step("buy_propellant", "Buy 5 t of propellant", false)],
    }],
    available: [{
      key: "tacsim.quests.first_steps/quest.ma_connections", title: "Someone at the next table", category: "optional",
      introduction: "Ma Petrossian knows everybody who drinks here. She has a name for you, if you carry a message.",
      reward_summary: "An introduction", giver_id: "#325", giver_name: 'Yusra "Ma" Petrossian', turn_in_id: "#325", turn_in_name: 'Yusra "Ma" Petrossian',
      allow_restart: false, accept_cmd: "+quest/accept #325=1.a", decline_cmd: "+quest/decline #325=1.a",
      checkpoints: [step("carry_note", "Carry the note to the dockmaster", false)],
    }],
    completed: [{
      key: `${tour}.guide_01_coop_enroll`, title: "First Papers at the Registry", category: "guided", giver_name: "Maren Halvorsen",
      turn_in_name: "Ilse Oduya-Brandt", completion: "You have papers.", reward_summary: "Guided Tour Step 1/7", completed_at_utc: SENT_AT,
    }],
  };
}

export const MINDS = ["night watch", "ore runner"];
export const MIND: Frame = {
  status: "read", name: "night watch", revision: null, base: { edit: 3, revision: 1 },
  draft: {
    source: "// Holds the line and falls back when the armor is thin.\nfn think(view, card) {\n    if view.armor < card.retreat_at {\n        return retreat();\n    }\n    hold()\n}\n",
    schema: { sections: [] }, profiles: { Line: {} }, rules: { Line: [] }, presets: {}, declared_class: "II", mind_abi: "test",
  },
  rules_text: { Line: [] }, rules_source: { Line: [] }, diagnostics: [],
};

/** What the log of the main screen holds: a line of each kind that a player sees often. */
export const LOG: { t: string; d: unknown }[] = [
  { t: "narrative", d: { kind: "say", actor: { id: "#3", name: "Bob" }, text: [{ text: "Forty tonnes at Stickney by the weekend. Who is in?" }] } },
  { t: "narrative", d: { kind: "say", actor: { id: "#7", name: "Ann" }, text: [{ text: "I am, if the berth is paid." }] } },
  { t: "narrative", d: { kind: "pose", actor: { id: "#4", name: "Carol" }, text: [{ text: "Carol slides a chit across the counter and taps it twice." }] } },
  { t: "narrative", d: { kind: "emit", text: [{ text: "The quote board flickers. Metals are up two credits." }] } },
  { t: "channel", d: { channel: "Public", epoch: 0, seq: 13, actor: { id: "#9", name: "Dee" }, title: null, kind: "say", text: [{ text: "Is anybody at Ceres tonight?" }], ts: 1_797_967_200_000 } },
  { t: "sys", d: [{ text: "Your purchase of 10 t of metal concentrate has settled. Contract #7." }] },
];
