export interface Page<T> { items: T[]; total: number; page: number; pageSize: number }
export interface Department { id: string; name: string; isActive: boolean; defaultPunchPolicyId: string | null; employeeCount: number }
export interface Shift { id: string; name: string; startTime: string; endTime: string; graceMinutes: number; workingDays: string | null; holidayCalendarId: string | null; breakMinutes: number; halfDayThresholdMinutes: number; isActive: boolean; isOvernight: boolean; employeeCount: number }
export interface PunchPolicy { id: string; name: string; type: string; duplicateWindowSec: number; maxPunchesPerDay: number | null; incompleteHandling: string; breakDeductionMin: number; isDefault: boolean }
export interface HolidayCalendar { id: string; name: string; holidays: { id: string; date: string; name: string }[] }
export interface Holiday { id: string; date: string; name: string }
export interface DeviceRow {
  id: string; name: string; brand: string; model: string | null; serialNumber: string | null; ipAddress: string;
  port: number; protocol: string; status: string; isEnabled: boolean; timeZone: string | null; timeoutSeconds: number;
  syncIntervalSeconds: number; capabilities: string; hasStoredCredentials: boolean; lastConnectedAt: string | null;
  lastSeenAt: string | null; lastSyncAt: string | null; lastError: string | null; syncCursor: string | null;
}
export interface DeviceSyncStatus { deviceId: string; status: string; lastSyncAt: string | null; lastAttemptAt: string | null; consecutiveFailures: number; nextAttemptAt: string | null; lastError: string | null; lastErrorCode: string; cursor: string | null }
export interface Door { id: string; name: string; lockType: string; status: string; deviceIds: string[] }
export interface AccessLevel { id: string; name: string; timeZoneId: string | null; doorIds: string[] }
export interface AccessZone { id: string; name: string; holidayCalendarId: string | null; is24_7: boolean; schedules: { id: string; dayOfWeek: number; startTime: string; endTime: string; isOvernight: boolean }[] }
export interface DoorEvent { id: string; employeeId: string | null; employeeName: string | null; doorId: string | null; doorName: string | null; deviceId: string | null; deviceName: string | null; eventTime: string; result: string; reason: string | null; acknowledgedAt: string | null; acknowledgedBy: string | null }
export interface Alarm { id: string; doorId: string | null; doorName: string | null; deviceId: string | null; deviceName: string | null; eventTime: string; result: string; reason: string | null; acknowledgedAt: string | null }
export interface Settings { companyName: string; timeZone: string; defaultPunchPolicyId: string | null; defaultShiftId: string | null; dailyFinalizationCron: string; finalizationCatchUpDays: number; licenseWarningDays: number; backupCron: string; backupDirectory: string; backupRetentionDays: number; deviceSyncIntervalSeconds: number; initialPunchLookbackHours: number }
export interface UserRow { id: string; username: string; fullName: string; role: string; isActive: boolean; lastLoginAt: string | null; createdAt: string; permissions: string[] }
export interface EmployeeOverride { id: string; employeeId: string; doorId: string; doorName: string | null; allowed: boolean; validFrom: string | null; validTo: string | null; reason: string | null; isActive: boolean }
export interface QuarantinedEvent { id: string; deviceId: string; employeeCode: string; punchTime: string; verificationType: string; direction: string; receivedAt: string; resolvedAt: string | null }
export interface AttendanceDaily { summaryId: string; employeeId: string; employeeCode: string; employeeName: string; departmentId: string | null; department: string | null; date: string; firstIn: string | null; lastOut: string | null; workMinutes: number; breakMinutes: number; lateMinutes: number; earlyOutMinutes: number; overtimeMinutes: number; status: string; employeePhotoUrl: string | null; employeeHasPhoto: boolean; employeePhotoContentType: string | null }
export interface AttendanceLog { snapshotUrl?: string | null; id: string; employeeId: string | null; employeeCode: string | null; employeeName: string | null; deviceId: string | null; doorId: string | null; punchTime: string; verificationType: string; direction: string; isProcessed: boolean; employeePhotoUrl: string | null; employeeHasPhoto: boolean; employeePhotoContentType: string | null; departmentName: string | null; deviceName: string | null; attendanceStatus: string | null; shiftName: string | null }
export interface EmployeeSyncStatus { id: string; employeeId: string; deviceId: string; status: string; lastAttemptAt: string | null; lastSuccessAt: string | null; lastError: string | null; lastErrorCode: string | null; deviceUserId: string | null; credentialsSyncedAt: string | null }

export interface AttendanceMonthlyRow {
  employeeId: string; employeeCode: string; employeeName: string; departmentId: string | null; department: string | null;
  recordedDays: number; presentDays: number; absentDays: number; lateDays: number; incompleteDays: number;
  halfDayDays: number; holidayDays: number; workMinutes: number; breakMinutes: number; lateMinutes: number;
  earlyOutMinutes: number; overtimeMinutes: number;
}
export interface AttendanceMonthly { year: number; month: number; rows: AttendanceMonthlyRow[]; total: number }
export interface AttendanceDay { date: string; status: string; firstIn: string | null; lastOut: string | null; workMinutes: number; breakMinutes: number; lateMinutes: number; earlyOutMinutes: number; overtimeMinutes: number }
export interface AttendanceDashboardDay { date: string; total: number; present: number; late: number; absent: number; earlyDepartures: number; incomplete: number }
export interface AttendanceDashboardDepartment { departmentId: string | null; department: string; total: number; present: number }
export interface AttendanceDashboard { days: AttendanceDashboardDay[]; departments: AttendanceDashboardDepartment[] }
export interface AttendanceCalendar { employeeId: string; employeeName: string; employeeCode: string; year: number; month: number; days: AttendanceDay[] }
export interface SetupState {
  companyConfigured: boolean; timeZoneConfigured: boolean; licenseActive: boolean; departmentConfigured: boolean;
  shiftConfigured: boolean; punchPolicyConfigured: boolean; employeeConfigured: boolean; deviceConfigured: boolean;
  completedAt: string | null; currentStep: string | null;
}
