// The quarry on the web (doc 20 cut SM.9; §10, D-20-13): the wire types of the `site.map` and
// `body.ground` panels, their decoders, and the pure helpers `QuarryScreen.svelte` paints from —
// the rig prefills, the view/layer/rig steps (the TUI's own rules), a clicked cell's site cell,
// a site's point on the 2:1 body picture, the leg rule that places a moving rig, and one colour
// per glyph.
//
// One protocol, three renderers (D-20-13): both frames are GRID frames (`schema.shape ==
// "grid"`, row 0 the south edge) read through the generic grid decoder (`parseMapFrame` /
// `expandRows`), with a `site` or `ground` vector block beside the grid. **No helper here
// computes a glyph**: every glyph is the frame's; a colour or a shape for a glyph is rendering.
// The one thing a client computes is where along a frozen leg the viewer's own rig stands now
// (the lead's 0z ruling 1) — `legPosition`, the server's `leg_position` rule, pinned to the
// same expectations — and the glyph it restores behind a moving rig is the frame's own
// (`site.under`).
//
// Everything is pure and DOM-free, so vitest pins it. The payloads are `serde_json::Value`
// on the server — outside ts-rs — so these types are hand-written and the decoders are
// tolerant of a missing key and of an unknown one.

import { expandRows, parseMapFrame } from "./stores/map.svelte";
import type { AtlasMapFrame, JsonValue } from "./proto";
import { canRenew, type ClaimFacts } from "./tacsim/fieldDesk";
import { type DrillAsk, type DrillFind, echoColor, type EchoHint, type EchoStrength, type HopperGood, readAsk, readContents, readFind, readHint } from "./tacsim/lode";
import { readDoing, type RigDoing } from "./tacsim/rigDoing";
import { type PlaceAbout, placeAbout } from "./tacsim/placeAbout";
import { formatRealTransitDuration } from "./tacsim/trade";

/** The site map feed (`tacsim::port::site_map::SITE_MAP_FEED`). */
export const SITE_MAP_FEED = "site.map";
/** The ground chart feed (`tacsim::port::ground_chart::BODY_GROUND_FEED`). */
export const BODY_GROUND_FEED = "body.ground";
/** The pushed status feed (`tacsim::port::site_map::TV_STATUS_FEED`): the cue to re-pull. */
export const TV_STATUS_FEED = "tv.status";

/** The quarry's three views (`z` steps drive → site → ground → drive). */
export type QuarryMode = "drive" | "site" | "ground";

/** One waypoint of a frozen leg, site centimetres and seconds from its start. */
export interface Waypoint {
  x_cm: number;
  y_cm: number;
  at_s: number;
}

/** One of the viewer's readings rows. */
export interface SiteReading {
  text: string;
  cell: [number, number];
  m: number;
  dir: string;
  /** The pocket address or field name the row reads (a drive target). */
  target: string;
  /** The row's words, as the readings line joins them. */
  line: string;
  /** The ore, by the word that the `family` parameter takes. */
  family: string | null;
  /** The best that the reading can be, and the worst: a field can read two words. */
  grade: string | null;
  grade_low: string | null;
  /** How a pocket sounds at a site with echoes. Such a reading has no grade. */
  hint: EchoHint | null;
}

/** A rig's run, from its operator's own projection (never its truth). */
export interface SiteRun {
  addr: string;
  ore: string;
  k: number;
  cycles: number;
  due_ic: number;
  stop: boolean;
  blind: boolean;
  text: string;
}

/** A rig's fill plan as its author's frame carries it (doc 20 cut SM.11): step words and hours only. */
export interface SitePlan {
  no: number;
  /** `live`, `parking` or `ended`. */
  state: string;
  step: number;
  steps: number;
  /** Up to four step words from the cursor. */
  next: string[];
  deadline_ic: number;
  end: string | null;
  /** The plan's line under the rig. */
  text: string;
}

/** One of the viewer's rigs. */
export interface SiteRig {
  slot: number;
  mark: string;
  cell: [number, number] | null;
  charge_pct: number | null;
  hopper: string;
  /** Null when the hopper does not read. */
  hopper_kg: number | null;
  hopper_capacity_kg: number | null;
  doing: RigDoing | null;
  leg: { started_ic: number; waypoints: Waypoint[] } | null;
  /** The rig's line exactly as `+tv/map` prints it. */
  line: string;
  run: SiteRun | null;
  /** The queued unload's line, when one is queued. */
  queued: string | null;
  /** The rig's fill plan, on its author's frame only (doc 20 cut SM.11). */
  plan: SitePlan | null;
  /** The mix in the hopper and its worth, at a site with echoes. */
  contents: HopperGood[] | null;
  hopper_worth_cr: number | null;
  ask: DrillAsk | null;
  find: DrillFind | null;
}

/** The `site` vector block. */
export interface SiteBlock {
  /** A sounding here gives echoes, and a rig takes one core at a time. A plan digs plain ore. */
  echoes: boolean;
  view: string;
  site: string;
  family: string;
  family_word: string;
  families: string[];
  readings: SiteReading[];
  rigs: SiteRig[];
  hold: { room_t: number; line: string } | null;
  lines: string[];
  print: string[];
  addressed: number | null;
  grid: { x0: number; y0: number; span: number; cell_cm: number } | null;
  marks: {
    letters: [number, number, string][];
    hull: [number, number] | null;
    slots: [number, number, number][];
  };
  under: [number, number, string][];
  clock: { now_ic: number; rate: number } | null;
  log: { at_ic: number; text: string }[];
  /** The no-readings sentence whole (`MAP_NO_READINGS`), `null` with readings in view. */
  no_readings: string | null;
  /** The other-rigs sentence whole and unwrapped, `null` with none in view (`lines` holds it
   * wrapped for line mode). */
  other_rigs: string | null;
  /** Doc 32 cut CF.4: the presence sentence whole (`Presence: …`), `null` with no other flight
   * on the site — the flights beyond sight, which `other_rigs` does not name. */
  presence_line: string | null;
}

/** A decoded `site.map` frame: the grid, and the block (`null` on a reason frame). */
export interface SiteFrame {
  grid: AtlasMapFrame;
  site: SiteBlock | null;
}

/** One site of the ground chart. */
export interface GroundSite {
  letter: string;
  site: string;
  entry: string;
  venue: string;
  cell: [number, number];
  drawn: boolean;
  lat_mdeg: number;
  lon_mdeg: number;
  survey: string | null;
  tenure: string;
  passage: string | null;
  here: boolean;
  best: string | null;
  dark: boolean;
  /** The list's own sentence for the viewer's readings there (none, barren, dark or the best):
   * what a screen shows, never words of its own. */
  best_line: string;
  /** Null when no passage is planned. */
  passage_ic_secs: number | null;
  passage_burn_t: number | null;
  /** The fuel that must be aboard for it, with the way home and what is kept for maneuvers, when her tank is short of it. */
  passage_tank_needed_t: number | null;
  /** The ore and the grades of the viewer's best reading, or null when they have none. */
  best_family: string | null;
  best_grade: string | null;
  best_grade_low: string | null;
  /** How many blocks stand open, and how many are commons that nobody claims. */
  open_block_count: number | null;
  commons_block_count: number | null;
  about: PlaceAbout | null;
}

/** One port of the ground chart. */
export interface GroundPort {
  glyph: string;
  port: string;
  cell: [number, number];
  drawn: boolean;
  lat_mdeg: number;
  lon_mdeg: number;
}

/** The `ground` vector block. */
export interface GroundBlock {
  body: string;
  name: string;
  family: string;
  family_word: string;
  families: string[];
  ports: GroundPort[];
  sites: GroundSite[];
  also: string[];
  footer: string;
  lines: string[];
  print: string[];
}

/** A decoded `body.ground` frame: the grid, and the block (`null` on a reason frame). */
export interface GroundFrame {
  grid: AtlasMapFrame;
  ground: GroundBlock | null;
}

type Obj = Record<string, unknown>;

function isObj(v: unknown): v is Obj {
  return typeof v === "object" && v !== null && !Array.isArray(v);
}

function str(v: unknown, fallback = ""): string {
  return typeof v === "string" ? v : fallback;
}

function num(v: unknown, fallback = 0): number {
  return typeof v === "number" && Number.isFinite(v) ? v : fallback;
}

function numOrNull(v: unknown): number | null {
  return typeof v === "number" && Number.isFinite(v) ? v : null;
}

const strOrNull = (v: unknown): string | null => (typeof v === "string" ? v : null);

function strs(v: unknown): string[] {
  return Array.isArray(v) ? v.filter((s): s is string => typeof s === "string") : [];
}

function pair(v: unknown): [number, number] | null {
  return Array.isArray(v) && typeof v[0] === "number" && typeof v[1] === "number" ? [v[0], v[1]] : null;
}

function triples<T>(v: unknown, third: (x: unknown) => T | null): [number, number, T][] {
  if (!Array.isArray(v)) {
    return [];
  }
  const out: [number, number, T][] = [];
  for (const e of v) {
    if (Array.isArray(e) && typeof e[0] === "number" && typeof e[1] === "number") {
      const t = third(e[2]);
      if (t !== null) {
        out.push([e[0], e[1], t]);
      }
    }
  }
  return out;
}

function waypoints(v: unknown): Waypoint[] {
  return Array.isArray(v)
    ? v.filter(isObj).map((w) => ({ x_cm: num(w.x_cm), y_cm: num(w.y_cm), at_s: num(w.at_s) }))
    : [];
}

function rig(v: unknown): SiteRig | null {
  if (!isObj(v) || typeof v.slot !== "number") {
    return null;
  }
  const run = isObj(v.run)
    ? {
        addr: str(v.run.addr),
        ore: str(v.run.ore),
        k: num(v.run.k),
        cycles: num(v.run.cycles),
        due_ic: num(v.run.due_ic),
        stop: v.run.stop === true,
        blind: v.run.blind === true,
        text: str(v.run.text),
      }
    : null;
  return {
    slot: v.slot,
    mark: str(v.mark),
    cell: pair(v.cell),
    charge_pct: numOrNull(v.charge_pct),
    hopper: str(v.hopper),
    hopper_kg: numOrNull(v.hopper_kg),
    hopper_capacity_kg: numOrNull(v.hopper_capacity_kg),
    doing: readDoing(v),
    leg: isObj(v.leg) ? { started_ic: num(v.leg.started_ic), waypoints: waypoints(v.leg.waypoints) } : null,
    line: str(v.line),
    run,
    queued: typeof v.queued === "string" ? v.queued : null,
    plan: isObj(v.plan)
      ? {
          no: num(v.plan.no),
          state: str(v.plan.state),
          step: num(v.plan.step),
          steps: num(v.plan.steps),
          next: strs(v.plan.next),
          deadline_ic: num(v.plan.deadline_ic),
          end: typeof v.plan.end === "string" ? v.plan.end : null,
          text: str(v.plan.text),
        }
      : null,
    contents: readContents(v.contents),
    hopper_worth_cr: numOrNull(v.hopper_worth_cr),
    ask: readAsk(v.ask),
    find: readFind(v.find),
  };
}

/** **Decode a `site.map` frame** (every SM.9 key optional): `null` when it is no grid frame. */
export function parseSiteFrame(raw: unknown): SiteFrame | null {
  const grid = parseMapFrame(raw);
  if (!grid || !isObj(raw)) {
    return null;
  }
  const s = raw.site;
  if (!isObj(s) || grid.width === 0) {
    return { grid, site: null };
  }
  const readings: SiteReading[] = Array.isArray(s.readings)
    ? s.readings.filter(isObj).map((r) => ({
        text: str(r.text),
        cell: pair(r.cell) ?? [0, 0],
        m: num(r.m),
        dir: str(r.dir),
        target: str(r.target),
        line: str(r.line, str(r.text)),
        family: strOrNull(r.family),
        grade: strOrNull(r.grade),
        grade_low: strOrNull(r.grade_low),
        hint: readHint(r.hint),
      }))
    : [];
  const marks = isObj(s.marks) ? s.marks : {};
  return {
    grid,
    site: {
      echoes: s.echoes === true,
      view: str(s.view),
      site: str(s.site),
      family: str(s.family),
      family_word: str(s.family_word),
      families: strs(s.families),
      readings,
      rigs: Array.isArray(s.rigs) ? s.rigs.map(rig).filter((r): r is SiteRig => r !== null) : [],
      hold: isObj(s.hold) ? { room_t: num(s.hold.room_t), line: str(s.hold.line) } : null,
      lines: strs(s.lines),
      print: strs(s.print),
      addressed: numOrNull(s.addressed),
      grid: isObj(s.grid)
        ? {
            x0: num(s.grid.x0),
            y0: num(s.grid.y0),
            span: num(s.grid.span, 1) || 1,
            cell_cm: num(s.grid.cell_cm, 1000) || 1000,
          }
        : null,
      marks: {
        letters: triples(marks.letters, (x) => (typeof x === "string" ? x : null)),
        hull: pair(marks.hull),
        slots: triples(marks.slots, (x) => (typeof x === "number" ? x : null)),
      },
      under: triples(s.under, (x) => (typeof x === "string" ? x : null)),
      clock: isObj(s.clock) ? { now_ic: num(s.clock.now_ic), rate: num(s.clock.rate) } : null,
      log: Array.isArray(s.log)
        ? s.log.filter(isObj).map((l) => ({ at_ic: num(l.at_ic), text: str(l.text) }))
        : [],
      no_readings: typeof s.no_readings === "string" ? s.no_readings : null,
      other_rigs: typeof s.other_rigs === "string" ? s.other_rigs : null,
      presence_line: typeof s.presence_line === "string" ? s.presence_line : null,
    },
  };
}

/** **Decode a `body.ground` frame** (every key optional): `null` when it is no grid frame. */
export function parseGroundFrame(raw: unknown): GroundFrame | null {
  const grid = parseMapFrame(raw);
  if (!grid || !isObj(raw)) {
    return null;
  }
  const g = raw.ground;
  if (!isObj(g) || grid.width === 0) {
    return { grid, ground: null };
  }
  const sites: GroundSite[] = Array.isArray(g.sites)
    ? g.sites.filter(isObj).map((s) => ({
        letter: str(s.letter),
        site: str(s.site),
        entry: str(s.entry),
        venue: str(s.venue),
        cell: pair(s.cell) ?? [0, 0],
        drawn: s.drawn === true,
        lat_mdeg: num(s.lat_mdeg),
        lon_mdeg: num(s.lon_mdeg),
        survey: typeof s.survey === "string" ? s.survey : null,
        tenure: str(s.tenure),
        passage: typeof s.passage === "string" ? s.passage : null,
        here: s.here === true,
        best: typeof s.best === "string" ? s.best : null,
        dark: s.dark === true,
        best_line: str(s.best_line),
        passage_ic_secs: numOrNull(s.passage_ic_secs),
        passage_burn_t: numOrNull(s.passage_burn_t),
        passage_tank_needed_t: numOrNull(s.passage_tank_needed_t),
        best_family: strOrNull(s.best_family),
        best_grade: strOrNull(s.best_grade),
        best_grade_low: strOrNull(s.best_grade_low),
        open_block_count: numOrNull(s.open_block_count),
        commons_block_count: numOrNull(s.commons_block_count),
        about: placeAbout(s.about),
      }))
    : [];
  const ports: GroundPort[] = Array.isArray(g.ports)
    ? g.ports.filter(isObj).map((p) => ({
        glyph: str(p.glyph),
        port: str(p.port),
        cell: pair(p.cell) ?? [0, 0],
        drawn: p.drawn === true,
        lat_mdeg: num(p.lat_mdeg),
        lon_mdeg: num(p.lon_mdeg),
      }))
    : [];
  return {
    grid,
    ground: {
      body: str(g.body),
      name: str(g.name),
      family: str(g.family),
      family_word: str(g.family_word),
      families: strs(g.families),
      ports,
      sites,
      also: strs(g.also),
      footer: str(g.footer),
      lines: strs(g.lines),
      print: strs(g.print),
    },
  };
}

/** **The act's line for a rig** (lead ruling 6: prefill, never submit): `+tv/<n> <act>`, or
 * `+tv <act>` with no rig. */
export function rigPrefill(slot: number | null, act: string): string {
  return slot === null ? `+tv ${act}` : `+tv/${slot} ${act}`;
}

/**
 * The order to drill that a button gives. At a site with echoes it names the ore that the tracked quest wants, when the
 * pocket under the rig has it, and else takes the core that the drill asks about. The next core of that same ore is the one
 * that the drill asks about.
 */
export function drillOrder(site: SiteBlock | null, slot: number | null, wants: string | null): string {
  const rig = site?.echoes ? site.rigs.find((r) => r.slot === slot) : undefined;
  const at = rig?.cell;
  // A rig works a pocket from one cell away.
  const near = (r: SiteReading): boolean =>
    at !== null && at !== undefined && r.hint !== null && Math.max(Math.abs(r.cell[0] - at[0]), Math.abs(r.cell[1] - at[1])) <= 1;
  const yes = rig?.ask?.yes;
  if (wants && !yes?.includes(` mine ${wants} at=`) && site?.readings.some((r) => r.family === wants && near(r))) return rigPrefill(slot, `mine ${wants} go`);
  return yes ?? rigPrefill(slot, "mine go");
}

/** The ore that a mining quest still asks for. */
export const oreWanted = (quest: { hasMineStep: boolean; mineDone: boolean; recommendedFamily: string } | null): string | null =>
  quest?.hasMineStep && !quest.mineDone ? quest.recommendedFamily : null;

/** The entry after `current` in `items`, wrapping; the first when `current` is absent. */
function nextIn<T>(items: readonly T[], current: T | null): T | null {
  if (items.length === 0) {
    return null;
  }
  const at = current === null ? -1 : items.indexOf(current);
  return at < 0 ? (items[0] ?? null) : (items[(at + 1) % items.length] ?? null);
}

/** **`t`**: the next rig of the frame's, in slot order, wrapping. */
export function nextRig(slots: readonly number[], current: number | null): number | null {
  return nextIn([...slots].sort((a, b) => a - b), current);
}

/** **`l`**: the family after the one shown, in the frame's `families`, wrapping. */
export function nextFamily(words: readonly string[], shown: string | null): string | null {
  return nextIn(words, shown);
}

/** **`z`**: drive → site → ground → drive. */
export function nextMode(mode: QuarryMode): QuarryMode {
  return mode === "drive" ? "site" : mode === "site" ? "ground" : "drive";
}

/** **`site.map`'s parameters** for a view, a rig and a family (the ground view pulls the site
 * view), as the TUI sends them. */
export function siteParams(
  mode: QuarryMode,
  rig: number | null,
  family: string | null,
): { [key: string]: JsonValue } {
  const params: { [key: string]: JsonValue } = { view: mode === "drive" ? "drive" : "site" };
  if (rig !== null) {
    params.rig = rig;
  }
  if (family !== null) {
    params.family = family;
  }
  return params;
}

/** **`body.ground`'s parameters**: the family; the body defaults on the server. */
export function groundParams(family: string | null): { [key: string]: JsonValue } {
  return family === null ? {} : { family };
}

/** **The site cell a clicked frame cell drives to** (`fx`, `fy` with `fy` from the south edge,
 * as the rows run): `x0 + fx·span + ⌊span/2⌋`, likewise for y — the drive target form `x,y`. */
export function siteCellOf(site: SiteBlock, fx: number, fy: number): [number, number] | null {
  const g = site.grid;
  if (g === null) {
    return null;
  }
  const half = Math.floor(g.span / 2);
  return [g.x0 + fx * g.span + half, g.y0 + fy * g.span + half];
}

/** **A place on the 2:1 body picture**, north at the top: `x = lon/360 × width`, `y = (90 −
 * lat)/180 × height`, from milli-degrees. */
export function groundPoint(
  place: { lat_mdeg: number; lon_mdeg: number },
  width: number,
  height: number,
): { x: number; y: number } {
  return {
    x: (place.lon_mdeg / 360_000) * width,
    y: ((90_000 - place.lat_mdeg) / 180_000) * height,
  };
}

/** **A position along a frozen leg at `t` seconds from its start** — the web's copy of
 * `tacsim::port::site_map::leg_position` (doc 20 §8): the first waypoint before the leg, the
 * last after it, linear between by `at_s`, each step truncated toward zero as the server's
 * integer arithmetic is. */
export function legPosition(points: readonly Waypoint[], t: number): [number, number] | null {
  const first = points[0];
  if (!first) {
    return null;
  }
  if (t <= first.at_s) {
    return [first.x_cm, first.y_cm];
  }
  for (let i = 0; i + 1 < points.length; i += 1) {
    const a = points[i]!;
    const b = points[i + 1]!;
    if (t <= b.at_s) {
      if (b.at_s <= a.at_s) {
        return [b.x_cm, b.y_cm];
      }
      const lerp = (p: number, q: number) => p + Math.trunc(((q - p) * (t - a.at_s)) / (b.at_s - a.at_s));
      return [lerp(a.x_cm, b.x_cm), lerp(a.y_cm, b.y_cm)];
    }
  }
  const last = points[points.length - 1]!;
  return [last.x_cm, last.y_cm];
}

/** **The world's IC instant now, as the client reckons it**: the frame's clock plus the real
 * seconds since it landed times the world's rate; `null` with no clock (nothing moves). */
export function icNow(site: SiteBlock, receivedMs: number, nowMs: number): number | null {
  if (site.clock === null) {
    return null;
  }
  const elapsed = Math.max(0, Math.floor((nowMs - receivedMs) / 1000));
  return site.clock.now_ic + elapsed * site.clock.rate;
}

/** **The site grid's rows, row 0 the south edge, with the viewer's rigs placed at `ic`** (the
 * TUI's `quarry_grid`): the frame's rows; with `ic`, the glyphs under the rigs restored and each
 * rig placed again — along its leg once the leg has begun, else at its frame cell — its slot
 * digit east of it when two or more stand on the ground inside the window (the server's own
 * count: a rig past the window's edge is not on this map), then its `@`. At the frame's own
 * instant these are the frame's rows exactly. */
export function placedRows(frame: SiteFrame, ic: number | null): string[][] {
  const rows = expandRows({ ...frame.grid, units: [] });
  const s = frame.site;
  if (ic === null || s === null || s.grid === null) {
    return rows;
  }
  const { x0, y0, span, cell_cm } = s.grid;
  const put = ([fx, fy]: [number, number], glyph: string) => {
    const row = rows[fy];
    if (row && fx >= 0 && fx < frame.grid.width) {
      row[fx] = glyph;
    }
  };
  for (const [fx, fy, glyph] of s.under) {
    put([fx, fy], glyph);
  }
  const frameCell = ([sx, sy]: [number, number]): [number, number] => [
    Math.floor((sx - x0) / span),
    Math.floor((sy - y0) / span),
  ];
  const inside = ([fx, fy]: [number, number]) =>
    fx >= 0 && fy >= 0 && fx < frame.grid.width && fy < frame.grid.height;
  const placed: [number, [number, number]][] = [];
  for (const r of s.rigs) {
    let at: [number, number] | null = null;
    if (r.leg && ic >= r.leg.started_ic) {
      const p = legPosition(r.leg.waypoints, ic - r.leg.started_ic);
      if (p) {
        at = [Math.floor(p[0] / cell_cm), Math.floor(p[1] / cell_cm)];
      }
    }
    at = at ?? r.cell;
    // Only a rig inside the window counts, as the server's compose counts its own layer of
    // the viewer's rigs: a rig on the ground past the window's edge draws no `@` here and
    // lends no other rig a slot digit.
    if (at && inside(frameCell(at))) {
      placed.push([r.slot, at]);
    }
  }
  if (placed.length >= 2) {
    for (const [slot, [sx, sy]] of placed) {
      const east = frameCell([sx + span, sy]);
      if (inside(frameCell([sx, sy])) && inside(east)) {
        put(east, String(slot));
      }
    }
  }
  for (const [, at] of placed) {
    const cell = frameCell(at);
    if (inside(cell)) {
      put(cell, "@");
    }
  }
  return rows;
}

/** **One colour per glyph** (a glyph's colour, never a glyph): the terrain, the readings, the
 * pits, the units and the marks of the site map, and the ground chart's wash. */
export const GLYPH_COLOURS: Readonly<Record<string, string>> = {
  ",": "#6b5f4f",
  "^": "#4d4f56",
  "=": "#8fb8d1",
  _: "#55524c",
  " ": "#0e1116",
  O: "#2b2a29",
  "1": "#a0c27a",
  "2": "#d5c25c",
  "3": "#e88f4a",
  "+": "#7f8fa6",
  ".": "#3a3d43",
  v: "#9c6b4e",
  V: "#6e4636",
  "#": "#c76d6d",
  H: "#f2c94c",
  o: "#c0c4cc",
  "@": "#ffffff",
  "-": "#5c6a52",
  "*": "#d9a441",
  "!": "#e88f4a",
  ";": "#a0c27a",
};

/** The colour a glyph is drawn in (a letter or a digit not listed: the mark colour). */
export function glyphColour(glyph: string): string {
  return GLYPH_COLOURS[glyph] ?? "#9fc4d8";
}

/** The ground print's grid rows (after the title and the legend lines), for the flat toggle
 * and the byte-identity pin. */
export function groundPrintRows(ground: GroundBlock, height: number): string[] {
  let skip = 1;
  while (skip < ground.print.length && (ground.print[skip]!.startsWith("legend:") || ground.print[skip]!.startsWith("  "))) {
    skip += 1;
  }
  return ground.print.slice(skip, skip + height);
}

/** The fuel that the planned passage to a site burns, and how long it takes by the player's own clock. */
export interface GroundPassageTelemetry {
  burnTonnes: number;
  realEta: string;
}

/** Null when no passage is planned. */
export function groundPassage(site: Pick<GroundSite, "passage_ic_secs" | "passage_burn_t">): GroundPassageTelemetry | null {
  if (site.passage_ic_secs === null || site.passage_burn_t === null) return null;
  return { burnTonnes: site.passage_burn_t, realEta: formatRealTransitDuration(site.passage_ic_secs) };
}

// ── Wave M: Color-Coded Sounding Yield Pins for Site Map & Ground Chart ───────

/** The server's words, and `unknown` where there is none. A pocket that gave an echo has the strength of it instead. */
export type SoundingYieldGrade = "rich" | "fair" | "lean" | "barren" | "unknown" | EchoStrength;

export interface SoundingGradeBadge {
  grade: SoundingYieldGrade;
  label: string;
  color: string;
}

export interface ProjectedSoundingPin {
  fx: number;
  fy: number;
  target: string;
  line: string;
  grade: SoundingGradeBadge;
}

const GRADE_COLORS: Readonly<Record<Exclude<SoundingYieldGrade, EchoStrength>, string>> = {
  rich: "#fbbf24",
  fair: "#34d399",
  lean: "#38bdf8",
  barren: "#94a3b8",
  unknown: "#94a3b8",
};

/** A grade in words, "Fair or lean" for a field that reads two. The twins are `GradeWords` in Unity and `grade_words` in the terminal. */
export function yieldBadge(grade: string | null, low: string | null): SoundingGradeBadge {
  const known = grade !== null && grade in GRADE_COLORS ? (grade as keyof typeof GRADE_COLORS) : "unknown";
  const words = low !== null && low !== grade && known !== "unknown" ? `${known} or ${low}` : known;
  return { grade: known, label: capitalized(words), color: GRADE_COLORS[known] };
}
const capitalized = (words: string): string => words.charAt(0).toUpperCase() + words.slice(1);

/** The pill of a reading: its echo where it has one, else its grade. */
export const badgeOf = (r: Pick<SiteReading, "hint" | "grade" | "grade_low">): SoundingGradeBadge =>
  r.hint ? { grade: r.hint.strength, label: capitalized(r.hint.strength), color: echoColor(r.hint) } : yieldBadge(r.grade, r.grade_low);

/**
 * Wave M: Projects sounded/scanned readings in `SiteBlock` onto the visible site map grid `[fx, fy]`.
 */
export function projectSoundingPins(
  block: SiteBlock | null | undefined,
  gridWidth: number,
  gridHeight: number,
): ProjectedSoundingPin[] {
  if (!block || !block.grid || block.readings.length === 0) return [];
  const { x0, y0, span } = block.grid;
  if (span <= 0) return [];
  const pins: ProjectedSoundingPin[] = [];
  const seen = new Set<string>();
  for (const r of block.readings) {
    if (!r.cell || r.cell.length < 2) continue;
    const fx = Math.floor((r.cell[0] - x0) / span);
    const fy = Math.floor((r.cell[1] - y0) / span);
    if (fx < 0 || fy < 0 || fx >= gridWidth || fy >= gridHeight) continue;
    const key = `${fx},${fy}:${r.target}`;
    if (seen.has(key)) continue;
    seen.add(key);
    pins.push({
      fx,
      fy,
      target: r.target,
      line: r.line,
      grade: badgeOf(r),
    });
  }
  return pins;
}

// ── Wave LV: Nearest Rich/Quest Pocket Auto-Targeting Helper ──────────────────

export interface BestSurfaceReading {
  reading: SiteReading;
  grade: SoundingGradeBadge;
  isQuest: boolean;
  distanceLabel: string;
  buttonLabel: string;
}

function yieldGradeRank(grade: SoundingYieldGrade): number {
  switch (grade) {
    case "odd":
      return 5;
    case "strong":
    case "rich":
      return 4;
    case "fair":
      return 3;
    case "faint":
    case "lean":
      return 2;
    case "barren":
      return 0;
    default:
      return 1;
  }
}

/**
 * Wave LV: Ranks live surface mineral readings (quest target first, then highest yield grade,
 * then shortest distance in meters) for the 1-click Drive Nearest Pocket button.
 */
export function pickBestSurfaceReading(
  readings: readonly SiteReading[] | null | undefined,
  isQuestMatch?: (r: SiteReading) => boolean,
): BestSurfaceReading | null {
  if (!readings || readings.length === 0) return null;
  let best: { r: SiteReading; grade: SoundingGradeBadge; isQuest: boolean; rank: number; distM: number } | null = null;
  for (const r of readings) {
    if (!r || !r.target) continue;
    const grade = badgeOf(r);
    const isQuest = Boolean(isQuestMatch?.(r));
    const rank = (isQuest ? 10 : 0) + yieldGradeRank(grade.grade);
    const distM = Number.isFinite(r.m) && r.m >= 0 ? r.m : Number.MAX_SAFE_INTEGER;
    if (!best || rank > best.rank || (rank === best.rank && distM < best.distM)) {
      best = { r, grade, isQuest, rank, distM };
    }
  }
  if (!best) return null;
  const dirPart = best.r.dir ? ` ${best.r.dir}` : "";
  const distanceLabel =
    best.distM <= 0 || !Number.isFinite(best.r.m)
      ? "here"
      : `${Math.round(best.distM)}m${dirPart}`;
  const kindLabel = best.isQuest
    ? "Quest Pocket"
    : best.r.hint
      ? `${best.grade.label} Echo`
      : best.grade.grade === "rich"
      ? "Rich Pocket"
      : "Nearest Pocket";
  const buttonLabel =
    distanceLabel === "here"
      ? `At ${kindLabel}`
      : `Drive ${kindLabel} (${distanceLabel})`;
  return {
    reading: best.r,
    grade: best.grade,
    isQuest: best.isQuest,
    distanceLabel,
    buttonLabel,
  };
}

// ── Wave LY + NQ: Ground Chart Site Filtering (`All` / `Open` / `Rich` / `My Claims`) ──

export type GroundSiteFilter = "all" | "open" | "rich" | "mine";

/** The claim of the player at a site: one that can be renewed first, then the one that wants the most work. */
export function matchGroundSiteClaim(site: Pick<GroundSite, "venue">, claims: readonly ClaimFacts[]): ClaimFacts | null {
  const wants = (claim: ClaimFacts): number => (canRenew(claim) ? Infinity : claim.floorT - claim.workedT);
  return claims
    .filter((claim) => claim.venue === site.venue)
    .reduce<ClaimFacts | null>((best, claim) => (best === null || wants(claim) > wants(best) ? claim : best), null);
}

/** Whether a site has a block that nobody claims. */
export const hasFreeBlock = (site: Pick<GroundSite, "open_block_count" | "commons_block_count">): boolean =>
  (site.open_block_count ?? 0) + (site.commons_block_count ?? 0) > 0;

export function filterGroundSites<T extends GroundSite>(sites: readonly T[], filter: GroundSiteFilter, claims: readonly ClaimFacts[]): T[] {
  switch (filter) {
    case "open":
      return sites.filter((s) => s.here || hasFreeBlock(s));
    case "mine":
      return sites.filter((s) => matchGroundSiteClaim(s, claims) !== null);
    case "rich":
      return sites.filter((s) => s.best_grade === "rich");
    default:
      return [...sites];
  }
}

// ── Wave MC: Multi-Rig Fleet Telemetry & Inactive-Rig Alerts ─────────────────

export interface RigFleetCardStatus {
  slot: number;
  chargePct: number;
  hopperLoadedT: number;
  hopperCapT: number;
  isHopperFull: boolean;
  isLowBattery: boolean;
  needsAttention: boolean;
  isSelected: boolean;
  alertText: string;
}

/** What is in the hopper of a rig and what goes in, in tonnes. Null when it does not read. */
export function rigHopper(rig: Pick<SiteRig, "hopper_kg" | "hopper_capacity_kg">): { loadedT: number; capT: number } | null {
  if (rig.hopper_kg === null || rig.hopper_capacity_kg === null) return null;
  return { loadedT: tonnes(rig.hopper_kg), capT: tonnes(rig.hopper_capacity_kg) };
}
const tonnes = (kg: number): number => Math.round(kg / 10) / 100;

export function summarizeRigFleetStatus(
  rigs: readonly SiteRig[] | null | undefined,
  selectedRig: number | null | undefined,
): {
  cards: RigFleetCardStatus[];
  bySlot: Map<number, RigFleetCardStatus>;
  inactiveAlerts: RigFleetCardStatus[];
} {
  const cards: RigFleetCardStatus[] = [];
  const bySlot = new Map<number, RigFleetCardStatus>();
  const inactiveAlerts: RigFleetCardStatus[] = [];

  for (const r of rigs ?? []) {
    const chargePct =
      typeof r.charge_pct === "number" && Number.isFinite(r.charge_pct)
        ? Math.max(0, Math.min(100, Math.round(r.charge_pct)))
        : 100;
    const { loadedT, capT } = rigHopper(r) ?? { loadedT: 0, capT: 0 };
    const isHopperFull = capT > 0 && loadedT >= capT;
    const isLowBattery = chargePct <= 25;
    const needsAttention = isHopperFull || isLowBattery;
    const isSelected = selectedRig === r.slot;
    const alertText =
      isHopperFull && isLowBattery
        ? "Hopper Full · Low Battery"
        : isHopperFull
          ? "Hopper Full"
          : isLowBattery
            ? `Low Battery (${chargePct}%)`
            : "";

    const card: RigFleetCardStatus = {
      slot: r.slot,
      chargePct,
      hopperLoadedT: loadedT,
      hopperCapT: capT,
      isHopperFull,
      isLowBattery,
      needsAttention,
      isSelected,
      alertText,
    };
    cards.push(card);
    bySlot.set(r.slot, card);
    if (!isSelected && needsAttention) {
      inactiveAlerts.push(card);
    }
  }

  return { cards, bySlot, inactiveAlerts };
}

// ── Wave NC: Multi-Rig Fleet Triage Posture & Priority Action ────────────────

export interface GroundRigFleetTriageAction {
  kind: "recover" | "unload" | "launch";
  rigSlot: number;
  label: string;
  command: string;
  tone: "danger" | "warn" | "launch";
}

export interface GroundRigFleetTriageSummary {
  totalCount: number;
  onGroundCount: number;
  inBayCount: number;
  drillingCount: number;
  hopperFullCount: number;
  lowBatteryCount: number;
  allClear: boolean;
  statusSummary: string;
  nextAction: GroundRigFleetTriageAction | null;
}

/** Whether a rig that is not on the map is in the bay, and not on another site. The map does not say, so `places` does. */
const isInBay = (rig: SiteRig, places: ReadonlyMap<string, string>): boolean => rig.cell === null && places.get(rig.mark) === "bay";

export function summarizeGroundRigFleetTriage(
  rigs: readonly SiteRig[] | null | undefined,
  /** Where each rig is, by its mark, from `rigs` of `port.operations`. */
  places: ReadonlyMap<string, string>,
): GroundRigFleetTriageSummary | null {
  if (!rigs || rigs.length < 2) return null;

  let onGroundCount = 0;
  let inBayCount = 0;
  let drillingCount = 0;
  let hopperFullCount = 0;
  let lowBatteryCount = 0;

  let lowBatPick: { slot: number; chargePct: number } | null = null;
  let fullPick: { slot: number; loadedT: number } | null = null;
  let bayUnloadPick: { slot: number; loadedT: number } | null = null;
  let bayPickSlot: number | null = null;

  for (const r of rigs) {
    const onGround = r.cell !== null;
    const inBay = isInBay(r, places);
    if (onGround) onGroundCount++;
    else if (inBay) inBayCount++;

    const isBusy =
      r.doing !== null ||
      r.run !== null ||
      (r.plan !== null && r.plan.state === "live") ||
      Boolean(r.queued && r.queued.trim().length > 0);
    if (r.run !== null || (r.plan !== null && r.plan.state === "live")) {
      drillingCount++;
    }

    const chargePct =
      typeof r.charge_pct === "number" && Number.isFinite(r.charge_pct)
        ? Math.max(0, Math.min(100, Math.round(r.charge_pct)))
        : 100;
    const { loadedT, capT } = rigHopper(r) ?? { loadedT: 0, capT: 0 };
    const isHopperFull = capT > 0 && loadedT >= capT;
    const isLowBattery = chargePct <= 25;

    if (onGround && isHopperFull) {
      hopperFullCount++;
      // Review B-95: Skip busy rigs (`RIG_BUSY`) and recover full rigs on ground
      // (`UNLOAD_OUT` refuses `+tv/N unload` until the rig is back in the bay).
      if (!isBusy && !fullPick) fullPick = { slot: r.slot, loadedT };
    }
    if (onGround && isLowBattery) {
      lowBatteryCount++;
      if (!isBusy && (!lowBatPick || chargePct < lowBatPick.chargePct)) {
        lowBatPick = { slot: r.slot, chargePct };
      }
    }
    if (inBay && !isBusy) {
      if (loadedT > 0 && !bayUnloadPick) {
        bayUnloadPick = { slot: r.slot, loadedT };
      } else if (loadedT === 0 && bayPickSlot === null) {
        bayPickSlot = r.slot;
      }
    }
  }

  let nextAction: GroundRigFleetTriageAction | null = null;
  if (lowBatPick) {
    nextAction = {
      kind: "recover",
      rigSlot: lowBatPick.slot,
      label: `Recover Rig #${lowBatPick.slot} (${lowBatPick.chargePct}%)`,
      command: rigPrefill(lowBatPick.slot, "recover go"),
      tone: "danger",
    };
  } else if (fullPick) {
    nextAction = {
      kind: "recover",
      rigSlot: fullPick.slot,
      label: `Recover Rig #${fullPick.slot} (${fullPick.loadedT}t)`,
      command: rigPrefill(fullPick.slot, "recover go"),
      tone: "warn",
    };
  } else if (bayUnloadPick) {
    nextAction = {
      kind: "unload",
      rigSlot: bayUnloadPick.slot,
      label: `Unload Rig #${bayUnloadPick.slot} (${bayUnloadPick.loadedT}t)`,
      command: rigPrefill(bayUnloadPick.slot, "unload go"),
      tone: "warn",
    };
  } else if (bayPickSlot !== null) {
    nextAction = {
      kind: "launch",
      rigSlot: bayPickSlot,
      label: `Launch Rig #${bayPickSlot} (In Bay)`,
      command: rigPrefill(bayPickSlot, "launch go"),
      tone: "launch",
    };
  }

  const parts: string[] = [`${onGroundCount} On Ground`];
  if (inBayCount > 0) parts.push(`${inBayCount} In Bay`);
  if (drillingCount > 0) parts.push(`${drillingCount} Drilling`);
  if (hopperFullCount > 0) parts.push(`${hopperFullCount} Full`);
  if (lowBatteryCount > 0) parts.push(`${lowBatteryCount} Low Bat`);
  if (!nextAction) parts.push("All Clear");

  return {
    totalCount: rigs.length,
    onGroundCount,
    inBayCount,
    drillingCount,
    hopperFullCount,
    lowBatteryCount,
    allClear: nextAction === null,
    statusSummary: `Fleet (${rigs.length}): ${parts.join(" · ")}`,
    nextAction,
  };
}

// ── Wave NH: Site Reading Portfolio Summary, Yield Filter & Rich-First Plan ──

export type SiteReadingGradeFilter = "all" | "rich_fair" | "rich";

export interface SiteReadingPortfolioSummary {
  totalCount: number;
  richCount: number;
  fairCount: number;
  leanCount: number;
  /** Those without a grade. */
  unknownCount: number;
  topTarget: string;
  topGrade: SoundingYieldGrade;
  topDistanceLabel: string;
  summaryText: string;
}

/**
 * Wave NH: Summarizes discovered site readings by yield grade and highlights the best pocket.
 */
export function summarizeSiteReadingPortfolio(
  readings: readonly SiteReading[] | null | undefined,
  isQuestMatch?: (r: SiteReading) => boolean,
): SiteReadingPortfolioSummary | null {
  if (!readings || readings.length === 0) return null;
  let richCount = 0;
  let fairCount = 0;
  let leanCount = 0;
  let unknownCount = 0;
  let totalCount = 0;
  const echoes = { odd: 0, strong: 0, faint: 0 };
  for (const r of readings) {
    if (!r || !r.target) continue;
    totalCount += 1;
    const g = badgeOf(r).grade;
    if (g === "rich") richCount += 1;
    else if (g === "fair") fairCount += 1;
    else if (g === "lean") leanCount += 1;
    else if (r.hint) echoes[r.hint.strength] += 1;
    else unknownCount += 1;
  }
  if (totalCount === 0) return null;

  const best = pickBestSurfaceReading(readings, isQuestMatch);
  const topTarget = best?.reading.target ?? "";
  const topGrade: SoundingYieldGrade = best?.grade.grade ?? "unknown";
  const topDistanceLabel = best?.distanceLabel ?? "";

  const parts: string[] = [];
  for (const [echo, count] of Object.entries(echoes)) {
    if (count > 0) parts.push(`${count} ${capitalized(echo)}`);
  }
  if (richCount > 0) parts.push(`${richCount} Rich`);
  if (fairCount > 0) parts.push(`${fairCount} Fair`);
  if (leanCount > 0) parts.push(`${leanCount} Lean`);
  if (unknownCount > 0) parts.push(`${unknownCount} Unknown`);
  if (topTarget) {
    parts.push(`Top: ${topTarget} (${topDistanceLabel})`);
  }

  return {
    totalCount,
    richCount,
    fairCount,
    leanCount,
    unknownCount,
    topTarget,
    topGrade,
    topDistanceLabel,
    summaryText: `Pockets (${totalCount}): ${parts.join(" · ")}`,
  };
}

/**
 * Wave NH: Filters site readings by minimum yield grade (`all`, `rich_fair`, or `rich`).
 */
export function filterSiteReadingsByGrade(
  readings: readonly SiteReading[] | null | undefined,
  filter: SiteReadingGradeFilter,
): SiteReading[] {
  if (!readings || readings.length === 0) return [];
  if (filter === "all") return [...readings];
  return readings.filter((r) => {
    const g = badgeOf(r).grade;
    if (filter === "rich") return g === "rich";
    return g === "rich" || g === "fair";
  });
}

/**
 * Review B-62: Surface plan compiler (`surface::plan::compile` / `surface::address`) accepts ONLY
 * a single block letter (`A`..`P`) or a pocket address (`A1`..`P9999`), never scanned field
 * names containing `-` (e.g. `C-NW`, `B-SE-NE`), which refuse the entire `+tv/N plan` list.
 */
const SURFACE_PLAN_ADDRESS_RE = /^[A-P](?:[1-9]\d{0,3})?$/i;

export function isValidSurfacePlanAddress(target: string | null | undefined): boolean {
  if (!target) return false;
  return SURFACE_PLAN_ADDRESS_RE.test(target.trim());
}

/**
 * Wave NH: Ranks sounded pocket targets for the Auto-Fill Plan builder:
 * Quest target first, then highest yield grade (Rich > Fair > Lean), then shortest distance.
 * A plan crushes what is no plain ore, so it goes to no odd echo, and to the others by distance alone.
 */
export function rankSiteAutoFillTargets(
  readings: readonly SiteReading[] | null | undefined,
  isQuestMatch?: (r: SiteReading) => boolean,
  maxTargets = 4,
): string[] {
  if (!readings || readings.length === 0 || maxTargets <= 0) return [];
  const seen = new Set<string>();
  const ranked: { target: string; rank: number; distM: number }[] = [];
  for (const r of readings) {
    if (!r) continue;
    const tok = (r.target ?? "").trim().toUpperCase();
    if (!tok || !isValidSurfacePlanAddress(tok) || seen.has(tok) || r.hint?.strength === "odd") continue;
    seen.add(tok);
    const grade = yieldBadge(r.grade, r.grade_low).grade;
    const isQuest = Boolean(isQuestMatch?.(r));
    const rank = (isQuest ? 10 : 0) + yieldGradeRank(grade);
    const distM = Number.isFinite(r.m) && r.m >= 0 ? r.m : Number.MAX_SAFE_INTEGER;
    ranked.push({ target: tok, rank, distM });
  }
  ranked.sort((a, b) => {
    if (b.rank !== a.rank) return b.rank - a.rank;
    if (a.distM !== b.distM) return a.distM - b.distM;
    return a.target.localeCompare(b.target);
  });
  return ranked.slice(0, maxTargets).map((entry) => entry.target);
}
