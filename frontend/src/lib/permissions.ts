export const ROLES = ['admin', 'user'] as const;
export type Role = (typeof ROLES)[number];

export interface PermissionOption { id: string; label: string; description: string }
export interface PermissionGroup { id: string; label: string; permissions: PermissionOption[] }

/** Mirrors the authoritative server catalog in AppPermissions.cs. */
export const PERMISSION_GROUPS: PermissionGroup[] = [
  { id: 'dashboard', label: 'Dashboard', permissions: [
    { id: 'dashboard.view', label: 'View dashboard', description: 'Attendance, workforce and device summary metrics.' }
  ] },
  { id: 'workforce', label: 'Workforce management', permissions: [
    { id: 'employees.view', label: 'View employees', description: 'Directory, details and profile photos.' },
    { id: 'employees.create', label: 'Create employees', description: 'Add employee records.' },
    { id: 'employees.edit', label: 'Edit employees', description: 'Edit records, assignments and photos.' },
    { id: 'employees.delete', label: 'Delete employees', description: 'Deactivate or delete employees.' },
    { id: 'employees.credentials', label: 'Manage employee credentials', description: 'Add, remove and enroll access credentials.' },
    { id: 'departments.view', label: 'View departments', description: 'View departments.' },
    { id: 'departments.create', label: 'Create departments', description: 'Create departments.' },
    { id: 'departments.edit', label: 'Edit departments', description: 'Edit, activate or deactivate departments.' },
    { id: 'departments.delete', label: 'Delete departments', description: 'Delete unused departments.' },
    { id: 'shifts.view', label: 'View shifts', description: 'View shift timings.' },
    { id: 'shifts.create', label: 'Create shifts', description: 'Create shifts.' },
    { id: 'shifts.edit', label: 'Edit shifts', description: 'Edit shift timings and rules.' },
    { id: 'shifts.delete', label: 'Delete shifts', description: 'Delete unused shifts.' },
    { id: 'punch-policies.view', label: 'View punch policies', description: 'View punch policies.' },
    { id: 'punch-policies.manage', label: 'Manage punch policies', description: 'Create, edit, delete or set the default policy.' },
    { id: 'holiday-calendars.view', label: 'View holiday calendars', description: 'View holiday calendars.' },
    { id: 'holiday-calendars.manage', label: 'Manage holiday calendars', description: 'Create, edit, delete calendars and holidays.' }
  ] },
  { id: 'attendance', label: 'Attendance management', permissions: [
    { id: 'attendance.daily.view', label: 'View daily attendance', description: 'Daily records, summaries and calendars.' },
    { id: 'attendance.monthly.view', label: 'View monthly attendance', description: 'Monthly summaries.' },
    { id: 'attendance.raw.view', label: 'View raw punches', description: 'Raw punches and punch history.' },
    { id: 'attendance.quarantine.view', label: 'View quarantine', description: 'Unmatched and quarantined events.' },
    { id: 'attendance.quarantine.manage', label: 'Manage quarantine', description: 'Map and reprocess quarantined events.' },
    { id: 'attendance.recompute', label: 'Recompute attendance', description: 'Recalculate attendance for a date range.' },
    { id: 'attendance.snapshots.view', label: 'View event snapshots', description: 'Authorized device-captured event images.' },
    { id: 'live.view', label: 'View live monitoring', description: 'Live attendance/access events and supporting lists.' }
  ] },
  { id: 'devices', label: 'Device management', permissions: [
    { id: 'devices.view', label: 'View devices', description: 'Fleet health, sync history and device details.' },
    { id: 'devices.sync', label: 'Synchronize devices', description: 'Start, cancel and schedule synchronization.' },
    { id: 'devices.discovery', label: 'Network discovery', description: 'Bounded interface scans and device identification.' },
    { id: 'devices.mapping', label: 'Employee-device mapping', description: 'Local device user ID to employee mappings.' }
  ] },
  { id: 'reports', label: 'Reports and exports', permissions: [
    { id: 'reports.view', label: 'View reports', description: 'Report previews and filters.' },
    { id: 'reports.export', label: 'Export reports', description: 'XLSX and PDF downloads; requires View reports.' }
  ] },
  { id: 'notifications', label: 'Operational notifications', permissions: [
    { id: 'notifications.view', label: 'View operational notifications', description: 'Device and synchronization notifications.' }
  ] }
];

export const ALL_PERMISSIONS = PERMISSION_GROUPS.flatMap(group => group.permissions);
const PERMISSION_IDS = new Set(ALL_PERMISSIONS.map(permission => permission.id));

export const isAdminRole = (role?: string | null) => role?.toLowerCase() === 'admin';
export const isUserRole = (role?: string | null) => role?.toLowerCase() === 'user';
export const isKnownPermission = (permission: string) => PERMISSION_IDS.has(permission);
export const permissionLabel = (permission: string) =>
  ALL_PERMISSIONS.find(item => item.id === permission)?.label ?? permission;

export interface PermissionPrincipal { role?: string | null; permissions?: string[] | null }

export function userHasPermission(user: PermissionPrincipal | null | undefined, permission: string): boolean {
  if (!user) return false;
  if (isAdminRole(user.role)) return true;
  return user.permissions?.includes(permission) ?? false;
}

export function userHasAnyPermission(user: PermissionPrincipal | null | undefined, permissions: string[]): boolean {
  return isAdminRole(user?.role) || permissions.some(permission => user?.permissions?.includes(permission));
}

export function userHasAllPermissions(user: PermissionPrincipal | null | undefined, permissions: string[]): boolean {
  if (!user) return false;
  if (isAdminRole(user.role)) return true;
  return permissions.every(permission => user.permissions?.includes(permission));
}
