// Visual Mind Envelope UI Schema, Preset Tuning Deck & House Doctrine Manifest
// analyzer/editor (Content Studio PR 38).
import type { JsonValue } from "../proto";

export type EnvelopeWidgetKind = "slider" | "choice" | "toggle";

export interface EnvelopeFieldModel {
  sectionId: string;
  sectionLabel: string;
  station: string;
  id: string;
  label: string;
  kind: EnvelopeWidgetKind;
  min: number;
  max: number;
  step: number;
  scale: number;
  unit: string;
  choices: string[];
  defaultValue: number | string | boolean;
  help: string;
}

export interface EnvelopeSectionModel {
  id: string;
  label: string;
  station: string;
  fields: EnvelopeFieldModel[];
}

export interface EnvelopeFinding {
  severity: "error" | "warning";
  code: string;
  preset: string | null;
  fieldId: string | null;
  message: string;
}

export interface PresetComparisonRow {
  fieldId: string;
  label: string;
  unit: string;
  values: Record<string, string>;
  differsAcrossPresets: boolean;
}

export interface MindEnvelopeReport {
  declaredClass: string;
  mindAbi: string;
  sections: EnvelopeSectionModel[];
  fields: EnvelopeFieldModel[];
  presetNames: string[];
  presets: Record<string, Record<string, number | string | boolean>>;
  score: number;
  errorCount: number;
  warningCount: number;
  findings: EnvelopeFinding[];
  comparisonRows: PresetComparisonRow[];
}

export interface DoctrineManifestProfileSummary {
  name: string;
  order: string;
  behavior: string;
}

export interface DoctrineManifestReport {
  name: string;
  contentId: string;
  contentVersion: number | null;
  status: string;
  role: string;
  declaredClass: string;
  opsCeiling: number;
  mindAbi: string;
  sourceSha256: string;
  sourceShaValid: boolean;
  sourceBytes: number;
  envelopeSha256: string;
  envelopeShaValid: boolean;
  isHouseOrAcceptance: boolean;
  profiles: DoctrineManifestProfileSummary[];
  memoryKeys: string[];
  functions: string[];
  authoringChoices: string;
  authority: string;
  integrationRequired: string[];
  warnings: string[];
}

function asRecord(val: unknown): Record<string, unknown> {
  return val && typeof val === "object" && !Array.isArray(val)
    ? (val as Record<string, unknown>)
    : {};
}

function cloneDoc(doc: JsonValue): Record<string, unknown> {
  return JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
}

function isOffStep(v: number, min: number, step: number): boolean {
  if (step <= 0) return false;
  const rem = Math.abs((v - min) % step);
  return rem > 1e-6 && Math.abs(rem - step) > 1e-6;
}

function isHex64(s: string): boolean {
  return /^[0-9a-f]{64}$/.test(s);
}

function isHex64CaseInsensitive(s: string): boolean {
  return /^[0-9a-fA-F]{64}$/.test(s);
}

/** Format a widget scalar value with optional scale divisor and unit label. */
export function formatEnvelopeValue(
  field: EnvelopeFieldModel,
  value: number | string | boolean | undefined,
): string {
  if (value === undefined) return "—";
  if (field.kind === "toggle") return value ? "On" : "Off";
  if (field.kind === "choice") return String(value);
  const num = typeof value === "number" ? value : Number(value);
  if (!Number.isFinite(num)) return String(value);
  const scale = field.scale > 0 ? field.scale : 1;
  const scaled = scale !== 1 ? Number((num / scale).toFixed(2)) : num;
  return field.unit ? `${scaled} ${field.unit}` : String(scaled);
}

/** Parse and audit a `.envelope.json` document across sections, widgets, presets, and profiles. */
export function analyzeMindEnvelope(doc: JsonValue | null): MindEnvelopeReport {
  const root = asRecord(doc);
  const declaredClass =
    typeof root.declared_class === "string" ? root.declared_class : "II";
  const mindAbi = typeof root.mind_abi === "string" ? root.mind_abi : "";
  const schema = asRecord(root.schema);
  const rawSections = Array.isArray(schema.sections) ? schema.sections : [];

  const sections: EnvelopeSectionModel[] = [];
  const fields: EnvelopeFieldModel[] = [];
  const fieldMap = new Map<string, EnvelopeFieldModel>();
  const findings: EnvelopeFinding[] = [];

  for (const rawSec of rawSections) {
    const so = asRecord(rawSec);
    const sectionId = typeof so.id === "string" ? so.id : "section";
    const sectionLabel = typeof so.label === "string" ? so.label : sectionId;
    const station = typeof so.station === "string" ? so.station : "helm";
    const rawFields = Array.isArray(so.fields) ? so.fields : [];
    const secFields: EnvelopeFieldModel[] = [];

    for (const rawField of rawFields) {
      const fo = asRecord(rawField);
      const id = typeof fo.id === "string" ? fo.id : "";
      if (!id) continue;
      const label = typeof fo.label === "string" ? fo.label : id;
      const w = asRecord(fo.widget);
      const rawKind = typeof w.kind === "string" ? w.kind : "slider";
      const kind: EnvelopeWidgetKind =
        rawKind === "choice" || rawKind === "toggle" ? rawKind : "slider";
      const min = typeof w.min === "number" ? w.min : 0;
      const max = typeof w.max === "number" ? w.max : 100;
      const step = typeof w.step === "number" ? w.step : 1;
      const scale = typeof w.scale === "number" && w.scale > 0 ? w.scale : 1;
      const unit = typeof w.unit === "string" ? w.unit : "";
      const choices = Array.isArray(w.choices)
        ? w.choices.filter((c): c is string => typeof c === "string")
        : [];
      const help = typeof w.help === "string" ? w.help : "";
      let defaultValue: number | string | boolean =
        kind === "toggle"
          ? Boolean(w.default)
          : kind === "choice"
            ? typeof w.default === "string"
              ? w.default
              : (choices[0] ?? "")
            : typeof w.default === "number"
              ? w.default
              : min;

      if (kind === "slider") {
        if (min > max) {
          findings.push({
            severity: "error",
            code: "SLIDER_BOUNDS_INVALID",
            preset: null,
            fieldId: id,
            message: `Slider '${id}' has min (${min}) > max (${max}).`,
          });
        }
        if (step <= 0) {
          findings.push({
            severity: "error",
            code: "SLIDER_STEP_INVALID",
            preset: null,
            fieldId: id,
            message: `Slider '${id}' step (${step}) must be > 0.`,
          });
        }
        const defNum = typeof defaultValue === "number" ? defaultValue : min;
        if (defNum < min || defNum > max) {
          findings.push({
            severity: "error",
            code: "DEFAULT_OUT_OF_RANGE",
            preset: null,
            fieldId: id,
            message: `Slider '${id}' default ${defNum} is outside [${min}, ${max}].`,
          });
        }
      } else if (kind === "choice") {
        if (choices.length === 0) {
          findings.push({
            severity: "error",
            code: "CHOICE_EMPTY",
            preset: null,
            fieldId: id,
            message: `Choice '${id}' has no allowed options.`,
          });
        } else if (typeof defaultValue === "string" && !choices.includes(defaultValue)) {
          findings.push({
            severity: "error",
            code: "CHOICE_DEFAULT_INVALID",
            preset: null,
            fieldId: id,
            message: `Choice '${id}' default '${defaultValue}' is not in choices.`,
          });
        }
      }

      const model: EnvelopeFieldModel = {
        sectionId,
        sectionLabel,
        station,
        id,
        label,
        kind,
        min,
        max,
        step,
        scale,
        unit,
        choices,
        defaultValue,
        help,
      };
      secFields.push(model);
      fields.push(model);
      fieldMap.set(id, model);
    }

    sections.push({
      id: sectionId,
      label: sectionLabel,
      station,
      fields: secFields,
    });
  }

  const rawPresets = asRecord(root.presets);
  const rawProfiles = asRecord(root.profiles);
  const presetNameSet = new Set<string>([
    ...Object.keys(rawPresets),
    ...Object.keys(rawProfiles),
  ]);
  const presetNames = Array.from(presetNameSet);
  const presets: Record<string, Record<string, number | string | boolean>> = {};

  for (const name of presetNames) {
    const fromPreset =
      name in rawPresets ? asRecord(rawPresets[name]) : null;
    const fromProfile =
      name in rawProfiles ? asRecord(rawProfiles[name]) : null;
    const source = fromPreset ?? fromProfile ?? {};
    const parsed: Record<string, number | string | boolean> = {};

    for (const [k, v] of Object.entries(source)) {
      if (
        typeof v === "number" ||
        typeof v === "string" ||
        typeof v === "boolean"
      ) {
        parsed[k] = v;
      }
      const spec = fieldMap.get(k);
      if (!spec) {
        findings.push({
          severity: "error",
          code: "PRESET_UNKNOWN_FIELD",
          preset: name,
          fieldId: k,
          message: `Preset '${name}' sets undeclared field '${k}'.`,
        });
        continue;
      }
      if (spec.kind === "slider") {
        if (typeof v !== "number") {
          findings.push({
            severity: "error",
            code: "PRESET_TYPE_MISMATCH",
            preset: name,
            fieldId: k,
            message: `Preset '${name}.${k}' must be numeric.`,
          });
        } else {
          if (v < spec.min || v > spec.max) {
            findings.push({
              severity: "error",
              code: "PRESET_OUT_OF_RANGE",
              preset: name,
              fieldId: k,
              message: `Preset '${name}.${k}' (${v}) is outside [${spec.min}, ${spec.max}].`,
            });
          } else if (isOffStep(v, spec.min, spec.step)) {
            findings.push({
              severity: "warning",
              code: "PRESET_OFF_STEP",
              preset: name,
              fieldId: k,
              message: `Preset '${name}.${k}' (${v}) is not aligned to step ${spec.step}.`,
            });
          }
        }
      } else if (spec.kind === "choice") {
        if (typeof v !== "string" || !spec.choices.includes(v)) {
          findings.push({
            severity: "error",
            code: "PRESET_INVALID_CHOICE",
            preset: name,
            fieldId: k,
            message: `Preset '${name}.${k}' value '${String(v)}' is not in [${spec.choices.join(", ")}].`,
          });
        }
      } else if (spec.kind === "toggle" && typeof v !== "boolean") {
        findings.push({
          severity: "error",
          code: "PRESET_TYPE_MISMATCH",
          preset: name,
          fieldId: k,
          message: `Preset '${name}.${k}' must be boolean.`,
        });
      }
    }

    // Check drift only when BOTH presets and profiles declare the same preset name
    if (fromPreset && fromProfile) {
      const keys = new Set([
        ...Object.keys(fromPreset),
        ...Object.keys(fromProfile),
      ]);
      for (const key of keys) {
        if (fromPreset[key] !== fromProfile[key]) {
          findings.push({
            severity: "warning",
            code: "PRESET_PROFILE_DRIFT",
            preset: name,
            fieldId: key,
            message: `Preset '${name}.${key}' differs between presets (${String(fromPreset[key])}) and profiles (${String(fromProfile[key])}).`,
          });
        }
      }
    }

    presets[name] = parsed;
  }

  const comparisonRows: PresetComparisonRow[] = fields.map((f) => {
    const values: Record<string, string> = {};
    const distinct = new Set<string>();
    for (const pName of presetNames) {
      const pMap = presets[pName];
      const rawVal = pMap && f.id in pMap ? pMap[f.id] : f.defaultValue;
      const formatted = formatEnvelopeValue(f, rawVal);
      values[pName] = formatted;
      distinct.add(formatted);
    }
    return {
      fieldId: f.id,
      label: f.label,
      unit: f.unit,
      values,
      differsAcrossPresets: distinct.size > 1,
    };
  });

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity === "warning").length;
  const score = Math.max(0, 100 - errorCount * 15 - warningCount * 5);

  return {
    declaredClass,
    mindAbi,
    sections,
    fields,
    presetNames,
    presets,
    score,
    errorCount,
    warningCount,
    findings,
    comparisonRows,
  };
}

/** Update a single field value on a named preset (keeping profiles mirrored when present). */
export function updateEnvelopePresetValue(
  doc: JsonValue,
  presetName: string,
  fieldId: string,
  value: number | string | boolean,
): JsonValue {
  const next = cloneDoc(doc);
  const presets = asRecord(next.presets);
  const profiles = asRecord(next.profiles);
  const hasInPresets = presetName in presets;
  const hasInProfiles = presetName in profiles;

  if (hasInPresets || !hasInProfiles) {
    const pObj = { ...asRecord(presets[presetName]), [fieldId]: value };
    next.presets = { ...presets, [presetName]: pObj };
  }
  if (hasInProfiles) {
    const prObj = { ...asRecord(profiles[presetName]), [fieldId]: value };
    next.profiles = { ...profiles, [presetName]: prObj };
  }
  return next as JsonValue;
}

/** Edit widget metadata (`min`, `max`, `step`, `default`, `unit`, `help`) on a schema field. */
export function updateEnvelopeWidgetField(
  doc: JsonValue,
  sectionId: string,
  fieldId: string,
  patch: Partial<{
    min: number;
    max: number;
    step: number;
    default: number | string | boolean;
    unit: string;
    help: string;
  }>,
): JsonValue {
  const next = cloneDoc(doc);
  const schema = asRecord(next.schema);
  const sections = Array.isArray(schema.sections) ? schema.sections : [];
  for (const rawSec of sections) {
    const so = asRecord(rawSec);
    if (so.id !== sectionId) continue;
    const fields = Array.isArray(so.fields) ? so.fields : [];
    for (const rawField of fields) {
      const fo = asRecord(rawField);
      if (fo.id !== fieldId) continue;
      fo.widget = { ...asRecord(fo.widget), ...patch };
    }
  }
  return next as JsonValue;
}

/** Clone all schema defaults into a brand-new named preset/profile. */
export function addEnvelopePreset(doc: JsonValue, presetName: string): JsonValue {
  const trimmed = presetName.trim();
  if (!trimmed) return doc;
  const report = analyzeMindEnvelope(doc);
  const defaults: Record<string, number | string | boolean> = {};
  for (const f of report.fields) {
    defaults[f.id] = f.defaultValue;
  }
  const next = cloneDoc(doc);
  const presets = asRecord(next.presets);
  const profiles = asRecord(next.profiles);
  if (Object.keys(presets).length > 0 || Object.keys(profiles).length === 0) {
    next.presets = { ...presets, [trimmed]: { ...defaults } };
  }
  if (Object.keys(profiles).length > 0) {
    next.profiles = { ...profiles, [trimmed]: { ...defaults } };
  }
  return next as JsonValue;
}

/**
 * Auto-repair schema widget bounds/defaults (inverted min/max, step <= 0,
 * out-of-range defaults, invalid choice defaults) plus out-of-range preset
 * slider values, invalid choices, undeclared keys, and preset↔profile drift
 * in one click.
 */
export function clampAndSyncEnvelopePresets(doc: JsonValue): {
  updated: JsonValue;
  fixedCount: number;
} {
  const next = cloneDoc(doc);
  let fixedCount = 0;

  // Step 1: Repair schema widget bounds & defaults so preset clamping targets valid ranges
  const schema = asRecord(next.schema);
  const rawSections = Array.isArray(schema.sections) ? schema.sections : [];
  for (const rawSec of rawSections) {
    const so = asRecord(rawSec);
    const rawFields = Array.isArray(so.fields) ? so.fields : [];
    for (const rawField of rawFields) {
      const fo = asRecord(rawField);
      if (!fo.widget || typeof fo.widget !== "object" || Array.isArray(fo.widget)) continue;
      const w = fo.widget as Record<string, unknown>;
      const kind = typeof w.kind === "string" ? w.kind : "slider";
      if (kind === "slider") {
        let min = typeof w.min === "number" ? w.min : 0;
        let max = typeof w.max === "number" ? w.max : 100;
        let step = typeof w.step === "number" ? w.step : 1;
        if (min > max) {
          const tmp = min;
          min = max;
          max = tmp;
          w.min = min;
          w.max = max;
          fixedCount += 1;
        }
        if (step <= 0) {
          step = 1;
          w.step = step;
          fixedCount += 1;
        }
        const defNum = typeof w.default === "number" ? w.default : min;
        if (defNum < min || defNum > max || typeof w.default !== "number") {
          const clamped = Math.max(min, Math.min(max, defNum));
          const snapped = min + Math.round((clamped - min) / step) * step;
          w.default = Math.max(min, Math.min(max, snapped));
          fixedCount += 1;
        }
      } else if (kind === "choice") {
        const choices = Array.isArray(w.choices)
          ? w.choices.filter((c): c is string => typeof c === "string")
          : [];
        if (
          choices.length > 0 &&
          (typeof w.default !== "string" || !choices.includes(w.default))
        ) {
          w.default = choices[0];
          fixedCount += 1;
        }
      }
    }
  }

  const report = analyzeMindEnvelope(next as JsonValue);
  const fieldMap = new Map(report.fields.map((f) => [f.id, f]));

  const repairBucket = (bucketKey: "presets" | "profiles") => {
    const rawBucket = next[bucketKey];
    if (!rawBucket || typeof rawBucket !== "object" || Array.isArray(rawBucket)) {
      return;
    }
    const bucket = rawBucket as Record<string, unknown>;
    for (const pName of Object.keys(bucket)) {
      const pRaw = bucket[pName];
      if (!pRaw || typeof pRaw !== "object" || Array.isArray(pRaw)) continue;
      const pObj = pRaw as Record<string, unknown>;
      for (const key of Object.keys(pObj)) {
        const spec = fieldMap.get(key);
        if (!spec) {
          delete pObj[key];
          fixedCount += 1;
          continue;
        }
        const val = pObj[key];
        if (spec.kind === "slider") {
          const num = typeof val === "number" ? val : Number(spec.defaultValue);
          const clamped = Math.max(spec.min, Math.min(spec.max, num));
          const snapped =
            spec.step > 0
              ? spec.min + Math.round((clamped - spec.min) / spec.step) * spec.step
              : clamped;
          const bounded = Math.max(spec.min, Math.min(spec.max, snapped));
          if (val !== bounded) {
            pObj[key] = bounded;
            fixedCount += 1;
          }
        } else if (spec.kind === "choice") {
          if (typeof val !== "string" || !spec.choices.includes(val)) {
            pObj[key] = spec.defaultValue;
            fixedCount += 1;
          }
        } else if (spec.kind === "toggle" && typeof val !== "boolean") {
          pObj[key] = Boolean(spec.defaultValue);
          fixedCount += 1;
        }
      }
    }
  };

  repairBucket("presets");
  repairBucket("profiles");

  // Sync shared preset names from presets -> profiles
  const presets = asRecord(next.presets);
  const profiles = asRecord(next.profiles);
  for (const pName of Object.keys(presets)) {
    if (!(pName in profiles)) continue;
    const pObj = asRecord(presets[pName]);
    const prObj = asRecord(profiles[pName]);
    let drifted = false;
    for (const key of new Set([...Object.keys(pObj), ...Object.keys(prObj)])) {
      if (pObj[key] !== prObj[key]) drifted = true;
    }
    if (drifted) {
      profiles[pName] = { ...pObj };
      fixedCount += 1;
    }
  }

  return { updated: next as JsonValue, fixedCount };
}

/**
 * One-click normalizer for doctrine manifests: clamps `ops_ceiling` / `limits.ops`
 * to the declared Core Class budget, ensures `"think"` is declared in `functions`
 * on house/acceptance manifests, and lowercases valid 64-hex SHA-256 digests.
 */
export function repairDoctrineManifest(doc: JsonValue): {
  updated: JsonValue;
  fixedCount: number;
} {
  if (!doc || typeof doc !== "object" || Array.isArray(doc)) {
    return { updated: doc, fixedCount: 0 };
  }
  const rep = analyzeDoctrineManifest(doc);
  const next = cloneDoc(doc);
  let fixedCount = 0;

  const classCap =
    rep.declaredClass === "III" ? 4500 : rep.declaredClass === "II" ? 3000 : 1500;
  if (rep.opsCeiling > classCap || rep.opsCeiling < 250) {
    const clamped = Math.max(250, Math.min(classCap, rep.opsCeiling));
    if ("ops_ceiling" in next || !("limits" in next)) {
      next.ops_ceiling = clamped;
    } else {
      const limits = asRecord(next.limits);
      next.limits = { ...limits, ops: clamped };
    }
    fixedCount += 1;
  }

  if (rep.isHouseOrAcceptance && !rep.functions.includes("think")) {
    next.functions = [...rep.functions, "think"];
    fixedCount += 1;
  }

  if (
    typeof next.source_sha256 === "string" &&
    !isHex64(next.source_sha256) &&
    isHex64CaseInsensitive(next.source_sha256)
  ) {
    next.source_sha256 = next.source_sha256.toLowerCase();
    fixedCount += 1;
  }

  if (
    typeof next.envelope_sha256 === "string" &&
    !isHex64(next.envelope_sha256) &&
    isHex64CaseInsensitive(next.envelope_sha256)
  ) {
    next.envelope_sha256 = next.envelope_sha256.toLowerCase();
    fixedCount += 1;
  }

  return { updated: next as JsonValue, fixedCount };
}

/** Parse and validate both simple and house/acceptance mind doctrine manifests. */
export function analyzeDoctrineManifest(
  doc: JsonValue | null,
): DoctrineManifestReport {
  const root = asRecord(doc);
  const name = typeof root.name === "string" ? root.name : "Unnamed Doctrine";
  const contentId = typeof root.content_id === "string" ? root.content_id : "";
  const contentVersion =
    typeof root.content_version === "number" ? root.content_version : null;
  const status = typeof root.status === "string" ? root.status : "";
  const role = typeof root.role === "string" ? root.role : "combat";
  const declaredClass =
    typeof root.declared_class === "string"
      ? root.declared_class
      : typeof root.core === "string"
        ? root.core
        : typeof root.rated_class === "string"
          ? root.rated_class
          : "I";
  const limits = asRecord(root.limits);
  const opsCeiling =
    typeof root.ops_ceiling === "number"
      ? root.ops_ceiling
      : typeof limits.ops === "number"
        ? limits.ops
        : 1500;
  const mindAbi = typeof root.mind_abi === "string" ? root.mind_abi : "";
  const sourceSha256 =
    typeof root.source_sha256 === "string" ? root.source_sha256 : "";
  const sourceBytes =
    typeof root.source_bytes === "number" ? root.source_bytes : 0;
  const envelopeSha256 =
    typeof root.envelope_sha256 === "string" ? root.envelope_sha256 : "";

  const profiles: DoctrineManifestProfileSummary[] = [];
  if (Array.isArray(root.profiles)) {
    for (const item of root.profiles) {
      const po = asRecord(item);
      profiles.push({
        name: typeof po.name === "string" ? po.name : "Profile",
        order: "",
        behavior: typeof po.behavior === "string" ? po.behavior : "",
      });
    }
  }
  if (Array.isArray(root.roles)) {
    for (const item of root.roles) {
      const ro = asRecord(item);
      profiles.push({
        name: typeof ro.profile === "string" ? ro.profile : "Role",
        order: typeof ro.order === "string" ? ro.order : "",
        behavior: typeof ro.behavior === "string" ? ro.behavior : "",
      });
    }
  }

  const memoryKeys = Array.isArray(root.memory_keys)
    ? root.memory_keys.filter((k): k is string => typeof k === "string")
    : [];
  const functions = Array.isArray(root.functions)
    ? root.functions.filter((f): f is string => typeof f === "string")
    : [];
  const authoringChoices =
    typeof root.authoring_choices === "string" ? root.authoring_choices : "";
  const authority = typeof root.authority === "string" ? root.authority : "";
  const integrationRequired = Array.isArray(root.integration_required)
    ? root.integration_required.filter((s): s is string => typeof s === "string")
    : [];

  const isHouseOrAcceptance =
    Boolean(sourceSha256) || Boolean(contentId) || functions.length > 0;
  const sourceShaValid = !sourceSha256 || isHex64(sourceSha256);
  const envelopeShaValid = !envelopeSha256 || isHex64(envelopeSha256);
  const warnings: string[] = [];

  if (isHouseOrAcceptance && !sourceShaValid) {
    warnings.push("source_sha256 must be 64 lowercase hex characters.");
  }
  if (envelopeSha256 && !envelopeShaValid) {
    warnings.push("envelope_sha256 must be 64 lowercase hex characters.");
  }
  const classCap =
    declaredClass === "III" ? 4500 : declaredClass === "II" ? 3000 : 1500;
  if (opsCeiling > classCap) {
    warnings.push(
      `Ops ceiling (${opsCeiling}) exceeds Class ${declaredClass} budget (${classCap}).`,
    );
  }
  if (isHouseOrAcceptance && !functions.includes("think")) {
    warnings.push("Declared functions list is missing entrypoint 'think'.");
  }

  return {
    name,
    contentId,
    contentVersion,
    status,
    role,
    declaredClass,
    opsCeiling,
    mindAbi,
    sourceSha256,
    sourceShaValid,
    sourceBytes,
    envelopeSha256,
    envelopeShaValid,
    isHouseOrAcceptance,
    profiles,
    memoryKeys,
    functions,
    authoringChoices,
    authority,
    integrationRequired,
    warnings,
  };
}
