import { Badge } from './Badge';
import { statusLabel, statusTone } from '../../lib/format';

export function StatusBadge({ status, label }: { status?: string | null; label?: string }) {
  return <Badge tone={statusTone(status)}>{label ?? statusLabel(status)}</Badge>;
}
