// Rows of the job board for the tests of the planner cards (doc 53 unit CL.37), made from the server's own sample.

import { sample } from "./recordedServer";
import { asRow, listOf, type Row } from "../tacsim/worldFeeds";

/** A haul that the player can take, with what all its goods weigh and the room they take, null when nobody knows. */
export function haulRow(of: { good: string; massKg: number | null; volumeL: number | null; to?: string; payMinor?: number; bondMinor?: number | null }): Row {
  const row = listOf(sample("port_jobs.json")["board"])!.find(({ kind }) => kind === "haul")!;
  const { good, massKg, volumeL, to = "stickney", payMinor = 90_000, bondMinor = 1_000 } = of;
  const load = { ...asRow(row["haul"]), good, mass_kg: massKg, volume_l: volumeL, to: { venue: to, port_name: to } };
  return { ...row, pay_minor: payMinor, bond_minor: bondMinor, haul: load };
}
