import { chromium } from 'playwright-core';
import { execFileSync } from 'node:child_process';
import { readFileSync, mkdirSync } from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';

const BASE = process.env.E2E_BASE ?? 'http://127.0.0.1:5183';
const API = process.env.E2E_API ?? 'http://127.0.0.1:5097';
const DB = process.env.E2E_DB_NAME;
const USER = process.env.E2E_ADMIN_USER ?? 'e2e-admin';
const PASSWORD = process.env.E2E_ADMIN_PASSWORD;
const PHOTO = process.env.E2E_TEST_PHOTO;
if (!DB || !PASSWORD || !PHOTO) throw new Error('E2E_DB_NAME, E2E_ADMIN_PASSWORD and E2E_TEST_PHOTO are required.');
const OUT = path.resolve(process.cwd(), '..', 'docs', 'screenshots');
mkdirSync(OUT, { recursive: true });
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const sql = (statement) => execFileSync('psql', ['-d', DB, '-v', 'ON_ERROR_STOP=1', '-tAc', statement], { encoding: 'utf8' }).trim();
const json = (response) => response.json();
const checks = [];
const check = (name, condition, detail = '') => { if (!condition) throw new Error(`${name}${detail ? `: ${detail}` : ''}`); checks.push(name); console.log(`PASS ${name}`); };

const browser = await chromium.launch({ channel: 'chrome', headless: true });
const context = await browser.newContext({ viewport: { width: 1440, height: 1000 } });
const page = await context.newPage();
const pageErrors = [];
page.on('pageerror', (error) => pageErrors.push(String(error)));
page.on('response', async (response) => {
  if (response.status() >= 400) console.log(`HTTP ${response.status()} ${response.url()} ${(await response.text().catch(() => '')).slice(0, 500)}`);
});

await page.goto(`${BASE}/login`, { waitUntil: 'domcontentloaded' });
await page.getByRole('textbox').first().fill(USER);
await page.locator('input[type="password"]').fill(PASSWORD);
await page.getByRole('button', { name: /sign in/i }).click();
await page.waitForURL(`${BASE}/`, { timeout: 30000 });
await page.waitForSelector('text=Latest attendance', { timeout: 30000 });
const token = await page.evaluate(() => JSON.parse(localStorage.getItem('attendance.auth') ?? '{}')?.state?.token ?? '');
check('login and dashboard load', Boolean(token));
const headers = { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' };
const api = async (method, url, body) => {
  const response = await fetch(`${API}/api/v1${url}`, { method, headers, body: body === undefined ? undefined : JSON.stringify(body) });
  if (!response.ok) throw new Error(`${method} ${url} returned ${response.status}: ${await response.text()}`);
  return response.status === 204 ? null : response.json();
};
const uploadPhoto = async (employeeId) => {
  const form = new FormData();
  form.append('file', new Blob([readFileSync(PHOTO)], { type: 'image/png' }), 'synthetic.png');
  const response = await fetch(`${API}/api/v1/employees/${employeeId}/photo`, {
    method: 'POST', headers: { Authorization: `Bearer ${token}` }, body: form
  });
  if (!response.ok) throw new Error(`Photo upload returned ${response.status}: ${await response.text()}`);
};

// Employee registration with photo, replacement, removal, and default avatar fallback.
const suffix = Date.now().toString(36).toUpperCase();
await page.goto(`${BASE}/employees`, { waitUntil: 'domcontentloaded' });
await page.waitForSelector('h1:has-text("Employees")');
await page.getByRole('button', { name: /add employee/i }).click();
let dialog = page.getByRole('dialog');
await dialog.getByLabel(/employee code/i).fill(`UI-${suffix}`);
await dialog.getByLabel(/full name/i).fill('UI Photo Worker');
await dialog.locator('input[type="file"]').setInputFiles(PHOTO);
await dialog.locator('img[alt="Selected employee photo"]').waitFor({ timeout: 10000 });
await dialog.getByRole('button', { name: /create employee/i }).click();
try { await dialog.waitFor({ state: 'hidden', timeout: 15000 }); }
catch { throw new Error(`Create employee dialog stayed open: ${(await dialog.innerText()).slice(0, 1200)}`); }
await page.locator('tr', { hasText: 'UI Photo Worker' }).waitFor({ timeout: 15000 });
check('employee registration with photo upload', true);

const photoWorkerRow = page.locator('tr', { hasText: 'UI Photo Worker' });
await photoWorkerRow.getByRole('button', { name: /^edit$/i }).click();
dialog = page.getByRole('dialog');
await dialog.getByRole('button', { name: /remove photo/i }).click();
await page.getByText('Employee photo removed').waitFor({ timeout: 10000 });
await dialog.locator('input[type="file"]').setInputFiles(PHOTO);
await dialog.getByRole('button', { name: /save changes/i }).click();
await dialog.waitFor({ state: 'hidden', timeout: 10000 });
check('employee photo removal and replacement', true);

await page.getByRole('button', { name: /add employee/i }).click();
dialog = page.getByRole('dialog');
await dialog.getByLabel(/employee code/i).fill(`FB-${suffix}`);
await dialog.getByLabel(/full name/i).fill('UI Fallback Worker');
await dialog.getByRole('button', { name: /create employee/i }).click();
await dialog.waitFor({ state: 'hidden', timeout: 15000 });
await page.locator('tr', { hasText: 'UI Fallback Worker' }).waitFor({ timeout: 15000 });
const fallbackRowText = await page.locator('tr', { hasText: 'UI Fallback Worker' }).innerText();
check('default avatar fallback', fallbackRowText.includes('UF'), fallbackRowText.slice(0, 80));

// Seed a device and employees with attendance photos through the real APIs.
const device = await api('POST', '/devices', {
  name: 'Release Gate Terminal', brand: 'hikvision', model: 'TEST', ipAddress: `192.168.99.${Math.floor(Math.random() * 200) + 10}`,
  port: 8000, protocol: 'isapi'
});
const seeded = [];
for (const [code, name] of [['A-101', 'Ayesha Worker'], ['A-102', 'Muhammad Khan'], ['A-103', 'Sara Raza']]) {
  const employee = await api('POST', '/employees', { empCode: `${code}-${suffix}`, fullName: name });
  await uploadPhoto(employee.id);
  seeded.push({ id: employee.id, code: `${code}-${suffix}`, name });
}
const [e1, e2, e3] = seeded;
sql(`insert into attendance_logs(id,employee_id,device_id,punch_time,verification_type,direction,is_processed,event_key) values
 (gen_random_uuid(),'${e1.id}','${device.id}', (date_trunc('day', now() at time zone 'Asia/Karachi') at time zone 'Asia/Karachi') + interval '3 milliseconds','face','in',true,'h074-${suffix}-1'),
 (gen_random_uuid(),'${e1.id}','${device.id}', (date_trunc('day', now() at time zone 'Asia/Karachi') at time zone 'Asia/Karachi') + interval '4 milliseconds','face','out',true,'h074-${suffix}-2'),
 (gen_random_uuid(),'${e2.id}','${device.id}', (date_trunc('day', now() at time zone 'Asia/Karachi') at time zone 'Asia/Karachi') + interval '2 milliseconds','fingerprint','in',true,'h074-${suffix}-3'),
 (gen_random_uuid(),'${e3.id}','${device.id}', (date_trunc('day', now() at time zone 'Asia/Karachi') at time zone 'Asia/Karachi') + interval '1 millisecond','card','in',true,'h074-${suffix}-4');`);
await api('POST', '/attendance/recompute', { from: sql('select current_date'), to: sql('select current_date') });
await page.goto(`${BASE}/`, { waitUntil: 'domcontentloaded' });
await page.waitForSelector('text=Latest attendance');
await sleep(2000);
await page.screenshot({ path: `${OUT}/h074-dashboard-photos.png` });
const spotlight = page.locator('div.rounded-2xl', { has: page.locator('h2', { hasText: 'Latest attendance' }) });
await spotlight.screenshot({ path: `${OUT}/h074-latest-attendance-spotlight.png` });
check('dashboard employee photos and latest spotlight', (await spotlight.innerText()).includes('Ayesha Worker'));

await page.locator('button[title="Open attendance photo preview"]').first().click();
dialog = page.getByRole('dialog');
await dialog.getByText('Employee profile photo', { exact: true }).waitFor({ timeout: 10000 });
check('attendance photo preview', (await dialog.innerText()).includes('Attendance photo preview'));
await dialog.getByRole('button', { name: /close dialog/i }).click();

// Actual SignalR path: outbox event accepted by the API dispatcher updates the open dashboard.
const liveLog = crypto.randomUUID();
const liveOutbox = crypto.randomUUID();
const liveTime = new Date().toISOString();
sql(`insert into attendance_logs(id,employee_id,device_id,punch_time,verification_type,direction,is_processed,event_key) values
 ('${liveLog}','${e3.id}','${device.id}','${liveTime}','face','out',false,'h074-live-${suffix}');
 insert into event_outbox(id,event_type,payload,status,retry_count,next_attempt_at) values
 ('${liveOutbox}','AttendancePunchReceived','${JSON.stringify({ id: liveLog, employeeId: e3.id, employeeCode: e3.code, employeeName: e3.name, deviceId: device.id, doorId: null, punchTime: liveTime, verificationType: 'face', direction: 'out', isProcessed: false })}'::jsonb,'pending',0,now());`);
await page.locator('h3', { hasText: 'Sara Raza' }).waitFor({ timeout: 20000 });
await page.screenshot({ path: `${OUT}/h074-live-attendance-update.png` });
check('live attendance update without refresh', true);

// An older historical event must not replace the latest chronological event.
const oldTime = new Date(Date.now() - 36 * 3600 * 1000).toISOString();
sql(`insert into attendance_logs(id,employee_id,device_id,punch_time,verification_type,direction,is_processed,event_key) values
 ('${crypto.randomUUID()}','${e2.id}','${device.id}','${oldTime}','card','in',true,'h074-old-${suffix}');`);
await page.locator('button[aria-label^="Notifications"]').click();
await page.getByRole('dialog').getByRole('button', { name: /close panel/i }).click();
await sleep(1500);
check('out-of-order historical attendance', (await spotlight.innerText()).includes('Sara Raza'));

// Native device authentication failure and discovery approval notifications.
sql(`insert into device_notifications(id,category,severity,title,message,created_at,dedup_key,device_name) values
 ('${crypto.randomUUID()}','authentication_failure','critical','Device authentication failed','Device rejected its stored credentials. No password or protocol payload is stored in this message.',now(),'h074-auth-${suffix}','Release Gate Terminal'),
 ('${crypto.randomUUID()}','discovered_device_approval','warning','New device requires approval','A supported device candidate was discovered and requires explicit administrator approval.',now(),'h074-disc-${suffix}','hikvision');`);
await page.reload({ waitUntil: 'domcontentloaded' });
await page.waitForSelector('text=Latest attendance');
await page.locator('button[aria-label^="Notifications"]').click();
const panel = page.getByRole('dialog');
await panel.getByText('New device requires approval').waitFor({ timeout: 10000 });
await page.screenshot({ path: `${OUT}/h074-notification-panel.png` });
check('persistent notification panel', (await panel.innerText()).includes('New device requires approval'));
await panel.getByText('Device authentication failed').waitFor();
await panel.getByRole('button', { name: /close panel/i }).click();

// Controlled discovery settings and manual scan; use a non-IP interface to avoid scanning a real network.
const interfaces = await api('GET', '/devices/network/interfaces');
const controlledInterface = interfaces.find((item) => item.ipv4Addresses.length === 0) ?? interfaces[0];
await api('PUT', '/devices/discovery/settings', {
  autoDiscoveryEnabled: true, scanOnStartup: false, scanOnNetworkChanges: false, periodicDiscoveryEnabled: false,
  periodicIntervalSeconds: 60, authorizedInterfaceIds: [controlledInterface.id]
});
await page.goto(`${BASE}/network-discovery`, { waitUntil: 'domcontentloaded' });
await page.waitForSelector('text=Automatic discovery policy');
await page.waitForSelector(`text=${controlledInterface.name}`);
await page.screenshot({ path: `${OUT}/h074-discovery-settings.png` });
await page.getByRole('button', { name: /scan devices/i }).click();
await page.waitForSelector('text=Completed', { timeout: 15000 });
check('manual discovery on authorized controlled interface', true);

// Device control center and synchronization history.
await page.goto(`${BASE}/device-control`, { waitUntil: 'domcontentloaded' });
await page.waitForSelector('text=Device Control Center', { timeout: 20000 });
await page.screenshot({ path: `${OUT}/h074-device-control-center.png` });
check('device control center', true);
const syncTab = page.getByRole('button', { name: /sync history/i }).first();
if (await syncTab.count()) {
  await syncTab.click();
  await sleep(1000);
  await page.screenshot({ path: `${OUT}/h074-sync-history.png` });
}

// Image privacy settings.
await page.goto(`${BASE}/settings`, { waitUntil: 'domcontentloaded' });
await page.getByRole('heading', { name: 'Image privacy' }).scrollIntoViewIfNeeded();
await page.screenshot({ path: `${OUT}/h074-image-privacy-settings.png` });
check('image privacy settings', (await page.getByRole('heading', { name: 'Image privacy' }).count()) === 1);

// Licensing and renewal screens.
await page.goto(`${BASE}/license`, { waitUntil: 'domcontentloaded' });
await page.waitForSelector('h1:has-text("License")');
await page.screenshot({ path: `${OUT}/h074-license.png` });
check('license screen', (await page.locator('body').innerText()).includes('Current license'));
await page.goto(`${BASE}/renew`, { waitUntil: 'domcontentloaded' });
await page.waitForSelector('text=/Subscription/i');
await page.screenshot({ path: `${OUT}/h074-renewal.png` });
check('renewal screen', (await page.locator('body').innerText()).toLowerCase().includes('subscription'));

const fatal = pageErrors.filter((message) => !message.includes('Failed to start the connection') && !message.includes('Failed to load resource'));
if (fatal.length) throw new Error(`Browser page errors: ${fatal.join(' | ')}`);
console.log(`${checks.length} browser checks passed.`);
await browser.close();
