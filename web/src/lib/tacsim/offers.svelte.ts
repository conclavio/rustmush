// **What is offered to the player now** (`panel.offers`, doc 53 unit CL.10b, Q-53-6), as
// `docs/interface/08-panel-feeds.md` describes it. A button comes from this feed alone, and never from a line of the
// game. The twins are Unity's `TacSimOffers` and `offers.rs` of the terminal. All three make the same buttons with the
// same words, and `fixtures/offer_buttons.json` holds them to that.

import { gateButton, WHOLE, type FeedParams, type GateButton, type PortFeedStore, type Shown } from "../stores/portFeeds.svelte";
import { QUESTS_FEED } from "../stores/quests.svelte";
import { actOf } from "./acts";
import { deed, price, priced } from "./bayDesk";
import { wageOf } from "./jobsDesk";
import { asRow, listOf, said, UNKNOWN, type Row } from "./worldFeeds";

export const OFFERS_FEED = "panel.offers";
const VERSION = 1;

/**
 * The same words in parts, for a client that draws an offer as a row (Unity's HUD). `label` is made of them. The place of a
 * survey is in `detail` alone.
 */
export interface OfferParts {
  /** The word on the button. */
  act: string;
  /** What kind of offer it is, in one word. */
  kind: string;
  /** Who or what it is about. */
  subject: string;
  /** Where, for whom or from whom. Empty when there is nothing more to say. */
  detail: string;
  /** The server's own words for the money, `unknown`, or null for an offer without a price. */
  figure: string | null;
  /** Whether the player is paid or pays. */
  money: "in" | "out" | null;
}

export interface OfferButton {
  id: string;
  /** The words of the button at rest. */
  label: string;
  /** What it does and what it costs, for the second press. */
  names: string;
  parts: OfferParts;
  /** The server's own line. */
  command: string;
  /** Whether it asks again: the offer costs money, or the list of the acts has it (Q-53-7). */
  twice: boolean;
  gate: GateButton;
}

const OPEN: GateButton = { offered: true, disabled: false, reason: null };

/** What a dotted path leads to: `person.id` is `id` in `person`. */
const at = (row: Row, path: string): unknown => path.split(".").reduce<unknown>((value, key) => asRow(value)[key], row);

/** The row that an offer points at in `answer`, or null when it is not there. */
function rowOf(points: Row, answer: Row): Row | null {
  const wanted = Object.entries(asRow(points["match"]));
  const rows = listOf(at(answer, said(points["list"]))) ?? [];
  return (wanted.length > 0 && rows.find((row) => wanted.every(([path, value]) => at(row, path) === value))) || null;
}

/**
 * The button of `offer`, or null when it cannot be taken now. `answer` is the frame that its `row` leads to, and null
 * while there is none.
 */
export function offerButton(offer: Row, answer: Row | null): OfferButton | null {
  const row = offer["row"] === null ? offer : answer && rowOf(asRow(offer["row"]), answer);
  const command = said(offer["command"], UNKNOWN);
  const words = row && command !== UNKNOWN ? wordsOf(said(offer["verb"]), row) : null;
  if (!words?.gate.offered) return null;
  const { label, does, figures, parts, gate } = words;
  const twice = offer["act"] !== "plain" || actOf(command) !== null;
  return { id: said(offer["id"]), label, names: deed(does, figures, gate), parts, command, twice, gate };
}

type Words = { label: string; does: string; figures: string; parts: OfferParts; gate: GateButton };

/** The parts of an offer without a price. */
const free = (act: string, kind: string, subject: string, detail: string): OfferParts => ({ act, kind, subject, detail, figure: null, money: null });

/** The words of one offer: the button, what it does, its figures, its parts, and its gate. */
function wordsOf(verb: string, row: Row): Words | null {
  const name = (key: string): string => said(asRow(row[key])["name"], UNKNOWN);
  switch (verb) {
    case "accept_quote": {
      const cost = price(row, "total", false);
      const what = `${said(row["quantity"])} ${said(row["good_label"])}`;
      const parts: OfferParts = { act: "Accept", kind: "Quote", subject: what, detail: `at ${said(row["port_name"])}`, figure: cost, money: "out" };
      // The section has no gate: an open order can be taken.
      const gate = priced({ ...OPEN, offered: row["state"] === "open" }, cost);
      return { label: `${named(parts)} (${cost})`, does: `Buy ${what} ${parts.detail}`, figures: ` for ${cost}`, parts, gate };
    }
    case "accept_fare": {
      const terms = asRow(row["terms"]);
      const fare = price(terms, "fare", false);
      const detail = `to ${said(asRow(terms["to"])["port_name"])}`;
      const parts: OfferParts = { act: "Accept", kind: "Passage", subject: name("from"), detail, figure: fare, money: "in" };
      const does = `Carry ${parts.subject} ${detail} aboard ${said(terms["hull_name"])}`;
      return { label: `${named(parts)} (${fare})`, does, figures: ` for ${fare}`, parts, gate: priced(gateButton(row, "can_accept"), fare) };
    }
    case "hire_crew": {
      const wage = wageOf(row);
      const gate = gateButton(row, "can_hire");
      // A wage is no total, so it stands beside the name and is no figure.
      const parts = free("Hire", "Hire", name("person"), wage ?? "no wage");
      const does = `${parts.act} ${parts.subject}`;
      const words = { label: `${does} (${parts.detail})`, does, figures: ` for ${parts.detail}`, parts };
      return { ...words, gate: wage === null ? gate : priced(gate, price(row, "daily_wage", false)) };
    }
    case "accept_survey": {
      const pay = price(row, "pay", false);
      const job = said(row["job"]);
      const parts: OfferParts = { act: "Take", kind: "Survey", subject: job, detail: blockOf(row["survey"]), figure: pay, money: "in" };
      return { label: `Take Survey ${job} (${pay})`, does: `Take survey ${job}`, figures: ` for ${pay}`, parts, gate: priced(gateButton(row, "can_take"), pay) };
    }
    case "buy_core": {
      const cost = price(row, "price", false);
      const [core, hull] = [said(row["core_id"]), said(row["hull_name"])];
      const isCore = row["hull_id"] === null;
      const what = isCore ? `core ${core}` : `${hull} (${said(row["hull_id"])}) with core ${core}`;
      const from = `from ${name("counterparty")}`;
      const parts: OfferParts = isCore
        ? { act: "Buy", kind: "Core", subject: core, detail: from, figure: cost, money: "out" }
        : { act: "Buy", kind: "Ship", subject: hull, detail: `with core ${core} ${from}`, figure: cost, money: "out" };
      const label = isCore ? `Buy Core ${core}` : `Buy ${hull}`;
      return { label: `${label} (${cost})`, does: `Buy ${what} ${from}`, figures: ` for ${cost}`, parts, gate: priced(gateButton(row, "can_accept"), cost) };
    }
    case "accept_quest": {
      const parts = free("Accept", "Quest", said(row["title"]), `from ${said(row["giver_name"])}`);
      // A quest is in the list only while it can be taken.
      return { label: named(parts), does: `Take on the quest ${parts.subject} ${parts.detail}`, figures: "", parts, gate: OPEN };
    }
    case "join_party": {
      const parts = free("Join", "Party", name("party"), `by invitation of ${name("from")}`);
      return { label: `Join ${parts.subject}`, does: `Join the party ${parts.subject}, ${parts.detail}`, figures: "", parts, gate: gateButton(row, "can_accept") };
    }
    case "accept_seat": {
      const [station, unit] = [said(row["station"]), said(row["unit_name"], "a unit that is gone")];
      const parts = free("Accept", "Seat", `${station} of ${unit}`, `for operation #${said(row["operation_id"])}`);
      return { label: named(parts), does: `Accept the seat of ${station} in ${unit}, ${parts.detail}`, figures: "", parts, gate: gateButton(row, "can_accept") };
    }
    default:
      return null;
  }
}

const named = ({ act, kind, subject }: OfferParts): string => `${act} ${kind}: ${subject}`;

/** Where a survey is: `Ahuna Flank, block A`. Empty when the server does not tell. */
function blockOf(survey: unknown): string {
  const row = asRow(survey);
  if (Object.keys(row).length === 0) return "";
  return `${said(row["port_name"])}, block ${said(row["block"])}`;
}

/** The offers of the newest frame. A server that never sends one offers nothing. */
export class OfferStore {
  #offers = $state.raw<readonly Row[]>([]);
  /** The last frame of the quests, which the server pushes too. */
  #quests = $state.raw<Row | null>(null);
  /** What the player dismissed. It stays in the list while it stands, and can come back. */
  #dismissed = $state.raw<ReadonlySet<string>>(new Set());
  /** What was held of its row when an offer came, by its id. It can have the terms of the offer before. */
  #before: ReadonlyMap<string, Row> = new Map();
  /** Who plays, and whether the server has said so on this connection. */
  #player: string | null = null;
  #isTold = false;

  constructor(private feeds: PortFeedStore) {}

  observe(data: unknown): void {
    const schema = asRow(asRow(data)["schema"]);
    const known = schema["id"] === OFFERS_FEED && schema["version"] === VERSION;
    const were = new Set(this.#offers.map(({ id }) => id));
    const offers = known ? (listOf(asRow(data)["offers"]) ?? []) : [];
    const before = offers.flatMap((offer): [string, Row][] => {
      const [id, row] = [said(offer["id"]), asRow(offer["row"])];
      const held = were.has(offer["id"]) ? this.#before.get(id) : typeof row["section"] === "string" && this.#answer(row);
      return held ? [[id, held]] : [];
    });
    this.#before = new Map(before);
    this.#offers = offers;
  }

  observeQuests(data: unknown): void {
    this.#quests = asRow(data);
  }

  get #standing(): readonly Row[] {
    return this.#offers.filter((offer) => !this.#dismissed.has(said(offer["id"])));
  }

  /** The sections to ask for. Each new list asks again, since the one who made an offer can have come just now. */
  get shown(): readonly Shown[] {
    const pointed = this.#standing.map((offer) => asRow(offer["row"])).filter((row) => typeof row["section"] === "string");
    return pointed.map((row) => [said(row["feed"]), [said(row["section"])], asRow(row["params"]) as FeedParams]);
  }

  /** The newest first. */
  get buttons(): readonly OfferButton[] {
    return this.#standing.flatMap((offer) => {
      const answer = this.#answer(asRow(offer["row"]));
      const isRead = answer === null || answer !== this.#before.get(said(offer["id"]));
      return (isRead && offerButton(offer, answer)) || [];
    });
  }

  /** Whether this button still stands, with the same words. */
  has({ id, names }: OfferButton): boolean {
    return this.buttons.some((button) => button.id === id && button.names === names);
  }

  #answer(row: Row): Row | null {
    if (row["feed"] === QUESTS_FEED) return this.#quests;
    const view = this.feeds.view(said(row["feed"]), said(row["section"], WHOLE), asRow(row["params"]) as FeedParams);
    return view.state === "data" ? view.frame : null;
  }

  /** Takes the buttons on the screen away, each until its offer has another id. */
  dismiss(): void {
    this.#dismissed = new Set([...this.#dismissed, ...this.buttons.map(({ id }) => id)]);
  }

  /** A new login: the first frame of the connection says what stands. */
  connected(): void {
    this.#offers = [];
    this.#quests = null;
    this.#isTold = false;
  }

  /**
   * The server says who plays. The first list of a connection can come before that, and it stays. Without a new login,
   * the list of another character goes.
   */
  plays(player: string): void {
    if (player !== this.#player) {
      if (this.#isTold) this.connected();
      this.#dismissed = new Set();
    }
    this.#player = player;
    this.#isTold = true;
  }

  /** The player leaves the character. */
  clear(): void {
    this.connected();
    this.#dismissed = new Set();
  }
}
