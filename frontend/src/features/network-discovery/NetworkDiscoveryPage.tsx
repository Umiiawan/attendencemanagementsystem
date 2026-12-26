import { useState } from 'react';
import { Link } from 'react-router-dom';
import { RefreshCw, Radar, ShieldCheck } from 'lucide-react';
import { api, getErrorMessage } from '../../lib/api';
import { useAuthStore } from '../../lib/auth';
import { formatDateTime } from '../../lib/format';
import { useToast } from '../../components/ui/Toast';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import { Input } from '../../components/ui/Input';
import { PageHeader } from '../../components/ui/PageHeader';
import { Checkbox } from '../../components/ui/forms';
import { Modal } from '../../components/ui/Modal';
import { StatusBadge } from '../../components/ui/StatusBadge';
import { EmptyState, ErrorState, SectionTitle, Skeleton } from '../../components/ui/primitives';
import {
  useNetworkInterfaces, useScanStatus, useScanResults, useStartScan, useCancelScan,
  useDiscoverySettings, useSaveDiscoverySettings, useDiagnose, useIdentify, useAuthenticate
} from './hooks/useNetworkDiscovery';
import type { AuthenticationOutcome, DiagnosisResult, DeviceFingerprint, DiscoverySettings, NetworkCandidate } from './types';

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

function exportFingerprint(candidate: NetworkCandidate, fingerprint: DeviceFingerprint) {
  // Sanitized, local-only export. No credentials, auth headers, employee data or biometric templates.
  const sanitized = {
    address: fingerprint.address,
    interfaceId: fingerprint.interfaceId,
    state: fingerprint.state,
    confidence: fingerprint.confidence,
    manufacturer: fingerprint.manufacturer,
    manufacturerHint: fingerprint.manufacturerHint,
    model: fingerprint.model,
    serialNumber: fingerprint.serialNumber,
    firmwareVersion: fingerprint.firmwareVersion,
    macAddress: fingerprint.macAddress,
    detectedProtocols: fingerprint.detectedProtocols,
    evidence: fingerprint.evidence.map((item) => ({ key: item.key, source: item.source, kind: item.kind, value: item.value, observedAt: item.observedAt })),
    capabilities: fingerprint.capabilities,
    authenticationRequirement: fingerprint.authenticationRequirement,
    suggestedAction: fingerprint.suggestedAction,
    identifiedAt: fingerprint.identifiedAt,
  };
  const blob = new Blob([JSON.stringify({
    exportedAt: new Date().toISOString(),
    candidate: {
      address: candidate.address,
      macAddress: candidate.macAddress,
      openPorts: candidate.observedOpenPorts,
      subnet: candidate.subnet,
      interfaceName: candidate.interface?.name ?? null,
    },
    fingerprint: sanitized,
  }, null, 2)], { type: 'application/json' });
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement('a');
  anchor.href = url;
  anchor.download = `device-diagnostics-${candidate.address}.json`;
  document.body.appendChild(anchor);
  anchor.click();
  anchor.remove();
  window.setTimeout(() => URL.revokeObjectURL(url), 30_000);
}

function identificationBadge(state: string) {
  switch (state) {
    case 'CompatibleAttendanceDevice': return <StatusBadge status="online" label="Protocol verified (attendance adapter supported)" />;
    case 'ProtocolVerified': return <StatusBadge status="online" label="Protocol verified" />;
    case 'AuthenticationRequired': return <StatusBadge status="warning" label="Authentication required" />;
    case 'AuthenticationFailed': return <StatusBadge status="offline" label="Authentication failed" />;
    case 'PossibleBiometricDevice': return <StatusBadge status="warning" label="Possible biometric" />;
    case 'ProtocolSuspected': return <StatusBadge status="pending" label="Protocol suspected" />;
    case 'ManufacturerSuspected': return <StatusBadge status="pending" label="Manufacturer hint" />;
    case 'UnsupportedProtocol': return <StatusBadge status="error" label="Unsupported protocol" />;
    case 'UnreachableDevice': return <StatusBadge status="offline" label="Unreachable" />;
    case 'IdentificationInconclusive': return <StatusBadge status="unknown" label="Inconclusive" />;
    case 'IdentificationPending': return <StatusBadge status="pending" label="Identification pending" />;
    default: return <StatusBadge status="unknown" label="Network candidate" />;
  }
}

export function NetworkDiscoveryPage({ embedded = false }: { embedded?: boolean }) {
  const admin = useAuthStore((s) => s.hasRole('admin'));
  const canDiscover = useAuthStore((s) => s.hasPermission('devices.discovery'));
  const toast = useToast();
  const interfaces = useNetworkInterfaces();
  const status = useScanStatus();
  const results = useScanResults();
  const settings = useDiscoverySettings();
  const saveSettings = useSaveDiscoverySettings();
  const startScan = useStartScan();
  const cancelScan = useCancelScan();
  const diagnose = useDiagnose();
  const identify = useIdentify();
  const authenticate = useAuthenticate();
  const [draft, setForm] = useState<typeof defaultSettings | null>(null);
  const form = draft ?? settings.data ?? defaultSettings;
  const [deviceAddr, setDeviceAddr] = useState('');
  const [diagnosis, setDiagnosis] = useState<DiagnosisResult | null>(null);
  const [verifyingAddress, setVerifyingAddress] = useState<string | null>(null);
  const [candidateDiagnoses, setCandidateDiagnoses] = useState<Record<string, DiagnosisResult>>({});
  const [identifyingAddress, setIdentifyingAddress] = useState<string | null>(null);
  const [fingerprints, setFingerprints] = useState<Record<string, DeviceFingerprint>>({});
  const [authTarget, setAuthTarget] = useState<{ candidate: NetworkCandidate; protocol: string; port?: number | null } | null>(null);
  const [authUsername, setAuthUsername] = useState('');
  const [authPassword, setAuthPassword] = useState('');
  const [authKey, setAuthKey] = useState('');
  const [authOutcome, setAuthOutcome] = useState<AuthenticationOutcome | null>(null);
  const [registerTarget, setRegisterTarget] = useState<{ candidate: NetworkCandidate; protocol: string; port?: number | null; model: string; username: string; password: string; communicationKey: string } | null>(null);
  const [registerName, setRegisterName] = useState('');
  const [registerTimeZone, setRegisterTimeZone] = useState('Asia/Karachi');
  const [registrationApproved, setRegistrationApproved] = useState(false);
  const [registering, setRegistering] = useState(false);
  const [filter, setFilter] = useState<'all' | 'biometric' | 'registered' | 'unreachable'>('all');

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
      setForm(null);
      toast('Discovery settings saved');
    } catch (error) {
      toast(getErrorMessage(error), 'error');
    }
  }

  function scan() {
    if (!selectedLive.length) { toast('Select at least one authorized interface before scanning.', 'error'); return; }
    if (draft || !settings.data || selectedLive.some(ni => !settings.data.authorizedInterfaceIds.includes(ni.id))) {
      toast('Save discovery settings to authorize the selected interfaces before scanning.', 'error');
      return;
    }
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

  async function identifyCandidate(candidate: NetworkCandidate) {
    if (!candidate.interface?.id) { toast('This candidate has no interface to identify against.', 'error'); return; }
    if (!candidate.observedOpenPorts?.length) { toast('No observed open ports to identify this candidate.', 'error'); return; }
    setIdentifyingAddress(candidate.address);
    try {
      const result = await identify.mutateAsync({
        address: candidate.address,
        interfaceId: candidate.interface.id,
        observedOpenPorts: candidate.observedOpenPorts,
        macAddress: candidate.macAddress,
      });
      setFingerprints((prev) => ({ ...prev, [candidate.address]: result }));
    } catch (error) {
      toast(getErrorMessage(error), 'error');
    } finally {
      setIdentifyingAddress(null);
    }
  }

  function openAuthenticate(candidate: NetworkCandidate, protocol: string, port?: number | null) {
    setAuthUsername(''); setAuthPassword(''); setAuthKey(''); setAuthOutcome(null);
    setAuthTarget({ candidate, protocol, port });
  }

  function closeAuthenticate() {
    if (authenticate.isPending) return;
    setAuthTarget(null);
    setAuthUsername(''); setAuthPassword(''); setAuthKey('');
    setAuthOutcome(null);
  }

  async function submitAuthenticate() {
    if (!authTarget || authenticate.isPending) return;
    setAuthOutcome(null);
    try {
      const outcome = await authenticate.mutateAsync({
        address: authTarget.candidate.address,
        interfaceId: authTarget.candidate.interface.id,
        protocol: authTarget.protocol, port: authTarget.port,
        username: authTarget.protocol.startsWith('zkteco') ? null : authUsername,
        password: authTarget.protocol.startsWith('zkteco') ? null : authPassword,
        communicationKey: authTarget.protocol.startsWith('zkteco') ? authKey : null,
      });
      setAuthOutcome(outcome);
      toast(outcome.succeeded ? 'Authentication verified (read-only)' : outcome.errorMessage ?? 'Authentication failed',
        outcome.succeeded ? 'success' : 'error');
    } catch (error) {
      toast(getErrorMessage(error), 'error');
    }
  }

  function openVerifiedRegistration(candidate: NetworkCandidate, protocol: string, model = '', useAuth = false, port?: number | null) {
    setRegisterTarget({ candidate, protocol, model, port,
      username: useAuth ? authUsername : '', password: useAuth ? authPassword : '',
      communicationKey: useAuth ? authKey : '' });
    setRegisterName(model || `Attendance device ${candidate.address}`);
    setRegistrationApproved(false);
    setRegisterTimeZone('Asia/Karachi');
    if (useAuth) closeAuthenticate();
  }

  async function registerVerified() {
    if (!registerTarget || !registrationApproved) return;
    const { candidate, protocol, model, username, password, communicationKey, port } = registerTarget;
    setRegistering(true);
    try {
      await api.post('/devices/discovery/register-verified', {
        address: candidate.address, interfaceId: candidate.interface.id, protocol, port, approved: true,
        device: {
          name: registerName.trim(), brand: protocol === 'zkteco' ? 'zkteco' : protocol === 'dahua-cgi' ? 'dahua' : protocol === 'anviz-local' || protocol === 'suprema-biostar2' ? protocol : 'hikvision', model: model || null,
          ipAddress: candidate.address, port: port ?? candidate.observedOpenPorts.find((p) =>
            protocol === 'zkteco' ? p === 4370 : protocol === 'anviz-local' ? p === 5011 : [80, 443, 8000, 8080].includes(p)),
          protocol: protocol === 'zkteco' ? 'tcp' : ['anviz-local','suprema-biostar2'].includes(protocol) ? 'https' : 'http', timeZone: registerTimeZone.trim(),
          isEnabled: protocol !== 'zkteco',
          credentials: username || password || communicationKey ? { username, password, communicationKey } : null
        }
      });
      setRegisterTarget(null);
      toast(['dahua-cgi','suprema-biostar2'].includes(protocol) ? 'Access controller registered. Access-event synchronization remains unverified.' : 'Device registered. Attendance retrieval remains unverified until synchronization succeeds.');
    } catch (error) {
      toast(getErrorMessage(error), 'error');
    } finally {
      setRegistering(false);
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
                  <Checkbox label="Enable automatic discovery" checked={form.autoDiscoveryEnabled} onChange={(value) => setForm({ ...form, autoDiscoveryEnabled: value })} disabled={!admin || saveSettings.isPending || !settings.data} />
                  <Checkbox label="Scan on application startup" checked={form.scanOnStartup} onChange={(value) => setForm({ ...form, scanOnStartup: value })} disabled={!admin || saveSettings.isPending || !settings.data || !form.autoDiscoveryEnabled} />
                  <Checkbox label="Scan after network changes" checked={form.scanOnNetworkChanges} onChange={(value) => setForm({ ...form, scanOnNetworkChanges: value })} disabled={!admin || saveSettings.isPending || !settings.data || !form.autoDiscoveryEnabled} />
                  <Checkbox label="Enable periodic discovery" checked={form.periodicDiscoveryEnabled} onChange={(value) => setForm({ ...form, periodicDiscoveryEnabled: value })} disabled={!admin || saveSettings.isPending || !settings.data || !form.autoDiscoveryEnabled} />
                </div>
                <Input label="Periodic interval (seconds)" type="number" min={10} max={3600} value={form.periodicIntervalSeconds}
                  onChange={(event) => setForm({ ...form, periodicIntervalSeconds: Number(event.target.value) })} disabled={!admin || saveSettings.isPending || !settings.data || !form.periodicDiscoveryEnabled}
                  hint="Safe bounds: 10–3600 seconds. Network-change scans are debounced by 3 seconds." />
                <div className="rounded-xl border border-amber-200 bg-amber-50 p-3 text-xs text-amber-900">
                  Automatic discovery only scans interfaces selected below. All local scanning is bounded to at most 256 unique targets and 16 concurrent probes per scan. Manual scans use the same coordinator and never overlap an active scan.
                </div>
                <div className="flex justify-end"><Button onClick={() => void save()} loading={saveSettings.isPending} disabled={!admin || saveSettings.isPending || !settings.data}>Save discovery settings</Button></div>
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
                    <Checkbox label={ni.name} checked={selected.has(ni.id)} onChange={() => toggleInterface(ni.id)} disabled={!admin || saveSettings.isPending || !settings.data} />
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
            <Button onClick={scan} disabled={!canDiscover || isScanning || startScan.isPending || saveSettings.isPending || selectedLive.length === 0 || !!draft || !settings.data}><Radar size={15} />{isScanning ? 'Scanning…' : 'Scan devices'}</Button>
            {isScanning && <Button variant="secondary" loading={cancelScan.isPending} onClick={() => cancelScan.mutate(undefined)}>Cancel scan</Button>}
            <span className="text-xs text-slate-500">Selected interfaces: {selectedLive.length}{draft ? " · Unsaved — save settings before scanning" : " · Saved"}</span>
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
              {status.data.state === 'Incomplete' && <p role="status" className="mt-2 text-sm text-amber-700">Scan incomplete. Results are partial; some devices may not have been reached. Scan again to continue discovery.</p>}
              {(isScanning || status.data.state === 'Completed' || status.data.state === 'Incomplete') && <div className="mt-2 h-2 overflow-hidden rounded-full bg-slate-100"><div className="h-full bg-accent transition-all" style={{ width: `${Math.min(status.data.progress, 100)}%` }} /></div>}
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
                      const fingerprint = fingerprints[c.address];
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
                          <td className="px-2 py-2">{fingerprint ? identificationBadge(fingerprint.state) : candidateBadge(c.type)}</td>
                          <td className="px-2 py-2">
                            <div className="flex items-center justify-end gap-2">
                              <Button variant="secondary" className="px-2 py-1 text-xs" title="Read-only protocol identification (ZKTeco / Hikvision)" onClick={() => identifyCandidate(c)} loading={identifyingAddress === c.address} disabled={!c.interface?.id || !c.observedOpenPorts?.length}>
                                <Radar size={13} />{fingerprint ? 'Retry' : 'Identify'}
                              </Button>
                              {admin && <Button variant="secondary" className="px-2 py-1 text-xs" title="Network reachability check — not protocol verification" onClick={() => verifyCandidate(c)} loading={verifyingAddress === c.address} disabled={!c.interface?.id}>
                                <ShieldCheck size={13} />Check
                              </Button>}
                              {c.observedOpenPorts?.includes(4370) && <>
                                <Button variant="secondary" className="px-2 py-1 text-xs" onClick={() => openAuthenticate(c, 'zkteco', 4370)}>Verify TCP</Button>
                                <Button variant="secondary" className="px-2 py-1 text-xs" onClick={() => openAuthenticate(c, 'zkteco-udp', 4370)}>Try UDP diagnostic</Button>
                              </>}
                              {admin && (<Link to={`/devices?ip=${encodeURIComponent(c.address)}&port=${c.observedOpenPorts?.includes(4370) ? 4370 : c.port ?? ''}&protocol=${encodeURIComponent(c.observedOpenPorts?.includes(4370) ? 'zkteco-tcp' : c.protocol ?? '')}`} className="text-xs font-semibold text-accent" title="Manual registration — does not verify protocol compatibility">Register manually</Link>)}
                            </div>
                            {identifyingAddress === c.address && (
                              <div className="mt-1 text-left text-xs text-slate-500">Identification in progress: collecting evidence and verifying protocols…</div>
                            )}
                            {fingerprint && (
                              <div className="mt-1 rounded-md border border-line bg-slate-50 p-2 text-left text-xs">
                                <div className="flex flex-wrap items-center gap-2">
                                  {identificationBadge(fingerprint.state)}
                                  <span className="text-slate-500">Confidence: {fingerprint.confidence}</span>
                                  {fingerprint.detectedProtocols.length > 0 && <span className="text-slate-500">Protocol: {fingerprint.detectedProtocols.join(', ')}</span>}
                                  <span className="text-slate-400">Stage: {fingerprint.stage}</span>
                                  <button type="button" className="ml-auto font-semibold text-accent" onClick={() => exportFingerprint(c, fingerprint)}>Export diagnostics</button>
                                </div>
                                <div className="mt-1 text-slate-600">
                                  {fingerprint.manufacturer && <span>Manufacturer: <strong>{fingerprint.manufacturer}</strong> </span>}
                                  {fingerprint.manufacturerHint && !fingerprint.manufacturer && <span>Manufacturer hint: {fingerprint.manufacturerHint} </span>}
                                  {fingerprint.model && <span>Model: {fingerprint.model} </span>}
                                  {fingerprint.firmwareVersion && <span>Firmware: {fingerprint.firmwareVersion}</span>}
                                </div>
                                {fingerprint.authenticationRequirement && (
                                  <div className="mt-1 text-amber-700">
                                    {fingerprint.authenticationRequirement}{' '}
                                    {fingerprint.evidence.filter((item) => item.key.startsWith('authentication-required-'))
                                      .map((item, _, options) => (
                                        <button key={item.key} type="button" className="mr-2 font-semibold text-accent"
                                          onClick={() => openAuthenticate(c, item.source, item.port)}>
                                          {options.length === 1 ? 'Authenticate' : `Authenticate (${item.source})`}
                                        </button>
                                      ))}
                                    {admin && <>{' '}|{' '}<Link to={`/devices?ip=${encodeURIComponent(c.address)}&port=${c.observedOpenPorts?.includes(4370) ? 4370 : c.port ?? ''}&protocol=${encodeURIComponent(c.observedOpenPorts?.includes(4370) ? 'zkteco-tcp' : c.protocol ?? '')}`} className="font-semibold text-accent">Manual registration</Link></>}
                                  </div>
                                )}
                                {admin && fingerprint.state === 'ProtocolVerified' && fingerprint.detectedProtocols.length === 1 &&
                                  (fingerprint.capabilities.includes('attendance-retrieval:adapter-supported') || fingerprint.capabilities.includes('access-event-retrieval:adapter-supported')) && (
                                  <button type="button" className="mt-1 font-semibold text-accent"
                                    onClick={() => openVerifiedRegistration(c, fingerprint.detectedProtocols[0], fingerprint.model ?? '', false, fingerprint.evidence.find(e => e.source === fingerprint.detectedProtocols[0] && e.kind === 'Verified')?.port)}>
                                    Review verified registration
                                  </button>
                                )}
                                {fingerprint.suggestedAction && <div className="mt-1 text-slate-500">{fingerprint.suggestedAction}</div>}
                                <details className="mt-1">
                                  <summary className="cursor-pointer text-slate-600">View identification evidence ({fingerprint.evidence.length})</summary>
                                  <div className="mt-1 space-y-1">
                                    {fingerprint.evidence.map((item) => (
                                      <div key={item.key} className="flex flex-wrap gap-2 text-slate-500">
                                        <span className="font-mono">{item.key}</span>
                                        <span>source: {item.source}</span>
                                        <span>kind: {item.kind.toLowerCase()}</span>
                                        {item.port && <span>port: {item.port}</span>}
                                        {item.value && <span>value: {item.value}</span>}
                                        <span>{formatDateTime(item.observedAt)}</span>
                                      </div>
                                    ))}
                                  </div>
                                </details>
                                {fingerprint.capabilities.length > 0 && (
                                  <div className="mt-1 text-slate-500">Capabilities (adapter-supported, not physically verified): {fingerprint.capabilities.join(', ')}</div>
                                )}
                                <div className="mt-1 text-slate-400">Network reachability, protocol verification, authentication and attendance retrieval are separate states. Physical acceptance is still pending.</div>
                              </div>
                            )}
                            {result && (
                              <div className={`mt-1 rounded-md px-2 py-1 text-left text-xs ${result.status === 'OK' ? 'bg-emerald-50 text-emerald-700' : result.status === 'DifferentSubnet' ? 'bg-amber-50 text-amber-700' : 'bg-rose-50 text-rose-700'}`}>
                                <span className="font-semibold">{result.status}:</span> {result.message}
                                {result.recommendation && <span className="block text-slate-500">Recommended: {result.recommendation.address}/{result.recommendation.prefixLength}</span>}
                              </div>
                            )}
                            {c.suggestedAction && !result && !fingerprint && <div className="mt-1 text-left text-xs text-slate-500">{c.suggestedAction}</div>}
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

      {admin && <Card>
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
      </Card>}

      <Modal open={Boolean(authTarget)} onClose={closeAuthenticate} title="Authenticate device">
        {authTarget && (
          <form className="space-y-4" onSubmit={(event) => { event.preventDefault(); void submitAuthenticate(); }}>
            <div className="rounded-xl border border-line bg-slate-50 p-3 text-sm">
              <p className="text-slate-600">Device: <strong>{authTarget.candidate.address}</strong></p>
              <p className="text-slate-600">Protocol: <strong>{authTarget.protocol}</strong></p>
            </div>
            {authTarget.protocol.startsWith('zkteco') ? (
              <Input label="Communication key" type="password" autoComplete="off" value={authKey} disabled={authenticate.isPending}
                onChange={(event) => { setAuthKey(event.target.value); setAuthOutcome(null); }} hint="Enter the exact configured numeric key (0 only if confirmed). No guessing. UDP is a read-only diagnostic, not attendance support." />
            ) : (
              <>
                <Input label="Username" disabled={authTarget.protocol === 'anviz-local'} autoComplete="off" value={authUsername}
                  onChange={(event) => setAuthUsername(event.target.value)} />
                <Input label="Password" type="password" autoComplete="new-password" value={authPassword}
                  onChange={(event) => setAuthPassword(event.target.value)} />
              </>
            )}
            {authOutcome && (
              <div className={`rounded-xl p-3 text-sm ${authOutcome.succeeded ? 'bg-emerald-50 text-emerald-800' : 'bg-rose-50 text-rose-800'}`}>
                {authOutcome.succeeded ? (
                  <>
                    <p className="font-semibold">Protocol response verified (read-only); supplied key used only if challenged.</p>
                    {authOutcome.metadata && (
                      <p>{authOutcome.metadata.manufacturer ?? ''} {authOutcome.metadata.model ?? ''} {authOutcome.metadata.serialNumber ? `· ${authOutcome.metadata.serialNumber}` : ''}</p>
                    )}
                    {(authOutcome.attendanceCapable || authOutcome.accessEventsCapable) ? <button type="button" className="mt-1 inline-block font-semibold text-accent"
                      onClick={() => openVerifiedRegistration(authTarget.candidate, authTarget.protocol, authOutcome.metadata?.model ?? '', true, authTarget.port)}>
                      Review verified registration
                    </button> : <p>Attendance retrieval is not verified or supported by this diagnostic transport.</p>}
                  </>
                ) : (
                  <>
                    <p>{authOutcome.errorMessage ?? 'Authentication failed.'}</p>
                    {authOutcome.authenticationRequirement && <p className="mt-1">{authOutcome.authenticationRequirement}</p>}
                  </>
                )}
              </div>
            )}
            <p className="text-xs text-slate-500">Credentials are sent only for this read-only verification and are not stored or cached. Registration uses the existing authorized device workflow.</p>
            <div className="flex justify-end gap-2">
              <Button type="button" variant="secondary" onClick={closeAuthenticate}>Close</Button>
              <Button type="submit" loading={authenticate.isPending}
                disabled={authTarget.protocol.startsWith('zkteco') ? !/^\d{1,10}$/.test(authKey) : (!authPassword || (authTarget.protocol !== 'anviz-local' && !authUsername))}>
                Verify authentication
              </Button>
            </div>
          </form>
        )}
      </Modal>
      <Modal open={Boolean(registerTarget)} onClose={() => setRegisterTarget(null)} title="Review device registration">
        {registerTarget && (
          <div className="space-y-4 text-sm">
            <p>Protocol <strong>{registerTarget.protocol}</strong> was verified for {registerTarget.candidate.address}. {['dahua-cgi','suprema-biostar2'].includes(registerTarget.protocol) ? 'The adapter supports access-event retrieval only; it does not produce attendance punches. Synchronization is still unverified.' : 'The adapter supports attendance retrieval; retrieval on this device is still unverified.'}</p>
            <Input label="Device name" value={registerName} onChange={(event) => setRegisterName(event.target.value)} required />
            {registerTarget.protocol === 'anviz-local' && <Input label="Terminal time zone" value={registerTimeZone} onChange={(event) => setRegisterTimeZone(event.target.value)} required hint="Confirm the time zone configured on the terminal before importing records." /> }
            <label className="flex items-start gap-2 text-slate-700">
              <input type="checkbox" checked={registrationApproved} onChange={(event) => setRegistrationApproved(event.target.checked)} />
              <span>I approve registering this device and securely storing the supplied credentials. {registerTarget.protocol === 'zkteco' ? 'Collection stays disabled until explicitly enabled.' : 'Synchronization may begin after registration.'}</span>
            </label>
            <div className="flex justify-end gap-2">
              <Button type="button" variant="secondary" onClick={() => setRegisterTarget(null)}>Cancel</Button>
              <Button type="button" loading={registering} disabled={!registrationApproved || !registerName.trim() || !registerTimeZone.trim()} onClick={() => void registerVerified()}>
                Register device
              </Button>
            </div>
          </div>
        )}
      </Modal>
    </div>
  );
}
