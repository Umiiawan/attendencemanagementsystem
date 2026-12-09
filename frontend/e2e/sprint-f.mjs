import { chromium } from 'playwright-core';
import { execFileSync, spawn } from 'node:child_process';
import { mkdir, readFile, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { redact } from './redact.mjs';
import assert from 'node:assert/strict';
import { randomBytes } from 'node:crypto';

const BASE = process.env.E2E_BASE ?? 'http://127.0.0.1:5096';
const DB = 'attendance_sprint_f_test';
const CONN = `Host=localhost;Port=5432;Database=${DB};Username=macbookpro`;
// Test-only credential, supplied by the operator. It is never stored in this repository or any shipment.
// The hash file at /tmp/sprint-f/owner-credential.hash must correspond to this value.
const CREDENTIAL = process.env.E2E_OWNER_CREDENTIAL;
const ADMIN_PASSWORD = process.env.E2E_ADMIN_PASSWORD ?? (`SprintF-${randomBytes(18).toString('base64url')}!aA1`);
if (!CREDENTIAL) throw new Error('Set E2E_OWNER_CREDENTIAL to the test-only owner credential before running this suite.');
const HWID = 'f0f1f2f3f4f5f6f7f8f9fafbfcfdfefff0f1f2f3f4f5f6f7f8f9fafbfcfdfeff';
const API_LOG = '/tmp/sprint-f/api.log';
const START_API = '/tmp/sprint-f/start-api.sh';
const DOTNET = '/tmp/dotnet-sdk/dotnet';
const OUT = path.resolve(process.cwd(), '..', 'docs', 'screenshots');
const ROOT = path.resolve(process.cwd(), '..');
const results = [];
const checks = [];
const consoleErrors = [];
await mkdir(OUT, { recursive: true });

const browser = await chromium.launch({ channel: 'chrome', headless: true });

function pass(name) { checks.push({ name, status: 'PASS' }); console.log(`  PASS ${name}`); }
function fail(name, error) { checks.push({ name, status: 'FAIL', error: String(error).slice(0, 500) }); console.log(`  FAIL ${name} :: ${String(error).slice(0, 300)}`); throw error; }
async function step(name, fn) {
  try { await fn(); pass(name); }
  catch (error) { fail(name, error); }
}
function sql(statement) {
  return execFileSync('psql', ['-d', DB, '-v', 'ON_ERROR_STOP=1', '-tAc', statement], { encoding: 'utf8' }).trim();
}
function sqlJson(statement) {
  const text = sql(statement);
  return text ? JSON.parse(text) : null;
}
function sleep(ms) { return new Promise((resolve) => setTimeout(resolve, ms)); }
async function waitApi() {
  for (let index = 0; index < 120; index++) {
    try { const response = await fetch(`${BASE}/health`); if (response.ok) return; } catch { /* starting */ }
    await sleep(500);
  }
  throw new Error('API did not become healthy');
}
function stopApi() {
  try {
    const pids = execFileSync('sh', ['-c', 'lsof -t -iTCP:5096 -sTCP:LISTEN || true'], { encoding: 'utf8' }).trim();
    if (pids) execFileSync('sh', ['-c', `kill ${pids.split(/\s+/).join(' ')} || true`]);
  } catch { /* already stopped */ }
  execFileSync('sh', ['-c', 'for i in $(seq 1 30); do lsof -t -iTCP:5096 -sTCP:LISTEN >/dev/null 2>&1 || exit 0; sleep 0.5; done']);
}
function startApi() {
  const child = spawn(START_API, [], { detached: true, stdio: 'ignore' });
  child.unref();
}
function migrateDb() {
  execFileSync(DOTNET, ['run', '-c', 'Release', '--no-build', '--project', path.join(ROOT, 'tools/AttendanceSystem.Setup'), '--', 'migrate'], {
    cwd: ROOT,
    encoding: 'utf8',
    env: { ...process.env, DOTNET_ROOT: '/tmp/dotnet-sdk', PATH: `/tmp/dotnet-sdk:${process.env.PATH}`, DOTNET_CLI_HOME: '/tmp/dotnet-home', DOTNET_NOLOGO: '1', ConnectionStrings__Default: CONN }
  });
}
function resetDatabase() {
  stopApi();
  execFileSync('psql', ['-d', 'postgres', '-c', `DROP DATABASE IF EXISTS ${DB} WITH (FORCE)`]);
  execFileSync('psql', ['-d', 'postgres', '-c', `CREATE DATABASE ${DB}`]);
  migrateDb();
  startApi();
}
async function newPage(viewport = { width: 1440, height: 900 }) {
  const context = await browser.newContext({ viewport, acceptDownloads: true });
  const page = await context.newPage();
  page.on('pageerror', (error) => consoleErrors.push(String(error).slice(0, 200)));
  page.on('console', (msg) => { if (msg.type() === 'error' && !msg.text().includes('favicon') && !msg.text().includes('Failed to load resource')) consoleErrors.push(msg.text().slice(0, 200)); });
  return { page, context };
}
async function shot(page, name) { await page.screenshot({ path: path.join(OUT, name), fullPage: true }); }
async function apiJson(route, { method = 'GET', token, body, form } = {}) {
  const headers = {};
  if (token) headers.Authorization = `Bearer ${token}`;
  if (body !== undefined) headers['Content-Type'] = 'application/json';
  const response = await fetch(`${BASE}/api/v1${route}`, { method, headers, body: form ?? (body === undefined ? undefined : JSON.stringify(body)) });
  const text = await response.text();
  let json = null;
  try { json = text ? JSON.parse(text) : null; } catch { /* non-JSON */ }
  return { status: response.status, json, text };
}
async function loginApi(username = 'sprintf-admin', password = ADMIN_PASSWORD) {
  const response = await apiJson('/auth/login', { method: 'POST', body: { username, password } });
  assert.equal(response.status, 200, `login failed: ${response.status} ${response.text.slice(0, 200)}`);
  return response.json;
}
async function loginUi(page) {
  await page.goto(`${BASE}/login`, { waitUntil: 'domcontentloaded' });
  await page.waitForSelector('h2:has-text("Sign in to continue")');
  await page.getByLabel('Username', { exact: true }).fill('sprintf-admin');
  await page.getByLabel('Password', { exact: true }).fill(ADMIN_PASSWORD);
  await page.getByRole('button', { name: /^sign in$/i }).click();
}
async function dashboard(page) {
  await page.waitForURL(`${BASE}/`, { timeout: 20000 });
  await page.waitForSelector('h1:has-text("Operations dashboard")', { timeout: 20000 });
}
function closeInMonths(date) {
  const expected = new Date();
  expected.setMonth(expected.getMonth() + 6);
  return Math.abs(new Date(date).getTime() - expected.getTime()) < 5 * 60 * 1000;
}
function closeToMonths(date, months) {
  const expected = new Date(date);
  expected.setMonth(expected.getMonth() + months);
  return expected;
}

const scenarios = [
  ['owner activation, one-time signup, company setup and dashboard', async (page) => {
    resetDatabase();
    await waitApi();

    await step('fresh install redirects to owner activation', async () => {
      await page.goto(BASE, { waitUntil: 'domcontentloaded' });
      await page.waitForURL('**/onboarding', { timeout: 20000 });
      await page.waitForSelector('h2:has-text("Activate this installation")');
      const body = await page.locator('body').innerText();
      assert.match(body, /Acme Attendance Systems/);
      assert.match(body, /Six calendar months/);
      assert.equal(await page.getByLabel('Owner activation credential').getAttribute('type'), 'password');
      await shot(page, 'f01-owner-activation.png');
    });

    await step('signup is blocked before activation', async () => {
      const response = await apiJson('/public/onboarding/administrator', {
        method: 'POST',
        body: { fullName: 'Blocked Admin', username: 'blocked-admin', password: 'BlockedPass1!' }
      });
      assert.equal(response.status, 409);
      assert.match(response.text, /Activate the six-month subscription/i);
    });

    await step('incorrect master credential is rejected and audited', async () => {
      await page.getByLabel('Owner activation credential').fill('this-is-not-the-owner-credential');
      await page.getByRole('button', { name: /Activate subscription/i }).click();
      await page.waitForSelector('text=not valid', { timeout: 15000 });
      assert.equal(await page.getByLabel('Owner activation credential').inputValue(), '');
      const failures = Number(sql("select count(*) from audit_logs where action='license.activation-failed'"));
      assert.ok(failures >= 1, 'failed activation was not audited');
    });

    await step('correct master credential creates a six-month subscription', async () => {
      await page.getByLabel('Owner activation credential').fill(CREDENTIAL);
      await page.getByRole('button', { name: /Activate subscription/i }).click();
      await page.waitForSelector('h2:has-text("Create the administrator")', { timeout: 20000 });
      await page.waitForSelector('text=/Subscription active until/i', { timeout: 10000 }).catch(() => {});
      const subscription = sqlJson("select json_build_object('expires', expires_at, 'activated', activated_at, 'count', renewal_count)::text from subscriptions where id=1");
      assert.ok(closeInMonths(subscription.expires), `subscription expiry is not six months: ${subscription.expires}`);
      assert.equal(subscription.count, 0);
      assert.equal(sql("select count(*) from subscription_events where kind='activation'"), '1');
      await shot(page, 'f02-administrator-signup.png');
    });

    await step('one-time administrator signup and company setup', async () => {
      await page.getByLabel('Full name').fill('Sprint F Admin');
      await page.getByLabel('Username').fill('sprintf-admin');
      await page.getByLabel(/^Password/).fill(ADMIN_PASSWORD);
      await page.getByLabel(/^Confirm password/).fill(ADMIN_PASSWORD);
      await page.getByRole('button', { name: /Create administrator account/i }).click();
      await page.waitForSelector('h2:has-text("Company setup")', { timeout: 20000 });
      await sleep(900);
      await page.getByLabel('Company name').fill('Sprint F Company');
      await page.getByLabel('Installation time zone').fill('Asia/Karachi');
      await shot(page, 'f03-company-setup.png');
      await page.getByRole('button', { name: /Save and open dashboard/i }).click();
      await dashboard(page);
      await shot(page, 'f04-dashboard-after-onboarding.png');
      assert.equal(sql("select count(*) from users where role='admin'"), '1');
      assert.equal(sql("select value from app_settings where key='CompanyName'"), 'Sprint F Company');
      assert.equal(sql("select value from app_settings where key='TimeZone'"), 'Asia/Karachi');
    });

    await step('public signup is permanently closed after the first administrator', async () => {
      const response = await apiJson('/public/onboarding/administrator', {
        method: 'POST',
        body: { fullName: 'Second Admin', username: 'second-admin', password: 'SecondPass1!' }
      });
      assert.equal(response.status, 409);
      assert.match(response.text, /permanently disabled/i);
      assert.equal(sql("select count(*) from users where role='admin'"), '1');
    });

    await step('representative customer records are seeded', async () => {
      const session = await loginApi();
      const employee = await apiJson('/employees', { method: 'POST', token: session.token, body: { empCode: 'F-001', fullName: 'Preserved Worker' } });
      assert.ok(employee.status === 200 || employee.status === 201, `employee create ${employee.status} ${employee.text.slice(0, 200)}`);
      const employeeId = sql("select id from employees where emp_code='F-001'");
      sql(`insert into attendance_logs (id, employee_id, punch_time, verification_type, direction, is_processed, created_at) values (gen_random_uuid(), '${employeeId}', now() - interval '1 day', 'card', 'in', true, now())`);
      assert.equal(sql("select count(*) from employees"), '1');
      assert.equal(sql("select count(*) from attendance_logs"), '1');
    });

    await step('normal active-license login opens the dashboard', async () => {
      await page.evaluate(() => localStorage.clear());
      await loginUi(page);
      await dashboard(page);
      const session = await loginApi();
      assert.equal(session.license.status, 'Active');
      assert.equal(session.license.isExpired, false);
      await shot(page, 'f05-active-license-login.png');
    });

    await step('fifteen-day warning is displayed only inside the warning window', async () => {
      sql("update subscriptions set expires_at = now() + interval '10 days' where id=1");
      await page.reload({ waitUntil: 'domcontentloaded' });
      await page.waitForSelector('text=Subscription renewal due soon', { timeout: 20000 });
      const body = await page.locator('body').innerText();
      assert.match(body, /10 day/);
      await shot(page, 'f06-fifteen-day-warning.png');

      sql("update subscriptions set expires_at = now() + interval '16 days' where id=1");
      await page.reload({ waitUntil: 'domcontentloaded' });
      await sleep(1200);
      assert.equal(await page.getByText('Subscription renewal due soon').count(), 0);
    });

    await step('grace period allows dismissal and continued use', async () => {
      sql("update subscriptions set expires_at = now() - interval '3 days' where id=1");
      await page.reload({ waitUntil: 'domcontentloaded' });
      await page.waitForSelector('text=Subscription grace period active', { timeout: 20000 });
      await page.waitForSelector('h1:has-text("Operations dashboard")');
      await shot(page, 'f07-grace-period.png');
      await page.getByRole('button', { name: /Dismiss renewal notice/i }).click();
      await page.waitForTimeout(500);
      assert.equal(await page.getByText('Subscription grace period active').count(), 0);
      await page.goto(`${BASE}/employees`, { waitUntil: 'domcontentloaded' });
      await page.waitForSelector('h1:has-text("Employees")', { timeout: 15000 });
      // Backend enforcement: management writes are still allowed during grace.
      const session = await loginApi();
      const write = await apiJson('/departments', { method: 'POST', token: session.token, body: { name: `Grace Dept ${Date.now()}`, isActive: true } });
      assert.ok(write.status === 200 || write.status === 201, `grace write ${write.status}: ${write.text.slice(0, 200)}`);
    });

    await step('expired login redirects to the professional renewal screen', async () => {
      sql("update subscriptions set expires_at = now() - interval '10 days' where id=1");
      await page.evaluate(() => localStorage.clear());
      await loginUi(page);
      await page.waitForURL(`${BASE}/renew`, { timeout: 20000 });
      await page.waitForSelector('h1:has-text("Subscription Expired")', { timeout: 20000 });
      const body = await page.locator('body').innerText();
      assert.match(body, /Existing employee accounts, passwords, attendance records, reports, device configurations and company settings are preserved/);
      assert.match(body, /Verified \(admin\)/);
      assert.match(body, /support@acme\.test/);
      assert.match(body, /Logout/);
      assert.ok(body.includes('Sprint F Company') || body.includes('Acme Attendance Systems'));
      await shot(page, 'f08-subscription-expired-renewal.png');

      await page.getByRole('button', { name: /Historical reports/i }).click();
      await page.waitForURL(`${BASE}/reports`, { timeout: 15000 });
      await page.waitForSelector('h1:has-text("Reports")', { timeout: 15000 });
      await page.goto(`${BASE}/renew`, { waitUntil: 'domcontentloaded' });
      await page.waitForSelector('h1:has-text("Subscription Expired")');

      const session = await loginApi();
      assert.equal(session.license.isExpired, true);
      assert.equal(session.license.status, 'Expired');

      // Backend enforcement after grace: writes are rejected with 402, permitted reads remain available.
      const blocked = await apiJson('/departments', { method: 'POST', token: session.token, body: { name: 'Expired Write', isActive: true } });
      assert.equal(blocked.status, 402, `expired write was not blocked: ${blocked.status}`);
      const report = await apiJson('/reports/daily/preview?from=2026-12-01&to=2026-12-07', { token: session.token });
      assert.equal(report.status, 200, `historical report blocked: ${report.status}`);
      const status = await apiJson('/license/status', { token: session.token });
      assert.equal(status.json.status, 'Expired');
    });

    await step('wrong renewal credential fails, correct renewal extends and redirects to dashboard', async () => {
      await page.getByLabel('Owner activation credential').fill('wrong-renewal-credential');
      await page.getByRole('button', { name: /Renew Subscription/i }).click();
      await page.waitForSelector('text=not valid', { timeout: 15000 });
      await page.getByLabel('Owner activation credential').fill(CREDENTIAL);
      await page.getByRole('button', { name: /Renew Subscription/i }).click();
      await page.waitForSelector('text=Subscription renewed', { timeout: 20000 });
      await shot(page, 'f09-renewal-success.png');
      await dashboard(page);
      await shot(page, 'f10-dashboard-after-renewal.png');
      const subscription = sqlJson("select json_build_object('expires', expires_at, 'count', renewal_count, 'last', last_renewed_at is not null)::text from subscriptions where id=1");
      assert.ok(closeInMonths(subscription.expires), `renewed expiry is not six months from renewal: ${subscription.expires}`);
      assert.equal(subscription.count, 1);
      assert.equal(subscription.last, true);
      assert.equal(sql("select count(*) from subscription_events where kind='renewal'"), '1');
      assert.ok(Number(sql("select count(*) from audit_logs where action='license.subscription-renewed'")) >= 1);
    });

    await step('duplicate renewal submissions extend the term only once', async () => {
      const session = await loginApi();
      const before = sqlJson("select json_build_object('expires', expires_at, 'count', renewal_count)::text from subscriptions where id=1");
      const requestId = crypto.randomUUID();
      const first = await apiJson('/license/renew', { method: 'POST', token: session.token, body: { credential: CREDENTIAL, requestId } });
      const second = await apiJson('/license/renew', { method: 'POST', token: session.token, body: { credential: CREDENTIAL, requestId } });
      assert.equal(first.status, 200);
      assert.equal(second.status, 200);
      const after = sqlJson("select json_build_object('expires', expires_at, 'count', renewal_count)::text from subscriptions where id=1");
      assert.equal(new Date(after.expires).getTime(), new Date(second.json.expiresAt).getTime());
      assert.equal(after.count, Number(before.count) + 1);
      assert.equal(sql("select count(*) from subscription_events where kind='renewal'"), '2');
    });

    await step('early renewal extends from the existing expiry date', async () => {
      sql("update subscriptions set expires_at = now() + interval '20 days' where id=1");
      await page.goto(`${BASE}/renew`, { waitUntil: 'domcontentloaded' });
      await page.waitForSelector('h1:has-text("Subscription Renewal")', { timeout: 20000 });
      const before = new Date(sql("select expires_at from subscriptions where id=1"));
      await page.getByLabel('Owner activation credential').fill(CREDENTIAL);
      await page.getByRole('button', { name: /Extend subscription/i }).click();
      await page.waitForSelector('text=Subscription renewed', { timeout: 20000 });
      await dashboard(page);
      const after = new Date(sql("select expires_at from subscriptions where id=1"));
      const expected = closeToMonths(before.toISOString(), 6);
      assert.ok(Math.abs(after.getTime() - expected.getTime()) < 5000, `early renewal did not extend from existing expiry: ${after.toISOString()} vs ${expected.toISOString()}`);
      assert.ok(after > before);
    });

    await step('customer data survived every expiry and renewal', async () => {
      assert.equal(sql("select count(*) from employees where full_name='Preserved Worker'"), '1');
      assert.equal(sql("select count(*) from attendance_logs"), '1');
      assert.equal(sql("select value from app_settings where key='CompanyName'"), 'Sprint F Company');
      assert.equal(sql("select count(*) from users where username='sprintf-admin'"), '1');
    });

    await step('subscription survives API restart and a migration re-run (upgrade)', async () => {
      const before = sql("select expires_at from subscriptions where id=1");
      stopApi();
      migrateDb();
      startApi();
      await waitApi();
      await page.reload({ waitUntil: 'domcontentloaded' });
      await dashboard(page);
      const session = await loginApi();
      assert.equal(session.license.status, 'Active');
      assert.equal(sql("select expires_at from subscriptions where id=1"), before);
    });

    await step('clock rollback protection remains active', async () => {
      sql("update installation_state set last_observed_utc = now() + interval '30 minutes' where id=1");
      await page.goto(`${BASE}/renew`, { waitUntil: 'domcontentloaded' });
      await page.waitForSelector('h1:has-text("System clock problem")', { timeout: 20000 });
      const session = await loginApi();
      assert.equal(session.license.status, 'ClockRollback');
      sql("update installation_state set last_observed_utc = now() where id=1");
      await page.goto(`${BASE}/renew`, { waitUntil: 'domcontentloaded' });
      await page.waitForSelector('h1:has-text("Subscription Renewal")', { timeout: 20000 });
    });

    await step('the activation credential is absent from API responses, logs, database and DOM', async () => {
      const info = await fetch(`${BASE}/api/v1/public/onboarding`).then((response) => response.text());
      const login = await apiJson('/auth/login', { method: 'POST', body: { username: 'sprintf-admin', password: ADMIN_PASSWORD } });
      assert.equal(info.includes(CREDENTIAL), false);
      assert.equal(login.text.includes(CREDENTIAL), false);
      const log = await readFile(API_LOG, 'utf8');
      assert.equal(log.includes(CREDENTIAL), false);
      for (const table of ['audit_logs', 'app_settings', 'users', 'subscriptions', 'subscription_events']) {
        const count = Number(sql(`select count(*) from ${table} where row_to_json(${table})::text like '%${CREDENTIAL}%'`));
        assert.equal(count, 0, `credential found in ${table}`);
      }
      assert.equal(await page.getByLabel('Owner activation credential').getAttribute('type'), 'password');
    });

    await step('failed activation attempts are rate-limited', async () => {
      stopApi();
      startApi();
      await waitApi();
      const statuses = [];
      for (let index = 0; index < 6; index++) {
        const response = await apiJson('/public/onboarding/activate', { method: 'POST', body: { credential: `wrong-${index}`, requestId: crypto.randomUUID() } });
        statuses.push(response.status);
      }
      assert.ok(statuses.includes(429), `no rate limit, statuses: ${statuses.join(',')}`);
      assert.ok(Number(sql("select count(*) from audit_logs where action='license.activation-failed'")) >= 2);
    });

    await step('previously issued RSA license still imports and stays valid', async () => {
      const session = await loginApi();
      const bytes = await readFile('/tmp/sprint-f/legacy.lic');
      const form = new FormData();
      form.append('file', new Blob([bytes], { type: 'application/json' }), 'legacy.lic');
      const imported = await apiJson('/license/import', { method: 'POST', token: session.token, form });
      assert.equal(imported.status, 200, imported.text.slice(0, 300));
      assert.equal(imported.json.imported, true);
      assert.equal(sql("select count(*) from licenses"), '1');
      const status = await apiJson('/license/status', { token: session.token });
      assert.equal(status.json.status, 'Active');
      assert.equal(status.json.hasSubscription, true);
    });
  }]
];

let page;
try {
  const created = await newPage();
  page = created.page;
  for (const [name, fn] of scenarios) {
    console.log(`SCENARIO ${name}`);
    const started = Date.now();
    await fn(page);
    results.push({ name, status: 'PASS', ms: Date.now() - started });
  }
} catch (error) {
  results.push({ name: 'sprint-f', status: 'FAIL', error: String(error).slice(0, 500) });
  if (page) await page.screenshot({ path: path.join(OUT, 'fail-sprint-f.png') }).catch(() => {});
  console.error(String(error));
} finally {
  if (page) await page.context().close().catch(() => {});
  await browser.close();
}

const summary = {
  base: BASE, database: DB, ranAt: new Date().toISOString(),
  counts: {
    total: checks.length, pass: checks.filter((item) => item.status === 'PASS').length,
    fail: checks.filter((item) => item.status === 'FAIL').length
  },
  checks, results, consoleErrors
};
await writeFile(path.resolve(process.cwd(), '..', 'docs', 'e2e-results-sprint-f.json'), JSON.stringify(redact(summary), null, 2));
console.log(JSON.stringify(summary.counts));
process.exit(summary.counts.fail === 0 ? 0 : 1);
