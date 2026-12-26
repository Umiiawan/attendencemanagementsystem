import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Moon, Plus } from 'lucide-react';
import { api, getErrorMessage } from '../../lib/api';
import { useAuthStore } from '../../lib/auth';
import { useToast } from '../../components/ui/Toast';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import { Input } from '../../components/ui/Input';
import { Modal } from '../../components/ui/Modal';
import { PageHeader } from '../../components/ui/PageHeader';
import { StatusBadge } from '../../components/ui/StatusBadge';
import { Checkbox, FormGrid, Select } from '../../components/ui/forms';
import { ConfirmDialog } from '../../components/ui/ConfirmDialog';
import { DataTable, type Column } from '../../components/ui/DataTable';
import { clockTime } from '../../lib/format';
import type { HolidayCalendar, Shift } from '../../lib/types';

const DAYS = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];
const normalizeTime = (value: string) => (value.length === 5 ? `${value}:00` : value);
const empty = { name: '', startTime: '09:00', endTime: '17:00', graceMinutes: 0, workingDays: [1, 2, 3, 4, 5] as number[], holidayCalendarId: '', breakMinutes: 0, halfDayThresholdMinutes: 0, isActive: true };

export function ShiftsPage() {
  const hasPermission = useAuthStore((state) => state.hasPermission);
  const canCreate = hasPermission('shifts.create');
  const canEdit = hasPermission('shifts.edit');
  const canDelete = hasPermission('shifts.delete');
  const toast = useToast();
  const queryClient = useQueryClient();
  const [open, setOpen] = useState(false);
  const [editing, setEditing] = useState<Shift | null>(null);
  const [form, setForm] = useState(empty);
  const [error, setError] = useState('');
  const [deleting, setDeleting] = useState<Shift | null>(null);

  const shifts = useQuery({ queryKey: ['shifts'], queryFn: async () => (await api.get<Shift[]>('/shifts')).data });
  const calendars = useQuery({ queryKey: ['calendars', 'options'], queryFn: async () => (await api.get<HolidayCalendar[]>('/holiday-calendars')).data });

  const save = useMutation({
    mutationFn: async () => {
      const payload = {
        name: form.name.trim(), startTime: normalizeTime(form.startTime), endTime: normalizeTime(form.endTime), graceMinutes: form.graceMinutes,
        workingDays: form.workingDays.length ? form.workingDays.join(',') : null,
        holidayCalendarId: form.holidayCalendarId || null, breakMinutes: form.breakMinutes,
        halfDayThresholdMinutes: form.halfDayThresholdMinutes, isActive: form.isActive
      };
      return editing ? api.put(`/shifts/${editing.id}`, payload) : api.post('/shifts', payload);
    },
    onSuccess: () => { toast(editing ? 'Shift updated' : 'Shift created'); setOpen(false); void queryClient.invalidateQueries({ queryKey: ['shifts'] }); },
    onError: (mutationError) => setError(getErrorMessage(mutationError))
  });
  const remove = useMutation({
    mutationFn: async (id: string) => api.delete(`/shifts/${id}`),
    onSuccess: () => { toast('Shift deleted'); setDeleting(null); void queryClient.invalidateQueries({ queryKey: ['shifts'] }); },
    onError: (mutationError) => toast(getErrorMessage(mutationError), 'error')
  });

  function startCreate() { setEditing(null); setForm(empty); setError(''); setOpen(true); }
  function startEdit(shift: Shift) {
    setEditing(shift);
    setForm({
      name: shift.name, startTime: clockTime(shift.startTime), endTime: clockTime(shift.endTime), graceMinutes: shift.graceMinutes,
      workingDays: shift.workingDays ? shift.workingDays.split(',').map(Number) : [], holidayCalendarId: shift.holidayCalendarId ?? '',
      breakMinutes: shift.breakMinutes, halfDayThresholdMinutes: shift.halfDayThresholdMinutes, isActive: shift.isActive
    });
    setError(''); setOpen(true);
  }

  const columns: Column<Shift>[] = [
    { key: 'name', header: 'Shift', render: (row) => <div><p className="font-medium text-ink">{row.name}</p>
      <p className="text-xs text-slate-500">{clockTime(row.startTime)}–{clockTime(row.endTime)} {row.isOvernight && <span className="inline-flex items-center gap-1 text-violet-700"><Moon size={11} />overnight</span>}</p></div> },
    { key: 'days', header: 'Working days', render: (row) => row.workingDays ? row.workingDays.split(',').map((day) => DAYS[Number(day)]?.slice(0, 3)).join(' ') : 'Every day' },
    { key: 'rules', header: 'Rules', render: (row) => <span className="text-xs text-slate-500">grace {row.graceMinutes}m · break {row.breakMinutes}m · half-day ≤{row.halfDayThresholdMinutes || '—'}m</span> },
    { key: 'calendar', header: 'Holiday calendar', render: (row) => calendars.data?.find((calendar) => calendar.id === row.holidayCalendarId)?.name ?? '—' },
    { key: 'employees', header: 'Employees', align: 'right', render: (row) => row.employeeCount },
    { key: 'status', header: 'Status', render: (row) => <StatusBadge status={row.isActive ? 'active' : 'disabled'} /> },
    { key: 'actions', header: '', align: 'right', render: (row) => (canEdit || canDelete) ? (
      <div className="flex justify-end gap-2">{canEdit && <Button variant="secondary" className="px-2.5 py-1.5 text-xs" onClick={() => startEdit(row)}>Edit</Button>}
        {canDelete && <Button variant="ghost" className="px-2.5 py-1.5 text-xs text-rose-700" onClick={() => setDeleting(row)}>Delete</Button>}</div>
    ) : null }
  ];

  return (
    <div className="space-y-5">
      <PageHeader title="Shifts" description="Shift times are wall-clock times in the installation time zone; overnight shifts roll into the next day."
        actions={canCreate ? <Button onClick={startCreate}><Plus size={16} />New shift</Button> : undefined} />
      <DataTable columns={columns} rows={shifts.data ?? []} rowKey={(row) => row.id} loading={shifts.isLoading} minWidth={900}
        error={shifts.isError ? getErrorMessage(shifts.error) : null} onRetry={() => void shifts.refetch()}
        empty={<Card className="p-10 text-center text-sm text-slate-500">No shifts configured. Attendance cannot compute lateness without a shift.</Card>} />

      <Modal open={open} onClose={() => setOpen(false)} title={editing ? 'Edit shift' : 'New shift'} wide>
        <form className="space-y-4" onSubmit={(event) => { event.preventDefault(); save.mutate(); }}>
          <Input label="Shift name" required maxLength={50} value={form.name} onChange={(event) => setForm({ ...form, name: event.target.value })} />
          <FormGrid columns={3}>
            <Input label="Start time" type="time" required value={form.startTime} onChange={(event) => setForm({ ...form, startTime: event.target.value })} />
            <Input label="End time" type="time" required value={form.endTime} onChange={(event) => setForm({ ...form, endTime: event.target.value })} />
            <Input label="Grace minutes" type="number" min={0} max={720} value={form.graceMinutes} onChange={(event) => setForm({ ...form, graceMinutes: Number(event.target.value) })} />
          </FormGrid>
          <div>
            <p className="mb-2 text-sm font-medium text-slate-700">Working days</p>
            <div className="flex flex-wrap gap-2">
              {DAYS.map((day, index) => (
                <Checkbox key={day} label={day.slice(0, 3)} checked={form.workingDays.includes(index)}
                  onChange={(checked) => setForm({ ...form, workingDays: checked ? [...form.workingDays, index].sort() : form.workingDays.filter((value) => value !== index) })} />
              ))}
            </div>
            <p className="mt-1 text-xs text-slate-500">No selection means the shift applies every day. Non-working days never create absences.</p>
          </div>
          <FormGrid columns={3}>
            <Input label="Break minutes" type="number" min={0} max={1440} value={form.breakMinutes} onChange={(event) => setForm({ ...form, breakMinutes: Number(event.target.value) })} />
            <Input label="Half-day threshold (min)" type="number" min={0} max={1440} hint="0 disables the rule" value={form.halfDayThresholdMinutes} onChange={(event) => setForm({ ...form, halfDayThresholdMinutes: Number(event.target.value) })} />
            <Select label="Holiday calendar" value={form.holidayCalendarId} onChange={(event) => setForm({ ...form, holidayCalendarId: event.target.value })}>
              <option value="">No calendar</option>{(calendars.data ?? []).map((calendar) => <option key={calendar.id} value={calendar.id}>{calendar.name}</option>)}
            </Select>
          </FormGrid>
          <Checkbox label="Shift is active" checked={form.isActive} onChange={(value) => setForm({ ...form, isActive: value })} />
          {error && <p role="alert" className="text-sm text-rose-700">{error}</p>}
          <div className="flex justify-end gap-2"><Button type="button" variant="secondary" onClick={() => setOpen(false)}>Cancel</Button>
            <Button type="submit" loading={save.isPending} disabled={!form.name.trim() || form.startTime === form.endTime}>{editing ? 'Save changes' : 'Create shift'}</Button></div>
        </form>
      </Modal>
      <ConfirmDialog open={Boolean(deleting)} title="Delete shift" requireReason={false} confirmLabel="Delete"
        description={`Delete ${deleting?.name ?? ''}? Refused while employees are assigned.`}
        busy={remove.isPending} onCancel={() => setDeleting(null)} onConfirm={() => deleting && remove.mutate(deleting.id)} />
    </div>
  );
}
