// A server for tests of the windows that read the port feeds (doc 53 unit CL.20a). How it answers is in
// `recordedAnswers.ts`. Here are its samples, from disk.

import { readFileSync } from "node:fs";
import { resolve } from "node:path";

import { type Frame, RecordedAnswers } from "./recordedAnswers";

export { LATENCY_MS } from "./recordedAnswers";

/** One sample file, such as `port_fleet.json`. */
export function sample(file: string): Frame {
  const path = resolve(process.cwd(), "src/lib/fixtures/port", file);
  return JSON.parse(readFileSync(path, "utf8")) as Frame;
}

export class RecordedServer extends RecordedAnswers {
  constructor() {
    super(sample);
  }
}
