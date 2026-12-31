// What an author asks of the Registry from the Mind Workshop (doc 53 unit CL.36): to rate a saved revision, to file it,
// to file a newer one on the line of a filed mind, and to look at hulls that may run the author's mind. Each is one typed
// request (doc 53 unit CL.23). The twins are Unity's `TacSimMindRegistry` and `mind_registry.rs` of the terminal, and
// `fixtures/mind_registry_words.json` holds the three to the same requests and the same words.

import type { MindRequest } from "./proto";

export type RegistryKind = "rate" | "file" | "update" | "claim";

/** What the player typed. */
export interface RegistryForm {
  /** The mind that is open, by its name in the library. */
  name: string;
  /** A saved revision: its number, its version label or its digest. */
  revision: string;
  /** The charter's name, "" for the mind's own. */
  charter: string;
  /** The number of a filed mind. */
  filed: string;
  /** The hulls of a claim, as `#77 #91`. */
  hulls: string;
  text: string;
}

export interface RegistryAct {
  request: MindRequest;
  /** What the second press does, and "" for an act that costs nothing and ends nothing: that one goes out at once. */
  names: string;
}

/** The most hulls of one claim (mush-proto `MAX_MIND_CLAIM_HULLS`). */
const MOST_HULLS = 8;
const FEE = "The Registry takes its filing fee, and the server does not say how much that is";

export const NO_REVISION = "Open a mind of yours and name one of its saved revisions.";
export const NO_FILED = "Enter the number of the filed mind.";
export const NO_HULLS = "Name one to eight hulls by number, as #77 #91.";
export const NO_CLAIM = "Write what you claim.";

const numberOf = (word: string): number | null => {
  const digits = /^#?(\d{1,15})$/.exec(word)?.[1];
  return digits === undefined || Number(digits) === 0 ? null : Number(digits);
};

/** The request of this act, or what the player has yet to enter. */
export function registryAct(kind: RegistryKind, form: RegistryForm): RegistryAct | string {
  const [name, revision, charter, text] = [form.name, form.revision, form.charter, form.text].map((word) => word.trim()) as [string, string, string, string];
  if (kind === "claim") {
    const hulls = form.hulls.split(/[\s,]+/).filter((word) => word !== "").map(numberOf);
    if (hulls.length === 0 || hulls.length > MOST_HULLS || hulls.includes(null)) return NO_HULLS;
    if (text === "") return NO_CLAIM;
    const named = hulls.map((hull) => `#${hull}`).join(", ");
    return {
      request: { op: "claim", hulls: hulls as number[], text },
      names: `Claim that ${named} may run your mind. The Registry may inspect them, and the claim confirms nothing`,
    };
  }
  if (name === "" || revision === "" || /[@=]/.test(name + revision)) return NO_REVISION;
  const reference = `${name}@${revision}`;
  if (kind === "rate") return { request: { op: "rate", name, revision }, names: "" };
  if (kind === "file") {
    return {
      request: { op: "file", name, revision, charter_name: charter === "" ? null : charter },
      names: `File ${reference} under the charter ${charter === "" ? name : charter}. ${FEE}`,
    };
  }
  const filed = numberOf(form.filed.trim());
  if (filed === null) return NO_FILED;
  return { request: { op: "update", filed, name, revision }, names: `File ${reference} on the line of filed mind ${filed}. ${FEE}` };
}
