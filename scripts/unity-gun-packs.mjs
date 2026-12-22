// Writes TacSimShippedGunPacks.cs: the shipped guns, their ammunition, the space mounts, and the
// units that the Unity studio's gun tools read. A standalone client has no copy of crates/tacsim/content to read.
// Run `node scripts/unity-gun-packs.mjs` after a change to those packs; TacSimGunCatalogTests fails
// until then.
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const content = path.join(root, "crates/tacsim/content");
const out = path.join(root, "unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimShippedGunPacks.cs");

// Opponents that mount no gun, but are offered as benchmarks.
const BENCHMARKS_WITHOUT_GUNS = ["dray.json", "corvette.json"];

const packs = [];
for (const dir of ["ammunition", "space", "units", "weapons"]) {
  for (const file of fs.readdirSync(path.join(content, dir)).sort()) {
    if (!file.endsWith(".json") || (dir === "space" && file !== "mounts.json")) continue;
    const doc = JSON.parse(fs.readFileSync(path.join(content, dir, file), "utf8"));
    const mountsGun = Object.values(doc.entries).some((entry) =>
      (entry.def.components ?? []).some((c) => c.role?.kind === "weapon"),
    );
    if (dir === "units" && !mountsGun && !BENCHMARKS_WITHOUT_GUNS.includes(file)) continue;
    packs.push([`${dir}/${file}`, JSON.stringify(doc)]);
  }
}

const rows = packs.map(
  ([name, json]) => `            ("${name}",\n                @"${json.replaceAll('"', '""')}"),\n`,
);
fs.writeFileSync(
  out,
  `// Written by scripts/unity-gun-packs.mjs from crates/tacsim/content. Do not edit by hand.
namespace TacSim.UI
{
    public static class TacSimShippedGunPacks
    {
        /// <summary>Each pack's path under crates/tacsim/content, and its text.</summary>
        public static readonly (string Path, string Json)[] All =
        {
${rows.join("")}        };
    }
}
`,
);
console.log(`${packs.length} packs written to ${path.relative(root, out)}`);
