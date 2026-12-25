// Draws the screens of the terminal client, which `tui::screens` of `mush-net-ssh` writes as cells with their colors.
// `scripts/screens/terminal.mjs` calls it. A browser is here only for its fonts: each cell stands at its own place.
import { join } from "node:path";

import { chromium } from "@playwright/test";

/** One cell is this wide. Its height, and the size of the letters, go by the font. */
const WIDE = 10;
const FONTS = `"Cascadia Mono", "Cascadia Code", Consolas, Menlo, "DejaVu Sans Mono", "Liberation Mono", monospace`;
/** The sixteen colors that a terminal gives names to. Each terminal has its own: these are those of Windows Terminal. */
const NAMED = {
  Black: "#0c0c0c", Red: "#c50f1f", Green: "#13a10e", Yellow: "#c19c00",
  Blue: "#0037da", Magenta: "#881798", Cyan: "#3a96dd", Gray: "#cccccc",
  DarkGray: "#767676", LightRed: "#e74856", LightGreen: "#16c60c", LightYellow: "#f9f1a5",
  LightBlue: "#3b78ff", LightMagenta: "#b4009e", LightCyan: "#61d6d6", White: "#f2f2f2",
};
const [PAPER, INK] = [NAMED.Black, NAMED.Gray];

/** A color of ratatui as it writes itself: a name, `#RRGGBB`, or a place among the 256. */
function color(name, own) {
  if (name === "Reset") return own;
  if (name in NAMED || name.startsWith("#")) return NAMED[name] ?? name;
  const at = Number(name);
  if (at < 16) return Object.values(NAMED)[at];
  if (at >= 232) return `rgb(${Array(3).fill(8 + 10 * (at - 232)).join()})`;
  const steps = [Math.floor((at - 16) / 36), Math.floor((at - 16) / 6) % 6, (at - 16) % 6];
  return `rgb(${steps.map((step) => (step === 0 ? 0 : 55 + 40 * step)).join()})`;
}

const text = (words) => words.replace(/[&<]/g, (sign) => ({ "&": "&amp;", "<": "&lt;" })[sign]);

/** The page of one screen, in a font whose letters are `font.wide` and `font.high` of its size. */
export function page({ width, height, rows, cursor, picture }, font) {
  const size = WIDE / font.wide;
  // A line of a box is as high as the font is. Rounded down, it touches the one below it.
  const high = Math.floor(size * font.high);
  const paper = [];
  const ink = [];
  rows.forEach((runs, y) => {
    for (const [x, words, fg, bg, styles] of runs) {
      let [front, back] = [color(fg, INK), color(bg, PAPER)];
      if (styles.includes("r")) [front, back] = [back, front];
      const at = `left:${x * WIDE}px;top:${y * high}px`;
      // Mixed and not see-through: where two lines touch, neither shines through the other.
      if (styles.includes("d")) front = `color-mix(in srgb, ${front} 60%, ${back})`;
      if (back !== PAPER) paper.push(`<i style="${at};width:${words.length * WIDE}px;background:${back}"></i>`);
      if (words.trim() === "") continue;
      const css = [
        at,
        `color:${front}`,
        styles.includes("b") && "font-weight:700",
        styles.includes("i") && "font-style:italic",
        styles.includes("u") && "text-decoration:underline",
      ];
      ink.push(`<b style="${css.filter(Boolean).join(";")}">${text(words)}</b>`);
    }
  });
  if (cursor) paper.push(`<i style="left:${cursor[0] * WIDE}px;top:${cursor[1] * high}px;width:2px;background:${INK}"></i>`);
  if (picture) {
    const [x, y, wide, tall] = picture;
    const at = `left:${x * WIDE}px;top:${y * high}px;width:${wide * WIDE}px;height:${tall * high}px`;
    // Behind the letters, since some stand over it.
    paper.push(`<u style="${at};line-height:${tall * high}px">pixel graphics, which are not in the cells</u>`);
  }
  const html = `<!doctype html><meta charset="utf-8"><style>
body { margin: 0; background: ${PAPER}; font: ${size}px/${high}px ${FONTS}; font-variant-ligatures: none; }
i, b { position: absolute; height: ${high}px; white-space: pre; font-weight: 400; font-style: normal; }
u { position: absolute; box-sizing: border-box; border: 1px dashed #767676; color: #767676; text-align: center; text-decoration: none; }
</style>${paper.join("")}${ink.join("")}`;
  return { html, viewport: { width: width * WIDE, height: height * high } };
}

/** Makes a picture of each row that has cells. Gives the rows of `index.json`. */
export async function draw(screens, out) {
  const chrome = await chromium.launch({ args: ["--disable-lcd-text"] });
  const tab = await chrome.newPage();
  const font = await tab.evaluate((fonts) => {
    const pen = document.createElement("canvas").getContext("2d");
    pen.font = `1000px ${fonts}`;
    const box = pen.measureText("M");
    return { wide: box.width / 1_000, high: (box.fontBoundingBoxAscent + box.fontBoundingBoxDescent) / 1_000 };
  }, FONTS);
  const taken = [];
  for (const { id, size, why, ...screen } of screens) {
    if (why) {
      taken.push({ id, size, ok: false, why });
      continue;
    }
    const file = `${id}@${size}.png`;
    const { html, viewport } = page(screen, font);
    await tab.setViewportSize(viewport);
    await tab.setContent(html);
    await tab.screenshot({ path: join(out, file) });
    taken.push({ id, size, file, ok: true });
  }
  await chrome.close();
  return taken;
}
