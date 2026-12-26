import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { monthGrid, holidaysOn, upcomingHolidays, moveMonth } from '../src/features/workforce/holidayCalendarUtils.ts';

const frontendRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const repoRoot = path.resolve(frontendRoot, '..');
const readFrontend = (relative) => readFile(path.join(frontendRoot, relative), 'utf8');
const readRepo = (relative) => readFile(path.join(repoRoot, relative), 'utf8');
const packageJson = JSON.parse(await readFrontend('package.json'));
const viteConfig = await readFrontend('vite.config.ts');
const viteConfigJs = await readFrontend('vite.config.js');
const sidebar = await readFrontend('src/components/Layout/Sidebar.tsx');
const topBar = await readFrontend('src/components/Layout/TopBar.tsx');
const diagnostics = await readFrontend('src/pages/DiagnosticsPage.tsx');
const holidayPage = await readFrontend('src/features/workforce/HolidayCalendarsPage.tsx');
const installScript = await readRepo('installer/windows/Install-AttendanceSystem.ps1');
const installer = await readRepo('installer/AttendanceSystem.iss');
const buildScript = await readRepo('installer/build-installer.ps1');
const launcher = await readRepo('installer/windows/Launch-AttendanceSystem.ps1');
const macLauncher = await readRepo('scripts/run-macos.command');

test('application version is centralized in package metadata and used by UI and installer', () => {
  assert.equal(packageJson.version, '1.2.0');
  assert.match(viteConfig, /__APP_VERSION__: JSON\.stringify\(packageJson\.version\)/);
  assert.match(viteConfigJs, /__APP_VERSION__: JSON\.stringify\(packageJson\.version\)/);
  assert.match(sidebar, /import \{ appVersion \} from '\.\.\/\.\.\/lib\/version'/);
  assert.match(sidebar, /branding\.shortName\} v\{appVersion\}/);
  assert.match(diagnostics, /import \{ appVersion \} from '\.\.\/lib\/version'/);
  assert.match(diagnostics, /Application version.*v\$\{appVersion\}/);
  assert.doesNotMatch(sidebar, /v1\.0\b/);
  assert.doesNotMatch(diagnostics, /no version endpoint/);
  assert.match(buildScript, /packageMetadata\.version/);
  assert.match(buildScript, /\/DAppVersion=/);
  assert.match(installScript, /\[string\]\$AppVersion/);
  assert.match(installScript, /\$script:State\['version'\] = \$AppVersion/);
  assert.doesNotMatch(installScript, /installer version 1\.2\.0/);
});

test('sidebar branding is larger and header branding is limited to compact mobile layouts', () => {
  assert.match(sidebar, /<BrandLockup size=\{48\} tone="dark" \/>/);
  assert.match(sidebar, /<BrandLogo size=\{48\} \/>/);
  assert.match(topBar, /aria-label=\{`\$\{branding\.productName\} home`\} className="[^"]*lg:hidden/);
  assert.match(topBar, /<BrandLogo size=\{30\} decorative \/>/);
  assert.match(topBar, /useLicense\(admin\)/);
  assert.match(topBar, /canViewNotifications/);
});

test('holiday date utilities produce deterministic local grids, counts and upcoming order', () => {
  const january = monthGrid(2026, 1);
  assert.equal(january.dates.length, 42);
  assert.equal(january.leading, 3);
  assert.equal(january.dates[0], '2025-12-29');
  assert.equal(january.dates[20], '2026-01-18');
  assert.equal(monthGrid(2024, 2).daysInMonth, 29);
  assert.deepEqual(moveMonth(2026, 1, -1), { year: 2025, month: 12 });
  assert.deepEqual(moveMonth(2026, 12, 1), { year: 2027, month: 1 });

  const holidays = [
    { id: 'c', date: '2026-03-20', name: 'Spring day' },
    { id: 'a', date: '2026-01-01', name: 'New year' },
    { id: 'b', date: '2026-01-01', name: 'Office closed' }
  ];
  assert.deepEqual(holidaysOn(holidays, '2026-01-01').map((holiday) => holiday.name), ['New year', 'Office closed']);
  assert.deepEqual(upcomingHolidays(holidays, '2026-01-01', 2).map((holiday) => holiday.id), ['a', 'b']);
  assert.deepEqual(upcomingHolidays(holidays, '2026-01-02').map((holiday) => holiday.id), ['c']);
});

test('holiday calendar module includes calendar/list views, navigation, real counts and complete CRUD', () => {
  assert.match(holidayPage, /useQuery\(\{ queryKey: \['calendars'\]/);
  assert.match(holidayPage, /\/holiday-calendars/);
  assert.match(holidayPage, /id: 'calendar', label: 'Calendar'/);
  assert.match(holidayPage, /label: `List \(\$\{calendarHolidays\.length\}\)`/);
  assert.match(holidayPage, /Previous month/);
  assert.match(holidayPage, /Next month/);
  assert.match(holidayPage, /goToToday/);
  assert.match(holidayPage, /aria-current=\{isToday \? 'date' : undefined\}/);
  assert.match(holidayPage, /aria-pressed=\{isSelected\}/);
  assert.match(holidayPage, /Upcoming holidays/);
  assert.match(holidayPage, /calendarHolidays\.length/);
  assert.match(holidayPage, /currentShifts\.length/);
  assert.match(holidayPage, /holiday-calendars\.manage/);
  assert.match(holidayPage, /canManage && <Button variant="secondary"[^>]*onClick=\{\(\) => openAdd/);
  assert.match(holidayPage, /onClick=\{\(\) => goToMonth\(-1\)\}/);
  assert.match(holidayPage, /onClick=\{\(\) => goToMonth\(1\)\}/);
  assert.match(holidayPage, /aria-label=\{`Edit \$\{holiday\.name\}`\}/);
  assert.match(holidayPage, /aria-label=\{`Delete \$\{holiday\.name\}`\}/);
  assert.match(holidayPage, /api\.put<Holiday>/);
  assert.match(holidayPage, /api\.post<Holiday>/);
  assert.match(holidayPage, /api\.delete/);
  assert.match(holidayPage, /<ConfirmDialog/);
  assert.match(holidayPage, /requireReason=\{false\}/);
  assert.match(holidayPage, /calendars\.isLoading/);
  assert.match(holidayPage, /calendars\.isError/);
  assert.match(holidayPage, /EmptyState title="No holiday calendars"/);
  assert.doesNotMatch(holidayPage, /sample|seed|fixture/i);
  assert.doesNotMatch(JSON.stringify(packageJson.dependencies), /fullcalendar|react-day-picker|date-fns/);
});

test('installer keeps identifiers and data while presenting the AAA customer identity', () => {
  assert.match(installer, /AppId=\{\{9C1F0B44-6D2A-4D77-9F4B-2F0C1A6E8D31\}/);
  assert.match(installer, /#define AppName "AAA Attendance Management System"/);
  assert.match(installer, /#define AppShortName "AAA Attendance"/);
  assert.match(installer, /#define AppPublisher "Attendance System"/);
  assert.match(installer, /AppVerName=\{#AppShortName\} Setup/);
  assert.match(installer, /SetupIconFile=\.\.\\installer\\branding\\aaa-logo\.ico/);
  assert.match(installer, /WizardSmallImageFile=\.\.\\installer\\branding\\aaa-logo-256\.png/);
  assert.match(installer, /UninstallDisplayIcon=\{app\}\\Branding\\aaa-logo\.ico/);
  assert.match(installer, /VersionInfoVersion=\{#AppVersion\}\.0/);
  assert.match(installer, /Name: "\{autodesktop\}\\{#AppShortName\}"/);
  assert.doesNotMatch(installer, /Tasks: desktopicon/);
  assert.match(installer, /\[InstallDelete\]/);
  assert.match(installer, /\[UninstallDelete\][\s\S]*ProgramData|Database, subscription, configuration, secrets, logs and backups stay in ProgramData/);
  assert.doesNotMatch(installer, /Type: filesandordirs; Name: "\{commonappdata\}\\"[\s\S]*\[Code\]/);
  assert.match(installScript, /pre-upgrade-backup/);
  assert.match(installScript, /existing customer data is never recreated/);
});

test('installer shortcuts, launcher, icon and one-click startup are branded and safe', async () => {
  assert.match(installer, /Filename: "\{sys\}\\WindowsPowerShell\\v1\.0\\powershell\.exe"/);
  assert.match(installer, /-File ""\{app\}\\Installer\\Launch-AttendanceSystem\.ps1"" -InstallUrlFile ""\{commonappdata\}\\AttendanceSystem\\install-url\.txt"""/);
  assert.match(installer, /WorkingDir: "\{app\}"/);
  assert.match(installer, /IconFilename: "\{app\}\\Branding\\aaa-logo\.ico"/);
  assert.match(installer, /\[Run\][\s\S]*Flags: postinstall nowait skipifsilent unchecked/);
  assert.doesNotMatch(installer, /Name: "\{autodesktop\}[^"]*"; Filename: "\{app\}\\AttendanceSystem\.url"/);
  assert.match(installer, /AppShortName[\s\S]*AAA Attendance/);

  for (const service of ['AttendanceSystemPostgres', 'AttendanceSystemApi', 'AttendanceSystemWorker']) {
    assert.match(launcher, new RegExp(service));
  }
  assert.match(launcher, /install-url\.txt/);
  assert.match(launcher, /Wait-ForHealth/);
  assert.match(launcher, /90 seconds/);
  assert.match(launcher, /Start-Service/);
  assert.match(launcher, /is already in use by another application/);
  assert.match(launcher, /Verb RunAs/);
  assert.doesNotMatch(launcher, /:5000\b/);
  assert.doesNotMatch(launcher, /migrat/i);
  assert.doesNotMatch(launcher, /Remove-Item|postmaster\.pid|Stop-Service/);
  assert.doesNotMatch(launcher, /password|jwt|token|license key/i);

  assert.match(installer, /SetupIconFile=/);
  const icon = await readFile(path.join(repoRoot, 'installer/branding/aaa-logo.ico'));
  assert.equal(icon.readUInt16LE(0), 0);
  assert.equal(icon.readUInt16LE(2), 1);
  const count = icon.readUInt16LE(4);
  const sizes = [];
  for (let index = 0; index < count; index += 1) {
    const offset = 6 + index * 16;
    const width = icon.readUInt8(offset) || 256;
    const height = icon.readUInt8(offset + 1) || 256;
    assert.equal(width, height);
    sizes.push(width);
  }
  assert.deepEqual(sizes, [16, 24, 32, 48, 64, 128, 256]);
});

test('macOS launcher reports distinct failures without destructive PostgreSQL actions', () => {
  assert.match(macLauncher, /PostgreSQL connection failed/);
  assert.match(macLauncher, /Database migration failed/);
  assert.match(macLauncher, /Backend compilation failed while building the API/);
  assert.match(macLauncher, /Backend compilation failed while building the Worker/);
  assert.match(macLauncher, /API startup failed/);
  assert.match(macLauncher, /Worker startup failed/);
  assert.match(macLauncher, /postmaster\.pid/);
  assert.match(macLauncher, /does not change Homebrew services, initialize databases or delete PostgreSQL lock files/);
  assert.doesNotMatch(macLauncher, /brew services start postgresql@16\s*>/);
  assert.doesNotMatch(macLauncher, /createdb\s+"\$PG_DB"/);
  assert.doesNotMatch(macLauncher, /rm .*postmaster\.pid|killall|pkill/);
  assert.doesNotMatch(macLauncher, /DROP DATABASE|DELETE FROM|TRUNCATE/);
});
