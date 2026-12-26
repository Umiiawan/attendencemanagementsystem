import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import {
  ROLES, PERMISSION_GROUPS, ALL_PERMISSIONS, userHasPermission, userHasAnyPermission, userHasAllPermissions
} from '../src/lib/permissions.ts';

const frontendRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const repoRoot = path.resolve(frontendRoot, '..');
const readFrontend = (relative) => readFile(path.join(frontendRoot, relative), 'utf8');
const readRepo = (relative) => readFile(path.join(repoRoot, relative), 'utf8');

const app = await readFrontend('src/App.tsx');
const sidebar = await readFrontend('src/components/Layout/Sidebar.tsx');
const topBar = await readFrontend('src/components/Layout/TopBar.tsx');
const accessGuard = await readFrontend('src/components/RequireAccess.tsx');
const licenseGate = await readFrontend('src/components/LicenseGate.tsx');
const login = await readFrontend('src/pages/LoginPage.tsx');
const onboarding = await readFrontend('src/pages/OnboardingPage.tsx');
const users = await readFrontend('src/features/admin/UsersPage.tsx');
const dashboard = await readFrontend('src/pages/DashboardPage.tsx');
const attendance = await readFrontend('src/features/attendance/AttendancePage.tsx');
const devices = await readFrontend('src/features/devices/DevicesPage.tsx');
const deviceControl = await readFrontend('src/features/devices/DeviceControlCenter.tsx');
const reports = await readFrontend('src/features/reports/components/ReportViewer.tsx');
const restrictedBanner = await readFrontend('src/features/license/components/RestrictedModeBanner.tsx');
const subscriptionBanner = await readFrontend('src/features/license/components/SubscriptionBanner.tsx');
const authStore = await readFrontend('src/lib/auth.ts');

test('exactly two normal roles and deny-by-default permission helpers', () => {
  assert.deepEqual([...ROLES], ['admin', 'user']);
  assert.equal(userHasPermission({ role: 'admin', permissions: [] }, 'anything'), true);
  assert.equal(userHasPermission({ role: 'user', permissions: ['employees.view'] }, 'employees.view'), true);
  assert.equal(userHasPermission({ role: 'user', permissions: ['employees.view'] }, 'employees.edit'), false);
  assert.equal(userHasPermission({ role: 'user', permissions: [] }, 'dashboard.view'), false);
  assert.equal(userHasAnyPermission({ role: 'user', permissions: ['live.view'] }, ['devices.view', 'live.view']), true);
  assert.equal(userHasAnyPermission({ role: 'user', permissions: [] }, ['devices.view', 'live.view']), false);
  assert.equal(userHasAllPermissions({ role: 'user', permissions: ['reports.view', 'reports.export'] }, ['reports.view', 'reports.export']), true);
  assert.equal(userHasAllPermissions({ role: 'user', permissions: ['reports.view'] }, ['reports.view', 'reports.export']), false);
  assert.match(authStore, /permissions\?: string\[\]/);
  assert.match(authStore, /hasPermission:/);
  assert.match(authStore, /hasAnyPermission:/);
});

test('frontend permission catalog exactly mirrors the backend catalog and uses six groups', async () => {
  const backend = await readRepo('src/AttendanceSystem.Application/Security/AppPermissions.cs');
  const backendIds = [...backend.matchAll(/public const string \w+ = "([^"]+)";/g)].map((match) => match[1]).filter((id) => id.includes('.')).sort();
  assert.deepEqual(ALL_PERMISSIONS.map((permission) => permission.id).sort(), backendIds);
  assert.deepEqual(PERMISSION_GROUPS.map((group) => group.id), ['dashboard', 'workforce', 'attendance', 'devices', 'reports', 'notifications']);
  assert.ok(PERMISSION_GROUPS.every((group) => group.permissions.length > 0));
  assert.doesNotMatch(await readFrontend('src/lib/permissions.ts'), /'hr'|'guard'/);
});

test('routes and navigation are permission-based and admin surfaces stay protected', () => {
  assert.doesNotMatch(app, /RequireRole/);
  assert.match(app, /RequireAccess/);
  assert.match(app, /path="employees" element=\{<RequireAccess anyOf=\{\['employees\.view'\]\}/);
  assert.match(app, /path="attendance" element=\{<RequireAccess anyOf=\{ATTENDANCE_VIEWS\}/);
  assert.match(app, /path="devices" element=\{<RequireAccess anyOf=\{WORKFORCE_DEVICES\}/);
  assert.match(app, /path="reports" element=\{<RequireAccess anyOf=\{\['reports\.view', 'reports\.export'\]\}/);
  assert.match(app, /path="license" element=\{<RequireAccess adminOnly>/);
  assert.match(app, /path="users" element=\{<RequireAccess adminOnly>/);
  assert.match(app, /path="\/renew" element=\{<RequireAccess adminOnly>/);
  assert.match(app, /function HomeRoute\(\)/);
  assert.match(sidebar, /userHasAnyPermission/);
  assert.match(sidebar, /adminOnly: true/);
  assert.match(sidebar, /anyOf: ATTENDANCE_VIEWS/);
  assert.match(sidebar, /anyOf: DEVICE_VIEWS/);
  assert.match(accessGuard, /userHasAnyPermission/);
  assert.match(accessGuard, /Navigate to="\/unauthorized"/);
});

test('licensing remains admin-only in the frontend and users receive a generic restriction message', () => {
  assert.doesNotMatch(login, /ActivationPanel/);
  assert.doesNotMatch(login, /response\.data\.license/);
  assert.doesNotMatch(dashboard, /useLicense/);
  assert.match(login, /isAdminRole\(response\.data\.user\.role\)/);
  assert.match(login, /\/license\/access-state/);
  assert.match(topBar, /useLicense\(admin\)/);
  assert.match(topBar, /admin && license\.data/);
  assert.match(topBar, /canViewNotifications/);
  assert.match(subscriptionBanner, /if \(!admin \|\| !status\) return null/);
  assert.match(licenseGate, /restricted && admin && !allowed/);
  assert.match(restrictedBanner, /This operation is currently unavailable\. Please contact your system administrator\./);
  assert.match(onboarding, /isAdminRole\(currentUser\.role\)/);
  assert.match(onboarding, /info\.isReadOnly \? 'activate'/);
});

test('user management exposes grouped permission editing, summaries and unsaved-change protection', () => {
  assert.match(users, /PERMISSION_GROUPS/);
  assert.match(users, />Select all</);
  assert.match(users, />Clear</);
  assert.match(users, /Permission summary/);
  assert.match(users, /Discard unsaved changes/);
  assert.match(users, /Confirm account change/);
  assert.match(users, /option value="user"/);
  assert.match(users, /option value="admin"/);
  assert.doesNotMatch(users, /option value="guard"|option value="hr"/);
  assert.match(users, /permissions/);
  assert.match(users, /deny-by-default/);
  assert.match(users, /Existing sessions are revoked/);
  assert.match(users, /administrative access/);
});

test('dashboard, attendance, devices and reports enforce permission-aware UI', () => {
  assert.match(dashboard, /canSeeEmployees/);
  assert.match(dashboard, /canSeeDevices/);
  assert.match(dashboard, /canSeeRaw/);
  assert.match(dashboard, /canSeeSnapshots/);
  assert.match(dashboard, /canSeeNotifications/);
  assert.match(attendance, /RawPunchesView/);
  assert.match(attendance, /attendance\.raw\.view/);
  assert.match(attendance, /attendance\.quarantine\.manage/);
  assert.match(attendance, /reports\.export/);
  assert.match(devices, /devices\.sync/);
  assert.match(devices, /devices\.mapping/);
  assert.match(deviceControl, /devices\.sync/);
  assert.match(deviceControl, /devices\.discovery/);
  assert.match(deviceControl, /notifications\.view/);
  assert.match(reports, /canExport/);
  assert.match(reports, /reports\.export/);
  assert.match(reports, /reports\.view/);
});
