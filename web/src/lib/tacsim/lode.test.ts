import { describe, expect, it } from "vitest";

import { type DrillFind, type HopperGood, LodeNews, readAsk, readContents, readFind, readHint } from "./lode";

const find = (id: string): DrillFind => ({ id, good: "recorder", title: "FLIGHT RECORDER", lines: [] });
const it1 = (good: string, qty: number, worthCr: number, unit = "case"): HopperGood => ({ good, label: good, unit, qty, worthCr });

describe("the news of a rig", () => {
  it("tells a find once, and not one that was there at login", () => {
    const news = new LodeNews();
    expect(news.find("#40", 1, find("40-7"))).toBeNull();
    expect(news.find("#40", 1, null)).toBeNull();
    expect(news.find("#40", 1, find("40-9"))).toBe("Rig 1 brought up a find: FLIGHT RECORDER");
    expect(news.find("#40", 1, find("40-9"))).toBeNull();
    // The map of the site has the same find.
    expect(news.find("TV-01", 1, find("40-9"))).toBeNull();
    news.clear();
    expect(news.find("#40", 1, find("40-11"))).toBeNull();
  });

  it("tells the best mineral that is new, and no ore, no cheap one and no find", () => {
    const news = new LodeNews();
    const prize = (contents: HopperGood[] | null, found: DrillFind | null = null) => news.prize("TV-01", 1, contents, found);
    expect(prize([it1("silver", 1, 200)])).toBeNull();
    expect(prize([it1("silver", 3, 600)])).toBe("Rig 1 brought up 2 cases silver, about 400 cr");
    expect(prize([it1("silver", 3, 600)])).toBeNull();
    expect(prize(null)).toBeNull();
    expect(prize([it1("silver", 3, 600), it1("strategic", 4, 3_280, "t"), it1("cobalt", 9, 540)])).toBeNull();
    expect(prize([it1("recorder", 1, 2_000), it1("silver", 3, 600)], find("1-1"))).toBeNull();
  });
});

describe("what a frame says of a core", () => {
  it("is nothing where the server does not say it", () => {
    expect([readHint(undefined), readContents(undefined), readAsk(null), readFind(null)]).toEqual([null, null, null, null]);
    expect(readContents([])).toEqual([]);
    expect(readHint({ group: null, strength: "loud" })).toBeNull();
  });
});
