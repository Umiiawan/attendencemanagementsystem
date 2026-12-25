import { useEffect, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api, getErrorMessage } from '../../lib/api';
import { useToast } from '../../components/ui/Toast';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import { Input } from '../../components/ui/Input';
import { PageHeader } from '../../components/ui/PageHeader';
import { Checkbox, Select } from '../../components/ui/forms';
import { ErrorState, SectionTitle } from '../../components/ui/primitives';
import { useSettings, useSaveSettings } from './hooks/useSettings';
import type { PunchPolicy, Shift } from '../../lib/types';

export function SettingsPage() {
  const toast = useToast();
  const settings = useSettings();
  const save = useSaveSettings();
  const policies = useQuery({ queryKey: ['policies', 'options'], queryFn: async () => (await api.get<PunchPolicy[]>('/punch-policies')).data });
  const shifts = useQuery({ queryKey: ['shifts', 'options'], queryFn: async () => (await api.get<Shift[]>('/shifts')).data });
  const queryClient = useQueryClient();
  const [form, setForm] = useState(settings.data);
  const [error, setError] = useState('');
  const privacy = useQuery({
    queryKey: ['image-privacy-settings'],
    queryFn: async () => (await api.get<{ snapshotCollectionEnabled: boolean; snapshotRetentionDays: number }>('/image-privacy/settings')).data
  });
  const [privacyForm, setPrivacyForm] = useState<{ snapshotCollectionEnabled: boolean; snapshotRetentionDays: number } | null>(null);
  const savePrivacy = useMutation({
    mutationFn: async () => (await api.put('/image-privacy/settings', privacyForm)).data,
    onSuccess: () => { toast('Image privacy settings saved'); void queryClient.invalidateQueries({ queryKey: ['image-privacy-settings'] }); },
    onError: (mutationError) => toast(getErrorMessage(mutationError), 'error')
  });

  useEffect(() => { if (settings.data) setForm(settings.data); }, [settings.data]);
  useEffect(() => { if (privacy.data) setPrivacyForm(privacy.data); }, [privacy.data]);

  async function submit() {
    if (!form) return;
    setError('');
    try {
      await save.mutateAsync(form);
      toast('Settings saved');
    } catch (mutationError) {
      setError(getErrorMessage(mutationError));
    }
  }

  if (settings.isError) return <div className="space-y-4"><PageHeader title="System settings" /><ErrorState message={getErrorMessage(settings.error)} onRetry={() => void settings.refetch()} /></div>;
  if (!form) return <div className="space-y-4"><PageHeader title="System settings" /><Card className="p-6 text-sm text-slate-500">Loading settings…</Card></div>;

  return (
    <div className="space-y-5">
      <PageHeader title="System settings" description="Installation-wide configuration. Secrets, connection strings and device credentials are never editable here."
        actions={<Button onClick={() => void submit()} loading={save.isPending}>Save settings</Button>} />
      <Card>
        <SectionTitle title="General" />
        <div className="grid gap-4 p-4 sm:grid-cols-2">
          <Input label="Company name" value={form.companyName} onChange={(event) => setForm({ ...form, companyName: event.target.value })} maxLength={100} />
          <Input label="Installation time zone" value={form.timeZone} onChange={(event) => setForm({ ...form, timeZone: event.target.value })}
            hint="IANA (Asia/Karachi) or Windows (Pakistan Standard Time). Every attendance calculation uses this zone." />
          <Select label="Default punch policy" value={form.defaultPunchPolicyId ?? ''} onChange={(event) => setForm({ ...form, defaultPunchPolicyId: event.target.value || null })}>
            <option value="">Use table default</option>{(policies.data ?? []).map((policy) => <option key={policy.id} value={policy.id}>{policy.name}</option>)}
          </Select>
          <Select label="Default shift" value={form.defaultShiftId ?? ''} onChange={(event) => setForm({ ...form, defaultShiftId: event.target.value || null })}>
            <option value="">No default (new employees need explicit shift)</option>{(shifts.data ?? []).map((shift) => <option key={shift.id} value={shift.id}>{shift.name}</option>)}
          </Select>
        </div>
      </Card>
      <Card>
        <SectionTitle title="Attendance finalization" />
        <div className="grid gap-4 p-4 sm:grid-cols-2">
          <Input label="Finalization cron" value={form.dailyFinalizationCron} onChange={(event) => setForm({ ...form, dailyFinalizationCron: event.target.value })} hint="Five fields: minute hour day month weekday, in the installation time zone." />
          <Input label="Catch-up days" type="number" min={1} max={31} value={form.finalizationCatchUpDays} onChange={(event) => setForm({ ...form, finalizationCatchUpDays: Number(event.target.value) })} hint="Days re-checked after downtime." />
        </div>
        <p className="px-4 pb-4 text-xs text-slate-500">A day is finalized only after its latest shift end, so overnight shifts are never cut short.</p>
      </Card>
      <Card>
        <SectionTitle title="License and backup" />
        <div className="grid gap-4 p-4 sm:grid-cols-2 xl:grid-cols-4">
          <Input label="License warning (days)" type="number" min={0} max={365} value={form.licenseWarningDays} onChange={(event) => setForm({ ...form, licenseWarningDays: Number(event.target.value) })} />
          <Input label="Backup cron" value={form.backupCron} onChange={(event) => setForm({ ...form, backupCron: event.target.value })} />
          <Input label="Backup directory" value={form.backupDirectory} onChange={(event) => setForm({ ...form, backupDirectory: event.target.value })} hint="Relative to the worker or an absolute path." />
          <Input label="Backup retention (days)" type="number" min={1} max={3650} value={form.backupRetentionDays} onChange={(event) => setForm({ ...form, backupRetentionDays: Number(event.target.value) })} />
          <Input label="Device sync interval (sec)" type="number" min={1} max={3600} value={form.deviceSyncIntervalSeconds} onChange={(event) => setForm({ ...form, deviceSyncIntervalSeconds: Number(event.target.value) })} />
          <Input label="Initial punch lookback (hours)" type="number" min={1} max={720} value={form.initialPunchLookbackHours} onChange={(event) => setForm({ ...form, initialPunchLookbackHours: Number(event.target.value) })} />
        </div>
        <p className="px-4 pb-4 text-xs text-slate-500">Backups run in the Windows Worker with PostgreSQL client tools. Executing a restore is not exposed through this API; follow the backup and recovery runbook on the server.</p>
      </Card>
      <Card>
        <SectionTitle title="Image privacy" />
        {privacy.isError ? <div className="p-4"><ErrorState message={getErrorMessage(privacy.error)} onRetry={() => void privacy.refetch()} /></div>
          : !privacyForm ? <div className="p-6 text-sm text-slate-500">Loading image privacy settings…</div>
          : (
            <div className="space-y-4 p-4">
              <Checkbox label="Collect machine-captured attendance snapshots when a supported adapter provides them"
                checked={privacyForm.snapshotCollectionEnabled}
                onChange={(value) => setPrivacyForm({ ...privacyForm, snapshotCollectionEnabled: value })} />
              <div className="max-w-xs">
                <Input label="Snapshot retention (days)" type="number" min={1} max={3650} value={privacyForm.snapshotRetentionDays}
                  onChange={(event) => setPrivacyForm({ ...privacyForm, snapshotRetentionDays: Number(event.target.value) })} />
              </div>
              <div className="rounded-xl border border-amber-200 bg-amber-50 p-3 text-xs text-amber-900">
                Snapshot collection is disabled by default. Hikvision event-linked attendance pictures are requested only when the terminal provides an authorized local URL; physical model compatibility must be verified. Snapshot retention never deletes employee profile photos or attendance records. Expired snapshot files are cleaned by the Worker under an explicit audit event.
              </div>
              <div className="flex justify-end"><Button variant="secondary" loading={savePrivacy.isPending} onClick={() => void savePrivacy.mutateAsync()}>Save image privacy</Button></div>
            </div>
          )}
      </Card>
      {error && <ErrorState message={error} />}
    </div>
  );
}
