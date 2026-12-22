import { chromium } from 'playwright-core';
import { mkdir, writeFile } from 'node:fs/promises';
import path from 'node:path';

const ROOT = path.resolve(process.cwd(), '..');
const BUILD = path.join(ROOT, 'docs', 'customer-pdf', '_build');
const SHOTS = '../../screenshots';
const OUT = path.join(ROOT, 'release', 'customer');
const VERSION = '1.2.0';
const DATE = '22 December 2026';
await mkdir(BUILD, { recursive: true });
await mkdir(OUT, { recursive: true });

const esc = (text) => text.replace(/&/g, '&amp;').replace(/</g, '&lt;');
const img = (file, caption, tall = false) => `<figure${tall ? ' class="tall"' : ''}><img src="${SHOTS}/${file}" alt="${esc(caption)}"><figcaption>${esc(caption)}</figcaption></figure>`;
const table = (headers, rows) => `<table><thead><tr>${headers.map((h) => `<th>${esc(h)}</th>`).join('')}</tr></thead><tbody>${rows.map((row) => `<tr>${row.map((cell) => `<td>${cell}</td>`).join('')}</tr>`).join('')}</tbody></table>`;
const note = (title, body, kind = '') => `<div class="callout ${kind}"><strong>${esc(title)}</strong> ${body}</div>`;

function cover(doc) {
  return `<div class="cover">
    <div class="brand"><span class="mark">A</span> Attendance System</div>
    <h1>${esc(doc.title)}</h1>
    <p class="subtitle">${esc(doc.subtitle)}</p>
    <div class="rule"></div>
    <div class="meta">
      <div><strong>Document</strong> ${esc(doc.file)}</div>
      <div><strong>Version</strong> ${VERSION} · ${DATE}</div>
      <div><strong>Audience</strong> ${esc(doc.audience)}</div>
      <div><strong>Classification</strong> Customer documentation · offline deployment</div>
    </div>
  </div>`;
}

function toc(doc) {
  return `<section class="toc">
    <h1>Contents</h1>
    <ol>${doc.sections.map((section) => `<li>${esc(section.title)}</li>`).join('')}</ol>
    <table class="doc-control">
      <tr><th>Product</th><td>Attendance System ${VERSION} (Windows customer build target; macOS development/demo launcher)</td></tr>
      <tr><th>Database</th><td>PostgreSQL 16</td></tr>
      <tr><th>Frontend</th><td>React single-page application served by the API on the same origin</td></tr>
      <tr><th>Verification</th><td>Backend, PostgreSQL and browser suites executed on an isolated environment. Hardware not physically verified.</td></tr>
      <tr><th>Status</th><td>The Windows installer candidate is prepared; Windows installation and acceptance remain <strong>pending</strong>. See the Installation Guide.</td></tr>
    </table>
    <p class="small">Product names and brands are the property of their respective owners. Hikvision and ZKTeco references describe interoperability work only; no vendor endorsement is implied.</p>
  </section>`;
}

function render(doc) {
  const body = doc.sections.map((section) => `<section class="chapter"><h1>${esc(section.title)}</h1>${section.lede ? `<p class="lede">${section.lede}</p>` : ''}${section.html}</section>`).join('\n');
  return `<!doctype html><html><head><meta charset="utf-8"><title>${esc(doc.title)}</title><link rel="stylesheet" href="../styles.css"></head><body>${cover(doc)}${toc(doc)}${body}</body></html>`;
}

const footer = `<div style="width:100%;padding:0 16mm;font-size:7.5pt;color:#94a3b8;font-family:-apple-system,'Segoe UI',Helvetica,Arial,sans-serif;display:flex;justify-content:space-between;">
  <span>Attendance System · Customer Documentation</span><span>Page <span class="pageNumber"></span> of <span class="totalPages"></span></span></div>`;

const documents = [];

documents.push({
  slug: 'Quick-Start-Guide', file: 'Quick-Start-Guide.pdf',
  title: 'Quick Start Guide', subtitle: 'From installation prerequisites to your first attendance report — the short path to a working system.',
  audience: 'System administrators, HR users and evaluators',
  sections: [
    { title: '1. System overview', lede: 'A self-hosted attendance and access-control platform that keeps working when the internet does not.', html: `
      <p>Attendance System is an offline-first application. A Windows host runs an ASP.NET Core API, a background worker and a PostgreSQL database; the browser loads a single-page application from the same origin. Device data is pulled by the worker, processed into daily attendance summaries, and exposed through dashboards, reports and a realtime monitoring view.</p>
      <div class="kpi-row"><div class="kpi"><span>Core data</span><strong>PostgreSQL 16</strong></div><div class="kpi"><span>Services</span><strong>API + Worker</strong></div><div class="kpi"><span>Clients</span><strong>LAN browser</strong></div></div>
      ${img('01-login-dashboard.png', 'Operations dashboard with attendance KPIs, device health and realtime state.')}
      <h2>What works in this release</h2>
      <ul><li>Installation-time-zone attendance processing across day and overnight shifts.</li>
      <li>Employee, department, shift, punch-policy and holiday management.</li><li>Hikvision ISAPI device integration (code-level; physical devices not yet verified).</li>
      <li>Role-based access, licence enforcement, encrypted device credentials, backup and restore.</li><li>First-run setup wizard, reports in Excel and PDF, audit history and diagnostics.</li></ul>
      ${note('Important limitation', 'ZKTeco TCP read-only attendance pull is implemented (16/40-byte records); ZKTeco PUSH/ADMS and vendor SDK writes remain unsupported. Physical Hikvision and ZKTeco devices have not been verified. Do not promise production go-live on hardware until the acceptance tests in the Hardware Compatibility document are completed.', 'warn')}` },
    { title: '2. Installation prerequisites', lede: 'Prepare the host before running the installer or services.', html: `
      <h2>Server host</h2>
      <ul><li>Windows 10/11 or Windows Server 2019 or later, 64-bit, 4 GB RAM minimum (8 GB recommended).</li>
      <li>Self-contained .NET 8 applications are bundled; no separate .NET runtime installation is required.</li>
      <li>PostgreSQL 16.16 is bundled and initialized by the installer; no separate PostgreSQL installation is required.</li>
      <li>Fixed private LAN address; no inbound internet access is required.</li><li>Administrator rights for the one-time installation and service registration.</li></ul>
      <h2>Client browsers</h2>
      <p>A current Chromium-based browser, Microsoft Edge or Safari on the same local network. Mobile browsers can use the responsive layout over the LAN.</p>
      <h2>Before you begin</h2>
      <ul><li>Decide the installation time zone (for example <span class="mono">Asia/Karachi</span>).</li>
      <li>Record the PostgreSQL host, port, database and role in a protected location.</li>
      <li>Have the licence file (if issued) and the device network details ready.</li></ul>
      ${note('Installer status', 'The offline installer source is prepared for version 1.2.0 and bundles PostgreSQL 16.16 and the VC++ runtime, but the executable was not compiled or executed in this macOS environment. Compile it on Windows or with the GitHub Actions workflow and complete the Windows acceptance checklist before customer delivery. Treat Windows runtime support as unverified until then.')}` },
    { title: '3. First login', lede: 'Owner activation, one-time administrator signup and company setup.', html: `
      <p>The first run is a single onboarding flow. The software owner activates the six-month subscription with the confidential activation credential; until that succeeds, administrator signup is refused. The customer then creates the only public administrator account, and public signup closes permanently. The one-time signup is accepted only from the server itself.</p>
      <h2>Order of steps</h2>
      <ol><li>Open the application URL, for example <span class="mono">http://SERVER_IP:5000</span>, on the server. It opens the activation screen.</li>
      <li>The owner enters the masked activation credential.</li>
      <li>Create the administrator account with a strong password of 12+ characters.</li>
      <li>Enter the company name and installation time zone and open the dashboard.</li></ol>
      <p>For all later visits, sign in with the administrator username and password. The subscription is checked by the backend; if it has expired you are taken to the renewal screen.</p>
      ${img('01-login.png', 'Sign-in page. Credentials are validated against the local database only.')}
      ${note('Security', 'Passwords are stored as one-way hashes. Login throttling and token-version invalidation are enabled. Do not share administrator accounts; create named users with the least role they need.', 'warn')}` },
    { title: '4. Owner activation and renewal', lede: 'The software owner activates a six-month subscription; the customer never receives the activation credential.', html: `
      <p>Attendance System is proprietary commercial software. The subscription term is <strong>six calendar months</strong> with a default <strong>seven-day grace period</strong>. Activation is performed by the software owner using a confidential, reusable credential. The customer never receives that credential. Only a salted BCrypt hash is stored on the server; the plaintext is never placed in source code, the browser bundle, an API response, a log or the database.</p>
      <h2>First installation</h2>
      <ol><li>The installer opens the application at <span class="mono">/onboarding</span> on the local server.</li>
      <li>The software owner enters the confidential activation credential in the masked field. The backend verifies the hash and creates the six-month subscription.</li>
      <li>The customer creates the one-time administrator account. Signup is accepted only from the server itself and is permanently disabled after the first administrator exists.</li>
      <li>The customer sets the company name and installation time zone and opens the dashboard.</li></ol>
      ${img('f01-owner-activation.png', 'Owner activation screen: product, machine ID, masked credential and provider contacts.', true)}
      ${img('f02-administrator-signup.png', 'One-time administrator signup, available only after activation.', true)}
      <h2>Normal login and renewal reminders</h2>
      <p>Username and password are verified first, then the backend checks the subscription. An active subscription opens the dashboard. A renewal reminder begins 15 days before expiry. During the seven-day grace period the notice can be dismissed and normal work continues.</p>
      ${img('f06-fifteen-day-warning.png', 'Fifteen-day renewal reminder on the dashboard.')}
      ${img('f07-grace-period.png', 'Grace-period banner. It can be dismissed for the session; management still works until grace ends.')}
      <h2>Expired subscription and renewal</h2>
      <p>After grace, the backend rejects management writes and remote door commands. On the next successful sign-in the user is taken to the professional renewal screen, not to signup. The owner enters the same confidential credential. An expired subscription extends six calendar months from the renewal date; an early renewal extends from the existing expiry date. Duplicate submissions are ignored, the session stays signed in and the dashboard opens automatically.</p>
      ${img('f08-subscription-expired-renewal.png', 'Renewal screen with branding, expiry, verified account, data-safety notice, masked credential, provider contacts and permitted reports.', true)}
      <table><thead><tr><th>State</th><th>What you see and can do</th></tr></thead><tbody>
        <tr><td>Active</td><td>Normal login; expiry date and remaining days on the dashboard and License page.</td></tr>
        <tr><td>Warning (15 days)</td><td>Renewal reminder with the remaining days and a link to the renewal screen.</td></tr>
        <tr><td>Grace (7 days)</td><td>Normal management continues; the notice can be dismissed.</td></tr>
        <tr><td>Expired</td><td>Restricted mode: management writes and remote door commands are rejected. Historical attendance, reports, backups, renewal and passive attendance ingestion remain available.</td></tr>
        <tr><td>Clock rollback</td><td>Restricted until the server clock is corrected; activation and renewal are refused.</td></tr></tbody></table>
      ${note('Existing signed licenses', 'Installations that already hold a previously issued .lic file can still import it from the collapsible Existing installation section on the login page. A valid signed license and an owner subscription coexist; the later expiry is effective.')}
      ${note('Door safety', 'A subscription expiry never changes a physical door state automatically.')}
      ${note('Security limits', 'The installation is fully offline. A local administrator controls the machine and can tamper with the database, hash file or clock, so absolute tamper prevention is not claimed. Use a long, unique owner credential and rotate it if exposure is suspected.', 'warn')}` },
    { title: '5. Setup wizard', lede: 'Nine guided steps write real configuration and survive a refresh or service restart.', html: `
      <p>Open <strong>First-run setup</strong> from the Administration group. Each completed step is persisted on the server, so the wizard resumes at the next step after a browser refresh or an API restart. Back navigation is always available.</p>
      <table><thead><tr><th>Step</th><th>What to provide</th><th>Notes</th></tr></thead><tbody>
        <tr><td>1. Company</td><td>Company name</td><td>Required; displayed in the header and reports.</td></tr>
        <tr><td>2. Time zone</td><td>IANA or Windows identifier</td><td>Attendance dates and shift boundaries use this zone.</td></tr>
        <tr><td>3. Licence</td><td>Activate now or continue</td><td>Activation can be completed later.</td></tr>
        <tr><td>4. Department</td><td>First department name</td><td>Required; double submission is prevented.</td></tr>
        <tr><td>5. Shift</td><td>Name, start, end, working days</td><td>Working days use 0 = Sunday.</td></tr>
        <tr><td>6. Punch policy</td><td>Default policy</td><td>Choose an existing policy.</td></tr>
        <tr><td>7. Employee</td><td>Code, name, department, shift</td><td>Code must match the device badge number.</td></tr>
        <tr><td>8. Device</td><td>Name and network address</td><td>Hardware credentials are optional.</td></tr>
        <tr><td>9. Finish</td><td>Complete setup</td><td>Completion is stored and the dashboard opens.</td></tr></tbody></table>
      ${img('17-setup-sprint-d.png', 'Setup wizard, Company step. Progress is stored server-side.')}
      ${note('Validation', 'Empty required fields are rejected with a message and the wizard does not advance. Use <em>Skip for now</em> only where the step is optional.')}` },
    { title: '6. Employee creation', lede: 'Create the people whose punches will be processed.', html: `
      <ol><li>Open <strong>Employees</strong> and select <strong>Add employee</strong>.</li>
      <li>Enter the employee code exactly as it will appear on the device and the full name.</li><li>Assign a department and shift, and optionally an access level and punch policy.</li><li>Save. The employee appears in the directory immediately.</li></ol>
      ${img('02-employees.png', 'Employee directory with search, pagination, editing and deactivation.')}
      <p>Deactivation preserves historical attendance and access events. Employees with history are never hard-deleted. A reason is required for deactivation and is written to the audit log.</p>
      ${note('Biometrics', 'Fingerprint and face templates are never stored in this application. Enrol them on the device itself; this system synchronizes the user record and card reference only.')}` },
    { title: '7. Device configuration', lede: 'Register a reader, then use the drawer to manage credentials, diagnostics and synchronization.', html: `
      <p>Open <strong>Devices</strong> and select <strong>Add device</strong>. Provide the name, manufacturer, model, serial number, address or hostname, port, protocol, device time zone, timeout, sync interval and enabled state. Credentials are write-only and encrypted at rest.</p>
      ${img('08-devices.png', 'Device list with status and quick actions.')}
      <p>Use <strong>Manage</strong> for the seven tabs: Configuration, Credentials, Capabilities, Diagnostics, Synchronization, Employees and Event history. The <strong>Edit</strong> action reuses the create form and prefills the current configuration. Leaving credential fields blank during an edit preserves the stored encrypted credentials.</p>
      ${img('20-device-edit.png', 'Edit device drawer. Existing credentials are never displayed.')}
      ${note('Network policy', 'Private, loopback and link-local addresses are accepted by default. Public internet addresses require an explicit administrator decision and are rejected in the default configuration.')}` },
    { title: '8. Attendance monitoring', lede: 'Daily, monthly and calendar views come from processed summaries, not raw device traffic.', html: `
      <p>Open <strong>Attendance</strong> and choose a date. The daily view shows first in, last out, worked minutes, late and early minutes, overtime and status. Filters cover department, status and employee.</p>
      ${img('03-attendance-daily.png', 'Daily attendance with status filters.')}
      <p>The monthly view aggregates recorded, present, absent, late, incomplete and half days, plus totals. The calendar shows a single employee day by day. Recompute is an administrator action and is idempotent: unchanged results produce no duplicate events.</p>
      ${img('04-attendance-monthly.png', 'Monthly attendance totals and export controls.')}
      ${note('Missing punches', 'Incomplete pairs are reported as incomplete rather than guessed. Quarantine holds events whose employee code cannot be matched until an administrator maps them.')}` },
    { title: '9. Report export', lede: 'Reports remain available in read-only licence mode.', html: `
      <ol><li>Open <strong>Reports</strong> and choose a report type and date range.</li><li>Preview the rows and totals.</li><li>Export to Excel (XLSX) or PDF.</li></ol>
      ${img('12-reports.png', 'Report preview with Excel and PDF export.')}
      <p>Report ranges are limited to 367 calendar days and the preview is paginated. Exported files are generated on the server and never include device passwords.</p>` },
    { title: '10. Backup basics', lede: 'Back up the database and the credential key together.', html: `
      <p>Create a verified backup from the Diagnostics or backup endpoint, or schedule the configured backup cron. Each backup records metadata. A backup is only useful together with the installation device-credential key file: without that key, restored device credentials cannot be decrypted.</p>
      <ul><li>Keep at least three recent backups on separate media.</li><li>Store the credential key separately from the database backup, in protected storage.</li>
      <li>Test a restore into a separate database before relying on the procedure.</li></ul>
      ${note('Do not', 'Never copy the key file into a shared folder, email it, or store it beside the backup on the same unprotected disk.')}` },
    { title: '11. Known limitations and next steps', html: `
      <table><thead><tr><th>Area</th><th>Status in this release</th></tr></thead><tbody>
        <tr><td>Windows installer executable</td><td><strong>Not compiled or verified.</strong> Manual lab deployment only.</td></tr>
        <tr><td>Hikvision hardware</td><td>ISAPI implementation present; no physical device verification, no biometric enrolment over ISAPI.</td></tr>
        <tr><td>ZKTeco</td><td>Read-only TCP attendance pull implemented (16/40-byte records); PUSH/ADMS, vendor SDK writes and physical acceptance remain outstanding.</td></tr>
        <tr><td>Access-schedule authoring</td><td>Not implemented. The capability flag is informational only.</td></tr>
        <tr><td>Leave records</td><td>Not implemented; approved leave is never inferred.</td></tr></tbody></table>
      <p>Next: complete the acceptance matrix, verify hardware in a lab, then compile and test the Windows installer. This release is not certified for production go-live.</p>` }
  ]
});

documents.push({
  slug: 'User-Manual', file: 'User-Manual.pdf',
  title: 'User Manual', subtitle: 'Complete operational reference for every implemented module, workflow, permission and known limitation.',
  audience: 'Administrators, HR officers, guards and support engineers',
  sections: [
    { title: '1. About this manual', lede: 'What this release includes and how to read the permission tables.', html: `
      <p>This manual documents the behaviour of Attendance System ${VERSION} as implemented and tested in the current repository. It covers the web application, roles, attendance processing, devices, access control, reports and administrative settings. It deliberately does not describe features that are absent.</p>
      <h2>Conventions</h2>
      <ul><li><strong>Bold</strong> text names a screen element.</li><li><span class="mono">Monospace</span> text is a value, identifier or path.</li>
      <li>Roles are <strong>admin</strong>, <strong>hr</strong> and <strong>guard</strong>.</li><li>“Read-only mode” means an expired, missing or clock-rollback licence policy.</li></ul>
      ${note('Scope', 'Hardware behaviour is code-level only unless the Hardware Compatibility document states otherwise. The Windows installer is not verified.')}` },
    { title: '2. Roles and permissions', lede: 'Every API route enforces a server-side policy; the navigation hides what a role cannot use.', html: `
      ${table(['Capability', 'Admin', 'HR', 'Guard'], [
        ['Dashboard, live monitoring, attendance views, reports', 'Yes', 'Yes', 'Yes'],
        ['Employees, departments, shifts, punch policies, holidays', 'Yes', 'Yes', 'No'],
        ['Device list and door events', 'Yes', 'No', 'Yes'],
        ['Create/edit devices, credentials, diagnostics, sync', 'Yes', 'No', 'No'],
        ['Access levels, time zones, overrides', 'Yes', 'Levels/overrides: yes; time zones: no', 'No'],
        ['Alarm acknowledge and resolve', 'Yes', 'Yes', 'Yes'],
        ['Audit log, users, settings, licence, diagnostics, setup', 'Yes', 'No', 'No'],
        ['Remote door unlock', 'Yes', 'No', 'Yes (subject to policy and licence)']])}
      ${note('Defence in depth', 'Hiding a button is not a security control. Restricted API calls return 403 and are rejected even if the request is crafted manually.')}` },
    { title: '3. Signing in and session handling', html: `
      <p>Sign in with a named account. The API issues a signed token with an expiry; the browser stores it locally and attaches it to every request. A 401 response clears the session and returns to the login page.</p>
      <ul><li>Changing a password or deactivating a user increments the token version, invalidating existing sessions.</li>
      <li>Repeated failed logins are throttled.</li><li>The top bar shows the server connection state and licence state.</li></ul>
      ${img('01-login.png', 'Login screen.')}` },
    { title: '4. Navigation and dashboard', html: `
      <p>The sidebar is grouped into Overview, Workforce, Access control, Analytics and Administration. Groups with no visible items for the current role are hidden. Collapse the sidebar for more table width.</p>
      ${img('19-dashboard-after-setup.png', 'Dashboard after a completed setup.')}
      <p>Dashboard KPIs are calculated by a server-side aggregation over all summaries in the selected range, not from a single page of rows. Present counts include present, late and half-day statuses. The seven-day trend uses the same aggregate, so totals stay accurate beyond 100 records.</p>
      <h2>Realtime</h2>
      <p>SignalR streams use the authenticated session. The dashboard shows <strong>Live</strong> when the attendance hub is connected, <strong>Reconnecting</strong> during automatic retry and <strong>Offline</strong> when the connection stops. Reconnection is automatic after a network or service interruption.</p>` },
    { title: '5. Live monitoring', html: `
      <p>Live monitoring shows device state and recent punch and access activity, refreshed by realtime events and periodic queries. Use it to confirm that a reader is reporting before investigating attendance discrepancies.</p>
      ${img('13-diagnostics.png', 'Diagnostics view. Worker heartbeat, database, migration, outbox and disk state are shown.')}` },
    { title: '6. Employees', html: `
      <p>The directory supports search, pagination, active/inactive filtering, creation, editing and deactivation. Employee codes must be unique and should match the badge number on the device.</p>
      <ol><li><strong>Add employee</strong>: code, full name, optional department, shift, access level and punch policy.</li>
      <li><strong>Edit</strong>: change ordinary fields; history is preserved.</li>
      <li><strong>Deactivate</strong>: requires a reason; sets status to inactive and retains all attendance and access history.</li></ol>
      ${img('02-employees.png', 'Employee directory.')}
      ${note('Deletion', 'Employees are not hard-deleted. Historical attendance must remain attributable and auditable.')}` },
    { title: '7. Departments and shifts', html: `
      <p>Departments group employees for filtering and reporting. Shifts define a name, start and end time, grace minutes, break deduction, half-day threshold, working days and an optional holiday calendar.</p>
      <ul><li>Working days use ISO-like numbers where 0 is Sunday and 6 is Saturday.</li>
      <li>Overnight shifts are supported: an end time earlier than the start time crosses midnight.</li>
      <li>Shift boundaries are converted from the installation time zone to UTC; attendance dates are derived in the installation zone.</li></ul>
      <p>Deactivating a shift does not rewrite historical summaries. Employees without a shift are never marked absent.</p>` },
    { title: '8. Punch policies and holiday calendars', html: `
      <p>Punch policies decide how raw punches are paired: two-punch, four-punch or infinite-punch, with direction-aware pairing and positional fallback. Configuration includes the duplicate window, maximum punches per day, incomplete-punch handling, break deduction and default status.</p>
      <p>The employee policy is resolved from the employee, then the department, then the global default. Holiday calendars define non-working dates per calendar; scheduled working days and holidays are respected by absence calculation.</p>
      ${note('Idempotency', 'Recomputing an unchanged day does not create duplicate summaries or outbox events.')}` },
    { title: '9. Attendance views', html: `
      <h2>Daily</h2><p>Filter by date, department, status and employee. Columns include first in, last out, work and break minutes, late and early minutes, overtime and status.</p>
      ${img('03-attendance-daily.png', 'Daily attendance.')}
      <h2>Monthly</h2><p>Aggregates per employee for a calendar month and supports Excel export.</p>
      ${img('04-attendance-monthly.png', 'Monthly attendance.')}
      <h2>Calendar</h2><p>Shows a single employee day by day, including status and totals.</p>
      ${img('05-attendance-calendar.png', 'Employee attendance calendar.')}
      <p>Status vocabulary: present, late, absent, incomplete, half_day. Early departure, overtime and break minutes are additive fields, not separate statuses.</p>` },
    { title: '10. Punch processing and quarantine', html: `
      <p>Punches arrive from device synchronization with a deterministic event key. A database uniqueness constraint and a per-device advisory lock prevent double processing. Unmatched employee codes are quarantined rather than discarded or silently assigned.</p>
      <p>Administrators can map a quarantined event to an employee and reprocess it. Mapping is idempotent and audited; repeating the same mapping does not create a second punch.</p>
      ${img('06-quarantine.png', 'Quarantine list.')}
      ${img('07-quarantine-map.png', 'Mapping a quarantined event to an employee.')}` },
    { title: '11. Devices and credentials', html: `
      <p>Devices are configured with name, brand, model, serial number, address or hostname, port, protocol, device time zone, timeout, sync interval and enabled state. The list shows status and last synchronization; the drawer exposes seven tabs.</p>
      ${img('09-device-details.png', 'Device drawer, configuration tab.')}
      <h2>Editing</h2><p><strong>Edit</strong> is available from the device card and the configuration tab. It loads the current values into the same form used for creation. Saving calls <span class="mono">PUT /api/v1/devices/{id}</span>. Validation prevents empty names or addresses and duplicate address/port pairs.</p>
      <h2>Credentials</h2><p>Usernames, passwords and communication keys are write-only. They are encrypted with AES-GCM under an installation key file. API responses never contain them, and audit entries record only whether a value exists. A configuration-only edit with blank credential fields preserves the encrypted values byte for byte.</p>
      <h2>Synchronization</h2><p>Each device has a persisted cursor, per-device interval, exponential backoff and failure isolation. A failing device does not block other devices. Manual synchronization requires confirmation and a reason.</p>` },
    { title: '12. Doors and access control', html: `
      <p>Doors represent physical entry points and link to one or more devices. Door status and recent events are read-only; unlock and lock actions require confirmation, a reason, the correct role, licence permission, driver capability and an anti-repeat window. Every command is audited.</p>
      <h2>Access levels</h2><p>An access level combines doors and an optional time zone. Assign it to employees; the picker is searchable.</p>
      ${img('10-access-levels.png', 'Access levels with employee picker.')}
      <h2>Time zones and overrides</h2><p>Access time zones define weekly schedules and holidays. Employee overrides allow or deny a specific door for a validity window with a reason. The decision service evaluates overrides, level, weekly schedule and holiday state.</p>
      ${note('Hardware caveat', 'Access-schedule authoring and push are not implemented. The capability flag is informational; do not configure a device expecting schedule templates to be written.')}` },
    { title: '13. Alarms and event history', html: `
      <p>Forced-open, held-open and similar device events raise alarms. Guards, HR and administrators can acknowledge and resolve alarms with a reason; the action is audited. Event history shows result, employee, door, time and reason.</p>
` },
    { title: '14. Reports and exports', html: `
      <p>Available report types: daily, monthly, late, absent, overtime, access log, denied access and movement. Choose a range of up to 367 days, preview the paginated rows and export to XLSX or PDF. Reports remain available in read-only licence mode.</p>
      ${img('12-reports.png', 'Report preview and exports.')}
      ${note('Data scope', 'Report exports contain operational data. Store and share them according to your organisation’s privacy policy.')}` },
    { title: '15. Audit log', html: `
      <p>Administrators can review audit entries for configuration, employee, device, licence, access and door operations. Entries record actor, action, entity, timestamp and a structured detail payload. Credentials and raw device responses are deliberately excluded.</p>` },
    { title: '16. Users and system settings', html: `
      <p>Administrators create users with a role and can deactivate them. The last active administrator cannot be deactivated or demoted. Password and session changes invalidate existing tokens.</p>
      <p>System settings cover company name, installation time zone, default punch policy and shift, finalization cron, catch-up days, licence warning days, backup cron, backup directory and retention, device sync interval and initial lookback.</p>
      <p>Vendor branding (provider name, support email/phone, WhatsApp, website and renewal instructions) is configured by the supplier in the application configuration and shown on the activation and renewal screens. Empty contact fields are hidden.</p>` },
    { title: '17. Commercial subscription and read-only mode', html: `
      <p>Attendance System is licensed under a proprietary commercial agreement. The subscription term is six calendar months with a default seven-day grace period. The software owner activates and renews it with a confidential, reusable credential. Only a salted BCrypt hash of that credential is stored, in a protected local file; the plaintext is never stored in the database, logs, API responses or browser code.</p>
      <h2>Activation</h2>
      <p>On a new installation the application opens the owner activation screen. The owner enters the credential; the backend verifies it and creates the subscription. Administrator signup is then available once, from the server itself, and public signup closes permanently. The customer sets the company name and time zone and opens the dashboard.</p>
      ${img('f01-owner-activation.png', 'Owner activation screen.', true)}
      <h2>Lifecycle</h2>
      ${table(['State', 'Behaviour'], [
        ['Active', 'Normal operation; expiry date and remaining days are shown.'],
        ['Warning', 'Renewal reminder begins 15 days before expiry.'],
        ['Grace', 'Up to 7 days after expiry; normal management continues and the notice can be dismissed.'],
        ['Expired', 'Restricted mode. Reports, backups, historical attendance, renewal and passive ingestion remain available; management writes and remote door commands are rejected.'],
        ['Clock rollback', 'Restricted until the server clock is corrected; activation and renewal are refused.']])}
      ${img('f06-fifteen-day-warning.png', 'Fifteen-day renewal reminder.')}
      ${img('22-licence-restricted.png', 'Read-only mode after subscription expiry.')}
      <h2>Renewal</h2>
      <p>After signing in, an expired user is taken to the renewal screen. The owner enters the same credential. An expired subscription extends six calendar months from the renewal date; an early renewal extends from the existing expiry date. Duplicate submissions are ignored, the renewal is recorded in the audit log, the session remains signed in and the dashboard opens automatically.</p>
      ${img('f08-subscription-expired-renewal.png', 'Professional renewal screen with masked owner credential and permitted report access.', true)}
      <p>Existing installations with a previously issued signed <span class="mono">.lic</span> file can still import it from the collapsible <em>Existing installation</em> section on the login page. A valid signed license and an owner subscription coexist; the later expiry is used.</p>
      ${note('Security', 'Never configure a private signing key on a customer server. The application does not accept one. There is no remote kill switch, hidden remote access, automatic data deletion or mandatory internet connection. The installation is offline and customer-controlled: a local administrator can tamper with the machine, clock, database or hash file, so absolute tamper prevention is not claimed. Use a long unique credential and rotate it if exposure is suspected.', 'warn')}` },
    { title: '18. Diagnostics', html: `
      <p>Diagnostics reports database connectivity, pending migrations, migration state, worker heartbeat, outbox backlog, disk space, backup metadata and licence state. Use it first when the dashboard shows stale data.</p>
      ${img('13-diagnostics.png', 'Diagnostics.')}` },
    { title: '19. First-run setup wizard', html: `
      <p>The wizard is documented step by step in the Quick Start Guide. Progress is persisted on the server and resumes after refresh or an API restart. Completion stores a timestamp and returns to the dashboard.</p>
      ${img('18-setup-device.png', 'Setup wizard, device step.')}` },
    { title: '20. Known limitations', html: `
      <table><thead><tr><th>Limitation</th><th>Impact</th></tr></thead><tbody>
        <tr><td>Windows installer acceptance pending</td><td>Candidate prepared; Windows execution still required.</td></tr>
        <tr><td>Hikvision physical verification pending</td><td>Do not claim production hardware readiness.</td></tr>
        <tr><td>ZKTeco physical acceptance pending</td><td>Read-only TCP implemented; do not claim PUSH/ADMS or verified hardware.</td></tr>
        <tr><td>Biometric enrolment over ISAPI not implemented</td><td>Enrol on the device; the app stores no templates.</td></tr>
        <tr><td>Access-schedule template authoring not implemented</td><td>Configure schedules on the device.</td></tr>
        <tr><td>Leave records absent</td><td>Approved leave is never inferred.</td></tr>
        <tr><td>Single-host deployment</td><td>No clustering or horizontal scale-out.</td></tr></tbody></table>
      ${note('Support rule', 'If a feature is not in this manual, treat it as unavailable. Do not infer functionality from menu names or capability flags.')}` },
    { title: '21. Troubleshooting', html: `
      <table><thead><tr><th>Symptom</th><th>Check</th></tr></thead><tbody>
        <tr><td>Login fails</td><td>API health, database connectivity, account active state, throttling.</td></tr>
        <tr><td>Dashboard empty</td><td>Installation time zone, employee shift assignment, whether summaries exist for the date.</td></tr>
        <tr><td>Device offline</td><td>Address/port reachability, credentials, diagnostics code, device enabled state.</td></tr>
        <tr><td>401/403 responses</td><td>Session expiry versus role restriction versus licence read-only.</td></tr>
        <tr><td>402 responses</td><td>Licence restricted; reports and renewal remain available.</td></tr>
        <tr><td>Restored device credentials fail</td><td>Restore the original installation key file; never regenerate it.</td></tr>
        <tr><td>Wizard does not advance</td><td>Read the validation message; verify API health and licence state.</td></tr></tbody></table>` }
  ]
});

documents.push({
  slug: 'Installation-Guide', file: 'Installation-Guide.pdf',
  title: 'Installation Guide', subtitle: 'Windows deployment, PostgreSQL, services, networking, backup, recovery, upgrades and troubleshooting.',
  audience: 'IT administrators and deployment engineers',
  sections: [
    { title: '1. Scope and verification status', lede: 'Read this before planning any deployment.', html: `
      <p>This guide describes a supported Windows deployment of the Attendance System services and PostgreSQL 16. The application binaries, SPA assets and database migrations exist. The <strong>Inno Setup installer executable has not been compiled or verified</strong> in this release, and the Windows runtime has not been validated end to end. The macOS launcher is a development/demo tool and is not a customer installer.</p>
      ${note('Do not claim production readiness', 'Windows publication artifacts are stale until the next release sprint. Use this guide for a controlled lab deployment only.')}
      <h2>Components</h2>
      ${table(['Component', 'Role'], [['AttendanceSystem.Api', 'HTTP API, SPA hosting, SignalR hubs, health endpoint'], ['AttendanceSystem.Worker', 'Device polling, attendance finalization, outbox dispatch'], ['PostgreSQL 16', 'System of record'], ['Browser SPA', 'Served by the API from wwwroot']])}` },
    { title: '2. Deployment topologies', html: `
      <h2>Single host (supported design)</h2><p>API, worker and PostgreSQL on one Windows machine in the local network. This is the simplest and only documented topology. Clients access the host over the LAN.</p>
      <h2>Separate database host</h2><p>Supported by configuration, but firewall, TLS and backup responsibilities move to the database host. Test latency and connection limits before use.</p>
      ${note('Not supported', 'Clustering, load balancing, multiple active workers against independent cursors, or exposing the API directly to the internet.')}` },
    { title: '3. Windows prerequisites', html: `
      <ul><li>Windows 10/11 or Windows Server 2019+ (64-bit).</li><li>4 GB RAM minimum, 8 GB recommended; 20 GB free disk plus backup capacity.</li>
      <li>.NET 8 runtime (or the self-contained publication, which does not require a shared runtime).</li>
      <li>PostgreSQL 16 with the <span class="mono">psql</span>, <span class="mono">pg_dump</span> and <span class="mono">pg_restore</span> client tools on the service host.</li>
      <li>A dedicated Windows service account with read access to the application directory and secrets.</li>
      <li>Administrator rights for service registration and firewall changes.</li></ul>
      <h2>Build prerequisites (only if compiling)</h2><p>.NET 8 SDK, Node.js 20+ and npm, Inno Setup 6 for the installer script. The repository includes the installer source but not a compiled executable.</p>` },
    { title: '4. PostgreSQL installation and database', html: `
      <ol><li>Install PostgreSQL 16 and set a strong password for the <span class="mono">postgres</span> superuser.</li>
      <li>Create a dedicated application role and database. Do not run the application as the superuser.</li>
      <li>Confirm local connections on port 5432 and restrict remote access to the application host.</li>
      <li>Store the role password in protected configuration, never in source control.</li></ol>
      <p class="mono">CREATE ROLE attendance_app LOGIN PASSWORD '&lt;strong-password&gt;';<br>CREATE DATABASE attendance OWNER attendance_app;</p>
      <h2>Connection string</h2><p class="mono">Host=localhost;Port=5432;Database=attendance;Username=attendance_app;Password=&lt;password&gt;</p>
      ${note('Least privilege', 'The role owns only the application database. Backups need read access; restores are performed by an administrator.')}` },
    { title: '5. Application deployment', lede: 'Manual procedure until the installer is compiled and verified.', html: `
      <ol><li>Copy the published API and Worker output to a versioned directory, for example <span class="mono">C:\\Attendance\\app</span>.</li>
      <li>Copy the built SPA assets into the API <span class="mono">wwwroot</span> directory.</li>
      <li>Create a protected configuration file outside the web root for the connection string, JWT key, optional legacy licence public key, hardware ID and credential-key path.</li>
      <li>Run the setup tool: <span class="mono">AttendanceSystem.Setup.exe migrate</span>, then <span class="mono">configure-defaults</span>.</li>
      <li>Provision the owner activation credential interactively: <span class="mono">AttendanceSystem.Setup.exe owner-credential set</span>. It writes only a BCrypt hash to <span class="mono">%ProgramData%\\AttendanceSystem\\secrets\\owner-credential.hash</span> with restrictive permissions. Never pass the credential on the command line and never send it to the customer.</li>
      <li>Register the API and Worker as Windows services (for example with <span class="mono">sc.exe create</span>), using the service account and the protected configuration environment.</li>
      <li>Start both services and confirm <span class="mono">http://HOST:5000/health</span> returns Healthy. Open <span class="mono">/onboarding</span>: the owner enters the credential, the customer creates the one-time administrator, and company setup completes.</li></ol>
      ${note('Installer status', 'The offline Inno Setup source is complete: it bundles PostgreSQL 16.16 x64 and the VC++ runtime, creates the database and applies all migrations, generates protected database/JWT/device secrets, registers automatic PostgreSQL/API/Worker services, opens /onboarding, ships only the owner BCrypt hash under ProgramData, preserves the database, subscription and encryption keys during repair/upgrade and by default during uninstall, and now creates a verified pre-upgrade database backup before migrations. The executable itself has not been compiled or executed in this macOS environment; build it on Windows or with the provided workflow and complete the Windows acceptance checklist.')}
      ${note('Owner credential hash', 'The hash is a verifier, not plaintext, but it is still sensitive. Protect it with SYSTEM/Administrators-only permissions and use a long unique passphrase. A local administrator can replace the file, which is one of the documented offline limitations.', 'warn')}` },
    { title: '6. Configuration reference', html: `
      ${table(['Setting', 'Purpose'], [
        ['ConnectionStrings:Default', 'PostgreSQL connection string'],
        ['Jwt:Key', 'Token signing secret, at least 32 bytes, unique per installation'],
        ['Jwt:Issuer / Audience', 'Token scope'],
        ['License:PublicKeyPem', 'Optional legacy vendor public key used to verify signed .lic files (never a private key)'],
        ['License:ProductName / WarningDays', 'Product name and renewal warning window (15 days)'],
        ['License:GraceDays', 'Owner-approved grace period; default 7. Set to 0 only with the owner’s explicit approval'],
        ['License:OwnerCredentialHashPath', 'Protected BCrypt hash file used for owner activation and renewal'],
        ['License:AllowRemoteSignup', 'Keep false; allows the one-time signup from a non-loopback address only when deliberately enabled'],
        ['License:HardwareId', 'Optional fixed hardware ID for controlled environments'],
        ['Security:DeviceCredentialKeyPath', 'Protected path of the AES-GCM credential key file'],
        ['Cors:AllowedOrigins', 'Only needed when the SPA is served from a different origin'],
        ['Vendor:*', 'Provider name, support email/phone, WhatsApp, website and renewal instructions shown to customers'],
        ['Outbox', 'Poll interval, batch size, retries and retention']])}
      ${note('Secrets', 'Keep JWT and database secrets in a protected file or environment store readable only by the service account. Do not embed secrets in the installer or launcher.')}` },
    { title: '7. Services and startup order', html: `
      <ol><li>PostgreSQL must be running and accepting connections.</li><li>The API applies no migrations automatically at startup; run the setup tool during deployment.</li>
      <li>Start the API, confirm health, then start the Worker.</li><li>If the Worker starts first it waits and retries; do not rely on this for production ordering.</li></ol>
      <p>The Worker performs finalization on the configured cron, catches up after downtime and never finalizes a day before its latest shift end.</p>` },
    { title: '8. Firewall and network exposure', html: `
      <ul><li>Allow inbound TCP 5000 (or the configured HTTPS port) only from the local management subnet.</li>
      <li>Allow PostgreSQL 5432 only from the application host; never from client workstations.</li>
      <li>Allow outbound traffic to device addresses on the device protocol port (usually 80/443 for ISAPI).</li>
      <li>Do not expose the API, database or device network to the public internet.</li></ul>
      ${note('TLS', 'For production use, terminate HTTPS with a trusted certificate and enable HTTPS redirection. Do not use the development HTTP URL across untrusted networks.')}` },
    { title: '9. Local network, Mac and mobile access', html: `
      <p>Clients on the same LAN open <span class="mono">http://SERVER_IP:5000</span> in a current browser. The SPA is responsive and supports desktop, tablet and phone widths. Tested viewports include 1440×900, 1280×800, 768×1024 and 390×844.</p>
      <p>A Mac on the same network can use Safari or Chrome; no Mac-specific client is required. If the page does not load, check the host firewall, the bound address and that the API is listening on the LAN interface.</p>
      ${img('16-mobile-dashboard.png', 'Mobile dashboard at 390×844.')}` },
    { title: '10. Backup procedure', html: `
      <ol><li>Use the application backup endpoint or the scheduled backup cron; each backup is verified and recorded.</li>
      <li>Copy the database dump and a separate copy of the device-credential key to protected storage.</li>
      <li>Record the application version, migration state and licence hardware ID with the backup.</li>
      <li>Restore regularly into an isolated database to prove the procedure.</li></ol>
      ${note('Key and database travel together', 'A database backup without the matching key cannot decrypt device credentials. Store the key separately but recover both together.')}` },
    { title: '11. Restore procedure', html: `
      <ol><li>Stop the API and Worker.</li><li>Take a safety backup of the current database.</li><li>Restore the dump into the target database with <span class="mono">pg_restore</span>.</li>
      <li>Restore the original credential key file to its configured path with owner-only permissions.</li>
      <li>Start the API, verify <span class="mono">/health</span>, sign in and confirm device configuration and attendance totals.</li></ol>
      <p>Do not start the application with a missing key and then save device configuration: a new key would be generated and the old ciphertext would remain undecryptable.</p>` },
    { title: '12. Secure key recovery', html: `
      <p>The credential key is a 32-byte random value stored base64-encoded in a file with owner read/write permissions. It is created on first use. Losing it makes stored device credentials unreadable; the ciphertext cannot be recovered by any other means.</p>
      <h2>Recovery steps</h2>
      <ol><li>Locate the protected key backup recorded at installation.</li><li>Copy it into the configured key path on the restored host; do not move or regenerate.</li>
      <li>Set owner read/write only (on Unix, mode 600; on Windows, restrict the ACL to the service account).</li>
      <li>Start the API and run Diagnostics on each device to confirm decryption.</li>
      <li>If the key is unavailable, re-enter the device credentials manually and rotate them on the device.</li></ol>
      ${note('Fail closed', 'A wrong or missing key causes a decryption failure and device operations are disabled. The application never silently substitutes a new key during a read.')}` },
    { title: '13. Upgrade and uninstall', html: `
      <h2>Upgrade</h2><ol><li>Back up the database and key; record the current version.</li><li>Stop the API and Worker.</li>
      <li>Replace application binaries and SPA assets with the new version.</li><li>Run database migrations; migration failures abort without a partial schema upgrade.</li>
      <li>Start the API, then the Worker; verify health, login and one report.</li></ol>
      <h2>Uninstall</h2><p>Stop and remove the services, then remove the application directory. The database and key remain until an administrator deliberately removes them. Export required data and retain backups according to policy before deleting the database.</p>` },
    { title: '14. Troubleshooting', html: `
      ${table(['Symptom', 'Action'], [
        ['API will not start', 'Check service logs, protected configuration permissions, port binding and PostgreSQL connectivity.'],
        ['Health is unhealthy', 'Validate the connection string and database migration state.'],
        ['Login rejected', 'Confirm the account is active, the password is correct and throttling has not engaged.'],
        ['Worker not processing', 'Check the Worker log, licence mode and the finalization cron.'],
        ['Device unreachable', 'Check address, port, credentials, device enabled state and firewall. Public addresses are rejected by default.'],
        ['402 Payment Required', 'Licence restricted. Import a valid renewal; reports remain available.'],
        ['403 Forbidden', 'Role policy or a restricted management action.'],
        ['Restored credentials fail', 'Restore the original credential key; verify file permissions.']])}` },
    { title: '15. macOS development launcher', lede: 'Clearly separate from the Windows customer installer.', html: `
      <p>The repository provides a macOS development/demo launcher at <span class="mono">scripts/run-macos.command</span>. It detects .NET 8, checks PostgreSQL, loads a protected local configuration file, applies migrations, starts the API and Worker, serves the SPA, opens the browser, checks health, restarts crashed services and shuts down gracefully. It selects the next free port when the configured port is occupied.</p>
      ${note('Not a customer installer', 'The macOS launcher is a developer convenience. It is not signed, not hardened and not supported for customer production. The Windows installer remains the only intended customer packaging and is not yet verified.')}` }
  ]
});

documents.push({
  slug: 'Hardware-Compatibility', file: 'Hardware-Compatibility.pdf',
  title: 'Hardware Compatibility', subtitle: 'Implemented integrations, required device configuration, verification limits and safe troubleshooting.',
  audience: 'Deployment engineers and support teams',
  sections: [
    { title: '1. Scope and verification status', lede: 'What has been implemented in software versus what has been proven on real hardware.', html: `
      <p>This document separates three things that are often confused: code that exists, code that has been exercised against a device, and hardware that has been formally accepted. Only the first is true for device integrations in this release unless stated otherwise.</p>
      ${table(['Vendor', 'Code status', 'Physical verification', 'Support statement'], [
        ['Hikvision (ISAPI)', 'Implemented', 'Not performed', 'Do not advertise as production-verified'],
        ['ZKTeco TCP', 'Implemented read-only', 'Not performed', 'Do not advertise as production-verified; PUSH/ADMS unsupported']])}
      ${note('No simulated success', 'Unsupported operations return an explicit error code and message. The application never reports a successful device operation that did not occur.')}`, },
    { title: '2. Hikvision ISAPI implementation status', html: `
      <p>The Hikvision driver speaks ISAPI over HTTP/HTTPS with digest authentication. Implemented code paths cover connection testing, device information, attendance event pull, access event pull, employee record synchronization, card references, door status, unlock/lock and health checks.</p>
      ${table(['Capability', 'Implementation', 'Notes'], [
        ['Connection test / device info', 'Implemented', 'Reports model, serial and firmware when the device responds'],
        ['Attendance events', 'Implemented', 'Paginated pull from the persisted cursor'],
        ['Access/door events', 'Implemented', 'Stored with deduplication and alarm evaluation'],
        ['Employee sync', 'Implemented', 'UserInfo record; existing device users are never deleted'],
        ['Card credential reference', 'Implemented', 'Card number reference only'],
        ['Door status, unlock, lock', 'Implemented', 'Confirmation, reason, role, licence and anti-repeat checks'],
        ['Access-schedule template sync', 'Not implemented', 'Capability flag is informational; do not rely on it'],
        ['Fingerprint / face enrolment', 'Not implemented', 'Returns UnsupportedOperation; enrol on the device'],
        ['Biometric template storage', 'Never', 'The application stores no biometric templates']])}` },
    { title: '3. Required Hikvision configuration', html: `
      <ol><li>Enable ISAPI over HTTP or HTTPS on the device.</li>
      <li>Create a dedicated integration account with the minimum permissions for user, card, event and door operations. Do not use the installer account.</li>
      <li>Set a static private address, correct subnet and gateway; align the device clock and time zone.</li>
      <li>Confirm the ISAPI port (usually 80 or 443) and that the host can reach it.</li>
      <li>In the application, add the device with the correct brand, address, port, protocol, timeout and device time zone, then store the credentials.</li>
      <li>Run Diagnostics. A failed result must be resolved before synchronization is attempted.</li></ol>
      ${note('Network policy', 'Private, loopback and link-local addresses are accepted by default. Public addresses are rejected unless the administrator explicitly permits them.')}` },
    { title: '4. Physical verification limitations', html: `
      <p>No Hikvision device was available in the verification environment. The following remain unverified and must be completed in a lab before any customer commitment:</p>
      <ul><li>Digest authentication against the exact firmware version.</li><li>Event pagination behaviour, timestamps and device time-zone handling.</li>
      <li>Employee and card sync on the target model, including duplicate and update behaviour.</li>
      <li>Door status, unlock and lock timing, relay behaviour and anti-repeat.</li><li>Behaviour after device reboot, network loss and credential rotation.</li>
      <li>Access event format differences between firmware families.</li></ul>
      ${note('Honest status', 'Treat Hikvision as “implemented, not hardware-verified”. A successful code test does not prove a door will open.', 'warn')}` },
    { title: '5. ZKTeco read-only TCP status', html: `
      <p>ZKTeco TCP/IP port 4370 read-only attendance pull is implemented without a vendor SDK. Buffered attendance commands 1503/1504 are used and 16-byte and 40-byte records are parsed; 40-byte layout matches the public pyzk 0.9 parser. Unsupported record sizes are rejected explicitly.</p>
      ${table(['Capability', 'Status'], [
        ['TCP read-only attendance pull', 'Implemented; simulated TCP tests only'],
        ['16-byte / 40-byte records', 'Implemented and tested'],
        ['Other record sizes', 'Rejected as IncompatibleFirmware'],
        ['Physical verification', 'Not performed'],
        ['ZKTeco PUSH/ADMS', 'Unsupported'],
        ['Employee/card/door writes, enrollment, access events', 'Unsupported; no command sent']])}
      ${note('Do not overclaim', 'ZKTeco TCP is code-level only. Do not advertise PUSH/ADMS, vendor SDK integration or verified physical hardware. Unsupported operations must return explicit errors.', 'warn')}` },
    { title: '6. Device-side biometric enrolment', html: `
      <p>Fingerprint and face templates stay on the device. Enrol employees on the reader itself, then map the device user to the application employee code and, where applicable, the card reference. The application stores no templates and cannot clone or export them.</p>
      <ol><li>Create the employee in the application with a code matching the device user ID.</li><li>Enrol the biometric on the device.</li><li>Synchronize the employee record (and card reference) from the application.</li><li>Verify a real punch appears in the attendance log.</li></ol>` },
    { title: '7. Network requirements', html: `
      <ul><li>Devices on a private LAN reachable from the Worker host; route only the required device ports.</li>
      <li>Reliable time synchronization (NTP) on devices and host to keep event ordering and attendance dates correct.</li>
      <li>Static addresses or DHCP reservations for readers.</li><li>Firewall rules allowing host → device ISAPI traffic and no inbound device-initiated sessions.</li>
      <li>Sufficient timeout for slow devices; the per-device timeout bounds every request.</li></ul>
      ${note('Segmentation', 'Place readers on an isolated VLAN with only the Worker host permitted to reach them. Do not expose device management interfaces to user networks.')}` },
    { title: '8. Safe troubleshooting', html: `
      ${table(['Symptom', 'Safe action'], [
        ['Diagnostics: NetworkUnreachable', 'Ping/route check from the Worker host; verify address and port. Do not change credentials blindly.'],
        ['Diagnostics: InvalidCredentials', 'Verify the integration account and password; update credentials in the Credentials tab.'],
        ['Diagnostics: UnsupportedOperation / IncompatibleFirmware', 'Check protocol capability, firmware record format and physical acceptance status; do not guess or fabricate attendance.'],
        ['Door command rejected', 'Check licence mode, role, driver capability and the anti-repeat window.'],
        ['Events not appearing', 'Confirm cursor, device clock, event pull permissions and quarantine.'],
        ['Credential decryption failure', 'Restore the original key file; never regenerate it.']])}
      ${note('Physical safety', 'Never test door commands on an occupied secure door without a planned safe procedure and an operator at the door. This release does not authorise physical door testing as part of standard QA.')}` },
    { title: '9. What not to claim', html: `
      <ul><li>Do not claim Hikvision hardware has been verified or accepted.</li><li>Do not claim ZKTeco PUSH/ADMS, vendor SDK writes, or physical hardware verification.</li>
      <li>Do not claim biometric enrolment, template backup or face recognition.</li>
      <li>Do not claim access-schedule template push.</li><li>Do not claim the Windows installer works until it is compiled and verified.</li></ul>
      <p class="small">This document is part of the customer release documentation for Attendance System ${VERSION}. It must be revised after physical acceptance testing.</p>` }
  ]
});

const browser = await chromium.launch({ channel: 'chrome', headless: true });
const page = await browser.newPage();
const report = [];
for (const doc of documents) {
  const htmlPath = path.join(BUILD, `${doc.slug}.html`);
  await writeFile(htmlPath, render(doc));
  await page.goto(`file://${htmlPath}`, { waitUntil: 'load' });
  const images = await page.evaluate(() => Promise.all([...document.images].map(async (image) => {
    if (!image.complete) await new Promise((resolve) => { image.onload = resolve; image.onerror = resolve; });
    return { src: image.getAttribute('src'), ok: image.naturalWidth > 0 };
  })));
  const broken = images.filter((image) => !image.ok);
  if (broken.length) throw new Error(`${doc.file}: ${broken.length} screenshot(s) failed to load: ${broken.map((image) => image.src).join(', ')}`);
  const pdf = await page.pdf({
    format: 'A4', printBackground: true, displayHeaderFooter: true, headerTemplate: '<div style="width:100%;font-size:0;"></div>', footerTemplate: footer,
    margin: { top: '22mm', bottom: '20mm', left: '16mm', right: '16mm' }
  });
  const target = path.join(OUT, doc.file);
  await writeFile(target, pdf);
  const text = pdf.toString('latin1');
  const pages = (text.match(/\/Type\s*\/Page\b/g) ?? []).length;
  if (!text.startsWith('%PDF-')) throw new Error(`${doc.file} has no PDF signature`);
  report.push({ file: doc.file, bytes: pdf.length, pages });
  console.log(`${doc.file}: ${pdf.length} bytes, ${pages} pages`);
}
await browser.close();
await writeFile(path.join(OUT, 'pdf-build-report.json'), JSON.stringify({ generatedAt: new Date().toISOString(), documents: report }, null, 2));
