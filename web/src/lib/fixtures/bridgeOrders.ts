/** The orders of a `space.cockpit` for a test that is about something else. The server's own rows are in the samples of `fixtures/space`. */
type Json = Record<string, unknown>;

const ORDERS = [
  "+helm/station", "+helm/emcon", "+helm/decouple", "+helm/dock", "+helm/heading", "+helm/roll", "+helm/guidance",
  "+helm/thrust", "+helm/thrust 0", "+helm/burn", "+helm/autopilot", "+helm/approach", "+helm/resume", "+helm/match", "+helm/repair",
  "+helm/coolant", "+helm/submit", "+helm/run", "+helm/tow", "+helm/tow release", "+helm/dock abort", "+mine/ping",
  "+mine/stake", "+mine/contest", "+mine/laser", "+mine/drones", "+tac/scan", "+tac/lock", "+tac/lock off",
  "+tac/hail", "+tac/beam", "+tac/torp", "+tac/railgun", "+tac/pdc", "+tac/decoy",
];

/** `frame` with every order on, but for those of `refused`: off with that reason, or not there when it is null. */
export function withOrders(frame: Json, refused: Record<string, string | null> = {}): Json {
  const order_refusals = [...new Set(Object.values(refused).filter((line) => line !== null))];
  const orders = ORDERS.filter((order) => refused[order] !== null).map((order) => {
    const line = refused[order];
    return line ? { order, can_give: false, refusal: order_refusals.indexOf(line) } : { order, can_give: true };
  });
  return { ...frame, orders, order_refusals };
}

/** Every order refused with one reason: a wreck, or a person whose station gives none of them. */
export function noOrders(frame: Json, reason: string): Json {
  return withOrders(frame, Object.fromEntries(ORDERS.map((order) => [order, reason])));
}
