import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFile, access } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { branding, brandLogoSource } from '../src/lib/branding.ts';

const frontendRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const repoRoot = path.resolve(frontendRoot, '..');
const readFrontend = (relative) => readFile(path.join(frontendRoot, relative), 'utf8');
const existsInRepo = async (relative) => {
  try { await access(path.join(repoRoot, relative)); return true; } catch { return false; }
};
const indexHtml = await readFrontend('index.html');
const css = await readFrontend('src/index.css');
const themeSource = await readFrontend('src/lib/theme.ts');
const themeBootSource = await readFrontend('public/theme-init.js');
const brandingSource = await readFrontend('src/lib/branding.ts');
const appSource = await readFrontend('src/App.tsx');

function cssBlock(marker) {
  const start = css.indexOf(marker);
  assert.ok(start >= 0, `missing ${marker}`);
  const open = css.indexOf('{', start);
  let depth = 0;
  for (let index = open; index < css.length; index += 1) {
    if (css[index] === '{') depth += 1;
    if (css[index] === '}') {
      depth -= 1;
      if (depth === 0) return css.slice(open + 1, index);
    }
  }
  throw new Error(`unclosed ${marker}`);
}

function contrast(first, second) {
  const luminance = (hex) => {
    const value = hex.replace('#', '');
    const channels = [0, 2, 4].map((offset) => parseInt(value.slice(offset, offset + 2), 16) / 255)
      .map((channel) => channel <= 0.04045 ? channel / 12.92 : ((channel + 0.055) / 1.055) ** 2.4);
    return 0.2126 * channels[0] + 0.7152 * channels[1] + 0.0722 * channels[2];
  };
  const [bright, dark] = [luminance(first), luminance(second)].sort((a, b) => b - a);
  return (bright + 0.05) / (dark + 0.05);
}

test('approved AAA identity is centralized with local full and compact assets', async () => {
  assert.equal(branding.productName, 'AAA Attendance Management System');
  assert.equal(branding.shortName, 'AAA Attendance');
  assert.equal(branding.clientBrand, 'AAA Safety & Security');
  assert.match(branding.legalCopyright, /Attendance System/);
  assert.equal(brandLogoSource(500), '/branding/aaa-logo-full.png');
  assert.equal(brandLogoSource(112), '/branding/aaa-logo-128.png');
  assert.equal(brandLogoSource(64), '/branding/aaa-logo-128.png');
  assert.equal(brandLogoSource(40), '/branding/aaa-logo-64.png');
  assert.equal(brandLogoSource(28), '/branding/aaa-logo-32.png');

  for (const asset of [
    'docs/branding/aaa-safety-security-logo-source.png',
    'frontend/public/branding/aaa-logo-full.png',
    'frontend/public/branding/aaa-logo-128.png',
    'frontend/public/branding/aaa-logo-64.png',
    'frontend/public/branding/aaa-logo-32.png',
    'frontend/public/branding/aaa-favicon-32.png',
    'frontend/public/favicon.ico',
    'frontend/public/apple-touch-icon.png',
    'installer/branding/aaa-logo-256.png',
    'installer/branding/aaa-logo.ico',
  ]) {
    assert.ok(await existsInRepo(asset), `missing local branding asset ${asset}`);
  }
  for (const logoPath of [branding.logo.full, branding.logo.medium, branding.logo.large, branding.logo.compact, branding.logo.small, branding.logo.favicon]) {
    assert.ok(await existsInRepo(`frontend/public${logoPath}`), `missing branding config asset ${logoPath}`);
  }
  assert.ok(await existsInRepo(`frontend/public${branding.logo.appleTouch}`));

  // The preserved source is the supplied 1254x1254 PNG; every web variant keeps its 1:1 proportions.
  const source = await readFile(path.join(repoRoot, 'docs/branding/aaa-safety-security-logo-source.png'));
  assert.equal(source.subarray(1, 4).toString('ascii'), 'PNG');
  assert.equal(source.readUInt32BE(16), 1254);
  assert.equal(source.readUInt32BE(20), 1254);
  for (const [relative, size] of [
    ['frontend/public/branding/aaa-logo-full.png', 512],
    ['frontend/public/branding/aaa-logo-256.png', 256],
    ['frontend/public/branding/aaa-logo-128.png', 128],
    ['frontend/public/branding/aaa-logo-64.png', 64],
    ['frontend/public/branding/aaa-logo-32.png', 32],
  ]) {
    const buffer = await readFile(path.join(repoRoot, relative));
    assert.equal(buffer.readUInt32BE(16), size);
    assert.equal(buffer.readUInt32BE(20), size);
  }
});

test('central light and dark tokens preserve the AAA palette and accessible contrast', () => {
  const light = cssBlock(':root {');
  const dark = cssBlock(':root[data-theme="dark"]');
  for (const raw of [
    '--brand-primary: #E30613', '--brand-deep-red: #B9000B', '--carbon-black: #141414',
    '--charcoal: #262626', '--pure-white: #FFFFFF', '--light-background: #F4F4F5',
    '--light-border: #E4E4E7', '--dark-background: #101010', '--dark-surface: #1C1C1C',
    '--dark-border: #333333', '--success-base: #15803D', '--warning-base: #B45309',
    '--information-base: #2563EB',
  ]) {
    assert.ok(light.includes(raw), `missing raw token ${raw}`);
  }
  for (const token of [
    '--canvas', '--surface', '--surface-subtle', '--border', '--ink', '--ink-soft', '--muted', '--subtle',
    '--accent', '--accent-text', '--focus', '--button-primary-bg', '--button-secondary-bg',
    '--button-ghost-bg-hover', '--input-bg', '--input-border', '--table-header-bg',
    '--chart-present', '--chart-absent', '--chart-late', '--chart-neutral', '--success-bg',
    '--warning-bg', '--info-bg', '--danger-bg', '--disabled-opacity', '--skeleton-bg',
    '--loading-indicator', '--sidebar-bg',
  ]) {
    assert.ok(light.includes(`${token}:`), `light theme missing ${token}`);
  }
  for (const token of [
    '--canvas', '--surface', '--surface-subtle', '--border', '--ink', '--muted', '--subtle',
    '--accent', '--accent-text', '--focus', '--success', '--warning', '--info', '--danger',
  ]) {
    assert.ok(dark.includes(`${token}:`), `dark theme missing ${token}`);
  }
  assert.match(light, /--canvas:\s*var\(--light-background\)/);
  assert.match(dark, /--canvas:\s*var\(--dark-background\)/);
  assert.match(dark, /--surface:\s*var\(--dark-surface\)/);
  assert.match(dark, /--border:\s*var\(--dark-border\)/);

  assert.ok(contrast('#FFFFFF', '#E30613') >= 4.5, 'primary button text must meet AA');
  assert.ok(contrast('#FFFFFF', '#B9000B') >= 4.5, 'primary hover text must meet AA');
  assert.ok(contrast('#141414', '#FFFFFF') >= 7, 'light body text must be strong');
  assert.ok(contrast('#52525B', '#FFFFFF') >= 4.5, 'light muted text must meet AA');
  assert.ok(contrast('#6B6B73', '#F4F4F5') >= 4.5, 'light subtle text must meet AA on the canvas');
  assert.ok(contrast('#B9000B', '#FFFFFF') >= 4.5, 'light accent text must meet AA');
  assert.ok(contrast('#F4F4F5', '#1C1C1C') >= 7, 'dark body text must be strong');
  assert.ok(contrast('#B4B4BC', '#1C1C1C') >= 4.5, 'dark muted text must meet AA');
  assert.ok(contrast('#FF8A91', '#101010') >= 4.5, 'dark accent text must meet AA');
  assert.ok(contrast('#166534', '#F0FDF4') >= 4.5, 'light success text');
  assert.ok(contrast('#92400E', '#FFFBEB') >= 4.5, 'light warning text');
  assert.ok(contrast('#1D4ED8', '#EFF6FF') >= 4.5, 'light information text');
  assert.ok(contrast('#B91C1C', '#FEF2F2') >= 4.5, 'light danger text');
  assert.ok(contrast('#86EFAC', '#052E16') >= 4.5, 'dark success text');
  assert.ok(contrast('#FCD34D', '#3B2606') >= 4.5, 'dark warning text');
  assert.ok(contrast('#93C5FD', '#172554') >= 4.5, 'dark information text');
  assert.ok(contrast('#FCA5A5', '#3F1111') >= 4.5, 'dark danger text');
});

test('theme persistence, page titles and initial loading avoid a theme flash', () => {
  assert.match(themeSource, /attendance\.theme/);
  assert.match(themeSource, /localStorage\.getItem/);
  assert.match(themeSource, /localStorage\.setItem/);
  assert.match(themeSource, /document\.documentElement\.dataset\.theme = theme/);
  assert.match(indexHtml, /<title>AAA Attendance Management System<\/title>/);
  assert.match(indexHtml, /rel="icon" href="\/favicon\.ico"/);
  assert.match(indexHtml, /\/branding\/aaa-favicon-32\.png/);
  assert.match(indexHtml, /rel="apple-touch-icon" href="\/apple-touch-icon\.png"/);
  assert.match(themeBootSource, /attendance\.theme/);
  assert.match(themeBootSource, /document\.documentElement\.dataset\.theme = theme/);
  const bootScript = '<script src="/theme-init.js"></script>';
  assert.ok(indexHtml.includes(bootScript), 'theme boot must be a synchronous same-origin external script');
  assert.ok(indexHtml.indexOf(bootScript) < indexHtml.indexOf('<div id="root">'), 'theme must be chosen before first paint');
  assert.doesNotMatch(indexHtml, /<script(?:\s[^>]*)?>\s*[^<\s]/, 'CSP must not require inline script execution');
  assert.match(indexHtml, /boot-screen/);
  assert.match(indexHtml, /AAA Attendance Management System/);
  assert.match(indexHtml, /\/branding\/aaa-logo-128\.png/);
  assert.match(appSource, /document\.title =/);
  assert.match(appSource, /branding\.productName/);
  assert.match(appSource, /<DocumentTitle \/>/);
});

test('all runtime branding is local and offline', () => {
  for (const source of [indexHtml, css, themeSource, themeBootSource, brandingSource]) {
    assert.doesNotMatch(source, /https?:\/\//, 'branding/runtime theme must not reference remote URLs');
    assert.doesNotMatch(source, /@import\s+url\(/, 'runtime theme must not import remote CSS');
    assert.doesNotMatch(source, /fonts\.googleapis|cdn\.jsdelivr|cdnjs\.cloudflare|unpkg\.com/, 'runtime theme must not use a CDN');
  }
  assert.doesNotMatch(indexHtml, /@font-face/, 'no externally hosted font');
  assert.match(css, /font-family: Inter, ui-sans-serif, system-ui/);
  assert.match(css, /\.brand-logo-plate\s*\{[^}]*background:\s*var\(--pure-white\)/);
});

test('existing application routes remain defined', () => {
  const expected = [
    '/login', '/onboarding', '/renew', '/unauthorized', 'live', 'employees', 'departments', 'shifts', 'attendance',
    'punch-policies', 'holiday-calendars', 'devices', 'device-control', 'doors', 'access-levels',
    'time-zones', 'overrides', 'alarms', 'reports', 'audit', 'users', 'settings', 'license',
    'diagnostics', 'network-discovery', 'setup', '*',
  ];
  const actual = [...appSource.matchAll(/path="([^"]+)"/g)].map((match) => match[1]);
  assert.deepEqual([...actual].sort(), [...expected].sort());
  assert.match(appSource, /<Route index element=\{<HomeRoute \/>\} \/>/);
});
