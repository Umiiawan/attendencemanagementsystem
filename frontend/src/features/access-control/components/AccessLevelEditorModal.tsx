import { useEffect, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { api } from '../../../lib/api';
import { Modal } from '../../../components/ui/Modal';
import { Input } from '../../../components/ui/Input';
import { Button } from '../../../components/ui/Button';
import type { AccessZone } from '../../../lib/types';
import type { AccessLevel } from '../hooks/useAccessLevels';

export function AccessLevelEditorModal({ open, onClose, item, onSave }: {
  open: boolean; onClose: () => void; item: AccessLevel | null;
  onSave: (input: { name: string; timeZoneId: string | null }) => void;
}) {
  const [name, setName] = useState('');
  const [zone, setZone] = useState('');
  const zones = useQuery({ queryKey: ['access-zones', 'options'], queryFn: async () => (await api.get<AccessZone[]>('/time-zones')).data });

  useEffect(() => {
    if (!open) return;
    setName(item?.name ?? '');
    setZone(item?.timeZoneId ?? '');
  }, [item, open]);

  return (
    <Modal open={open} onClose={onClose} title={item ? 'Edit access level' : 'Create access level'}>
      <form className="space-y-4" onSubmit={(event) => { event.preventDefault(); onSave({ name: name.trim(), timeZoneId: zone || null }); }}>
        <Input label="Name" required maxLength={100} value={name} onChange={(event) => setName(event.target.value)} />
        <label className="block space-y-1.5">
          <span className="text-sm font-medium text-slate-700">Access time zone</span>
          <select value={zone} onChange={(event) => setZone(event.target.value)}
            className="w-full rounded-xl border border-line bg-white px-3 py-2.5 text-sm">
            <option value="">No schedule restriction</option>
            {(zones.data ?? []).map((timeZone) => <option key={timeZone.id} value={timeZone.id}>{timeZone.name}{timeZone.is24_7 ? ' (24/7)' : ''}</option>)}
          </select>
          <span className="block text-xs text-slate-500">Weekly schedules and holiday restrictions are evaluated by the application; hardware enforcement must be synchronized separately.</span>
        </label>
        <div className="flex justify-end gap-2">
          <Button type="button" variant="secondary" onClick={onClose}>Cancel</Button>
          <Button type="submit" disabled={!name.trim()}>{item ? 'Save changes' : 'Create'}</Button>
        </div>
      </form>
    </Modal>
  );
}
