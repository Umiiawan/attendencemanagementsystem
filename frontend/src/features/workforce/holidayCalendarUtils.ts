import { addDays, localDate } from '../../lib/format.ts';

export interface HolidayDate { id: string; date: string; name: string }

/** Monday-first six-week grid; dates are local ISO days to avoid UTC drift. */
export function monthGrid(year: number, month: number): { dates: string[]; leading: number; daysInMonth: number } {
  const first = new Date(year, month - 1, 1);
  const leading = (first.getDay() + 6) % 7;
  const daysInMonth = new Date(year, month, 0).getDate();
  const start = addDays(localDate(first), -leading);
  return { dates: Array.from({ length: 42 }, (_, index) => addDays(start, index)), leading, daysInMonth };
}

export function monthName(year: number, month: number): string {
  return new Date(year, month - 1, 1).toLocaleDateString(undefined, { month: 'long', year: 'numeric' });
}

export function holidaysOn(holidays: HolidayDate[], date: string): HolidayDate[] {
  return holidays.filter((holiday) => holiday.date === date).sort((a, b) => a.name.localeCompare(b.name));
}

export function upcomingHolidays(holidays: HolidayDate[], from: string, limit?: number): HolidayDate[] {
  const sorted = holidays.filter((holiday) => holiday.date >= from).sort((a, b) => a.date.localeCompare(b.date) || a.name.localeCompare(b.name));
  return limit === undefined ? sorted : sorted.slice(0, limit);
}

export function moveMonth(year: number, month: number, delta: number): { year: number; month: number } {
  const next = new Date(year, month - 1 + delta, 1);
  return { year: next.getFullYear(), month: next.getMonth() + 1 };
}
