# Quick start

1. Run `AttendanceSystem-Setup-x64.exe` as an administrator and accept the defaults.
2. Choose the installation folder and click **Next**.
3. The installer opens the local address, normally `http://localhost:5000`. It starts on the **owner activation**
   screen.
4. The software owner enters the confidential owner activation credential. This creates the six-calendar-month
   subscription. The customer never receives this credential.
5. Create the one-time administrator account (full name, username and a strong password of 12+ characters). Public
   signup is permanently disabled after this account exists.
6. Set the company name and installation time zone, then open the dashboard.
7. Create a department and a shift (**Workforce**), then add employees.
8. Add your device (**Access control → Devices**), enter its credentials, run **Diagnostics**, then **Synchronize**.
9. Open **Attendance** to review computed days, and **Reports** to export Excel or PDF.
10. Renewal reminders start 15 days before expiry. At renewal, the owner signs in and re-enters the same
    confidential credential on the renewal screen. No reinstallation, data export or new administrator account is
    needed.

Existing installations with a previously issued signed `.lic` file can still import it from the collapsible
**Existing installation** section on the login page. A valid signed license and an owner subscription both remain
valid; the later expiry is used.

If anything is red on **Diagnostics**, the page says exactly which value is unavailable and why.

See [commercial-license.md](commercial-license.md) for the credential provisioning procedure and the security
limitations of reusable credentials in an offline, customer-controlled environment.
