import { readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";

import type { JsonValue } from "../proto";
import { UnitDesignRpc } from "./rpc";
import { designOf, drawsUnit, newDesignFrom } from "./unit-design";

const read = (path: string): JsonValue =>
  JSON.parse(readFileSync(new URL(`../../../../crates/${path}`, import.meta.url), "utf8")) as JsonValue;
const TANK = read("tacsim/content/units/line_tank.json");
const TANK_LOOK = read("mush-pixel/looks/tracked_tank.json");

type Pack = { manifest: Record<string, unknown>; entries: Record<string, { kind: string; def: Record<string, unknown> }> };

describe("a design of the world's registry (doc 31 D-31-9)", () => {
  it("starts from a shipped unit and its look, under ids and files of its own", () => {
    const before = JSON.stringify([TANK, TANK_LOOK]);
    const { primary, companions } = newDesignFrom(TANK, TANK_LOOK, "Heavy Mk1")!;
    // B-163: a design with a shipped unit's name does not take its file.
    expect(primary).toMatchObject({ id: "tacsim.pack.design.heavy_mk1", repoPath: "units/design_heavy_mk1.json", tab: "units" });
    const pack = primary.doc as unknown as Pack;
    expect(pack.manifest).toMatchObject({ id: "tacsim.pack.design.heavy_mk1", version: 1, kind: "rules_definition" });
    expect(Object.keys(pack.entries)).toEqual(["tacsim.unit.design.heavy_mk1"]);
    const shipped = (TANK as unknown as Pack).entries["tacsim.unit.line_tank"]!.def;
    expect(pack.entries["tacsim.unit.design.heavy_mk1"]!.def).toEqual({ ...shipped, label: "Heavy Mk1" });

    const look = companions[0]!;
    expect(look).toMatchObject({ id: "crates/mush-pixel/looks/design_heavy_mk1.json", tab: "looks" });
    expect(look.doc).toEqual({
      ...(TANK_LOOK as object),
      units: ["tacsim.unit.design.heavy_mk1"],
      label: "Heavy Mk1",
    });
    expect(drawsUnit(look.doc, "tacsim.unit.design.heavy_mk1")).toBe(true);
    expect(drawsUnit(TANK_LOOK, "tacsim.unit.design.heavy_mk1")).toBe(false);
    expect(JSON.stringify([TANK, TANK_LOOK])).toBe(before);
  });

  it("gives a unit without a look a bare one, and starts from units only", () => {
    const { companions } = newDesignFrom(TANK, null, "Probe")!;
    expect(companions[0]!.doc).toEqual({ units: ["tacsim.unit.design.probe"], label: "Probe", short: "??", size_cm: [500, 250] });
    expect(newDesignFrom(TANK_LOOK, null, "Probe")).toBeNull();
  });

  it("tells a design from a shipped unit, and reads what the registry takes", () => {
    const design = newDesignFrom(TANK, TANK_LOOK, "Probe")!.primary.doc;
    expect(designOf(design)).toMatchObject({ id: "tacsim.unit.design.probe", version: 1, rules: { label: "Probe" } });
    expect(designOf(TANK)).toBeNull();
    expect(designOf(TANK_LOOK)).toBeNull();
    expect(designOf(null)).toBeNull();
  });
});

describe("the unit_design invoke client", () => {
  type Handler = (e: { d: { id: number; result: { service: string; result: unknown } } }) => void;
  const request = { op: "publish", id: "tacsim.unit.design.x", version: 1, rules: {}, look: {} } as const;

  it("sends a publish and resolves with the server's answer", async () => {
    let handler: Handler = () => {};
    const sent: unknown[] = [];
    const answer = { status: "published", id: "tacsim.unit.design.x", version: 1, refusals: ["no"] };
    const client = {
      on: (_t: string, fn: Handler) => {
        handler = fn;
        return () => {};
      },
      invoke: (r: unknown) => {
        sent.push(r);
        queueMicrotask(() => handler({ d: { id: 1, result: { service: "unit_design", result: answer } } }));
        return 1;
      },
    };
    const rpc = new UnitDesignRpc(client as never);
    expect(await rpc.request(request)).toEqual(answer);
    expect(sent).toEqual([{ service: "unit_design", request }]);
    rpc.close();
  });

  it("answers offline as an error rather than throwing", async () => {
    const rpc = new UnitDesignRpc({ on: () => () => {}, invoke: () => null } as never);
    expect((await rpc.request(request)).status).toBe("error");
  });
});
