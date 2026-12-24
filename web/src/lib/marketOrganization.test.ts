// The Market screen for an organization, and its renewal and fork (doc 53 unit CL.36). The sentences are in
// `fixtures/market/form_words.json`, which the tests of Unity and of the terminal read too.

import { readFileSync } from "node:fs";
import { resolve } from "node:path";

import { beforeEach, describe, expect, it } from "vitest";

import * as words from "./market";
import { formTitle, MarketStore } from "./stores/market.svelte";

type Json = Record<string, any>;
const fixture = (name: string): Json => JSON.parse(readFileSync(resolve(process.cwd(), "src/lib/fixtures/market", name), "utf8"));
const own = (name: string, over: Json = {}): Json => ({ ...fixture(name), ...over });

let store: MarketStore;
beforeEach(() => {
  store = new MarketStore();
});
function actFor(number: string): void {
  store.openOrganization();
  if (store.form?.kind === "organization") store.form.number = number;
}
/** The pages of organization 30, whose rows have only the acts that take one. */
function showOrganization(): void {
  actFor("30");
  expect(store.chooseOrganization()).toBeNull();
  store.apply("mind.market", own("market_page.json", { organization: 30 }));
  const owner = own("owner_page.json", { organization: 30, offers: null, more_offers: false });
  owner["rows"][0].actions = ["attest"];
  store.apply("mind.holdings", owner);
}

describe("the Market screen", () => {
  it("has the sentences of the other clients", () => {
    const said = words as unknown as Record<string, unknown>;
    const { sentences, titles, texts } = fixture("form_words.json");
    for (const [name, sentence] of Object.entries(sentences)) expect(said[name], name).toBe(sentence);
    expect(formTitle({ kind: "attest", filed: 7, name: "Drift Kestrel" })).toBe(titles.attest);
    expect(formTitle({ kind: "fork", licence: 41, name: "Kestrel Line", copy: "" })).toBe(titles.fork);
    expect(formTitle({ kind: "organization", number: "" })).toBe(titles.organization);
    expect(words.actsFor(30)).toBe(texts.acts_for);
    expect(words.renewalOfferText({ priceText: "21.00cr", termDays: 90, leftIcSeconds: 100_000 })).toBe(texts.renewal_offer);
    expect(words.licenseOfferText({ licence: 12, priceText: "9.00cr", expiresInSeconds: 60 })).toBe(texts.license_offer);
  });

  it("renews the owner's license of a filed mind", () => {
    const owner = fixture("owner_page.json");
    owner["rows"][0].actions.push("attest");
    store.apply("mind.holdings", owner);
    store.openRenew();
    expect(store.form).toEqual({ kind: "attest", filed: 7, name: "Drift Kestrel" });
    expect(store.build()).toEqual({ act: "attest", filed: 7 });
  });

  it("forks an open license of the player's own, under the name that they give", () => {
    store.apply("mind.holdings", fixture("paid_page.json"));
    store.selectedHolding = 42;
    store.openFork();
    expect([store.form, store.notice]).toEqual([null, words.NOT_FORKABLE]);
    store.selectedHolding = 41;
    store.openFork();
    expect(store.build()).toBe(words.NO_FORK_NAME);
    if (store.form?.kind === "fork") store.form.copy = " Kestrel Two ";
    expect(store.build()).toEqual({ act: "fork", licence: 41, name: "Kestrel Two" });
  });

  it("buys and renews for an organization, and reads its pages", () => {
    showOrganization();
    expect(store.listingsAsk()).toEqual({ kind: "listings", after: null, organization: 30 });
    expect(store.flipSection()).toEqual({ kind: "holdings", section: "paid", after: null, organization: 30 });
    store.flipSection();
    store.openBuy();
    expect(store.form).toMatchObject({ kind: "buy", step: "pay", confirm: expect.arrayContaining(["Organization 30 buys it, and its treasury pays."]) });
    expect(store.build()).toEqual({ act: "pay", code: "0a1b2c3d", organization: 30 });
    store.closeForm();
    store.openRenew();
    expect(store.build()).toEqual({ act: "attest", filed: 7, organization: 30 });
  });

  it("offers nothing for an organization that the server takes for the player alone", () => {
    showOrganization();
    for (const open of [() => store.openOffer(), () => store.openPublish(), () => store.openWithdraw(), () => store.openAccept(), () => store.openFork()]) {
      store.notice = "";
      open();
      expect([store.form, store.notice]).toEqual([null, words.YOURS_ALONE]);
    }
  });

  it("takes no page that was asked for before the choice, and forgets it with the character", () => {
    showOrganization();
    store.apply("mind.market", fixture("third_page.json"));
    expect(store.market?.organization).toBe(30);
    actFor("");
    expect(store.chooseOrganization()).toBeNull();
    expect([store.organization, store.market]).toEqual([null, null]);
    expect(store.listingsAsk()).toEqual({ kind: "listings", after: null });
    actFor("the guild");
    expect(store.chooseOrganization()).toBe(words.NO_ORGANIZATION);
    showOrganization();
    store.reset();
    expect(store.organization).toBeNull();
  });

  it("pays nothing whose price is not on the screen", () => {
    store.apply("mind.market", fixture("third_page.json"));
    store.selected = "deadbeef";
    store.openBuy();
    if (store.form?.kind === "buy") store.form.step = "pay";
    expect(store.build()).toBe(words.NO_QUOTE);
    const paid = fixture("paid_page.json");
    store.apply("mind.holdings", paid);
    store.selectedHolding = 41;
    store.openRenew();
    expect(store.form).toMatchObject({ kind: "renew", step: "pay", note: words.RENEW_NOTE });
    expect(store.build()).toBe(words.NO_RENEWAL_PRICE);
    paid["rows"][0].renewal_offer = { price_minor: "2100", price_text: "21.00cr", term_days: 90, expires_ic: 9, expires_in_ic_seconds: 100_000 };
    store.apply("mind.holdings", paid);
    store.openRenew();
    expect(store.form).toMatchObject({ note: "The offer: 21.00cr for 90 IC days, open for 2 more IC days." });
    expect(store.build()).toEqual({ act: "renew_pay", licence: 41 });
  });

  it("shows the licenses that others offer, and starts the accept form on the first", () => {
    const paid = own("paid_page.json", { offers: [{ licence: 12, price_minor: "900", price_text: "9.00cr", expires_in_seconds: 60 }], more_offers: true });
    store.apply("mind.holdings", paid);
    expect(store.holdings.paid).toMatchObject({ offers: [{ licence: 12, priceText: "9.00cr", expiresInSeconds: 60 }], moreOffers: true });
    store.openAccept();
    expect(store.form).toMatchObject({ kind: "accept", number: "12", price: "" });
  });
});
