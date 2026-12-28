/** An IC day is a real hour. The server says so itself with the first frame that has a clock. */
let rate = $state(24);

/** How many seconds the clock of the game goes in a real one. Whatever turns IC time into real time reads it here. */
export const icRate = (): number => rate;

/** The `ic_rate` of a frame. One that is no rate changes nothing. */
export function hearIcRate(told: unknown): void {
  if (typeof told === "number" && Number.isFinite(told) && told > 0) rate = told;
}
