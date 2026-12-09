import { chromium } from 'playwright-core';
import { execFileSync, spawn } from 'node:child_process';
import { mkdir, readFile, stat, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { redact } from './redact.mjs';
import { ADMIN_PASSWORD } from './test-env.mjs';

const BASE = process.env.E2E_BASE ?? 'http://127.0.0.1:5095';
const VENDOR = 'http://127.0.0.1:5077';
const DB = 'attendance_sprint_e_test';
const HWID = 'e'.repeat(64);
const OUT = path.resolve(process.cwd(), '..', 'docs', 'screenshots');
const TMP = '/tmp/sprint-e';
const results = [];
const consoleErrors = [];
await mkdir(OUT, { recursive: true });
const browser = await chromium.launch({ channel: 'chrome', headless: true });

function sql(statement) {
  return execFileSync('psql', ['-d', DB, '-v', 'ON_ERROR_STOP=1', '-tAc', statement], { encoding: 'utf8' }).trim();
}
function sleep(ms) { return new Promise((resolve) => setTimeout(resolve, ms)); }
async function waitApi() {
  for (let index = 0; index < 90; index++) {
    try { const response = await fetch(`${BASE}/health`); if (response.ok) return; } catch { /* starting */ }
    await sleep(500);
  }
  throw new Error('API did not become healthy');
}
function restartApi() {
  try {
    const pids = execFileSync('sh', ['-c', "lsof -t -iTCP:5095 -sTCP:LISTEN || true"], { encoding: 'utf8' }).trim();
    if (pids) execFileSync('sh', ['-c', `kill ${pids.split(/\s+/).join(' ')} || true`]);
  } catch { /* already stopped */ }
  try { execFileSync('sh', ['-c', 'for i in $(seq 1 20); do lsof -t -iTCP:5095 -sTCP:LISTEN >/dev/null 2>&1 || exit 0; sleep 0.5; done']); } catch { /* ignore */ }
  const child = spawn('/tmp/sprint-e/start-api.sh', [], { detached: true, stdio: 'ignore' });
  child.unref();
}
async function vendorLicense({ customerName, email, hwid }) {
  const response = await fetch(`${VENDOR}/api/license`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ customerName, customerEmail: email, hwid, productName: 'Attendance System', months: 6, graceDays: 7, tier: 'commercial' }) });
  if (!response.ok) throw new Error(`vendor license ${response.status}`);
  return response.json();
}
function resetLicenseState() {
  sql("delete from licenses; delete from subscriptions; update installation_state set last_observed_utc = now();");
}
async function newPage(viewport = { width: 1440, height: 900 }) {
  const context = await browser.newContext({ viewport, acceptDownloads: true });
  const page = await context.newPage();
  page.on('pageerror', (error) => consoleErrors.push(String(error).slice(0, 180)));
  page.on('console', (msg) => { if (msg.type() === 'error' && !msg.text().includes('favicon') && !msg.text().includes('Failed to load resource')) consoleErrors.push(msg.text().slice(0, 180)); });
  return { page, context };
}
async function login(page) {
  await page.goto(`${BASE}/login`, { waitUntil: 'domcontentloaded' });
  await page.getByRole('textbox').first().fill('e2e-admin');
  await page.getByLabel('Password', { exact: true }).fill(ADMIN_PASSWORD);
  await page.getByRole('button', { name: /sign in/i }).click();
  await page.waitForURL(`${BASE}/`, { timeout: 20000 });
  await page.waitForSelector('h1:has-text("Operations dashboard")', { timeout: 20000 });
}
async function logout(page) {
  await page.evaluate(() => localStorage.clear());
  await page.goto(`${BASE}/login`, { waitUntil: 'domcontentloaded' });
}

async function loginExpired(page) {
  await page.goto(`${BASE}/login`, { waitUntil: 'domcontentloaded' });
  await page.getByRole('textbox').first().fill('e2e-admin');
  await page.getByLabel('Password', { exact: true }).fill(ADMIN_PASSWORD);
  await page.getByRole('button', { name: /sign in/i }).click();
  await page.waitForURL(`${BASE}/renew`, { timeout: 20000 });
  await page.waitForSelector('h1:has-text("Subscription Expired")', { timeout: 20000 });
}
async function shot(page, name) { await page.screenshot({ path: path.join(OUT, name) }); }

async function api(page, route, options = {}) {
  return page.evaluate(async ({ route, options }) => {
    const token = JSON.parse(localStorage.getItem('attendance.auth')).state.token;
    const headers = { Authorization: `Bearer ${token}` };
    if (options.body) headers['Content-Type'] = 'application/json';
    const response = await fetch(`/api/v1${route}`, { method: options.method ?? 'GET', headers, body: options.body });
    return { status: response.status, body: await response.text() };
  }, { route, options });
}
async function downloadBytes(page, action) {
  const wait = page.waitForEvent('download', { timeout: 25000 });
  await action();
  const download = await wait;
  const file = await download.path();
  return { name: download.suggestedFilename(), bytes: await readFile(file) };
}
async function scenario(name, fn, timeoutMs = 120000) {
  const timer = new Promise((_, reject) => setTimeout(() => reject(new Error('scenario timeout')), timeoutMs));
  let page;
  try {
    const created = await newPage(); page = created.page;
    await Promise.race([fn(page), timer]);
    results.push({ name, status: 'PASS' }); console.log(`PASS ${name}`);
  } catch (error) {
    results.push({ name, status: 'FAIL', error: String(error).slice(0, 400) });
    console.log(`FAIL ${name} :: ${String(error).slice(0, 300)}`);
    if (page) await page.screenshot({ path: path.join(OUT, `fail-${name.replace(/[^a-z0-9]+/gi, '-').toLowerCase()}.png`) }).catch(() => {});
  } finally { if (page) await page.context().close().catch(() => {}); }
}

const scenarios = [
  ['vendor GUI generates and exports a six-month license', async (page) => {
    await page.goto(VENDOR, { waitUntil: 'domcontentloaded' });
    await page.waitForSelector('text=Vendor License Console');
    const body = await page.locator('body').innerText();
    if (body.includes('BEGIN PRIVATE KEY')) throw new Error('private key material exposed in GUI');
    if (((await stat('/tmp/sprint-e/vendor/private.pem')).mode & 0o777) !== 0o600) throw new Error('private key file is not mode 600');
    if (((await stat('/tmp/sprint-e/vendor-data/history.json')).mode & 0o777) !== 0o600) throw new Error('history file is not mode 600');
    await page.locator('#customerName').fill('GUI Customer');
    await page.locator('#customerEmail').fill('gui@example.test');
    await page.locator('#hwid').fill(HWID);
    await page.locator('#productName').fill('Attendance System');
    await page.getByRole('button', { name: /generate signed license/i }).click();
    await page.waitForSelector('text=License generated', { timeout: 20000 });
    const expiresText = await page.locator('#result').innerText();
    if (!/expires/i.test(expiresText) || !/issued/i.test(expiresText)) throw new Error('issue/expiry date not displayed');
    const download = await downloadBytes(page, () => page.locator('#download').click());
    await writeFile(path.join(TMP, 'gui.lic'), download.bytes);
    const envelope = JSON.parse(download.bytes.toString('utf8'));
    if (envelope.format !== 'attendance-license-v1' || !envelope.payload || !envelope.signature) throw new Error('downloaded file is not a signed license');
    const payload = JSON.parse(Buffer.from(envelope.payload, 'base64').toString('utf8'));
    if (payload.productName !== 'Attendance System' || !payload.validityStart) throw new Error('product/validity missing from payload');
    await page.waitForSelector('text=GUI Customer', { timeout: 10000 });
    await page.locator('#search').fill('GUI Customer');
    await page.waitForTimeout(500);
    if ((await page.locator('#history tr').count()) < 1) throw new Error('history search returned no record');
    const csv = await downloadBytes(page, () => page.locator('#export').click());
    if (!csv.bytes.toString('utf8').includes('GUI Customer')) throw new Error('history export missing customer');
    await page.getByRole('button', { name: /copy details/i }).click();
    await page.waitForTimeout(300);

    // Import a customer request in the vendor UI and issue a renewal.
    const requestResponse = await fetch(`${BASE}/api/v1/public/license/request`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ companyName: 'GUI Customer', email: 'gui@example.test' }) });
    const requestBytes = Buffer.from(await requestResponse.arrayBuffer());
    const requestFile = path.join(TMP, 'vendor-request.json');
    await writeFile(requestFile, requestBytes);
    await page.locator('#requestFile').setInputFiles(requestFile);
    await page.waitForFunction(() => document.getElementById('requestPreview').value.length > 10);
    await page.getByRole('button', { name: /generate renewal from request/i }).click();
    await page.waitForSelector('text=License generated', { timeout: 20000 });
    await page.waitForTimeout(300);
    await shot(page, '23-vendor-gui.png');
  }],

  ['legacy RSA activation, warning, grace, expiry and renewal', async (page) => {
    resetLicenseState();
    restartApi();
    await waitApi();
    await page.goto(`${BASE}/login`, { waitUntil: 'domcontentloaded' });
    await page.getByText(/Existing installation: import a signed license file/i).click();
    await page.waitForSelector('text=Activation required', { timeout: 20000 });
    await page.waitForSelector(`text=${HWID}`, { timeout: 15000 });
    await page.getByRole('button', { name: /copy machine id/i }).click();
    await page.waitForSelector('text=Copied', { timeout: 5000 });
    if (!(await page.getByText('support@example.test').count())) throw new Error('vendor support contact not displayed');
    await page.getByLabel(/customer company name/i).fill('Sprint E Customer');
    await page.getByLabel(/customer email/i).fill('customer@example.test');
    const request = await downloadBytes(page, () => page.getByRole('button', { name: /download license request/i }).click());
    const requestJson = JSON.parse(request.bytes.toString('utf8'));
    if (requestJson.Hwid !== HWID || requestJson.CustomerName !== 'Sprint E Customer') throw new Error('license request content is wrong');
    await shot(page, '24-activation-required.png');

    // Invalid signature is rejected.
    const valid = JSON.parse(await readFile(path.join(TMP, 'gui.lic'), 'utf8'));
    const bad = { ...valid, signature: Buffer.from('not-a-signature').toString('base64') };
    const badPath = path.join(TMP, 'invalid.lic');
    await writeFile(badPath, JSON.stringify(bad));
    await page.locator('input[type=file]').first().setInputFiles(badPath);
    await page.getByLabel(/administrator username/i).fill('e2e-admin');
    await page.getByLabel(/administrator password/i).fill(ADMIN_PASSWORD);
    await page.getByRole('button', { name: /^import license$/i }).click();
    await page.waitForSelector('text=signature', { timeout: 15000 });

    // Wrong machine is rejected.
    const wrong = await vendorLicense({ customerName: 'Wrong Machine', email: 'wrong@example.test', hwid: 'f'.repeat(64) });
    const wrongPath = path.join(TMP, 'wrong-machine.lic');
    await writeFile(wrongPath, Buffer.from(wrong.contentBase64, 'base64'));
    await page.locator('input[type=file]').first().setInputFiles(wrongPath);
    await page.getByRole('button', { name: /^import license$/i }).click();
    await page.waitForSelector('text=different hardware ID', { timeout: 15000 });

    // Non-admin credentials cannot import.
    await page.locator('input[type=file]').first().setInputFiles(path.join(TMP, 'gui.lic'));
    await page.getByLabel(/administrator username/i).fill('e2e-hr');
    await page.getByLabel(/administrator password/i).fill(ADMIN_PASSWORD);
    await page.getByRole('button', { name: /^import license$/i }).click();
    await page.waitForSelector('text=Only an administrator', { timeout: 15000 });

    // Vendor GUI license is accepted.
    await page.getByLabel(/administrator username/i).fill('e2e-admin');
    await page.locator('input[type=file]').first().setInputFiles(path.join(TMP, 'gui.lic'));
    await page.getByRole('button', { name: /^import license$/i }).click();
    await page.waitForSelector('text=License imported successfully', { timeout: 20000 });
    await shot(page, '25-activation-success.png');
    const statusAfter = JSON.parse(sql("select json_build_object('status', status, 'product', product_name, 'customer', customer_name, 'expires', expires_at)::text from licenses where status='active'"));
    if (statusAfter.status !== 'active' || statusAfter.product !== 'Attendance System' || statusAfter.customer !== 'GUI Customer') throw new Error(`activation row ${JSON.stringify(statusAfter)}`);

    await page.getByRole('textbox').first().fill('e2e-admin');
    await page.getByLabel('Password', { exact: true }).fill(ADMIN_PASSWORD);
    await page.getByRole('button', { name: /sign in/i }).click();
    await page.waitForURL(`${BASE}/`, { timeout: 20000 });
    await page.goto(`${BASE}/license`, { waitUntil: 'domcontentloaded' });
    await page.waitForSelector('text=Current license', { timeout: 15000 });
    await page.waitForSelector('text=GUI Customer', { timeout: 15000 });
    const licenseText = await page.locator('body').innerText();
    if (!licenseText.includes('GUI Customer') || !licenseText.includes('Attendance System')) throw new Error('license page does not show customer/product');
    if (!licenseText.includes('Expiration')) throw new Error('license page has no expiration');
    await shot(page, '26-license-page-sprint-e.png');

    // No warning at 16 days, warning from 15 days, on the dashboard banner.
    await logout(page);
    sql("update licenses set expires_at = now() + interval '16 days' where status='active'");
    await login(page);
    if ((await page.getByText('Subscription renewal due soon').count()) !== 0) throw new Error('warning shown too early at 16 days');
    sql("update licenses set expires_at = now() + interval '10 days' where status='active'");
    await page.reload({ waitUntil: 'domcontentloaded' });
    await page.waitForSelector('text=Subscription renewal due soon', { timeout: 20000 });
    if (!(await page.locator('body').innerText()).includes('10 day')) throw new Error('warning does not show remaining days');
    await shot(page, '27-rsa-warning.png');

    // Grace period.
    sql("update licenses set expires_at = now() - interval '3 days', grace_days = 7 where status='active'");
    await page.reload({ waitUntil: 'domcontentloaded' });
    await page.waitForSelector('text=Subscription grace period active', { timeout: 20000 });
    await page.waitForSelector('h1:has-text("Operations dashboard")');
    await shot(page, '28-rsa-grace.png');

    // Expired: successful login routes to the renewal screen; a signed renewal can still be imported.
    sql("update licenses set expires_at = now() - interval '10 days', grace_days = 7 where status='active'");
    await logout(page);
    await loginExpired(page);
    const expiredStatus = JSON.parse((await api(page, '/license/status')).body);
    if (expiredStatus.status !== 'Expired' || expiredStatus.isReadOnly !== true || expiredStatus.hasSubscription !== false) {
      throw new Error(`rsa expired status ${JSON.stringify(expiredStatus)}`);
    }
    const reports = await api(page, '/reports/daily/preview?from=2026-12-01&to=2026-12-07');
    if (reports.status !== 200) throw new Error(`rsa expired report ${reports.status}`);
    await page.goto(`${BASE}/license`, { waitUntil: 'domcontentloaded' });
    await page.waitForSelector('h1:has-text("License")');
    const renewal = await vendorLicense({ customerName: 'GUI Customer', email: 'gui@example.test', hwid: HWID });
    const renewalPath = path.join(TMP, 'renewal.lic');
    await writeFile(renewalPath, Buffer.from(renewal.contentBase64, 'base64'));
    await page.getByRole('button', { name: /import signed license/i }).click();
    const importDialog = page.getByRole('dialog');
    await importDialog.locator('input[type=file]').setInputFiles(renewalPath);
    await importDialog.getByRole('button', { name: /^import license$/i }).click();
    await page.waitForSelector('text=Current license', { timeout: 20000 });
    await page.waitForTimeout(700);
    const renewedStatus = JSON.parse((await api(page, '/license/status')).body);
    if (renewedStatus.status !== 'Active') throw new Error(`rsa renewal status ${JSON.stringify(renewedStatus)}`);

    // Persistence across API restart.
    restartApi();
    await waitApi();
    await page.goto(`${BASE}/`, { waitUntil: 'domcontentloaded' });
    await page.waitForSelector('h1:has-text("Operations dashboard")', { timeout: 25000 });
    const persisted = JSON.parse((await api(page, '/license/status')).body);
    if (persisted.status !== 'Active') throw new Error(`rsa persisted status ${JSON.stringify(persisted)}`);

    // Clock rollback is shown and fail-closed.
    sql("update installation_state set last_observed_utc = now() + interval '30 minutes' where id = 1");
    await page.goto(`${BASE}/renew`, { waitUntil: 'domcontentloaded' });
    await page.waitForSelector('h1:has-text("System clock problem")', { timeout: 20000 });
    sql("update installation_state set last_observed_utc = now() where id = 1");

    // Activation request endpoint is rate-limited per IP.
    let limited = false;
    for (let index = 0; index < 26 && !limited; index++) {
      const response = await fetch(`${BASE}/api/v1/public/license/request`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ companyName: 'Rate Limit Test' }) });
      if (response.status === 429) limited = true;
    }
    if (!limited) throw new Error('activation request endpoint did not rate-limit abuse');
  }],

  ['installer and build script exclude vendor tooling and private keys', async () => {
    const repo = path.resolve(process.cwd(), '..');
    const iss = await readFile(path.join(repo, 'installer', 'AttendanceSystem.iss'), 'utf8');
    const build = await readFile(path.join(repo, 'installer', 'build-installer.ps1'), 'utf8');
    const install = await readFile(path.join(repo, 'installer', 'windows', 'Install-AttendanceSystem.ps1'), 'utf8');
    if (/VendorTool|vendor-private|private\.pem/i.test(iss)) throw new Error('installer references vendor tooling or private keys');
    if (/dotnet publish[^\n]*VendorTool/i.test(build)) throw new Error('build script publishes the vendor tool');
    if (!/Refusing to build/.test(build)) throw new Error('build script has no vendor/private-key packaging guard');
    if (!/VENDOR_PUBLIC_KEY_PATH/.test(build)) throw new Error('build script does not require the vendor public key');
    if (!/PRIVATE KEY/.test(build)) throw new Error('build script does not reject private key material');
    if (/e2e-admin/.test(iss) || /e2e-admin/.test(build)) throw new Error('installer contains development test accounts');
    if (!/onboarding/.test(install) || !/owner-credential\.hash/.test(iss)) throw new Error('installer does not open owner onboarding or stage the owner credential hash');
    if (/Parameters: "admin-bootstrap"/i.test(iss)) throw new Error('installer still runs the legacy first-administrator bootstrap action');
    if (!/OWNER_CREDENTIAL_HASH_PATH/.test(build)) throw new Error('build script does not require the owner credential hash');
    if (!/unactivated/i.test(iss)) throw new Error('installer does not start unactivated');
  }]
];

for (const [name, fn] of scenarios) await scenario(name, fn);
await browser.close();
const summary = { base: BASE, database: DB, ranAt: new Date().toISOString(), counts: { total: results.length, pass: results.filter((r) => r.status === 'PASS').length, fail: results.filter((r) => r.status === 'FAIL').length, blocked: 0, notRun: 0 }, results, consoleErrors };
await writeFile(path.resolve(process.cwd(), '..', 'docs', 'e2e-results-sprint-e.json'), JSON.stringify(redact(summary), null, 2));
console.log(JSON.stringify(summary.counts));
process.exit(summary.counts.fail === 0 ? 0 : 1);
