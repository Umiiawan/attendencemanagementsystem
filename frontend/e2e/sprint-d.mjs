import { chromium } from 'playwright-core';
import { execFileSync, spawn } from 'node:child_process';
import { mkdir, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { redact } from './redact.mjs';
import { ADMIN_PASSWORD } from './test-env.mjs';

const BASE = process.env.E2E_BASE ?? 'http://127.0.0.1:5094';
const DB = process.env.E2E_DB ?? 'attendance_sprint_d_test';
const ADMIN = { user: 'e2e-admin', password: ADMIN_PASSWORD };
const OUT = path.resolve(process.cwd(), '..', 'docs', 'screenshots');
const SUF = Date.now().toString().slice(-5);
const TODAY = new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Karachi', year: 'numeric', month: '2-digit', day: '2-digit' }).format(new Date());
const results = [];
const consoleErrors = [];
await mkdir(OUT, { recursive: true });
const browser = await chromium.launch({ channel: 'chrome', headless: true });

function sql(statement) {
  return execFileSync('psql', ['-d', DB, '-v', 'ON_ERROR_STOP=1', '-tAc', statement], { encoding: 'utf8' }).trim();
}
function sqlFile(statements) {
  return execFileSync('psql', ['-d', DB, '-v', 'ON_ERROR_STOP=1', '-tA', '-f', '-'], { input: statements, encoding: 'utf8' }).trim();
}
function sleep(ms) { return new Promise((resolve) => setTimeout(resolve, ms)); }
async function waitApi() {
  for (let index = 0; index < 90; index++) {
    try { const response = await fetch(`${BASE}/health`); if (response.ok) return; } catch { /* not up yet */ }
    await sleep(500);
  }
  throw new Error('API did not become healthy after restart');
}
function restartApi() {
  try {
    const pids = execFileSync('sh', ['-c', "lsof -t -iTCP:5094 -sTCP:LISTEN || true"], { encoding: 'utf8' }).trim();
    if (pids) execFileSync('sh', ['-c', `kill ${pids.split(/\s+/).join(' ')} || true`]);
  } catch { /* already stopped */ }
  const child = spawn('/tmp/attendance-sprint-d/start-api.sh', [], { detached: true, stdio: 'ignore' });
  child.unref();
}

async function newPage(viewport = { width: 1440, height: 900 }) {
  const context = await browser.newContext({ viewport, acceptDownloads: true });
  const page = await context.newPage();
  page.on('pageerror', (error) => consoleErrors.push(String(error).slice(0, 180)));
  page.on('console', (msg) => { if (msg.type() === 'error' && !msg.text().includes('favicon') && !msg.text().includes('Failed to load resource')) consoleErrors.push(msg.text().slice(0, 180)); });
  return { page, context };
}
async function login(page, account = ADMIN) {
  await page.goto(`${BASE}/login`, { waitUntil: 'domcontentloaded' });
  await page.getByRole('textbox').first().fill(account.user);
  await page.getByLabel('Password', { exact: true }).fill(account.password);
  await page.getByRole('button', { name: /sign in/i }).click();
  await page.waitForURL(`${BASE}/`, { timeout: 20000 });
  await page.waitForSelector('h1:has-text("Operations dashboard")', { timeout: 20000 });
}
async function go(page, route, heading) {
  await page.goto(`${BASE}${route}`, { waitUntil: 'domcontentloaded' });
  await page.waitForSelector(`h1:has-text("${heading}")`, { timeout: 20000 });
}

async function loginExpired(page) {
  await page.goto(`${BASE}/login`, { waitUntil: 'domcontentloaded' });
  await page.getByRole('textbox').first().fill(ADMIN.user);
  await page.getByLabel('Password', { exact: true }).fill(ADMIN.password);
  await page.getByRole('button', { name: /sign in/i }).click();
  await page.waitForURL(`${BASE}/renew`, { timeout: 20000 });
  await page.waitForSelector('h1:has-text("Subscription Expired")', { timeout: 20000 });
}
async function shot(page, name) { await page.screenshot({ path: path.join(OUT, name) }); }
function row(page, text) { return page.getByRole('row').filter({ hasText: text }); }
async function token(page) {
  return page.evaluate(() => JSON.parse(localStorage.getItem('attendance.auth')).state.token);
}
async function api(page, route, init = {}) {
  return page.evaluate(async ({ route, init, auth }) => {
    const response = await fetch(`/api/v1${route}`, { ...init, headers: { Authorization: `Bearer ${auth}`, 'Content-Type': 'application/json', ...(init.headers ?? {}) } });
    const text = await response.text();
    return { status: response.status, body: text.slice(0, 800) };
  }, { route, init, auth: await token(page) });
}
async function scenario(name, fn, timeoutMs = 90000) {
  const timer = new Promise((_, reject) => setTimeout(() => reject(new Error('scenario timeout')), timeoutMs));
  let page;
  try {
    const created = await newPage();
    page = created.page;
    await Promise.race([fn(page), timer]);
    results.push({ name, status: 'PASS' });
    console.log(`PASS ${name}`);
  } catch (error) {
    results.push({ name, status: 'FAIL', error: String(error).slice(0, 400) });
    console.log(`FAIL ${name} :: ${String(error).slice(0, 300)}`);
    if (page) await page.screenshot({ path: path.join(OUT, `fail-${name.replace(/[^a-z0-9]+/gi, '-').toLowerCase()}.png`) }).catch(() => {});
  } finally {
    if (page) await page.context().close().catch(() => {});
  }
}

const scenarios = [
  ['setup wizard full nine-step workflow', async (page) => {
    // Start from a clean wizard cursor so this scenario is independent of earlier runs.
    sql("delete from app_settings where key like 'SetupWizard%'");
    await login(page);
    const progressPosts = [];
    page.on('request', (request) => { if (request.url().includes('/setup/progress')) progressPosts.push(request.method()); });
    await go(page, '/setup', 'First-run setup');
    await page.waitForSelector('text=Step 1: Company', { timeout: 20000 });
    await shot(page, '17-setup-sprint-d.png');

    // Validation: an empty company name must be rejected without advancing.
    await page.getByLabel(/company name/i).fill('');
    await page.getByRole('button', { name: /save & continue/i }).click();
    await page.waitForSelector('text=Company name is required.', { timeout: 10000 });
    await page.waitForSelector('text=Step 1: Company');
    if (progressPosts.length !== 0) throw new Error('progress persisted before validation passed');

    await page.getByLabel(/company name/i).fill('Sprint D Demo Company');
    await page.getByRole('button', { name: /save & continue/i }).click();
    await page.waitForSelector('text=Step 2: Installation time zone', { timeout: 20000 });

    // Back and forward preserve the step machine.
    await page.getByRole('button', { name: /^back$/i }).click();
    await page.waitForSelector('text=Step 1: Company');
    await page.getByRole('button', { name: /save & continue/i }).click();
    await page.waitForSelector('text=Step 2: Installation time zone', { timeout: 20000 });

    await page.getByLabel(/installation time zone/i).fill('');
    await page.getByRole('button', { name: /save & continue/i }).click();
    await page.waitForSelector('text=Installation time zone is required.', { timeout: 10000 });
    await page.getByLabel(/installation time zone/i).fill('Asia/Karachi');
    await page.getByRole('button', { name: /save & continue/i }).click();
    await page.waitForSelector('text=Step 3: Licence', { timeout: 20000 });
    if (progressPosts.length < 3) throw new Error(`expected persisted progress posts, saw ${progressPosts.length}`);

    // Resume after a browser refresh.
    await page.reload({ waitUntil: 'domcontentloaded' });
    await page.waitForSelector('text=Step 3: Licence', { timeout: 20000 });

    // Licence activation or the permitted skip: an active test licence is present.
    await page.getByRole('button', { name: /save & continue/i }).click();
    await page.waitForSelector('text=Step 4: Department', { timeout: 20000 });

    // Duplicate submission prevention: a double click must create one department.
    const dept = `Sprint D Ops ${SUF}`;
    await page.getByLabel(/first department/i).fill(dept);
    await page.getByRole('button', { name: /save & continue/i }).dblclick();
    await page.waitForSelector('text=Step 5: Shift', { timeout: 20000 });
    const deptCount = Number(sql(`select count(*) from departments where name='${dept}'`));
    if (deptCount !== 1) throw new Error(`department created ${deptCount} times`);

    await page.getByLabel(/shift name/i).fill(`Sprint D Shift ${SUF}`);
    await page.getByRole('button', { name: /save & continue/i }).click();
    await page.waitForSelector('text=Step 6: Punch policy', { timeout: 20000 });

    // Resume after an API restart, with the browser tab left open.
    restartApi();
    await waitApi();
    await page.reload({ waitUntil: 'domcontentloaded' });
    await page.waitForSelector('text=Step 6: Punch policy', { timeout: 25000 });
    await page.getByRole('button', { name: /save & continue/i }).click();
    await page.waitForSelector('text=Step 7: Employee', { timeout: 20000 });

    await page.getByLabel(/employee code/i).fill(`W-${SUF}`);
    await page.getByLabel(/full name/i).fill(`Wizard Worker ${SUF}`);
    await page.getByRole('button', { name: /save & continue/i }).click();
    await page.waitForSelector('text=Step 8: Device', { timeout: 20000 });

    const deviceName = `Sprint D Reader ${SUF}`;
    await page.getByLabel('Device name', { exact: true }).fill(deviceName);
    await page.getByLabel(/ip address/i).fill('127.0.0.1');
    await shot(page, '18-setup-device.png');
    await page.getByRole('button', { name: /save & continue/i }).click();
    await page.waitForSelector('text=Step 9: Finish', { timeout: 25000 });

    await page.getByRole('button', { name: /complete setup/i }).click();
    await page.waitForURL(`${BASE}/`, { timeout: 20000 });
    await page.waitForSelector('h1:has-text("Operations dashboard")', { timeout: 20000 });

    const state = JSON.parse((await api(page, '/setup/state')).body);
    if (!state.completedAt) throw new Error('setup completion was not persisted');
    if (state.currentStep !== 'finish') throw new Error(`current step ${state.currentStep}`);
    if (Number(sql(`select count(*) from app_settings where key='SetupWizardCompletedAt'`)) !== 1) throw new Error('completion setting missing');
    if (Number(sql(`select count(*) from employees where emp_code='W-${SUF}'`)) !== 1) throw new Error('wizard employee missing');
    if (Number(sql(`select count(*) from devices where name='${deviceName}'`)) !== 1) throw new Error('wizard device missing');
    await shot(page, '19-dashboard-after-setup.png');
  }],

  ['employee deactivation + PostgreSQL state', async (page) => {
    await login(page); await go(page, '/employees', 'Employees');
    await page.getByRole('button', { name: /add employee/i }).click();
    const dialog = page.getByRole('dialog');
    await dialog.getByLabel(/employee code/i).fill(`C-${SUF}`);
    await dialog.getByLabel(/full name/i).fill(`Case Worker ${SUF}`);
    await dialog.locator('select').nth(0).selectOption({ label: 'General' });
    await dialog.locator('select').nth(1).selectOption({ index: 1 });
    await dialog.getByRole('button', { name: /create employee/i }).click();
    await page.waitForSelector(`text=Case Worker ${SUF}`, { timeout: 20000 });

    await page.getByPlaceholder(/name, employee code/i).fill(`Case Worker ${SUF}`);
    await page.waitForSelector(`text=Case Worker ${SUF}`, { timeout: 15000 });
    await row(page, `Case Worker ${SUF}`).getByRole('button', { name: /deactivate/i }).click();
    const confirm = page.getByRole('dialog');
    await confirm.getByLabel(/reason/i).fill('Sprint D verification');
    await confirm.getByRole('button', { name: /^deactivate$/i }).click();
    await page.waitForSelector('text=Employee deactivated', { timeout: 15000 });

    const status = await page.evaluate(async (suf) => {
      const token = JSON.parse(localStorage.getItem('attendance.auth')).state.token;
      const list = await fetch(`/api/v1/employees?search=${encodeURIComponent(`Case Worker ${suf}`)}&page=1&pageSize=10`, { headers: { Authorization: `Bearer ${token}` } }).then((response) => response.json());
      const found = list.items.find((item) => item.empCode === `C-${suf}`);
      return found ? found.status : 'missing';
    }, SUF);
    if (status !== 'inactive') throw new Error(`employee API status ${status}`);
    const stored = sql(`select status from employees where emp_code='C-${SUF}'`);
    if (stored !== 'inactive') throw new Error(`PostgreSQL employee status ${stored}`);
  }],

  ['device editing preserves credentials', async (page) => {
    await login(page); await go(page, '/devices', 'Devices');
    const deviceName = `Edit Reader ${SUF}`;
    const port = 18000 + (Number(SUF.slice(-2)) % 50);
    const ip = '127.0.0.1';
    await page.getByRole('button', { name: /add device/i }).click();
    let dialog = page.getByRole('dialog');
    await dialog.getByLabel('Device name', { exact: true }).fill(deviceName);
    await dialog.getByLabel(/ip address/i).fill(ip);
    await dialog.getByLabel(/^port$/i).fill(String(port));
    await dialog.getByLabel(/^username$/i).fill('synthetic-device-user');
    await dialog.getByLabel(/^password$/i).fill('Synthetic-Device-Pass-42!');
    await dialog.getByRole('button', { name: /create device/i }).click();
    await page.waitForSelector(`text=${deviceName}`, { timeout: 20000 });

    const deviceId = sql(`select id from devices where name='${deviceName}'`);
    if (!deviceId) throw new Error('device was not created in PostgreSQL');
    const cipherBefore = sql(`select credentials_encrypted from devices where id='${deviceId}'`);
    if (!cipherBefore) throw new Error('device credentials were not encrypted');

    const search = page.getByPlaceholder(/name, model, address/i);
    await search.fill(deviceName);
    const card = page.getByRole('heading', { name: deviceName, exact: true }).locator('xpath=ancestor::div[contains(@class,"rounded-2xl")][1]');
    await card.getByRole('button', { name: 'Edit' }).click();
    dialog = page.getByRole('dialog');
    // Current values must be loaded into the form.
    if ((await dialog.getByLabel('Device name', { exact: true }).inputValue()) !== deviceName) throw new Error('edit form did not load the name');
    if ((await dialog.getByLabel(/ip address/i).inputValue()) !== ip) throw new Error('edit form did not load the address');
    if ((await dialog.getByLabel(/^username$/i).inputValue()) !== '') throw new Error('credentials were prefilled into the edit form');

    const updatedName = `${deviceName} v2`;
    await dialog.getByLabel('Device name', { exact: true }).fill(updatedName);
    await dialog.getByLabel(/^model$/i).fill('DS-2CD2143G2');
    await dialog.getByLabel(/serial number/i).fill(`SN-${SUF}`);
    await dialog.getByLabel(/ip address/i).fill('127.0.0.2');
    await dialog.getByLabel(/^port$/i).fill('18080');
    await dialog.locator('select').nth(1).selectOption('https');
    await dialog.getByLabel(/device time zone/i).fill('Europe/London');
    await dialog.getByLabel(/timeout \(sec\)/i).fill('12');
    await dialog.getByLabel(/sync interval \(sec\)/i).fill('45');
    const putRequest = page.waitForRequest((request) => request.url().includes(`/devices/${deviceId}`) && request.method() === 'PUT', { timeout: 15000 });
    await dialog.getByRole('button', { name: /save changes/i }).click();
    await putRequest;
    await page.waitForSelector('text=Device updated', { timeout: 15000 });

    const updated = sql(`select name, model, serial_number, ip_address, port, protocol, time_zone, timeout_seconds, sync_interval_seconds, is_enabled from devices where id='${deviceId}'`);
    if (!updated.includes(updatedName) || !updated.includes('DS-2CD2143G2') || !updated.includes('SN-' + SUF)) throw new Error(`configuration not persisted: ${updated}`);
    if (!updated.includes('127.0.0.2') || !updated.includes('18080') || !updated.includes('https') || !updated.includes('Europe/London')) throw new Error(`network fields not persisted: ${updated}`);
    const cipherAfter = sql(`select credentials_encrypted from devices where id='${deviceId}'`);
    if (cipherAfter !== cipherBefore) throw new Error('credentials changed during a configuration-only update');
    const plaintextResponse = (await api(page, `/devices/${deviceId}`)).body;
    if (plaintextResponse.includes('Synthetic-Device-Pass-42!')) throw new Error('credentials leaked in API response');

    // Refresh must show the updated configuration in the drawer.
    await page.reload({ waitUntil: 'domcontentloaded' });
    await page.waitForSelector('h1:has-text("Devices")', { timeout: 20000 });
    await page.getByPlaceholder(/name, model, address/i).fill(updatedName);
    const updatedCard = page.getByRole('heading', { name: updatedName, exact: true }).locator('xpath=ancestor::div[contains(@class,"rounded-2xl")][1]');
    await updatedCard.getByRole('button', { name: 'Manage' }).click();
    const drawer = page.getByRole('dialog');
    await drawer.waitFor({ timeout: 10000 });
    await page.waitForSelector('text=127.0.0.2:18080', { timeout: 10000 });
    await shot(page, '20-device-edit.png');
    await drawer.getByRole('button', { name: /edit device/i }).click();
    const editDialog = page.getByRole('dialog');
    if ((await editDialog.getByLabel('Device name', { exact: true }).inputValue()) !== updatedName) throw new Error('drawer edit did not load current values');

    // Disabled status is editable and persists.
    await editDialog.getByLabel(/device enabled/i).uncheck();
    await editDialog.getByRole('button', { name: /save changes/i }).click();
    await page.waitForSelector('text=Device updated', { timeout: 15000 });
    if (sql(`select is_enabled from devices where id='${deviceId}'`) !== 'f') throw new Error('disabled status was not persisted');
  }],

  ['dashboard aggregation beyond 100 rows', async (page) => {
    const today = TODAY;
    sqlFile(`
      delete from attendance_summaries where employee_id in (select id from employees where emp_code like 'DASH-%');
      delete from employees where emp_code like 'DASH-%';
      create temporary table dash_seed as select gen_random_uuid() as id, generate_series(1,150) as g;
      insert into employees (id, emp_code, full_name, department_id, status, created_at)
        select id, 'DASH-${SUF}-' || lpad(g::text,3,'0'), 'Dashboard Seed ' || g, (select id from departments order by name limit 1), 'active', now() from dash_seed;
      insert into attendance_summaries (id, employee_id, date, status, late_minutes, early_out_minutes, computed_at)
        select gen_random_uuid(), id, '${today}',
          case when g % 5 = 1 then 'absent' when g % 5 = 2 then 'late' when g % 5 = 4 then 'incomplete' when g % 5 = 0 then 'half_day' else 'present' end,
          case when g % 5 = 2 then 12 else 0 end,
          case when g % 5 = 0 then 20 else 0 end,
          now()
        from dash_seed;
    `);
    await login(page);
    await page.reload({ waitUntil: 'domcontentloaded' });
    await page.waitForSelector('text=Present today', { timeout: 20000 });
    await page.waitForFunction(() => {
      const label = [...document.querySelectorAll('p')].find((item) => item.textContent?.trim() === 'Present today');
      return label?.nextElementSibling?.textContent?.trim() === '90';
    }, { timeout: 20000 });
    const presentValue = await page.locator('p:has-text("Present today")').locator('xpath=following-sibling::p[1]').textContent();
    if (presentValue?.trim() !== '90') throw new Error(`present KPI ${presentValue}`);
    const dashboard = JSON.parse((await api(page, `/attendance/dashboard?from=${today}&to=${today}`)).body);
    if (dashboard.days[0].total !== 150 || dashboard.days[0].present !== 90 || dashboard.days[0].absent !== 30 || dashboard.days[0].incomplete !== 30) {
      throw new Error(`aggregate ${JSON.stringify(dashboard.days[0])}`);
    }
    await shot(page, '21-dashboard-aggregation.png');
  }],

  ['role restrictions for non-admin users', async (page) => {
    await login(page, { user: 'e2e-hr', password: ADMIN.password });
    const nav = await page.getByRole('navigation', { name: /main navigation/i }).textContent();
    if (nav?.includes('Devices')) throw new Error('HR can see the Devices navigation item');
    await page.goto(`${BASE}/devices`, { waitUntil: 'domcontentloaded' });
    await page.waitForSelector('h1:has-text("Operations dashboard")', { timeout: 15000 });
    const deviceCreate = await api(page, '/devices', { method: 'POST', body: JSON.stringify({ name: 'HR Forbidden', brand: 'hikvision', ipAddress: '192.0.2.222', port: 80, protocol: 'http', timeoutSeconds: 5, syncIntervalSeconds: 30, isEnabled: true }) });
    if (deviceCreate.status !== 403) throw new Error(`HR device create ${deviceCreate.status}`);
    const settingsPut = await api(page, '/settings', { method: 'PUT', body: JSON.stringify({ companyName: 'Forbidden', timeZone: 'Asia/Karachi', dailyFinalizationCron: '15 0 * * *', finalizationCatchUpDays: 3, licenseWarningDays: 15, backupCron: '0 23 * * *', backupDirectory: 'backups', backupRetentionDays: 30, deviceSyncIntervalSeconds: 30, initialPunchLookbackHours: 24 }) });
    if (settingsPut.status !== 403) throw new Error(`HR settings write ${settingsPut.status}`);

    await page.getByRole('button', { name: /e2e hr/i }).click();
    await page.getByRole('menuitem', { name: /sign out/i }).click();
    await page.waitForURL(`${BASE}/login`, { timeout: 15000 });

    await login(page, { user: 'e2e-guard', password: ADMIN.password });
    const guardNav = await page.getByRole('navigation', { name: /main navigation/i }).textContent();
    if (guardNav?.includes('Employees')) throw new Error('Guard can see the Employees navigation item');
    await page.goto(`${BASE}/employees`, { waitUntil: 'domcontentloaded' });
    await page.waitForSelector('h1:has-text("Operations dashboard")', { timeout: 15000 });
    await go(page, '/devices', 'Devices');
    const addVisible = await page.getByRole('button', { name: /add device/i }).count();
    if (addVisible !== 0) throw new Error('Guard can see Add device');
    const guardCreate = await api(page, '/devices', { method: 'POST', body: JSON.stringify({ name: 'Guard Forbidden', brand: 'hikvision', ipAddress: '192.0.2.223', port: 80, protocol: 'http', timeoutSeconds: 5, syncIntervalSeconds: 30, isEnabled: true }) });
    if (guardCreate.status !== 403) throw new Error(`Guard device create ${guardCreate.status}`);
    const setupWrite = await api(page, '/setup/progress', { method: 'POST', body: JSON.stringify({ step: 'company', completed: false }) });
    if (setupWrite.status !== 403) throw new Error(`Guard setup write ${setupWrite.status}`);
  }],

  ['SignalR authenticated connection and reconnection', async (page) => {
    await login(page);
    const realtime = page.locator('p:has-text("Realtime")').locator('xpath=following-sibling::p[1]');
    await page.waitForFunction(() => {
      const label = [...document.querySelectorAll('p')].find((item) => item.textContent?.trim() === 'Realtime');
      return label?.parentElement?.querySelector('p:nth-of-type(2)')?.textContent?.trim() === 'Live';
    }, { timeout: 30000 });
    if ((await realtime.textContent())?.trim() !== 'Live') throw new Error('attendance hub never reported Live');

    restartApi();
    await page.waitForFunction(() => {
      const label = [...document.querySelectorAll('p')].find((item) => item.textContent?.trim() === 'Realtime');
      const state = label?.parentElement?.querySelector('p:nth-of-type(2)')?.textContent?.trim();
      return state === 'Reconnecting' || state === 'Offline';
    }, { timeout: 30000 });
    await waitApi();
    await page.waitForFunction(() => {
      const label = [...document.querySelectorAll('p')].find((item) => item.textContent?.trim() === 'Realtime');
      return label?.parentElement?.querySelector('p:nth-of-type(2)')?.textContent?.trim() === 'Live';
    }, { timeout: 45000 });
    if ((await realtime.textContent())?.trim() !== 'Live') throw new Error('hub did not reconnect to Live');
  }],

  ['rsa-only expiry restricted mode', async (page) => {
    // Preserve the original signed-license-only coverage: no owner subscription exists.
    sql("delete from subscriptions");
    sql(`update licenses set expires_at = now() - interval '10 days', grace_days = 0 where status='active'`);
    await loginExpired(page);
    const status = JSON.parse((await api(page, '/license/status')).body);
    if (status.status !== 'Expired' || status.isReadOnly !== true) throw new Error(`rsa licence status ${JSON.stringify(status)}`);
    if (status.hasSubscription !== false) throw new Error('rsa-only status unexpectedly reports a subscription');

    const reports = await api(page, '/reports/daily/preview?from=2026-12-01&to=2026-12-07');
    if (reports.status !== 200) throw new Error(`rsa report preview ${reports.status}`);
    const dashboard = await api(page, '/attendance/dashboard?from=2026-12-01&to=2026-12-07');
    if (dashboard.status !== 200) throw new Error(`rsa dashboard ${dashboard.status}`);
    const renewal = await api(page, '/license/renewal-request', { method: 'POST', body: JSON.stringify({ customerName: 'Sprint D RSA Customer', notes: 'RSA-only restricted-mode verification' }) });
    if (renewal.status !== 201) throw new Error(`rsa renewal request ${renewal.status}`);
    const employeeWrite = await api(page, '/employees', { method: 'POST', body: JSON.stringify({ empCode: `R-${SUF}`, fullName: 'Forbidden RSA Write' }) });
    if (employeeWrite.status !== 402) throw new Error(`rsa restricted employee write ${employeeWrite.status}`);

    const deviceId = sql(`select id from devices limit 1`);
    const doorsBefore = sql(`select coalesce(string_agg(id::text || ':' || coalesce(status,''), ',' order by id), '') from doors`);
    const unlock = await api(page, `/devices/${deviceId}/unlock`, { method: 'POST', body: JSON.stringify({ doorIndex: 1, seconds: 5, confirm: true, reason: 'restricted rsa test' }) });
    if (unlock.status !== 402) throw new Error(`rsa restricted unlock ${unlock.status}`);
    if (Number(sql(`select count(*) from audit_logs where action='device.unlock'`)) !== 0) throw new Error('a door unlock audit row was written during RSA restriction');
    const doorsAfter = sql(`select coalesce(string_agg(id::text || ':' || coalesce(status,''), ',' order by id), '') from doors`);
    if (doorsBefore !== doorsAfter) throw new Error('door state changed while the RSA licence was restricted');
    await go(page, '/reports', 'Reports');
    await shot(page, '22-licence-restricted.png');

    sql(`update licenses set expires_at = now() + interval '6 months', grace_days = 7 where status='active'`);
  }],

  ['owner subscription expiry restricted mode', async (page) => {
    // Both sources are expired; the subscription has equal expiry and is the effective source.
    sql(`update licenses set expires_at = now() - interval '10 days', grace_days = 0 where status='active'`);
    sql(`insert into subscriptions (id, activated_at, expires_at, last_renewed_at, renewal_count, updated_at)
         values (1, now() - interval '6 months', now() - interval '10 days', now() - interval '6 months', 0, now())
         on conflict (id) do update set expires_at = excluded.expires_at, updated_at = now()`);
    await loginExpired(page);
    const status = JSON.parse((await api(page, '/license/status')).body);
    if (status.status !== 'Expired' || status.isReadOnly !== true) throw new Error(`subscription status ${JSON.stringify(status)}`);
    if (status.hasSubscription !== true) throw new Error('owner subscription was not the effective licence source');

    const reports = await api(page, '/reports/daily/preview?from=2026-12-01&to=2026-12-07');
    if (reports.status !== 200) throw new Error(`subscription report preview ${reports.status}`);
    const employeeWrite = await api(page, '/employees', { method: 'POST', body: JSON.stringify({ empCode: `S-${SUF}`, fullName: 'Forbidden Subscription Write' }) });
    if (employeeWrite.status !== 402) throw new Error(`subscription restricted employee write ${employeeWrite.status}`);
    const deviceWrite = await api(page, '/devices', { method: 'POST', body: JSON.stringify({ name: 'Restricted', brand: 'hikvision', ipAddress: '192.0.2.241', port: 80, protocol: 'http', timeoutSeconds: 5, syncIntervalSeconds: 30, isEnabled: true }) });
    if (deviceWrite.status !== 402) throw new Error(`subscription restricted device create ${deviceWrite.status}`);
    if (Number(sql(`select count(*) from audit_logs where action='device.unlock'`)) !== 0) throw new Error('a door unlock audit row was written during subscription restriction');
    await go(page, '/reports', 'Reports');
    await shot(page, '23-subscription-restricted.png');

    sql(`update subscriptions set expires_at = now() + interval '6 months', updated_at = now() where id=1`);
    sql(`update licenses set expires_at = now() + interval '6 months', grace_days = 7 where status='active'`);
  }]
];

const selected = process.env.E2E_ONLY ? scenarios.filter(([name]) => name.includes(process.env.E2E_ONLY)) : scenarios;
for (const [name, fn] of selected) await scenario(name, fn);

await browser.close();
const summary = {
  base: BASE,
  database: DB,
  ranAt: new Date().toISOString(),
  counts: { total: results.length, pass: results.filter((item) => item.status === 'PASS').length, fail: results.filter((item) => item.status === 'FAIL').length, blocked: 0, notRun: 0 },
  results,
  consoleErrors
};
await writeFile(path.resolve(process.cwd(), '..', 'docs', 'e2e-results-sprint-d.json'), JSON.stringify(redact(summary), null, 2));
console.log(JSON.stringify(summary.counts));
process.exit(summary.counts.fail === 0 ? 0 : 1);
