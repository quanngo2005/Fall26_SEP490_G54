// Capture one screen of the running G54 app in Vietnamese and print only the PNG path.
//
//   node .claude/skills/screen-description/scripts/capture_screen.mjs --route audit-logs --out audit-log-list
//
// Flags:
//   --route  app route to capture (required), e.g. audit-logs (avoid leading slash)
//   --out    file name without extension, saved to docs/screen-descriptions/img/ (required)
//   --base   app URL (default http://localhost:4200; Docker uses http://localhost:<FRONTEND_PORT>)
//   --email / --password   override the account (default: BOOTSTRAP_ADMIN_* from docker/.env)
//   --demo   log in with SEED_DEMO_PASSWORD (use together with --email)
//   --full   full-page screenshot
//   --wait   extra ms to wait before the shot (default 800)
//
// Needs: npm i --no-save playwright (in frontend/) and Chromium via `npx playwright install chromium`.
import { createRequire } from 'node:module';
import { existsSync, mkdirSync, readFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

function findRepoRoot(startDir) {
  let dir = startDir;
  while (true) {
    if (existsSync(join(dir, 'frontend', 'package.json'))) {
      return dir;
    }
    const parent = dirname(dir);
    if (parent === dir) {
      throw new Error(`Could not locate repo root (frontend/package.json) from ${startDir}`);
    }
    dir = parent;
  }
}

const root = findRepoRoot(dirname(fileURLToPath(import.meta.url)));
const require = createRequire(join(root, 'frontend', 'package.json'));
const { chromium } = require('playwright');

const argv = process.argv.slice(2);
const flag = (name) => argv.includes(`--${name}`);
const opt = (name, fallback) => {
  const i = argv.indexOf(`--${name}`);
  return i >= 0 && argv[i + 1] && !argv[i + 1].startsWith('--') ? argv[i + 1] : fallback;
};

const route = opt('route');
const out = opt('out');
if (!route || !out) {
  console.error('Usage: capture_screen.mjs --route path --out file-name [--base url] [--full]');
  process.exit(2);
}

const envPath = join(root, 'docker', '.env');
const env = existsSync(envPath)
  ? Object.fromEntries(
      readFileSync(envPath, 'utf8')
        .split(/\r?\n/)
        .filter((l) => l.includes('=') && !l.trimStart().startsWith('#'))
        .map((l) => [l.slice(0, l.indexOf('=')).trim(), l.slice(l.indexOf('=') + 1).trim()]),
    )
  : {};

const email = opt('email', env.BOOTSTRAP_ADMIN_EMAIL);
const password = opt('password', flag('demo') ? env.SEED_DEMO_PASSWORD : env.BOOTSTRAP_ADMIN_PASSWORD);
if (!email || !password) {
  console.error('Missing login credentials: pass --email/--password or ensure docker/.env has BOOTSTRAP_ADMIN_* / SEED_DEMO_PASSWORD.');
  process.exit(2);
}

const base = opt('base', 'http://localhost:4200').replace(/\/$/, '');
const dir = join(root, 'docs', 'screen-descriptions', 'img');
mkdirSync(dir, { recursive: true });
const file = resolve(dir, `${out}.png`);

const browser = await chromium.launch();
try {
  const page = await browser.newPage({ viewport: { width: 1440, height: 900 } });
  // The app reads the language from localStorage on start (core/i18n/i18n.service.ts).
  await page.addInitScript(() => localStorage.setItem('bpms_language', 'vi'));
  await page.goto(`${base}/login`, { waitUntil: 'networkidle' });
  await page.fill('#email', email);
  await page.fill('#password', password);
  await page.click('button[type="submit"]');
  await page.waitForURL((u) => !u.pathname.startsWith('/login'), { timeout: 15000 });
  await page.goto(`${base}/${route.replace(/^\/+/, '')}`, { waitUntil: 'networkidle' });
  await page.waitForTimeout(Number(opt('wait', 800)));
  await page.screenshot({ path: file, fullPage: flag('full') });
  console.log(file);
} finally {
  await browser.close();
}
