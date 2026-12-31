// The recorded server in a browser. How it answers a port feed is `recordedAnswers.ts`, which the tests use too. Here
// are the samples from the bundle, and the answers that no port feed gives: who is on, the mail, the content packs, a
// mind and the documents of the Content Studio.
import { type Frame, RecordedAnswers } from "../src/lib/fixtures/recordedAnswers";
import { createDefaultAvatar, encodeAvatarSpec } from "../src/lib/tacsim/avatar";
import { contentPack, studioAnswer } from "./content";
import {
  ACTIONS, BACKLOG, COMMANDS, DRAFT, LOG, MAIL, MIND, MINDS, OTHER_FEEDS, PANELS, PRINTED, PROVING, ROLL, type RoomName, ROOMS, SHEET, WHO,
} from "./parts";

const FILES = import.meta.glob<Frame>("../src/lib/fixtures/**/*.json", { eager: true, import: "default" });

/** One file of `src/lib/fixtures/`, as a copy. */
export function fixture(path: string): Frame {
  const file = FILES[`../src/lib/fixtures/${path}`];
  if (!file) throw new Error(`no fixture ${path}`);
  return structuredClone(file);
}
export const sample = (file: string): Frame => fixture(`port/${file}`);

type Sent = { t: string; d: { id: number; q: { t: string; d?: Frame }; service?: string; request: Frame; payload?: Frame } };

export class PageServer extends RecordedAnswers {
  readonly sample = sample;
  readonly fixture = fixture;

  private told = 0;

  constructor() {
    super(sample);
    this.numbersInHeader = true;
    Object.assign(this.frames, OTHER_FEEDS);
    const avatar = encodeAvatarSpec(createDefaultAvatar("trooper_f"));
    this.frames["tacsim.avatar"] = { self_id: "#7", self_avatar: avatar, self_line: null, self_description: null, avatars: {} };
    for (const [feed, file] of [
      ["tacsim.marks", "port/tacsim_marks.json"],
      ["sky.chart", "chart/sky_chart.json"],
      ["mind.market", "market/market_page.json"],
      ["mind.holdings", "market/owner_page.json"],
      ["site.map", "site/site_map.json"],
      ["body.ground", "site/body_ground.json"],
    ] as const) {
      this.frames[feed] = fixture(file);
    }
  }

  /** Signs in to the game, in a room where some things were said. */
  enter(room: RoomName): void {
    this.app.screen = "game";
    this.app.characters = [{ key: 7, name: "Ann" }];
    this.tell("hello", { proto: 1, server: "Recorded", features: ["mail", "channels", "worldgen"], panels: PANELS });
    this.tell("room", ROOMS[room]);
    for (const { t, d } of LOG) this.tell(t, d);
  }

  /** An event with the time of now. */
  tell(t: string, d: unknown): void {
    this.onmessage?.({ data: JSON.stringify({ seq: 0, ts: Date.now(), t, d }) });
  }

  push(feed: string, data: unknown): void {
    this.tell("panel", { feed, kind: "keyframe", data });
  }

  /** Puts sections of another sample into what a feed answers with. */
  take(feed: string, file: string, ...sections: string[]): void {
    const other = sample(file);
    for (const key of [...sections, "now_ic", "now_utc"]) {
      if (key in other) this.frames[feed]![key] = other[key];
    }
  }

  /** The ship of a sample of `port.fleet` is the player's, and lies at no port. The other feeds say so too. */
  atSea(file: string, refused: string): void {
    const renamed = JSON.stringify(sample(file)).replaceAll("Passenger Moth", "Salt Moth").replaceAll("#449", "#200");
    const { hulls } = JSON.parse(renamed);
    this.frames["port.fleet"]!["hulls"] = hulls;
    const { hull_id, hull_name, berth_state, voyage } = hulls.rows[0];
    const on = voyage.passage;
    const told = on && {
      ...on,
      origin: on.from_port_name,
      destination: on.to_port_name,
      eta_ic_days: on.eta_ic_days_text,
      eta_real_seconds: on.remaining_utc_secs,
      eta_utc: on.eta_text,
    };
    const trade = this.frames["port.trade"]!;
    trade["ship"] = { ...(trade["ship"] as Frame), hull_id, hull_name, berth_state, docked: false, port: null, port_name: null, voyage: told };
    // Aboard, the player stands in no market. The captain of a ship that was stopped is still in port.
    if (on) Object.assign(trade, { venue: null, port_name: null, listings: [], locker: null, berth: null });
    Object.assign(this.frames["port.passage"]!, {
      hull_id,
      hull_name,
      aboard_docked_port_name: null,
      from: { port: null, port_name: null, venue: null },
      destinations: [],
      passage: null,
      refused_text: refused,
    });
  }

  notice(category: string, severity: string, words: string): void {
    this.told += 1;
    const action = { label: "Inspect", prefill: "+market/orders" };
    this.tell("notice", { id: this.told, category, severity, text: [{ text: words }], action });
  }

  /** The game asks the player something. */
  ask(kind: string, words: string): void {
    this.tell("request", { epoch: "recorded", id: 1, kind, prompt: [{ text: words }], options: [], deadline_ms: null });
  }

  /** Puts the orders of a sample of `port.plan` into the window, and answers its check with the sample. */
  draft(file: string): void {
    const frame = sample(file);
    const typed = (frame["orders"] as Frame[]).map((row) => `+ship/order ${String(row["typed_text"])}`);
    this.app.planDraft.start("Trade run", typed);
    this.push("port.plan", { ...frame, act: "check", filed: false });
  }

  roll(): void {
    this.push("tacsim.roll", ROLL);
  }

  /** There is a draft of a room to look at. */
  useRoomDraft(): void {
    this.app.worldgen.applyKeyframe(DRAFT);
  }

  override send(raw: string): void {
    const { t, d } = JSON.parse(raw) as Sent;
    if (t === "invoke") return this.invoked(d.id, d as unknown as Frame);
    if (t === "line" && !this.silent) {
      const lines = PRINTED[d as unknown as string] ?? [];
      setTimeout(() => lines.forEach((text) => this.tell("sys", [{ text }])), this.latencyMs);
    }
    const event = t === "req" ? this.other(d.q) : null;
    if (!event) return super.send(raw);
    if (!this.silent) setTimeout(() => this.tell("reply", { id: d.id, event }), this.latencyMs);
  }

  // Not `#`: the parent class sends before those exist.
  private other({ t, d }: { t: string; d?: Frame }): unknown {
    const panel = (feed: string, data: unknown): unknown => ({ t: "panel", d: { feed, kind: "keyframe", data } });
    if (t === "who") return { t: "who", d: WHO };
    if (t === "mail_list") return panel("mail", d?.["folder"] === "sent" ? sample("mail_letter.json") : MAIL);
    if (t === "sheet") return panel("tacsim.sheet", SHEET);
    if (t === "commands") return panel("commands.list", COMMANDS);
    if (t === "mind_market") {
      const feed = d?.["kind"] === "listings" ? "mind.market" : "mind.holdings";
      return panel(feed, this.frames[feed]);
    }
    if (t === "mind_bulk") return panel("mind.bulk", d?.["run"] == null ? { ...PROVING, report: null } : PROVING);
    if (t === "channel_backlog") return { t: "panel", d: { feed: "comsys", kind: "delta", data: BACKLOG } };
    if (d?.["feed"] === "legal.actions") return { t: "view", d: ACTIONS };
    if (d?.["feed"] === "tacsim.content") {
      return panel("tacsim.content", contentPack((d["params"] ?? {}) as Frame));
    }
    return null;
  }

  private invoked(id: number, sent: Frame): void {
    const { service, request } = (sent["payload"] ?? sent["request"] ?? sent) as { service: string; request: Frame };
    const answer = (result: unknown): void => {
      setTimeout(() => this.tell("invoke_result", { id, result: { service, result } }), this.latencyMs);
    };
    if (service === "mind") {
      if (request["op"] === "list") answer({ status: "library", names: MINDS });
      if (request["op"] === "read") answer(MIND);
    }
    if (service === "content_studio") answer(studioAnswer(request));
  }
}
