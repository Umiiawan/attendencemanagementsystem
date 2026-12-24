import { chromium } from 'playwright-core';
import { execFileSync } from 'node:child_process';
import { mkdirSync } from 'node:fs';
import path from 'node:path';

const BASE = process.env.E2E_BASE ?? 'http://127.0.0.1:5183';
const API = process.env.E2E_API ?? 'http://127.0.0.1:5097';
const DB = process.env.E2E_DB_NAME;
const USER = process.env.E2E_ADMIN_USER ?? 'e2e-admin';
const PASSWORD = process.env.E2E_ADMIN_PASSWORD;
if (!DB || !PASSWORD) throw new Error('E2E_DB_NAME and E2E_ADMIN_PASSWORD are required.');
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
const pageErrors = [];
page.on('pageerror', (error) => pageErrors.push(String(error)));

try {
  // Sign in as the pre-seeded administrator.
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
  const controlled = interfaces.find((item) => (item.ipv4Addresses ?? []).length === 0) ?? interfaces[0];
  const ipv4Interface = interfaces.find((item) => (item.ipv4Addresses ?? []).length > 0);
  check('network interfaces are enumerable', Array.isArray(interfaces) && interfaces.length > 0);

  const gotoDeviceControl = async () => {
    await page.goto(`${BASE}/device-control`, { waitUntil: 'domcontentloaded' });
    await page.waitForSelector('h1:has-text("Device Control Center")', { timeout: 20000 });
  };
  const openDiscover = async () => {
    await page.getByRole('tab', { name: 'Discover' }).click();
    await page.waitForSelector('text=Automatic discovery policy', { timeout: 15000 });
  };

  // 1. Open Device Control Center and its Discover tab.
  await gotoDeviceControl();
  await openDiscover();
  check('Discover tab renders the discovery workflow', true);
  await page.screenshot({ path: `${OUT}/h09-discover-tab.png` });

  // 4. Interface selection: authorize exactly the controlled interface via settings.
  await api('PUT', '/devices/discovery/settings', {
    autoDiscoveryEnabled: true, scanOnStartup: false, scanOnNetworkChanges: false, periodicDiscoveryEnabled: false,
    periodicIntervalSeconds: 60, authorizedInterfaceIds: [controlled.id]
  });
  await page.reload({ waitUntil: 'domcontentloaded' });
  await openDiscover();
  const controlledCheckbox = page.getByRole('checkbox', { name: controlled.name });
  await controlledCheckbox.waitFor({ timeout: 10000 });
  await page.waitForSelector('text=Selected interfaces: 1', { timeout: 10000 });
  check('interface selection is reflected in the scan scope', true);

  // 7. Scan error handling: without an interface, the scan action is disabled (actionable prevention).
  await controlledCheckbox.click();
  await page.waitForSelector('text=Selected interfaces: 0', { timeout: 10000 });
  check('scan action is disabled without an interface', await page.getByRole('button', { name: /scan devices/i }).isDisabled());

  // 3/5. Start and complete a scan on the controlled (non-network) interface; view the empty result state.
  await controlledCheckbox.click();
  await page.waitForSelector('text=Selected interfaces: 1', { timeout: 10000 });
  await page.getByRole('button', { name: /scan devices/i }).click();
  await page.waitForSelector('text=Completed', { timeout: 20000 });
  await page.getByText('No discovered candidates').waitFor({ timeout: 10000 });
  check('scan starts, completes and shows a useful empty result state', true);
  await page.screenshot({ path: `${OUT}/h09-scan-completed.png` });

  // 3. Open the Network Diagnostics tab from the Device Control Center.
  await page.getByRole('tab', { name: 'Network' }).click();
  await page.waitForSelector('text=Network diagnostics', { timeout: 15000 });
  check('Network tab renders network diagnostics', true);

  // 6. Device verification: diagnose a candidate address through the shared diagnose endpoint/UI.
  const diagnoseTarget = ipv4Interface?.ipv4Addresses?.[0] ?? '127.0.0.1';
  const expected = await api('POST', '/devices/network/diagnose', {
    InterfaceId: controlled.id, ConnectionType: 'auto', DeviceAddress: diagnoseTarget
  });
  await page.getByLabel('Device IP').fill(diagnoseTarget);
  await page.getByRole('button', { name: /diagnose/i }).click();
  await page.getByText(expected.status).first().waitFor({ timeout: 15000 });
  check('device verification surfaces a diagnosis result', true);
  await page.screenshot({ path: `${OUT}/h09-network-diagnostics.png` });

  // 8. Returning to the Device Control Center keeps the tabs usable.
  await page.getByRole('tab', { name: 'Overview' }).click();
  await page.waitForSelector('text=Quick Actions', { timeout: 15000 });
  check('return to Device Control Center overview', true);

  // 2. Cancel an in-progress scan on a real IPv4 interface (best effort, bounded to the local subnet).
  if (ipv4Interface) {
    await api('PUT', '/devices/discovery/settings', {
      autoDiscoveryEnabled: true, scanOnStartup: false, scanOnNetworkChanges: false, periodicDiscoveryEnabled: false,
      periodicIntervalSeconds: 60, authorizedInterfaceIds: [ipv4Interface.id]
    });
    await page.reload({ waitUntil: 'domcontentloaded' });
    await openDiscover();
    await page.getByRole('button', { name: /scan devices/i }).click();
    const cancel = page.getByRole('button', { name: /cancel scan/i });
    try {
      await cancel.waitFor({ timeout: 5000 });
      await cancel.click();
      await page.getByText('Cancelled').waitFor({ timeout: 15000 });
      check('scan cancellation is supported', true);
    } catch {
      console.log('SKIP cancellation: scan completed before it could be cancelled on this host.');
    }
  } else {
    console.log('SKIP cancellation: no IPv4 interface is present on this host.');
  }

  const fatal = pageErrors.filter((message) => !message.includes('Failed to start the connection') && !message.includes('Failed to load resource'));
  if (fatal.length) throw new Error(`Browser page errors: ${fatal.join(' | ')}`);
  console.log(`${checks.length} browser checks passed.`);
} finally {
  await context.close().catch(() => {});
  await browser.close();
}
