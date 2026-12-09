import { chromium } from 'playwright-core';
import { ADMIN_PASSWORD } from './test-env.mjs';
const BASE = 'http://127.0.0.1:5085';
const results = [];
const record = (n, ok, d = '') => { results.push({ n, ok }); console.log(`${ok ? 'PASS' : 'FAIL'} ${n}${d ? ' :: ' + d : ''}`); };
const browser = await chromium.launch({ channel: 'chrome', headless: true });
const page = await (await browser.newContext({ viewport: { width: 1440, height: 900 }, acceptDownloads: true })).newPage();
const errors = [];
page.on('pageerror', (e) => errors.push(String(e)));
page.on('console', (m) => { if (m.type() === 'error') errors.push(m.text()); });
const shots = '../docs/screenshots';
try {
  await page.goto(`${BASE}/login`, { waitUntil: 'domcontentloaded' });
  await page.getByRole('textbox').first().fill('e2e-admin');
  await page.locator('input[type="password"]').fill(ADMIN_PASSWORD);
  await page.getByRole('button', { name: /sign in/i }).click();
  await page.waitForURL(`${BASE}/`);
  record('login', true);

  // Employee create
  await page.goto(`${BASE}/employees`, { waitUntil: 'domcontentloaded' });
  await page.waitForSelector('h1:has-text("Employees")');
  await page.getByRole('button', { name: /add employee/i }).click();
  const ed = page.getByRole('dialog');
  await ed.getByLabel(/employee code/i).fill('BRW-1');
  await ed.getByLabel(/full name/i).fill('Browser Worker');
  await ed.getByRole('button', { name: /create employee/i }).click();
  await page.waitForSelector('text=Browser Worker', { timeout: 20000 });
  record('employee create', true);
  await page.screenshot({ path: `${shots}/05-employees-after-create.png` });

  // Employee edit via row button
  await page.getByRole('button', { name: 'Edit' }).first().click();
  const editDialog = page.getByRole('dialog');
  await editDialog.getByLabel(/full name/i).fill('Browser Worker Edited');
  await editDialog.getByRole('button', { name: /save changes/i }).click();
  await page.waitForSelector('text=Browser Worker Edited', { timeout: 20000 });
  record('employee edit', true);

  // Deactivate via row
  await page.getByRole('button', { name: /deactivate/i }).first().click();
  const confirm = page.getByRole('dialog');
  await confirm.getByLabel(/reason/i).fill('Sprint A verification');
  await confirm.getByRole('button', { name: /deactivate/i }).click();
  await page.waitForTimeout(1500);
  record('employee deactivate', (await page.locator('text=Employee deactivated').count()) > 0);

  // Devices list + create
  await page.goto(`${BASE}/devices`, { waitUntil: 'domcontentloaded' });
  await page.waitForSelector('h1:has-text("Devices")');
  record('device list', true);
  await page.getByRole('button', { name: /add device/i }).click();
  const dd = page.getByRole('dialog');
  await dd.getByLabel(/device name/i).fill('Browser Reader');
  await dd.getByLabel(/ip address or hostname/i).fill('127.0.0.1');
  await dd.getByLabel(/^port$/i).fill('8096');
  await dd.getByLabel(/^username$/i).fill('admin');
  await dd.getByLabel(/^password$/i).fill('ShouldNeverRender!');
  await dd.getByRole('button', { name: /create device/i }).click();
  await page.waitForSelector('text=Browser Reader', { timeout: 20000 });
  record('device create', true);
  const body = await page.locator('body').innerText();
  record('credential redaction', !body.includes('ShouldNeverRender!'));
  await page.screenshot({ path: `${shots}/06-devices.png` });

  // Daily attendance page
  await page.goto(`${BASE}/attendance`, { waitUntil: 'domcontentloaded' });
  await page.waitForSelector('h1:has-text("Attendance")');
  await page.getByRole('tab', { name: 'Daily' }).click();
  await page.waitForTimeout(1500);
  record('daily attendance loads', (await page.locator('text=First in').count()) > 0);
  await page.screenshot({ path: `${shots}/07-attendance-daily.png` });
} catch (error) {
  record('scenario aborted', false, String(error).slice(0, 220));
  await page.screenshot({ path: `${shots}/sprint-a-failure.png` }).catch(() => {});
}
record('no console errors', errors.length === 0, errors.slice(0, 3).join(' | '));
await browser.close();
console.log(`SUMMARY ${results.filter((r) => r.ok).length}/${results.length}`);
