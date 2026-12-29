import { describe, expect, it } from "vitest";

import { deeperLabel, type DrillFind, type HopperGood, LodeNews, readAsk, readContents, readFind, readHint } from "./lode";

const find = (id: string): DrillFind => ({ id, good: "recorder", title: "FLIGHT RECORDER", lines: [] });
const it1 = (good: string, qty: number, worthCr: number, prize = true): HopperGood => ({ good, label: good, unit: "case", qty, worthCr, prize });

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

  it("tells the best mineral that is new, by the mark of the server and not by its price", () => {
    const news = new LodeNews();
    const prize = (contents: HopperGood[] | null) => news.prize("TV-01", 1, contents);
    expect(prize([it1("silver", 1, 160)])).toBeNull();
    expect(prize([it1("silver", 3, 480)])).toBe("Rig 1 brought up 2 cases silver, about 320 cr");
    expect(prize([it1("silver", 3, 480)])).toBeNull();
    expect(prize(null)).toBeNull();
    expect(prize([it1("wire gold", 2, 480, false), it1("silver", 3, 480)])).toBeNull();
  });
});

describe("what a frame says of a core", () => {
  it("has a risk on the button that is no more than what the sentence says", () => {
    const label = (sign: string, crush_pct: number) => deeperLabel(readAsk({ sign, crush_pct, text: "...", yes: null })!);
    expect(label("same", 82)).toBe("Go deeper (82 in 100 crushed)");
    // With no clear sign it can be a last core of 1 t, which nothing crushes.
    expect(label("none", 82)).toBe("Go deeper (82 in 100 full cores crushed)");
    expect(label("none", 0)).toBe("Go deeper");
  });

  it("is nothing where the server does not say it", () => {
    expect([readHint(undefined), readContents(undefined), readAsk(null), readFind(null)]).toEqual([null, null, null, null]);
    expect(readContents([])).toEqual([]);
    expect(readContents([{ good: "silver", prize: true }, { good: "ore" }])?.map((it) => it.prize)).toEqual([true, false]);
    expect(readHint({ group: null, strength: "loud" })).toBeNull();
  });
});
