import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ShieldAlert } from 'lucide-react';
import { api, getErrorMessage } from '../../lib/api';
import { formatDateTime, statusLabel } from '../../lib/format';
import { useAuthStore } from '../../lib/auth';
import { useToast } from '../../components/ui/Toast';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import { Input } from '../../components/ui/Input';
import { PageHeader } from '../../components/ui/PageHeader';
import { Tabs } from '../../components/ui/Tabs';
import { Textarea } from '../../components/ui/forms';
import { Modal } from '../../components/ui/Modal';
import { StatusBadge } from '../../components/ui/StatusBadge';
import { DataTable, Pagination, Toolbar, type Column } from '../../components/ui/DataTable';
import type { Alarm, Page } from '../../lib/types';

export function AlarmsPage() {
  const role = useAuthStore((state) => state.user?.role?.toLowerCase() ?? '');
  const toast = useToast();
  const queryClient = useQueryClient();
  const [tab, setTab] = useState<'open' | 'acknowledged'>('open');
  const [date, setDate] = useState('');
  const [page, setPage] = useState(1);
  const [resolving, setResolving] = useState<Alarm | null>(null);
  const [notes, setNotes] = useState('');

  const query = useQuery({
    queryKey: ['alarms', tab, page, date],
    queryFn: async () => {
      const response = await api.get<Page<Alarm>>('/door-events/alarms', { params: { acknowledged: tab === 'acknowledged', page, pageSize: 20 } });
      const items = date ? response.data.items.filter((alarm) => alarm.eventTime.startsWith(date)) : response.data.items;
      return { ...response.data, items, total: date ? items.length : response.data.total };
    }
  });

  const acknowledge = useMutation({
    mutationFn: async (id: string) => api.post(`/door-events/alarms/${id}/ack`),
    onSuccess: () => { toast('Alarm acknowledged'); void queryClient.invalidateQueries({ queryKey: ['alarms'] }); },
    onError: (error) => toast(getErrorMessage(error), 'error')
  });
  const resolve = useMutation({
    mutationFn: async (input: { id: string; notes: string }) => api.post(`/door-events/alarms/${input.id}/resolve`, { notes: input.notes }),
    onSuccess: () => {
      toast('Alarm resolved and recorded'); setResolving(null); setNotes('');
      void queryClient.invalidateQueries({ queryKey: ['alarms'] });
    },
    onError: (error) => toast(getErrorMessage(error), 'error')
  });

  const columns: Column<Alarm>[] = [
    { key: 'time', header: 'Detected', render: (row) => <span className="whitespace-nowrap">{formatDateTime(row.eventTime)}</span> },
    { key: 'type', header: 'Alarm', render: (row) => <span className="flex items-center gap-2 font-medium text-rose-700"><ShieldAlert size={14} />{statusLabel(row.result)}</span> },
    { key: 'severity', header: 'Severity', render: (row) => <StatusBadge status={severityTone(row.result)} label={severityLabel(row.result)} /> },
    { key: 'door', header: 'Door', render: (row) => row.doorName ?? '—' },
    { key: 'device', header: 'Device', render: (row) => row.deviceName ?? '—' },
    { key: 'reason', header: 'Reason', render: (row) => <span className="text-slate-500">{row.reason ?? '—'}</span> },
    { key: 'state', header: 'State', render: (row) => row.acknowledgedAt ? <span className="text-xs text-slate-500">Acknowledged {formatDateTime(row.acknowledgedAt)}</span> : <span className="text-xs font-semibold text-amber-700">Unresolved</span> },
    { key: 'actions', header: '', align: 'right', render: (row) => (
      <div className="flex justify-end gap-2">
        {!row.acknowledgedAt && <Button variant="secondary" className="px-2.5 py-1.5 text-xs" onClick={() => acknowledge.mutate(row.id)} disabled={acknowledge.isPending}>Acknowledge</Button>}
        {role === 'admin' && <Button variant="secondary" className="px-2.5 py-1.5 text-xs" onClick={() => { setResolving(row); setNotes(''); }}>Resolve</Button>}
      </div>
    ) }
  ];

  return (
    <div className="space-y-5">
      <PageHeader title="Security alarms" description="Forced-open and held-open alarms from device access events." />
      <Tabs items={[{ id: 'open', label: 'Unresolved' }, { id: 'acknowledged', label: 'Acknowledged' }]} active={tab} onChange={(id) => { setTab(id as 'open' | 'acknowledged'); setPage(1); }} />
      <Toolbar>
        <div className="min-w-44 flex-1"><Input label="Detected date" type="date" value={date} onChange={(event) => { setDate(event.target.value); setPage(1); }} /></div>
        <p className="ml-auto text-xs text-slate-500">Acknowledge stops escalation; resolve records the investigation notes.</p>
      </Toolbar>
      <DataTable columns={columns} rows={query.data?.items ?? []} rowKey={(row) => row.id}
        loading={query.isLoading} error={query.isError ? getErrorMessage(query.error) : null} onRetry={() => void query.refetch()}
        empty={<Card className="p-10 text-center text-sm text-slate-500">No alarms in this state.</Card>} />
      {query.data && <Pagination page={page} pageSize={20} total={query.data.total} onPage={setPage} />}

      <Modal open={Boolean(resolving)} onClose={() => setResolving(null)} title="Resolve alarm">
        <div className="space-y-4">
          <p className="text-sm text-slate-600">{resolving ? `${statusLabel(resolving.result)} · ${resolving.doorName ?? 'Door'} · ${formatDateTime(resolving.eventTime)}` : ''}</p>
          <Textarea label="Investigation notes" required rows={4} maxLength={1000} value={notes} onChange={(event) => setNotes(event.target.value)} />
          <div className="flex justify-end gap-2">
            <Button variant="secondary" onClick={() => setResolving(null)}>Cancel</Button>
            <Button loading={resolve.isPending} disabled={notes.trim().length < 3}
              onClick={() => resolving && resolve.mutate({ id: resolving.id, notes: notes.trim() })}>Resolve alarm</Button>
          </div>
        </div>
      </Modal>
    </div>
  );
}

// Severity is derived from the normalized event type; it is not stored by the backend.
function severityLabel(result: string) {
  if (result === 'forced' || result === 'emergency_unlock') return 'Critical';
  if (result === 'held_open') return 'High';
  return 'Medium';
}
function severityTone(result: string) {
  if (result === 'forced' || result === 'emergency_unlock') return 'error';
  if (result === 'held_open') return 'late';
  return 'pending';
}
