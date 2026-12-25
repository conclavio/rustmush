// @vitest-environment jsdom
import { readdirSync, readFileSync } from "node:fs";
import { join, resolve } from "node:path";
import { fireEvent, render, screen } from "@testing-library/svelte";
import { afterEach, describe, expect, it, vi } from "vitest";

import SecondPressAsk from "../../components/SecondPressAsk.svelte";
import { GameApp } from "../game.svelte";
import type { WebSocketLike } from "../ws";
import { ACTS, actOf } from "./acts";
import { SecondPress } from "./secondPress.svelte";

/** The shell, and the lines that go out of it. */
function shell(): { app: GameApp; out: string[] } {
  const app = new GameApp({
    url: "ws://test/ws",
    webSocketFactory: () => ({ readyState: 0, send() {}, close() {} }) as unknown as WebSocketLike,
    random: () => 0.5,
  });
  const out: string[] = [];
  vi.spyOn(app, "submit").mockImplementation((line) => void out.push(line));
  return { app, out };
}
const lineOf = (act: (typeof ACTS)[number]): string => `${act.command} ${act.words} 7 ${act.ends}`.replace(/ +/g, " ").trim();

afterEach(() => {
  vi.useRealTimers();
  vi.restoreAllMocks();
});

describe("the acts that spend or end something (Q-53-7)", () => {
  it("are told by the server's list", () => {
    const lines = JSON.parse(readFileSync(resolve(process.cwd(), "src/lib/fixtures/act_lines.json"), "utf-8")) as { line: string; says: string | null }[];
    for (const { line, says } of lines) expect(actOf(line)?.says ?? null, line).toBe(says);
    expect(ACTS.length).toBeGreaterThan(80);
  });

  it.each(ACTS.map((act) => [lineOf(act), act] as const))("asks twice for %s, and sends it once", (line, act) => {
    vi.useFakeTimers();
    const { app, out } = shell();
    app.press(line);
    expect(out).toEqual([]);
    expect(app.twice.waiting).toEqual({ sends: line, names: act.says });
    app.press(line);
    expect(out).toEqual([line]);
    // The third press is a first one again, and it runs out.
    app.press(line);
    vi.advanceTimersByTime(8_000);
    app.press(line);
    expect(out).toEqual([line]);
  });

  it("asks anew when the line changed, and sends any other at once", () => {
    const { app, out } = shell();
    app.press("+market/buy #12=3 go max=5");
    app.press("+market/buy #12=4 go max=5");
    app.press("+market/buy propellant 20");
    expect(out).toEqual(["+market/buy propellant 20"]);
  });

  // A desk that sends such an act at once would show it as sent while it still waits here. Unity reads the same files.
  it("are none of the plain acts of a desk", () => {
    const root = resolve(process.cwd(), "src/lib/fixtures");
    const plain = readdirSync(root)
      .filter((file) => file.endsWith("_desk_words.json"))
      .flatMap((file) => [...readFileSync(join(root, file), "utf8").matchAll(/ -> ([^"]*?) \(one press\)/g)].map(([, line = ""]) => line));
    expect(plain.length).toBeGreaterThan(20);
    expect(plain.filter((line) => actOf(line))).toEqual([]);
  });

  it("does not ask again after the desk that has asked with its own figures, and only for that press", async () => {
    const { app, out } = shell();
    const desk = new SecondPress();
    desk.press(["+market/accept 4", "+market/accept 5"], "pays 90cr");
    expect(desk.press(["+market/accept 4", "+market/accept 5"], "pays 90cr")).toBe(true);
    app.press("+market/accept 4");
    app.press("+market/accept 6");
    expect(out).toEqual(["+market/accept 4"]);
    await Promise.resolve();
    app.press("+market/accept 5");
    expect(out).toEqual(["+market/accept 4"]);
  });

  it("asks for a row of the palette too", () => {
    const { app, out } = shell();
    vi.spyOn(app, "paletteEntries", "get").mockReturnValue([{ insert: "+helm/run", label: "Run", detail: "" }] as never);
    app.palettePick(true);
    expect(out).toEqual([]);
    expect(app.twice.waiting?.sends).toBe("+helm/run");
  });

  it("says what it is about to do over every window, with a button of its own", async () => {
    const { app, out } = shell();
    render(SecondPressAsk, { props: { app } });
    app.press("+quest/abandon #42=k1");
    expect((await screen.findByRole("status")).textContent).toContain("gives the quest up for good");
    // A key held down on a button is no second press.
    expect(await fireEvent.keyDown(screen.getByRole("button", { name: "Confirm" }), { key: "Enter", repeat: true })).toBe(false);
    expect(await fireEvent.keyDown(screen.getByRole("button", { name: "Confirm" }), { key: "Enter" })).toBe(true);
    await fireEvent.click(screen.getByRole("button", { name: "Confirm" }));
    expect(out).toEqual(["+quest/abandon #42=k1"]);
    expect(screen.queryByRole("status")).toBeNull();
  });
});

it("no act of a desk goes out while a run of commands does", () => {
  const root = resolve(process.cwd(), "src/components");
  const free = readdirSync(root).filter((file) => {
    const desks = file.endsWith(".svelte") ? (readFileSync(join(root, file), "utf8").match(/<DeskGroups\b[^]*?\/>/g) ?? []) : [];
    return desks.some((desk) => !desk.includes("held="));
  });
  expect(free).toEqual([]);
});

it("no component sends a line past the second press", () => {
  const root = resolve(process.cwd(), "src/components");
  const past: string[] = [];
  for (const file of readdirSync(root)) {
    if (!file.endsWith(".svelte")) continue;
    const source = readFileSync(join(root, file), "utf8");
    // What the player typed is no press. A flight order goes out by `helm`, which no act may use.
    if (file !== "Composer.svelte" && /\bapp\.submit\b/.test(source)) past.push(file);
    for (const [, line = ""] of source.matchAll(/\bapp\.helm\(["`]([^"`]*)/g)) if (actOf(line)) past.push(`${file}: ${line}`);
  }
  expect(past).toEqual([]);
});
