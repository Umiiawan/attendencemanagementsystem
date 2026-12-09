import { useEffect, useState } from 'react';
import { AlertTriangle } from 'lucide-react';
import { Modal } from './Modal';
import { Button } from './Button';
import { Textarea } from './forms';

export function ConfirmDialog({ open, title, description, confirmLabel = 'Confirm', tone = 'danger', requireReason = true, busy, onCancel, onConfirm }: {
  open: boolean; title: string; description: string; confirmLabel?: string; tone?: 'danger' | 'primary';
  requireReason?: boolean; busy?: boolean; onCancel: () => void; onConfirm: (reason: string) => void;
}) {
  const [reason, setReason] = useState('');
  const [error, setError] = useState('');
  useEffect(() => { if (open) { setReason(''); setError(''); } }, [open]);
  function submit() {
    if (requireReason && reason.trim().length < 3) { setError('A reason of at least 3 characters is required.'); return; }
    onConfirm(reason.trim());
  }
  return (
    <Modal open={open} onClose={onCancel} title={title}>
      <div className="space-y-4">
        <div className="flex items-start gap-3 rounded-xl bg-amber-50 p-3 text-sm text-amber-900">
          <AlertTriangle size={18} className="mt-0.5 shrink-0" />
          <p>{description}</p>
        </div>
        {requireReason && (
          <Textarea label="Reason" hint="Recorded in the audit log." required value={reason} error={error}
            onChange={(event) => { setReason(event.target.value); setError(''); }} maxLength={200} rows={2} />
        )}
        <div className="flex justify-end gap-2">
          <Button variant="secondary" onClick={onCancel} disabled={busy}>Cancel</Button>
          <Button variant={tone} onClick={submit} loading={busy}>{confirmLabel}</Button>
        </div>
      </div>
    </Modal>
  );
}
