import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { Bell, CheckCheck, CircleAlert } from 'lucide-react';
import { useAuthStore } from '../../../lib/auth';
import { userHasAnyPermission, userHasPermission } from '../../../lib/permissions';
import { api, getErrorMessage } from '../../../lib/api';
import { formatDateTime, formatRelativeTime } from '../../../lib/format';
import { Button } from '../../../components/ui/Button';
import { Select, Checkbox } from '../../../components/ui/forms';
import { Pagination } from '../../../components/ui/DataTable';
import { EmptyState, ErrorState, Skeleton } from '../../../components/ui/primitives';
import type { DeviceRow, Page } from '../../../lib/types';
import {
  useAcknowledgeNotification, useMarkAllNotificationsRead, useMarkNotificationRead, useNotifications
} from '../hooks/useNotifications';

export function NotificationFeed() {
  const [page, setPage] = useState(1);
  const [category, setCategory] = useState('');
  const [severity, setSeverity] = useState('');
  const [deviceId, setDeviceId] = useState('');
  const [unreadOnly, setUnreadOnly] = useState(false);
  const pageSize = 10;
  const user = useAuthStore(v => v.user);
  const canReadDevices = userHasAnyPermission(user, ['devices.view', 'devices.sync', 'devices.discovery', 'devices.mapping', 'live.view', 'employees.credentials']);
  const canReviewDiscovery = userHasPermission(user, 'devices.discovery');
  const notifications = useNotifications({ page, pageSize, severity, deviceId, unreadOnly, category });
  const devices = useQuery({ queryKey: ['notifications', 'devices'], enabled: canReadDevices, queryFn: async () => (await api.get<Page<DeviceRow>>('/devices', { params: { page: 1, pageSize: 100 } })).data });
  const admin = useAuthStore(s => s.hasRole("admin"));
  const acknowledge = useAcknowledgeNotification();
  const markRead = useMarkNotificationRead();
  const markAll = useMarkAllNotificationsRead();

  function changeFilter(update: () => void) { update(); setPage(1); }

  return (
    <div className="space-y-4">
      <div className="grid gap-3 rounded-xl border border-line bg-slate-50/60 p-3 sm:grid-cols-[1fr_1fr_auto] sm:items-end">
        <Select label="Category" value={category} onChange={(event) => changeFilter(() => setCategory(event.target.value))}><option value="">All categories</option><option value="attendance_snapshot_unavailable">Attendance snapshot</option></Select>
        <Select label="Severity" value={severity} onChange={(event) => changeFilter(() => setSeverity(event.target.value))}>
          <option value="">All severities</option>
          <option value="critical">Critical</option>
          <option value="warning">Warning</option>
          <option value="info">Info</option>
        </Select>
        {canReadDevices && <Select label="Device" value={deviceId} onChange={(event) => changeFilter(() => setDeviceId(event.target.value))}>
          <option value="">All devices</option>
          {(devices.data?.items ?? []).map((device) => <option key={device.id} value={device.id}>{device.name}</option>)}
        </Select>}
        <div className="flex flex-wrap items-center gap-3 pb-1">
          <Checkbox label="Unread only" checked={unreadOnly} onChange={(value) => changeFilter(() => setUnreadOnly(value))} />
          <Button variant="secondary" className="px-3 py-1.5 text-xs" loading={markAll.isPending}
            onClick={() => markAll.mutate({ severity: severity || undefined, deviceId: deviceId || undefined, category: category || undefined })}>
            <CheckCheck size={14} />Mark all read
          </Button>
        </div>
      </div>

      {notifications.isLoading ? <Skeleton rows={5} />
        : notifications.isError ? <ErrorState message={getErrorMessage(notifications.error)} onRetry={() => void notifications.refetch()} />
        : !notifications.data?.items.length ? <EmptyState title="No notifications" description="Device lifecycle, synchronization and discovery approvals appear here." />
        : (
          <ul className="divide-y divide-line overflow-hidden rounded-xl border border-line bg-white">
            {notifications.data.items.map((item) => (
              <li key={item.id} className={`p-4 ${item.isRead ? '' : 'bg-blue-50/40'}`}>
                <div className="flex items-start gap-3">
                  <span className={`mt-0.5 grid h-8 w-8 shrink-0 place-items-center rounded-full ${item.severity === 'critical' ? 'bg-rose-100 text-rose-700' : item.severity === 'warning' ? 'bg-amber-100 text-amber-700' : 'bg-blue-100 text-blue-700'}`}>
                    {item.severity === 'info' ? <Bell size={15} /> : <CircleAlert size={15} />}
                  </span>
                  <div className="min-w-0 flex-1">
                    <div className="flex flex-wrap items-center gap-2">
                      <p className="font-semibold text-ink">{item.title}</p>
                      <span className={`rounded-full px-2 py-0.5 text-[10px] font-semibold uppercase ${item.severity === 'critical' ? 'bg-rose-50 text-rose-700' : item.severity === 'warning' ? 'bg-amber-50 text-amber-700' : 'bg-blue-50 text-blue-700'}`}>{item.severity}</span>
                      {!item.isRead && <span className="rounded-full bg-accent/10 px-2 py-0.5 text-[10px] font-semibold text-accent">Unread</span>}
                    </div>
                    <p className="mt-1 text-sm text-slate-600">{item.message}</p>
                    <p className="mt-1.5 text-xs text-slate-500" title={formatDateTime(item.createdAt)}>
                      {formatRelativeTime(item.createdAt)} · {formatDateTime(item.createdAt)}
                      {item.deviceName ? ` · ${item.deviceName}` : ''}
                    </p>
                    <div className="mt-2 flex flex-wrap items-center gap-3">
                      {item.category === 'attendance_snapshot_unavailable' && item.eventId ? <Link to={`/?attendanceLog=${item.eventId}`} className="text-xs font-semibold text-accent">Open attendance record</Link> : item.category === 'discovered_device_approval'
                        ? (canReviewDiscovery && <Link to="/network-discovery" className="text-xs font-semibold text-accent">Review discovery</Link>)
                        : (item.deviceId && canReadDevices && <Link to="/devices" className="text-xs font-semibold text-accent">Open device</Link>)}
                      {item.acknowledgedAt ? <span className="text-xs text-slate-500">Acknowledged {formatRelativeTime(item.acknowledgedAt)}</span> : admin && <Button variant="ghost" className="px-2 py-1 text-xs" loading={acknowledge.isPending} onClick={() => acknowledge.mutate(item.id)}>Acknowledge</Button>}
                      {!item.isRead && (
                        <Button variant="ghost" className="px-2 py-1 text-xs" loading={markRead.isPending} onClick={() => markRead.mutate(item.id)}>
                          Mark read
                        </Button>
                      )}
                    </div>
                  </div>
                </div>
              </li>
            ))}
          </ul>
        )}
      {acknowledge.isError && <ErrorState message={getErrorMessage(acknowledge.error)}/>}
      {notifications.data && <Pagination page={page} pageSize={pageSize} total={notifications.data.total} onPage={setPage} />}
    </div>
  );
}
