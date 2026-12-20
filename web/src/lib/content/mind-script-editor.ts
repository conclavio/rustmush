// Static Rhai Mind Script analyzer, Class I / II / III core op-budget estimator,
// D-UM-25/30 sandbox guardrail checker, and starter doctrine templates for `minds/*.rhai`.

export interface CoreClassFit {
  coreClass: "I" | "II" | "III";
  label: string;
  opsCeiling: number;
  tickIntervalS: number;
  memoryKeyLimit: number;
  lineToLimit: number;
  utilizationPct: number;
  fits: boolean;
}

export interface MindScriptAnalysis {
  lineCount: number;
  byteCount: number;
  hasThinkFn: boolean;
  loopCount: number;
  branchCount: number;
  functions: string[];
  memoryKeys: string[];
  cardParams: string[];
  forbiddenSymbols: string[];
  apiCalls: string[];
  unknownCalls: string[];
  traceTags: string[];
  estimatedOps: number;
  coreFits: CoreClassFit[];
  recommendedClass: "I" | "II" | "III" | "exceeds";
  warnings: string[];
}

export const MIND_SANDBOX_MAX_FUNCTIONS = 32;
export const MIND_SANDBOX_MAX_MEMORY_KEY_CHARS = 24;
export const MIND_SANDBOX_MAX_MEMORY_KEYS_CLASS_III = 128;

/** Exact free-function host API registered in `crates/tacsim/src/minds/mod.rs:1309-1377`. */
export const KNOWN_MIND_APIS = [
  "space",
  "space_contact",
  "space_mount",
  "course",
  "course_of",
  "arm",
  "disarm",
  "startup",
  "lock",
  "fire",
  "emcon",
  "hold",
  "goto",
  "goto_off",
  "helm",
  "speed",
  "slots",
  "t_ms",
  "lands_ms",
  "decide_ms",
  "repath_ms",
  "cell_cm",
  "leash_cells",
  "station_cells",
  "screen_half_arc_mdeg",
  "stand_ticks",
  "exposure_front",
  "exposure_flank",
  "exposure_rear",
  "arrive_cells",
  "blocked",
  "cover",
  "ranges",
  "health_permille",
  "is_dry",
  "holds_a_hostile",
  "fight_limit_cm",
  "contact",
  "best_hostile",
  "line_to",
  "terrain_at",
  "spot_cell",
  "entry_cell",
  "entry_interior_cell",
  "far_entry_cell",
  "stand_off_cell",
  "patrol_step",
  "hold_arrived",
  "hold_contains",
  "hold_advance_arrived",
  "fall_back_to_waypoint",
  "would_overheat",
  "sin_m",
  "cos_m",
  "bearing_to",
  "range_to",
  "arc",
  "stand_off_want",
  "rand",
  "clamp",
  "isqrt",
  "trace",
] as const;

const KNOWN_MIND_API_SET = new Set<string>(KNOWN_MIND_APIS);

const RHAI_BUILTIN_AND_KEYWORDS = new Set<string>([
  "abs",
  "min",
  "max",
  "to_int",
  "to_float",
  "to_string",
  "type_of",
  "len",
  "print",
  "debug",
  "is_def_fn",
  "is_def_var",
  "exit",
  "take",
  "if",
  "while",
  "for",
  "switch",
  "return",
  "throw",
  "in",
  "let",
  "const",
  "fn",
  "private",
  "try",
  "catch",
]);

const FORBIDDEN_SANDBOX_CALLS = [
  "eval",
  "sleep",
  "parse_json",
  "Fn",
  "call",
  "curry",
];

const CARD_MAP_METHODS = new Set([
  "get",
  "len",
  "keys",
  "values",
  "contains",
  "is_empty",
  "clear",
]);

const CORE_TIERS: Array<{
  coreClass: "I" | "II" | "III";
  label: string;
  opsCeiling: number;
  tickIntervalS: number;
  memoryKeyLimit: number;
  lineToLimit: number;
}> = [
  { coreClass: "I", label: "Class I (Doctrine)", opsCeiling: 1500, tickIntervalS: 1.0, memoryKeyLimit: 32, lineToLimit: 2 },
  { coreClass: "II", label: "Class II (Line)", opsCeiling: 3000, tickIntervalS: 0.5, memoryKeyLimit: 64, lineToLimit: 4 },
  { coreClass: "III", label: "Class III (Command)", opsCeiling: 4500, tickIntervalS: 0.25, memoryKeyLimit: 128, lineToLimit: 6 },
];

/**
 * Strip `//` line comments and `/* ... *\/` block comments while preserving
 * string literals and line boundaries so static scanners never match prose.
 */
function stripComments(normalizedSource: string): {
  code: string;
  codeNoStrings: string;
  hasUnclosedBlockComment: boolean;
} {
  let out = "";
  let outNoStrings = "";
  let inString = false;
  let escaped = false;
  let inLineComment = false;
  let inBlockComment = false;
  const len = normalizedSource.length;

  for (let i = 0; i < len; i++) {
    const ch = normalizedSource[i]!;
    const next = i + 1 < len ? normalizedSource[i + 1] : "";

    if (inLineComment) {
      if (ch === "\n") {
        inLineComment = false;
        out += "\n";
        outNoStrings += "\n";
      }
      continue;
    }

    if (inBlockComment) {
      if (ch === "*" && next === "/") {
        inBlockComment = false;
        out += " ";
        outNoStrings += " ";
        i += 1;
      } else if (ch === "\n") {
        out += "\n";
        outNoStrings += "\n";
      }
      continue;
    }

    if (inString) {
      out += ch;
      if (escaped) {
        escaped = false;
        outNoStrings += ch === "\n" ? "\n" : " ";
      } else if (ch === "\\") {
        escaped = true;
        outNoStrings += " ";
      } else if (ch === '"') {
        inString = false;
        outNoStrings += '"';
      } else {
        outNoStrings += ch === "\n" ? "\n" : " ";
      }
      continue;
    }

    if (ch === '"') {
      inString = true;
      out += ch;
      outNoStrings += ch;
    } else if (ch === "/" && next === "/") {
      inLineComment = true;
      i += 1;
    } else if (ch === "/" && next === "*") {
      inBlockComment = true;
      out += " ";
      outNoStrings += " ";
      i += 1;
    } else {
      out += ch;
      outNoStrings += ch;
    }
  }

  return { code: out, codeNoStrings: outNoStrings, hasUnclosedBlockComment: inBlockComment };
}

/** Analyze a Rhai mind script for entry points, tactical APIs, functions, memory keys, card params, sandbox guardrails, and op-budget headroom. */
export function analyzeMindScript(source: string): MindScriptAnalysis {
  const normalized = source.replace(/\r\n/g, "\n");
  const lines = normalized.split("\n");
  const { code: codeOnly, codeNoStrings, hasUnclosedBlockComment } = stripComments(normalized);
  const codeLines = codeOnly.split("\n").filter((l) => l.trim().length > 0);
  const byteCount = new TextEncoder().encode(source).length;

  const functions: string[] = [];
  const fnRe = /\bfn\s+([A-Za-z_][A-Za-z0-9_]*)\s*\(/g;
  let m: RegExpExecArray | null = fnRe.exec(codeNoStrings);
  while (m !== null) {
    if (m[1] && !functions.includes(m[1])) functions.push(m[1]);
    m = fnRe.exec(codeNoStrings);
  }
  const hasThinkFn = functions.includes("think");

  const memoryKeys: string[] = [];
  const memRe = /\bthis\.([A-Za-z_][A-Za-z0-9_]*)\s*(?:=(?!=)|\+=|-=|\*=|\/=)/g;
  m = memRe.exec(codeNoStrings);
  while (m !== null) {
    if (m[1] && !memoryKeys.includes(m[1])) memoryKeys.push(m[1]);
    m = memRe.exec(codeNoStrings);
  }
  const memBracketRe = /\bthis\s*\[\s*"([^"]+)"\s*\]\s*(?:=(?!=)|\+=|-=|\*=|\/=)/g;
  m = memBracketRe.exec(codeOnly);
  while (m !== null) {
    if (m[1] && !memoryKeys.includes(m[1])) memoryKeys.push(m[1]);
    m = memBracketRe.exec(codeOnly);
  }

  const cardParams: string[] = [];
  const cardGetRe = /\b(?:card|c)\.get\s*\(\s*"([^"]+)"\s*\)/g;
  m = cardGetRe.exec(codeOnly);
  while (m !== null) {
    if (m[1] && !cardParams.includes(m[1])) cardParams.push(m[1]);
    m = cardGetRe.exec(codeOnly);
  }
  const cardBracketRe = /\b(?:card|c)\s*\[\s*"([^"]+)"\s*\]/g;
  m = cardBracketRe.exec(codeOnly);
  while (m !== null) {
    if (m[1] && !cardParams.includes(m[1])) cardParams.push(m[1]);
    m = cardBracketRe.exec(codeOnly);
  }
  const cardDotRe = /\bcard\.([A-Za-z_][A-Za-z0-9_]*)\b(?!\s*\()/g;
  m = cardDotRe.exec(codeNoStrings);
  while (m !== null) {
    if (m[1] && !CARD_MAP_METHODS.has(m[1]) && !cardParams.includes(m[1])) {
      cardParams.push(m[1]);
    }
    m = cardDotRe.exec(codeNoStrings);
  }

  const forbiddenSymbols: string[] = [];
  for (const sym of FORBIDDEN_SANDBOX_CALLS) {
    const re = new RegExp(`\\b${sym}\\s*\\(`);
    if (re.test(codeNoStrings)) forbiddenSymbols.push(sym);
  }
  if (/^\s*import\b/m.test(codeNoStrings) && !forbiddenSymbols.includes("import")) {
    forbiddenSymbols.push("import");
  }
  if (/^\s*export\b/m.test(codeNoStrings) && !forbiddenSymbols.includes("export")) {
    forbiddenSymbols.push("export");
  }

  const loopMatches = codeNoStrings.match(/\b(for|while|loop)\b/g);
  const loopCount = loopMatches ? loopMatches.length : 0;

  const branchMatches = codeNoStrings.match(/\b(if|else\s+if|switch)\b/g);
  const branchCount = branchMatches ? branchMatches.length : 0;

  const apiCalls: string[] = [];
  for (const api of KNOWN_MIND_APIS) {
    const re = new RegExp(`\\b${api}\\s*\\(`);
    if (re.test(codeNoStrings)) apiCalls.push(api);
  }

  const localFnSet = new Set(functions);
  const forbiddenSet = new Set(FORBIDDEN_SANDBOX_CALLS);
  const unknownCalls: string[] = [];
  const callRe = /\b([A-Za-z_][A-Za-z0-9_]*)\s*\(/g;
  m = callRe.exec(codeNoStrings);
  while (m !== null) {
    const name = m[1] ?? "";
    const matchIdx = m.index;
    // Inspect preceding non-whitespace character/token to skip method calls (`.foo(`), module calls (`stock::foo(`), and `fn foo(`.
    let p = matchIdx - 1;
    while (p >= 0 && /\s/.test(codeNoStrings[p]!)) p--;
    const prevChar = p >= 0 ? codeNoStrings[p]! : "";
    const isMethodOrModule = prevChar === "." || prevChar === ":";
    const isFnDecl =
      !isMethodOrModule &&
      p >= 1 &&
      codeNoStrings.slice(Math.max(0, p - 1), p + 1) === "fn" &&
      (p - 2 < 0 || !/[A-Za-z0-9_]/.test(codeNoStrings[p - 2]!));
    if (
      name &&
      !isMethodOrModule &&
      !isFnDecl &&
      !localFnSet.has(name) &&
      !KNOWN_MIND_API_SET.has(name) &&
      !RHAI_BUILTIN_AND_KEYWORDS.has(name) &&
      !forbiddenSet.has(name) &&
      !unknownCalls.includes(name)
    ) {
      unknownCalls.push(name);
    }
    m = callRe.exec(codeNoStrings);
  }

  const traceTags: string[] = [];
  const traceRe = /\btrace\s*\(\s*"([^"]+)"\s*\)/g;
  m = traceRe.exec(codeOnly);
  while (m !== null) {
    if (m[1] && !traceTags.includes(m[1])) traceTags.push(m[1]);
    m = traceRe.exec(codeOnly);
  }

  // Heuristic per-think op budget: base code lines * 8 + loop multiplier + API overhead
  const baseOps = codeLines.length * 8 + branchCount * 12 + apiCalls.length * 25;
  const loopWeight = loopCount === 0 ? 1 : 1 + loopCount * 0.85;
  const estimatedOps = Math.round(baseOps * loopWeight);

  const coreFits: CoreClassFit[] = CORE_TIERS.map((tier) => {
    const utilizationPct = Math.round((estimatedOps / tier.opsCeiling) * 1000) / 10;
    return {
      ...tier,
      utilizationPct,
      fits: estimatedOps <= tier.opsCeiling && memoryKeys.length <= tier.memoryKeyLimit,
    };
  });

  let recommendedClass: "I" | "II" | "III" | "exceeds" = "exceeds";
  for (const fit of coreFits) {
    if (fit.fits) {
      recommendedClass = fit.coreClass;
      break;
    }
  }

  const warnings: string[] = [];
  if (hasUnclosedBlockComment) {
    warnings.push("Unclosed /* block comment detected; script will fail compilation.");
  }
  if (!hasThinkFn) {
    warnings.push("Missing required `fn think(v, c)` entry point.");
  }
  if (/\bloop\s*\{/.test(codeNoStrings)) {
    warnings.push("Unbounded `loop {}` detected; prefer bounded `for` iteration over contacts/weapons.");
  }
  if (forbiddenSymbols.length > 0) {
    warnings.push(
      `Sandbox-disabled symbol(s) detected (${forbiddenSymbols.join(", ")}); script will fail seal or fault at runtime.`,
    );
  }
  if (unknownCalls.length > 0) {
    warnings.push(
      `Unknown host function call(s) not registered in runtime (${unknownCalls.join(", ")}).`,
    );
  }
  if (functions.length > MIND_SANDBOX_MAX_FUNCTIONS) {
    warnings.push(
      `Script defines ${functions.length} functions, exceeding the D-UM-25 sandbox limit (${MIND_SANDBOX_MAX_FUNCTIONS}).`,
    );
  }
  const longKeys = memoryKeys.filter((k) => k.length > MIND_SANDBOX_MAX_MEMORY_KEY_CHARS);
  if (longKeys.length > 0) {
    warnings.push(
      `Memory key(s) exceed ${MIND_SANDBOX_MAX_MEMORY_KEY_CHARS} chars (D-UM-30): ${longKeys.join(", ")}.`,
    );
  }
  if (memoryKeys.length > MIND_SANDBOX_MAX_MEMORY_KEYS_CLASS_III) {
    warnings.push(
      `Script writes ${memoryKeys.length} memory keys, exceeding Class III cap (${MIND_SANDBOX_MAX_MEMORY_KEYS_CLASS_III}).`,
    );
  }
  if (estimatedOps > 4500) {
    warnings.push(`Estimated ${estimatedOps} ops/think exceeds Class III ceiling (4,500 ops).`);
  }
  if (apiCalls.length === 0 && codeLines.length > 0) {
    warnings.push("No tactical host calls (`lock`, `fire`, `hold`, `trace`, etc.) detected.");
  }

  return {
    lineCount: lines.length,
    byteCount,
    hasThinkFn,
    loopCount,
    branchCount,
    functions,
    memoryKeys,
    cardParams,
    forbiddenSymbols,
    apiCalls,
    unknownCalls,
    traceTags,
    estimatedOps,
    coreFits,
    recommendedClass,
    warnings,
  };
}

export type MindStarterKind =
  | "picket"
  | "miner"
  | "escort"
  | "flanker"
  | "heavy_anchor"
  | "brawler_kiter";

/** Built-in starter Rhai templates for quick mind authoring. */
export function buildMindStarterTemplate(kind: MindStarterKind): string {
  if (kind === "flanker") {
    return [
      "// Ground flanker & screen skirmisher doctrine (Class I)",
      "fn think(v, c) {",
      "    let stand_off = c.get(\"stand_off_m\");",
      "    let retreat_hp = c.get(\"retreat_hp\");",
      "    if health_permille(v) < retreat_hp {",
      "        this.phase = \"retreat\";",
      "        fall_back_to_waypoint();",
      "        trace(\"flanker_fall_back\");",
      "        return;",
      "    }",
      "    let foe = best_hostile(v);",
      "    if foe != () {",
      "        this.phase = \"flank\";",
      "        lock(foe.id);",
      "        let goal = stand_off_cell(v, foe.id, stand_off);",
      "        if goal != () { goto(goal); }",
      "        if !would_overheat(v) { fire(0, 1); }",
      "        trace(\"flanker_engage\");",
      "        return;",
      "    }",
      "    this.phase = \"screen\";",
      "    hold();",
      "}",
    ].join("\n");
  }
  if (kind === "heavy_anchor") {
    return [
      "// Armored objective hold anchor doctrine (Class I)",
      "fn think(v, c) {",
      "    let hold_rad = c.get(\"hold_radius\");",
      "    let engage_m = c.get(\"engage_m\");",
      "    let spot = spot_cell(0);",
      "    if spot != () && !hold_contains(v, spot, hold_rad) {",
      "        this.anchored = false;",
      "        goto(spot);",
      "        trace(\"anchor_advance\");",
      "    } else {",
      "        this.anchored = true;",
      "        hold();",
      "    }",
      "    let foe = best_hostile(v);",
      "    if foe != () && range_to(v, foe.id) <= engage_m {",
      "        lock(foe.id);",
      "        if !would_overheat(v) { fire(0, 1); }",
      "        trace(\"anchor_fire\");",
      "    }",
      "}",
    ].join("\n");
  }
  if (kind === "brawler_kiter") {
    return [
      "// Standoff kiter with ammo & emission control doctrine (Class I)",
      "fn think(v, c) {",
      "    let stand_off = c.get(\"stand_off_m\");",
      "    let burst_cap = c.get(\"burst_cap\");",
      "    if is_dry(v) {",
      "        this.salvos = 0;",
      "        fall_back_to_waypoint();",
      "        trace(\"kiter_winchester\");",
      "        return;",
      "    }",
      "    let foe = best_hostile(v);",
      "    if foe != () {",
      "        emcon(true);",
      "        lock(foe.id);",
      "        let goal = stand_off_cell(v, foe.id, stand_off);",
      "        if goal != () { goto(goal); }",
      "        if range_to(v, foe.id) <= stand_off + 200 {",
      "            this.salvos = burst_cap;",
      "            fire(0, burst_cap);",
      "            trace(\"kiter_salvo\");",
      "        }",
      "        return;",
      "    }",
      "    emcon(false);",
      "    hold();",
      "}",
    ].join("\n");
  }
  if (kind === "miner") {
    return [
      "// Automated surface/belt mining doctrine (Class I)",
      "fn think(v, c) {",
      "    for row in v.contacts {",
      "        if row.relation == \"hostile\" && row.range_m < 2500 {",
      "            hold();",
      "            trace(\"miner_threat_evade\");",
      "            return;",
      "        }",
      "    }",
      "    trace(\"miner_cycle_clear\");",
      "}",
    ].join("\n");
  }
  if (kind === "escort") {
    return [
      "// Convoy escort point-defense doctrine (Class I)",
      "fn think(v, c) {",
      "    let foe = ();",
      "    for row in v.contacts {",
      "        if row.relation == \"hostile\" && row.reads_dead != true {",
      "            foe = row.id;",
      "            break;",
      "        }",
      "    }",
      "    if foe != () {",
      "        lock(foe);",
      "        for w in v.weapons {",
      "            let m = space_mount(v, w.id);",
      "            if m != () && m.state == \"ready\" && m.mode == \"offence\" {",
      "                fire(w.id, 1);",
      "            }",
      "        }",
      "        trace(\"escort_engage\");",
      "    }",
      "}",
    ].join("\n");
  }
  return [
    "// Patrol picket interception doctrine (Class I)",
    "fn think(v, c) {",
    "    for row in v.contacts {",
    "        if row.relation == \"hostile\" && row.reads_dead != true {",
    "            emcon(true);",
    "            lock(row.id);",
    "            trace(\"picket_lock_hostile\");",
    "            return;",
    "        }",
    "    }",
    "    hold();",
    "}",
  ].join("\n");
}

export type MindCallGraphFindingCode =
  | "DEAD_FUNCTION"
  | "WRITE_ONLY_MEMORY_KEY"
  | "UNINITIALIZED_MEMORY_READ"
  | "RECURSIVE_CALL_CYCLE"
  | "HIGH_CYCLOMATIC_COMPLEXITY";

export interface MindCallGraphFinding {
  severity: "error" | "warning";
  code: MindCallGraphFindingCode;
  symbol: string;
  message: string;
}

export interface MindCallGraphAuditReport {
  definedFunctions: string[];
  reachableFunctions: string[];
  deadFunctions: string[];
  callEdgeCount: number;
  maxCallDepth: number;
  hasRecursion: boolean;
  writtenMemoryKeys: string[];
  readMemoryKeys: string[];
  writeOnlyMemoryKeys: string[];
  uninitializedMemoryReads: string[];
  cyclomaticComplexity: number;
  lineToCallCount: number;
  qualityScore: number;
  qualityGrade: "A" | "B" | "C" | "D";
  findings: MindCallGraphFinding[];
}

interface ParsedFnSpan {
  name: string;
  declStart: number;
  openBraceIdx: number;
  closeBraceIdx: number;
  bodyMasked: string;
}

/**
 * Replace comment and string-literal interiors with spaces while preserving
 * exact string length and newline positions (1:1 character offset map).
 */
function maskCommentsAndStrings(normalizedSource: string): string {
  const len = normalizedSource.length;
  const out = new Array<string>(len);
  let inString = false;
  let escaped = false;
  let inLineComment = false;
  let inBlockComment = false;

  for (let i = 0; i < len; i++) {
    const ch = normalizedSource[i]!;
    const next = i + 1 < len ? normalizedSource[i + 1] : "";

    if (inLineComment) {
      if (ch === "\n") {
        inLineComment = false;
        out[i] = "\n";
      } else {
        out[i] = " ";
      }
      continue;
    }

    if (inBlockComment) {
      if (ch === "*" && next === "/") {
        inBlockComment = false;
        out[i] = " ";
        out[i + 1] = " ";
        i += 1;
      } else {
        out[i] = ch === "\n" ? "\n" : " ";
      }
      continue;
    }

    if (inString) {
      if (escaped) {
        escaped = false;
        out[i] = ch === "\n" ? "\n" : " ";
      } else if (ch === "\\") {
        escaped = true;
        out[i] = " ";
      } else if (ch === '"') {
        inString = false;
        out[i] = '"';
      } else {
        out[i] = ch === "\n" ? "\n" : " ";
      }
      continue;
    }

    if (ch === '"') {
      inString = true;
      out[i] = '"';
    } else if (ch === "/" && next === "/") {
      inLineComment = true;
      out[i] = " ";
      out[i + 1] = " ";
      i += 1;
    } else if (ch === "/" && next === "*") {
      inBlockComment = true;
      out[i] = " ";
      out[i + 1] = " ";
      i += 1;
    } else {
      out[i] = ch;
    }
  }
  return out.join("");
}

function parseFnSpans(normalizedSource: string, masked: string): ParsedFnSpan[] {
  const spans: ParsedFnSpan[] = [];
  const fnHdrRe = /\b(?:private\s+)?fn\s+([A-Za-z_][A-Za-z0-9_]*)\s*\([^)]*\)\s*\{/g;
  let m: RegExpExecArray | null = fnHdrRe.exec(masked);
  while (m !== null) {
    const name = m[1] ?? "";
    let declStart = m.index;
    while (declStart > 0 && (normalizedSource[declStart - 1] === " " || normalizedSource[declStart - 1] === "\t")) {
      declStart -= 1;
    }
    const openBraceIdx = m.index + m[0].length - 1;
    let depth = 0;
    let closeBraceIdx = -1;
    for (let i = openBraceIdx; i < masked.length; i++) {
      const ch = masked[i];
      if (ch === "{") depth += 1;
      else if (ch === "}") {
        depth -= 1;
        if (depth === 0) {
          closeBraceIdx = i;
          break;
        }
      }
    }
    if (name && closeBraceIdx > openBraceIdx) {
      spans.push({
        name,
        declStart,
        openBraceIdx,
        closeBraceIdx,
        bodyMasked: masked.slice(openBraceIdx + 1, closeBraceIdx),
      });
      fnHdrRe.lastIndex = closeBraceIdx + 1;
    }
    m = fnHdrRe.exec(masked);
  }
  return spans;
}

function extractLocalCallees(bodyMasked: string, definedSet: ReadonlySet<string>): string[] {
  const callees: string[] = [];
  const callRe = /\b([A-Za-z_][A-Za-z0-9_]*)\s*\(/g;
  let m: RegExpExecArray | null = callRe.exec(bodyMasked);
  while (m !== null) {
    const name = m[1] ?? "";
    if (name && definedSet.has(name)) {
      let p = m.index - 1;
      while (p >= 0 && /\s/.test(bodyMasked[p]!)) p--;
      const prevChar = p >= 0 ? bodyMasked[p]! : "";
      let isValidLocalCall = true;
      if (prevChar === ":") {
        isValidLocalCall = false;
      } else if (prevChar === ".") {
        // Allow `this.<fn>(...)` Rhai method-style helper calls; ignore other receivers
        let q = p - 1;
        while (q >= 0 && /\s/.test(bodyMasked[q]!)) q--;
        const beforeDot =
          q >= 3 &&
          bodyMasked.slice(q - 3, q + 1) === "this" &&
          (q - 4 < 0 || !/[A-Za-z0-9_]/.test(bodyMasked[q - 4]!));
        isValidLocalCall = beforeDot;
      } else if (
        p >= 1 &&
        bodyMasked.slice(p - 1, p + 1) === "fn" &&
        (p - 2 < 0 || !/[A-Za-z0-9_]/.test(bodyMasked[p - 2]!))
      ) {
        isValidLocalCall = false;
      }
      if (isValidLocalCall && !callees.includes(name)) {
        callees.push(name);
      }
    }
    m = callRe.exec(bodyMasked);
  }
  return callees;
}

/**
 * Audit a Rhai mind script's call-graph reachability from `fn think`, dead helper functions,
 * write-only vs uninitialized `this.*` memory keys, recursion cycles, and cyclomatic complexity.
 */
export function auditMindCallGraph(source: string): MindCallGraphAuditReport {
  const normalized = source.replace(/\r\n/g, "\n");
  const analysis = analyzeMindScript(source);
  const { code: codeOnly, codeNoStrings } = stripComments(normalized);
  const masked = maskCommentsAndStrings(normalized);
  const spans = parseFnSpans(normalized, masked);

  const definedFunctions: string[] = [];
  for (const sp of spans) {
    if (!definedFunctions.includes(sp.name)) definedFunctions.push(sp.name);
  }
  const definedSet = new Set(definedFunctions);

  const adj = new Map<string, string[]>();
  for (const fn of definedFunctions) adj.set(fn, []);
  for (const sp of spans) {
    const list = adj.get(sp.name)!;
    for (const callee of extractLocalCallees(sp.bodyMasked, definedSet)) {
      if (!list.includes(callee)) list.push(callee);
    }
  }

  let callEdgeCount = 0;
  for (const list of adj.values()) callEdgeCount += list.length;

  // Reachability BFS from `think`
  const reachableFunctions: string[] = [];
  if (definedSet.has("think")) {
    const visited = new Set<string>(["think"]);
    const queue: string[] = ["think"];
    while (queue.length > 0) {
      const cur = queue.shift()!;
      reachableFunctions.push(cur);
      for (const next of adj.get(cur) ?? []) {
        if (!visited.has(next)) {
          visited.add(next);
          queue.push(next);
        }
      }
    }
  }
  const reachableSet = new Set(reachableFunctions);
  const deadFunctions = definedFunctions.filter((fn) => !reachableSet.has(fn));

  // Cycle detection across all defined functions (3-color DFS)
  let hasRecursion = false;
  const color = new Map<string, number>(); // 0=unvisited, 1=visiting, 2=done
  const dfsCycle = (u: string): void => {
    color.set(u, 1);
    for (const v of adj.get(u) ?? []) {
      const c = color.get(v) ?? 0;
      if (c === 1) {
        hasRecursion = true;
      } else if (c === 0) {
        dfsCycle(v);
      }
    }
    color.set(u, 2);
  };
  for (const fn of definedFunctions) {
    if ((color.get(fn) ?? 0) === 0) dfsCycle(fn);
  }

  // Max simple call depth from `think`
  let maxCallDepth = 0;
  if (definedSet.has("think")) {
    const inPath = new Set<string>(["think"]);
    const dfsDepth = (u: string, depth: number): void => {
      if (depth > maxCallDepth) maxCallDepth = depth;
      for (const v of adj.get(u) ?? []) {
        if (!inPath.has(v)) {
          inPath.add(v);
          dfsDepth(v, depth + 1);
          inPath.delete(v);
        }
      }
    };
    dfsDepth("think", 0);
  }

  // Memory read vs write audit
  const writtenMemoryKeys = [...analysis.memoryKeys];
  const readMemoryKeys: string[] = [];
  const readDotRe = /\bthis\.([A-Za-z_][A-Za-z0-9_]*)\b(?!\s*(?:\(|=(?!=)|\+=|-=|\*=|\/=))/g;
  let m: RegExpExecArray | null = readDotRe.exec(codeNoStrings);
  while (m !== null) {
    if (m[1] && !readMemoryKeys.includes(m[1])) readMemoryKeys.push(m[1]);
    m = readDotRe.exec(codeNoStrings);
  }
  const readBracketRe = /\bthis\s*\[\s*"([^"]+)"\s*\](?!\s*(?:=(?!=)|\+=|-=|\*=|\/=))/g;
  m = readBracketRe.exec(codeOnly);
  while (m !== null) {
    if (m[1] && !readMemoryKeys.includes(m[1])) readMemoryKeys.push(m[1]);
    m = readBracketRe.exec(codeOnly);
  }

  const readSet = new Set(readMemoryKeys);
  const writtenSet = new Set(writtenMemoryKeys);
  const writeOnlyMemoryKeys = writtenMemoryKeys.filter((k) => !readSet.has(k));
  const uninitializedMemoryReads = readMemoryKeys.filter((k) => !writtenSet.has(k));

  const cyclomaticComplexity = 1 + analysis.branchCount + analysis.loopCount;
  const lineToMatches = masked.match(/\bline_to\s*\(/g);
  const lineToCallCount = lineToMatches ? lineToMatches.length : 0;

  const findings: MindCallGraphFinding[] = [];
  for (const fn of deadFunctions) {
    findings.push({
      severity: "warning",
      code: "DEAD_FUNCTION",
      symbol: fn,
      message: `Helper function \`${fn}()\` is never reached from \`think()\`.`,
    });
  }
  for (const k of writeOnlyMemoryKeys) {
    findings.push({
      severity: "warning",
      code: "WRITE_ONLY_MEMORY_KEY",
      symbol: k,
      message: `Memory key \`this.${k}\` is written but never read.`,
    });
  }
  for (const k of uninitializedMemoryReads) {
    findings.push({
      severity: "warning",
      code: "UNINITIALIZED_MEMORY_READ",
      symbol: k,
      message: `Memory key \`this.${k}\` is read without an explicit write initializer.`,
    });
  }
  if (hasRecursion) {
    findings.push({
      severity: "error",
      code: "RECURSIVE_CALL_CYCLE",
      symbol: "think",
      message: "Recursive function call cycle detected; sandbox stack/op budgets may fault.",
    });
  }
  if (cyclomaticComplexity > 15) {
    findings.push({
      severity: "warning",
      code: "HIGH_CYCLOMATIC_COMPLEXITY",
      symbol: "think",
      message: `Cyclomatic complexity (${cyclomaticComplexity}) exceeds recommended 15 threshold.`,
    });
  }

  const qualityScore = Math.max(
    0,
    100 -
      (!analysis.hasThinkFn ? 35 : 0) -
      Math.min(30, deadFunctions.length * 10) -
      Math.min(20, writeOnlyMemoryKeys.length * 6) -
      Math.min(20, uninitializedMemoryReads.length * 8) -
      (hasRecursion ? 15 : 0) -
      (cyclomaticComplexity > 15 ? 10 : 0) -
      (analysis.forbiddenSymbols.length > 0 ? 25 : 0) -
      (analysis.unknownCalls.length > 0 ? 15 : 0),
  );
  const qualityGrade: "A" | "B" | "C" | "D" =
    qualityScore >= 90
      ? "A"
      : qualityScore >= 75
        ? "B"
        : qualityScore >= 55
          ? "C"
          : "D";

  return {
    definedFunctions,
    reachableFunctions,
    deadFunctions,
    callEdgeCount,
    maxCallDepth,
    hasRecursion,
    writtenMemoryKeys,
    readMemoryKeys,
    writeOnlyMemoryKeys,
    uninitializedMemoryReads,
    cyclomaticComplexity,
    lineToCallCount,
    qualityScore,
    qualityGrade,
    findings,
  };
}

/**
 * 1-click dead-code pruner: removes unreachable helper `fn ... { ... }` blocks
 * that cannot be reached from `fn think(...)`, preserving comments/strings and
 * reclaiming op-budget and byte footprint.
 */
export function pruneDeadMindFunctions(source: string): {
  source: string;
  prunedFunctions: string[];
  bytesSaved: number;
} {
  const report = auditMindCallGraph(source);
  if (report.deadFunctions.length === 0 || !report.reachableFunctions.includes("think")) {
    return { source, prunedFunctions: [], bytesSaved: 0 };
  }

  const normalized = source.replace(/\r\n/g, "\n");
  const masked = maskCommentsAndStrings(normalized);
  const spans = parseFnSpans(normalized, masked);
  const deadSet = new Set(report.deadFunctions);
  const toRemove = spans
    .filter((sp) => deadSet.has(sp.name))
    .sort((a, b) => b.declStart - a.declStart);

  if (toRemove.length === 0) {
    return { source, prunedFunctions: [], bytesSaved: 0 };
  }

  let next = normalized;
  for (const sp of toRemove) {
    let end = sp.closeBraceIdx + 1;
    while (end < next.length && (next[end] === " " || next[end] === "\t")) end += 1;
    if (end < next.length && next[end] === "\n") end += 1;
    next = next.slice(0, sp.declStart) + next.slice(end);
  }
  next = next.replace(/\n{3,}/g, "\n\n").replace(/^\n+/, "");

  const beforeBytes = new TextEncoder().encode(source).length;
  const afterBytes = new TextEncoder().encode(next).length;
  return {
    source: next,
    prunedFunctions: [...report.deadFunctions],
    bytesSaved: Math.max(0, beforeBytes - afterBytes),
  };
}
