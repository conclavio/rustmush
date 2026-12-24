/** A ship of a combat row, as the server sends it. */
export const rowShip = (id: string, name = id) => ({ id, name, you: false });

/** The player's own ship in a combat row. */
export const OWN_SHIP = { id: "hull.7", name: "Kestrel", you: true };

/** A row of `space.cockpit.combat` as the server sends it: by default a hit of the player's own laser. */
export const combatRow = (seq: number, over: Record<string, unknown> = {}) => ({
  seq,
  kind: "hit",
  arm: "laser",
  count: 1,
  shooter: OWN_SHIP,
  target: rowShip("raider_1", "Raider"),
  section: null,
  stopped_by: null,
  text: "A laser shot from your ship hit Raider.",
  ...over,
});
