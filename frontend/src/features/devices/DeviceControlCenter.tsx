import { useEffect, useState } from 'react';
import { useQuery, useMutation } from '@tanstack/react-query';
import {
  Wifi, Cpu, Globe, Activity, AlertTriangle,
  History, CheckCircle, XCircle, Loader2,
  ChevronRight, Search,
  Minus, Plus,
  Shield, X, RotateCcw
} from 'lucide-react';
import { api, getErrorMessage } from '../../lib/api';
import { useAuthStore } from '../../lib/auth';
import { useSignalRStore } from '../../lib/signalr';
import { useToast } from '../../components/ui/Toast';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import { PageHeader } from '../../components/ui/PageHeader';
import { StatusBadge } from '../../components/ui/StatusBadge';
import { Kpi } from '../../components/ui/Kpi';
import { DataTable } from '../../components/ui/DataTable';
import { Tabs } from '../../components/ui/Tabs';
import { EmptyState, Skeleton } from '../../components/ui/primitives';
import { formatDateTime, formatRelativeTime } from '../../lib/format';
import { NotificationFeed } from '../notifications/components/NotificationFeed';

type TabId = 'overview' | 'devices' | 'discovery' | 'network' | 'sync-history' | 'notifications' | 'settings';

interface DashboardMetrics {
  TotalDevices: number;
  OnlineDevices: number;
  OfflineDevices: number;
  ReconnectingDevices: number;
  ErrorDevices: number;
  DisabledDevices: number;
  RequiringAttention: number;
  SyncToday: number;
  FailedSyncsWeek: number;
  QuarantinedToday: number;
  LastUpdated: string;
}

interface DeviceRow {
  Id: string;
  Name: string;
  Brand: string;
  Model: string | null;
  SerialNumber: string | null;
  IpAddress: string;
  Port: number;
  Protocol: string;
  Status: string;
  IsEnabled: boolean;
  TimeZone: string | null;
  SyncIntervalSeconds: number;
  LastSeenAt: string | null;
  LastSyncAt: string | null;
  LastError: string | null;
  ConsecutiveFailures: number;
  NextAttemptAt: string | null;
  Capabilities: string;
  CredentialsEncrypted: boolean;
}

interface DeviceDetail {
  Device: DeviceRow;
  DoorEvents: any[];
}

interface SyncLog {
  Id: string;
  DeviceId: string;
  Succeeded: boolean;
  Code: string;
  Message: string;
  RecordsRetrieved: number;
  RecordsAccepted: number;
  DuplicatesIgnored: number;
  Quarantined: number;
  Failed: number;
  StartedAt: string;
  CompletedAt: string;
  DurationMs: number;
}

interface ProtocolInfo {
  Id: string;
  Name: string;
  Description: string;
  Capabilities: string[];
}

export function DeviceControlCenter() {
  const admin = useAuthStore((s) => s.hasRole('admin'));
  const toast = useToast();
  const signalR = useSignalRStore();
  const [activeTab, setActiveTab] = useState<TabId>('overview');
  const [search, setSearch] = useState('');
  const [statusFilter, setStatusFilter] = useState('');
  const [brandFilter, setBrandFilter] = useState('');
  const [protocolFilter, setProtocolFilter] = useState('');
  const [page, setPage] = useState(1);
  const [pageSize] = useState(25);
  const [selectedDevice, setSelectedDevice] = useState<DeviceRow | null>(null);
  const [deviceDetail, setDeviceDetail] = useState<DeviceDetail | null>(null);
  const [showDeviceDrawer, setShowDeviceDrawer] = useState(false);

  // Dashboard metrics
  const { data: metrics, isLoading: metricsLoading, refetch: refetchMetrics } = useQuery({
    queryKey: ['device-control-dashboard'],
    queryFn: async () => (await api.get<DashboardMetrics>('/device-control/dashboard')).data,
    refetchInterval: 30000,
  });

  // Devices list
  const { data: devicesData, isLoading: devicesLoading, refetch: refetchDevices } = useQuery({
    queryKey: ['device-control-devices', page, search, statusFilter, brandFilter, protocolFilter],
    queryFn: async () => {
      const params: Record<string, string> = { page: page.toString(), pageSize: pageSize.toString() };
      if (search) params.search = search;
      if (statusFilter) params.status = statusFilter;
      if (brandFilter) params.brand = brandFilter;
      if (protocolFilter) params.protocol = protocolFilter;
      return (await api.get('/device-control/devices', { params })).data as { items: DeviceRow[], total: number };
    },
    refetchInterval: 15000,
  });

  // Sync history
  const { data: syncHistory, isLoading: syncHistoryLoading, refetch: refetchSyncHistory } = useQuery({
    queryKey: ['device-control-sync-history', page, protocolFilter],
    queryFn: async () => {
      const params: Record<string, string> = { page: page.toString(), pageSize: pageSize.toString() };
      if (protocolFilter) params.succeeded = protocolFilter === 'success' ? 'true' : 'false';
      return (await api.get('/device-control/sync-history', { params })).data as { items: SyncLog[], total: number };
    },
    refetchInterval: 30000,
  });

  // Supported protocols
  const { data: protocols } = useQuery({
    queryKey: ['device-control-protocols'],
    queryFn: async () => (await api.get<ProtocolInfo[]>('/device-control/supported-protocols')).data,
  });

  // Mutations
  const syncNow = useMutation({
    mutationFn: async (deviceId: string) => (await api.post<{ Succeeded: boolean; Message: string }>(`/device-control/devices/${deviceId}/sync`)).data,
    onSuccess: () => { toast('Synchronization started'); refetchDevices(); refetchMetrics(); },
    onError: (err) => toast(getErrorMessage(err), 'error'),
  });

  const reconnect = useMutation({
    mutationFn: async (deviceId: string) => (await api.post(`/device-control/devices/${deviceId}/reconnect`)).data,
    onSuccess: () => { toast('Reconnection attempted'); refetchDevices(); refetchMetrics(); },
    onError: (err) => toast(getErrorMessage(err), 'error'),
  });

  const pause = useMutation({
    mutationFn: async (deviceId: string) => (await api.post(`/device-control/devices/${deviceId}/pause`)).data,
    onSuccess: () => { toast('Device paused'); refetchDevices(); refetchMetrics(); },
    onError: (err) => toast(getErrorMessage(err), 'error'),
  });

  const resume = useMutation({
    mutationFn: async (deviceId: string) => (await api.post(`/device-control/devices/${deviceId}/resume`)).data,
    onSuccess: () => { toast('Device resumed'); refetchDevices(); refetchMetrics(); },
    onError: (err) => toast(getErrorMessage(err), 'error'),
  });

  // SignalR connection
  useEffect(() => {
    void signalR.start();
    void signalR.subscribeToNotifications();
  }, [signalR]);

  // Subscribe to selected device
  useEffect(() => {
    if (selectedDevice) {
      signalR.subscribeToDevice(selectedDevice.Id);
      return () => { signalR.unsubscribeFromDevice(selectedDevice.Id); };
    }
  }, [selectedDevice, signalR]);

  // Handle SignalR events
  useEffect(() => {
    const connection = signalR.connection;
    if (!connection) return;

    const handleSyncCompleted = () => {
      refetchDevices();
      refetchMetrics();
      refetchSyncHistory();
    };

    const handleHealthUpdate = () => {
      refetchDevices();
      refetchMetrics();
    };

    connection.on('DeviceSynchronizationCompleted', handleSyncCompleted);
    connection.on('DeviceHealthUpdated', handleHealthUpdate);

    return () => {
      connection.off('DeviceSynchronizationCompleted', handleSyncCompleted);
      connection.off('DeviceHealthUpdated', handleHealthUpdate);
    };
  }, [signalR.connection, refetchDevices, refetchMetrics, refetchSyncHistory]);

  const handleDeviceClick = async (device: DeviceRow) => {
    setSelectedDevice(device);
    const detail = (await api.get<DeviceDetail>(`/device-control/devices/${device.Id}`)).data;
    setDeviceDetail(detail);
    setShowDeviceDrawer(true);
  };

  // Device table columns
  const deviceColumns = [
    { key: 'name', header: 'Name', render: (row: DeviceRow) => <strong>{row.Name}</strong> },
    { key: 'brand', header: 'Brand', render: (row: DeviceRow) => <span className="capitalize">{row.Brand}</span> },
    { key: 'model', header: 'Model', render: (row: DeviceRow) => row.Model ?? '—' },
    { key: 'ipAddress', header: 'IP Address', render: (row: DeviceRow) => `${row.IpAddress}:${row.Port}` },
    { key: 'protocol', header: 'Protocol', render: (row: DeviceRow) => row.Protocol.toUpperCase() },
    { key: 'status', header: 'Status', render: (row: DeviceRow) => (
      <StatusBadge status={row.Status === 'online' ? 'online' : row.Status === 'offline' ? 'offline' : row.Status === 'error' ? 'offline' : 'warning'} />
    ) },
    { key: 'lastSync', header: 'Last Sync', render: (row: DeviceRow) => row.LastSyncAt ? formatRelativeTime(row.LastSyncAt) : 'Never' },
    { key: 'actions', header: 'Actions', render: (row: DeviceRow) => (
      <div className="flex gap-1">
        <Button variant="ghost" onClick={() => handleDeviceClick(row)} title="Details">
          <ChevronRight className="h-4 w-4" />
        </Button>
        {admin && row.IsEnabled && (
          <Button variant="ghost" onClick={() => syncNow.mutate(row.Id)} disabled={syncNow.isPending} title="Sync Now">
            <RotateCcw className="h-4 w-4" />
          </Button>
        )}
        {admin && row.Status !== 'online' && (
          <Button variant="ghost" onClick={() => reconnect.mutate(row.Id)} disabled={reconnect.isPending} title="Reconnect">
            <Loader2 className="h-4 w-4" />
          </Button>
        )}
        {admin && (
          <Button variant="ghost" onClick={() => row.IsEnabled ? pause.mutate(row.Id) : resume.mutate(row.Id)} disabled={pause.isPending || resume.isPending} title={row.IsEnabled ? 'Pause' : 'Resume'}>
            {row.IsEnabled ? <Activity className="h-4 w-4" /> : <CheckCircle className="h-4 w-4" />}
          </Button>
        )}
      </div>
    ) },
  ];

  const syncHistoryColumns = [
    { key: 'deviceId', header: 'Device', render: (row: SyncLog) => row.DeviceId },
    { key: 'succeeded', header: 'Result', render: (row: SyncLog) => (
      <StatusBadge status={row.Succeeded ? 'online' : 'offline'} />
    ) },
    { key: 'code', header: 'Code', render: (row: SyncLog) => row.Code ?? '—' },
    { key: 'message', header: 'Message', render: (row: SyncLog) => row.Message ?? '—' },
    { key: 'records', header: 'Records', render: (row: SyncLog) => `${row.RecordsAccepted} accepted, ${row.DuplicatesIgnored} dupes, ${row.Quarantined} quarantined` },
    { key: 'duration', header: 'Duration', render: (row: SyncLog) => `${row.DurationMs}ms` },
    { key: 'started', header: 'Started', render: (row: SyncLog) => formatDateTime(row.StartedAt) },
    { key: 'completed', header: 'Completed', render: (row: SyncLog) => formatDateTime(row.CompletedAt) },
  ];

  const tabs: { id: TabId; label: string }[] = [
    { id: 'overview', label: 'Overview' },
    { id: 'devices', label: 'Devices' },
    { id: 'discovery', label: 'Discover' },
    { id: 'network', label: 'Network' },
    { id: 'sync-history', label: 'Sync History' },
    { id: 'notifications', label: 'Notifications' },
    { id: 'settings', label: 'Settings' },
  ];

  // Build metric cards
  const metricCards = metrics ? [
    { label: 'Total Devices', value: metrics.TotalDevices, icon: <Cpu className="h-5 w-5" /> },
    { label: 'Online', value: metrics.OnlineDevices, icon: <CheckCircle className="h-5 w-5" />, tone: 'green' as const },
    { label: 'Offline', value: metrics.OfflineDevices, icon: <XCircle className="h-5 w-5" />, tone: 'slate' as const },
    { label: 'Reconnecting', value: metrics.ReconnectingDevices, icon: <Loader2 className="h-5 w-5 animate-spin" />, tone: 'amber' as const },
    { label: 'Errors', value: metrics.ErrorDevices, icon: <AlertTriangle className="h-5 w-5" />, tone: 'red' as const },
    { label: 'Disabled', value: metrics.DisabledDevices, icon: <Minus className="h-5 w-5" />, tone: 'slate' as const },
    { label: 'Needs Attention', value: metrics.RequiringAttention, icon: <AlertTriangle className="h-5 w-5" />, tone: 'amber' as const },
    { label: 'Synced Today', value: metrics.SyncToday, icon: <RotateCcw className="h-5 w-5" />, tone: 'green' as const },
    { label: 'Failed (7d)', value: metrics.FailedSyncsWeek, icon: <AlertTriangle className="h-5 w-5" />, tone: 'red' as const },
    { label: 'Quarantined', value: metrics.QuarantinedToday, icon: <Shield className="h-5 w-5" />, tone: 'blue' as const },
  ] : [];

  const quickActions = [
    admin ? { label: 'Add Device', icon: <Plus className="h-6 w-6" />, subtitle: 'Discover or manually register', onClick: () => setActiveTab('discovery'), adminOnly: true } : null,
    { label: 'Network Diagnostics', icon: <Wifi className="h-6 w-6" />, subtitle: 'Fix connection issues', onClick: () => setActiveTab('network'), adminOnly: false },
    { label: 'Sync History', icon: <History className="h-6 w-6" />, subtitle: 'Review synchronization logs', onClick: () => setActiveTab('sync-history'), adminOnly: false },
  ].filter(Boolean) as Array<{ label: string; icon: any; subtitle: string; onClick: () => void; adminOnly: boolean }>;

  return (
    <div className="device-control-center">
      <PageHeader
        title="Device Control Center"
        description="Unified biometric device management, discovery, and real-time monitoring"
        actions={
          <div className="flex gap-2">
            <Button variant="secondary" onClick={() => { refetchMetrics(); refetchDevices(); }} disabled={metricsLoading || devicesLoading}>
              <RotateCcw className={`h-4 w-4 ${metricsLoading || devicesLoading ? 'animate-spin' : ''}`} /> Refresh
            </Button>
            {admin && (
              <Button onClick={() => setActiveTab('discovery')}>
                <Plus className="h-4 w-4" /> Add Device
              </Button>
            )}
          </div>
        }
      />

      {/* SignalR Connection Status */}
      <div className={`mb-4 flex items-center gap-2 px-4 py-2 rounded-lg ${signalR.isConnected ? 'bg-green-50 text-green-700' : 'bg-amber-50 text-amber-700'}`}>
        <span className={`flex h-2 w-2 rounded-full ${signalR.isConnected ? 'bg-green-500' : signalR.isConnecting ? 'bg-amber-500 animate-pulse' : 'bg-red-500'}`} />
        <span className="text-sm font-medium">
          {signalR.isConnected ? 'Real-time: Live' : signalR.isConnecting ? 'Real-time: Connecting…' : 'Real-time: Disconnected'}
        </span>
        {signalR.connectionError && <span className="text-xs ml-2 opacity-80">{signalR.connectionError}</span>}
      </div>

      {/* Tab Navigation */}
      <Tabs items={tabs} active={activeTab} onChange={setActiveTab as (id: string) => void} />

      {/* Overview Tab */}
      {activeTab === 'overview' && (
        <>
          {metricsLoading ? (
            <div className="grid gap-4 md:grid-cols-2 lg:grid-cols-5">
              {[...Array(5)].map((_, i) => (
                <Skeleton key={i} rows={1} />
              ))}
            </div>
          ) : metrics && (
            <div className="grid gap-4 md:grid-cols-2 lg:grid-cols-5">
              {metricCards.map((m, i) => (
                <Kpi key={i} label={m.label} value={m.value} icon={m.icon} tone={m.tone} />
              ))}
            </div>
          )}

          <Card className="mt-6">
            <div className="p-4">
              <h3 className="text-lg font-medium mb-4">Quick Actions</h3>
              <div className="grid gap-3 md:grid-cols-3">
                {quickActions.map((action, i) => (
                  <Button key={i} variant="secondary" onClick={action.onClick} className="h-24 flex flex-col items-center justify-center gap-2">
                    {action.icon}
                    <span>{action.label}</span>
                    <span className="text-xs text-muted-foreground">{action.subtitle}</span>
                  </Button>
                ))}
              </div>
            </div>
          </Card>
        </>
      )}

      {/* Devices Tab */}
      {activeTab === 'devices' && (
        <Card>
          <div className="p-4">
            <div className="flex flex-wrap gap-3 mb-4">
              <div className="relative flex-1 min-w-[200px]">
                <Search className="absolute left-3 top-1/2 -translate-y-1/2 h-4 w-4 text-muted-foreground" />
                <input
                  type="text"
                  value={search}
                  onChange={(e) => { setSearch(e.target.value); setPage(1); }}
                  placeholder="Search devices..."
                  className="w-full pl-10 pr-4 py-2 rounded border bg-background"
                />
              </div>
              <select
                value={statusFilter}
                onChange={(e) => { setStatusFilter(e.target.value); setPage(1); }}
                className="min-w-[150px] rounded border px-3 py-2 text-sm bg-background"
              >
                <option value="">All Status</option>
                <option value="online">Online</option>
                <option value="offline">Offline</option>
                <option value="error">Error</option>
                <option value="disabled">Disabled</option>
                <option value="reconnecting">Reconnecting</option>
              </select>
              <select
                value={brandFilter}
                onChange={(e) => { setBrandFilter(e.target.value); setPage(1); }}
                className="min-w-[150px] rounded border px-3 py-2 text-sm bg-background"
              >
                <option value="">All Brands</option>
                <option value="zkteco">ZKTeco</option>
                <option value="hikvision">Hikvision</option>
              </select>
              <select
                value={protocolFilter}
                onChange={(e) => { setProtocolFilter(e.target.value); setPage(1); }}
                className="min-w-[150px] rounded border px-3 py-2 text-sm bg-background"
              >
                <option value="">All Protocols</option>
                <option value="tcp">TCP</option>
                <option value="isapi">ISAPI</option>
                <option value="http">HTTP</option>
                <option value="https">HTTPS</option>
                <option value="push">PUSH</option>
                <option value="file">File</option>
              </select>
              <Button variant="secondary" onClick={() => { refetchDevices(); refetchMetrics(); }} disabled={devicesLoading}>
                <RotateCcw className={`h-4 w-4 ${devicesLoading ? 'animate-spin' : ''}`} />
              </Button>
            </div>

            {devicesLoading ? (
              <div className="grid gap-4">
                {[...Array(5)].map((_, i) => (
                  <Skeleton key={i} rows={1} />
                ))}
              </div>
            ) : devicesData?.items.length === 0 ? (
              <EmptyState title="No devices found" description="Adjust filters or add a new device." />
            ) : devicesData && (
              <>
                <DataTable
                  rows={devicesData.items}
                  columns={deviceColumns}
                  rowKey={(row: DeviceRow) => row.Id}
                />
                <div className="mt-4 flex items-center justify-between">
                  <span className="text-sm text-muted-foreground">
                    Showing {(page - 1) * pageSize + 1} to {Math.min(page * pageSize, devicesData.total)} of {devicesData.total}
                  </span>
                  <div className="flex gap-2">
                    <Button variant="secondary" onClick={() => setPage(p => Math.max(1, p - 1))} disabled={page === 1}>Previous</Button>
                    <Button variant="secondary" onClick={() => setPage(p => p + 1)} disabled={page * pageSize >= devicesData.total}>Next</Button>
                  </div>
                </div>
              </>
            )}
          </div>
        </Card>
      )}

      {/* Discovery Tab */}
      {activeTab === 'discovery' && (
        <Card className="p-8 text-center">
          <Globe className="h-12 w-12 mx-auto text-muted-foreground mb-4" />
          <h3 className="text-lg font-medium mb-2">Device Discovery</h3>
          <p className="text-muted-foreground mb-4">Use the Network Discovery page for scanning and discovering biometric devices.</p>
          <Button onClick={() => setActiveTab('network')}>Go to Network Diagnostics</Button>
        </Card>
      )}

      {/* Network Tab */}
      {activeTab === 'network' && (
        <Card className="p-8 text-center">
          <Wifi className="h-12 w-12 mx-auto text-muted-foreground mb-4" />
          <h3 className="text-lg font-medium mb-2">Network Diagnostics</h3>
          <p className="text-muted-foreground mb-4">Use the Network Diagnostics page for interface selection, subnet analysis, and connection troubleshooting.</p>
          <Button onClick={() => setActiveTab('network')}>Go to Network Diagnostics</Button>
        </Card>
      )}

      {/* Sync History Tab */}
      {activeTab === 'sync-history' && (
        <Card>
          <div className="p-4">
            <h3 className="text-lg font-medium mb-4">Synchronization History</h3>
            <div className="flex gap-3 mb-4">
              <select
                value={protocolFilter}
                onChange={(e) => { setProtocolFilter(e.target.value); setPage(1); }}
                className="min-w-[150px] rounded border px-3 py-2 text-sm bg-background"
              >
                <option value="">All Results</option>
                <option value="success">Success</option>
                <option value="failed">Failed</option>
              </select>
              <Button variant="secondary" onClick={() => refetchSyncHistory()} disabled={syncHistoryLoading}>
                <RotateCcw className={`h-4 w-4 ${syncHistoryLoading ? 'animate-spin' : ''}`} />
              </Button>
            </div>

            {syncHistoryLoading ? (
              <div className="grid gap-4">
                {[...Array(5)].map((_, i) => (
                  <Skeleton key={i} rows={1} />
                ))}
              </div>
            ) : syncHistory && syncHistory.items.length === 0 ? (
              <EmptyState title="No synchronization history" description="No sync operations recorded yet." />
            ) : syncHistory && (
              <>
                <DataTable
                  rows={syncHistory.items}
                  columns={syncHistoryColumns}
                  rowKey={(row: SyncLog) => row.Id}
                />
                <div className="mt-4 flex items-center justify-between">
                  <span className="text-sm text-muted-foreground">
                    Showing {(page - 1) * pageSize + 1} to {Math.min(page * pageSize, syncHistory.total)} of {syncHistory.total}
                  </span>
                  <div className="flex gap-2">
                    <Button variant="secondary" onClick={() => setPage(p => Math.max(1, p - 1))} disabled={page === 1}>Previous</Button>
                    <Button variant="secondary" onClick={() => setPage(p => p + 1)} disabled={page * pageSize >= syncHistory.total}>Next</Button>
                  </div>
                </div>
              </>
            )}
          </div>
        </Card>
      )}

      {/* Notifications Tab */}
      {activeTab === 'notifications' && (
        <NotificationFeed />
      )}

      {/* Settings Tab */}
      {activeTab === 'settings' && (
        <Card className="p-6">
          <h3 className="text-lg font-medium mb-6">Supported Protocols</h3>
          {protocols && (
            <div className="grid gap-4 md:grid-cols-2 lg:grid-cols-3">
              {protocols.map((protocol: ProtocolInfo) => (
                <Card key={protocol.Id} className="p-4">
                  <h4 className="font-medium mb-2">{protocol.Name}</h4>
                  <p className="text-sm text-muted-foreground mb-3">{protocol.Description}</p>
                  <div className="flex flex-wrap gap-1">
                    {protocol.Capabilities.map((cap: string) => (
                      <span key={cap} className="px-2 py-0.5 text-xs rounded bg-muted">{cap}</span>
                    ))}
                  </div>
                </Card>
              ))}
            </div>
          )}
        </Card>
      )}

      {/* Device Detail Drawer */}
      {showDeviceDrawer && deviceDetail && (
        <div className="fixed inset-0 z-50 flex items-end justify-end bg-black/20 p-4">
          <div className="w-96 h-full bg-white rounded-xl shadow-xl overflow-hidden flex flex-col">
            <div className="p-4 border-b flex items-center justify-between">
              <h2 className="text-xl font-medium">Device Details</h2>
              <Button variant="ghost" onClick={() => setShowDeviceDrawer(false)}>
                <X className="h-5 w-5" />
              </Button>
            </div>

            <div className="flex-1 overflow-y-auto p-4">
                <div className="space-y-4 mt-4">
                  <dl className="grid grid-cols-2 gap-3 text-sm">
                    <div><dt className="text-muted-foreground">Name</dt><dd className="font-medium">{deviceDetail.Device.Name}</dd></div>
                    <div><dt className="text-muted-foreground">Brand</dt><dd className="capitalize">{deviceDetail.Device.Brand}</dd></div>
                    <div><dt className="text-muted-foreground">Model</dt><dd>{deviceDetail.Device.Model ?? '—'}</dd></div>
                    <div><dt className="text-muted-foreground">Serial</dt><dd>{deviceDetail.Device.SerialNumber ?? '—'}</dd></div>
                    <div><dt className="text-muted-foreground">IP Address</dt><dd>{deviceDetail.Device.IpAddress}:{deviceDetail.Device.Port}</dd></div>
                    <div><dt className="text-muted-foreground">Protocol</dt><dd>{deviceDetail.Device.Protocol.toUpperCase()}</dd></div>
                    <div><dt className="text-muted-foreground">Status</dt><dd><StatusBadge status={deviceDetail.Device.Status === 'online' ? 'online' : deviceDetail.Device.Status === 'offline' ? 'offline' : deviceDetail.Device.Status === 'error' ? 'offline' : 'warning'} /></dd></div>
                    <div><dt className="text-muted-foreground">Enabled</dt><dd>{deviceDetail.Device.IsEnabled ? 'Yes' : 'No'}</dd></div>
                    <div><dt className="text-muted-foreground">Last Seen</dt><dd>{deviceDetail.Device.LastSeenAt ? formatRelativeTime(deviceDetail.Device.LastSeenAt) : 'Never'}</dd></div>
                    <div><dt className="text-muted-foreground">Last Sync</dt><dd>{deviceDetail.Device.LastSyncAt ? formatRelativeTime(deviceDetail.Device.LastSyncAt) : 'Never'}</dd></div>
                    <div><dt className="text-muted-foreground">Failures</dt><dd>{deviceDetail.Device.ConsecutiveFailures}</dd></div>
                    <div><dt className="text-muted-foreground">Next Retry</dt><dd>{deviceDetail.Device.NextAttemptAt ? formatRelativeTime(deviceDetail.Device.NextAttemptAt) : '—'}</dd></div>
                  </dl>
                  {deviceDetail.Device.LastError && (
                    <div className="p-3 rounded bg-red-50 border border-red-200">
                      <p className="text-sm text-red-700 font-medium">Last Error</p>
                      <p className="text-sm text-red-600 mt-1">{deviceDetail.Device.LastError}</p>
                    </div>
                  )}
                </div>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}

interface SyncLog {
  Id: string;
  DeviceId: string;
  Succeeded: boolean;
  Code: string;
  Message: string;
  RecordsRetrieved: number;
  RecordsAccepted: number;
  DuplicatesIgnored: number;
  Quarantined: number;
  Failed: number;
  StartedAt: string;
  CompletedAt: string;
  DurationMs: number;
}

interface ProtocolInfo {
  Id: string;
  Name: string;
  Description: string;
  Capabilities: string[];
}
