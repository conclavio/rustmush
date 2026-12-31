import { readFileSync } from "node:fs";
import { resolve } from "node:path";

import { describe, expect, it } from "vitest";

import guideSource from "../../../docs/playthrough.md?raw";

import { renderMarkdown, slugify } from "./markdown";

describe("markdown", () => {
  it("keeps the rows and the columns of the lines that a help page sets in", () => {
    const page = (name: string): string => readFileSync(resolve(process.cwd(), "../docs/help", `${name}.md`), "utf8").replace(/\r/g, "");
    const rows = (html: string): string[] => {
      const text = html.replace(/<\/?code>/g, "").replaceAll("&lt;", "<").replaceAll("&gt;", ">").replaceAll("\u00a0", " ");
      return [...text.matchAll(/<pre>([^]*?)<\/pre>/g)].flatMap(([, block]) => block!.split("\n"));
    };
    const trade = rows(renderMarkdown(page("trade")));
    expect(trade).toContain("Ceres to Stickney or Aitken     concentrate (dense) and water ice (bulky)");
    expect(trade).toContain("Stickney to Ceres               alloy stock (dense) and crated fittings");
    expect(trade).toContain(`${" ".repeat(32)}(bulky)`);
    const orders = rows(renderMarkdown(page("orders")));
    expect(orders).toContain("sell <good> <qty|all> [min=<cr>] [short=partial|skip|hold]");
    expect(orders).toContain("buy <good> <qty|fill> [max=<cr>] [short=partial|skip|hold]");
  });

  it("leaves the prose that a help page sets in as paragraphs, which wrap", () => {
    const page = (name: string): string => renderMarkdown(readFileSync(resolve(process.cwd(), "../docs/help", `${name}.md`), "utf8"));
    const html = page("trade");
    const walk = html.slice(html.indexOf('id="a-worked-two-legs"'), html.indexOf('id="ore-at-ceres"'));
    expect(walk).toContain("<p>At Ceres, at the Exchange: <code>+market/list</code>.");
    expect(walk).toContain("<p>A port's bids follow its season.");
    expect(walk).not.toContain("<pre>");
    // Long command lines and long reports, one to a row, are no prose; nor is a row that ends short of the width.
    expect(page("quests")).toMatch(/<pre>\+quest\/check Rosalind=\S+\n\+quest\/finish Rosalind=/);
    expect(page("minds")).toContain("<pre>It flew your tank 5 times:");
    expect(page("appearance")).toContain("<pre>Maren -- Blue eyes");
    // Nor are two columns.
    const row = (order: string): string => `  ${order}   what this order does, told at some length for this one test`;
    expect(renderMarkdown(`${row("+one")}\n${row("+two")}.`)).toContain("<pre>+one   what");
  });

  it("takes the lines of a list item for no such rows", () => {
    expect(renderMarkdown("- one\n  more\n\n  A paragraph.\n\n  - inner")).not.toContain("<pre>");
  });

  it("escapes raw HTML in the source and inside code", () => {
    expect(renderMarkdown("<script>alert(1)</script>")).not.toContain("<script");
    expect(renderMarkdown("```\n> <b>\n```")).toContain("&gt; &lt;b&gt;");
  });

  it("refuses a javascript: link target", () => {
    const html = renderMarkdown("[click](javascript:alert(1))");
    // Left as plain text: no link is made.
    expect(html).not.toContain("<a ");
    expect(html).not.toContain("href");
  });

  it("opens external links in a new tab without an opener, and keeps fragments in place", () => {
    expect(renderMarkdown("[x](https://e.test/a)")).toContain(
      '<a href="https://e.test/a" target="_blank" rel="noopener noreferrer">x</a>',
    );
    expect(renderMarkdown("[help](#help)")).toContain('<a href="#help">help</a>');
  });

  it("gives headings unique ids", () => {
    const html = renderMarkdown("## Part 1: Connect\n\n## Part 1: Connect\n\n## If `x` fails");
    expect(html).toContain('<h2 id="part-1-connect">');
    expect(html).toContain('<h2 id="part-1-connect-1">');
    expect(html).toContain('<h2 id="if-x-fails">');
    expect(slugify("Before you start")).toBe("before-you-start");
  });

  it("wraps tables so they can scroll", () => {
    const html = renderMarkdown("| A | B |\n|---|---|\n| 1 | `2` |");
    expect(html).toContain('<div class="table-wrap"><table>');
    expect(html).toContain("<td><code>2</code></td>");
  });

  it("keeps a fenced block inside a numbered step", () => {
    const html = renderMarkdown("1. Step one.\n\n   ```\n   > look\n   ```\n\n2. Step two.");
    expect(html).toMatch(/<li>\s*<p>Step one\.<\/p>\s*<pre><code>&gt; look\n<\/code><\/pre>/);
    expect(html.match(/<ol>/g)?.length).toBe(1);
  });

  it("renders the bundled playtest guide with no Markdown left over", () => {
    const html = renderMarkdown(guideSource);
    expect(html).toContain("<h1");
    expect(html).toContain("<table>");
    expect(html).not.toContain("```");
    expect(html).not.toMatch(/\|---/);
  });
});
