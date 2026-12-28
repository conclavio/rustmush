// What a port or a mining site is, and why a pilot goes there. The server gives it with each row that stands for one, in
// `port.passage`, `body.ground` and `sky.chart`. Null for a place that has no text, and from an older server.

import { asRow } from "./worldFeeds";

export interface PlaceAbout {
  /** A few words, for a row of a list. */
  kind: string;
  about: string;
  why: string;
}

export function placeAbout(value: unknown): PlaceAbout | null {
  const { kind, about, why } = asRow(value);
  return typeof kind === "string" && typeof about === "string" && typeof why === "string" ? { kind, about, why } : null;
}
