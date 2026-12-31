// The fitting shop's counter and the Registry's end-user register (doc 53 unit CL.36): what `core_shop` of
// `port.industry` and `end_user` of `port.operations` say, and what the player may do there. The twins are Unity's
// `TacSimCoreDesk` and `cores.rs` of the terminal. All three make the same rows with the same words, and
// `fixtures/works_desk_words.json` holds them to that. The rules are those of `bayDesk.ts`.

import { gateButton, type GateButton } from "../stores/portFeeds.svelte";
import { act, type BayGroup, type BayLine, deed, icTime, line, price, priced } from "./bayDesk";
import { asRow, cutLine, listOf, numberIn, said, UNKNOWN, type Row } from "./worldFeeds";

/** The desk of `core_shop`. `nowIc` is the `now_ic` of the answer. */
export function coreDesk(section: unknown, nowIc: unknown): BayGroup[] {
  const shop = asRow(section);
  if (shop["record_unreadable"] === true) return [{ title: "The shop", lines: [line("The shop's records cannot be read.", true)] }];
  return [theShop(shop), classes(shop), inHand(shop), offers(shop, nowIc)].filter((group) => group.lines.length > 0);
}

function theShop(shop: Row): BayGroup {
  const place = shop["place_name"] === null ? "nobody can go there" : `at ${said(shop["place_name"])}`;
  const lines = [line(`${said(shop["shop_name"])}, ${place}.`)];
  if (shop["work_under_way"] === undefined) lines.push(line("What the counter does for you now is unknown."));
  if (shop["work_under_way"]) {
    const work = asRow(shop["work_under_way"]);
    lines.push(line(`The counter works for you: ${said(work["work_text"])}, ${said(work["stage_text"])}.`));
  }
  return { title: "The shop", lines };
}

function classes(shop: Row): BayGroup {
  const lines = listOf(shop["classes"])?.map((row) => {
    const [kind, cost, hours] = [said(row["class"]), price(row, "price", false), icTime(row["ic_hours"], "hour")];
    const gate = priced(gateButton(row, "can_buy"), cost);
    const names = deed(`Order a Class ${kind} core`, ` for ${cost}, made in ${hours}`, gate);
    return line(`Class ${kind}: ${cost}, made in ${hours}`, false, act("Order", names, `+core/buy ${kind} go`, gate));
  });
  return { title: "Cores to order", lines: lines ?? [line("What the shop makes is unknown.")] };
}

function inHand(shop: Row): BayGroup {
  const title = "Cores in your hands";
  const cores = listOf(shop["cores"]);
  if (cores === null) return { title, lines: [line("Which cores you hold is unknown.")] };
  if (cores.length === 0) return { title, lines: [line("You hold no core.")] };
  return { title, lines: cores.flatMap((core) => [sale(core), ...fits(core, shop["fit"])]) };
}

function sale(core: Row): BayLine {
  const id = said(core["core_id"]);
  const credit = price(core, "sale_credit", false);
  const gate = priced(gateButton(core, "can_sell"), credit);
  // It is null while the shop would not buy it.
  const pays = core["sale_credit_minor"] === null ? "nothing now" : credit;
  const sell = act("Sell", deed(`Sell core ${id} to the shop`, ` for ${credit}`, gate), `+core/sell ${id}=go`, gate);
  return line(`${said(core["core_name"])} (${id}), Class ${said(core["class"])}: the shop pays ${pays}`, false, sell);
}

function fits(core: Row, section: unknown): BayLine[] {
  if (section === undefined) return [line("What a fitting costs is unknown.")];
  if (section === null) return [];
  const fit = asRow(section);
  const hulls = listOf(fit["hulls"]);
  const cost = price(fit, "fee", false);
  const id = said(core["core_id"]);
  const time = icTime(core["fit_ic_hours"], "hour");
  if (hulls === null) return [line("Which of your hulls stand at the shop is unknown.")];
  if (hulls.length === 0) {
    // To one who does not stand there no hull is told, and the gate says why.
    return [line(`A fitting costs ${cost} and takes ${time}. ${gateButton(fit, "can_fit").reason ?? "No hull of yours stands at the shop."}`)];
  }
  return hulls.map((hull) => {
    const name = `${said(hull["hull_name"])} (${said(hull["hull_id"])})`;
    const gate = priced(gateButton(hull, "can_fit"), cost);
    const names = deed(`Fit core ${id} to ${name}`, ` for ${cost}, in ${time}`, gate);
    return line(`Fit it to ${name}: ${cost}, ${time}`, false, act("Fit", names, `+core/fit ${id}=${said(hull["hull_id"])} go`, gate));
  });
}

function offers(shop: Row, nowIc: unknown): BayGroup {
  const title = "Private offers";
  const list = shop["offers"];
  const rows = listOf(list);
  if (rows === null) return { title, lines: [line("Which offers stand is unknown.")] };
  const lines = rows.map((offer) => offerLine(offer, nowIc));
  if (asRow(list)["record_unreadable"] === true) lines.push(line("A record cannot be read, so there can be more.", true));
  else if (lines.length === 0) lines.push(line("No offer stands to you or from you."));
  const cut = cutLine(list);
  return { title, lines: cut ? [...lines, line(cut)] : lines };
}

function offerLine(offer: Row, nowIc: unknown): BayLine {
  const id = said(offer["object_id"]);
  const core = `core ${said(offer["core_id"])}`;
  const what = offer["hull_id"] === null ? core : `${said(offer["hull_name"])} (${said(offer["hull_id"])}) with ${core}`;
  const other = said(asRow(offer["counterparty"])["name"]);
  const cost = price(offer, "price", false);
  const [lapses, now] = [numberIn(offer["lapses_ic"]), numberIn(nowIc)];
  const left = icTime(lapses === null || now === null ? undefined : Math.max(0, Math.floor((lapses - now) / 86_400)), "day");
  const stands = `It stands for ${left} more.`;
  if (offer["role"] === "seller") {
    const cuts = `The venue takes ${price(offer, "venue_cut", false)} and the levy is ${price(offer, "levy", false)}, so you get ${price(offer, "seller_net", false)}.`;
    const withdraw = act("Withdraw", `Withdraw your offer of ${what} to ${other}`, `+core/offer ${id}=withdraw`, gateButton(offer, "can_withdraw"));
    return line(`You offer ${what} to ${other} for ${cost}. ${cuts} ${stands}`, false, withdraw);
  }
  // It names the terms that are shown here, so an offer with others is never paid for.
  const command = said(offer["accept_command"]);
  const gate = priced(gateButton(command === UNKNOWN ? {} : offer, "can_accept"), cost);
  const accept = act("Accept", deed(`Buy ${what} from ${other}`, ` for ${cost}`, gate), command, gate);
  return line(`${other} offers you ${what} for ${cost}. ${stands}`, false, accept);
}

/**
 * **The offer that the player writes**: a core in their hands, or a ship with the core that is fitted in her, to one
 * player for a price in credits. The gate of a core is in its row. Of a ship the server speaks when it is asked.
 */
export function offerAct(section: unknown, object: string, buyer: string, credits: string): BayLine {
  const text = "The buyer pays the price. The venue's cut and the levy are taken from it.";
  const [target, who, typed] = [object.trim(), buyer.trim(), credits.trim()];
  const id = /^\d+$/.test(target) ? `#${target}` : target;
  const minor = /^\d{1,9}(\.\d{1,2})?$/.test(typed) ? Math.round(Number(typed) * 100) : 0;
  const whole = id !== "" && who !== "" && minor > 0;
  const core = (listOf(asRow(section)["cores"]) ?? []).find((row) => row["core_id"] === id);
  const open: GateButton = { offered: true, disabled: false, reason: null };
  const gate = whole ? (core ? gateButton(core, "can_offer") : open) : { ...open, disabled: true, reason: "Name the core, the buyer and a price in credits." };
  const names = deed(`Offer ${id} to ${who}`, ` for ${(minor / 100).toFixed(2)}cr`, gate);
  return line(text, false, act("Offer", names, `+core/offer ${id}=${who} price=${minor}`, gate));
}

// ---- The register -------------------------------------------------------------------------------

/** Where the player stands with the Registry's Class III end users. The World window shows it too. */
export function registerDesk(section: unknown): BayGroup {
  const row = asRow(section);
  const account = `account #${said(row["entitlement_account_id"], UNKNOWN)}`;
  const title = "Class III end user";
  if (row["status"] === "registered") return { title, lines: [line(`You are registered as a Class III end user, ${account}.`)] };
  if (row["status"] === "suspended") {
    return { title, lines: [line(`The Registry has suspended your registration as a Class III end user, ${account}.`, true)] };
  }
  if (row["status"] !== "unlisted") return { title, lines: [line(`Your standing with the Registry is ${said(row["status"], UNKNOWN)}.`)] };
  const fee = price(row, "fee", false);
  const gate = priced(gateButton(row, "can_apply"), fee);
  const names = deed("Register as a Class III end user", ` for ${fee}, once`, gate);
  const text = `You are not registered as a Class III end user, so no shop makes you a Class III core. It costs ${fee}, once.`;
  return { title, lines: [line(text, false, act("Register", names, "+enduser/apply go", gate))] };
}
