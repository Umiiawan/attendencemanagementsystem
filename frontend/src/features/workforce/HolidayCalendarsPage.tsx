import { useEffect, useMemo, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { CalendarCheck2, CalendarDays, ChevronLeft, ChevronRight, Clock3, Pencil, Plus, Trash2 } from 'lucide-react';
import { api, getErrorMessage } from '../../lib/api';
import { useAuthStore } from '../../lib/auth';
import { useToast } from '../../components/ui/Toast';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import { Input } from '../../components/ui/Input';
import { Modal } from '../../components/ui/Modal';
import { PageHeader } from '../../components/ui/PageHeader';
import { Kpi } from '../../components/ui/Kpi';
import { ConfirmDialog } from '../../components/ui/ConfirmDialog';
import { EmptyState, ErrorState, SectionTitle, Skeleton } from '../../components/ui/primitives';
import { Tabs } from '../../components/ui/Tabs';
import { formatDate, localDate, pad } from '../../lib/format';
import { holidaysOn, monthGrid, monthName, moveMonth, upcomingHolidays } from './holidayCalendarUtils';
import type { HolidayCalendar, Shift } from '../../lib/types';

type Holiday = HolidayCalendar['holidays'][number];
type View = 'calendar' | 'list';

const WEEKDAYS = Array.from({ length: 7 }, (_, index) => new Date(2024, 0, 1 + index).toLocaleDateString(undefined, { weekday: 'short' }));

export function HolidayCalendarsPage() {
  const canManage = useAuthStore((state) => state.hasPermission('holiday-calendars.manage'));
  const toast = useToast();
  const queryClient = useQueryClient();
  const today = localDate();
  const now = new Date();
  const [cursor, setCursor] = useState(() => ({ year: now.getFullYear(), month: now.getMonth() + 1 }));
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [selectedDate, setSelectedDate] = useState<string | null>(null);
  const [view, setView] = useState<View>('calendar');
  const [createOpen, setCreateOpen] = useState(false);
  const [name, setName] = useState('');
  const [createError, setCreateError] = useState('');
  const [formOpen, setFormOpen] = useState(false);
  const [editing, setEditing] = useState<Holiday | null>(null);
  const [form, setForm] = useState({ date: '', name: '' });
  const [formError, setFormError] = useState('');
  const [deleting, setDeleting] = useState<{ calendarId: string; holiday: Holiday } | null>(null);

  const calendars = useQuery({ queryKey: ['calendars'], queryFn: async () => (await api.get<HolidayCalendar[]>('/holiday-calendars')).data });
  const shifts = useQuery({ queryKey: ['shifts', 'assignments'], queryFn: async () => (await api.get<Shift[]>('/shifts')).data });

  useEffect(() => {
    const list = calendars.data;
    if (!list?.length) { setSelectedId(null); return; }
    if (!selectedId || !list.some((calendar) => calendar.id === selectedId)) setSelectedId(list[0].id);
  }, [calendars.data, selectedId]);

  useEffect(() => { setSelectedDate(null); }, [selectedId]);

  const current = calendars.data?.find((calendar) => calendar.id === selectedId) ?? null;
  const calendarHolidays = current?.holidays ?? [];
  const currentShifts = (shifts.data ?? []).filter((shift) => shift.holidayCalendarId === current?.id);
  const allHolidays = (calendars.data ?? []).reduce((total, calendar) => total + calendar.holidays.length, 0);
  const upcoming = upcomingHolidays(calendarHolidays, today, 4);
  const upcomingCount = upcomingHolidays(calendarHolidays, today).length;
  const grid = useMemo(() => monthGrid(cursor.year, cursor.month), [cursor]);
  const monthPrefix = `${cursor.year}-${pad(cursor.month)}`;
  const monthHolidayCount = calendarHolidays.filter((holiday) => holiday.date.startsWith(monthPrefix)).length;
  const selectedDayHolidays = selectedDate ? holidaysOn(calendarHolidays, selectedDate) : [];
  const sortedHolidays = useMemo(() => [...calendarHolidays].sort((a, b) => a.date.localeCompare(b.date) || a.name.localeCompare(b.name)), [calendarHolidays]);

  const create = useMutation({
    mutationFn: async () => (await api.post<HolidayCalendar>('/holiday-calendars', { name: name.trim() })).data,
    onSuccess: (calendar) => {
      toast('Calendar created');
      setCreateOpen(false);
      setName('');
      queryClient.setQueryData<HolidayCalendar[]>(['calendars'], (existing) => existing ? [...existing, calendar] : [calendar]);
      void queryClient.invalidateQueries({ queryKey: ['calendars'] });
      setSelectedId(calendar.id);
    },
    onError: (mutationError) => setCreateError(getErrorMessage(mutationError))
  });

  const saveHoliday = useMutation({
    mutationFn: async () => {
      if (!current) throw new Error('Select a calendar first.');
      const payload = { date: form.date, name: form.name.trim() };
      return editing
        ? (await api.put<Holiday>(`/holiday-calendars/${current.id}/holidays/${editing.id}`, payload)).data
        : (await api.post<Holiday>(`/holiday-calendars/${current.id}/holidays`, payload)).data;
    },
    onSuccess: () => {
      toast(editing ? 'Holiday updated' : 'Holiday added');
      setFormOpen(false);
      setEditing(null);
      setForm({ date: '', name: '' });
      setFormError('');
      void queryClient.invalidateQueries({ queryKey: ['calendars'] });
    },
    onError: (mutationError) => setFormError(getErrorMessage(mutationError))
  });

  const removeHoliday = useMutation({
    mutationFn: async (target: { calendarId: string; holiday: Holiday }) => api.delete(`/holiday-calendars/${target.calendarId}/holidays/${target.holiday.id}`),
    onSuccess: () => {
      toast('Holiday removed');
      setDeleting(null);
      void queryClient.invalidateQueries({ queryKey: ['calendars'] });
    },
    onError: (mutationError) => { toast(getErrorMessage(mutationError), 'error'); setDeleting(null); }
  });

  function openAdd(date = '') {
    setEditing(null);
    setForm({ date, name: '' });
    setFormError('');
    setFormOpen(true);
  }

  function openEdit(holiday: Holiday) {
    setEditing(holiday);
    setForm({ date: holiday.date, name: holiday.name });
    setFormError('');
    setFormOpen(true);
  }

  function goToMonth(delta: number) {
    setCursor((value) => moveMonth(value.year, value.month, delta));
    setSelectedDate(null);
  }

  function goToToday() {
    const currentDate = new Date();
    setCursor({ year: currentDate.getFullYear(), month: currentDate.getMonth() + 1 });
    setSelectedDate(localDate(currentDate));
  }

  function holidayActions(holiday: Holiday) {
    if (!canManage) return null;
    return (
      <span className="flex shrink-0 items-center gap-1">
        <Button variant="ghost" className="p-2" aria-label={`Edit ${holiday.name}`} onClick={() => openEdit(holiday)}><Pencil size={14} /></Button>
        <Button variant="ghost" className="p-2 text-rose-700" aria-label={`Delete ${holiday.name}`} onClick={() => setDeleting({ calendarId: current!.id, holiday })}><Trash2 size={14} /></Button>
      </span>
    );
  }

  if (calendars.isLoading) {
    return (
      <div className="space-y-5">
        <PageHeader title="Holiday calendars" description="Holiday dates are excluded from absence marking and deny scheduled-building access." />
        <Card><Skeleton rows={6} /></Card>
      </div>
    );
  }

  if (calendars.isError) {
    return (
      <div className="space-y-5">
        <PageHeader title="Holiday calendars" description="Holiday dates are excluded from absence marking and deny scheduled-building access." />
        <ErrorState message={getErrorMessage(calendars.error)} onRetry={() => void calendars.refetch()} />
      </div>
    );
  }

  return (
    <div className="space-y-5">
      <PageHeader title="Holiday calendars" description="Holiday dates are excluded from absence marking and deny scheduled-building access."
        actions={canManage ? <Button onClick={() => { setName(''); setCreateError(''); setCreateOpen(true); }}><Plus size={16} />New calendar</Button> : undefined} />

      {shifts.isError && <ErrorState message={getErrorMessage(shifts.error)} onRetry={() => void shifts.refetch()} />}

      {(calendars.data ?? []).length === 0 ? (
        <Card><EmptyState title="No holiday calendars" description="Create a calendar, add holiday dates, then assign it to a shift."
          action={canManage ? <Button onClick={() => { setName(''); setCreateError(''); setCreateOpen(true); }}><Plus size={16} />New calendar</Button> : undefined} /></Card>
      ) : (
        <>
          <section className="grid gap-3 sm:grid-cols-2 xl:grid-cols-4" aria-label="Holiday calendar summary">
            <Kpi label="Calendars" value={(calendars.data ?? []).length} hint="Active holiday calendars" icon={<CalendarDays size={18} />} tone="violet" />
            <Kpi label="Holiday dates" value={allHolidays} hint="Across all calendars" icon={<CalendarCheck2 size={18} />} tone="blue" />
            <Kpi label="Upcoming" value={upcomingCount} hint={current ? current.name : 'Select a calendar'} icon={<Clock3 size={18} />} tone="amber" />
            <Kpi label="Assigned shifts" value={currentShifts.length} hint={currentShifts.length ? currentShifts.map((shift) => shift.name).join(', ') : 'No shifts assign this calendar'} icon={<CalendarDays size={18} />} tone="green" />
          </section>

          <div className="grid min-w-0 gap-4 xl:grid-cols-[300px_minmax(0,1fr)]">
            <div className="space-y-4">
              <Card>
                <SectionTitle title={`Calendars (${(calendars.data ?? []).length})`} />
                <div className="divide-y divide-line">
                  {(calendars.data ?? []).map((calendar) => {
                    const assigned = (shifts.data ?? []).filter((shift) => shift.holidayCalendarId === calendar.id);
                    const active = calendar.id === current?.id;
                    return (
                      <button key={calendar.id} type="button" aria-pressed={active} onClick={() => setSelectedId(calendar.id)}
                        className={`w-full px-4 py-3 text-left transition ${active ? 'bg-mist' : 'hover:bg-mist'}`}>
                        <span className="flex items-start justify-between gap-2">
                          <span className="min-w-0">
                            <span className="block truncate text-sm font-semibold text-ink">{calendar.name}</span>
                            <span className="mt-1 block text-xs text-slate-500">{calendar.holidays.length} {calendar.holidays.length === 1 ? 'holiday' : 'holidays'}</span>
                          </span>
                          {active && <span className="mt-1 h-2 w-2 shrink-0 rounded-full bg-accent" aria-hidden="true" />}
                        </span>
                        <span className="mt-2 block truncate text-xs text-slate-500">{assigned.length === 0 ? 'No assigned shifts' : assigned.map((shift) => shift.name).join(', ')}</span>
                      </button>
                    );
                  })}
                </div>
              </Card>

              <Card>
                <SectionTitle title="Upcoming holidays" />
                {upcoming.length === 0
                  ? <EmptyState title="No upcoming holidays" description={current ? `${current.name} has no holiday dates from today onward.` : 'Select a calendar to see upcoming dates.'} />
                  : <ul className="divide-y divide-line">
                    {upcoming.map((holiday) => (
                      <li key={holiday.id} className="flex items-center gap-3 px-4 py-3">
                        <span className="brand-soft grid h-9 w-9 shrink-0 place-items-center rounded-lg"><CalendarDays size={15} /></span>
                        <span className="min-w-0"><span className="block truncate text-sm font-medium text-ink">{holiday.name}</span>
                          <span className="block text-xs text-slate-500">{formatDate(holiday.date)}</span></span>
                      </li>
                    ))}
                  </ul>}
              </Card>
            </div>

            <Card className="min-w-0">
              {!current ? <EmptyState title="Select a calendar" description="Choose a holiday calendar to view its dates." />
                : (
                  <>
                    <div className="flex flex-wrap items-start justify-between gap-3 border-b border-line px-4 py-4">
                      <div className="min-w-0">
                        <h2 className="text-lg font-semibold text-ink">{current.name}</h2>
                        <p className="mt-1 text-xs text-slate-500">
                          {calendarHolidays.length} {calendarHolidays.length === 1 ? 'holiday' : 'holidays'} · {currentShifts.length === 0 ? 'No assigned shifts' : `Assigned to ${currentShifts.map((shift) => shift.name).join(', ')}`}
                        </p>
                      </div>
                      {canManage && <Button variant="secondary" className="px-3 py-2 text-xs" onClick={() => openAdd(selectedDate ?? '')}><Plus size={15} />Add holiday</Button>}
                    </div>
                    <Tabs items={[{ id: 'calendar', label: 'Calendar' }, { id: 'list', label: `List (${calendarHolidays.length})` }]} active={view} onChange={(id) => setView(id as View)} />

                    {view === 'calendar' ? (
                      <div className="space-y-4 p-4">
                        <div className="flex flex-wrap items-center justify-between gap-3">
                          <div className="flex flex-wrap items-center gap-2">
                            <Button variant="secondary" className="px-2.5 py-2" aria-label="Previous month" onClick={() => goToMonth(-1)}><ChevronLeft size={16} /></Button>
                            <h3 className="min-w-40 text-center text-sm font-semibold text-ink" aria-live="polite">{monthName(cursor.year, cursor.month)}</h3>
                            <Button variant="secondary" className="px-2.5 py-2" aria-label="Next month" onClick={() => goToMonth(1)}><ChevronRight size={16} /></Button>
                            <Button variant="secondary" className="px-3 py-2 text-xs" onClick={goToToday}>Today</Button>
                          </div>
                          <p className="text-xs text-slate-500">{monthHolidayCount} {monthHolidayCount === 1 ? 'holiday' : 'holidays'} this month</p>
                        </div>

                        <div className="overflow-x-auto">
                          <table className="w-full min-w-[620px] table-fixed border-separate border-spacing-1" aria-label={`${monthName(cursor.year, cursor.month)} holiday calendar`}>
                            <caption className="sr-only">Monthly holiday calendar for {current.name}. Use the day buttons to view holiday details.</caption>
                            <thead>
                              <tr>{WEEKDAYS.map((weekday) => <th key={weekday} scope="col" className="pb-1 text-center text-[11px] font-semibold uppercase tracking-wide text-slate-500">{weekday}</th>)}</tr>
                            </thead>
                            <tbody>
                              {Array.from({ length: 6 }, (_, week) => (
                                <tr key={week}>
                                  {grid.dates.slice(week * 7, week * 7 + 7).map((date) => {
                                    const inMonth = date.startsWith(monthPrefix);
                                    if (!inMonth) return <td key={date} aria-hidden="true" />;
                                    const day = Number(date.slice(-2));
                                    const dayHolidays = holidaysOn(calendarHolidays, date);
                                    const isToday = date === today;
                                    const isSelected = date === selectedDate;
                                    return (
                                      <td key={date} className="align-top">
                                        <button type="button" onClick={() => setSelectedDate(date)} aria-pressed={isSelected}
                                          aria-current={isToday ? 'date' : undefined}
                                          aria-label={`${formatDate(date)}${isToday ? ', today' : ''}${dayHolidays.length ? `, ${dayHolidays.map((holiday) => holiday.name).join(', ')}` : ', no holiday'}`}
                                          className={`flex min-h-[64px] w-full flex-col items-start rounded-lg border p-1.5 text-left text-xs transition sm:min-h-[84px] sm:p-2 ${dayHolidays.length ? 'brand-soft border-line' : 'border-line bg-white hover:bg-mist'} ${isToday ? 'border-accent' : ''} ${isSelected ? 'ring-2 ring-[color:var(--focus)] ring-offset-1 ring-offset-[color:var(--surface)]' : ''}`}>
                                          <span className="flex w-full items-center justify-between gap-1">
                                            <span className="font-semibold">{day}</span>
                                            {isToday && <span className="text-[9px] font-semibold text-accent">Today</span>}
                                          </span>
                                          {dayHolidays.length > 0 && (
                                            <span className="mt-1 block w-full truncate text-[10px] font-medium text-accent">
                                              {dayHolidays[0].name}{dayHolidays.length > 1 ? ` +${dayHolidays.length - 1}` : ''}
                                            </span>
                                          )}
                                        </button>
                                      </td>
                                    );
                                  })}
                                </tr>
                              ))}
                            </tbody>
                          </table>
                        </div>

                        {selectedDate && (
                          <div className="rounded-xl border border-line bg-mist p-3 sm:p-4" aria-live="polite">
                            <div className="flex flex-wrap items-start justify-between gap-3">
                              <div>
                                <h3 className="text-sm font-semibold text-ink">{formatDate(selectedDate)}</h3>
                                <p className="mt-1 text-xs text-slate-500">{selectedDayHolidays.length ? 'Holiday details' : 'No holiday is scheduled on this date.'}</p>
                              </div>
                              {canManage && <Button variant="secondary" className="px-3 py-2 text-xs" onClick={() => openAdd(selectedDate)}><Plus size={14} />Add holiday</Button>}
                            </div>
                            {selectedDayHolidays.length > 0 && (
                              <ul className="mt-3 space-y-2">
                                {selectedDayHolidays.map((holiday) => (
                                  <li key={holiday.id} className="flex items-center justify-between gap-3 rounded-lg border border-line bg-white px-3 py-2">
                                    <span className="min-w-0 truncate text-sm font-medium text-ink">{holiday.name}</span>
                                    {holidayActions(holiday)}
                                  </li>
                                ))}
                              </ul>
                            )}
                          </div>
                        )}
                      </div>
                    ) : (
                      <div className="p-4">
                        {sortedHolidays.length === 0
                          ? <EmptyState title="No holidays in this calendar" description="Add the dates your organization observes." />
                          : <ul className="divide-y divide-line rounded-xl border border-line">
                            {sortedHolidays.map((holiday) => (
                              <li key={holiday.id} className="flex flex-wrap items-center justify-between gap-3 px-3 py-3 sm:px-4">
                                <div className="flex min-w-0 items-center gap-3">
                                  <span className="brand-soft grid h-9 w-9 shrink-0 place-items-center rounded-lg"><CalendarDays size={15} /></span>
                                  <div className="min-w-0">
                                    <p className="truncate text-sm font-medium text-ink">{holiday.name}</p>
                                    <p className="text-xs text-slate-500">{formatDate(holiday.date)}</p>
                                  </div>
                                  {holiday.date >= today && <span className="brand-soft shrink-0 rounded-full px-2 py-0.5 text-[10px] font-semibold">Upcoming</span>}
                                </div>
                                {holidayActions(holiday)}
                              </li>
                            ))}
                          </ul>}
                      </div>
                    )}
                  </>
                )}
            </Card>
          </div>
        </>
      )}

      <Modal open={formOpen} onClose={() => { setFormOpen(false); setEditing(null); setFormError(''); }} title={editing ? 'Edit holiday' : 'Add holiday'}>
        <form className="space-y-4" onSubmit={(event) => { event.preventDefault(); if (form.date && form.name.trim()) saveHoliday.mutate(); }}>
          <Input label="Holiday date" type="date" required value={form.date} onChange={(event) => setForm({ ...form, date: event.target.value })} />
          <Input label="Holiday name" required maxLength={100} value={form.name} onChange={(event) => setForm({ ...form, name: event.target.value })} />
          {formError && <p role="alert" className="text-sm text-rose-700">{formError}</p>}
          <div className="flex justify-end gap-2">
            <Button type="button" variant="secondary" onClick={() => { setFormOpen(false); setEditing(null); setFormError(''); }}>Cancel</Button>
            <Button type="submit" loading={saveHoliday.isPending} disabled={!form.date || !form.name.trim()}>{editing ? 'Save holiday' : 'Add holiday'}</Button>
          </div>
        </form>
      </Modal>

      <Modal open={createOpen} onClose={() => setCreateOpen(false)} title="New holiday calendar">
        <form className="space-y-4" onSubmit={(event) => { event.preventDefault(); if (name.trim()) create.mutate(); }}>
          <Input label="Calendar name" required maxLength={100} value={name} onChange={(event) => setName(event.target.value)} />
          {createError && <p role="alert" className="text-sm text-rose-700">{createError}</p>}
          <div className="flex justify-end gap-2"><Button type="button" variant="secondary" onClick={() => setCreateOpen(false)}>Cancel</Button>
            <Button type="submit" loading={create.isPending} disabled={!name.trim()}>Create calendar</Button></div>
        </form>
      </Modal>

      <ConfirmDialog open={Boolean(deleting)} title="Remove holiday"
        description={deleting ? `Remove "${deleting.holiday.name}" from ${current?.name ?? 'this calendar'}? Shifts assigned to this calendar will no longer treat that day as a holiday.` : ''}
        confirmLabel="Remove holiday" requireReason={false} busy={removeHoliday.isPending}
        onCancel={() => setDeleting(null)} onConfirm={() => { if (deleting) removeHoliday.mutate(deleting); }} />
    </div>
  );
}
