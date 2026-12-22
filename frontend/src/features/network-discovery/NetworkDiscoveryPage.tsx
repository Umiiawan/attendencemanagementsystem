import { useState } from 'react';
import { useAuthStore } from '../../lib/auth';
import { getErrorMessage } from '../../lib/api';
import {
  useNetworkInterfaces, useScanStatus, useScanResults,
  useStartScan, useCancelScan, useDiagnose,
} from './hooks/useNetworkDiscovery';
import type { DiagnosisResult, NetworkCandidate } from './types';

export function NetworkDiscoveryPage() {
  const admin = useAuthStore((s) => s.hasRole('admin'));
  const interfaces = useNetworkInterfaces();
  const status = useScanStatus();
  const results = useScanResults();
  const startScan = useStartScan();
  const cancelScan = useCancelScan();
  const diagnose = useDiagnose();

  const [selected, setSelected] = useState<Set<string>>(new Set());
  const [deviceAddr, setDeviceAddr] = useState('');
  const [diagnosis, setDiagnosis] = useState<DiagnosisResult | null>(null);

  const toggle = (id: string) => {
    const next = new Set(selected);
    next.has(id) ? next.delete(id) : next.add(id);
    setSelected(next);
  };

  const handleScan = () => {
    startScan.mutate(Array.from(selected), {
      onError: (err) => alert(getErrorMessage(err)),
    });
  };

  const handleDiagnose = () => {
    const ifaceId = selected.size === 1 ? Array.from(selected)[0] : '';
    if (!ifaceId) return;
    diagnose.mutate(
      { interfaceId: ifaceId, connectionType: 'auto', deviceAddress: deviceAddr || undefined },
      {
        onSuccess: setDiagnosis,
        onError: (err) => { setDiagnosis(null); alert(getErrorMessage(err)); },
      });
  };

  const isScanning = status.data?.state === 'Scanning';
  const candidates = results.data ?? [];

  return (
    <div style={{ padding: '1rem', fontFamily: 'sans-serif' }}>
      <h2>Device Discovery &amp; Network Diagnostics</h2>

      {/* Interfaces */}
      <section style={{ marginBottom: '1rem' }}>
        <h3>Network Interfaces</h3>
        {interfaces.isLoading ? <p>Loading…</p> : (
          <div style={{ display: 'grid', gap: '0.5rem' }}>
            {interfaces.data?.map((ni) => (
              <label key={ni.id} style={{ display: 'flex', alignItems: 'center', gap: '0.75rem', padding: '0.5rem', border: '1px solid #ddd', borderRadius: '4px' }}>
                <input type="checkbox" checked={selected.has(ni.id)} onChange={() => toggle(ni.id)} disabled={!admin} />
                <strong>{ni.name}</strong>
                <span style={{ color: '#666', fontSize: '0.85rem' }}>
                  {ni.ipv4Addresses.length > 0 ? ni.ipv4Addresses.join(', ') : 'No IP'}
                </span>
                <span style={{ fontSize: '0.75rem', color: ni.isActive ? '#22c55e' : '#999' }}>{ni.status}</span>
              </label>
            ))}
          </div>
        )}
      </section>

      {/* Actions */}
      <div style={{ display: 'flex', gap: '0.5rem', marginBottom: '1rem' }}>
        <button onClick={handleScan} disabled={!admin || isScanning || selected.size === 0}>
          {isScanning ? 'Scanning…' : 'Scan Devices'}
        </button>
        {isScanning && (
          <button onClick={() => cancelScan.mutate(undefined)} style={{ marginLeft: '0.5rem' }}>Cancel</button>
        )}
      </div>

      {/* Status */}
      {status.data && (
        <div style={{ marginBottom: '1rem', padding: '0.75rem', border: '1px solid #ddd', borderRadius: '4px' }}>
          <strong>Status:</strong> {status.data.state}
          {isScanning && (
            <div style={{ marginTop: '0.5rem', height: '4px', background: '#eee', borderRadius: '2px' }}>
              <div style={{ height: '100%', width: `${Math.min(status.data.progress, 100)}%`, background: '#3b82f6', transition: 'width 0.3s' }} />
            </div>
          )}
          <span style={{ marginLeft: '1rem', fontSize: '0.85rem', color: '#666' }}>{candidates.length} candidate(s)</span>
        </div>
      )}

      {/* Diagnostics */}
      <section style={{ marginBottom: '1rem' }}>
        <h3>Network Diagnostics</h3>
        <div style={{ display: 'flex', gap: '0.5rem' }}>
          <input
            type="text"
            value={deviceAddr}
            onChange={(e) => setDeviceAddr(e.target.value)}
            placeholder="Device IP (e.g. 192.168.1.201)"
            style={{ flex: 1, padding: '0.4rem', border: '1px solid #ddd', borderRadius: '4px' }}
          />
          <button onClick={handleDiagnose} disabled={diagnose.isPending || selected.size !== 1}>Diagnose</button>
        </div>

        {diagnosis && (
          <div style={{ marginTop: '0.75rem', padding: '0.75rem', border: '1px solid #ddd', borderRadius: '4px' }}>
            <p style={{ color: diagnosis.status === 'OK' ? '#22c55e' : diagnosis.status === 'DifferentSubnet' ? '#f59e0b' : '#ef4444' }}>
              {diagnosis.message}
            </p>
            {diagnosis.technicalDetails && (
              <details>
                <summary style={{ fontSize: '0.85rem', color: '#666', cursor: 'pointer' }}>Technical details</summary>
                <pre style={{ fontSize: '0.8rem', whiteSpace: 'pre-wrap' }}>{diagnosis.technicalDetails}</pre>
              </details>
            )}
            {diagnosis.recommendation && (
              <div style={{ marginTop: '0.5rem', padding: '0.5rem', background: '#f0f9ff', borderRadius: '4px' }}>
                <p><strong>Recommended IP:</strong> {diagnosis.recommendation.address}/{diagnosis.recommendation.prefixLength}</p>
                <p style={{ fontSize: '0.85rem', color: '#666' }}>{diagnosis.recommendation.reason}</p>
                {diagnosis.recommendation.warning && (
                  <p style={{ fontSize: '0.8rem', color: '#f59e0b' }}>{diagnosis.recommendation.warning}</p>
                )}
              </div>
            )}
          </div>
        )}
      </section>

      {/* Results */}
      <section>
        <h3>Discovered Candidates</h3>
        {candidates.length === 0 ? (
          <p style={{ color: '#666', fontSize: '0.9rem' }}>
            {isScanning ? 'Scan in progress…' : 'No candidates found. Run a scan to discover unverified network candidates.'}
          </p>
        ) : (
          <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.9rem' }}>
            <thead>
              <tr>
                <th style={{ textAlign: 'left', padding: '0.5rem', borderBottom: '1px solid #ddd' }}>IP</th>
                <th style={{ textAlign: 'left', padding: '0.5rem', borderBottom: '1px solid #ddd' }}>Port</th>
                <th style={{ textAlign: 'left', padding: '0.5rem', borderBottom: '1px solid #ddd' }}>Protocol</th>
                <th style={{ textAlign: 'left', padding: '0.5rem', borderBottom: '1px solid #ddd' }}>Interface</th>
                <th style={{ textAlign: 'left', padding: '0.5rem', borderBottom: '1px solid #ddd' }}>Type</th>
              </tr>
            </thead>
            <tbody>
              {candidates.map((c: NetworkCandidate, i: number) => (
                <tr key={i} style={{ borderBottom: '1px solid #eee' }}>
                  <td style={{ padding: '0.5rem' }}>{c.address}</td>
                  <td style={{ padding: '0.5rem' }}>{c.port}</td>
                  <td style={{ padding: '0.5rem' }}>{c.protocol}</td>
                  <td style={{ padding: '0.5rem' }}>{c.interface?.name ?? '—'}</td>
                  <td style={{ padding: '0.5rem' }}>{c.type}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>
    </div>
  );
}
