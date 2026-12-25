export const pad = (n: number) => String(n).padStart(2, '0');

export function localDate(d = new Date()): string {
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
}
export function monthStart(d = new Date()): string {
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-01`;
}
export function addDays(iso: string, days: number): string {
  const d = new Date(`${iso}T00:00:00`);
  d.setDate(d.getDate() + days);
  return localDate(d);
}
export function formatDate(value?: string | null): string {
  if (!value) return '—';
  const d = new Date(value.length <= 10 ? `${value}T00:00:00` : value);
  return Number.isNaN(d.getTime()) ? '—' : d.toLocaleDateString();
}
export function formatDateTime(value?: string | null): string {
  if (!value) return '—';
  const d = new Date(value);
  return Number.isNaN(d.getTime()) ? '—' : d.toLocaleString();
}

export function formatRelativeTime(value?: string | null): string {
  if (!value) return '—';
  const d = new Date(value);
  if (Number.isNaN(d.getTime())) return '—';
  const now = new Date();
  const diffMs = now.getTime() - d.getTime();
  const diffSec = Math.floor(diffMs / 1000);
  if (diffSec < 60) return 'just now';
  const diffMin = Math.floor(diffSec / 60);
  if (diffMin < 60) return `${diffMin}m ago`;
  const diffHour = Math.floor(diffMin / 60);
  if (diffHour < 24) return `${diffHour}h ago`;
  const diffDay = Math.floor(diffHour / 24);
  if (diffDay < 7) return `${diffDay}d ago`;
  return d.toLocaleDateString();
}
export function formatTime(value?: string | null): string {
  if (!value) return '—';
  const d = new Date(value);
  return Number.isNaN(d.getTime()) ? '—' : d.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
}
export function clockTime(value?: string | null): string {
  if (!value) return '—';
  return value.slice(0, 5);
}
export function minutesToDuration(minutes?: number | null): string {
  if (minutes === null || minutes === undefined) return '—';
  const m = Math.max(0, Math.round(minutes));
  return `${Math.floor(m / 60)}h ${pad(m % 60)}m`;
}
export function statusLabel(status?: string | null): string {
  if (!status) return 'Unknown';
  return status.replace(/_/g, ' ').replace(/\b\w/g, (c) => c.toUpperCase());
}
export type Tone = 'green' | 'red' | 'amber' | 'blue' | 'slate' | 'violet';
export function statusTone(status?: string | null): Tone {
  switch ((status ?? '').toLowerCase()) {
    case 'present': case 'active': case 'online': case 'synced': case 'granted':
    case 'locked': case 'healthy': case 'enabled': return 'green';
    case 'late': case 'grace': case 'pending': case 'warning': case 'held_open': case 'half_day': return 'amber';
    case 'absent': case 'denied': case 'forced': case 'error': case 'failed': case 'offline':
    case 'expired': case 'unsupported': case 'disabled': return 'red';
    case 'incomplete': case 'holiday': case 'clockrollback': case 'noloccense': return 'violet';
    default: return 'slate';
  }
}
export function errorCodeText(code?: string | number | null): string {
  if (code === null || code === undefined || code === '' || code === 0) return '';
  const names = ['None', 'UnsupportedOperation', 'UnsupportedPlatform', 'MissingSdk', 'NotImplemented', 'AuthenticationFailed', 'Forbidden', 'Timeout', 'NetworkUnreachable', 'InvalidResponse', 'IncompatibleFirmware', 'InvalidCredentials', 'Rejected', 'DeviceBusy', 'Canceled'];
  const key = /^\d+$/.test(String(code)) ? names[Number(code)] ?? String(code) : String(code);
  const map: Record<string, string> = {
    MissingSdk: 'Vendor SDK not installed on the server',
    UnsupportedPlatform: 'This device driver is not supported on the server OS',
    UnsupportedOperation: 'Operation not supported by this device/driver',
    UnsupportedCapability: 'Device does not support this capability',
    AuthenticationFailed: 'Device rejected the credentials',
    InvalidCredentials: 'Stored credentials are unavailable — re-enter them',
    Timeout: 'Device did not respond in time',
    NetworkUnreachable: 'Device could not be reached on the network',
    IncompatibleFirmware: 'Incompatible device firmware',
    InvalidResponse: 'Unexpected response from the device',
    Rejected: 'Device rejected the command',
    Forbidden: 'Not permitted by the device',
    DeviceBusy: 'Device is busy'
  };
  return map[key] ?? key;
}
export function today(): string { return localDate(); }
