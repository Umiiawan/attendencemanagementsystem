import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { monthlyWorkTotals } from '../src/pages/dashboardMetrics.ts';

const frontendRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const repoRoot = path.resolve(frontendRoot, '..');
const readFrontend = (relative) => readFile(path.join(frontendRoot, relative), 'utf8');
const readRepo = (relative) => readFile(path.join(repoRoot, relative), 'utf8');

const dashboard = await readFrontend('src/pages/DashboardPage.tsx');
const shell = await readFrontend('src/components/Layout/AppShell.tsx');
const sidebar = await readFrontend('src/components/Layout/Sidebar.tsx');
const app = await readFrontend('src/App.tsx');
const login = await readFrontend('src/pages/LoginPage.tsx');
const roleGuard = await readFrontend('src/components/RequireAccess.tsx');
const reportPage = await readFrontend('src/features/reports/ReportsPage.tsx');
const css = await readFrontend('src/index.css');

test('monthly working-hour totals come only from real summary rows', () => {
  assert.deepEqual(monthlyWorkTotals([]), { workMinutes: 0, overtimeMinutes: 0 });
  assert.deepEqual(
    monthlyWorkTotals([{ workMinutes: 480, overtimeMinutes: 30 }, { workMinutes: 0, overtimeMinutes: 0 }, { workMinutes: 495, overtimeMinutes: 45 }]),
    { workMinutes: 975, overtimeMinutes: 75 },
  );
});

test('dashboard shows real metrics and no fabricated leave data', () => {
  assert.doesNotMatch(dashboard, /On leave|Leave data not configured/);
  assert.match(dashboard, /Early departures/);
  assert.match(dashboard, /monthlyWorkTotals/);
  assert.match(dashboard, /\/attendance\/monthly/);
  assert.match(dashboard, /Hours logged · month/);
  assert.match(dashboard, /Monthly working-hours summaries are unavailable/);
  assert.match(dashboard, /Device availability/);
  assert.match(dashboard, /Latest attendance/);
});

test('navigation is grouped, reports active state, persists collapse and exposes collapsed tooltips', () => {
  assert.match(sidebar, /role="group" aria-label=\{group\.title\}/);
  assert.match(sidebar, /<Tooltip key=\{item\.to\} text=\{item\.label\}/);
  assert.match(sidebar, /nav-active/);
  assert.match(shell, /attendance\.sidebar\.collapsed/);
  assert.match(shell, /localStorage\.setItem\(collapseKey/);
});

test('session expiry, unauthorized access and login recovery are explicit', () => {
  assert.match(app, /\/login\?reason=session-expired/);
  assert.match(app, /path="\/unauthorized"/);
  assert.match(roleGuard, /Navigate to="\/unauthorized"/);
  assert.match(login, /session-expired/);
  assert.match(login, /Your session expired/);
  assert.match(login, /autoFocus/);
  assert.match(app, /UnauthorizedPage/);
});

test('shared form controls keep labels associated with their controls', async () => {
  const forms = await readFrontend('src/components/ui/forms.tsx');
  const input = await readFrontend('src/components/ui/Input.tsx');
  assert.match(forms, /htmlFor=\{htmlFor\}/);
  assert.match(forms, /<select \{\.\.\.props\} id=\{id\}/);
  assert.match(input, /<label htmlFor=\{id\}/);
  assert.match(input, /<input \{\.\.\.props\} id=\{id\}/);
});

test('report branding remains on the print letterhead and server export limits stay documented', async () => {
  assert.match(reportPage, /report-letterhead/);
  assert.match(reportPage, /Report period:/);
  assert.match(css, /@media print/);
  const doc = await readRepo('docs/h11.7b-premium-ui.md');
  assert.match(doc, /server-generated PDF\/XLSX/i);
  assert.match(doc, /data, calculations and export semantics/i);
});

test('refined administrative pages use the shared page header and remain offline', async () => {
  const timeZones = await readFrontend('src/features/access-control/TimeZonesPage.tsx');
  const audit = await readFrontend('src/features/audit/AuditLogPage.tsx');
  assert.match(timeZones, /<PageHeader title="Access time zones"/);
  assert.match(audit, /<PageHeader title="Audit logs"/);
  for (const source of [dashboard, shell, sidebar, app, login, roleGuard, reportPage, timeZones, audit]) {
    assert.doesNotMatch(source, /https?:\/\//, 'refined UI must not reference remote assets');
    assert.doesNotMatch(source, /fonts\.googleapis|cdn\.jsdelivr|cdnjs\.cloudflare|unpkg\.com/, 'refined UI must not use a CDN');
  }
});
