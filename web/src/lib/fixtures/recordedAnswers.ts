// The answers of the recorded server (doc 53 unit CL.20a), wherever the samples are read from:
// `recordedServer.ts` reads them from disk for the tests, and `web/screens/` has them in its bundle to take
// pictures in a browser. It answers each request from the server's own sample files in `fixtures/port/`, as
// `docs/interface/08-panel-feeds.md` says, and it notes every command that goes out. A window that has moved onto a
// feed sends none when it opens.

import { GameApp } from "../game.svelte";
import type { WebSocketLike } from "../ws";

export type Frame = Record<string, unknown>;
/** Gives one sample file, such as `port_fleet.json`, that its reader may change. */
export type Sample = (file: string) => Frame;

/** How long an answer takes, unless a test makes it longer. */
export const LATENCY_MS = 20;
const STARTED_UTC = 1_797_967_200;
const TRADE_SECTIONS = ["listings", "open_quotes", "market_bulletins", "ship", "locker", "berth", "simulator", "simulator_history"];

/** The sample of `build` has one proposal whole. In a list the server leaves these out. */
function listOfProposals(sample: Sample): Frame {
  const frame = sample("build.json");
  const proposals = frame["proposals"] as { rows: Frame[] };
  const cut = { pack: null, changes: null, findings: null, questions: null, feedback: null };
  return { ...frame, proposals: { ...proposals, rows: proposals.rows.map((row) => ({ ...row, ...cut })) } };
}

export class RecordedAnswers implements WebSocketLike {
  readyState = 0;
  onopen: (() => void) | null = null;
  onclose: ((ev: { code: number; wasClean: boolean; reason?: string }) => void) | null = null;
  onerror: (() => void) | null = null;
  onmessage: ((ev: { data: unknown }) => void) | null = null;

  /** Every command that went out, typed or hidden. */
  readonly commands: string[] = [];
  /** Every request for a port feed. */
  readonly asked: { feed: string; params: Frame }[] = [];
  /**
   * What each feed answers with: a frame with every section that a request may name. A feed without
   * sections sends the whole frame, or null when there is nothing for the player.
   */
  readonly frames: Record<string, Frame | null>;
  /** The answers to a request that names one thing, by the parameter that names it. */
  readonly named: Record<string, Frame>;
  /** The listings of the board that are not on its first page, which is the `listings` of the frame. */
  behind: Frame[] = [];
  latencyMs = LATENCY_MS;
  /** Leave requests without an answer. */
  silent = false;
  /** Refuse every request with this line. */
  refusal: string | null = null;
  /** Put the numbers of the feed's own sections into the header of an answer. The sample's own never go out. */
  numbersInHeader = false;
  startedUtc = STARTED_UTC;
  /** How often each section has changed, as `panel.changed` counts it. */
  revisions: Record<string, number> = {};

  readonly app = new GameApp({ url: "ws://test/ws", webSocketFactory: () => this });

  constructor(sample: Sample) {
    this.frames = {
      ...Object.fromEntries(
        ["industry", "finance", "fleet", "operations", "network", "jobs"].map((name) => [
          `port.${name}`,
          sample(`port_${name}.json`),
        ]),
      ),
      // This sample answers a request that named no section, so it does not say which it has. The last matches
      // come only when they are named, and have a sample of their own.
      "port.trade": {
        ...sample("port_trade.json"),
        simulator_history: sample("port_trade_matches.json")["simulator_history"],
        params: { sections: TRADE_SECTIONS },
      },
      party: sample("party.json"),
      "port.passage": sample("port_passage.json"),
      home: sample("home.json"),
      "atlas.travel": sample("atlas_travel.json"),
      campaign: sample("campaign.json"),
      scenes: sample("scenes.json"),
      intel: sample("intel.json"),
      "tactics.contacts": sample("tactics_contacts.json"),
      build: listOfProposals(sample),
    };
    this.named = {
      faction: sample("port_network_faction.json"),
      ticket_id: sample("port_operations_ticket.json"),
      proposal_id: sample("build.json"),
    };
    this.app.client.connect("token", "7");
    this.readyState = 1;
    this.onopen?.();
    this.login("#7");
  }

  login(id: string): void {
    this.deliver("hello", { proto: 1, server: "test", features: [], panels: [] });
    const character = { id, name: "Ann", kind: "player" };
    this.deliver("session_info", { character, account: "ann", connections: 1 });
  }

  /** Something changed these sections for the player, and `panel.changed` says so. */
  change(...sections: string[]): void {
    for (const key of sections) this.revisions[key] = (this.revisions[key] ?? 0) + 1;
    const data = {
      schema: { id: "panel.changed", version: 1, retain: "latest" },
      started_utc: this.startedUtc,
      revisions: { ...this.revisions },
    };
    this.deliver("panel", { feed: "panel.changed", kind: "keyframe", data });
  }

  deliver(t: string, d: unknown): void {
    this.onmessage?.({ data: JSON.stringify({ seq: 0, ts: 1, t, d }) });
  }

  send(raw: string): void {
    const sent = JSON.parse(raw) as { t: string; d: unknown };
    if (sent.t === "line") this.commands.push(sent.d as string);
    if (sent.t !== "req") return;
    const { id, q } = sent.d as { id: number; q: { t: string; d?: { feed: string; params?: Frame } } };
    if (q.t !== "panel_subscribe" || !q.d || !(q.d.feed in this.frames)) return;
    const { feed, params = {} } = q.d;
    this.asked.push({ feed, params });
    if (this.silent) return;
    const event = this.#answer(feed, params);
    setTimeout(() => this.deliver("reply", { id, event }), this.latencyMs);
  }

  close(): void {
    this.readyState = 3;
  }

  #answer(feed: string, params: Frame): unknown {
    const of = Object.keys(params).find((name) => name in this.named);
    const frame = of ? this.named[of]! : (this.frames[feed] ?? null);
    if (feed === "port.passage" && frame && this.refusal === null) {
      const data = { ...frame, started_utc: this.startedUtc, params, passage: params["to"] ? frame["passage"] : null };
      return { t: "panel", d: { feed, kind: "keyframe", data } };
    }
    if (!frame?.["params"]) {
      return this.refusal === null
        ? { t: "panel", d: { feed, kind: "keyframe", data: frame } }
        : { t: "sys", d: [{ text: this.refusal }] };
    }
    const known = (frame["params"] as Frame)["sections"] as string[];
    const asked = (params["sections"] ?? []) as string[];
    const unknown = asked.some((name) => !known.includes(name));
    const refusal = this.refusal ?? (unknown ? `Invalid ${feed.replace(".", " ")} query.` : null);
    if (refusal !== null) return { t: "sys", d: [{ text: refusal }] };
    const sent = Object.entries(frame).filter(([key]) => !known.includes(key) || asked.includes(key));
    const data: Frame = { ...Object.fromEntries(sent), params };
    if (typeof params["after"] === "number") {
      const [from, id] = [params["after"], (row: Frame) => row["id"] as number];
      const rows = this.behind.filter((row) => id(row) < from).sort((a, b) => id(b) - id(a));
      const listings = rows.slice(0, 20);
      Object.assign(data, { listings, next_after: rows.length > 20 ? id(listings.at(-1)!) : null });
    }
    delete data["revisions"];
    delete data["started_utc"];
    if (this.numbersInHeader) {
      const own = Object.entries(this.revisions).filter(([key]) => key.startsWith(`${feed}/`));
      Object.assign(data, { started_utc: this.startedUtc, revisions: Object.fromEntries(own) });
    }
    return { t: "panel", d: { feed, kind: "keyframe", data } };
  }
}
