import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { RefreshCw, Radar, ShieldCheck } from 'lucide-react';
import { getErrorMessage } from '../../lib/api';
import { useAuthStore } from '../../lib/auth';
import { formatDateTime } from '../../lib/format';
import { useToast } from '../../components/ui/Toast';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import { Input } from '../../components/ui/Input';
import { PageHeader } from '../../components/ui/PageHeader';
import { Checkbox } from '../../components/ui/forms';
import { StatusBadge } from '../../components/ui/StatusBadge';
import { EmptyState, ErrorState, SectionTitle, Skeleton } from '../../components/ui/primitives';
import {
  useNetworkInterfaces, useScanStatus, useScanResults, useStartScan, useCancelScan,
  useDiscoverySettings, useSaveDiscoverySettings, useDiagnose
} from './hooks/useNetworkDiscovery';
import type { DiagnosisResult, DiscoverySettings, NetworkCandidate } from './types';

const defaultSettings: Omit<DiscoverySettings, 'updatedAt' | 'lastCompletedScanAt' | 'lastScanState' | 'lastScanResultCount'> = {
  autoDiscoveryEnabled: true, scanOnStartup: true, scanOnNetworkChanges: true,
  periodicDiscoveryEnabled: true, periodicIntervalSeconds: 60, authorizedInterfaceIds: []
};

function candidateBadge(type: string) {
  switch (type) {
    case 'UnverifiedBiometricCandidate': return <StatusBadge status="warning" label="Possible biometric" />;
    case 'KnownRegisteredDevice': return <StatusBadge status="online" label="Registered" />;
    case 'UnreachableKnownDevice': return <StatusBadge status="offline" label="Unreachable registered" />;
    case 'IdentificationPending': return <StatusBadge status="pending" label="Identification pending" />;
    default: return <StatusBadge status="unknown" label="Network candidate" />;
  }
}

function reachabilityBadge(reachability: string) {
  if (reachability === 'Reachable') return <StatusBadge status="online" label="Reachable" />;
  if (reachability === 'Unreachable') return <StatusBadge status="offline" label="Unreachable" />;
  return <StatusBadge status="unknown" label="Unknown" />;
}

export function NetworkDiscoveryPage({ embedded = false }: { embedded?: boolean }) {
  const admin = useAuthStore((s) => s.hasRole('admin'));
  const toast = useToast();
  const interfaces = useNetworkInterfaces();
  const status = useScanStatus();
  const results = useScanResults();
  const settings = useDiscoverySettings();
  const saveSettings = useSaveDiscoverySettings();
  const startScan = useStartScan();
  const cancelScan = useCancelScan();
  const diagnose = useDiagnose();
  const [form, setForm] = useState(defaultSettings);
  const [deviceAddr, setDeviceAddr] = useState('');
  const [diagnosis, setDiagnosis] = useState<DiagnosisResult | null>(null);
  const [verifyingAddress, setVerifyingAddress] = useState<string | null>(null);
  const [candidateDiagnoses, setCandidateDiagnoses] = useState<Record<string, DiagnosisResult>>({});
  const [filter, setFilter] = useState<'all' | 'biometric' | 'registered' | 'unreachable'>('all');

  useEffect(() => {
    if (!settings.data) return;
    setForm({
      autoDiscoveryEnabled: settings.data.autoDiscoveryEnabled,
      scanOnStartup: settings.data.scanOnStartup,
      scanOnNetworkChanges: settings.data.scanOnNetworkChanges,
      periodicDiscoveryEnabled: settings.data.periodicDiscoveryEnabled,
      periodicIntervalSeconds: settings.data.periodicIntervalSeconds,
      authorizedInterfaceIds: settings.data.authorizedInterfaceIds
    });
  }, [settings.data]);

  const selected = new Set(form.authorizedInterfaceIds);
  const toggleInterface = (id: string) => {
    const next = new Set(selected);
    next.has(id) ? next.delete(id) : next.add(id);
    setForm({ ...form, authorizedInterfaceIds: Array.from(next) });
  };
  const isScanning = status.data?.state === 'Scanning';
  const candidates = results.data ?? [];
  const selectedLive = (interfaces.data ?? []).filter((ni) => selected.has(ni.id));
  const filteredCandidates = candidates.filter((candidate) => {
    switch (filter) {
      case 'biometric': return candidate.type === 'UnverifiedBiometricCandidate';
      case 'registered': return candidate.type === 'KnownRegisteredDevice' || candidate.type === 'UnreachableKnownDevice';
      case 'unreachable': return candidate.reachability === 'Unreachable' || candidate.type === 'UnreachableKnownDevice';
      default: return true;
    }
  });

  async function save() {
    if (form.periodicIntervalSeconds < 10 || form.periodicIntervalSeconds > 3600) {
      toast('Periodic discovery interval must be between 10 and 3600 seconds.', 'error');
      return;
    }
    try {
      await saveSettings.mutateAsync(form);
      toast('Discovery settings saved');
    } catch (error) {
      toast(getErrorMessage(error), 'error');
    }
  }

  function scan() {
    if (!selectedLive.length) { toast('Select at least one authorized interface before scanning.', 'error'); return; }
    startScan.mutate(selectedLive.map((ni) => ni.id), { onError: (err) => toast(getErrorMessage(err), 'error') });
  }

  function runDiagnose() {
    if (selectedLive.length !== 1) { toast('Select exactly one interface to diagnose.', 'error'); return; }
    diagnose.mutate({ interfaceId: selectedLive[0].id, connectionType: 'auto', deviceAddress: deviceAddr || undefined }, {
      onSuccess: setDiagnosis, onError: (err) => { setDiagnosis(null); toast(getErrorMessage(err), 'error'); }
    });
  }

  async function verifyCandidate(candidate: NetworkCandidate) {
    if (!candidate.interface?.id) { toast('This candidate has no interface to verify against.', 'error'); return; }
    setVerifyingAddress(candidate.address);
    try {
      const result = await diagnose.mutateAsync({ interfaceId: candidate.interface.id, connectionType: 'auto', deviceAddress: candidate.address });
      setCandidateDiagnoses((prev) => ({ ...prev, [candidate.address]: result }));
    } catch (error) {
      toast(getErrorMessage(error), 'error');
    } finally {
      setVerifyingAddress(null);
    }
  }

  const refresh = () => { void settings.refetch(); void status.refetch(); void results.refetch(); };

  return (
    <div className="space-y-5">
      {embedded ? (
        <header className="flex flex-wrap items-end justify-between gap-3 pb-1">
          <div>
            <p className="text-sm text-slate-500">Automatic and manual discovery on authorized local network interfaces. No unknown device is registered or authenticated automatically.</p>
            <h2 className="mt-1 text-xl font-semibold tracking-tight text-ink">Device discovery</h2>
          </div>
          <Button variant="secondary" onClick={refresh}><RefreshCw size={15} />Refresh</Button>
        </header>
      ) : (
        <PageHeader title="Device discovery" description="Automatic and manual discovery on authorized local network interfaces. No unknown device is registered or authenticated automatically."
          actions={<Button variant="secondary" onClick={refresh}><RefreshCw size={15} />Refresh</Button>} />
      )}

      <div className="grid gap-4 xl:grid-cols-[1.15fr_.85fr]">
        <Card>
          <SectionTitle title="Automatic discovery policy" action={<span className="text-xs text-slate-500">{settings.data ? `Updated ${formatDateTime(settings.data.updatedAt)}` : ''}</span>} />
          {settings.isLoading ? <div className="p-4"><Skeleton rows={5} /></div>
            : settings.isError ? <div className="p-4"><ErrorState message={getErrorMessage(settings.error)} onRetry={() => void settings.refetch()} /></div>
            : (
              <div className="space-y-4 p-4">
                <div className="flex flex-wrap gap-2">
                  <StatusBadge status={settings.data?.lastScanState ?? 'Idle'} label={`Status: ${settings.data?.lastScanState ?? 'Idle'}`} />
                  <StatusBadge status="info" label={`${settings.data?.lastScanResultCount ?? 0} candidates last scan`} />
                  <StatusBadge status="info" label={settings.data?.lastCompletedScanAt ? `Last completed ${formatDateTime(settings.data.lastCompletedScanAt)}` : 'No completed scan yet'} />
                </div>
                <div className="grid gap-3 sm:grid-cols-2">
                  <Checkbox label="Enable automatic discovery" checked={form.autoDiscoveryEnabled} onChange={(value) => setForm({ ...form, autoDiscoveryEnabled: value })} disabled={!admin} />
                  <Checkbox label="Scan on application startup" checked={form.scanOnStartup} onChange={(value) => setForm({ ...form, scanOnStartup: value })} disabled={!admin || !form.autoDiscoveryEnabled} />
                  <Checkbox label="Scan after network changes" checked={form.scanOnNetworkChanges} onChange={(value) => setForm({ ...form, scanOnNetworkChanges: value })} disabled={!admin || !form.autoDiscoveryEnabled} />
                  <Checkbox label="Enable periodic discovery" checked={form.periodicDiscoveryEnabled} onChange={(value) => setForm({ ...form, periodicDiscoveryEnabled: value })} disabled={!admin || !form.autoDiscoveryEnabled} />
                </div>
                <Input label="Periodic interval (seconds)" type="number" min={10} max={3600} value={form.periodicIntervalSeconds}
                  onChange={(event) => setForm({ ...form, periodicIntervalSeconds: Number(event.target.value) })} disabled={!admin || !form.periodicDiscoveryEnabled}
                  hint="Safe bounds: 10–3600 seconds. Network-change scans are debounced by 3 seconds." />
                <div className="rounded-xl border border-amber-200 bg-amber-50 p-3 text-xs text-amber-900">
                  Automatic discovery only scans interfaces selected below. All local scanning is bounded to at most 256 unique targets and 16 concurrent probes per scan. Manual scans use the same coordinator and never overlap an active scan.
                </div>
                <div className="flex justify-end"><Button onClick={() => void save()} loading={saveSettings.isPending} disabled={!admin}>Save discovery settings</Button></div>
              </div>
            )}
        </Card>

        <Card>
          <SectionTitle title="Authorized interfaces" />
          {interfaces.isLoading ? <div className="p-4"><Skeleton rows={3} /></div>
            : interfaces.isError ? <div className="p-4"><ErrorState message={getErrorMessage(interfaces.error)} onRetry={() => void interfaces.refetch()} /></div>
            : !interfaces.data?.length ? <EmptyState title="No active network interfaces" />
            : (
              <div className="space-y-2 p-4">
                {interfaces.data.map((ni) => (
                  <div key={ni.id} className="flex items-center gap-3 rounded-xl border border-line p-3">
                    <Checkbox label={ni.name} checked={selected.has(ni.id)} onChange={() => toggleInterface(ni.id)} disabled={!admin} />
                    <span className="ml-auto text-xs text-slate-500">{ni.ipv4Addresses.length ? ni.ipv4Addresses.join(', ') : 'No IPv4'} · {ni.status}</span>
                  </div>
                ))}
                <p className="text-xs text-slate-500">Interface authorization is explicit. Unchecked interfaces are excluded from automatic and manual scans from this page.</p>
              </div>
            )}
        </Card>
      </div>

      <Card>
        <SectionTitle title="Discovery scan" action={<span className="text-xs text-slate-500">{isScanning ? 'Scanning is in progress' : `${candidates.length} candidate(s)`}</span>} />
        <div className="space-y-4 p-4">
          <div className="flex flex-wrap items-center gap-2">
            <Button onClick={scan} disabled={!admin || isScanning || selectedLive.length === 0}><Radar size={15} />{isScanning ? 'Scanning…' : 'Scan devices'}</Button>
            {isScanning && <Button variant="secondary" loading={cancelScan.isPending} onClick={() => cancelScan.mutate(undefined)}>Cancel scan</Button>}
            <span className="text-xs text-slate-500">Selected interfaces: {selectedLive.length}</span>
            <select
              value={filter}
              onChange={(event) => setFilter(event.target.value as typeof filter)}
              className="ml-auto min-w-[190px] rounded border px-3 py-2 text-sm bg-background"
              aria-label="Filter candidates"
            >
              <option value="all">All candidates</option>
              <option value="biometric">Possible biometric</option>
              <option value="registered">Previously registered</option>
              <option value="unreachable">Unreachable</option>
            </select>
          </div>
          {status.data && (
            <div className="rounded-xl border border-line p-3">
              <div className="flex flex-wrap items-center gap-2 text-sm">
                <StatusBadge status={status.data.state} label={status.data.state} />
                <span className="text-slate-600">Progress {status.data.progress}%</span>
                {settings.data?.lastCompletedScanAt && <span className="text-xs text-slate-500">Last completed {formatDateTime(settings.data.lastCompletedScanAt)}</span>}
              </div>
              {(isScanning || status.data.state === 'Completed') && <div className="mt-2 h-2 overflow-hidden rounded-full bg-slate-100"><div className="h-full bg-accent transition-all" style={{ width: `${Math.min(status.data.progress, 100)}%` }} /></div>}
            </div>
          )}
          {!filteredCandidates.length ? <EmptyState title={candidates.length ? 'No candidates match this filter' : 'No discovered candidates'} description={isScanning ? 'Scan in progress…' : 'Run a scan on authorized interfaces to look for local network candidates.'} />
            : (
              <div className="overflow-x-auto">
                <table className="w-full min-w-[980px] text-left text-sm">
                  <thead className="border-b border-line text-xs uppercase tracking-wide text-slate-500">
                    <tr>
                      <th className="px-2 py-2">Address</th>
                      <th className="px-2 py-2">MAC</th>
                      <th className="px-2 py-2">Open ports</th>
                      <th className="px-2 py-2">Reachability</th>
                      <th className="px-2 py-2">Interface</th>
                      <th className="px-2 py-2">Classification</th>
                      <th className="px-2 py-2" />
                    </tr>
                  </thead>
                  <tbody>
                    {filteredCandidates.map((c: NetworkCandidate) => {
                      const result = candidateDiagnoses[c.address];
                      return (
                        <tr key={`${c.address}:${c.port}:${c.protocol}`} className="border-b border-line/70">
                          <td className="px-2 py-2">
                            <div className="font-medium text-ink">{c.address}</div>
                            {c.subnet && <div className="text-xs text-slate-500">{c.subnet}</div>}
                          </td>
                          <td className="px-2 py-2 font-mono text-xs">{c.macAddress ?? '—'}</td>
                          <td className="px-2 py-2">{c.observedOpenPorts?.length ? c.observedOpenPorts.join(', ') : '—'}</td>
                          <td className="px-2 py-2">{reachabilityBadge(c.reachability)}</td>
                          <td className="px-2 py-2">{c.interface?.name ?? '—'}</td>
                          <td className="px-2 py-2">{candidateBadge(c.type)}</td>
                          <td className="px-2 py-2">
                            <div className="flex items-center justify-end gap-2">
                              <Button variant="secondary" className="px-2 py-1 text-xs" title="Network reachability check — not protocol verification" onClick={() => verifyCandidate(c)} loading={verifyingAddress === c.address} disabled={!c.interface?.id}>
                                <ShieldCheck size={13} />Check
                              </Button>
                              <Link to={`/devices?ip=${encodeURIComponent(c.address)}&port=${c.port ?? ''}&protocol=${encodeURIComponent(c.protocol ?? '')}`} className="text-xs font-semibold text-accent" title="Manual registration — does not verify protocol compatibility">Register manually</Link>
                            </div>
                            {result && (
                              <div className={`mt-1 rounded-md px-2 py-1 text-left text-xs ${result.status === 'OK' ? 'bg-emerald-50 text-emerald-700' : result.status === 'DifferentSubnet' ? 'bg-amber-50 text-amber-700' : 'bg-rose-50 text-rose-700'}`}>
                                <span className="font-semibold">{result.status}:</span> {result.message}
                                {result.recommendation && <span className="block text-slate-500">Recommended: {result.recommendation.address}/{result.recommendation.prefixLength}</span>}
                              </div>
                            )}
                            {c.suggestedAction && !result && <div className="mt-1 text-left text-xs text-slate-500">{c.suggestedAction}</div>}
                          </td>
                        </tr>
                      );
                    })}
                  </tbody>
                </table>
              </div>
            )}
        </div>
      </Card>

      <Card>
        <SectionTitle title="Network diagnostics" />
        <div className="space-y-3 p-4">
          <div className="flex flex-wrap items-end gap-2">
            <div className="min-w-64 flex-1"><Input label="Device IP" value={deviceAddr} onChange={(event) => setDeviceAddr(event.target.value)} placeholder="192.168.1.201" /></div>
            <Button variant="secondary" loading={diagnose.isPending} onClick={runDiagnose} disabled={selectedLive.length !== 1}><ShieldCheck size={15} />Diagnose</Button>
          </div>
          {diagnosis && (
            <div className="rounded-xl border border-line p-3 text-sm">
              <StatusBadge status={diagnosis.status === 'OK' ? 'healthy' : diagnosis.status === 'DifferentSubnet' ? 'warning' : 'error'} label={diagnosis.status} />
              <p className="mt-2 text-slate-700">{diagnosis.message}</p>
              {diagnosis.technicalDetails && <details className="mt-2"><summary className="cursor-pointer text-xs text-slate-500">Technical details</summary><pre className="mt-2 whitespace-pre-wrap text-xs">{diagnosis.technicalDetails}</pre></details>}
              {diagnosis.recommendation && <p className="mt-2 text-xs text-slate-600">Recommended IP: <strong>{diagnosis.recommendation.address}/{diagnosis.recommendation.prefixLength}</strong> — {diagnosis.recommendation.reason}</p>}
            </div>
          )}
        </div>
      </Card>
    </div>
  );
}
