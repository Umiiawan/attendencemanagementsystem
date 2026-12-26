import type { AttendanceDashboardDay, AttendanceMonthlyRow } from '../lib/types';

/** The server counts late and half-day rows within present. Missing summaries are unknown, not zero attendance. */
export function attendanceRate(day?: AttendanceDashboardDay): number | null {
  return day && day.total > 0 ? Math.round(day.present / day.total * 100) : null;
}

export interface FleetCounts {
  TotalDevices: number; OnlineDevices: number; OfflineDevices: number;
  ErrorDevices: number; AuthenticationFailedDevices: number;
}

export function fleetDistribution(fleet: FleetCounts) {
  const needsAttention = fleet.OfflineDevices + fleet.ErrorDevices + fleet.AuthenticationFailedDevices;
  return { total: fleet.TotalDevices, online: fleet.OnlineDevices, offline: needsAttention, remaining: Math.max(0,fleet.TotalDevices-fleet.OnlineDevices-needsAttention) };
}

/** Sums the monthly summary rows already returned by the attendance engine. Unknown months are zero rows, not fabricated totals. */
export function monthlyWorkTotals(rows: Pick<AttendanceMonthlyRow, 'workMinutes' | 'overtimeMinutes'>[]) {
  return rows.reduce((totals, row) => ({
    workMinutes: totals.workMinutes + (row.workMinutes ?? 0),
    overtimeMinutes: totals.overtimeMinutes + (row.overtimeMinutes ?? 0),
  }), { workMinutes: 0, overtimeMinutes: 0 });
}

export function trendSegments(days: AttendanceDashboardDay[], key: 'present'|'absent'|'late') {
  return days.slice(1).flatMap((day,index) =>
    day.total > 0 && days[index].total > 0 ? [{start:index,end:index+1,from:days[index][key],to:day[key],date:day.date}] : []);
}
