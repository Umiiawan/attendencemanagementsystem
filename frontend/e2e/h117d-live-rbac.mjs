// Manual H11.7D live RBAC acceptance. Runs read-only checks against an isolated synthetic Admin and User.
// Credentials are supplied only through the environment and are never printed. No live accounts are modified.
import { chromium } from 'playwright-core';
import assert from 'node:assert/strict';

const origin = (process.env.H117D_LIVE_URL || 'http://127.0.0.1:5001').replace(/\/$/, '');
const adminCredentials = { username: process.env.H117D_ADMIN_USER, password: process.env.H117D_ADMIN_PASSWORD };
const userCredentials = { username: process.env.H117D_USER_USER, password: process.env.H117D_USER_PASSWORD };
for (const value of [adminCredentials.username, adminCredentials.password, userCredentials.username, userCredentials.password]) {
  if (!value) throw new Error('Set H117D_ADMIN_USER, H117D_ADMIN_PASSWORD, H117D_USER_USER and H117D_USER_PASSWORD for isolated synthetic accounts.');
}

async function login(credentials) {
  const response = await fetch(`${origin}/api/v1/auth/login`, {
    method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify(credentials)
  });
  assert.equal(response.status, 200, 'Synthetic account login failed.');
  const body = await response.json();
  assert.ok(body.token && body.user);
  return body;
}

async function checkApi(token, path, expected) {
  const response = await fetch(origin + path, { headers: { authorization: `Bearer ${token}` } });
  assert.equal(response.status, expected, `${path} returned ${response.status}, expected ${expected}`);
  return response;
}

async function contextWithSession(browser, session) {
  const context = await browser.newContext({ viewport: { width: 1440, height: 960 }, colorScheme: 'light', timezoneId: 'Asia/Karachi' });
  await context.addInitScript(({ token, expiresAt, user }) => {
    localStorage.setItem('attendance.auth', JSON.stringify({ state: { token, expiresAt, user }, version: 0 }));
  }, { token: session.token, expiresAt: session.expiresAt, user: session.user });
  return context;
}

const adminSession = await login(adminCredentials);
const userSession = await login(userCredentials);
assert.equal(adminSession.user.role, 'admin');
assert.equal(userSession.user.role, 'user');
assert.deepEqual(userSession.user.permissions, ['dashboard.view', 'holiday-calendars.view', 'reports.view']);

const licensee = await checkApi(adminSession.token, '/api/v1/license/status', 200);
const licenseStatus = await licensee.json();
assert.ok(licenseStatus.daysRemaining >= 0);
assert.equal((await checkApi(adminSession.token, '/api/v1/users', 200)).status, 200);
assert.equal((await checkApi(adminSession.token, '/api/v1/holiday-calendars', 200)).status, 200);
console.log('PASS live Admin APIs: license, users, permissions, holiday calendars');

assert.equal((await checkApi(userSession.token, '/api/v1/license/status', 403)).status, 403);
assert.equal((await checkApi(userSession.token, '/api/v1/users', 403)).status, 403);
assert.equal((await checkApi(userSession.token, '/api/v1/employees', 403)).status, 403);
assert.equal((await checkApi(userSession.token, '/api/v1/reports/daily', 403)).status, 403);
assert.equal((await checkApi(userSession.token, '/api/v1/holiday-calendars', 200)).status, 200);
const preview = await checkApi(userSession.token, '/api/v1/reports/daily/preview?from=2026-12-01&to=2026-12-31', 200);
assert.equal(preview.status, 200);
const accessState = await (await checkApi(userSession.token, '/api/v1/license/access-state', 200)).json();
assert.equal(accessState.isRestricted, false);
assert.match(accessState.message, /unavailable.*contact your system administrator/i);
console.log('PASS live User APIs: assigned modules allowed, unassigned/licensing/export denied, generic access message');

const browser = await chromium.launch({ channel: 'chrome', headless: true });
try {
  const adminContext = await contextWithSession(browser, adminSession);
  const adminPage = await adminContext.newPage();
  const adminErrors = [];
  adminPage.on('pageerror', (error) => adminErrors.push(error.message));
  await adminPage.goto(origin);
  await adminPage.getByRole('heading', { name: 'Operations dashboard' }).waitFor();
  const licenseBadge = adminPage.locator('header a[href="/license"]');
  await licenseBadge.waitFor();
  assert.match(await licenseBadge.innerText(), /d licence/i);
  const adminNav = adminPage.getByRole('navigation', { name: 'Main navigation' });
  for (const name of ['Users and roles', 'System settings', 'License']) {
    assert.ok(await adminNav.getByRole('link', { name, exact: true }).count(), `Admin navigation is missing ${name}.`);
  }
  await adminNav.getByRole('link', { name: 'License', exact: true }).click();
  await adminPage.getByRole('heading', { name: 'License', exact: true }).waitFor();
  await adminPage.getByText('Current license', { exact: true }).waitFor();
  await adminNav.getByRole('link', { name: 'Users and roles', exact: true }).click();
  await adminPage.getByRole('heading', { name: 'Users and roles', exact: true }).waitFor();
  await adminPage.getByRole('button', { name: 'New user', exact: true }).click();
  const userDialog = adminPage.getByRole('dialog', { name: 'New user' });
  await userDialog.getByText('Permissions', { exact: true }).waitFor();
  await userDialog.getByRole('button', { name: 'Select all', exact: true }).first().waitFor();
  await userDialog.getByRole('button', { name: 'Close dialog' }).click();
  await adminPage.getByRole('dialog', { name: 'New user' }).waitFor({ state: 'hidden' });
  assert.deepEqual(adminErrors, []);
  console.log('PASS live Admin UI: license countdown/settings, user management and permission assignment interface');
  await adminContext.close();

  const userContext = await contextWithSession(browser, userSession);
  const userPage = await userContext.newPage();
  const userErrors = [];
  userPage.on('pageerror', (error) => userErrors.push(error.message));
  await userPage.goto(origin);
  await userPage.getByRole('heading', { name: 'Operations dashboard' }).waitFor();
  const userNav = userPage.getByRole('navigation', { name: 'Main navigation' });
  const links = await userNav.getByRole('link').allTextContents();
  assert.deepEqual(links.map((text) => text.trim()).filter(Boolean).sort(), ['Dashboard', 'Holiday calendars', 'Reports']);
  assert.equal(await userPage.locator('header a[href="/license"]').count(), 0);
  assert.equal(await userPage.locator('a[href="/renew"]').count(), 0);
  assert.equal(await userPage.getByRole('button', { name: /Notifications/ }).count(), 0);
  await userNav.getByRole('link', { name: 'Reports', exact: true }).click();
  await userPage.getByRole('heading', { name: 'Reports', exact: true }).waitFor();
  assert.equal(await userPage.getByRole('button', { name: 'XLSX' }).count(), 0);
  assert.equal(await userPage.getByRole('button', { name: 'PDF' }).count(), 0);
  await userNav.getByRole('link', { name: 'Holiday calendars', exact: true }).click();
  await userPage.getByRole('heading', { name: 'Holiday calendars', exact: true }).waitFor();
  for (const path of ['/employees', '/users', '/license', '/renew']) {
    await userPage.goto(origin + path);
    await userPage.getByRole('heading', { name: 'You do not have access to this area' }).waitFor();
  }
  assert.deepEqual(userErrors, []);
  console.log('PASS live User UI: assigned modules, hidden licensing, no export, direct-URL denial');
  await userContext.close();
} finally {
  await browser.close();
}
