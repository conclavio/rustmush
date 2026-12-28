// @vitest-environment jsdom
// The posture, the captives, the pilot's condition, the loans of a rig and the claims at the quarry against a recorded
// server (doc 53 unit CL.38b). What the lines say is in `fieldDesk.test.ts`. This holds what is asked for and what a press does.

import { cleanup, fireEvent, render, screen, within } from "@testing-library/svelte";
import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { tick } from "svelte";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import QuarryScreen from "./QuarryScreen.svelte";
import TacsimPortModals from "./TacsimPortModals.svelte";
import { LATENCY_MS, RecordedServer, sample } from "$lib/fixtures/recordedServer";
import { GATHER_MS } from "$lib/stores/portFeeds.svelte";
import { icRate } from "$lib/tacsim/icRate.svelte";

type Frame = Record<string, unknown>;

let server: RecordedServer;
const fleet = (): Frame => server.frames["port.fleet"]!;
const operations = (): Frame => server.frames["port.operations"]!;
const row = (section: unknown): Frame => (section as { rows: Frame[] }).rows[0]!;
const asks = (section: string): number => server.asked.filter(({ params }) => (params["sections"] as string[] | undefined)?.includes(section)).length;
const pass = async (ms = GATHER_MS + LATENCY_MS + 10): Promise<void> => {
  await tick();
  await vi.advanceTimersByTimeAsync(ms);
  await tick();
};
async function open(modal: "trade" | "coop" | "squad", ...buttons: (string | RegExp)[]): Promise<void> {
  server.app.tacsim.openModal(modal);
  render(TacsimPortModals, { props: { app: server.app, onCmd: (cmd: string) => server.app.press(cmd) } });
  for (const name of buttons) await fireEvent.click(screen.getByRole("button", { name }));
  await pass();
  await pass();
  server.asked.length = 0;
}

beforeEach(() => {
  vi.useFakeTimers();
  server = new RecordedServer();
});
afterEach(() => {
  cleanup();
  vi.useRealTimers();
});

describe("the posture and the captives", () => {
  const desk = (): HTMLElement => screen.getByLabelText("ship posture, captives and rig launch");
  const place = async (): Promise<void> => {
    fleet()["captives"] = sample("port_fleet_captives.json")["captives"];
    Object.assign(row(fleet()["hulls"]), { is_commanded: true, posture: "return", may_set_posture: true, set_posture_blocked_text: null });
    fleet()["commanded_hull_id"] = row(fleet()["hulls"])["hull_id"];
    await open("trade", "Works & Yard", "Posture & Captives");
  };

  it("orders a posture on one press, and reads the ship again", async () => {
    await place();
    expect(server.commands).toEqual([]);
    await fireEvent.click(within(desk()).getByRole("button", { name: "Guard" }));
    expect(server.commands).toEqual(["+ship/posture guard"]);
    await pass();
    expect(asks("hulls")).toBe(1);
  });

  it("lets a captive go on the second press, which says where to, and says why another cannot be", async () => {
    await place();
    const captives = (fleet()["captives"] as { rows: Frame[] }).rows;
    const free = captives.find(({ can_release: can }) => can === true)!;
    const kept = captives.find(({ can_release: can }) => can === false)!;
    expect(desk().textContent).toContain(kept["release_blocked_text"]);
    const release = within(within(desk()).getByRole("group", { name: `${free["person_name"]} (${free["person_id"]})` })).getByRole("button");
    await fireEvent.click(release);
    expect(server.commands).toEqual([]);
    expect(release.textContent).toContain(`Release ${free["person_name"]}: they `);
    await fireEvent.click(release);
    await fireEvent.click(release);
    expect(server.commands).toEqual([`+ship/release ${free["person_id"]}`]);
  });

  it("reads the captives again when the ship has another berth, for no hint of theirs tells of it", async () => {
    await place();
    server.change("port.fleet/hulls");
    await pass();
    await pass();
    expect(asks("captives")).toBe(1);
  });

  it("opens the rigs in the Squad window, where they are, and sends nothing", async () => {
    await place();
    await fireEvent.click(within(desk()).getByRole("button", { name: "Rigs, Cabs & Loans" }));
    expect(server.app.tacsim.activeModal).toBe("squad");
    expect(server.commands).toEqual([]);
  });
});

describe("the pilot's condition", () => {
  const strip = (): HTMLElement => screen.getByLabelText("pilot medical and condition status");

  it("shows a captive when they may ask for extraction, by itself, and asks for it once", async () => {
    const now = fleet()["now_ic"] as number;
    const held = { kind: "captured", carrier_id: "#9", carrier_name: "Red Moth", captor_id: "#8", captor_name: "Bob", since_ic: 0, extract_from_ic: now + 60 * icRate() };
    Object.assign(fleet()["crew_status"] as Frame, { location: held, can_extract: false, extract_blocked_text: "You are held aboard the Red Moth." });
    await open("coop");
    const extract = (): HTMLButtonElement => within(strip()).getByRole("button", { name: /^(Request|Confirm|Sent)/ }) as HTMLButtonElement;
    expect(extract().disabled).toBe(true);
    expect(strip().textContent).toContain("You are held aboard the Red Moth.");
    await pass(50_000);
    expect(asks("crew_status")).toBe(0);
    Object.assign(fleet(), { now_ic: now + 61 * icRate(), now_utc: (fleet()["now_utc"] as number) + 61 });
    Object.assign(fleet()["crew_status"] as Frame, { can_extract: true, extract_blocked_text: null });
    await pass(15_000);
    expect(asks("crew_status")).toBe(1);
    expect(extract().disabled).toBe(false);
    await fireEvent.click(extract());
    expect(server.commands).toEqual([]);
    await fireEvent.click(extract());
    expect(server.commands).toEqual(["+sortie/extract"]);
    await pass(200_000);
    expect(asks("crew_status")).toBe(2);
  });
});

describe("the loans of a rig", () => {
  it("are signed for on the second press, and the rigs are read again after they have landed", async () => {
    Object.assign(row(operations()["rigs"]), { can_sign_loans: true, sign_loans_blocked_text: null });
    await open("squad", /^Field/);
    const sign = screen.getByRole("button", { name: "Sign Loans" });
    await fireEvent.click(sign);
    expect(server.commands).toEqual([]);
    await fireEvent.click(sign);
    expect(server.commands).toEqual([`+tv/${String(row(operations()["rigs"])["slot"])}/permissions go`]);
    await pass(1_000);
    expect(asks("rigs")).toBe(1);
    await pass(2_000);
    expect(asks("rigs")).toBe(2);
  });
});

describe("the claims at the quarry", () => {
  const site = (name: string): Frame => JSON.parse(readFileSync(resolve(process.cwd(), "src/lib/fixtures/site", name), "utf8")) as Frame;
  const claims = (): HTMLElement => screen.getByLabelText("mining claims portfolio");
  const quarry = async (): Promise<void> => {
    server.app.quarry.applySite(site("site_map.json"), Date.now());
    render(QuarryScreen, { props: { app: server.app } });
    await pass();
    await pass();
    server.asked.length = 0;
  };

  it("asks for the player's own and for those of the site, and sends no command", async () => {
    server.app.quarry.applySite(site("site_map.json"), Date.now());
    render(QuarryScreen, { props: { app: server.app } });
    await pass();
    await pass();
    const asked = server.asked.filter(({ params }) => (params["sections"] as string[]).includes("claims")).map(({ params }) => params);
    expect(asked).toContainEqual({ sections: ["claims"], own_claims_only: true });
    expect(asked).toContainEqual({ sections: ["claims"], site: server.app.quarry.site!.site!.site });
    expect(server.commands).toEqual([]);
    const own = row(operations()["claims"]);
    expect(claims().textContent).toContain(own["renew_blocked_text"]);
    expect(within(claims()).getAllByRole("button", { name: "Renew" }).every((button) => (button as HTMLButtonElement).disabled)).toBe(true);
  });

  it("sends an act on the second press, and once", async () => {
    Object.assign(row(operations()["claims"]), { can_renew: true, renew_blocked_text: null });
    await quarry();
    const renew = within(claims()).getByRole("button", { name: "Renew" });
    await fireEvent.click(renew);
    expect(server.commands).toEqual([]);
    await fireEvent.click(renew);
    const { site: at, block } = row(operations()["claims"]);
    const sent = [`+claim/renew ${String(at)} ${String(block)} go`];
    expect(server.commands).toEqual(sent);
    expect((renew as HTMLButtonElement).disabled).toBe(true);
    await pass();
    expect(asks("claims")).toBeGreaterThan(0);
    expect(server.commands).toEqual(sent);
  });

  it("reads the claims again when the map shows another reading, for a stake goes by those", async () => {
    await quarry();
    const next = site("site_map.json");
    ((next["site"] as Frame)["readings"] as Frame[]).pop();
    server.app.quarry.applySite(next, Date.now());
    await pass();
    expect(asks("claims")).toBeGreaterThan(0);
  });
});
