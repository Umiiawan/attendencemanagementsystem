import { chromium } from 'playwright-core';
import { createServer } from 'node:http';
import { mkdirSync } from 'node:fs';
import path from 'node:path';

// Focused browser test for H09.3 identification, using a controlled local HTTP fixture so the
// candidate list is non-empty. The fixture is NOT a biometric device: identification must reject it
// with "Unsupported protocol" (never "Protocol verified").
const BASE = process.env.E2E_BASE ?? 'http://127.0.0.1:5183';
const API = process.env.E2E_API ?? 'http://127.0.0.1:5097';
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

const browser = await chromium.launch({ channel: 'chrome', headless: true });
const context = await browser.newContext({ viewport: { width: 1440, height: 1000 } });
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
  if (!targetInterface) {
    throw new Error('No active IPv4 interface for fixture');
  }
  const machineIp = targetInterface.ipv4Addresses[0];

  // Controlled fixture: a generic HTTP server on a registry port (NOT a biometric device).
  const candidates = [8080, 8000];
  for (const port of candidates) {
    try {
      fixture = await new Promise((resolve, reject) => {
        const server = createServer((_req, res) => {
          res.writeHead(200, { 'Content-Type': 'text/xml' });
          res.end('<root><hello>world</hello></root>');
        });
        server.once('error', reject);
        server.listen(port, machineIp, () => resolve(server));
      });
      fixturePort = port;
      break;
    } catch { /* try next port */ }
  }
  if (!fixture) {
    throw new Error('Registry ports unavailable for fixture');
  }

  await api('PUT', '/devices/discovery/settings', {
    autoDiscoveryEnabled: true, scanOnStartup: false, scanOnNetworkChanges: false, periodicDiscoveryEnabled: false,
    periodicIntervalSeconds: 60, authorizedInterfaceIds: [targetInterface.id]
  });

  // Register the fixture address so scanning prioritizes it first (known-device prioritization);
  // this keeps the verification bounded instead of waiting for a full /24 sweep.
  await api('POST', '/devices', {
    name: `H09 Fixture ${Date.now()}`, brand: 'hikvision', model: 'fixture',
    ipAddress: machineIp, port: fixturePort, protocol: 'http'
  });
  await api('POST', '/devices/discovery/scan', { InterfaceIds: [targetInterface.id] });

  let candidate = null;
  let lastStatus = null;
  let lastResults = [];
  const deadline = Date.now() + 120000;
  while (Date.now() < deadline) {
    const status = await api('GET', '/devices/discovery/status');
    lastStatus = status;
    if (status.state !== 'Scanning') {
      const results = await api('GET', '/devices/discovery/results');
      lastResults = results;
      candidate = results.find((item) => item.address === machineIp && (item.observedOpenPorts ?? []).includes(fixturePort));
      if (candidate) break;
      if (status.state === 'Completed' || status.state === 'Cancelled' || status.state === 'Failed' || status.state === 'Incomplete') break;
    }
    await sleep(1000);
  }
  if (!candidate) {
    console.log('DEBUG status:', JSON.stringify(lastStatus));
    console.log('DEBUG results:', JSON.stringify(lastResults.slice(0, 20)));
    console.log('DEBUG machineIp:', machineIp, 'fixturePort:', fixturePort);
  }
  check('orchestrated scan yields a non-empty candidate', Boolean(candidate),
    `no candidate at ${machineIp}:${fixturePort}`);

  await page.goto(`${BASE}/network-discovery`, { waitUntil: 'domcontentloaded' });
  await page.waitForSelector('text=Discovery scan', { timeout: 15000 });
  await page.waitForSelector(`text=${candidate.address}`, { timeout: 15000 });
  check('non-empty candidate is rendered in the discovery UI', true);

  const row = page.locator('tr', { hasText: candidate.address }).first();
  await row.getByRole('button', { name: /identify/i }).click();
  await page.getByText('Confidence:').first().waitFor({ timeout: 20000 });
  const body = await page.locator('body').innerText();
  check('identification result is displayed', body.includes('Confidence:'));
  check('generic fixture is not reported as protocol verified',
    !body.includes('Protocol verified') && !body.includes('Compatible attendance device'),
    'generic HTTP fixture must not be classified as verified');
  check('generic fixture is reported as unsupported', body.includes('Unsupported protocol'));
  check('retry identification action is available', await row.getByRole('button', { name: /retry/i }).count() > 0);
  check('sanitized diagnostic export action is available', await row.getByRole('button', { name: /export diagnostics/i }).count() > 0);
  const evidenceSummary = row.locator('summary', { hasText: /view identification evidence/i });
  check('identification evidence panel is available', await evidenceSummary.count() > 0);
  await evidenceSummary.click();
  const expanded = (await row.innerText()).toLowerCase();
  check('evidence panel shows source and classification kind', expanded.includes('source:') && expanded.includes('kind:'));
  check('manual registration fallback remains available', await row.getByRole('link', { name: /register manually/i }).count() > 0);

  let limited = false;
  for (let attempt = 0; attempt < 10; attempt++) {
    const response = await fetch(`${API}/api/v1/devices/discovery/identify`, {
      method: 'POST', headers,
      body: JSON.stringify({ address: machineIp, interfaceId: targetInterface.id })
    });
    if (response.status === 429) { limited = true; break; }
  }
  check('identification rate limit applies to cached responses', limited);
  await row.getByRole('button', { name: /retry/i }).click();
  await page.getByText(/identification rate limit exceeded/i).first().waitFor({ timeout: 10000 });
  check('browser displays identification rate-limit feedback', true);
  await page.screenshot({ path: `${OUT}/h09-fingerprinting.png` });

  console.log(`${checks.length} fingerprinting browser checks passed.`);
} finally {
  if (fixture) await new Promise((resolve) => fixture.close(resolve));
  await context.close().catch(() => {});
  await browser.close();
}
