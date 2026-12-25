import { chromium } from 'playwright-core';

const base = process.env.E2E_BASE ?? 'http://127.0.0.1:5184';
const apiBase = process.env.E2E_API ?? 'http://127.0.0.1:5098';
const browser = await chromium.launch({ channel: 'chrome', headless: true });
try {
  const page = await browser.newPage();
  await page.goto(`${base}/login`);
  await page.getByRole('textbox').first().fill(process.env.E2E_ADMIN_USER ?? 'e2e-admin');
  await page.locator('input[type="password"]').fill(process.env.E2E_ADMIN_PASSWORD);
  await page.getByRole('button', { name: /sign in/i }).click();
  await page.waitForURL(`${base}/`);
  const token = await page.evaluate(() => JSON.parse(localStorage.getItem('attendance.auth') ?? '{}')?.state?.token ?? '');
  const api = async (method, path, body) => {
    const response = await fetch(`${apiBase}/api/v1${path}`, { method,
      headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' },
      body: body === undefined ? undefined : JSON.stringify(body) });
    if (!response.ok) throw new Error(`${method} ${path}: ${response.status}`);
    return response.json();
  };
  const interfaces = await api('GET', '/devices/network/interfaces');
  const selected = interfaces.find((item) => item.ipv4Addresses?.length && item.ipv4PrefixLengths?.some((prefix) => prefix <= 24));
  if (!selected) throw new Error('No suitable test interface for incomplete scan');
  await api('PUT', '/devices/discovery/settings', { autoDiscoveryEnabled: false, scanOnStartup: false,
    scanOnNetworkChanges: false, periodicDiscoveryEnabled: false, periodicIntervalSeconds: 60,
    authorizedInterfaceIds: [selected.id] });
  await api('POST', '/devices/discovery/scan', { interfaceIds: [selected.id] });
  let state = 'Scanning';
  for (let i = 0; i < 75; i++) {
    state = (await api('GET', '/devices/discovery/status')).state;
    if (state !== 'Scanning') break;
    await new Promise((resolve) => setTimeout(resolve, 1000));
  }
  if (state !== 'Incomplete') throw new Error(`Expected Incomplete, got ${state}`);
  console.log('PASS backend reports incomplete scan after deadline');
  await page.goto(`${base}/network-discovery`);
  await page.getByRole('status').filter({ hasText: /scan incomplete.*results are partial/i }).waitFor({ timeout: 10000 });
  console.log('PASS browser displays incomplete scan state');
} finally {
  await browser.close();
}
