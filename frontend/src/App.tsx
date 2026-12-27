import { lazy, useEffect } from 'react';
import { Navigate, Outlet, Route, Routes, useLocation, useNavigate } from 'react-router-dom';
import { branding } from './lib/branding';
import { routeTitles } from './components/ui/PageHeader';
import { RequireAccess } from './components/RequireAccess';
import { AppShell } from './components/Layout/AppShell';
import { LoginPage } from './pages/LoginPage';
import { OnboardingPage } from './pages/OnboardingPage';
import { RenewalPage } from './pages/RenewalPage';
import { UnauthorizedPage } from './pages/UnauthorizedPage';
import { useAuthStore } from './lib/auth';
import { isAdminRole, userHasAnyPermission, userHasPermission } from './lib/permissions';

// Keep authentication eager; load protected module code only on navigation.
const DashboardPage = lazy(() => import('./pages/DashboardPage').then((module) => ({ default: module.DashboardPage })));
const LiveMonitoringPage = lazy(() => import('./pages/LiveMonitoringPage').then((module) => ({ default: module.LiveMonitoringPage })));
const DiagnosticsPage = lazy(() => import('./pages/DiagnosticsPage').then((module) => ({ default: module.DiagnosticsPage })));
const SetupWizardPage = lazy(() => import('./pages/SetupWizardPage').then((module) => ({ default: module.SetupWizardPage })));
const EmployeesPage = lazy(() => import('./features/employees/EmployeesPage').then((module) => ({ default: module.EmployeesPage })));
const DepartmentsPage = lazy(() => import('./features/workforce/DepartmentsPage').then((module) => ({ default: module.DepartmentsPage })));
const ShiftsPage = lazy(() => import('./features/workforce/ShiftsPage').then((module) => ({ default: module.ShiftsPage })));
const PunchPoliciesPage = lazy(() => import('./features/workforce/PunchPoliciesPage').then((module) => ({ default: module.PunchPoliciesPage })));
const HolidayCalendarsPage = lazy(() => import('./features/workforce/HolidayCalendarsPage').then((module) => ({ default: module.HolidayCalendarsPage })));
const AttendancePage = lazy(() => import('./features/attendance/AttendancePage').then((module) => ({ default: module.AttendancePage })));
const DevicesPage = lazy(() => import('./features/devices/DevicesPage').then((module) => ({ default: module.DevicesPage })));
const DeviceControlCenter = lazy(() => import('./features/devices/DeviceControlCenter').then((module) => ({ default: module.DeviceControlCenter })));
const DoorsPage = lazy(() => import('./features/access-control/DoorsPage').then((module) => ({ default: module.DoorsPage })));
const AccessLevelsPage = lazy(() => import('./features/access-control/AccessLevelsPage').then((module) => ({ default: module.AccessLevelsPage })));
const TimeZonesPage = lazy(() => import('./features/access-control/TimeZonesPage').then((module) => ({ default: module.TimeZonesPage })));
const OverridesPage = lazy(() => import('./features/access-control/OverridesPage').then((module) => ({ default: module.OverridesPage })));
const AlarmsPage = lazy(() => import('./features/access-control/AlarmsPage').then((module) => ({ default: module.AlarmsPage })));
const ReportsPage = lazy(() => import('./features/reports/ReportsPage').then((module) => ({ default: module.ReportsPage })));
const AuditLogPage = lazy(() => import('./features/audit/AuditLogPage').then((module) => ({ default: module.AuditLogPage })));
const UsersPage = lazy(() => import('./features/admin/UsersPage').then((module) => ({ default: module.UsersPage })));
const SettingsPage = lazy(() => import('./features/settings/SettingsPage').then((module) => ({ default: module.SettingsPage })));
const LicensePage = lazy(() => import('./features/license/LicensePage').then((module) => ({ default: module.LicensePage })));
const NetworkDiscoveryPage = lazy(() => import('./features/network-discovery/NetworkDiscoveryPage').then((module) => ({ default: module.NetworkDiscoveryPage })));

const WORKFORCE_DEVICES = ['devices.view', 'devices.sync', 'devices.discovery', 'devices.mapping'];
const ATTENDANCE_VIEWS = ['attendance.daily.view', 'attendance.monthly.view', 'attendance.raw.view', 'attendance.quarantine.view'];
const FIRST_ACCESSIBLE = [
  { path: '/live', permissions: ['live.view'] },
  { path: '/employees', permissions: ['employees.view'] },
  { path: '/departments', permissions: ['departments.view'] },
  { path: '/shifts', permissions: ['shifts.view'] },
  { path: '/attendance', permissions: ATTENDANCE_VIEWS },
  { path: '/punch-policies', permissions: ['punch-policies.view'] },
  { path: '/holiday-calendars', permissions: ['holiday-calendars.view'] },
  { path: '/devices', permissions: WORKFORCE_DEVICES },
  { path: '/device-control', permissions: WORKFORCE_DEVICES },
  { path: '/reports', permissions: ['reports.view', 'reports.export'] },
  { path: '/network-discovery', permissions: ['devices.discovery'] }
];

function HomeRoute() {
  const user = useAuthStore((state) => state.user);
  if (!user) return <Navigate to="/login" replace />;
  if (isAdminRole(user.role) || userHasPermission(user, 'dashboard.view')) return <DashboardPage />;
  const fallback = FIRST_ACCESSIBLE.find((item) => userHasAnyPermission(user, item.permissions));
  return fallback ? <Navigate to={fallback.path} replace /> : <Navigate to="/unauthorized" replace />;
}

function ProtectedRoute() {
  const token = useAuthStore((state) => state.token);
  return token ? <Outlet /> : <Navigate to="/login" replace />;
}

function SessionWatcher() {
  const navigate = useNavigate();
  const expiresAt = useAuthStore((state) => state.expiresAt);
  const logout = useAuthStore((state) => state.logout);
  useEffect(() => {
    function onUnauthorized() { navigate('/login?reason=session-expired', { replace: true }); }
    function onRestricted() { if (isAdminRole(useAuthStore.getState().user?.role)) navigate('/renew', { replace: true }); }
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
    if (remaining <= 0) { logout(); navigate('/login?reason=session-expired', { replace: true }); return; }
    const timer = window.setTimeout(() => { logout(); navigate('/login?reason=session-expired', { replace: true }); }, remaining);
    return () => window.clearTimeout(timer);
  }, [expiresAt, logout, navigate]);
  return null;
}

function DocumentTitle() {
  const { pathname } = useLocation();
  useEffect(() => {
    const label = routeTitles[pathname];
    document.title = pathname === '/' ? branding.productName : label ? `${label} · ${branding.productName}` : branding.productName;
  }, [pathname]);
  return null;
}

export default function App() {
  return (
    <>
      <DocumentTitle />
      <SessionWatcher />
      <Routes>
        <Route path="/login" element={<LoginPage />} />
        <Route path="/onboarding" element={<OnboardingPage />} />
        <Route element={<ProtectedRoute />}>
          <Route path="/unauthorized" element={<UnauthorizedPage />} />
          <Route path="/renew" element={<RequireAccess adminOnly><RenewalPage /></RequireAccess>} />
          <Route element={<AppShell />}>
            <Route index element={<HomeRoute />} />
            <Route path="live" element={<RequireAccess anyOf={['live.view']}><LiveMonitoringPage /></RequireAccess>} />
            <Route path="employees" element={<RequireAccess anyOf={['employees.view']}><EmployeesPage /></RequireAccess>} />
            <Route path="departments" element={<RequireAccess anyOf={['departments.view']}><DepartmentsPage /></RequireAccess>} />
            <Route path="shifts" element={<RequireAccess anyOf={['shifts.view']}><ShiftsPage /></RequireAccess>} />
            <Route path="attendance" element={<RequireAccess anyOf={ATTENDANCE_VIEWS}><AttendancePage /></RequireAccess>} />
            <Route path="punch-policies" element={<RequireAccess anyOf={['punch-policies.view']}><PunchPoliciesPage /></RequireAccess>} />
            <Route path="holiday-calendars" element={<RequireAccess anyOf={['holiday-calendars.view']}><HolidayCalendarsPage /></RequireAccess>} />
            <Route path="devices" element={<RequireAccess anyOf={WORKFORCE_DEVICES}><DevicesPage /></RequireAccess>} />
            <Route path="device-control" element={<RequireAccess anyOf={WORKFORCE_DEVICES}><DeviceControlCenter /></RequireAccess>} />
            <Route path="doors" element={<RequireAccess adminOnly><DoorsPage /></RequireAccess>} />
            <Route path="access-levels" element={<RequireAccess adminOnly><AccessLevelsPage /></RequireAccess>} />
            <Route path="time-zones" element={<RequireAccess adminOnly><TimeZonesPage /></RequireAccess>} />
            <Route path="overrides" element={<RequireAccess adminOnly><OverridesPage /></RequireAccess>} />
            <Route path="alarms" element={<RequireAccess adminOnly><AlarmsPage /></RequireAccess>} />
            <Route path="reports" element={<RequireAccess anyOf={['reports.view', 'reports.export']}><ReportsPage /></RequireAccess>} />
            <Route path="audit" element={<RequireAccess adminOnly><AuditLogPage /></RequireAccess>} />
            <Route path="users" element={<RequireAccess adminOnly><UsersPage /></RequireAccess>} />
            <Route path="settings" element={<RequireAccess adminOnly><SettingsPage /></RequireAccess>} />
            <Route path="license" element={<RequireAccess adminOnly><LicensePage /></RequireAccess>} />
            <Route path="diagnostics" element={<RequireAccess adminOnly><DiagnosticsPage /></RequireAccess>} />
            <Route path="network-discovery" element={<RequireAccess anyOf={['devices.discovery']}><NetworkDiscoveryPage /></RequireAccess>} />
            <Route path="setup" element={<RequireAccess adminOnly><SetupWizardPage /></RequireAccess>} />
            <Route path="*" element={<Navigate to="/" replace />} />
          </Route>
        </Route>
      </Routes>
    </>
  );
}
