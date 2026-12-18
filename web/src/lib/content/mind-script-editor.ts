// Static Rhai Mind Script analyzer, Class I / II / III core op-budget estimator,
// and starter doctrine templates for `minds/*.rhai` (Content Studio PR 15).

export interface CoreClassFit {
  coreClass: "I" | "II" | "III";
  label: string;
  opsCeiling: number;
  tickIntervalS: number;
  utilizationPct: number;
  fits: boolean;
}

export interface MindScriptAnalysis {
  lineCount: number;
  byteCount: number;
  hasThinkFn: boolean;
  loopCount: number;
  branchCount: number;
  apiCalls: string[];
  traceTags: string[];
  estimatedOps: number;
  coreFits: CoreClassFit[];
  recommendedClass: "I" | "II" | "III" | "exceeds";
  warnings: string[];
}

const KNOWN_MIND_APIS = [
  "space_contact",
  "space_mount",
  "lock",
  "fire",
  "emcon",
  "hold",
  "trace",
  "move_to",
  "stop",
  "scan",
  "mine",
  "dock",
  "undock",
  "say",
  "hail",
];

const CORE_TIERS: Array<{ coreClass: "I" | "II" | "III"; label: string; opsCeiling: number; tickIntervalS: number }> = [
  { coreClass: "I", label: "Class I (Doctrine)", opsCeiling: 1500, tickIntervalS: 1.0 },
  { coreClass: "II", label: "Class II (Line)", opsCeiling: 3000, tickIntervalS: 0.5 },
  { coreClass: "III", label: "Class III (Command)", opsCeiling: 4500, tickIntervalS: 0.25 },
];

/** Analyze a Rhai mind script for entry points, tactical API usage, trace tags, and op-budget headroom. */
export function analyzeMindScript(source: string): MindScriptAnalysis {
  const lines = source.replace(/\r\n/g, "\n").split("\n");
  const codeLines = lines.filter((l) => {
    const t = l.trim();
    return t.length > 0 && !t.startsWith("//");
  });
  const byteCount = new TextEncoder().encode(source).length;
  const hasThinkFn = /\bfn\s+think\s*\(/.test(source);

  const loopMatches = source.match(/\b(for|while|loop)\b/g);
  const loopCount = loopMatches ? loopMatches.length : 0;

  const branchMatches = source.match(/\b(if|else\s+if|switch)\b/g);
  const branchCount = branchMatches ? branchMatches.length : 0;

  const apiCalls: string[] = [];
  for (const api of KNOWN_MIND_APIS) {
    const re = new RegExp(`\\b${api}\\s*\\(`);
    if (re.test(source)) apiCalls.push(api);
  }

  const traceTags: string[] = [];
  const traceRe = /\btrace\s*\(\s*"([^"]+)"\s*\)/g;
  let m: RegExpExecArray | null = traceRe.exec(source);
  while (m !== null) {
    if (m[1] && !traceTags.includes(m[1])) traceTags.push(m[1]);
    m = traceRe.exec(source);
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
      fits: estimatedOps <= tier.opsCeiling,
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
  if (!hasThinkFn) {
    warnings.push("Missing required `fn think(v, c)` entry point.");
  }
  if (/\bloop\s*\{/.test(source)) {
    warnings.push("Unbounded `loop {}` detected; prefer bounded `for` iteration over contacts/weapons.");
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
    apiCalls,
    traceTags,
    estimatedOps,
    coreFits,
    recommendedClass,
    warnings,
  };
}

/** Built-in starter Rhai templates for quick mind authoring. */
export function buildMindStarterTemplate(kind: "picket" | "miner" | "escort"): string {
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
