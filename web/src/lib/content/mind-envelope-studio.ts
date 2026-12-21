// Visual Mind Envelope UI Schema, Preset Tuning Deck & House Doctrine Manifest
// analyzer/editor (Content Studio PR 38).
import type { JsonValue } from "../proto";
import {
  MIND_SANDBOX_MAX_FUNCTIONS,
  MIND_SANDBOX_MAX_MEMORY_KEY_CHARS,
  MIND_SANDBOX_MAX_MEMORY_KEYS_CLASS_III,
  analyzeMindScript,
  auditMindCallGraph,
  buildMindStarterTemplate,
  pruneDeadMindFunctions,
} from "./mind-script-editor";

const SHA256_K = new Uint32Array([
  0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5,
  0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174,
  0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
  0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967,
  0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
  0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
  0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
  0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2,
]);

/** Pure synchronous SHA-256 hex digest over UTF-8 bytes, matching `mush_roll::source_digest`. */
export function sha256HexUtf8(text: string): string {
  const src = new TextEncoder().encode(text);
  const bitLen = src.length * 8;
  const paddedLen = Math.ceil((src.length + 9) / 64) * 64;
  const msg = new Uint8Array(paddedLen);
  msg.set(src);
  msg[src.length] = 0x80;
  const dv = new DataView(msg.buffer);
  dv.setUint32(paddedLen - 8, Math.floor(bitLen / 0x100000000), false);
  dv.setUint32(paddedLen - 4, bitLen >>> 0, false);

  let h0 = 0x6a09e667;
  let h1 = 0xbb67ae85;
  let h2 = 0x3c6ef372;
  let h3 = 0xa54ff53a;
  let h4 = 0x510e527f;
  let h5 = 0x9b05688c;
  let h6 = 0x1f83d9ab;
  let h7 = 0x5be0cd19;
  const w = new Uint32Array(64);

  for (let offset = 0; offset < paddedLen; offset += 64) {
    for (let i = 0; i < 16; i++) {
      w[i] = dv.getUint32(offset + i * 4, false);
    }
    for (let i = 16; i < 64; i++) {
      const s0 =
        ((w[i - 15]! >>> 7) | (w[i - 15]! << 25)) ^
        ((w[i - 15]! >>> 18) | (w[i - 15]! << 14)) ^
        (w[i - 15]! >>> 3);
      const s1 =
        ((w[i - 2]! >>> 17) | (w[i - 2]! << 15)) ^
        ((w[i - 2]! >>> 19) | (w[i - 2]! << 13)) ^
        (w[i - 2]! >>> 10);
      w[i] = (w[i - 16]! + s0 + w[i - 7]! + s1) >>> 0;
    }
    let a = h0;
    let b = h1;
    let c = h2;
    let d = h3;
    let e = h4;
    let f = h5;
    let g = h6;
    let h = h7;
    for (let i = 0; i < 64; i++) {
      const S1 = ((e >>> 6) | (e << 26)) ^ ((e >>> 11) | (e << 21)) ^ ((e >>> 25) | (e << 7));
      const ch = (e & f) ^ (~e & g);
      const temp1 = (h + S1 + ch + SHA256_K[i]! + w[i]!) >>> 0;
      const S0 = ((a >>> 2) | (a << 30)) ^ ((a >>> 13) | (a << 19)) ^ ((a >>> 22) | (a << 10));
      const maj = (a & b) ^ (a & c) ^ (b & c);
      const temp2 = (S0 + maj) >>> 0;
      h = g;
      g = f;
      f = e;
      e = (d + temp1) >>> 0;
      d = c;
      c = b;
      b = a;
      a = (temp1 + temp2) >>> 0;
    }
    h0 = (h0 + a) >>> 0;
    h1 = (h1 + b) >>> 0;
    h2 = (h2 + c) >>> 0;
    h3 = (h3 + d) >>> 0;
    h4 = (h4 + e) >>> 0;
    h5 = (h5 + f) >>> 0;
    h6 = (h6 + g) >>> 0;
    h7 = (h7 + h) >>> 0;
  }

  return [h0, h1, h2, h3, h4, h5, h6, h7]
    .map((v) => v.toString(16).padStart(8, "0"))
    .join("");
}

export type EnvelopeWidgetKind = "slider" | "choice" | "toggle";

export const MAX_ENVELOPE_SECTIONS = 16;
export const MAX_ENVELOPE_FIELDS = 64;
export const MAX_CHOICE_OPTIONS = 32;
export const MAX_ENVELOPE_PRESETS = 8;
export const VALID_SLIDER_SCALES = [1, 10, 100, 1000] as const;

export function maxProfilesForClass(declaredClass: string): number {
  if (declaredClass === "0") return 1;
  if (declaredClass === "I") return 2;
  if (declaredClass === "II") return 3;
  if (declaredClass === "III") return 4;
  return 2;
}

export function maxMemoryKeysForClass(declaredClass: string): number {
  if (declaredClass === "0") return 16;
  if (declaredClass === "I") return 32;
  if (declaredClass === "II") return 64;
  if (declaredClass === "III") return 128;
  return 32;
}

export interface DoctrineTriadFinding {
  severity: "error" | "warning";
  code: string;
  symbol: string | null;
  message: string;
}

export interface DoctrineTriadReport {
  scriptFunctions: string[];
  scriptMemoryKeys: string[];
  scriptCardParams: string[];
  envelopeFieldIds: string[];
  manifestFunctions: string[];
  manifestMemoryKeys: string[];
  errorCount: number;
  warningCount: number;
  score: number;
  findings: DoctrineTriadFinding[];
}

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
  const seenSections = new Set<string>();
  const findings: EnvelopeFinding[] = [];

  if (!["0", "I", "II", "III"].includes(declaredClass)) {
    findings.push({
      severity: "error",
      code: "INVALID_DECLARED_CLASS",
      preset: null,
      fieldId: null,
      message: `declared_class '${declaredClass}' must be one of 0, I, II, or III.`,
    });
  }
  if (rawSections.length > MAX_ENVELOPE_SECTIONS) {
    findings.push({
      severity: "error",
      code: "TOO_MANY_SECTIONS",
      preset: null,
      fieldId: null,
      message: `Envelope defines ${rawSections.length} sections, exceeding schema limit (${MAX_ENVELOPE_SECTIONS}).`,
    });
  }

  for (const rawSec of rawSections) {
    const so = asRecord(rawSec);
    const sectionId = typeof so.id === "string" ? so.id : "section";
    if (seenSections.has(sectionId)) {
      findings.push({
        severity: "error",
        code: "DUPLICATE_SECTION_ID",
        preset: null,
        fieldId: null,
        message: `Duplicate section identifier '${sectionId}'.`,
      });
    } else {
      seenSections.add(sectionId);
    }
    const sectionLabel = typeof so.label === "string" ? so.label : sectionId;
    const station = typeof so.station === "string" ? so.station : "helm";
    const rawFields = Array.isArray(so.fields) ? so.fields : [];
    const secFields: EnvelopeFieldModel[] = [];

    for (const rawField of rawFields) {
      const fo = asRecord(rawField);
      const id = typeof fo.id === "string" ? fo.id : "";
      if (!id) continue;
      if (fieldMap.has(id)) {
        findings.push({
          severity: "error",
          code: "DUPLICATE_FIELD_ID",
          preset: null,
          fieldId: id,
          message: `Duplicate field identifier '${id}'; field IDs must be globally unique across sections.`,
        });
      }
      const label = typeof fo.label === "string" ? fo.label : id;
      const w = asRecord(fo.widget);
      const rawKind = typeof w.kind === "string" ? w.kind : "slider";
      const kind: EnvelopeWidgetKind =
        rawKind === "choice" || rawKind === "toggle" ? rawKind : "slider";
      const min = typeof w.min === "number" ? w.min : 0;
      const max = typeof w.max === "number" ? w.max : 100;
      const step = typeof w.step === "number" ? w.step : 1;
      const hasRawScale = "scale" in w && w.scale !== undefined;
      const rawScale = typeof w.scale === "number" ? w.scale : 1;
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
        if (
          hasRawScale &&
          (!Number.isInteger(rawScale) ||
            !(VALID_SLIDER_SCALES as readonly number[]).includes(rawScale))
        ) {
          findings.push({
            severity: "error",
            code: "SLIDER_SCALE_INVALID",
            preset: null,
            fieldId: id,
            message: `Slider '${id}' scale (${String(w.scale)}) must be 1, 10, 100, or 1000.`,
          });
        }
        if (min <= max && step > 0 && isOffStep(max, min, step)) {
          findings.push({
            severity: "warning",
            code: "SLIDER_MAX_OFF_STEP",
            preset: null,
            fieldId: id,
            message: `Slider '${id}' max (${max}) does not lie on its step grid from min (${min}) by ${step}.`,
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
        } else {
          if (choices.length > MAX_CHOICE_OPTIONS) {
            findings.push({
              severity: "error",
              code: "CHOICE_TOO_MANY_OPTIONS",
              preset: null,
              fieldId: id,
              message: `Choice '${id}' defines ${choices.length} options, exceeding limit (${MAX_CHOICE_OPTIONS}).`,
            });
          }
          if (new Set(choices).size !== choices.length) {
            findings.push({
              severity: "error",
              code: "CHOICE_DUPLICATE_OPTION",
              preset: null,
              fieldId: id,
              message: `Choice '${id}' contains duplicate option identifiers.`,
            });
          }
          if (typeof defaultValue === "string" && !choices.includes(defaultValue)) {
            findings.push({
              severity: "error",
              code: "CHOICE_DEFAULT_INVALID",
              preset: null,
              fieldId: id,
              message: `Choice '${id}' default '${defaultValue}' is not in choices.`,
            });
          }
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

  if (fields.length > MAX_ENVELOPE_FIELDS) {
    findings.push({
      severity: "error",
      code: "TOO_MANY_FIELDS",
      preset: null,
      fieldId: null,
      message: `Envelope defines ${fields.length} fields, exceeding schema limit (${MAX_ENVELOPE_FIELDS}).`,
    });
  }

  const rawPresets = asRecord(root.presets);
  const rawProfiles = asRecord(root.profiles);
  const presetKeys = Object.keys(rawPresets);
  const profileKeys = Object.keys(rawProfiles);

  if (presetKeys.length > MAX_ENVELOPE_PRESETS) {
    findings.push({
      severity: "error",
      code: "TOO_MANY_PRESETS",
      preset: null,
      fieldId: null,
      message: `Envelope defines ${presetKeys.length} presets, exceeding schema limit (${MAX_ENVELOPE_PRESETS}).`,
    });
  }
  const classProfileCap = maxProfilesForClass(declaredClass);
  if (profileKeys.length > classProfileCap) {
    findings.push({
      severity: "error",
      code: "PROFILE_COUNT_EXCEEDS_CLASS",
      preset: null,
      fieldId: null,
      message: `Class ${declaredClass} carries at most ${classProfileCap} profiles (found ${profileKeys.length}).`,
    });
  }
  for (const [bucketName, bucketKeys] of [
    ["presets", presetKeys],
    ["profiles", profileKeys],
  ] as const) {
    const lowerSeen = new Set<string>();
    for (const k of bucketKeys) {
      const low = k.toLowerCase();
      if (lowerSeen.has(low)) {
        findings.push({
          severity: "error",
          code: "CASE_COLLISION_CARD_NAME",
          preset: k,
          fieldId: null,
          message: `Duplicate ${bucketName} name '${k}' collides case-insensitively with another card.`,
        });
      } else {
        lowerSeen.add(low);
      }
    }
  }

  const presetNameSet = new Set<string>([...presetKeys, ...profileKeys]);
  const presetNames = Array.from(presetNameSet);
  const presets: Record<string, Record<string, number | string | boolean>> = {};

  for (const name of presetNames) {
    const fromPreset =
      name in rawPresets ? asRecord(rawPresets[name]) : null;
    const fromProfile =
      name in rawProfiles ? asRecord(rawProfiles[name]) : null;
    const source = fromPreset ?? fromProfile ?? {};
    const parsed: Record<string, number | string | boolean> = {};

    for (const spec of fields) {
      if (!(spec.id in source)) {
        findings.push({
          severity: "error",
          code: "PRESET_MISSING_FIELD",
          preset: name,
          fieldId: spec.id,
          message: `Preset '${name}' is missing required schema field '${spec.id}'.`,
        });
      }
    }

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

export type EnvelopePostureKind = "aggressive" | "balanced" | "defensive";

/**
 * Synthesize a step-snapped, schema-valid posture preset (`aggressive`, `balanced`, `defensive`)
 * tailored to the envelope's slider bounds, choices, and toggles while respecting preset/profile caps.
 */
export function generateEnvelopePosturePreset(
  doc: JsonValue,
  posture: EnvelopePostureKind,
): { doc: JsonValue; presetName: string } {
  const report = analyzeMindEnvelope(doc);
  const next = cloneDoc(doc);
  const presets = asRecord(next.presets);
  const profiles = asRecord(next.profiles);
  const presetCount = Object.keys(presets).length;
  const profileCount = Object.keys(profiles).length;
  const profileCap = maxProfilesForClass(report.declaredClass);

  const canAddPreset = presetCount < MAX_ENVELOPE_PRESETS;
  const canAddProfile = profileCount > 0 && profileCount < profileCap;
  if (!canAddPreset && !canAddProfile) {
    return { doc, presetName: "" };
  }

  const lowerSeen = new Set(report.presetNames.map((n) => n.toLowerCase()));
  let presetName: string = posture;
  let suffix = 2;
  while (lowerSeen.has(presetName.toLowerCase())) {
    presetName = `${posture}_${suffix}`;
    suffix++;
  }

  const ratio = posture === "aggressive" ? 0.75 : posture === "defensive" ? 0.25 : 0.5;
  const values: Record<string, number | string | boolean> = {};
  for (const f of report.fields) {
    if (f.kind === "slider") {
      const step = f.step > 0 ? f.step : 1;
      const raw = f.min + (f.max - f.min) * ratio;
      const k = Math.round((raw - f.min) / step);
      let snapped = f.min + k * step;
      while (snapped > f.max && snapped - step >= f.min) snapped -= step;
      snapped = Math.max(f.min, Math.min(f.max, snapped));
      values[f.id] = Number(snapped.toFixed(6));
    } else if (f.kind === "choice") {
      if (f.choices.length === 0) {
        values[f.id] = String(f.defaultValue);
      } else if (posture === "aggressive") {
        values[f.id] = f.choices[f.choices.length - 1]!;
      } else if (posture === "defensive") {
        values[f.id] = f.choices[0]!;
      } else {
        values[f.id] = f.choices[Math.floor((f.choices.length - 1) / 2)]!;
      }
    } else {
      values[f.id] = posture === "aggressive" ? true : posture === "defensive" ? false : Boolean(f.defaultValue);
    }
  }

  if (canAddPreset && (presetCount > 0 || profileCount === 0 || !canAddProfile)) {
    next.presets = { ...presets, [presetName]: { ...values } };
  }
  if (canAddProfile) {
    next.profiles = { ...profiles, [presetName]: { ...values } };
  }
  return { doc: next as JsonValue, presetName };
}

/** Duplicate an existing preset/profile with a case-insensitively collision-free name. */
export function duplicateEnvelopePreset(
  doc: JsonValue,
  presetName: string,
): { doc: JsonValue; presetName: string } {
  const report = analyzeMindEnvelope(doc);
  if (!presetName || !report.presetNames.includes(presetName)) {
    return { doc, presetName: "" };
  }
  const lowerSeen = new Set(report.presetNames.map((n) => n.toLowerCase()));
  const first = `${presetName}_copy`;
  let nextName = first;
  let suffix = 2;
  while (lowerSeen.has(nextName.toLowerCase())) {
    nextName = `${first}_${suffix}`;
    suffix += 1;
  }

  const next = cloneDoc(doc);
  const presets = asRecord(next.presets);
  const profiles = asRecord(next.profiles);
  const srcValues =
    presetName in presets
      ? asRecord(presets[presetName])
      : presetName in profiles
        ? asRecord(profiles[presetName])
        : {};
  const clonedValues = JSON.parse(JSON.stringify(srcValues)) as Record<string, unknown>;

  if (Object.keys(presets).length > 0 || Object.keys(profiles).length === 0) {
    next.presets = { ...presets, [nextName]: { ...clonedValues } };
  }
  if (Object.keys(profiles).length > 0) {
    next.profiles = { ...profiles, [nextName]: { ...clonedValues } };
  }
  return { doc: next as JsonValue, presetName: nextName };
}

/** Remove a named preset/profile (preserves at least 1 preset). */
export function removeEnvelopePreset(
  doc: JsonValue,
  presetName: string,
): { doc: JsonValue; removed: boolean; nextPresetName: string } {
  const report = analyzeMindEnvelope(doc);
  if (!presetName || !report.presetNames.includes(presetName)) {
    return { doc, removed: false, nextPresetName: report.presetNames[0] ?? "" };
  }
  if (report.presetNames.length <= 1) {
    return { doc, removed: false, nextPresetName: presetName };
  }

  const idx = report.presetNames.indexOf(presetName);
  const next = cloneDoc(doc);
  if (next.presets && typeof next.presets === "object" && !Array.isArray(next.presets)) {
    const pObj = { ...(next.presets as Record<string, unknown>) };
    delete pObj[presetName];
    next.presets = pObj;
  }
  if (next.profiles && typeof next.profiles === "object" && !Array.isArray(next.profiles)) {
    const prObj = { ...(next.profiles as Record<string, unknown>) };
    delete prObj[presetName];
    next.profiles = prObj;
  }
  const remaining = report.presetNames.filter((n) => n !== presetName);
  const nextPresetName = remaining[Math.min(idx, remaining.length - 1)] ?? "";
  return { doc: next as JsonValue, removed: true, nextPresetName };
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
        if (
          "scale" in w &&
          w.scale !== undefined &&
          (typeof w.scale !== "number" ||
            !Number.isInteger(w.scale) ||
            !(VALID_SLIDER_SCALES as readonly number[]).includes(w.scale))
        ) {
          w.scale = 1;
          fixedCount += 1;
        }
        if (min <= max && step > 0 && isOffStep(max, min, step) && max - min >= step) {
          max = min + Math.floor((max - min) / step) * step;
          w.max = max;
          fixedCount += 1;
        }
        const defNum = typeof w.default === "number" ? w.default : min;
        const defOffStep = min <= max && step > 0 && isOffStep(defNum, min, step);
        if (defNum < min || defNum > max || typeof w.default !== "number" || defOffStep) {
          const clamped = Math.max(min, Math.min(max, defNum));
          const snapped = min + Math.round((clamped - min) / step) * step;
          w.default = Math.max(min, Math.min(max, snapped));
          fixedCount += 1;
        }
      } else if (kind === "choice") {
        const rawChoices = Array.isArray(w.choices)
          ? w.choices.filter((c): c is string => typeof c === "string")
          : [];
        const choices = Array.from(new Set(rawChoices));
        if (choices.length !== rawChoices.length) {
          w.choices = choices;
          fixedCount += 1;
        }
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
      // Backfill any declared schema fields missing from this preset/profile
      for (const spec of report.fields) {
        if (!(spec.id in pObj)) {
          pObj[spec.id] = spec.defaultValue;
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

  const dedupFns = Array.from(new Set(rep.functions));
  const hadDupFns = Array.isArray(next.functions) && dedupFns.length !== rep.functions.length;
  const needsThink = rep.isHouseOrAcceptance && !dedupFns.includes("think");
  if (needsThink) {
    next.functions = [...dedupFns, "think"];
    fixedCount += 1;
    if (hadDupFns) fixedCount += 1;
  } else if (hadDupFns) {
    next.functions = dedupFns;
    fixedCount += 1;
  }

  if (Array.isArray(next.memory_keys)) {
    const cleanMem = Array.from(new Set(rep.memoryKeys.filter((k) => k.length > 0)));
    if (cleanMem.length !== rep.memoryKeys.length) {
      next.memory_keys = cleanMem;
      fixedCount += 1;
    }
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
  if (functions.length > 32) {
    warnings.push(
      `Declared functions (${functions.length}) exceed D-UM-25 sandbox limit (32).`,
    );
  }
  if (new Set(functions).size !== functions.length) {
    warnings.push("Declared functions list contains duplicate entries.");
  }
  const memCap = maxMemoryKeysForClass(declaredClass);
  if (memoryKeys.length > memCap) {
    warnings.push(
      `Declared memory_keys (${memoryKeys.length}) exceed Class ${declaredClass} cap (${memCap}, D-UM-30).`,
    );
  }
  const badMemKeys = memoryKeys.filter((k) => k.length === 0 || k.length > 24);
  if (badMemKeys.length > 0) {
    warnings.push(
      `Declared memory_keys contain empty or >24-char key(s) (D-UM-30): ${badMemKeys.join(", ")}.`,
    );
  }
  if (new Set(memoryKeys).size !== memoryKeys.length) {
    warnings.push("Declared memory_keys list contains duplicate entries.");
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

/**
 * Cross-document integrity audit across a mind doctrine triad:
 * `.rhai` source script + `.envelope.json` UI schema + `.manifest.json` metadata.
 */
export function auditDoctrineTriad(
  scriptSource: string,
  envelopeDoc: JsonValue | null,
  manifestDoc: JsonValue | null,
  envelopeRawText?: string,
): DoctrineTriadReport {
  const script = analyzeMindScript(scriptSource);
  const env = analyzeMindEnvelope(envelopeDoc);
  const man = analyzeDoctrineManifest(manifestDoc);
  const findings: DoctrineTriadFinding[] = [];

  const envFieldIds = env.fields.map((f) => f.id);
  const envFieldSet = new Set(envFieldIds);
  const scriptParamSet = new Set(script.cardParams);
  const manFnSet = new Set(man.functions);
  const manMemSet = new Set(man.memoryKeys);
  const hasEnvelope = envelopeDoc !== null && typeof envelopeDoc === "object" && !Array.isArray(envelopeDoc);
  const hasManifest = manifestDoc !== null && typeof manifestDoc === "object" && !Array.isArray(manifestDoc);

  if (hasEnvelope) {
    for (const param of script.cardParams) {
      if (!envFieldSet.has(param)) {
        findings.push({
          severity: "error",
          code: "UNDECLARED_CARD_PARAM",
          symbol: param,
          message: `Script reads card param '${param}' which is not declared in envelope schema.`,
        });
      }
    }
    if (scriptSource.trim().length > 0) {
      for (const fid of envFieldIds) {
        if (!scriptParamSet.has(fid)) {
          findings.push({
            severity: "warning",
            code: "UNUSED_ENVELOPE_FIELD",
            symbol: fid,
            message: `Envelope field '${fid}' is never read by the Rhai script.`,
          });
        }
      }
    }
  }

  if (hasManifest) {
    for (const key of script.memoryKeys) {
      if (!manMemSet.has(key)) {
        findings.push({
          severity: "warning",
          code: "UNDECLARED_MEMORY_KEY",
          symbol: key,
          message: `Script writes memory key '${key}' not listed in manifest memory_keys.`,
        });
      }
    }
    for (const fn of script.functions) {
      if (!manFnSet.has(fn)) {
        findings.push({
          severity: "warning",
          code: "UNDECLARED_MANIFEST_FN",
          symbol: fn,
          message: `Script defines function '${fn}' not listed in manifest functions.`,
        });
      }
    }
    if (man.sourceBytes > 0 && man.sourceBytes !== script.byteCount) {
      findings.push({
        severity: "warning",
        code: "SOURCE_BYTES_DRIFT",
        symbol: null,
        message: `Manifest source_bytes (${man.sourceBytes}) differs from script byte count (${script.byteCount}).`,
      });
    }
    if (man.sourceSha256 && scriptSource.length > 0) {
      const expectedSrcSha = sha256HexUtf8(scriptSource);
      if (man.sourceSha256 !== expectedSrcSha) {
        findings.push({
          severity: "error",
          code: "SOURCE_SHA256_MISMATCH",
          symbol: null,
          message: `Manifest source_sha256 (${man.sourceSha256.slice(0, 12)}…) differs from script SHA-256 (${expectedSrcSha.slice(0, 12)}…); launch registration rejects stale digests.`,
        });
      }
    }
    if (man.envelopeSha256 && hasEnvelope) {
      const envText = envelopeRawText ?? `${JSON.stringify(envelopeDoc, null, 2)}\n`;
      const expectedEnvSha = sha256HexUtf8(envText);
      if (man.envelopeSha256 !== expectedEnvSha) {
        findings.push({
          severity: "error",
          code: "ENVELOPE_SHA256_MISMATCH",
          symbol: null,
          message: `Manifest envelope_sha256 (${man.envelopeSha256.slice(0, 12)}…) differs from envelope SHA-256 (${expectedEnvSha.slice(0, 12)}…); launch registration rejects stale digests.`,
        });
      }
    }
  }

  if (hasEnvelope && hasManifest) {
    if (env.declaredClass && man.declaredClass && env.declaredClass !== man.declaredClass) {
      findings.push({
        severity: "error",
        code: "TRIAD_CLASS_MISMATCH",
        symbol: null,
        message: `Envelope declared_class ('${env.declaredClass}') disagrees with manifest ('${man.declaredClass}').`,
      });
    }
    if (env.mindAbi && man.mindAbi && env.mindAbi !== man.mindAbi) {
      findings.push({
        severity: "error",
        code: "TRIAD_ABI_MISMATCH",
        symbol: null,
        message: `Envelope mind_abi ('${env.mindAbi}') disagrees with manifest ('${man.mindAbi}').`,
      });
    }
  }

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity === "warning").length;
  const score = Math.max(0, 100 - errorCount * 15 - warningCount * 5);

  return {
    scriptFunctions: script.functions,
    scriptMemoryKeys: script.memoryKeys,
    scriptCardParams: script.cardParams,
    envelopeFieldIds: envFieldIds,
    manifestFunctions: man.functions,
    manifestMemoryKeys: man.memoryKeys,
    errorCount,
    warningCount,
    score,
    findings,
  };
}

/**
 * Synchronize a doctrine `.manifest.json` against its companion `.rhai` source
 * and `.envelope.json` (functions, memory_keys, source_bytes, declared_class, mind_abi).
 */
export function syncManifestToTriad(
  scriptSource: string,
  envelopeDoc: JsonValue | null,
  manifestDoc: JsonValue,
  envelopeRawText?: string,
): { updated: JsonValue; fixedCount: number } {
  if (!manifestDoc || typeof manifestDoc !== "object" || Array.isArray(manifestDoc)) {
    return { updated: manifestDoc, fixedCount: 0 };
  }
  const script = analyzeMindScript(scriptSource);
  const env = analyzeMindEnvelope(envelopeDoc);
  const man = analyzeDoctrineManifest(manifestDoc);
  const next = cloneDoc(manifestDoc);
  let fixedCount = 0;

  if (
    script.functions.length > 0 &&
    JSON.stringify(man.functions) !== JSON.stringify(script.functions)
  ) {
    next.functions = [...script.functions];
    fixedCount += 1;
  }
  if (JSON.stringify(man.memoryKeys) !== JSON.stringify(script.memoryKeys)) {
    next.memory_keys = [...script.memoryKeys];
    fixedCount += 1;
  }
  if (script.byteCount > 0 && man.sourceBytes !== script.byteCount) {
    next.source_bytes = script.byteCount;
    fixedCount += 1;
  }
  if (scriptSource.length > 0 && ("source_sha256" in next || man.sourceSha256)) {
    const expectedSrcSha = sha256HexUtf8(scriptSource);
    if (next.source_sha256 !== expectedSrcSha) {
      next.source_sha256 = expectedSrcSha;
      fixedCount += 1;
    }
  }
  if (envelopeDoc && typeof envelopeDoc === "object" && !Array.isArray(envelopeDoc)) {
    if ("envelope_sha256" in next || man.envelopeSha256) {
      const envText = envelopeRawText ?? `${JSON.stringify(envelopeDoc, null, 2)}\n`;
      const expectedEnvSha = sha256HexUtf8(envText);
      if (next.envelope_sha256 !== expectedEnvSha) {
        next.envelope_sha256 = expectedEnvSha;
        fixedCount += 1;
      }
    }
    if (env.declaredClass && man.declaredClass !== env.declaredClass) {
      if ("declared_class" in next || !("core" in next)) {
        next.declared_class = env.declaredClass;
      } else {
        next.core = env.declaredClass;
      }
      fixedCount += 1;
    }
    if (env.mindAbi && man.mindAbi && man.mindAbi !== env.mindAbi) {
      next.mind_abi = env.mindAbi;
      fixedCount += 1;
    }
  }

  return { updated: next as JsonValue, fixedCount };
}

export type DoctrineManifestClassPresetId =
  | "class_1_doctrine"
  | "class_2_line"
  | "class_3_command";

export interface DoctrineManifestClassPreset {
  id: DoctrineManifestClassPresetId;
  shortLabel: string;
  declaredClass: "I" | "II" | "III";
  opsCeiling: number;
  defaultRole: string;
  starterFunctions: string[];
  starterMemoryKeys: string[];
  starterProfiles: Array<{ name: string; behavior: string }>;
}

export const DOCTRINE_MANIFEST_CLASS_PRESETS: readonly DoctrineManifestClassPreset[] = [
  {
    id: "class_1_doctrine",
    shortLabel: "Class I",
    declaredClass: "I",
    opsCeiling: 1500,
    defaultRole: "picket",
    starterFunctions: ["think", "hold_lane"],
    starterMemoryKeys: ["phase", "target_id"],
    starterProfiles: [
      { name: "patrol", behavior: "Hold sector and warn intruders" },
      { name: "withdraw", behavior: "Break contact at threshold" },
    ],
  },
  {
    id: "class_2_line",
    shortLabel: "Class II",
    declaredClass: "II",
    opsCeiling: 3000,
    defaultRole: "line_combat",
    starterFunctions: ["think", "pick_target", "flank_step", "manage_heat"],
    starterMemoryKeys: ["phase", "target_id", "flank_dir", "heat_guard"],
    starterProfiles: [
      { name: "advance", behavior: "Close to effective range" },
      { name: "hold", behavior: "Hold hull-down firing line" },
      { name: "withdraw", behavior: "Fall back when armor drops" },
    ],
  },
  {
    id: "class_3_command",
    shortLabel: "Class III",
    declaredClass: "III",
    opsCeiling: 4500,
    defaultRole: "command_lance",
    starterFunctions: ["think", "pick_target", "assign_lance", "coordinate_focus", "manage_heat", "ew_counter"],
    starterMemoryKeys: ["phase", "target_id", "lance_focus", "flank_dir", "ew_mode", "heat_guard"],
    starterProfiles: [
      { name: "assault", behavior: "Focus-fire breakthrough with lance" },
      { name: "screen", behavior: "Escort high-value carrier hulls" },
      { name: "flank", behavior: "Envelop exposed rear arcs" },
      { name: "withdraw", behavior: "Coordinated fighting withdrawal" },
    ],
  },
];

/**
 * Apply a canonical Class I / II / III core-tier doctrine manifest preset,
 * preserving document metadata & schema key style while enforcing zero warnings.
 */
export function applyDoctrineManifestClassPreset(
  doc: JsonValue,
  presetId: DoctrineManifestClassPresetId | string,
): JsonValue {
  const preset = DOCTRINE_MANIFEST_CLASS_PRESETS.find((p) => p.id === presetId);
  if (!preset || !doc || typeof doc !== "object" || Array.isArray(doc)) return doc;
  const next = cloneDoc(doc);

  if ("declared_class" in next) {
    next.declared_class = preset.declaredClass;
  } else if ("core" in next) {
    next.core = preset.declaredClass;
  } else if ("rated_class" in next) {
    next.rated_class = preset.declaredClass;
  } else {
    next.declared_class = preset.declaredClass;
  }

  if ("ops_ceiling" in next || !("limits" in next)) {
    next.ops_ceiling = preset.opsCeiling;
  } else {
    const limits = asRecord(next.limits);
    next.limits = { ...limits, ops: preset.opsCeiling };
  }

  if (typeof next.role !== "string" || !next.role.trim()) {
    next.role = preset.defaultRole;
  }

  const existingFns = Array.isArray(next.functions)
    ? Array.from(new Set(next.functions.filter((f): f is string => typeof f === "string" && f.trim().length > 0)))
    : [];
  if (existingFns.length === 0) {
    next.functions = [...preset.starterFunctions];
  } else {
    if (!existingFns.includes("think")) existingFns.unshift("think");
    next.functions = existingFns.slice(0, 32);
  }

  const memCap = maxMemoryKeysForClass(preset.declaredClass);
  const existingMem = Array.isArray(next.memory_keys)
    ? Array.from(
        new Set(
          next.memory_keys.filter(
            (k): k is string => typeof k === "string" && k.length > 0 && k.length <= 24,
          ),
        ),
      )
    : [];
  next.memory_keys =
    existingMem.length === 0 ? [...preset.starterMemoryKeys] : existingMem.slice(0, memCap);

  const profCap = maxProfilesForClass(preset.declaredClass);
  const hasRoles = Array.isArray(next.roles) && next.roles.length > 0;
  if (!hasRoles) {
    const existingProfiles = Array.isArray(next.profiles) ? next.profiles : [];
    next.profiles =
      existingProfiles.length === 0
        ? preset.starterProfiles.map((p) => ({ ...p }))
        : existingProfiles.slice(0, profCap);
  }

  if (typeof next.source_sha256 === "string" && isHex64CaseInsensitive(next.source_sha256)) {
    next.source_sha256 = next.source_sha256.toLowerCase();
  }
  if (typeof next.envelope_sha256 === "string" && isHex64CaseInsensitive(next.envelope_sha256)) {
    next.envelope_sha256 = next.envelope_sha256.toLowerCase();
  }

  return next as JsonValue;
}

// =========================================================================
// Unified Mind Suite Readiness Scorecard & 1-Click 3-Format Hygiene Healer
// (`mind_script`, `mind_envelope`, `mind_manifest`) (PR 210 / Engine #92)
// =========================================================================

export type MindSuiteKind = "mind_script" | "mind_envelope" | "mind_manifest" | "unknown";
export type MindSuiteReadinessGrade = "A" | "B" | "C" | "D" | "F";

export interface MindSuiteReadinessFinding {
  severity: "error" | "warning";
  code: string;
  subject: string;
  autoFixable: boolean;
  message: string;
}

export interface MindSuiteTriadContext {
  scriptSource?: string;
  envelopeDoc?: JsonValue | null;
  envelopeRawText?: string;
}

export interface MindSuiteReadinessReport {
  suiteKind: MindSuiteKind;
  declaredClass: string;
  recommendedClass: string;
  itemCount: number;
  presetCount: number;
  sandboxErrorCount: number;
  hygieneWarningCount: number;
  totalErrors: number;
  totalWarnings: number;
  autoFixableCount: number;
  manualActionCount: number;
  readinessScore: number;
  grade: MindSuiteReadinessGrade;
  readyForRelease: boolean;
  findings: MindSuiteReadinessFinding[];
}

export interface MindSuiteHealResult {
  doc: JsonValue;
  changed: boolean;
  repairedSchemaFields: number;
  repairedPresetValues: number;
  prunedOrTrimmedItems: number;
  synthesizedItems: number;
  syncedTriadFields: number;
  totalActions: number;
  beforeReadiness: MindSuiteReadinessReport;
  afterReadiness: MindSuiteReadinessReport;
}

const VALID_MIND_CLASSES = ["0", "I", "II", "III"] as const;

function mindSuiteGrade(score: number): MindSuiteReadinessGrade {
  if (score >= 90) return "A";
  if (score >= 75) return "B";
  if (score >= 60) return "C";
  if (score >= 40) return "D";
  return "F";
}

function classOpsCap(declaredClass: string): number {
  if (declaredClass === "III") return 4500;
  if (declaredClass === "II") return 3000;
  return 1500;
}

/**
 * Unified release-readiness scorecard across all three TacSim tactical mind formats:
 * - `mind_script`: Rhai entry point, sandbox guardrails (D-UM-25/30), call-graph dead code & recursion
 * - `mind_envelope`: schema sections/widgets/choices, class profile caps, case collisions, preset sync
 * - `mind_manifest`: class/ops caps, D-UM-25/30 declarations, SHA-256 digests, optional triad integrity
 */
export function analyzeMindSuiteReadiness(
  doc: JsonValue | null,
  suiteKind: MindSuiteKind,
  triad?: MindSuiteTriadContext | null,
): MindSuiteReadinessReport {
  const findings: MindSuiteReadinessFinding[] = [];
  let declaredClass = "";
  let recommendedClass = "";
  let itemCount = 0;
  let presetCount = 0;
  let penalty = 0;

  const pushFinding = (
    severity: "error" | "warning",
    code: string,
    subject: string,
    autoFixable: boolean,
    message: string,
    pts: number,
  ) => {
    findings.push({ severity, code, subject, autoFixable, message });
    penalty += pts;
  };

  if (suiteKind === "mind_script") {
    const root = asRecord(doc);
    const source = typeof root.source === "string" ? root.source : "";
    const analysis = analyzeMindScript(source);
    const cg = auditMindCallGraph(source);
    recommendedClass = analysis.recommendedClass;
    itemCount = analysis.functions.length;

    if (analysis.warnings.some((w) => w.startsWith("Unclosed /*"))) {
      pushFinding(
        "error",
        "UNCLOSED_BLOCK_COMMENT",
        "source",
        true,
        "Unclosed /* block comment prevents Rhai compilation.",
        25,
      );
    }
    if (!analysis.hasThinkFn) {
      pushFinding(
        "error",
        "MISSING_THINK_ENTRYPOINT",
        "think",
        true,
        "Missing required `fn think(v, c)` entry point.",
        30,
      );
    }
    if (analysis.warnings.some((w) => w.startsWith("Unbounded"))) {
      pushFinding(
        "warning",
        "UNBOUNDED_LOOP",
        "source",
        false,
        "Unbounded `loop {}` detected; prefer bounded `for` loops.",
        10,
      );
    }
    if (analysis.forbiddenSymbols.length > 0) {
      pushFinding(
        "error",
        "FORBIDDEN_SANDBOX_SYMBOL",
        analysis.forbiddenSymbols[0]!,
        false,
        `Sandbox-disabled symbol(s): ${analysis.forbiddenSymbols.join(", ")}.`,
        25,
      );
    }
    if (analysis.unknownCalls.length > 0) {
      pushFinding(
        "error",
        "UNKNOWN_HOST_CALL",
        analysis.unknownCalls[0]!,
        false,
        `Unknown host function call(s): ${analysis.unknownCalls.join(", ")}.`,
        18,
      );
    }
    if (analysis.functions.length > MIND_SANDBOX_MAX_FUNCTIONS) {
      pushFinding(
        "error",
        "TOO_MANY_FUNCTIONS",
        "functions",
        false,
        `Script defines ${analysis.functions.length} functions (limit ${MIND_SANDBOX_MAX_FUNCTIONS}).`,
        18,
      );
    }
    const longKeys = analysis.memoryKeys.filter((k) => k.length > MIND_SANDBOX_MAX_MEMORY_KEY_CHARS);
    if (longKeys.length > 0) {
      pushFinding(
        "error",
        "MEMORY_KEY_TOO_LONG",
        longKeys[0]!,
        false,
        `Memory key(s) exceed ${MIND_SANDBOX_MAX_MEMORY_KEY_CHARS} chars: ${longKeys.join(", ")}.`,
        16,
      );
    }
    if (analysis.memoryKeys.length > MIND_SANDBOX_MAX_MEMORY_KEYS_CLASS_III) {
      pushFinding(
        "error",
        "TOO_MANY_MEMORY_KEYS",
        "memory_keys",
        false,
        `Script writes ${analysis.memoryKeys.length} memory keys (Class III cap ${MIND_SANDBOX_MAX_MEMORY_KEYS_CLASS_III}).`,
        18,
      );
    }
    if (analysis.estimatedOps > 4500) {
      pushFinding(
        "warning",
        "OPS_EXCEEDS_CLASS_III",
        "think",
        false,
        `Static worst-case estimate (${analysis.estimatedOps} ops/think) exceeds Class III ceiling (4,500 ops).`,
        6,
      );
    }
    if (analysis.apiCalls.length === 0 && source.trim().length > 0 && analysis.hasThinkFn) {
      pushFinding(
        "warning",
        "NO_TACTICAL_API_CALLS",
        "think",
        false,
        "No tactical host calls detected in script.",
        8,
      );
    }
    if (cg.hasRecursion) {
      pushFinding(
        "error",
        "RECURSIVE_CALL_CYCLE",
        "think",
        false,
        "Recursive function call cycle detected in mind call graph.",
        20,
      );
    }
    if (cg.reachableFunctions.includes("think")) {
      for (const deadFn of cg.deadFunctions) {
        pushFinding(
          "warning",
          "DEAD_FUNCTION",
          deadFn,
          true,
          `Helper function \`${deadFn}()\` is unreachable from \`think()\`.`,
          8,
        );
      }
    }
  } else if (suiteKind === "mind_envelope") {
    const env = analyzeMindEnvelope(doc);
    declaredClass = env.declaredClass;
    recommendedClass = (VALID_MIND_CLASSES as readonly string[]).includes(env.declaredClass)
      ? env.declaredClass
      : "II";
    itemCount = env.fields.length;
    presetCount = env.presetNames.length;

    for (const f of env.findings) {
      pushFinding(
        f.severity,
        f.code,
        f.fieldId ?? f.preset ?? "schema",
        true,
        f.message,
        f.severity === "error" ? 15 : 5,
      );
    }
    if (env.fields.length > 0 && env.presetNames.length === 0) {
      pushFinding(
        "warning",
        "EMPTY_ENVELOPE_PRESETS",
        "presets",
        true,
        "Mind envelope declares controls but has no presets or profiles authored.",
        10,
      );
    }
  } else if (suiteKind === "mind_manifest") {
    const root = asRecord(doc);
    const man = analyzeDoctrineManifest(doc);
    declaredClass = man.declaredClass;
    recommendedClass = (VALID_MIND_CLASSES as readonly string[]).includes(man.declaredClass)
      ? man.declaredClass
      : "I";
    itemCount = man.functions.length + man.profiles.length;
    presetCount = man.profiles.length;

    if (typeof root.name !== "string" || !root.name.trim()) {
      pushFinding("error", "MISSING_MANIFEST_NAME", "name", true, "Doctrine manifest is missing a non-empty name.", 15);
    }
    if (!(VALID_MIND_CLASSES as readonly string[]).includes(man.declaredClass)) {
      pushFinding(
        "error",
        "INVALID_DECLARED_CLASS",
        "declared_class",
        true,
        `Declared class '${man.declaredClass}' must be 0, I, II, or III.`,
        18,
      );
    }
    const hasScriptSrc = Boolean(triad?.scriptSource && triad.scriptSource.length > 0);
    const hasEnvDoc = Boolean(triad?.envelopeDoc && typeof triad.envelopeDoc === "object" && !Array.isArray(triad.envelopeDoc));
    if (man.isHouseOrAcceptance && !man.sourceShaValid) {
      pushFinding(
        "error",
        "INVALID_SOURCE_SHA256",
        "source_sha256",
        isHex64CaseInsensitive(man.sourceSha256) || hasScriptSrc,
        "source_sha256 must be 64 lowercase hex characters.",
        20,
      );
    }
    if (man.envelopeSha256 && !man.envelopeShaValid) {
      pushFinding(
        "error",
        "INVALID_ENVELOPE_SHA256",
        "envelope_sha256",
        isHex64CaseInsensitive(man.envelopeSha256) || hasEnvDoc,
        "envelope_sha256 must be 64 lowercase hex characters.",
        20,
      );
    }
    const cap = classOpsCap(man.declaredClass);
    if (man.opsCeiling > cap || man.opsCeiling < 250) {
      pushFinding(
        "error",
        "OPS_CEILING_OUT_OF_CLASS_CAP",
        "ops_ceiling",
        true,
        `Ops ceiling (${man.opsCeiling}) must lie within 250..=${cap} for Class ${man.declaredClass}.`,
        16,
      );
    }
    if (man.isHouseOrAcceptance && !man.functions.includes("think")) {
      pushFinding(
        "error",
        "MISSING_MANIFEST_THINK",
        "functions",
        true,
        "Declared functions list is missing entrypoint 'think'.",
        18,
      );
    }
    if (man.functions.length > MIND_SANDBOX_MAX_FUNCTIONS) {
      pushFinding(
        "error",
        "TOO_MANY_MANIFEST_FUNCTIONS",
        "functions",
        true,
        `Declared functions (${man.functions.length}) exceed D-UM-25 limit (${MIND_SANDBOX_MAX_FUNCTIONS}).`,
        16,
      );
    }
    if (new Set(man.functions).size !== man.functions.length) {
      pushFinding(
        "warning",
        "DUPLICATE_MANIFEST_FUNCTIONS",
        "functions",
        true,
        "Declared functions list contains duplicate entries.",
        8,
      );
    }
    const memCap = maxMemoryKeysForClass(man.declaredClass);
    if (man.memoryKeys.length > memCap) {
      pushFinding(
        "error",
        "TOO_MANY_MANIFEST_MEMORY_KEYS",
        "memory_keys",
        true,
        `Declared memory_keys (${man.memoryKeys.length}) exceed Class ${man.declaredClass} cap (${memCap}).`,
        16,
      );
    }
    const badMemKeys = man.memoryKeys.filter((k) => k.length === 0 || k.length > MIND_SANDBOX_MAX_MEMORY_KEY_CHARS);
    if (badMemKeys.length > 0) {
      pushFinding(
        "error",
        "INVALID_MANIFEST_MEMORY_KEY",
        "memory_keys",
        true,
        `Declared memory_keys contain empty or >24-char key(s).`,
        16,
      );
    }
    if (new Set(man.memoryKeys).size !== man.memoryKeys.length) {
      pushFinding(
        "warning",
        "DUPLICATE_MANIFEST_MEMORY_KEYS",
        "memory_keys",
        true,
        "Declared memory_keys list contains duplicate entries.",
        8,
      );
    }

    if (hasScriptSrc || hasEnvDoc) {
      const triadReport = auditDoctrineTriad(
        triad?.scriptSource ?? "",
        triad?.envelopeDoc ?? null,
        doc,
        triad?.envelopeRawText,
      );
      for (const tf of triadReport.findings) {
        if (tf.code === "UNDECLARED_CARD_PARAM" || tf.code === "UNUSED_ENVELOPE_FIELD") continue;
        if (tf.code === "SOURCE_SHA256_MISMATCH" && !man.sourceShaValid) continue;
        if (tf.code === "ENVELOPE_SHA256_MISMATCH" && !man.envelopeShaValid) continue;
        pushFinding(
          tf.severity,
          tf.code,
          tf.symbol ?? "manifest",
          true,
          tf.message,
          tf.severity === "error" ? 15 : 5,
        );
      }
    }
  }

  const totalErrors = findings.filter((f) => f.severity === "error").length;
  const totalWarnings = findings.length - totalErrors;
  const autoFixableCount = findings.filter((f) => f.autoFixable).length;
  const manualActionCount = findings.length - autoFixableCount;
  const readinessScore = Math.max(0, Math.min(100, 100 - penalty));
  const grade = mindSuiteGrade(readinessScore);
  const readyForRelease = totalErrors === 0 && readinessScore >= 85;

  return {
    suiteKind,
    declaredClass,
    recommendedClass,
    itemCount,
    presetCount,
    sandboxErrorCount: totalErrors,
    hygieneWarningCount: totalWarnings,
    totalErrors,
    totalWarnings,
    autoFixableCount,
    manualActionCount,
    readinessScore,
    grade,
    readyForRelease,
    findings,
  };
}

/**
 * 1-Click 3-Format Mind Suite Hygiene Healer (`mind_script`, `mind_envelope`, `mind_manifest`):
 * - `mind_script`: closes unclosed block comments, synthesizes missing `fn think(v, c)`, prunes dead helpers
 * - `mind_envelope`: normalizes class, trims/dedups sections/fields/choices/presets/profiles, clamps & syncs, seeds starter preset if empty
 * - `mind_manifest`: fills blank name, normalizes class/ops/digests, enforces D-UM-25/30 caps & key lengths, optionally syncs triad
 */
export function healMindSuite(
  doc: JsonValue,
  suiteKind: MindSuiteKind,
  triad?: MindSuiteTriadContext | null,
): MindSuiteHealResult {
  const beforeReadiness = analyzeMindSuiteReadiness(doc, suiteKind, triad);
  if (beforeReadiness.autoFixableCount === 0 || suiteKind === "unknown") {
    return {
      doc: JSON.parse(JSON.stringify(doc)) as JsonValue,
      changed: false,
      repairedSchemaFields: 0,
      repairedPresetValues: 0,
      prunedOrTrimmedItems: 0,
      synthesizedItems: 0,
      syncedTriadFields: 0,
      totalActions: 0,
      beforeReadiness,
      afterReadiness: beforeReadiness,
    };
  }

  let workingDoc: JsonValue =
    doc && typeof doc === "object" && !Array.isArray(doc)
      ? (JSON.parse(JSON.stringify(doc)) as JsonValue)
      : ({} as JsonValue);
  let repairedSchemaFields = 0;
  let repairedPresetValues = 0;
  let prunedOrTrimmedItems = 0;
  let synthesizedItems = 0;
  let syncedTriadFields = 0;

  if (suiteKind === "mind_script") {
    const root = workingDoc as Record<string, unknown>;
    let src = typeof root.source === "string" ? root.source : "";
    let analysis = analyzeMindScript(src);

    if (analysis.warnings.some((w) => w.startsWith("Unclosed /*"))) {
      src = src.endsWith("\n") ? `${src}*/\n` : `${src}\n*/\n`;
      repairedSchemaFields++;
      analysis = analyzeMindScript(src);
    }
    if (!analysis.hasThinkFn) {
      if (src.trim().length === 0) {
        src = buildMindStarterTemplate("picket");
      } else {
        const sep = src.endsWith("\n") ? "\n" : "\n\n";
        src = `${src}${sep}fn think(v, c) {\n    hold();\n    trace("standby");\n}\n`;
      }
      synthesizedItems++;
    }
    const cg = auditMindCallGraph(src);
    if (cg.deadFunctions.length > 0 && cg.reachableFunctions.includes("think")) {
      const pruned = pruneDeadMindFunctions(src);
      if (pruned.prunedFunctions.length > 0) {
        src = pruned.source;
        prunedOrTrimmedItems += pruned.prunedFunctions.length;
      }
    }
    root.source = src;
  } else if (suiteKind === "mind_envelope") {
    const root = workingDoc as Record<string, unknown>;
    if (
      typeof root.declared_class === "string" &&
      !(VALID_MIND_CLASSES as readonly string[]).includes(root.declared_class)
    ) {
      root.declared_class = "II";
      repairedSchemaFields++;
    }
    const effectiveClass = typeof root.declared_class === "string" ? root.declared_class : "II";

    if (root.schema && typeof root.schema === "object" && !Array.isArray(root.schema)) {
      const schema = root.schema as Record<string, unknown>;
      if (Array.isArray(schema.sections)) {
        let sectionsArr: unknown[] = schema.sections;
        if (sectionsArr.length > MAX_ENVELOPE_SECTIONS) {
          prunedOrTrimmedItems += sectionsArr.length - MAX_ENVELOPE_SECTIONS;
          sectionsArr = sectionsArr.slice(0, MAX_ENVELOPE_SECTIONS);
          schema.sections = sectionsArr;
        }
        const seenSections = new Set<string>();
        const seenFields = new Set<string>();
        let totalFields = 0;

        for (let si = 0; si < sectionsArr.length; si++) {
          const secRaw = sectionsArr[si];
          if (!secRaw || typeof secRaw !== "object" || Array.isArray(secRaw)) continue;
          const so = secRaw as Record<string, unknown>;
          const baseSecId = typeof so.id === "string" && so.id.trim() ? so.id : `sec_${si}`;
          if (seenSections.has(baseSecId)) {
            let n = 2;
            while (seenSections.has(`${baseSecId}_${n}`)) n++;
            so.id = `${baseSecId}_${n}`;
            seenSections.add(so.id as string);
            repairedSchemaFields++;
          } else {
            seenSections.add(baseSecId);
          }

          if (Array.isArray(so.fields)) {
            const keptFields: unknown[] = [];
            for (const fRaw of so.fields) {
              if (!fRaw || typeof fRaw !== "object" || Array.isArray(fRaw)) continue;
              const fo = fRaw as Record<string, unknown>;
              const rawFid = typeof fo.id === "string" ? fo.id : "";
              if (!rawFid) continue;
              if (totalFields >= MAX_ENVELOPE_FIELDS) {
                prunedOrTrimmedItems++;
                continue;
              }
              totalFields++;
              if (seenFields.has(rawFid)) {
                let n = 2;
                while (seenFields.has(`${rawFid}_${n}`)) n++;
                fo.id = `${rawFid}_${n}`;
                seenFields.add(fo.id as string);
                repairedSchemaFields++;
              } else {
                seenFields.add(rawFid);
              }
              if (fo.widget && typeof fo.widget === "object" && !Array.isArray(fo.widget)) {
                const w = fo.widget as Record<string, unknown>;
                const kind = typeof w.kind === "string" ? w.kind : "slider";
                if (kind === "choice") {
                  const rawChoices = Array.isArray(w.choices)
                    ? w.choices.filter((c): c is string => typeof c === "string" && c.length > 0)
                    : [];
                  if (rawChoices.length === 0) {
                    w.choices = ["default", "alt"];
                    w.default = "default";
                    synthesizedItems++;
                  } else if (rawChoices.length > MAX_CHOICE_OPTIONS) {
                    prunedOrTrimmedItems += rawChoices.length - MAX_CHOICE_OPTIONS;
                    w.choices = rawChoices.slice(0, MAX_CHOICE_OPTIONS);
                  }
                } else if (kind === "slider") {
                  const min = typeof w.min === "number" ? w.min : 0;
                  const max = typeof w.max === "number" ? w.max : 100;
                  const step = typeof w.step === "number" ? w.step : 1;
                  if (min <= max && step > 0 && isOffStep(max, min, step) && max - min < step) {
                    w.max = min + step;
                    repairedSchemaFields++;
                  }
                }
              }
              keptFields.push(fo);
            }
            so.fields = keptFields;
          }
        }
      }
    }

    const cleanBucket = (bucketKey: "presets" | "profiles", cap: number) => {
      const rawBucket = root[bucketKey];
      if (!rawBucket || typeof rawBucket !== "object" || Array.isArray(rawBucket)) return;
      const bucket = rawBucket as Record<string, unknown>;
      const nextBucket: Record<string, unknown> = {};
      const lowerSeen = new Set<string>();
      let count = 0;
      let changedBucket = false;
      for (const k of Object.keys(bucket)) {
        const low = k.toLowerCase();
        if (lowerSeen.has(low)) {
          repairedPresetValues++;
          changedBucket = true;
          continue;
        }
        if (count >= cap) {
          prunedOrTrimmedItems++;
          changedBucket = true;
          continue;
        }
        lowerSeen.add(low);
        nextBucket[k] = bucket[k];
        count++;
      }
      if (changedBucket) {
        root[bucketKey] = nextBucket;
      }
    };
    cleanBucket("presets", MAX_ENVELOPE_PRESETS);
    cleanBucket("profiles", maxProfilesForClass(effectiveClass));

    const clamped = clampAndSyncEnvelopePresets(workingDoc);
    if (clamped.fixedCount > 0) {
      workingDoc = clamped.updated;
      repairedPresetValues += clamped.fixedCount;
    }

    const midEnv = analyzeMindEnvelope(workingDoc);
    if (midEnv.fields.length > 0 && midEnv.presetNames.length === 0) {
      workingDoc = addEnvelopePreset(workingDoc, "Standard");
      synthesizedItems++;
    }
  } else if (suiteKind === "mind_manifest") {
    const root = workingDoc as Record<string, unknown>;
    if (typeof root.name !== "string" || !root.name.trim()) {
      root.name = "Unnamed Doctrine";
      repairedSchemaFields++;
    }
    const initMan = analyzeDoctrineManifest(workingDoc);
    if (!(VALID_MIND_CLASSES as readonly string[]).includes(initMan.declaredClass)) {
      if ("declared_class" in root) root.declared_class = "I";
      else if ("core" in root) root.core = "I";
      else if ("rated_class" in root) root.rated_class = "I";
      else root.declared_class = "I";
      repairedSchemaFields++;
    }

    const repRes = repairDoctrineManifest(workingDoc);
    if (repRes.fixedCount > 0) {
      workingDoc = repRes.updated;
      repairedSchemaFields += repRes.fixedCount;
    }

    const mRoot = workingDoc as Record<string, unknown>;
    const curMan = analyzeDoctrineManifest(workingDoc);
    if (Array.isArray(mRoot.functions) && curMan.functions.length > MIND_SANDBOX_MAX_FUNCTIONS) {
      const hasThink = curMan.functions.includes("think");
      const trimmed = hasThink
        ? [...curMan.functions.filter((f) => f !== "think").slice(0, MIND_SANDBOX_MAX_FUNCTIONS - 1), "think"]
        : curMan.functions.slice(0, MIND_SANDBOX_MAX_FUNCTIONS);
      prunedOrTrimmedItems += curMan.functions.length - trimmed.length;
      mRoot.functions = trimmed;
    }

    if (Array.isArray(mRoot.memory_keys)) {
      const memCap = maxMemoryKeysForClass(curMan.declaredClass);
      const validMem = curMan.memoryKeys.filter(
        (k) => k.length > 0 && k.length <= MIND_SANDBOX_MAX_MEMORY_KEY_CHARS,
      );
      const trimmedMem = validMem.slice(0, memCap);
      if (trimmedMem.length !== curMan.memoryKeys.length) {
        prunedOrTrimmedItems += curMan.memoryKeys.length - trimmedMem.length;
        mRoot.memory_keys = trimmedMem;
      }
    }

    const hasScriptSrc = Boolean(triad?.scriptSource && triad.scriptSource.length > 0);
    const hasEnvDoc = Boolean(triad?.envelopeDoc && typeof triad.envelopeDoc === "object" && !Array.isArray(triad.envelopeDoc));
    if (hasScriptSrc || hasEnvDoc) {
      const synced = syncManifestToTriad(
        triad?.scriptSource ?? "",
        triad?.envelopeDoc ?? null,
        workingDoc,
        triad?.envelopeRawText,
      );
      if (synced.fixedCount > 0) {
        workingDoc = synced.updated;
        syncedTriadFields += synced.fixedCount;
        const postSyncRep = repairDoctrineManifest(workingDoc);
        if (postSyncRep.fixedCount > 0) {
          workingDoc = postSyncRep.updated;
          repairedSchemaFields += postSyncRep.fixedCount;
        }
      }
    }
  }

  const afterReadiness = analyzeMindSuiteReadiness(workingDoc, suiteKind, triad);
  const totalActions =
    repairedSchemaFields +
    repairedPresetValues +
    prunedOrTrimmedItems +
    synthesizedItems +
    syncedTriadFields;

  return {
    doc: workingDoc,
    changed: totalActions > 0,
    repairedSchemaFields,
    repairedPresetValues,
    prunedOrTrimmedItems,
    synthesizedItems,
    syncedTriadFields,
    totalActions,
    beforeReadiness,
    afterReadiness,
  };
}

// =========================================================================
// Fleet-Wide Mind Doctrine Suite Compatibility & ABI Coverage Matrix (PR 260 / Engine #142)
// =========================================================================

export const CANONICAL_MIND_ABI = "rhai=1.26.0;api=10;stock=3";

export type MindFleetFindingCode =
  | "EMPTY_MIND_FLEET"
  | "INCOMPLETE_MIND_BUNDLE"
  | "ABI_VERSION_DRIFT"
  | "CLASS_MISMATCH_IN_BUNDLE"
  | "PARTIAL_TRIAD_BUNDLE"
  | "DOCTRINE_READINESS_ERRORS"
  | "DUPLICATE_CONTENT_ID"
  | "DUPLICATE_DOCTRINE_NAME"
  | "MISSING_CLASS_TIER_COVERAGE";

export interface MindDoctrineBundleInput {
  id: string;
  manifestDoc?: JsonValue | null;
  envelopeDoc?: JsonValue | null;
  envelopeRawText?: string | null;
  scriptSource?: string | null;
}

export interface MindDoctrineFleetRow {
  id: string;
  name: string;
  contentId: string;
  declaredClass: string;
  opsCeiling: number;
  mindAbi: string;
  abiAligned: boolean;
  hasManifest: boolean;
  hasEnvelope: boolean;
  hasScript: boolean;
  triadComplete: boolean;
  presetCount: number;
  readinessScore: number;
  readinessGrade: MindSuiteReadinessGrade;
  errorCount: number;
  warningCount: number;
  readyForFleet: boolean;
}

export interface MindFleetClassCoverageRow {
  coreClass: "I" | "II" | "III";
  opsCap: number;
  count: number;
  covered: boolean;
}

export interface MindFleetFinding {
  severity: "error" | "warning";
  code: MindFleetFindingCode;
  doctrineId: string;
  message: string;
}

export interface MindDoctrineFleetMatrixReport {
  canonicalAbi: string;
  totalDoctrines: number;
  completeTriadCount: number;
  abiAlignedCount: number;
  abiDriftedCount: number;
  readyDoctrineCount: number;
  coveredClassCount: number;
  missingClasses: Array<"I" | "II" | "III">;
  avgReadinessScore: number;
  errorCount: number;
  warningCount: number;
  fleetScore: number;
  grade: MindSuiteReadinessGrade;
  classCoverage: MindFleetClassCoverageRow[];
  rows: MindDoctrineFleetRow[];
  findings: MindFleetFinding[];
  summary: string;
  markdownMatrix: string;
}

const FLEET_TARGET_CLASSES: ReadonlyArray<"I" | "II" | "III"> = ["I", "II", "III"];

function cmpOrdinalMind(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function roundIntAwayMind(val: number): number {
  return val >= 0 ? Math.floor(val + 0.5) : -Math.floor(-val + 0.5);
}

function mindFleetGrade(score: number): MindSuiteReadinessGrade {
  if (score >= 90) return "A";
  if (score >= 80) return "B";
  if (score >= 70) return "C";
  if (score >= 60) return "D";
  return "F";
}

/**
 * Audit a multi-doctrine fleet of Mind triads (manifest + envelope + Rhai script)
 * across canonical ABI compatibility, triad completeness, Core Class I/II/III
 * coverage, content_id/name uniqueness, and weakest-first readiness ranking
 * (PR 260 / Engine #142).
 */
export function auditMindDoctrineFleetMatrix(
  bundles: readonly MindDoctrineBundleInput[],
): MindDoctrineFleetMatrixReport {
  const sortedBundles = [...(bundles ?? [])].sort((a, b) =>
    cmpOrdinalMind((a.id ?? "").trim(), (b.id ?? "").trim()),
  );

  const rows: MindDoctrineFleetRow[] = [];
  const findings: MindFleetFinding[] = [];
  const contentIdOwners = new Map<string, string[]>();
  const lowerNameOwners = new Map<string, string[]>();
  const classCounts: Record<string, number> = { "0": 0, I: 0, II: 0, III: 0 };

  if (sortedBundles.length === 0) {
    findings.push({
      severity: "error",
      code: "EMPTY_MIND_FLEET",
      doctrineId: "fleet",
      message: "No mind doctrines provided in fleet bundle list.",
    });
  }

  for (const b of sortedBundles) {
    const id = (b.id ?? "").trim() || "unnamed";
    const hasManifest = Boolean(
      b.manifestDoc && typeof b.manifestDoc === "object" && !Array.isArray(b.manifestDoc),
    );
    const hasEnvelope = Boolean(
      b.envelopeDoc && typeof b.envelopeDoc === "object" && !Array.isArray(b.envelopeDoc),
    );
    const scriptText = typeof b.scriptSource === "string" ? b.scriptSource : "";
    const hasScript = scriptText.trim().length > 0;
    const triadComplete = hasManifest && hasEnvelope && hasScript;

    const man = hasManifest ? analyzeDoctrineManifest(b.manifestDoc!) : null;
    const env = hasEnvelope ? analyzeMindEnvelope(b.envelopeDoc!) : null;
    const scr = hasScript ? analyzeMindScript(scriptText) : null;

    let readiness: MindSuiteReadinessReport | null = null;
    if (hasManifest) {
      readiness = analyzeMindSuiteReadiness(b.manifestDoc!, "mind_manifest", {
        scriptSource: hasScript ? scriptText : undefined,
        envelopeDoc: hasEnvelope ? b.envelopeDoc! : null,
        envelopeRawText: b.envelopeRawText ?? undefined,
      });
    } else if (hasEnvelope) {
      readiness = analyzeMindSuiteReadiness(b.envelopeDoc!, "mind_envelope");
    } else if (hasScript) {
      readiness = analyzeMindSuiteReadiness(
        { kind: "mind_script", source: scriptText } as JsonValue,
        "mind_script",
      );
    }

    const name = man?.name && man.name !== "Unnamed Doctrine" ? man.name : id;
    const contentId = man?.contentId ?? "";
    const declaredClass =
      man?.declaredClass || env?.declaredClass || (scr?.recommendedClass && scr.recommendedClass !== "exceeds" ? scr.recommendedClass : "I");
    const opsCeiling = man ? man.opsCeiling : classOpsCap(declaredClass);
    const mindAbi = man?.mindAbi || env?.mindAbi || "";
    const abiAligned = !mindAbi || mindAbi === CANONICAL_MIND_ABI;
    const presetCount = env
      ? env.presetNames.length
      : man
        ? man.profiles.length
        : 0;
    const readinessScore = readiness ? readiness.readinessScore : 0;
    const readinessGrade: MindSuiteReadinessGrade = readiness ? readiness.grade : "F";
    const readinessErrors = readiness ? readiness.totalErrors : 1;
    const readinessWarnings = readiness ? readiness.totalWarnings : 0;

    if (!hasManifest && !hasEnvelope && !hasScript) {
      findings.push({
        severity: "error",
        code: "INCOMPLETE_MIND_BUNDLE",
        doctrineId: id,
        message: `Doctrine '${id}' contains no manifest, envelope, or script payload.`,
      });
    } else {
      if (mindAbi && !abiAligned) {
        findings.push({
          severity: "error",
          code: "ABI_VERSION_DRIFT",
          doctrineId: id,
          message: `Doctrine '${id}' targets ABI '${mindAbi}' instead of canonical '${CANONICAL_MIND_ABI}'.`,
        });
      }
      if (
        man &&
        env &&
        man.declaredClass &&
        env.declaredClass &&
        man.declaredClass !== env.declaredClass
      ) {
        findings.push({
          severity: "error",
          code: "CLASS_MISMATCH_IN_BUNDLE",
          doctrineId: id,
          message: `Doctrine '${id}' declares Class ${man.declaredClass} in manifest vs Class ${env.declaredClass} in envelope.`,
        });
      }
      if (!triadComplete) {
        const missingParts: string[] = [];
        if (!hasManifest) missingParts.push("manifest");
        if (!hasEnvelope) missingParts.push("envelope");
        if (!hasScript) missingParts.push("script");
        findings.push({
          severity: "warning",
          code: "PARTIAL_TRIAD_BUNDLE",
          doctrineId: id,
          message: `Doctrine '${id}' is missing triad sibling(s): ${missingParts.join(", ")}.`,
        });
      }
      if (readiness && readiness.totalErrors > 0) {
        findings.push({
          severity: "error",
          code: "DOCTRINE_READINESS_ERRORS",
          doctrineId: id,
          message: `Doctrine '${id}' has ${readiness.totalErrors} readiness error(s) (score ${readiness.readinessScore}%).`,
        });
      }
    }

    if (declaredClass in classCounts) {
      classCounts[declaredClass] = (classCounts[declaredClass] ?? 0) + 1;
    }

    if (contentId) {
      const list = contentIdOwners.get(contentId) ?? [];
      list.push(id);
      contentIdOwners.set(contentId, list);
    }
    const lowerName = name.trim().toLowerCase();
    if (lowerName) {
      const list = lowerNameOwners.get(lowerName) ?? [];
      list.push(id);
      lowerNameOwners.set(lowerName, list);
    }

    const readyForFleet =
      (hasManifest || hasEnvelope || hasScript) &&
      readinessScore >= 85 &&
      readinessErrors === 0 &&
      abiAligned &&
      !(man && env && man.declaredClass && env.declaredClass && man.declaredClass !== env.declaredClass);

    rows.push({
      id,
      name,
      contentId,
      declaredClass,
      opsCeiling,
      mindAbi,
      abiAligned,
      hasManifest,
      hasEnvelope,
      hasScript,
      triadComplete,
      presetCount,
      readinessScore,
      readinessGrade,
      errorCount: readinessErrors,
      warningCount: readinessWarnings,
      readyForFleet,
    });
  }

  // Duplicate content_ids
  const sortedContentIds = [...contentIdOwners.keys()].sort(cmpOrdinalMind);
  for (const cid of sortedContentIds) {
    const owners = contentIdOwners.get(cid)!;
    if (owners.length > 1) {
      const sortedOwners = [...owners].sort(cmpOrdinalMind);
      findings.push({
        severity: "error",
        code: "DUPLICATE_CONTENT_ID",
        doctrineId: sortedOwners[0] ?? cid,
        message: `Duplicate content_id '${cid}' shared by ${sortedOwners.join(", ")}.`,
      });
    }
  }

  // Duplicate doctrine names
  const sortedLowerNames = [...lowerNameOwners.keys()].sort(cmpOrdinalMind);
  for (const ln of sortedLowerNames) {
    const owners = lowerNameOwners.get(ln)!;
    if (owners.length > 1) {
      const sortedOwners = [...owners].sort(cmpOrdinalMind);
      findings.push({
        severity: "warning",
        code: "DUPLICATE_DOCTRINE_NAME",
        doctrineId: sortedOwners[0] ?? ln,
        message: `Duplicate doctrine name shared by ${sortedOwners.join(", ")}.`,
      });
    }
  }

  // Class I / II / III tier coverage
  const classCoverage: MindFleetClassCoverageRow[] = [];
  const missingClasses: Array<"I" | "II" | "III"> = [];
  let coveredClassCount = 0;
  for (const cls of FLEET_TARGET_CLASSES) {
    const cnt = classCounts[cls] ?? 0;
    const cap = classOpsCap(cls);
    const covered = cnt > 0;
    classCoverage.push({ coreClass: cls, opsCap: cap, count: cnt, covered });
    if (covered) {
      coveredClassCount += 1;
    } else {
      missingClasses.push(cls);
      if (rows.length > 0) {
        findings.push({
          severity: "warning",
          code: "MISSING_CLASS_TIER_COVERAGE",
          doctrineId: `class_${cls}`,
          message: `Fleet mind catalog has zero Class ${cls} (${cap} ops) doctrines.`,
        });
      }
    }
  }

  // Sort rows weakest-first
  rows.sort(
    (a, b) =>
      a.readinessScore - b.readinessScore ||
      b.errorCount - a.errorCount ||
      cmpOrdinalMind(a.id, b.id),
  );

  let completeTriadCount = 0;
  let abiAlignedCount = 0;
  let abiDriftedCount = 0;
  let readyDoctrineCount = 0;
  let sumReadiness = 0;
  for (const r of rows) {
    if (r.triadComplete) completeTriadCount += 1;
    if (r.abiAligned) abiAlignedCount += 1;
    else abiDriftedCount += 1;
    if (r.readyForFleet) readyDoctrineCount += 1;
    sumReadiness += r.readinessScore;
  }

  const avgReadinessScore =
    rows.length === 0 ? 0 : roundIntAwayMind(sumReadiness / rows.length);
  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity !== "error").length;
  const fleetScore =
    rows.length === 0
      ? 0
      : Math.max(0, Math.min(100, 100 - errorCount * 18 - warningCount * 6));
  const grade = mindFleetGrade(fleetScore);

  const summary = `Mind Fleet Grade ${grade} (${fleetScore}%) · ${rows.length} doctrine(s) · ${abiAlignedCount}/${rows.length} ABI OK · ${completeTriadCount}/${rows.length} full triad · ${coveredClassCount}/3 classes · avg ${avgReadinessScore}% · ${errorCount}e/${warningCount}w`;

  const mdLines: string[] = [
    "## Mind Doctrine Fleet Compatibility & ABI Matrix",
    "",
    `- **Score:** Grade ${grade} (${fleetScore}%) — ${errorCount} error(s), ${warningCount} warning(s)`,
    `- **Canonical ABI:** \`${CANONICAL_MIND_ABI}\` (${abiAlignedCount}/${rows.length} aligned, ${abiDriftedCount} drifted)`,
    `- **Triads & Readiness:** ${completeTriadCount}/${rows.length} complete triad(s) · ${readyDoctrineCount}/${rows.length} fleet-ready · avg readiness ${avgReadinessScore}%`,
    `- **Core Class Coverage:** ${coveredClassCount}/3${missingClasses.length > 0 ? ` (missing: Class ${missingClasses.join(", Class ")})` : " (Class I, II, III covered)"}`,
    "",
    "### Core Class Tier Coverage",
    "",
    "| Class | Ops Cap | Doctrines | Status |",
    "| :---: | :---: | :---: | :---: |",
  ];

  for (const cc of classCoverage) {
    mdLines.push(
      `| Class ${cc.coreClass} | ${cc.opsCap} | ${cc.count} | ${cc.covered ? "Covered" : "Missing"} |`,
    );
  }

  if (rows.length > 0) {
    mdLines.push(
      "",
      "### Doctrine Matrix (Weakest First)",
      "",
      "| Doctrine | Class | Ops | ABI | Triad | Presets | Readiness |",
      "| :--- | :---: | :---: | :---: | :---: | :---: | :---: |",
    );
    for (const r of rows) {
      mdLines.push(
        `| \`${r.id}\` | ${r.declaredClass} | ${r.opsCeiling} | ${r.abiAligned ? "OK" : "Drifted"} | ${r.triadComplete ? "Full" : "Partial"} | ${r.presetCount} | ${r.readinessGrade} (${r.readinessScore}%) |`,
      );
    }
  }

  if (findings.length > 0) {
    mdLines.push("", "### Findings", "");
    for (const f of findings) {
      mdLines.push(`- **[${f.severity.toUpperCase()} / ${f.code}]** ${f.message}`);
    }
  }

  return {
    canonicalAbi: CANONICAL_MIND_ABI,
    totalDoctrines: rows.length,
    completeTriadCount,
    abiAlignedCount,
    abiDriftedCount,
    readyDoctrineCount,
    coveredClassCount,
    missingClasses,
    avgReadinessScore,
    errorCount,
    warningCount,
    fleetScore,
    grade,
    classCoverage,
    rows,
    findings,
    summary,
    markdownMatrix: mdLines.join("\n"),
  };
}
