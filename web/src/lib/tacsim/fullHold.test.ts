import { expect, it } from "vitest";

import words from "../fixtures/full_hold_words.json";
import { amount, BOUGHT_BEFORE, buyBlock, inTheWay, NOT_RECORDED, sellsHere } from "./fullHold";

it("says a full hold in the words that the terminal has too", () => {
  expect(NOT_RECORDED).toBe(words.not_recorded);
  expect(BOUGHT_BEFORE).toBe(words.bought_before);
  for (const { qty, unit, says } of words.amounts) expect(amount(qty, unit)).toBe(says);
  for (const { price_text, unit, says } of words.sells_here) expect(sellsHere(price_text, unit)).toBe(says);
  for (const { name, qty, unit, room, price_minor, credits_minor, says } of words.buys) {
    expect(buyBlock({ qty, unit, room, priceMinor: price_minor, creditsMinor: credits_minor }), name).toBe(says);
  }
  for (const { name, more, unit, room, price_minor, credits_minor, hold, says } of words.in_the_way) {
    const rows = hold.map(({ mass_kg, bid_here, ...row }) => ({
      ...row,
      massKg: mass_kg,
      bidHere: bid_here && { qty: bid_here.qty, priceText: bid_here.price_text },
    }));
    expect(inTheWay({ qty: more, unit, room, priceMinor: price_minor, creditsMinor: credits_minor }, rows), name).toBe(says);
  }
});
