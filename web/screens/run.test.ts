// What `scripts/screens/run.mjs` decides: which screens, what it keeps of the last run, what changed, and the page.
import { spawnSync } from "node:child_process";
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { fileURLToPath } from "node:url";
import { crc32, deflateSync } from "node:zlib";

import { afterAll, expect, it } from "vitest";

// @ts-expect-error: a script without types.
import { changedFiles, choose, mergeRows, options, page } from "../../scripts/screens/parts.mjs";
// @ts-expect-error: a script without types.
import { decode, samePicture } from "../../scripts/screens/png.mjs";
// @ts-expect-error: a script without types.
import { editorPath } from "../../scripts/screens/unity.mjs";

const CLIENTS = ["web", "terminal"];
const list = [
  { id: "trade-exchange", title: "The exchange", group: "Trade", clients: { web: true, terminal: true } },
  { id: "trade-help", title: "Help & <more>", group: "Trade", clients: { web: true, terminal: "in the log" } },
  { id: "login", title: "Sign in", group: "Sign-in", clients: { web: true, terminal: "over SSH" } },
];
const row = (id: string, ok = true) => ({ id, size: "9x9", ok, ...(ok ? { file: `${id}@9x9.png`, full: [`${id}-full@9x9.png`] } : { why: "no <button>" }) });
const dir = mkdtempSync(join(tmpdir(), "screens-"));
afterAll(() => rmSync(dir, { recursive: true }));

it("reads the command line, and refuses what it does not know", () => {
  expect(options([], CLIENTS)).toEqual({ clients: CLIENTS, named: false });
  expect(options(["--client", "web", "--only", "trade", "--out", "x"], CLIENTS)).toEqual({ clients: ["web"], named: true, only: "trade", out: "x" });
  expect(options(["--client", "discord"], CLIENTS).problem).toContain("discord");
  expect(options(["--onyl", "trade"], CLIENTS).problem).toContain("--onyl");
  expect(options(["--only", "--out"], CLIENTS).problem).toContain("needs a value");
});

it("finds the Unity editor of the project's version, or the one that is named", () => {
  expect(editorPath("6000.6.7f1", "win32", {}, "")).toBe("C:\\Program Files\\Unity\\Hub\\Editor\\6000.6.7f1\\Editor\\Unity.exe");
  expect(editorPath("6000.6.7f1", "linux", {}, "/home/me")).toBe("/home/me/Unity/Hub/Editor/6000.6.7f1/Editor/Unity");
  expect(editorPath("6000.6.7f1", "darwin", { UNITY_EDITOR: "/opt/Unity" }, "")).toBe("/opt/Unity");
});

it("leaves a client alone that has none of the chosen screens", () => {
  const script = fileURLToPath(new URL("../../scripts/screens/run.mjs", import.meta.url));
  // With no editor there, a run that goes on fails and opens nothing.
  const env = { ...process.env, UNITY_EDITOR: join(dir, "none") };
  const run = spawnSync(process.execPath, [script, "--client", "unity", "--only", "llm-dashboard", "--out", join(dir, "out")], { env, encoding: "utf8" });
  expect(run.stdout).toContain("unity: has none of these screens.");
  expect(run.status).toBe(0);
});

it("chooses a screen by its id, or a whole group", () => {
  const ids = (only?: string) => choose(list, only).map(({ id }: { id: string }) => id);
  expect(ids()).toHaveLength(3);
  expect(ids("login")).toEqual(["login"]);
  expect(ids("trade")).toEqual(["trade-exchange", "trade-help"]);
  expect(ids("nothing")).toEqual([]);
});

it("keeps the rows of the screens that this run left alone", () => {
  const known = new Set(list.map(({ id }) => id));
  const merged = mergeRows([row("trade-help"), row("login", false), row("gone")], [row("login")], known);
  expect(merged).toEqual([row("login"), row("trade-help")]);
});

/** A picture 2 wide of these rows, each with the filter that its bytes are written with. */
function png(...rows: { filter: number; bytes: number[] }[]): Buffer {
  const chunk = (kind: string, body: Buffer): Buffer => {
    const [length, sum] = [Buffer.alloc(4), Buffer.alloc(4)];
    length.writeUInt32BE(body.length);
    sum.writeUInt32BE(crc32(Buffer.concat([Buffer.from(kind), body])));
    return Buffer.concat([length, Buffer.from(kind), body, sum]);
  };
  const head = Buffer.from([0, 0, 0, 2, 0, 0, 0, rows.length, 8, 2, 0, 0, 0]);
  const data = deflateSync(Buffer.from(rows.flatMap(({ filter, bytes }) => [filter, ...bytes])));
  return Buffer.concat([Buffer.from("89504e470d0a1a0a", "hex"), chunk("IHDR", head), chunk("IDAT", data), chunk("IEND", Buffer.alloc(0))]);
}
const plain = (...bytes: number[]) => png({ filter: 0, bytes });

it("reads each filter of a picture, and takes a step in a color for no change", () => {
  const rows = [
    { filter: 0, bytes: [10, 20, 30, 40, 50, 60] },
    { filter: 1, bytes: [10, 20, 30, 30, 30, 30] },
    { filter: 2, bytes: [0, 0, 0, 0, 0, 0] },
    { filter: 3, bytes: [5, 10, 15, 15, 15, 15] },
    { filter: 4, bytes: [0, 0, 0, 0, 0, 0] },
  ];
  expect([...decode(png(...rows)).pixels]).toEqual(rows.flatMap(() => [10, 20, 30, 40, 50, 60]));
  expect(samePicture(plain(1, 2, 3, 4, 5, 6), plain(3, 2, 3, 4, 5, 4))).toBe(true);
  expect(samePicture(plain(1, 2, 3, 4, 5, 6), plain(4, 2, 3, 4, 5, 6))).toBe(false);
  expect(samePicture(plain(1, 2, 3, 4, 5, 6), png(rows[0]!, rows[0]!))).toBe(false);
});

it("marks a picture that changed, and shows before beside after", () => {
  const [out, before] = [join(dir, "now"), join(dir, "then")];
  const put = (at: string, file: string, bytes: Buffer) => {
    mkdirSync(join(at, "web"), { recursive: true });
    writeFileSync(join(at, "web", file), bytes);
  };
  for (const id of ["trade-exchange", "trade-help"]) {
    for (const file of [`${id}@9x9.png`, `${id}-full@9x9.png`]) for (const at of [out, before]) put(at, file, plain(1, 2, 3, 4, 5, 6));
  }
  put(out, "trade-exchange@9x9.png", plain(90, 2, 3, 4, 5, 6));
  const taken = { web: [row("trade-exchange"), row("trade-help"), row("login", false)], terminal: [] };
  const changed = changedFiles(out, before, taken);
  expect([...changed]).toEqual(["web/trade-exchange@9x9.png"]);

  const html = page({ list, taken, earlier: taken, out, before, changed }) as string;
  expect(html).toContain('src="../then/web/trade-exchange%409x9.png"');
  expect(html).not.toContain('src="../then/web/trade-help');
  expect(html).toContain('<tr id="trade-exchange" class="touched">');
  expect(html).toContain('<tr id="trade-help">');
  expect(html).toContain("Help &amp; &lt;more&gt;");
  expect(html).toContain("9x9 failed: no &lt;button&gt;");
  expect(html).toContain("in the log");
  expect(html).toContain('<a href="#sign-in">');
});
