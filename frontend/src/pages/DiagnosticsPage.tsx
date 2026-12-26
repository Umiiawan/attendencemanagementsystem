import { useQuery } from '@tanstack/react-query';
import { Activity, Database, HardDrive, RadioTower, ShieldCheck, Timer } from 'lucide-react';
import { api, getErrorMessage } from '../lib/api';
import { formatDateTime, formatTime } from '../lib/format';
import { useHealth } from '../lib/hooks/useHealth';
import { branding } from '../lib/branding';
import { appVersion } from '../lib/version';
import { Card } from '../components/ui/Card';
import { PageHeader } from '../components/ui/PageHeader';
import { StatusBadge } from '../components/ui/StatusBadge';
import { EmptyState, ErrorState, SectionTitle, Skeleton } from '../components/ui/primitives';
import { useLicense } from '../features/license/hooks/useLicense';
import { useSettings } from '../features/settings/hooks/useSettings';
import type { DeviceRow, DeviceSyncStatus, Page } from '../lib/types';

export function DiagnosticsPage() {
  const health = useHealth(15_000);
  const license = useLicense();
  const settings = useSettings();
  const devices = useQuery({ queryKey: ['diag', 'devices'], queryFn: async () => (await api.get<Page<DeviceRow>>('/devices', { params: { page: 1, pageSize: 100 } })).data });
  const firstDevice = devices.data?.items[0];
  const sync = useQuery({
    queryKey: ['diag', 'sync', firstDevice?.id],
    enabled: Boolean(firstDevice),
    queryFn: async () => (await api.get<DeviceSyncStatus>(`/devices/${firstDevice!.id}/sync-status`)).data
  });

  const lastSync = (devices.data?.items ?? []).reduce<string | null>((latest, device) => {
    if (!device.lastSyncAt) return latest;
    return !latest || new Date(device.lastSyncAt) > new Date(latest) ? device.lastSyncAt : latest;
  }, null);

  return (
    <div className="space-y-5">
      <PageHeader title="Diagnostics" description="Values here come from live endpoints. Anything without an endpoint is shown as unavailable." />
      <section className="grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
        <Card className="p-4"><div className="flex items-center gap-2 text-xs text-slate-500"><Activity size={14} />API health</div>
          <div className="mt-2 flex items-center justify-between"><StatusBadge status={health.state === 'online' ? 'healthy' : health.state === 'offline' ? 'error' : 'pending'} label={health.state} />
            <span className="text-xs text-slate-400">{health.checkedAt ? formatTime(health.checkedAt) : '—'}</span></div></Card>
        <Card className="p-4"><div className="flex items-center gap-2 text-xs text-slate-500"><Database size={14} />Database</div>
          <div className="mt-2"><StatusBadge status={health.state === 'online' ? 'healthy' : 'error'} label={health.state === 'online' ? 'Reachable (health probe)' : 'Not confirmed'} /></div></Card>
        <Card className="p-4"><div className="flex items-center gap-2 text-xs text-slate-500"><ShieldCheck size={14} />License</div>
          <div className="mt-2"><StatusBadge status={license.data?.isReadOnly ? 'expired' : license.data?.status} /> <span className="ml-2 text-xs text-slate-500">{license.data ? `${license.data.daysRemaining} days` : '—'}</span></div></Card>
        <Card className="p-4"><div className="flex items-center gap-2 text-xs text-slate-500"><Timer size={14} />Installation time zone</div>
          <div className="mt-2 text-sm font-semibold text-ink">{settings.data?.timeZone ?? (settings.isLoading ? 'Loading…' : 'Unavailable')}</div></Card>
      </section>

      <div className="grid gap-4 xl:grid-cols-2">
        <Card>
          <SectionTitle title="Runtime information" />
          <dl className="divide-y divide-line text-sm">
            <Row label="Product name" value={branding.productName} />
            <Row label="Client brand" value={branding.clientBrand} />
            <Row label="Application version" value={`v${appVersion}`} />
            <Row label="Worker status" value="Unavailable — worker exposes no status endpoint" />
            <Row label="Realtime connection" value="Reported on the Live monitoring page (per-hub)" />
            <Row label="Realtime transport" value="SignalR over same-origin /ws/*" />
            <Row label="Last successful device sync" value={lastSync ? formatDateTime(lastSync) : 'No successful sync recorded'} />
            <Row label="Devices online" value={`${(devices.data?.items ?? []).filter((device) => device.status === 'online').length}/${devices.data?.items.length ?? 0}`} />
            <Row label="Backup configuration" value={settings.data ? `${settings.data.backupDirectory} · cron ${settings.data.backupCron} · retain ${settings.data.backupRetentionDays}d` : 'Unavailable'} />
            <Row label="Last backup run" value="Unavailable — backup runs in the worker and reports to logs only" />
            <Row label="License clock guard" value={license.data?.status === 'ClockRollback' ? 'Rollback detected — read-only' : 'No rollback detected'} />
          </dl>
        </Card>
        <Card>
          <SectionTitle title="Device synchronization" />
          {devices.isLoading ? <Skeleton rows={4} /> : devices.isError ? <div className="p-4"><ErrorState message={getErrorMessage(devices.error)} onRetry={() => void devices.refetch()} /></div>
            : (devices.data?.items.length ?? 0) === 0 ? <EmptyState title="No devices registered" /> : (
              <ul className="divide-y divide-line">
                {devices.data!.items.map((device) => (
                  <li key={device.id} className="flex items-center gap-3 px-4 py-2.5">
                    <RadioTower size={15} className={device.status === 'online' ? 'text-emerald-600' : 'text-slate-400'} />
                    <div className="min-w-0 flex-1"><p className="truncate text-sm font-medium text-ink">{device.name}</p>
                      <p className="text-xs text-slate-500">{device.lastError ?? `last sync ${device.lastSyncAt ? formatDateTime(device.lastSyncAt) : 'never'}`}</p></div>
                    <StatusBadge status={device.isEnabled ? device.status : 'disabled'} />
                  </li>
                ))}
              </ul>
            )}
          {sync.data && <div className="border-t border-line p-4 text-xs text-slate-500">
            <p className="font-semibold text-slate-700">Latest sync state ({firstDevice?.name})</p>
            <p className="mt-1">Attempts: {sync.data.lastAttemptAt ? formatDateTime(sync.data.lastAttemptAt) : '—'} · failures {sync.data.consecutiveFailures} · next {sync.data.nextAttemptAt ? formatDateTime(sync.data.nextAttemptAt) : '—'}</p>
            <p className="mt-1 flex items-center gap-1"><HardDrive size={12} />Cursor {sync.data.cursor ?? 'not set'}</p>
          </div>}
        </Card>
      </div>
      <p className="text-xs text-slate-500">Unavailable values are intentional: the backend does not expose a worker status or backup-result endpoint yet, so no healthy state is invented.</p>
    </div>
  );
}

function Row({ label, value }: { label: string; value: string }) {
  return <div className="flex flex-wrap justify-between gap-2 px-4 py-2.5"><dt className="text-slate-500">{label}</dt><dd className="text-right font-medium text-ink">{value}</dd></div>;
}
