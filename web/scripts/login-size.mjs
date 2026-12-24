// Doc 53 unit CL.15 (ruling Q-53-27): what a browser loads before the login form shows stays under
// 5 MB, and holds no studio code and no trade planners. Run it after `npm run build`, as CI's `web` job does:
//
//   npm run size            measures web/dist
//   node scripts/login-size.mjs <dist folder>
//
// The files are read from Vite's manifest: the page, its main script, every script that one imports
// at once, and their styles. A script behind an `import()` is not among them. The ruling does not
// say whether 5 MB counts the minified or the compressed files; the minified ones are counted,
// which is the stricter reading.
import { appendFileSync, readFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { gzipSync } from 'node:zlib';

export const BUDGET_BYTES = 5_000_000;
/** The studios' source, and the planners of the windows over the scene: it must sit behind an `import()`. */
const ON_DEMAND =
  /(?<=\/web\/)src\/(?:lib\/(?:content\/|designer\/|map-editor\.ts|tacsim\/(?:economy|tradePlans)\.ts)|components\/\w*Studio\w*\.svelte).*/;

/** The files that the built page loads by itself: the page first, then each script with its styles. */
export function filesBeforeLogin(dist) {
  const manifest = JSON.parse(readFileSync(join(dist, '.vite/manifest.json'), 'utf8'));
  const files = new Set(['index.html']);
  const walk = (key) => {
    const chunk = manifest[key];
    if (files.has(chunk.file)) return;
    files.add(chunk.file);
    for (const css of chunk.css ?? []) files.add(css);
    for (const next of chunk.imports ?? []) walk(next);
  };
  walk('index.html');
  return [...files];
}

/** The source files inside the given scripts that must wait, read from the source maps. */
export function onDemandSources(dist, files) {
  return files
    .filter((file) => file.endsWith('.js'))
    .flatMap((file) => {
      const map = join(dist, `${file}.map`);
      const { sources } = JSON.parse(readFileSync(map, 'utf8'));
      return sources.flatMap((source) => resolve(dirname(map), source).replaceAll('\\', '/').match(ON_DEMAND) ?? []);
    });
}

const mb = (bytes) => `${(bytes / 1e6).toFixed(2)} MB`;

/** The report's lines, and what is wrong: nothing when `problems` is empty. */
export function measure(dist) {
  const files = filesBeforeLogin(dist);
  const sizes = files.map((file) => {
    const bytes = readFileSync(join(dist, file));
    return { file, minified: bytes.length, gzip: gzipSync(bytes).length };
  });
  const minified = sizes.reduce((sum, s) => sum + s.minified, 0);
  const gzip = sizes.reduce((sum, s) => sum + s.gzip, 0);
  const report = [
    `Before login: ${mb(minified)} minified (${minified} bytes) of ${mb(BUDGET_BYTES)} allowed, ${mb(gzip)} gzipped`,
    ...sizes.map((s) => `  ${s.file}: ${mb(s.minified)} minified (${s.minified} bytes), ${mb(s.gzip)} gzipped`),
  ];
  const problems = [];
  if (minified > BUDGET_BYTES) {
    problems.push(
      `The login page loads ${mb(minified)}, and ${mb(BUDGET_BYTES)} is the most it may (ruling Q-53-27). ` +
        'Find what grew in the list above. Then draw the panel that needs it through ' +
        'src/components/LazyPanel.svelte, so that it loads when it is opened: web/README.md, "What loads when".',
    );
  }
  const early = onDemandSources(dist, files);
  if (early.length > 0) {
    problems.push(
      `The login page loads code that must wait until its screen is opened: ${early.slice(0, 5).join(', ')}` +
        `${early.length > 5 ? ` and ${early.length - 5} more` : ''}. Something that loads at once ` +
        'imports it: import the type alone, move the shared part out, or use ' +
        'src/components/LazyPanel.svelte.',
    );
  }
  return { report, problems };
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const dist = resolve(process.argv[2] ?? join(dirname(fileURLToPath(import.meta.url)), '../dist'));
  const { report, problems } = measure(dist);
  console.log(report.join('\n'));
  if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, `${report.join('\n')}\n`);
  for (const problem of problems) console.error(`FATAL: ${problem}`);
  if (problems.length > 0) process.exitCode = 1;
}
