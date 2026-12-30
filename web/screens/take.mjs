// Takes the pictures of the web client. `scripts/screens/run.mjs` calls it. `docs/interface/09-screens.md` says how.
import { appendFileSync, existsSync, rmSync, writeFileSync } from "node:fs";
import { availableParallelism } from "node:os";
import { join } from "node:path";
import { fileURLToPath } from "node:url";

import { chromium } from "@playwright/test";
import { build, preview, runnerImport } from "vite";

const here = fileURLToPath(new URL(".", import.meta.url));
const web = join(here, "..");
/** The page is built here, and never into `dist/`. */
const built = join(web, "node_modules/.screens");
const SIZES = [
  { width: 1600, height: 1000 },
  { width: 1280, height: 800 },
];

function parseSizes(raw) {
  if (!raw) return SIZES;
  const parsed = [];
  for (const token of String(raw).split(/[,;\s]+/).filter(Boolean)) {
    const [wStr, hStr] = token.split(/[xX]/);
    const width = Number(wStr);
    const height = Number(hStr);
    if (Number.isInteger(width) && Number.isInteger(height) && width >= 320 && height >= 240 && width <= 7680 && height <= 4320) {
      if (!parsed.some((s) => s.width === width && s.height === height)) parsed.push({ width, height });
    }
  }
  return parsed.length > 0 ? parsed : SIZES;
}
/** Draws in software, and the same each time. */
const FLAGS = [
  "--use-angle=swiftshader",
  "--enable-unsafe-swiftshader",
  "--disable-partial-raster",
  "--disable-lcd-text",
];
/** A transition runs by the real clock, which the page's own does not stop. */
const STILL = "*, *::before, *::after { transition: none !important; animation-duration: 0s !important; animation-delay: 0s !important; }";
/** The recorded server began at this time (`recordedAnswers.ts`), and the client opens a minute later. */
const OPENS = (1_797_967_200 + 60) * 1_000;
/** When a picture is taken. Whatever the machine's speed, as much time has passed. */
const TAKEN = OPENS + 30_000;
/** The most of a pane that one picture holds. Chromium draws nothing below 16,384. */
const TALLEST = 10_000;

async function serve() {
  rmSync(built, { recursive: true, force: true });
  const input = join(here, "index.html");
  await build({
    root: web,
    logLevel: "error",
    build: { outDir: built, minify: false, sourcemap: false, manifest: false, chunkSizeWarningLimit: 1e9, rollupOptions: { input } },
  });
  return preview({ root: web, logLevel: "error", build: { outDir: built }, preview: { port: 0, host: "127.0.0.1" } });
}

/**
 * Lets the answers, the lazy code and the timers come in. The page's clock stands still while a file is on its way, so
 * the same time passes in each run.
 */
function settling(page) {
  let out = 0;
  page.on("request", () => (out += 1));
  page.on("requestfinished", () => (out -= 1));
  page.on("requestfailed", () => (out -= 1));
  const pause = () => new Promise((done) => setTimeout(done, 20));
  const idle = async () => {
    for (let quiet = 0, round = 0; quiet < 2 && round < 500; round += 1) {
      await pause();
      const lazy = await page.locator(".lazy-line[role=status]").count();
      quiet = out === 0 && lazy === 0 ? quiet + 1 : 0;
    }
  };
  return async () => {
    for (let step = 0; step < 8; step += 1) {
      await idle();
      await page.clock.runFor(100);
    }
    await idle();
  };
}

/** Marks the largest pane on top of the page that scrolls or is cut off, and says how much of it is out of sight. */
function markPane() {
  document.querySelector("[data-pane]")?.removeAttribute("data-pane");
  const hidden = (node) => {
    const { overflowY } = getComputedStyle(node);
    // The screens themselves do not scroll, but cut off what does not fit. So does many a line of text, which is no pane.
    const isPane = overflowY === "auto" || overflowY === "scroll" || (overflowY !== "visible" && node.clientHeight > 200);
    return isPane ? node.scrollHeight - node.clientHeight : 0;
  };
  const onTop = (node) => {
    const box = node.getBoundingClientRect();
    const seen = document.elementFromPoint(box.x + box.width / 2, Math.min(box.y + box.height / 2, innerHeight - 1));
    return box.width > 200 && seen !== null && (node.contains(seen) || seen.contains(node));
  };
  const panes = [...document.querySelectorAll("*")].filter((node) => hidden(node) > 8 && onTop(node));
  const [pane] = panes.sort((a, b) => b.clientWidth * b.clientHeight - a.clientWidth * a.clientHeight);
  pane?.setAttribute("data-pane", "");
  return pane ? hidden(pane) : 0;
}

/**
 * Takes that pane at its whole length, in pieces when Chromium cannot draw it in one. The window grows with it, and what
 * still holds it back gives way: its own height, that of the parts around it, and the lists in it that scroll by themselves.
 */
async function unroll(page, size, save) {
  const left = await page.evaluate(markPane);
  if (left === 0) return;
  await page.setViewportSize({ width: size.width, height: Math.min(TALLEST, size.height + left) });
  const length = await page.evaluate((tallest) => {
    const pane = document.querySelector("[data-pane]");
    for (let node = pane; node; node = node.parentElement) node.style.maxHeight = "none";
    for (const node of [...[...pane.querySelectorAll("*")].reverse(), pane]) {
      const { overflowY } = getComputedStyle(node);
      if (node !== pane && ((overflowY !== "auto" && overflowY !== "scroll") || node.scrollHeight - node.clientHeight <= 8)) continue;
      const height = node.scrollHeight + node.offsetHeight - node.clientHeight;
      Object.assign(node.style, { height: `${height}px`, maxHeight: "none", flex: "none", boxSizing: "border-box" });
    }
    const whole = pane.offsetHeight;
    if (whole > tallest) pane.style.height = `${tallest}px`;
    return whole;
  }, TALLEST);
  await page.setViewportSize({ width: size.width, height: Math.min(TALLEST, length) + size.height });
  const pane = page.locator("[data-pane]");
  for (let from = 0, piece = 1; from < length; from += TALLEST, piece += 1) {
    await pane.evaluate((node, [top, rest]) => {
      if (top > 0) node.style.height = `${rest}px`;
      node.scrollTop = top;
    }, [from, Math.min(TALLEST, length - from)]);
    await save(pane, piece);
  }
}

/** What went wrong, on one line and without the colors of a terminal. */
const words = (error) => String(error?.message ?? error).replace(/\u001b\[\d+m/g, "").replace(/\s+/g, " ").slice(0, 600);

async function take(chrome, url, capture, size, out, studioState = false) {
  const name = `${size.width}x${size.height}`;
  const row = { id: capture.id, size: name, width: size.width, height: size.height };
  const context = await chrome.newContext({
    viewport: size,
    deviceScaleFactor: 1,
    colorScheme: "dark",
    reducedMotion: "reduce",
    locale: "en-US",
    timezoneId: "UTC",
  });
  const page = await context.newPage();
  const errors = [];
  const settle = settling(page);
  page.on("pageerror", (error) => errors.push(String(error)));
  try {
    // Nothing but the page's own files is reached. The server refuses a sign-in and has no downloads.
    await context.route((to) => to.origin !== url && !["blob:", "data:"].includes(to.protocol), (route) => route.abort());
    await context.route("**/api/**", (route) => route.fulfill({ status: 401, json: { error: "bad credentials" } }));
    await context.addInitScript(() => {
      let seed = 7;
      Math.random = () => (seed = (seed * 16_807) % 2_147_483_647) / 2_147_483_647;
    });
    await page.clock.install({ time: OPENS });
    await page.goto(`${url}/screens/index.html`);
    await page.waitForFunction(() => "draw" in window);
    await page.clock.pauseAt(OPENS + 10_000);
    await page.evaluate(() => window.begin());
    await page.addStyleTag({ content: STILL });
    if (capture.before) await page.evaluate(capture.before);
    if (capture.room !== null) await page.evaluate((room) => window.screens.enter(room), capture.room ?? "exchange");
    await page.evaluate(() => window.draw());
    await settle();
    await capture.go?.(new Hand(page, settle));
    if (!capture.soon) {
      if ((await page.evaluate(() => Date.now())) < TAKEN) await page.clock.pauseAt(TAKEN);
      await page.clock.runFor(300);
    }
    await page.evaluate(() => document.fonts.ready);
    const shot = { animations: "disabled", caret: "hide" };
    row.file = `${capture.id}@${name}.png`;
    await page.screenshot({ path: join(out, row.file), ...shot });
    if (studioState) {
      try {
        const snapshot = await page.evaluate((id) => window.__tacsimShotSnapshot?.(id) ?? null, capture.id);
        if (snapshot) {
          row.stateFile = `${capture.id}@${name}.state.json`;
          writeFileSync(join(out, row.stateFile), JSON.stringify(snapshot));
        }
      } catch {
        // State export is best-effort; screenshot still succeeds
      }
    }
    if (!studioState) {
      await unroll(page, size, async (pane, piece) => {
        const file = `${capture.id}-full${piece > 1 ? `-${piece}` : ""}@${name}.png`;
        await pane.screenshot({ path: join(out, file), ...shot });
        (row.full ??= []).push(file);
      });
    }
    if (errors.length > 0) throw new Error(`the page failed: ${errors[0]}`);
    row.ok = true;
  } catch (error) {
    Object.assign(row, { ok: false, why: words(error) });
  }
  await context.close();
  return row;
}

const load = async (file) => (await runnerImport(join(here, file))).module;
const { Hand } = await load("hand.ts");

/** Where the browser is that takes them, installed or not. */
export const browser = () => chromium.executablePath();

/** Takes the pictures of these ids into a folder. Gives a row for each, with why it failed when it did. */
export async function takeAll(wanted, out, options = {}) {
  const { CAPTURES } = await load("captures/index.ts");
  const sizes = parseSizes(options.sizes ?? process.env.SCREENS_SIZES);
  const studioState = Boolean(
    options.studioState ?? (process.env.SCREENS_STUDIO_STATE === "1" || process.env.SCREENS_STUDIO_STATE === "true"),
  );
  const cancelFile = options.cancelFile ?? process.env.SCREENS_CANCEL_FILE ?? null;
  const browserExe = options.browserExe ?? process.env.SCREENS_BROWSER_EXE ?? null;
  const progressPath = studioState ? join(out, "progress.jsonl") : null;
  if (progressPath) rmSync(progressPath, { force: true });

  const appendProgress = (payload) => {
    if (!progressPath) return;
    try { appendFileSync(progressPath, `${JSON.stringify(payload)}\n`); } catch { /* ignore */ }
  };

  const server = await serve();
  let chrome = null;
  let rows = [];
  let cancelled = false;
  try {
    const url = server.resolvedUrls.local[0].replace(/\/$/, "");
    const launchOpts = { args: FLAGS };
    if (browserExe && existsSync(browserExe)) launchOpts.executablePath = browserExe;
    chrome = await chromium.launch(launchOpts);

    const selected = CAPTURES.filter(({ id }) => wanted.size === 0 || wanted.has(id));
    const jobs = selected.flatMap((capture) => sizes.map((size) => ({ capture, size })));
    appendProgress({ event: "started", total: jobs.length, screenCount: selected.length, models: true });

    rows = new Array(jobs.length);
    let next = 0;
    let completed = 0;
    const work = async () => {
      for (let at = next++; at < jobs.length; at = next++) {
        if (cancelFile && existsSync(cancelFile)) {
          cancelled = true;
          break;
        }
        const row = await take(chrome, url, jobs[at].capture, jobs[at].size, out, studioState);
        rows[at] = row;
        completed += 1;
        appendProgress({
          event: "screen",
          index: completed,
          total: jobs.length,
          id: row.id,
          size: row.size,
          width: row.width,
          height: row.height,
          ok: row.ok,
          ...(row.ok ? { file: row.file, stateFile: row.stateFile ?? null } : { why: row.why }),
        });
      }
    };
    await Promise.all(Array.from({ length: Math.min(10, Math.ceil(availableParallelism() / 2)) }, work));
  } finally {
    await chrome?.close().catch(() => {});
    await server.close().catch(() => {});
    rmSync(built, { recursive: true, force: true });
  }

  const finished = rows.filter(Boolean);
  const failed = finished.filter((r) => !r.ok).length;
  appendProgress({ event: "done", captured: finished.length - failed, failed, cancelled });
  return finished;
}
