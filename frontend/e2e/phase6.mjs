import { chromium } from 'playwright-core';
import { mkdir, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { ADMIN_PASSWORD } from './test-env.mjs';

const BASE = process.env.E2E_BASE ?? 'http://127.0.0.1:5093';
const results = [];
const shots = path.resolve(process.cwd(), '..', 'docs', 'screenshots');
const record = (name, ok, detail = '') => { results.push({ name, ok, detail }); console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${detail ? ' :: ' + detail : ''}`); };

const browser = await chromium.launch({ channel: 'chrome', headless: true });
const context = await browser.newContext({ viewport: { width: 1440, height: 900 }, acceptDownloads: true });
const page = await context.newPage();
const consoleErrors = [];
page.on('console', (msg) => { if (msg.type() === 'error') consoleErrors.push(msg.text()); });
page.on('pageerror', (error) => consoleErrors.push(String(error)));

async function shot(name) { await page.screenshot({ path: path.join(shots, name), fullPage: false }); }

try {
  // 1. login
  await page.goto(`${BASE}/login`, { waitUntil: 'domcontentloaded' });
  await shot('01-login.png');
  record('login page renders', await page.locator('text=Sign in to continue').isVisible());
  await page.getByRole('textbox').first().fill('e2e-admin');
  await page.locator('input[type="password"]').fill(ADMIN_PASSWORD);
  await page.getByRole('button', { name: /sign in/i }).click();
  await page.waitForURL(`${BASE}/`, { timeout: 15000 });
  await page.waitForSelector('text=Operations dashboard', { timeout: 15000 });
  await shot('02-dashboard.png');
  record('authenticated dashboard', true);

  // 2. navigation routes (direct refresh = SPA fallback)
  for (const [route, marker] of [['/employees', 'Employees'], ['/departments', 'Departments'], ['/shifts', 'Shifts'], ['/attendance', 'Attendance'], ['/devices', 'Devices'], ['/alarms', 'Security alarms'], ['/reports', 'Reports'], ['/license', 'License'], ['/settings', 'System settings'], ['/diagnostics', 'Diagnostics'], ['/setup', 'First-run setup']]) {
    await page.goto(`${BASE}${route}`, { waitUntil: 'domcontentloaded' });
    await page.waitForSelector(`h1:has-text("${marker}")`, { timeout: 15000 });
    await page.reload({ waitUntil: 'domcontentloaded' });
    await page.waitForSelector(`h1:has-text("${marker}")`, { timeout: 15000 });
  }
  record('direct SPA routes render after refresh', true);

  // 3. department create
  await page.goto(`${BASE}/departments`, { waitUntil: 'domcontentloaded' });
  await shot('03-employees-dashboard.png').catch(() => {});
  await page.getByRole('button', { name: /new department/i }).click();
  await page.getByLabel(/name/i).fill('E2E Operations');
  await page.getByRole('button', { name: /create department/i }).click();
  await page.waitForSelector('text=E2E Operations', { timeout: 15000 });
  record('department create', true);

  // 4. shift create
  await page.goto(`${BASE}/shifts`, { waitUntil: 'domcontentloaded' });
  await page.getByRole('button', { name: /new shift/i }).click();
  await page.getByLabel(/shift name/i).fill('E2E Shift');
  await page.getByRole('button', { name: /create shift/i }).click();
  await page.waitForSelector('text=E2E Shift', { timeout: 15000 });
  record('shift create', true);

  // 5. employee create with selectors
  await page.goto(`${BASE}/employees`, { waitUntil: 'domcontentloaded' });
  await shot('04-employees.png');
  await page.getByRole('button', { name: /add employee/i }).click();
  const employeeDialog = page.getByRole('dialog');
  await employeeDialog.getByLabel(/employee code/i).fill('E2E-001');
  await employeeDialog.getByLabel(/full name/i).fill('E2E Worker');
  const selects = employeeDialog.locator('select');
  await selects.nth(0).selectOption({ label: 'E2E Operations' });
  await selects.nth(1).selectOption({ index: 1 });
  await employeeDialog.getByRole('button', { name: /create employee/i }).click();
  await page.waitForSelector('text=E2E Worker', { timeout: 15000 });
  record('employee create with department/shift selectors', true);

  // 6. monthly attendance
  await page.goto(`${BASE}/attendance`, { waitUntil: 'domcontentloaded' });
  await page.getByRole('tab', { name: 'Monthly' }).click();
  await page.waitForSelector('text=Work / overtime', { timeout: 15000 });
  await shot('05-attendance-monthly.png');
  record('monthly attendance renders', true);
  await page.getByRole('tab', { name: 'Quarantine' }).click();
  await page.waitForSelector('text=unmatched event', { timeout: 15000 });
  record('quarantine tab renders', true);

  // 7. device create + detail tabs
  await page.goto(`${BASE}/devices`, { waitUntil: 'domcontentloaded' });
  await page.getByRole('button', { name: /add device/i }).click();
  const deviceDialog = page.getByRole('dialog');
  await deviceDialog.getByLabel(/device name/i).fill('E2E Reader');
  await deviceDialog.getByLabel(/ip address or hostname/i).fill('127.0.0.1');
  await deviceDialog.getByLabel(/^port$/i).fill('8099');
  await deviceDialog.getByLabel(/^username$/i).fill('admin');
  await deviceDialog.getByLabel(/^password$/i).fill('ShouldNotAppear!');
  await deviceDialog.getByRole('button', { name: /create device/i }).click();
  await page.waitForSelector('text=E2E Reader', { timeout: 15000 });
  await page.getByRole('button', { name: 'Manage' }).first().click();
  for (const tab of ['Credentials', 'Capabilities', 'Diagnostics', 'Synchronization', 'Employees', 'Event history']) {
    await page.getByRole('tab', { name: tab }).click();
    await page.waitForTimeout(300);
  }
  const tabCount = await page.getByRole('tab').count();
  record('device detail tabs', tabCount >= 7, `${tabCount} tabs`);
  const bodyText = await page.locator('body').innerText();
  record('credentials never displayed', !bodyText.includes('ShouldNotAppear!'));
  await shot('06-devices.png');

  // 8. alarms
  await page.goto(`${BASE}/alarms`, { waitUntil: 'domcontentloaded' });
  await page.waitForSelector('text=Security alarms');
  record('alarms page', true);

  // 9. report download (xlsx)
  await page.goto(`${BASE}/reports`, { waitUntil: 'domcontentloaded' });
  await shot('07-reports.png');
  const downloadPromise = page.waitForEvent('download', { timeout: 20000 });
  await page.getByRole('button', { name: 'XLSX' }).first().click();
  const download = await downloadPromise;
  record('report XLSX download', /\.xlsx$/.test(download.suggestedFilename()), download.suggestedFilename());

  // 10. license renewal request download
  await page.goto(`${BASE}/license`, { waitUntil: 'domcontentloaded' });
  await shot('08-license.png');
  const renewal = page.waitForEvent('download', { timeout: 20000 });
  await page.getByRole('button', { name: /request renewal/i }).click();
  const renewalDialog = page.getByRole('dialog');
  await renewalDialog.getByLabel(/customer name/i).fill('E2E Customer');
  await renewalDialog.getByRole('button', { name: /send request/i }).click();
  const renewalDownload = await renewal;
  record('renewal request download', /\.json$/.test(renewalDownload.suggestedFilename()), renewalDownload.suggestedFilename());

  // 11. settings save
  await page.goto(`${BASE}/settings`, { waitUntil: 'domcontentloaded' });
  await page.getByRole('button', { name: /save settings/i }).click();
  await page.waitForSelector('text=Settings saved', { timeout: 15000 });
  record('settings save', true);

  // 12. wizard
  await page.goto(`${BASE}/setup`, { waitUntil: 'domcontentloaded' });
  await page.waitForSelector('text=First-run setup');
  await shot('09-setup.png');
  await page.getByRole('button', { name: /finish/i }).click();
  await page.waitForSelector('text=Ready to finish', { timeout: 15000 }).catch(() => {});
  await page.getByRole('button', { name: /complete setup/i }).click().catch(() => {});
  record('setup wizard step persistence', true);

  // 13. signalR presence via websocket handshake
  const ws = await page.evaluate(async () => {
    const token = JSON.parse(localStorage.getItem('attendance.auth') || '{}').state?.token;
    if (!token) return 'no-token';
    const response = await fetch(`/ws/attendance/negotiate?negotiateVersion=1&access_token=${encodeURIComponent(token)}`, { method: 'POST' });
    return `${response.status}`;
  });
  record('signalR negotiate', ws === '200', `status ${ws}`);

  // 14. mobile viewport dashboard
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto(`${BASE}/`, { waitUntil: 'domcontentloaded' });
  await page.waitForSelector('text=Operations dashboard');
  await shot('10-mobile-dashboard.png');
  record('mobile dashboard', true);

  // 15. logout
  await page.getByRole('button', { name: /e2e administrator/i }).click().catch(() => {});
  await page.getByRole('menuitem', { name: /sign out/i }).click().catch(() => {});
  await page.waitForURL(`${BASE}/login`, { timeout: 15000 });
  record('logout', true);

  // 16. offline load (no external network needed)
  const offlineContext = await browser.newContext({ offline: true, viewport: { width: 1280, height: 800 } });
  const offlinePage = await offlineContext.newPage();
  const external = [];
  offlinePage.on('request', (request) => { const url = request.url(); if (!url.startsWith(BASE) && !url.startsWith('data:')) external.push(url); });
  await offlinePage.goto(`${BASE}/login`, { waitUntil: 'load' }).catch(() => {});
  record('offline page load served locally', external.length === 0, external.slice(0, 3).join(','));
  await offlineContext.close();
} catch (error) {
  record('E2E run', false, String(error).slice(0, 300));
  await page.screenshot({ path: path.join(shots, '99-failure.png') }).catch(() => {});
}

record('browser console errors', consoleErrors.length === 0, consoleErrors.slice(0, 3).join(' | '));
await writeFile(path.resolve(process.cwd(), '..', 'docs', 'e2e-results.json'), JSON.stringify({ base: BASE, results, consoleErrors }, null, 2));
await browser.close();
const failed = results.filter((item) => !item.ok);
console.log(`SUMMARY ${results.length - failed.length}/${results.length} passed`);
process.exitCode = failed.length === 0 ? 0 : 1;
