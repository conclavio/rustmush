/**
 * What the player may order on the bridge, read from the `orders` of `space.cockpit` (doc 53 unit CL.8e,
 * Q-53-1). The server answers each row with the check of the command itself, so a control asks for its
 * line here and works nothing out by itself. The rows are described in
 * `docs/interface/08-panel-feeds.md`, "What the reader may order". Unity (`TacSimSpaceOrders.cs`) and the
 * terminal (`space_orders.rs`) hold the same rule, and all three read `fixtures/space/bridge_orders.json`
 * in their tests.
 */
import { gateButton, type GateButton } from "$lib/stores/portFeeds.svelte";

type Json = Record<string, unknown>;

const OPEN: GateButton = { offered: true, disabled: false, reason: null };
/** No frame has come, or this one could not judge the order. */
const UNKNOWN: GateButton = { offered: true, disabled: true, reason: "The server did not say whether you can." };
/** The frame has no such order: it makes no sense for the player now. */
const NO_SUCH_ORDER: GateButton = { offered: false, disabled: true, reason: "There is no such order to give now." };

/** The rows that stand for one whole line. The plain row of the same command says nothing of them. */
const WHOLE_LINES = ["+helm/thrust 0", "+tac/lock off", "+helm/tow release"];
/** These only read, so they have no row. */
const READS = ["+helm/status", "+tac/status", "+mine", "+mine/status"];

function asObj(value: unknown): Json | null {
  return typeof value === "object" && value !== null && !Array.isArray(value) ? (value as Json) : null;
}

/** The control of `line`, one order of the bridge. `frame` is the last `space.cockpit`, or null. */
export function spaceOrderGate(frame: unknown, line: string): GateButton {
  const [command = "", ...picked] = line.trim().split(/\s+/);
  const rest = picked.join(" ");
  if (READS.includes(command)) return OPEN;
  const root = asObj(frame);
  const rows = root?.["orders"];
  if (!root || !Array.isArray(rows)) return UNKNOWN;
  // These two have their answer in `bridge`, and so no row.
  const bridge = asObj(root["bridge"]);
  if (command === "+helm/guidance" && (rest === "intercept" || rest === "match")) {
    return bridge ? gateButton(bridge, `can_${rest}`) : NO_SUCH_ORDER;
  }
  if (command === "+helm/station" && rest === "off") return bridge?.["assigned"] === true ? OPEN : NO_SUCH_ORDER;

  const named = (order: string) => rows.map(asObj).find((row) => row?.["order"] === order);
  let row: Json | null | undefined;
  if (command === "+helm/dock" && /^(abort|tape|DOCK)\b/.test(rest)) row = named("+helm/dock abort");
  else if (WHOLE_LINES.includes(`${command} ${rest}`)) row = named(`${command} ${rest}`);
  else row = named(command) ?? (isDerelict(root, rest) ? named(`${command} derelict`) : null);
  if (!row) return NO_SUCH_ORDER;
  if (typeof row["can_give"] !== "boolean") return UNKNOWN;
  const lines = root["order_refusals"];
  const reason: unknown = Array.isArray(lines) ? lines[Number(row["refusal"])] : null;
  return { offered: true, disabled: !row["can_give"], reason: typeof reason === "string" ? reason : null };
}

/** In a bubble `+helm/approach` and `+helm/dock` take a derelict and nothing else. */
function isDerelict(root: Json, id: string): boolean {
  const contacts = Array.isArray(root["contacts"]) ? root["contacts"].map(asObj) : [];
  return contacts.some(
    (contact) => contact?.["kind"] === "derelict" && String(contact["id"]).toLowerCase() === id.toLowerCase(),
  );
}
