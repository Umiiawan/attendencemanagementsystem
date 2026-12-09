import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { CalendarDays, Plus, Trash2 } from 'lucide-react';
import { api, getErrorMessage } from '../../lib/api';
import { useAuthStore } from '../../lib/auth';
import { useToast } from '../../components/ui/Toast';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import { Input } from '../../components/ui/Input';
import { Modal } from '../../components/ui/Modal';
import { PageHeader } from '../../components/ui/PageHeader';
import { Drawer } from '../../components/ui/Drawer';
import { EmptyState } from '../../components/ui/primitives';
import { formatDate } from '../../lib/format';
import type { HolidayCalendar, Shift } from '../../lib/types';

export function HolidayCalendarsPage() {
  const admin = useAuthStore((state) => state.hasRole('admin'));
  const toast = useToast();
  const queryClient = useQueryClient();
  const [selected, setSelected] = useState<HolidayCalendar | null>(null);
  const [createOpen, setCreateOpen] = useState(false);
  const [name, setName] = useState('');
  const [form, setForm] = useState({ date: '', name: '' });
  const [error, setError] = useState('');
  const [deletingId, setDeletingId] = useState<string | null>(null);

  const calendars = useQuery({ queryKey: ['calendars'], queryFn: async () => (await api.get<HolidayCalendar[]>('/holiday-calendars')).data });
  const shifts = useQuery({ queryKey: ['shifts', 'assignments'], queryFn: async () => (await api.get<Shift[]>('/shifts')).data });
  const current = calendars.data?.find((calendar) => calendar.id === selected?.id) ?? null;

  const create = useMutation({
    mutationFn: async () => (await api.post<HolidayCalendar>('/holiday-calendars', { name: name.trim() })).data,
    onSuccess: (calendar) => { toast('Calendar created'); setCreateOpen(false); setName(''); void queryClient.invalidateQueries({ queryKey: ['calendars'] }); setSelected(calendar); },
    onError: (mutationError) => setError(getErrorMessage(mutationError))
  });
  const addHoliday = useMutation({
    mutationFn: async () => api.post(`/holiday-calendars/${selected?.id}/holidays`, { date: form.date, name: form.name.trim() }),
    onSuccess: () => { toast('Holiday added'); setForm({ date: '', name: '' }); void queryClient.invalidateQueries({ queryKey: ['calendars'] }); },
    onError: (mutationError) => setError(getErrorMessage(mutationError))
  });
  const removeHoliday = useMutation({
    mutationFn: async (holidayId: string) => api.delete(`/holiday-calendars/${selected?.id}/holidays/${holidayId}`),
    onSuccess: () => { toast('Holiday removed'); setDeletingId(null); void queryClient.invalidateQueries({ queryKey: ['calendars'] }); },
    onError: (mutationError) => toast(getErrorMessage(mutationError), 'error')
  });

  return (
    <div className="space-y-5">
      <PageHeader title="Holiday calendars" description="Holiday dates are excluded from absence marking and deny scheduled-building access."
        actions={admin ? <Button onClick={() => { setName(''); setError(''); setCreateOpen(true); }}><Plus size={16} />New calendar</Button> : undefined} />
      {(calendars.isError || shifts.isError) && <Card className="p-3 text-sm text-rose-700">{getErrorMessage(calendars.error ?? shifts.error)}</Card>}
      <div className="grid gap-4 lg:grid-cols-2 xl:grid-cols-3">
        {(calendars.data ?? []).map((calendar) => {
          const assigned = (shifts.data ?? []).filter((shift) => shift.holidayCalendarId === calendar.id);
          return (
            <Card key={calendar.id} className="flex flex-col p-5">
              <div className="flex items-start justify-between gap-2">
                <div className="flex items-center gap-2"><span className="grid h-9 w-9 place-items-center rounded-xl bg-blue-50 text-accent"><CalendarDays size={17} /></span>
                  <div><h2 className="font-semibold text-ink">{calendar.name}</h2><p className="text-xs text-slate-500">{calendar.holidays.length} holidays</p></div></div>
                <Button variant="secondary" className="px-2.5 py-1.5 text-xs" onClick={() => { setSelected(calendar); setForm({ date: '', name: '' }); setError(''); }}>Manage</Button>
              </div>
              <p className="mt-3 text-xs text-slate-500">Used by {assigned.length === 0 ? 'no shift' : assigned.map((shift) => shift.name).join(', ')}</p>
            </Card>
          );
        })}
        {(calendars.data ?? []).length === 0 && !calendars.isLoading && <Card className="lg:col-span-2 xl:col-span-3"><EmptyState title="No holiday calendars" description="Create a calendar, add holiday dates, then assign it to a shift." /></Card>}
      </div>

      <Drawer open={Boolean(current)} title={current?.name ?? 'Calendar'} subtitle="Add and remove holiday dates" onClose={() => setSelected(null)}
        footer={admin ? <Button variant="secondary" onClick={() => setSelected(null)}>Close</Button> : <Button variant="secondary" onClick={() => setSelected(null)}>Close</Button>}>
        {admin && (
          <form className="mb-5 grid gap-3 sm:grid-cols-[1fr_1fr_auto] sm:items-end" onSubmit={(event) => { event.preventDefault(); if (form.date && form.name.trim()) addHoliday.mutate(); }}>
            <Input label="Holiday date" type="date" required value={form.date} onChange={(event) => setForm({ ...form, date: event.target.value })} />
            <Input label="Holiday name" required maxLength={100} value={form.name} onChange={(event) => setForm({ ...form, name: event.target.value })} />
            <Button type="submit" loading={addHoliday.isPending} disabled={!form.date || !form.name.trim()}><Plus size={15} />Add</Button>
            {error && <p role="alert" className="text-sm text-rose-700 sm:col-span-3">{error}</p>}
          </form>
        )}
        {(current?.holidays.length ?? 0) === 0 ? <EmptyState title="No holidays in this calendar" description="Add the dates your organization observes." />
          : <ul className="divide-y divide-line rounded-xl border border-line">
            {current!.holidays.map((holiday) => (
              <li key={holiday.id} className="flex items-center justify-between gap-3 px-4 py-2.5">
                <div><p className="text-sm font-medium text-ink">{holiday.name}</p><p className="text-xs text-slate-500">{formatDate(holiday.date)}</p></div>
                {admin && <Button variant="ghost" className="p-2 text-rose-700" aria-label={`Delete ${holiday.name}`} onClick={() => setDeletingId(holiday.id)}><Trash2 size={15} /></Button>}
              </li>
            ))}
          </ul>}
        <Modal open={Boolean(deletingId)} onClose={() => setDeletingId(null)} title="Remove holiday">
          <p className="text-sm text-slate-600">Remove this date from the calendar? Shifts assigned to it will no longer treat the day as a holiday.</p>
          <div className="mt-4 flex justify-end gap-2"><Button variant="secondary" onClick={() => setDeletingId(null)}>Cancel</Button>
            <Button variant="danger" loading={removeHoliday.isPending} onClick={() => deletingId && removeHoliday.mutate(deletingId)}>Remove</Button></div>
        </Modal>
      </Drawer>

      <Modal open={createOpen} onClose={() => setCreateOpen(false)} title="New holiday calendar">
        <form className="space-y-4" onSubmit={(event) => { event.preventDefault(); create.mutate(); }}>
          <Input label="Calendar name" required maxLength={100} value={name} onChange={(event) => setName(event.target.value)} />
          {error && <p role="alert" className="text-sm text-rose-700">{error}</p>}
          <div className="flex justify-end gap-2"><Button type="button" variant="secondary" onClick={() => setCreateOpen(false)}>Cancel</Button>
            <Button type="submit" loading={create.isPending} disabled={!name.trim()}>Create calendar</Button></div>
        </form>
      </Modal>
    </div>
  );
}
