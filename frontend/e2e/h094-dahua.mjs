import { chromium } from 'playwright-core';
import { createServer } from 'node:http';
import { mkdirSync, readFileSync } from 'node:fs';
import path from 'node:path';

// Browser acceptance for the dedicated authentication workflow, using a controlled local
// Dahua CGI HTTP fixture (Basic auth challenge). Not a physical device.
const BASE = process.env.E2E_BASE ?? 'http://127.0.0.1:5184';
const API = process.env.E2E_API ?? 'http://127.0.0.1:5098';
const USER = process.env.E2E_ADMIN_USER ?? 'e2e-admin';
const PASSWORD = process.env.E2E_ADMIN_PASSWORD;
if (!PASSWORD) throw new Error('E2E_ADMIN_PASSWORD is required.');
const OUT = path.resolve(process.cwd(), '..', 'docs', 'screenshots');
mkdirSync(OUT, { recursive: true });
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const checks = [];
const check = (name, condition, detail = '') => {
  if (!condition) throw new Error(`${name}${detail ? `: ${detail}` : ''}`);
  checks.push(name);
  console.log(`PASS ${name}`);
};

const fixtureBody = (url) => {
  const parsed = new URL(url, 'http://fixture');
  if (parsed.pathname === '/cgi-bin/magicBox.cgi') {
    return ({ getSystemInfo: 'deviceType=ASI6213J-MW\nserialNumber=DAHUA-FIXTURE', getVendor: 'vendor=Dahua', getSoftwareVersion: 'version=fixture-version' })[parsed.searchParams.get('action')];
  }
  if (parsed.pathname === '/cgi-bin/recordFinder.cgi' && parsed.searchParams.get('name') === 'AccessControlCardRec') return 'totalCount=0\nfound=0';
};

const browser = await chromium.launch({ channel: 'chrome', headless: true });
const context = await browser.newContext({ viewport: { width: 1440, height: 1000 }, acceptDownloads: true });
const page = await context.newPage();
let fixture;
let fixturePort = 0;

try {
  await page.goto(`${BASE}/login`, { waitUntil: 'domcontentloaded' });
  await page.getByRole('textbox').first().fill(USER);
  await page.locator('input[type="password"]').fill(PASSWORD);
  await page.getByRole('button', { name: /sign in/i }).click();
  await page.waitForURL(`${BASE}/`, { timeout: 30000 });
  await page.waitForSelector('text=Latest attendance', { timeout: 30000 });
  const token = await page.evaluate(() => JSON.parse(localStorage.getItem('attendance.auth') ?? '{}')?.state?.token ?? '');
  check('administrator login', Boolean(token));
  const headers = { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' };
  const api = async (method, url, body) => {
    const response = await fetch(`${API}/api/v1${url}`, { method, headers, body: body === undefined ? undefined : JSON.stringify(body) });
    if (!response.ok) throw new Error(`${method} ${url} -> ${response.status}: ${await response.text()}`);
    return response.status === 204 ? null : response.json();
  };

  const interfaces = await api('GET', '/devices/network/interfaces');
  const targetInterface = interfaces.find((item) => (item.ipv4Addresses ?? []).length > 0);
  if (!targetInterface) { throw new Error('No IPv4 interface for fixture'); }
  const machineIp = targetInterface.ipv4Addresses[0];

  for (const port of [8080, 8000]) {
    try {
      fixture = await new Promise((resolve, reject) => {
        const server = createServer((req, res) => {
          const body = fixtureBody(req.url);
          if (body === undefined) { res.writeHead(404); res.end(); return; }
          const auth = req.headers.authorization;
          if (auth && auth.startsWith('Basic ')) {
            const decoded = Buffer.from(auth.slice(6), 'base64').toString('utf8');
            if (decoded === 'h09-fixture-user:h09-fixture-valid-key') {
              res.writeHead(200, { 'Content-Type': 'text/plain', 'Content-Length': Buffer.byteLength(body) });
              res.end(body);
              return;
            }
          }
          res.writeHead(401, { 'WWW-Authenticate': 'Basic realm="test"', 'Content-Length': 0 });
          res.end();
        });
        server.once('error', reject);
        server.listen(port, machineIp, () => resolve(server));
      });
      fixturePort = port;
      break;
    } catch { /* try next */ }
  }
  if (!fixture) { throw new Error('Registry ports unavailable for fixture'); }

  await api('PUT', '/devices/discovery/settings', {
    autoDiscoveryEnabled: true, scanOnStartup: false, scanOnNetworkChanges: false, periodicDiscoveryEnabled: false,
    periodicIntervalSeconds: 60, authorizedInterfaceIds: [targetInterface.id]
  });
  const priorityDevice = await api('POST', '/devices', {
    name: `H094 Dahua Auth Fixture ${Date.now()}`, brand: 'dahua', model: 'fixture',
    ipAddress: machineIp, port: fixturePort, protocol: 'http'
  });
  await api('POST', '/devices/discovery/scan', { InterfaceIds: [targetInterface.id] });

  let candidate = null;
  const deadline = Date.now() + 120000;
  while (Date.now() < deadline) {
    const status = await api('GET', '/devices/discovery/status');
    if (status.state !== 'Scanning') {
      const results = await api('GET', '/devices/discovery/results');
      candidate = results.find((item) => item.address === machineIp && (item.observedOpenPorts ?? []).includes(fixturePort));
      if (candidate) break;
      if (['Completed', 'Cancelled', 'Failed', 'Incomplete'].includes(status.state)) break;
    }
    await sleep(1000);
  }
  check('controlled candidate discovered', Boolean(candidate));
  await api('DELETE', `/devices/${priorityDevice.id}`);

  await page.goto(`${BASE}/network-discovery`, { waitUntil: 'domcontentloaded' });
  await page.waitForSelector('text=Discovery scan', { timeout: 15000 });
  await page.waitForSelector(`text=${machineIp}`, { timeout: 15000 });
  const row = page.locator('tr', { hasText: machineIp }).first();
  await row.getByRole('button', { name: /identify/i }).click();
  await page.getByText('Authentication required').first().waitFor({ timeout: 20000 });
  check('authentication-required device is identified', true);

  await row.getByRole('button', { name: /^authenticate$/i }).click();
  const dialog = page.getByRole('dialog');
  await dialog.waitFor({ timeout: 10000 });
  check('protocol-specific authentication dialog opens',
    (await dialog.innerText()).toLowerCase().includes('dahua-cgi'));

  await dialog.getByLabel('Username').fill('h09-fixture-user');
  await dialog.getByLabel('Password').fill('h09-fixture-valid-key');
  await dialog.getByRole('button', { name: /verify authentication/i }).click();
  await dialog.getByText('Authentication verified (read-only).').waitFor({ timeout: 20000 });
  check('successful authentication is verified through the backend', true);
  await dialog.getByRole('button', { name: /^close$/i }).click();

  // Failure path: reopen and submit an incorrect password.
  await row.getByRole('button', { name: /^authenticate$/i }).click();
  await dialog.waitFor({ timeout: 10000 });
  await dialog.getByLabel('Username').fill('h09-fixture-user');
  await dialog.getByLabel('Password').fill('h09-fixture-invalid-key');
  await dialog.getByRole('button', { name: /verify authentication/i }).click();
  await dialog.getByText(/rejected|failed/i).first().waitFor({ timeout: 20000 });
  check('authentication failure is reported', true);

  const storage = await page.evaluate(() => JSON.stringify(localStorage));
  const bodyText = await page.locator('body').innerText();
  check('credentials are not persisted to localStorage', !['h09-fixture-user', 'h09-fixture-valid-key', 'h09-fixture-invalid-key'].some(value => storage.includes(value)));
  check('credentials are not displayed after submission', !bodyText.includes('h09-fixture-valid-key') && !bodyText.includes('h09-fixture-invalid-key'));

  await dialog.getByRole('button', { name: /^close$/i }).click();
  const downloadPromise = page.waitForEvent('download');
  await row.getByRole('button', { name: /export diagnostics/i }).click();
  const download = await downloadPromise;
  const diagnostic = readFileSync(await download.path(), 'utf8');
  check('downloaded diagnostics contain protocol evidence', JSON.parse(diagnostic).fingerprint.state === 'AuthenticationRequired');
  check('downloaded diagnostics exclude submitted credentials', !['h09-fixture-user', 'h09-fixture-valid-key', 'h09-fixture-invalid-key'].some(value => diagnostic.includes(value)));

  await row.getByRole('button', { name: /^authenticate$/i }).click();
  await dialog.getByLabel('Username').fill('h09-fixture-user');
  await dialog.getByLabel('Password').fill('h09-fixture-valid-key');
  await dialog.getByRole('button', { name: /verify authentication/i }).click();
  await dialog.getByText('Authentication verified (read-only).').waitFor({ timeout: 20000 });
  await dialog.getByRole('button', { name: /review verified registration/i }).click();
  const registration = page.getByRole('dialog');
  await registration.getByText(/does not produce attendance punches/i).waitFor();
  check('verified registration requires administrator approval', await registration.getByRole('button', { name: /register device/i }).isDisabled());
  await registration.getByRole('checkbox').check();
  await registration.getByRole('button', { name: /register device/i }).click();
  await registration.waitFor({ state: 'hidden', timeout: 20000 });
  const devices = await api('GET', '/devices?page=1&pageSize=100');
  const registered = devices.items.find((item) => item.ipAddress === machineIp && item.port === fixturePort);
  check('administrator-approved registration persists device', registered?.brand === 'dahua' && registered?.model === 'ASI6213J-MW');

  let limited = false;
  for (let attempt = 0; attempt < 10; attempt++) {
    const response = await fetch(`${API}/api/v1/devices/discovery/authenticate`, {
      method: 'POST', headers,
      body: JSON.stringify({ address: machineIp, interfaceId: targetInterface.id, protocol: 'dahua-cgi', port: fixturePort, username: 'h09-fixture-user', password: 'h09-fixture-invalid-key' })
    });
    if (response.status === 429) { limited = true; break; }
  }
  check('authentication is rate limited by the backend', limited);
  await row.getByRole('button', { name: /^authenticate$/i }).click();
  await page.getByRole('dialog').getByLabel('Username').fill('h09-fixture-user');
  await page.getByRole('dialog').getByLabel('Password').fill('h09-fixture-invalid-key');
  await page.getByRole('dialog').getByRole('button', { name: /verify authentication/i }).click();
  await page.getByText(/rate limit exceeded/i).first().waitFor({ timeout: 10000 });
  check('browser displays rate-limit feedback', true);
  await page.screenshot({ path: `${OUT}/h094-dahua-authentication.png` });

  console.log(`${checks.length} Dahua authentication browser checks passed.`);
} finally {
  if (fixture) await new Promise((resolve) => fixture.close(resolve));
  await context.close().catch(() => {});
  await browser.close();
}
