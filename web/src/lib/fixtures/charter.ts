// The charter for tests of the planners: the server's sample row of `coop`, and what a test changes in it (doc 53 unit CL.39).

import type { ParsedCoopStatement } from "../tacsim/economy";
import { coopStatement } from "../tacsim/treasury";
import file from "./port/port_finance.json";

/** `cash` is what the account that pays the buyout has to spend. */
export function charter(over: Record<string, unknown> = {}, cash = 0): ParsedCoopStatement {
  const row = { ...file.coop, ...over };
  return coopStatement(row, { id: row.credit_account_id, available_minor: cash });
}
