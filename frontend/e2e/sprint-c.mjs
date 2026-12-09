import { chromium } from 'playwright-core';
import { writeFile, mkdir } from 'node:fs/promises';
import { execFileSync } from 'node:child_process';
import path from 'node:path';
import { redact } from './redact.mjs';
import { ADMIN_PASSWORD } from './test-env.mjs';

const BASE = process.env.E2E_BASE ?? 'http://127.0.0.1:5084';
const DB = process.env.E2E_DB ?? 'attendance_e2e';
const OUT = path.resolve(process.cwd(), '..', 'docs', 'screenshots');
const SUF = Date.now().toString().slice(-5);
const results = [];
const consoleErrors = [];
await mkdir(OUT, { recursive: true });
const browser = await chromium.launch({ channel: 'chrome', headless: true });

function sql(statement) {
  return execFileSync('psql', ['-d', DB, '-v', 'ON_ERROR_STOP=1', '-tAc', statement], { encoding: 'utf8' }).trim();
}

// Seed the two auxiliary records this suite asserts on, so repeated runs are independent of earlier flows.
function seedAuxiliaryRows() {
  sql(`insert into devices (id, name, brand, ip_address, port, protocol, status, is_enabled, timeout_seconds, sync_interval_seconds, config_json)
       select gen_random_uuid(), 'Sprint C Seed Reader', 'hikvision', '127.0.0.1', 18099, 'http', 'offline', true, 5, 30, '{}'::jsonb
       where not exists (select 1 from devices)`);
  sql(`insert into unmatched_device_events (id, device_id, event_key, employee_code, punch_time, verification_type, direction, received_at)
       select gen_random_uuid(), (select id from devices order by name limit 1), 'sprint-c-quarantine-' || floor(random()*1000000)::text, 'UNKNOWN-SEED', now() - interval '1 hour', 'card', 'in', now()
       where exists (select 1 from devices) and not exists (select 1 from unmatched_device_events where employee_code='UNKNOWN-SEED' and resolved_at is null)`);
  sql(`insert into door_events (id, device_id, door_id, event_time, result, reason)
       select gen_random_uuid(), (select id from devices order by name limit 1), null, now(), 'forced', 'Forced open'
       where exists (select 1 from devices) and not exists (select 1 from door_events where result='forced' and acknowledged_at is null)`);
}
seedAuxiliaryRows();

async function newPage(viewport = { width: 1440, height: 900 }) {
  const context = await browser.newContext({ viewport, acceptDownloads: true });
  const page = await context.newPage();
  page.on('pageerror', (error) => consoleErrors.push(String(error).slice(0, 180)));
  page.on('console', (msg) => { if (msg.type() === 'error' && !msg.text().includes('favicon')) consoleErrors.push(msg.text().slice(0, 180)); });
  return { page, context };
}
async function login(page) {
  await page.goto(`${BASE}/login`, { waitUntil: 'domcontentloaded' });
  await page.getByRole('textbox').first().fill('e2e-admin');
  await page.getByLabel('Password', { exact: true }).fill(ADMIN_PASSWORD);
  await page.getByRole('button', { name: /sign in/i }).click();
  await page.waitForURL(`${BASE}/`, { timeout: 15000 });
  await page.waitForSelector('h1:has-text("Operations dashboard")', { timeout: 15000 });
}
async function go(page, route, heading) {
  await page.goto(`${BASE}${route}`, { waitUntil: 'domcontentloaded' });
  await page.waitForSelector(`h1:has-text("${heading}")`, { timeout: 15000 });
}
async function shot(page, name) { await page.screenshot({ path: path.join(OUT, name) }); }
function row(page, text) { return page.getByRole('row').filter({ hasText: text }); }
async function downloadOf(page, action) {
  const wait = page.waitForEvent('download', { timeout: 25000 });
  await action();
  const download = await wait;
  const stream = await download.createReadStream();
  let size = 0;
  for await (const chunk of stream) size += chunk.length;
  return { name: download.suggestedFilename(), size };
}
async function scenario(name, fn, timeoutMs = 45000) {
  const timer = new Promise((_, reject) => setTimeout(() => reject(new Error('scenario timeout')), timeoutMs));
  let page;
  try {
    const created = await newPage();
    page = created.page;
    await Promise.race([fn(page), timer]);
    results.push({ name, status: 'PASS' });
    console.log(`PASS ${name}`);
  } catch (error) {
    results.push({ name, status: 'FAIL', error: String(error).slice(0, 240) });
    console.log(`FAIL ${name} :: ${String(error).slice(0, 180)}`);
    if (page) await page.screenshot({ path: path.join(OUT, `fail-${name.replace(/[^a-z0-9]+/gi, '-').toLowerCase()}.png`) }).catch(() => {});
  } finally {
    if (page) await page.context().close().catch(() => {});
  }
}

const scenarios = [
  ['auth invalid login', async (page) => {
    await page.goto(`${BASE}/login`, { waitUntil: 'domcontentloaded' });
    await page.getByRole('textbox').first().fill('e2e-admin');
    await page.getByLabel('Password', { exact: true }).fill('WrongPassword!');
    await page.getByRole('button', { name: /sign in/i }).click();
    await page.waitForSelector('text=Invalid username or password', { timeout: 15000 });
  }],
  ['auth login dashboard', async (page) => {
    await login(page); await shot(page, '01-login-dashboard.png');
    await page.waitForSelector('text=Present today');
  }],
  ['auth logout', async (page) => {
    await login(page);
    await page.getByRole('button', { name: /e2e administrator/i }).click();
    await page.getByRole('menuitem', { name: /sign out/i }).click();
    await page.waitForURL(`${BASE}/login`, { timeout: 15000 });
  }],
  ['protected route redirect', async (page) => {
    await page.goto(`${BASE}/employees`, { waitUntil: 'domcontentloaded' });
    await page.waitForURL(`${BASE}/login`, { timeout: 15000 });
  }],
  ['employee create + assign', async (page) => {
    await login(page); await go(page, '/employees', 'Employees');
    await page.getByRole('button', { name: /add employee/i }).click();
    const dialog = page.getByRole('dialog');
    await dialog.getByLabel(/employee code/i).fill(`C-${SUF}`);
    await dialog.getByLabel(/full name/i).fill(`Case Worker ${SUF}`);
    await dialog.locator('select').nth(0).selectOption({ label: 'General' });
    await dialog.locator('select').nth(1).selectOption({ index: 1 });
    await dialog.getByRole('button', { name: /create employee/i }).click();
    await page.waitForSelector(`text=Case Worker ${SUF}`, { timeout: 20000 });
    await shot(page, '02-employees.png');
    await page.waitForSelector(`text=General`);
  }],
  ['employee edit + deactivate', async (page) => {
    await login(page); await go(page, '/employees', 'Employees');
    await page.getByPlaceholder(/name, employee code/i).fill(`Case Worker ${SUF}`);
    await page.waitForSelector(`text=Case Worker ${SUF}`, { timeout: 15000 });
    await row(page, `Case Worker ${SUF}`).getByRole('button', { name: 'Edit' }).click();
    const dialog = page.getByRole('dialog');
    await dialog.getByLabel(/full name/i).fill(`Case Worker ${SUF} Edited`);
    await dialog.getByRole('button', { name: /save changes/i }).click();
    await page.waitForSelector(`text=Case Worker ${SUF} Edited`, { timeout: 20000 });
    await row(page, `Case Worker ${SUF} Edited`).getByRole('button', { name: /deactivate/i }).click();
    const confirm = page.getByRole('dialog');
    await confirm.getByLabel(/reason/i).fill('Sprint C verification');
    await confirm.getByRole('button', { name: /^deactivate$/i }).click();
    await page.waitForSelector('text=Employee deactivated', { timeout: 15000 });
    const status = await page.evaluate(async (suf) => {
      const token = JSON.parse(localStorage.getItem('attendance.auth')).state.token;
      const list = await fetch(`/api/v1/employees?search=${encodeURIComponent(`Case Worker ${suf}`)}&page=1&pageSize=10`, { headers: { Authorization: `Bearer ${token}` } }).then((r) => r.json());
      const found = list.items.find((x) => x.empCode === `C-${suf}`);
      return found ? found.status : 'missing';
    }, SUF);
    if (status !== 'inactive') throw new Error(`employee status ${status}`);
  }],
  ['employee search pagination', async (page) => {
    await login(page); await go(page, '/employees', 'Employees');
    await page.getByPlaceholder(/name, employee code/i).fill('Seed');
    await page.waitForSelector('text=Seed Worker', { timeout: 15000 });
    await page.waitForSelector('text=Page 1 of', { timeout: 15000 });
  }],
  ['department create', async (page) => {
    await login(page); await go(page, '/departments', 'Departments');
    await page.getByRole('button', { name: /new department/i }).click();
    const dialog = page.getByRole('dialog');
    await dialog.getByLabel(/name/i).fill(`Dept ${SUF}`);
    await dialog.getByRole('button', { name: /create department/i }).click();
    await page.waitForSelector(`text=Dept ${SUF}`, { timeout: 20000 });
  }],
  ['shift create', async (page) => {
    await login(page); await go(page, '/shifts', 'Shifts');
    await page.getByRole('button', { name: /new shift/i }).click();
    const dialog = page.getByRole('dialog');
    await dialog.getByLabel(/shift name/i).fill(`Shift ${SUF}`);
    await dialog.getByRole('button', { name: /create shift/i }).click();
    await page.waitForSelector(`text=Shift ${SUF}`, { timeout: 20000 });
  }],
  ['punch policy page', async (page) => {
    await login(page); await go(page, '/punch-policies', 'Punch policies');
    await page.waitForSelector('text=How the current rules affect results');
    await page.getByRole('button', { name: /new policy/i }).click();
    await page.getByRole('dialog').getByRole('button', { name: /cancel/i }).click();
  }],
  ['holiday calendar create', async (page) => {
    await login(page); await go(page, '/holiday-calendars', 'Holiday calendars');
    await page.getByRole('button', { name: /new calendar/i }).click();
    const dialog = page.getByRole('dialog');
    await dialog.getByLabel(/calendar name/i).fill(`Calendar ${SUF}`);
    await dialog.getByRole('button', { name: /create calendar/i }).click();
    await page.waitForSelector('text=Calendar created', { timeout: 15000 });
  }],
  ['daily attendance populated', async (page) => {
    await login(page); await go(page, '/attendance', 'Attendance');
    await page.locator('input[type="date"]').first().fill('2026-02-03');
    await page.getByRole('row').filter({ hasText: 'Seed Worker' }).first().waitFor({ timeout: 15000 });
    await shot(page, '03-attendance-daily.png');
    await page.getByRole('row').filter({ hasText: 'Seed Worker' }).first().getByRole('button').first().click();
    await page.waitForSelector('text=Calculated pairs', { timeout: 15000 });
    await page.keyboard.press('Escape');
  }],
  ['monthly attendance populated', async (page) => {
    await login(page); await go(page, '/attendance', 'Attendance');
    await page.getByRole('tab', { name: 'Monthly' }).click();
    await page.locator('input[type="month"]').fill('2026-02');
    await page.getByRole('row').filter({ hasText: 'Seed Worker' }).first().waitFor({ timeout: 15000 });
    await page.waitForSelector('text=Work / overtime', { timeout: 15000 });
    await shot(page, '04-attendance-monthly.png');
    await page.getByRole('row').filter({ hasText: 'Seed Worker' }).getByRole('button').first().click();
    await page.waitForSelector('text=attendance calendar', { timeout: 15000 });
    await shot(page, '05-attendance-calendar.png');
    await page.keyboard.press('Escape');
  }],
  ['attendance department filter', async (page) => {
    await login(page); await go(page, '/attendance', 'Attendance');
    await page.locator('input[type="date"]').first().fill('2026-02-03');
    await page.locator('select').first().selectOption({ label: 'General' });
    await page.getByRole('row').filter({ hasText: 'Seed Worker' }).first().waitFor({ timeout: 15000 });
  }],
  ['quarantine mapping + repeat', async (page) => {
    await login(page); await go(page, '/attendance', 'Attendance');
    await page.getByRole('tab', { name: 'Quarantine' }).click();
    await page.waitForSelector('text=UNKNOWN-SEED', { timeout: 15000 });
    await shot(page, '06-quarantine.png');
    await page.getByRole('row').filter({ hasText: 'UNKNOWN-SEED' }).getByRole('button', { name: /map employee/i }).click();
    const dialog = page.getByRole('dialog');
    await dialog.waitFor({ timeout: 15000 });
    await dialog.locator('input').first().fill('Seed Worker');
    await dialog.getByRole('button', { name: /Seed Worker/ }).first().click();
    await shot(page, '07-quarantine-map.png');
    await dialog.getByRole('button', { name: /save mapping/i }).click();
    await page.waitForSelector('text=Event mapped', { timeout: 15000 });
    const repeat = await page.evaluate(async () => {
      const token = JSON.parse(localStorage.getItem('attendance.auth')).state.token;
      const list = await fetch('/api/v1/attendance/quarantine?page=1&pageSize=50', { headers: { Authorization: `Bearer ${token}` } }).then((r) => r.json());
      const mapped = list.items.find((x) => x.employeeCode === 'UNKNOWN-SEED');
      return mapped ? 'still-pending' : 'resolved-hidden';
    });
    if (repeat !== 'resolved-hidden') throw new Error(`quarantine row still pending: ${repeat}`);
  }],
  ['device create + tabs + redaction', async (page) => {
    await login(page); await go(page, '/devices', 'Devices');
    await page.getByRole('button', { name: /add device/i }).click();
    const dialog = page.getByRole('dialog');
    await dialog.getByLabel(/device name/i).fill(`Reader ${SUF}`);
    await dialog.getByLabel(/ip address or hostname/i).fill('127.0.0.1');
    await dialog.getByLabel(/^port$/i).fill(String(8000 + Math.floor(Math.random() * 900)));
    await dialog.getByLabel(/^username$/i).fill('admin');
    await dialog.getByLabel(/^password$/i).fill(`Hidden-${SUF}`);
    await dialog.getByRole('button', { name: /create device/i }).click();
    await page.waitForSelector(`text=Reader ${SUF}`, { timeout: 20000 });
    await shot(page, '08-devices.png');
    await page.getByRole('button', { name: /manage/i }).first().click();
    await page.waitForSelector('text=Configuration');
    const tabs = page.getByRole('tab');
    if ((await tabs.count()) < 7) throw new Error('device tabs missing');
    await page.getByRole('tab', { name: 'Credentials' }).click();
    await page.waitForSelector('text=write-only');
    await shot(page, '09-device-details.png');
    const text = await page.locator('body').innerText();
    if (text.includes(`Hidden-${SUF}`)) throw new Error('credential leaked to UI');
  }],
  ['device credential update', async (page) => {
    await login(page); await go(page, '/devices', 'Devices');
    await page.getByPlaceholder(/name, model, address/i).fill(`Reader ${SUF}`);
    await page.waitForSelector(`text=Reader ${SUF}`);
    await page.getByRole('button', { name: /manage/i }).first().click();
    await page.getByRole('tab', { name: 'Credentials' }).click();
    const username = page.getByLabel(/^username$/i);
    await username.fill('admin2');
    await page.getByRole('button', { name: /save credentials/i }).click();
    await page.waitForSelector('text=Credentials updated', { timeout: 15000 });
  }],
  ['device diagnostics failure handled', async (page) => {
    await login(page); await go(page, '/devices', 'Devices');
    await page.getByRole('button', { name: /manage/i }).first().click();
    await page.getByRole('tab', { name: 'Diagnostics' }).click();
    await page.getByRole('button', { name: /run diagnostics/i }).click();
    await page.waitForSelector('text=Connection failed', { timeout: 25000 });
  }],
  ['device sync status', async (page) => {
    await login(page); await go(page, '/devices', 'Devices');
    await page.getByRole('button', { name: /manage/i }).first().click();
    await page.getByRole('tab', { name: 'Synchronization' }).click();
    await page.waitForSelector('text=Consecutive failures', { timeout: 15000 });
  }],
  ['access-level picker assignment', async (page) => {
    await login(page); await go(page, '/access-levels', 'Access levels');
    await page.getByRole('button', { name: /new access level/i }).click();
    const editor = page.getByRole('dialog');
    await editor.getByLabel(/name/i).fill(`Level ${SUF}`);
    await editor.getByRole('button', { name: /create/i }).click();
    await page.waitForSelector(`text=Level ${SUF}`, { timeout: 20000 });
    await shot(page, '10-access-levels.png');
    await page.getByRole('button', { name: /assign employees/i }).first().click();
    const picker = page.getByRole('dialog');
    await picker.getByLabel(/search employees/i).fill('Seed Worker');
    await picker.getByRole('button', { name: /Seed Worker/ }).first().click();
    await shot(page, '11-employee-picker.png');
    await picker.getByRole('button', { name: /^assign/i }).click();
    await page.waitForSelector('text=employee(s) assigned', { timeout: 15000 });
  }],
  ['access time zones page', async (page) => {
    await login(page); await go(page, '/time-zones', 'Time zones');
    await page.waitForSelector('text=Time zones');
  }],
  ['temporary overrides page', async (page) => {
    await login(page); await go(page, '/overrides', 'Employee access overrides');
    await page.locator('select').first().selectOption({ index: 1 });
    await page.waitForSelector('text=No overrides', { timeout: 15000 });
  }],
  ['alarm acknowledge + resolve', async (page) => {
    await login(page); await go(page, '/alarms', 'Security alarms');
    await page.waitForSelector('text=Forced', { timeout: 15000 });
    await page.getByRole('button', { name: /acknowledge/i }).first().click();
    await page.waitForSelector('text=Alarm acknowledged', { timeout: 15000 });
    await page.getByRole('tab', { name: /acknowledged/i }).click();
    await page.getByRole('button', { name: /resolve/i }).first().click();
    const dialog = page.getByRole('dialog');
    await dialog.getByLabel(/investigation notes/i).fill('Sprint C synthetic alarm resolved');
    await dialog.getByRole('button', { name: /resolve alarm/i }).click();
    await page.waitForSelector('text=Alarm resolved', { timeout: 15000 });
  }],
  ['reports preview + excel + pdf', async (page) => {
    await login(page); await go(page, '/reports', 'Reports');
    await page.waitForSelector('text=Preview', { timeout: 15000 });
    await shot(page, '12-reports.png');
    const excel = await downloadOf(page, () => page.getByRole('button', { name: 'XLSX' }).first().click());
    if (!excel.name.endsWith('.xlsx') || excel.size < 1000) throw new Error(`bad xlsx ${excel.name} ${excel.size}`);
    const pdf = await downloadOf(page, () => page.getByRole('button', { name: 'PDF' }).first().click());
    if (!pdf.name.endsWith('.pdf') || pdf.size < 200) throw new Error(`bad pdf ${pdf.name} ${pdf.size}`);
    const pdfHead = await page.evaluate(async () => {
      const token = JSON.parse(localStorage.getItem('attendance.auth')).state.token;
      const response = await fetch('/api/v1/reports/daily?from=2026-02-01&to=2026-02-28&format=pdf', { headers: { Authorization: `Bearer ${token}` } });
      const buffer = await response.arrayBuffer();
      return { status: response.status, head: new TextDecoder().decode(new Uint8Array(buffer.slice(0, 5))), size: buffer.byteLength };
    });
    if (pdfHead.status !== 200 || !pdfHead.head.startsWith('%PDF')) throw new Error(`pdf content invalid ${JSON.stringify(pdfHead)}`);
  }],
  ['monthly export excel', async (page) => {
    await login(page); await go(page, '/attendance', 'Attendance');
    await page.getByRole('tab', { name: 'Monthly' }).click();
    await page.locator('input[type="month"]').fill('2026-02');
    const file = await downloadOf(page, () => page.getByRole('button', { name: 'Excel' }).click());
    if (!file.name.endsWith('.xlsx') || file.size < 1000) throw new Error(`bad monthly xlsx ${file.name} ${file.size}`);
  }],
  ['users list + create modal', async (page) => {
    await login(page); await go(page, '/users', 'Users and roles');
    await page.waitForSelector('text=e2e-admin');
    await page.getByRole('button', { name: /new user/i }).click();
    await page.getByRole('dialog').getByRole('button', { name: /cancel/i }).click();
  }],
  ['settings save', async (page) => {
    await login(page); await go(page, '/settings', 'System settings');
    await page.getByRole('button', { name: /save settings/i }).click();
    await page.waitForSelector('text=Settings saved', { timeout: 15000 });
  }],
  ['diagnostics rows', async (page) => {
    await login(page); await go(page, '/diagnostics', 'Diagnostics');
    await page.waitForSelector('text=Worker status', { timeout: 15000 });
    await shot(page, '13-diagnostics.png');
  }],
  ['license renewal download', async (page) => {
    await login(page); await go(page, '/license', 'License');
    await shot(page, '14-license.png');
    const file = await downloadOf(page, async () => {
      await page.getByRole('button', { name: /request vendor renewal/i }).click();
      const dialog = page.getByRole('dialog');
      await dialog.getByLabel(/customer name/i).fill('Sprint C Customer');
      await dialog.getByRole('button', { name: /send request/i }).click();
    });
    if (!file.name.endsWith('.json') || file.size < 20) throw new Error(`bad renewal file ${file.name} ${file.size}`);
  }],
  ['setup wizard + resume', async (page) => {
    sql("delete from app_settings where key like 'SetupWizard%'");
    await login(page); await go(page, '/setup', 'First-run setup');
    await page.waitForSelector('text=Step 1: Company', { timeout: 15000 });
    await shot(page, '15-setup.png');
    await page.getByLabel(/company name/i).waitFor({ timeout: 15000 });
    await page.getByRole('button', { name: /save & continue/i }).click();
    await page.waitForSelector('text=Step 2: Installation time zone', { timeout: 15000 });
    await page.reload({ waitUntil: 'domcontentloaded' });
    await page.waitForSelector('text=First-run setup', { timeout: 15000 });
    await page.waitForSelector('text=Step 2: Installation time zone', { timeout: 15000 });
  }],
  ['signalR negotiate', async (page) => {
    await login(page);
    const status = await page.evaluate(async () => {
      const token = JSON.parse(localStorage.getItem('attendance.auth')).state.token;
      const response = await fetch(`/ws/attendance/negotiate?negotiateVersion=1&access_token=${encodeURIComponent(token)}`, { method: 'POST' });
      return response.status;
    });
    if (status !== 200) throw new Error(`negotiate ${status}`);
  }],
  ['spa route refresh', async (page) => {
    await login(page);
    for (const [route, heading] of [['/employees', 'Employees'], ['/attendance', 'Attendance'], ['/reports', 'Reports'], ['/diagnostics', 'Diagnostics']]) {
      await page.goto(`${BASE}${route}`, { waitUntil: 'domcontentloaded' });
      await page.reload({ waitUntil: 'domcontentloaded' });
      await page.waitForSelector(`h1:has-text("${heading}")`, { timeout: 15000 });
    }
  }],
  ['responsive layouts', async (page) => {
    await login(page);
    for (const viewport of [{ width: 1440, height: 900 }, { width: 1280, height: 800 }, { width: 768, height: 1024 }, { width: 390, height: 844 }]) {
      await page.setViewportSize(viewport);
      for (const [route, heading] of [['/', 'Operations dashboard'], ['/employees', 'Employees'], ['/attendance', 'Attendance'], ['/devices', 'Devices'], ['/reports', 'Reports']]) {
        await page.goto(`${BASE}${route}`, { waitUntil: 'domcontentloaded' });
        await page.waitForSelector(`h1:has-text("${heading}")`, { timeout: 15000 });
        const overflow = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
        if (overflow > 4) throw new Error(`horizontal overflow ${overflow}px at ${viewport.width}px on ${route}`);
      }
      if (viewport.width === 390) await shot(page, '16-mobile-dashboard.png');
    }
  }],
  ['offline assets only', async () => {
    const context = await browser.newContext({ viewport: { width: 1280, height: 800 } });
    const external = [];
    await context.route('**/*', (route) => {
      const url = route.request().url();
      if (url.startsWith(BASE) || url.startsWith('data:')) return route.continue();
      external.push(url);
      return route.abort();
    });
    const page = await context.newPage();
    await page.goto(`${BASE}/login`, { waitUntil: 'load' });
    await page.waitForSelector('text=Sign in to continue', { timeout: 15000 });
    await page.getByRole('textbox').first().fill('e2e-admin');
    await page.getByLabel('Password', { exact: true }).fill(ADMIN_PASSWORD);
    await page.getByRole('button', { name: /sign in/i }).click();
    await page.waitForURL(`${BASE}/`, { timeout: 15000 });
    await page.waitForSelector('text=Operations dashboard', { timeout: 15000 });
    if (external.length > 0) throw new Error(`external requests: ${external.slice(0, 3).join(',')}`);
    await context.close();
  }]
];

const selected = process.env.E2E_ONLY ? scenarios.filter(([name]) => name.includes(process.env.E2E_ONLY)) : scenarios;
for (const [name, fn] of selected) await scenario(name, fn);
await writeFile(path.resolve(process.cwd(), '..', 'docs', 'e2e-results.json'), JSON.stringify(redact({ base: BASE, ranAt: new Date().toISOString(), results, consoleErrors }), null, 2));
await browser.close();
const passed = results.filter((r) => r.status === 'PASS').length;
console.log(`SUMMARY ${passed}/${results.length} passed; console errors ${consoleErrors.length}`);
