/**
 * Wave W: Pure state folders, parsers, and safe command builders for Player Worldgen Site Builder:
 * `+build`, `+build/status`, `+build/place`, `+build/show`, `+build/answer`, `+build/feedback`,
 * `+build/go`, `+build/withdraw`.
 */

export interface BuildProposalRow {
  id: string;
  status: string;
  summary: string;
}

export interface BuildProposalQuestion {
  number: number;
  text: string;
  answer: string;
  unanswered: boolean;
}

export interface BuildProposalDetail {
  id: string;
  status: string;
  author: string;
  meta: string;
  brief: string;
  packLine: string;
  nextHint: string;
  blockingFindings: number;
  findings: string[];
  questions: BuildProposalQuestion[];
  feedback: string[];
}

export type BuildStreamMode =
  | "none"
  | "status_list"
  | "detail_body"
  | "detail_findings"
  | "detail_questions"
  | "detail_feedback";

export interface WorldgenBuilderState {
  hasStatusData: boolean;
  statusNotice: string;
  proposals: BuildProposalRow[];
  selected: BuildProposalDetail | null;
  stream: BuildStreamMode;
}

export function emptyWorldgenBuilderState(): WorldgenBuilderState {
  return {
    hasStatusData: false,
    statusNotice: "",
    proposals: [],
    selected: null,
    stream: "none",
  };
}

function grp(m: RegExpMatchArray, i: number): string {
  return (m[i] ?? "").trim();
}

function normalizeId(raw: string | null | undefined): string | null {
  const m = (raw ?? "").trim().match(/(\d+)/);
  return m && m[1] ? m[1] : null;
}

function sanitizeWord(raw: string | null | undefined, maxLen: number): string {
  const cleaned = (raw ?? "").replace(/[\r\n=]+/g, " ").trim().split(/\s+/)[0] ?? "";
  return cleaned.length > maxLen ? cleaned.slice(0, maxLen) : cleaned;
}

function sanitizeText(raw: string | null | undefined, maxLen: number): string {
  const cleaned = (raw ?? "").replace(/[\r\n]+/g, " ").trim();
  return cleaned.length > maxLen ? cleaned.slice(0, maxLen).trim() : cleaned;
}

export function buildProposalPlaceCommand(
  kind: string,
  whereOpt: string | null | undefined,
  prose: string,
): string | null {
  const k = sanitizeWord(kind, 24);
  const p = sanitizeText(prose, 400);
  if (!k || !p) return null;
  const w = sanitizeText(whereOpt, 48).replace(/=/g, "").trim();
  return w ? `+build/place ${k} ${w}=${p}` : `+build/place ${k}=${p}`;
}

export function buildProposalShowCommand(id: string): string | null {
  const n = normalizeId(id);
  return n ? `+build/show ${n}` : null;
}

export function buildProposalAnswerCommand(
  id: string,
  questionNum: number,
  answer: string,
): string | null {
  const n = normalizeId(id);
  const ans = sanitizeText(answer, 400);
  if (!n || !Number.isInteger(questionNum) || questionNum < 1 || !ans) return null;
  return `+build/answer ${n}/${questionNum}=${ans}`;
}

export function buildProposalFeedbackCommand(id: string, text: string): string | null {
  const n = normalizeId(id);
  const fb = sanitizeText(text, 400);
  if (!n || !fb) return null;
  return `+build/feedback ${n}=${fb}`;
}

export function buildProposalGoCommand(id: string): string | null {
  const n = normalizeId(id);
  return n ? `+build/go ${n}` : null;
}

export function buildProposalWithdrawCommand(id: string): string | null {
  const n = normalizeId(id);
  return n ? `+build/withdraw ${n}` : null;
}

const STATUS_HEADER_RE = /^(\d+)\s+proposal\(s\):$/i;
// The server parts these fields with " — " (`proposal.rs`). A field may hold a hyphen, as in Mary-Ann.
const STATUS_ROW_RE = /^(\d+) — (.+?) — (.+)$/;
const DETAIL_HEADER_RE = /^Proposal (\d+) — (.+?) — by (.+?) — (.+)$/;
const FINDINGS_HEADER_RE = /^findings\s+\((\d+)\s+blocking\):$/i;
const QUESTION_ROW_RE = /^(\d+)\.\s+(.+?)\s+[—-]+\s+(.+)$/;

function foldLine(
  state: WorldgenBuilderState,
  rawLine: string,
): { next: WorldgenBuilderState; changed: boolean } {
  if (!rawLine || !rawLine.trim()) return { next: state, changed: false };
  const deepIndented = rawLine.startsWith("    ");
  const indented = rawLine.startsWith("  ");
  const trimmed = rawLine.trim();

  if (trimmed === "No proposals of yours.") {
    return {
      next: {
        ...state,
        hasStatusData: true,
        proposals: [],
        statusNotice: trimmed,
        stream: "none",
      },
      changed: true,
    };
  }

  if (STATUS_HEADER_RE.test(trimmed)) {
    return {
      next: {
        ...state,
        hasStatusData: true,
        proposals: [],
        statusNotice: "",
        stream: "status_list",
      },
      changed: true,
    };
  }

  const dh = trimmed.match(DETAIL_HEADER_RE);
  if (dh) {
    return {
      next: {
        ...state,
        selected: {
          id: grp(dh, 1),
          status: grp(dh, 2),
          author: grp(dh, 3),
          meta: grp(dh, 4),
          brief: "",
          packLine: "",
          nextHint: "",
          blockingFindings: 0,
          findings: [],
          questions: [],
          feedback: [],
        },
        stream: "detail_body",
      },
      changed: true,
    };
  }

  if (indented && state.stream === "status_list") {
    const sr = trimmed.match(STATUS_ROW_RE);
    if (sr) {
      return {
        next: {
          ...state,
          proposals: [
            ...state.proposals,
            { id: grp(sr, 1), status: grp(sr, 2), summary: grp(sr, 3) },
          ],
        },
        changed: true,
      };
    }
  }

  if (
    indented &&
    state.selected !== null &&
    (state.stream === "detail_body" ||
      state.stream === "detail_findings" ||
      state.stream === "detail_questions" ||
      state.stream === "detail_feedback")
  ) {
    const sel = state.selected;
    if (!deepIndented) {
      const fh = trimmed.match(FINDINGS_HEADER_RE);
      if (fh) {
        return {
          next: {
            ...state,
            selected: { ...sel, blockingFindings: Number.parseInt(grp(fh, 1), 10) || 0 },
            stream: "detail_findings",
          },
          changed: true,
        };
      }
      if (trimmed === "questions:") {
        return { next: { ...state, stream: "detail_questions" }, changed: true };
      }
      if (trimmed === "feedback:") {
        return { next: { ...state, stream: "detail_feedback" }, changed: true };
      }
      if (
        trimmed.toLowerCase().startsWith("brief:") ||
        trimmed.toLowerCase().startsWith("request ") ||
        trimmed.toLowerCase().startsWith("reconceptualizing ")
      ) {
        return {
          next: { ...state, selected: { ...sel, brief: trimmed }, stream: "detail_body" },
          changed: true,
        };
      }
      if (trimmed.toLowerCase().startsWith("pack ")) {
        return {
          next: { ...state, selected: { ...sel, packLine: trimmed }, stream: "detail_body" },
          changed: true,
        };
      }
      if (trimmed.toLowerCase().startsWith("next:")) {
        return {
          next: {
            ...state,
            selected: { ...sel, nextHint: trimmed.slice(5).trim() },
            stream: "detail_body",
          },
          changed: true,
        };
      }
    } else {
      if (state.stream === "detail_findings") {
        return {
          next: { ...state, selected: { ...sel, findings: [...sel.findings, trimmed] } },
          changed: true,
        };
      }
      if (state.stream === "detail_questions") {
        const qm = trimmed.match(QUESTION_ROW_RE);
        if (qm) {
          const answer = grp(qm, 3);
          return {
            next: {
              ...state,
              selected: {
                ...sel,
                questions: [
                  ...sel.questions,
                  {
                    number: Number.parseInt(grp(qm, 1), 10) || 1,
                    text: grp(qm, 2),
                    answer,
                    unanswered: !answer || answer.toLowerCase() === "(unanswered)",
                  },
                ],
              },
            },
            changed: true,
          };
        }
      }
      if (state.stream === "detail_feedback") {
        return {
          next: {
            ...state,
            selected: {
              ...sel,
              feedback: [...sel.feedback, trimmed.replace(/^-+\s*/, "").trim()],
            },
          },
          changed: true,
        };
      }
    }
  }

  if (
    trimmed.startsWith("Proposal ") &&
    /\b(?:withdrawn|queued|built|answered)\b/i.test(trimmed)
  ) {
    return { next: { ...state, statusNotice: trimmed, stream: "none" }, changed: true };
  }

  if (!indented && state.stream !== "none") {
    return { next: { ...state, stream: "none" }, changed: false };
  }
  return { next: state, changed: false };
}

export function foldWorldgenBuilderOutput(
  state: WorldgenBuilderState,
  text: string,
): { next: WorldgenBuilderState; changed: boolean } {
  if (!text) return { next: state, changed: false };
  let cur = state;
  let changed = false;
  for (const line of text.replace(/\r\n/g, "\n").split("\n")) {
    const res = foldLine(cur, line);
    cur = res.next;
    if (res.changed) changed = true;
  }
  return { next: cur, changed };
}
