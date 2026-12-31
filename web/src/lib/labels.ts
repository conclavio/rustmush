// Names beside the points of a drawn map.

export interface MapLabel {
  x: number;
  /** The base line of the text. */
  y: number;
  text: string;
  /** The size of its font. */
  size: number;
}

/** The base line of each label, moved down where it would lie over one above it. A `fixed` label is not moved. */
export function labelLines(labels: readonly MapLabel[], fixed: readonly MapLabel[] = []): number[] {
  // Wide letters, so that a guess of the width is never too small.
  const right = (label: MapLabel): number => label.x + label.text.length * label.size * 0.6;
  // (y + size) - size can be a hair less than y. Without the margin a label that was just moved is hit again, for ever.
  const over = (a: MapLabel, b: MapLabel): boolean => a.x < right(b) && b.x < right(a) && a.y > b.y - b.size + 1e-6 && b.y > a.y - a.size + 1e-6;
  const placed = [...fixed];
  const lines = labels.map(({ y }) => y);
  for (const at of labels.map((_, at) => at).sort((a, b) => lines[a]! - lines[b]!)) {
    const label = { ...labels[at]! };
    for (let hit = placed.find((other) => over(label, other)); hit; hit = placed.find((other) => over(label, other))) label.y = hit.y + label.size;
    lines[at] = label.y;
    placed.push(label);
  }
  return lines;
}
