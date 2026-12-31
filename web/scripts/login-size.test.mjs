import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { BUDGET_BYTES } from './login-size.mjs';

const script = resolve(import.meta.dirname, 'login-size.mjs');

/** Run the check on a small `web/dist`: a main script with a shared one, and the studio behind an `import()`. */
function check({ main = 1000, shared = 1000, studio = 1000, mainSources = ['../../src/main.ts'] } = {}) {
  const root = mkdtempSync(join(tmpdir(), 'rustmush-size-'));
  try {
    const dist = join(root, 'web/dist');
    mkdirSync(join(dist, '.vite'), { recursive: true });
    mkdirSync(join(dist, 'assets'));
    const put = (name, bytes, sources) => {
      writeFileSync(join(dist, name), 'x'.repeat(bytes));
      if (sources) writeFileSync(join(dist, `${name}.map`), JSON.stringify({ sources }));
    };
    put('index.html', 100);
    put('assets/main.css', 100);
    put('assets/main.js', main, mainSources);
    put('assets/shared.js', shared, ['../../node_modules/three/three.js']);
    put('assets/studio.js', studio, ['../../src/lib/content/store.ts', '../../src/components/ContentStudio.svelte']);
    const manifest = {
      'index.html': {
        file: 'assets/main.js',
        isEntry: true,
        imports: ['_shared.js'],
        dynamicImports: ['src/components/ContentStudio.svelte'],
        css: ['assets/main.css'],
      },
      '_shared.js': { file: 'assets/shared.js' },
      'src/components/ContentStudio.svelte': { file: 'assets/studio.js', isDynamicEntry: true, imports: ['index.html'] },
    };
    writeFileSync(join(dist, '.vite/manifest.json'), JSON.stringify(manifest));
    const env = { ...process.env, GITHUB_STEP_SUMMARY: '' };
    const { status, stdout, stderr } = spawnSync(process.execPath, [script, dist], { encoding: 'utf8', env });
    return { status, stdout, stderr };
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
}

test('what loads later is not counted, and the halves that load early are allowed', () => {
  const mainSources = ['main.ts', 'lib/tacsim/economyLines.ts', 'lib/tacsim/trade.ts'].map((s) => `../../src/${s}`);
  const { status, stdout, stderr } = check({ studio: BUDGET_BYTES + 1, mainSources });
  assert.equal(stderr, '');
  assert.equal(status, 0);
  assert.match(stdout, /Before login: .*\(2200 bytes\) of 5\.00 MB allowed/);
});

test('a login page over the budget fails, and the message says what to do', () => {
  // Neither script is over it alone.
  const { status, stderr } = check({ main: BUDGET_BYTES - 1000, shared: 2000 });
  assert.equal(status, 1);
  assert.match(stderr, /5\.00 MB is the most it may .*LazyPanel\.svelte.*web\/README\.md/);
});

test('the budget itself is still allowed', () => {
  assert.equal(check({ main: BUDGET_BYTES - 1200 }).status, 0);
});

test('studio code or a trade planner in the login page fails at any size', () => {
  for (const source of [
    'lib/content/store.ts',
    'lib/designer/rpc.ts',
    'lib/map-editor.ts',
    'lib/tacsim/economy.ts',
    'lib/tacsim/tradePlans.ts',
    'components/MapEditorStudio.svelte',
  ]) {
    const { status, stderr } = check({ mainSources: ['../../src/main.ts', `../../src/${source}`] });
    assert.equal(status, 1, source);
    assert.ok(stderr.includes(`screen is opened: src/${source}.`), stderr);
  }
});
