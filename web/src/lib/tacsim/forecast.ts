// What the server says that a buy or a sale of a sailing plan would do now. The filed plan and the one that is about to be
// filed say it in the same words.

import { asRow, numberIn, said, UNKNOWN, type Row } from "./worldFeeds";

/** What `+ship/plan` says that a buy or a sale would do now. */
export function forecastWords(row: Row): string {
  if (row["forecast"] === null) return "";
  const it = asRow(row["forecast"]);
  if (it["units"] === undefined) return `As things stand: ${UNKNOWN}`;
  const cut = said(it["cut_by_text"]);
  // Why the step is not carried out. Otherwise it names what runs short.
  if (cut.startsWith("it would ")) return `As things stand, ${cut}`;
  const verb = asRow(row["what"])["kind"] === "sell" ? "sell" : "buy";
  const side = verb === "sell" ? "to" : "from";
  const traded =
    it["unit_price_text"] === null
      ? "nothing"
      : `${said(it["units"])} at ${said(it["unit_price_text"])} each ${side} ${said(it["vendor_name"], UNKNOWN)}`;
  return `As things stand, it would ${verb} ${traded}${cut ? `, cut by ${cut}` : ""}.`;
}
