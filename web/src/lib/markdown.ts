// The web client's one Markdown renderer (markdown-it), for documents the
// server or the bundle ships: the playtest guide on the login page today,
// and help topics later.
//
// Safety: `html: false` escapes any raw HTML in the source, and markdown-it's
// own link check refuses `javascript:`, `vbscript:`, `file:` and non-image
// `data:` targets. So the output is safe to place with `{@html}`.

import MarkdownIt from "markdown-it";

/** A stable id for a heading, for in-page links. */
export function slugify(text: string): string {
  return text
    .toLowerCase()
    .replace(/[^a-z0-9\s-]/g, "")
    .trim()
    .replace(/\s+/g, "-");
}

/**
 * Whether the lines of a set-in block are prose that the source broke at its width: the block ends a sentence and holds
 * no columns, each line but the last is long, and one of them breaks off inside a sentence.
 */
function isWrappedProse(lines: string[]): boolean {
  const ends = /[.:)]$/;
  const indent = lines[0]!.search(/\S/);
  const broken = lines.slice(0, -1);
  return (
    ends.test(lines.at(-1)!) &&
    lines.every((line) => line.search(/\S/) === indent && !/\S {2}/.test(line)) &&
    broken.every((line) => line.length >= 55) &&
    broken.some((line) => !ends.test(line))
  );
}

function build(): MarkdownIt {
  const md = new MarkdownIt({ html: false, linkify: false, typographer: false });

  // Heading ids from the heading's plain text, made unique per document.
  md.core.ruler.push("heading_ids", (state) => {
    const seen = new Map<string, number>();
    const tokens = state.tokens;
    for (let i = 0; i < tokens.length; i += 1) {
      const open = tokens[i];
      if (open?.type !== "heading_open") continue;
      const text = (tokens[i + 1]?.children ?? [])
        .filter((t) => t.type === "text" || t.type === "code_inline")
        .map((t) => t.content)
        .join("");
      const base = slugify(text) || "section";
      const n = seen.get(base) ?? 0;
      seen.set(base, n + 1);
      open.attrSet("id", n === 0 ? base : `${base}-${n}`);
    }
  });

  // External links open in a new tab, without an opener.
  const defaultLinkOpen =
    md.renderer.rules.link_open ??
    ((tokens, idx, options, _env, self) => self.renderToken(tokens, idx, options));
  md.renderer.rules.link_open = (tokens, idx, options, env, self) => {
    const token = tokens[idx];
    if (token && /^https?:\/\//i.test(token.attrGet("href") ?? "")) {
      token.attrSet("target", "_blank");
      token.attrSet("rel", "noopener noreferrer");
    }
    return defaultLinkOpen(tokens, idx, options, env, self);
  };

  // Rows that the source sets in by two spaces or more (command lists, tables in columns) stay rows, as in a terminal.
  // Markdown would join them. Set-in prose stays a paragraph, which wraps.
  // A list item's own lines are measured from the item, so they are not such rows.
  md.block.ruler.before("lheading", "indented_rows", (state, startLine, endLine, silent) => {
    const indent = (line: number): number => (state.sCount[line] ?? 0) - state.blkIndent;
    if (silent || indent(startLine) < 2) return false;
    let next = startLine + 1;
    while (next < endLine && !state.isEmpty(next) && indent(next) >= 2) next += 1;
    const lines = state.getLines(startLine, next, 0, false).split("\n");
    if (isWrappedProse(lines.map((line) => line.trimEnd()))) return false;
    state.line = next;
    state.push("rows_open", "pre", 1).map = [startLine, next];
    const inline = state.push("inline", "", 0);
    // The inline rules drop the spaces at the start of a line, so those that set a row further in are hard ones.
    inline.content = state
      .getLines(startLine, next, indent(startLine) + state.blkIndent, false)
      .replace(/ +$/gm, "")
      .replace(/^ +/gm, (spaces) => "\u00a0".repeat(spaces.length));
    inline.map = [startLine, next];
    inline.children = [];
    state.push("rows_close", "pre", -1);
    return true;
  });

  // Tables scroll sideways inside a wrapper on a narrow screen.
  md.renderer.rules.table_open = () => '<div class="table-wrap"><table>\n';
  md.renderer.rules.table_close = () => "</table></div>\n";

  return md;
}

const renderer = build();

/** Renders a Markdown document to HTML that is safe for `{@html}`. */
export function renderMarkdown(source: string): string {
  return renderer.render(source);
}
