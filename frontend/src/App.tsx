import { useEffect } from 'react';
import { Navigate, Outlet, Route, Routes, useNavigate } from 'react-router-dom';
import { useAuthStore } from './lib/auth';
import { RequireRole } from './components/RequireRole';
import { AppShell } from './components/Layout/AppShell';
import { LoginPage } from './pages/LoginPage';
import { OnboardingPage } from './pages/OnboardingPage';
import { RenewalPage } from './pages/RenewalPage';
import { DashboardPage } from './pages/DashboardPage';
import { LiveMonitoringPage } from './pages/LiveMonitoringPage';
import { DiagnosticsPage } from './pages/DiagnosticsPage';
import { SetupWizardPage } from './pages/SetupWizardPage';
import { EmployeesPage } from './features/employees/EmployeesPage';
import { DepartmentsPage } from './features/workforce/DepartmentsPage';
import { ShiftsPage } from './features/workforce/ShiftsPage';
import { PunchPoliciesPage } from './features/workforce/PunchPoliciesPage';
import { HolidayCalendarsPage } from './features/workforce/HolidayCalendarsPage';
import { AttendancePage } from './features/attendance/AttendancePage';
import { DevicesPage } from './features/devices/DevicesPage';
import { DeviceControlCenter } from './features/devices/DeviceControlCenter';
import { DoorsPage } from './features/access-control/DoorsPage';
import { AccessLevelsPage } from './features/access-control/AccessLevelsPage';
import { TimeZonesPage } from './features/access-control/TimeZonesPage';
import { OverridesPage } from './features/access-control/OverridesPage';
import { AlarmsPage } from './features/access-control/AlarmsPage';
import { ReportsPage } from './features/reports/ReportsPage';
import { AuditLogPage } from './features/audit/AuditLogPage';
import { UsersPage } from './features/admin/UsersPage';
import { SettingsPage } from './features/settings/SettingsPage';
import { LicensePage } from './features/license/LicensePage';
import { NetworkDiscoveryPage } from './features/network-discovery/NetworkDiscoveryPage';

const ALL = ['admin', 'hr', 'guard'];
const WORKFORCE = ['admin', 'hr'];
const ADMIN = ['admin'];
const ACCESS = ['admin', 'guard'];

function ProtectedRoute() {
  const token = useAuthStore((state) => state.token);
  return token ? <Outlet /> : <Navigate to="/login" replace />;
}

function SessionWatcher() {
  const navigate = useNavigate();
  const expiresAt = useAuthStore((state) => state.expiresAt);
  const logout = useAuthStore((state) => state.logout);
  useEffect(() => {
    function onUnauthorized() { navigate('/login', { replace: true }); }
    function onRestricted() { navigate('/renew', { replace: true }); }
    window.addEventListener('attendance:unauthorized', onUnauthorized);
    window.addEventListener('attendance:license-restricted', onRestricted);
    return () => {
      window.removeEventListener('attendance:unauthorized', onUnauthorized);
      window.removeEventListener('attendance:license-restricted', onRestricted);
    };
  }, [navigate]);
  useEffect(() => {
    if (!expiresAt) return;
    const remaining = new Date(expiresAt).getTime() - Date.now();
    if (remaining <= 0) { logout(); navigate('/login', { replace: true }); return; }
    const timer = window.setTimeout(() => { logout(); navigate('/login', { replace: true }); }, remaining);
    return () => window.clearTimeout(timer);
  }, [expiresAt, logout, navigate]);
  return null;
}

export default function App() {
  return (
    <>
      <SessionWatcher />
      <Routes>
        <Route path="/login" element={<LoginPage />} />
        <Route path="/onboarding" element={<OnboardingPage />} />
        <Route element={<ProtectedRoute />}>
          <Route path="/renew" element={<RenewalPage />} />
          <Route element={<AppShell />}>
            <Route index element={<DashboardPage />} />
            <Route path="live" element={<LiveMonitoringPage />} />
            <Route path="employees" element={<RequireRole roles={WORKFORCE}><EmployeesPage /></RequireRole>} />
            <Route path="departments" element={<RequireRole roles={WORKFORCE}><DepartmentsPage /></RequireRole>} />
            <Route path="shifts" element={<RequireRole roles={WORKFORCE}><ShiftsPage /></RequireRole>} />
            <Route path="attendance" element={<RequireRole roles={ALL}><AttendancePage /></RequireRole>} />
            <Route path="punch-policies" element={<RequireRole roles={WORKFORCE}><PunchPoliciesPage /></RequireRole>} />
            <Route path="holiday-calendars" element={<RequireRole roles={WORKFORCE}><HolidayCalendarsPage /></RequireRole>} />
            <Route path="devices" element={<RequireRole roles={ACCESS}><DevicesPage /></RequireRole>} />
            <Route path="device-control" element={<RequireRole roles={ACCESS}><DeviceControlCenter /></RequireRole>} />
            <Route path="doors" element={<RequireRole roles={ACCESS}><DoorsPage /></RequireRole>} />
            <Route path="access-levels" element={<RequireRole roles={WORKFORCE}><AccessLevelsPage /></RequireRole>} />
            <Route path="time-zones" element={<RequireRole roles={ADMIN}><TimeZonesPage /></RequireRole>} />
            <Route path="overrides" element={<RequireRole roles={WORKFORCE}><OverridesPage /></RequireRole>} />
            <Route path="alarms" element={<RequireRole roles={ALL}><AlarmsPage /></RequireRole>} />
            <Route path="reports" element={<RequireRole roles={ALL}><ReportsPage /></RequireRole>} />
            <Route path="audit" element={<RequireRole roles={ADMIN}><AuditLogPage /></RequireRole>} />
            <Route path="users" element={<RequireRole roles={ADMIN}><UsersPage /></RequireRole>} />
            <Route path="settings" element={<RequireRole roles={ADMIN}><SettingsPage /></RequireRole>} />
            <Route path="license" element={<RequireRole roles={ADMIN}><LicensePage /></RequireRole>} />
            <Route path="diagnostics" element={<RequireRole roles={ADMIN}><DiagnosticsPage /></RequireRole>} />
            <Route path="network-discovery" element={<RequireRole roles={ADMIN}><NetworkDiscoveryPage /></RequireRole>} />
            <Route path="setup" element={<RequireRole roles={ADMIN}><SetupWizardPage /></RequireRole>} />
            <Route path="*" element={<Navigate to="/" replace />} />
          </Route>
        </Route>
      </Routes>
    </>
  );
}
