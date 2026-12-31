// What the Squad window shows of the relay foundry and of the relief cruiser (doc 53 unit CL.59), from
// `port.network`, as `docs/interface/08-panel-feeds.md` describes it. **How many private pairs there are is a secret,
// and where the other half of a pair stands is one too:** a player who is no official reads no count, and no line here
// says a word about a half that is not theirs. The twins are `TacSimFoundryFeeds.cs` and the terminal's
// `squad_desk/foundry.rs`.

import { fmtDuration } from "../render";
import { gateButton } from "../stores/portFeeds.svelte";
import {
  buildRelayFleetConsentCommand,
  buildRelayFleetFundCommand,
  buildRelayFleetRefitCommand,
  buildRelayFleetRemoveCommand,
  buildRelayPairCargoCommand,
  buildRelayPairCollectCommand,
  buildRelayPairDiscoverCommand,
  buildRelayPairStockCommand,
} from "./relayFoundryAndMuster";
import { type Act, actOf } from "./squadFeeds";
import { icRate } from "./icRate.svelte";
import { asRow, listOf, numberIn, said, UNKNOWN, type Row } from "./worldFeeds";

/** The sections that each act here can change. The first is never null, so an act waits for that one. */
export const FOUNDRY_SECTIONS = ["relay_foundry", "relay_fleet"] as const;

export interface FoundryCard {
  title: string;
  state: string;
  tone: "accent" | "warn" | "";
  lines: string[];
  acts: FoundryAct[];
}

/** An act, and what it does for its second press: "" when one press sends it. */
export interface FoundryAct extends Act {
  names: string;
}

const once = (act: Act): FoundryAct => ({ ...act, names: "" });

/** One of two texts, or `what` with "unknown" when the server did not say. */
const whether = (value: unknown, yes: string, no: string, what: string): string =>
  value === true ? yes : value === false ? no : `${what}: ${UNKNOWN}`;

// ---- The foundry --------------------------------------------------------------------------------

export function foundryCard(foundry: unknown): FoundryCard {
  const row = asRow(foundry);
  const title = said(row["facility_name"], "The lunar relay foundry");
  if (row["is_commissioned"] === false) {
    return { title, state: "not commissioned yet", tone: "warn", lines: [], acts: [] };
  }
  const ready = row["is_ready"];
  return {
    title,
    state: whether(ready, "in service", "needs repair", "state"),
    tone: ready === true ? "accent" : ready === false ? "warn" : "",
    lines: [
      `It stands at ${said(row["place_name"], "a place that is gone")}, and ${said(asRow(row["owner"])["name"], "nobody")} runs it.`,
      ...countLines(row["blanks"]),
    ],
    acts: [
      {
        ...actOf("Issue Stock", gateButton(row, "can_issue_stock"), buildRelayPairStockCommand()),
        names: "the foundry issues its starting blanks once",
      },
    ].filter((act) => act.offered),
  };
}

/** The counts are for an official who stands there. For everybody else they are null, and nothing stands here. */
function countLines(blanks: unknown): string[] {
  if (blanks === null) return [];
  const row = asRow(blanks);
  if (row["record_unreadable"] === true) return ["The counts of the foundry cannot be read."];
  const limit = said(row["limit"]);
  return [
    `Blanks: ${said(row["received"])} received, ${said(row["issued"])} of ${limit} issued.`,
    `Pairs made: ${said(row["fabricated"])} of ${limit}.`,
    whether(
      row["stock_issued"],
      "The starting blanks are issued.",
      "The starting blanks are not issued yet.",
      "Whether the starting blanks are issued",
    ),
  ];
}

/** The player's own pairs, and under each their own halves of it. */
export function pairCards(foundry: unknown): FoundryCard[] {
  return (listOf(asRow(foundry)["pairs"]) ?? []).flatMap((pair) => {
    const order = said(pair["work_order"]);
    const state = said(pair["state"]);
    const collect = actOf("Collect", gateButton(pair, "can_collect"), buildRelayPairCollectCommand(order));
    return [
      {
        title: `Pair ${order}`,
        state: state === "to_collect" ? "waits for you at the foundry" : state,
        tone: state === "to_collect" ? ("accent" as const) : ("" as const),
        lines: [],
        // The server sends null once there is nothing left to collect.
        acts: collect.offered ? [once(collect)] : [],
      },
      ...(listOf(pair["halves"]) ?? []).map(halfCard),
    ];
  });
}

/** A half has the one act of where it is, and none while it stands installed. */
function halfCard(half: Row): FoundryCard {
  const id = said(half["id"]);
  const [aboard, installed] = [half["is_aboard"], half["is_installed"]];
  const place = said(half["place_name"], "a place that is gone");
  const load = aboard !== true;
  const act = actOf(
    load ? "Load" : "Unload",
    gateButton(half, load ? "can_load" : "can_unload"),
    buildRelayPairCargoCommand(load, id),
  );
  return {
    title: `Your half ${id}`,
    state: whether(installed, "installed", aboard === true ? "aboard" : "not installed", "installed"),
    tone: installed === true ? "accent" : "",
    lines: [aboard === true ? `Aboard the ${place}.` : `At ${place}.`],
    acts: installed === true ? [] : [once(act)],
  };
}

/** The halves that stand installed where the player is, whoever's they are. Nothing here says whose. */
export const mountCards = (foundry: unknown): FoundryCard[] =>
  (listOf(asRow(foundry)["mounts_here"]) ?? []).map((mount) => ({
    title: said(mount["name"], "A relay half"),
    state: "installed here",
    tone: "",
    lines: [
      "Discover files what you see here as intelligence.",
      "The first discovery of a pair also puts it in the public chronicle for good, with your name, and advances the Concord's campaign against private pairs.",
    ],
    acts: [
      {
        ...actOf("Discover", gateButton(mount, "can_discover"), buildRelayPairDiscoverCommand(said(mount["half_id"]))),
        names: "puts this pair in the public chronicle for good, with your name",
      },
    ],
  }));

// ---- The relief cruiser -------------------------------------------------------------------------

export function fleetCard(fleet: unknown, frame: Row): FoundryCard {
  const row = asRow(fleet);
  const hull = said(row["hull_name"]);
  const payments = asRow(row["payments"]);
  const [needed, unit] = [said(payments["needed"]), said(payments["unit_text"])];
  const lines = [
    `Payments: ${said(payments["made"])} of ${needed}, ${unit} each.${nextPayment(payments, frame)}`,
    whether(
      row["consent_given"],
      "The Postmaster has consented.",
      "The Postmaster has not consented yet.",
      "Whether the Postmaster has consented",
    ),
    pairLine(row),
  ];
  const relays = row["is_relaying"];
  // Null: whether she relays is not for this player.
  if (relays !== null) lines.push(whether(relays, "She relays now.", "She does not relay now.", "Whether she relays"));
  if (row["repair_text"] !== null) lines.push(`The program stands still: ${said(row["repair_text"])}`);
  return {
    title: `A Half Afloat: the relief cruiser ${hull}`,
    state: `${said(row["steps_done"])} of ${said(row["step_count"])} steps`,
    tone: "accent",
    lines,
    acts: [
      {
        ...actOf("Fund Fleet", gateButton(row, "can_fund"), buildRelayFleetFundCommand()),
        names: `pledges ${needed} payments of ${unit} from the Fleet treasury, the first one now`,
      },
      {
        ...actOf("Postmaster Consent", gateButton(row, "can_consent"), buildRelayFleetConsentCommand()),
        names: "records the Postmaster's consent for good",
      },
      {
        ...actOf("Remove Pair", gateButton(row, "can_remove"), buildRelayFleetRemoveCommand()),
        names: `takes the relay pair out of the ${hull}, and she cannot relay until it is fitted again`,
      },
    ].filter((act) => act.offered),
  };
}

function pairLine(row: Row): string {
  if (row["is_refitted"] === true) {
    return whether(
      row["is_mounted"],
      "Her relay pair is mounted.",
      "Her relay pair has been taken out, and only that one can go back.",
      "Whether her relay pair is mounted",
    );
  }
  return whether(row["is_refitted"], "", "No relay pair has been fitted to her yet.", "Whether a relay pair has been fitted to her");
}

/** It is for those who act for the Fleet, and null for everybody else. */
function nextPayment(payments: Row, frame: Row): string {
  const [at, now] = [numberIn(payments["next_ic"]), numberIn(frame["now_ic"])];
  if (at === null || now === null) return "";
  return at > now ? ` The next one is due in ${fmtDuration((at - now) / icRate())}.` : " The next one is due now.";
}

/** The whole pairs of the cruiser's commander. The first one that is fitted stays hers: she takes no other. */
export function refitCards(fleet: unknown): FoundryCard[] {
  const row = asRow(fleet);
  return (listOf(row["refits"]) ?? []).map((pair) => {
    const order = said(pair["work_order"]);
    const act = actOf("Refit", gateButton(pair, "can_refit"), buildRelayFleetRefitCommand(order));
    const binds = `binds pair ${order} to the ${said(row["hull_name"])} for good`;
    return {
      title: `Pair ${order}`,
      state: "both halves are yours",
      tone: "",
      lines: [],
      acts: [{ ...act, names: row["is_refitted"] === true ? "" : binds }],
    };
  });
}
