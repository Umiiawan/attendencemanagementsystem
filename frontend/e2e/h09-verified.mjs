import { chromium } from 'playwright-core';
import { createServer } from 'node:http';

const BASE = process.env.E2E_BASE ?? 'http://127.0.0.1:5184';
const API = process.env.E2E_API ?? 'http://127.0.0.1:5098';
const PASSWORD = process.env.E2E_ADMIN_PASSWORD;
if (!PASSWORD) throw new Error('E2E_ADMIN_PASSWORD is required');
const xml = `<DeviceInfo xmlns="http://www.hikvision.com/ver20/XMLSchema"><model>DS-K1T</model><serialNumber>FIXTURE-1</serialNumber><firmwareVersion>V5</firmwareVersion><manufacturer>Hikvision</manufacturer></DeviceInfo>`;
const check = (name, valid) => { if (!valid) throw new Error(name); console.log(`PASS ${name}`); };
const browser = await chromium.launch({ channel: 'chrome', headless: true });
const page = await browser.newPage();
let fixture;
try {
  await page.goto(`${BASE}/login`);
  await page.getByRole('textbox').first().fill(process.env.E2E_ADMIN_USER ?? 'e2e-admin');
  await page.locator('input[type="password"]').fill(PASSWORD);
  await page.getByRole('button', { name: /sign in/i }).click();
  await page.waitForURL(`${BASE}/`);
  const token = await page.evaluate(() => JSON.parse(localStorage.getItem('attendance.auth') ?? '{}')?.state?.token ?? '');
  const api = async (method, path, body) => {
    const response = await fetch(`${API}/api/v1${path}`, { method,
      headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' },
      body: body === undefined ? undefined : JSON.stringify(body) });
    if (!response.ok) throw new Error(`${method} ${path}: ${response.status} ${await response.text()}`);
    return response.status === 204 ? null : response.json();
  };
  const interfaces = await api('GET', '/devices/network/interfaces');
  const target = interfaces.find((item) => item.ipv4Addresses?.length);
  if (!target) throw new Error('No IPv4 interface for fixture');
  const ip = target.ipv4Addresses[0];
  let port;
  for (const candidate of [8080, 8000]) {
    try {
      fixture = await new Promise((resolve, reject) => {
        const server = createServer((_req, res) => { res.writeHead(200, { 'Content-Type': 'application/xml' }); res.end(xml); });
        server.once('error', reject);
        server.listen(candidate, ip, () => resolve(server));
      });
      port = candidate;
      break;
    } catch { /* next fixed registry port */ }
  }
  if (!fixture) throw new Error('No fixture port available');
  await api('PUT', '/devices/discovery/settings', { autoDiscoveryEnabled: true, scanOnStartup: false,
    scanOnNetworkChanges: false, periodicDiscoveryEnabled: false, periodicIntervalSeconds: 60,
    authorizedInterfaceIds: [target.id] });
  const priority = await api('POST', '/devices', { name: 'Temporary scan priority', brand: 'hikvision',
    ipAddress: ip, port, protocol: 'http' });
  await api('POST', '/devices/discovery/scan', { interfaceIds: [target.id] });
  let found = false;
  for (let i = 0; i < 120; i++) {
    const status = await api('GET', '/devices/discovery/status');
    if (status.state !== 'Scanning') {
      const results = await api('GET', '/devices/discovery/results');
      found = results.some((item) => item.address === ip && item.observedOpenPorts?.includes(port));
      break;
    }
    await new Promise((resolve) => setTimeout(resolve, 1000));
  }
  check('verified fixture appears in real scan', found);
  await api('DELETE', `/devices/${priority.id}`);
  await page.goto(`${BASE}/network-discovery`);
  const row = page.locator('tr', { hasText: ip }).first();
  await row.getByRole('button', { name: /identify/i }).click();
  await row.getByText('Protocol verified', { exact: true }).waitFor({ timeout: 20000 });
  check('browser displays verified protocol', true);
  check('adapter support does not claim device retrieval', (await row.innerText()).includes('not been verified on this device'));
  await row.getByRole('button', { name: /review verified registration/i }).click();
  const dialog = page.getByRole('dialog');
  check('registration requires approval', await dialog.getByRole('button', { name: /register device/i }).isDisabled());
  await dialog.getByRole('checkbox').check();
  await dialog.getByRole('button', { name: /register device/i }).click();
  await dialog.waitFor({ state: 'hidden', timeout: 20000 });
  const devices = await api('GET', '/devices?page=1&pageSize=100');
  check('verified registration persists after approval', devices.items.some((item) => item.ipAddress === ip && item.port === port && item.brand === 'hikvision'));
} finally {
  if (fixture) await new Promise((resolve) => fixture.close(resolve));
  await browser.close();
}
