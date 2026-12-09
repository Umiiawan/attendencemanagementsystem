import { useEffect, useMemo, useRef, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Check, ChevronLeft, ChevronRight, CircleAlert, Rocket } from 'lucide-react';
import { api, getErrorMessage } from '../lib/api';
import { useSettings, useSaveSettings } from '../features/settings/hooks/useSettings';
import { Button } from '../components/ui/Button';
import { Card } from '../components/ui/Card';
import { Input } from '../components/ui/Input';
import { PageHeader } from '../components/ui/PageHeader';
import { FormGrid, Select } from '../components/ui/forms';
import { StatusBadge } from '../components/ui/StatusBadge';
import { ErrorState, SectionTitle } from '../components/ui/primitives';
import type { Department, DeviceRow, HolidayCalendar, Page, PunchPolicy, SetupState, Shift } from '../lib/types';

const steps = ['company', 'timezone', 'licence', 'department', 'shift', 'policy', 'employee', 'device', 'finish'] as const;
const labels: Record<(typeof steps)[number], string> = { company: 'Company', timezone: 'Installation time zone', licence: 'Licence', department: 'Department', shift: 'Shift', policy: 'Punch policy', employee: 'Employee', device: 'Device', finish: 'Finish' };

export function SetupWizardPage() {
  const queryClient = useQueryClient();
  const navigate = useNavigate();
  const settings = useSettings();
  const saveSettings = useSaveSettings();
  const [step, setStep] = useState(0);
  const [busy, setBusy] = useState(false);
  const resumeApplied = useRef(false);
  const [company, setCompany] = useState('Attendance System');
  const [timeZone, setTimeZone] = useState('Asia/Karachi');
  const [departmentName, setDepartmentName] = useState('General');
  const [shiftForm, setShiftForm] = useState({ name: 'General', startTime: '09:00', endTime: '17:00', workingDays: '1,2,3,4,5' });
  const [policyId, setPolicyId] = useState('');
  const [employeeForm, setEmployeeForm] = useState({ empCode: '', fullName: '', departmentId: '', shiftId: '' });
  const [deviceForm, setDeviceForm] = useState({ name: '', brand: 'hikvision', ipAddress: '', port: 80, protocol: 'http', timeZone: 'Asia/Karachi', username: '', password: '' });
  const [error, setError] = useState('');

  const state = useQuery({ queryKey: ['setup', 'state'], queryFn: async () => (await api.get<SetupState>('/setup/state')).data });
  const departments = useQuery({ queryKey: ['setup', 'departments'], queryFn: async () => (await api.get<Page<Department>>('/departments', { params: { page: 1, pageSize: 100 } })).data });
  const shifts = useQuery({ queryKey: ['setup', 'shifts'], queryFn: async () => (await api.get<Shift[]>('/shifts')).data });
  const policies = useQuery({ queryKey: ['setup', 'policies'], queryFn: async () => (await api.get<PunchPolicy[]>('/punch-policies')).data });
  const calendars = useQuery({ queryKey: ['setup', 'calendars'], queryFn: async () => (await api.get<HolidayCalendar[]>('/holiday-calendars')).data });

  useEffect(() => { if (settings.data) { setCompany(settings.data.companyName); setTimeZone(settings.data.timeZone); } }, [settings.data]);
  useEffect(() => { if (!policyId && policies.data?.[0]) setPolicyId(policies.data.find((policy) => policy.isDefault)?.id ?? policies.data[0].id); }, [policies.data, policyId]);

  const saveProgress = useMutation({
    mutationFn: async (input: { step: string; completed: boolean }) => (await api.post<SetupState>('/setup/progress', input)).data,
    onSuccess: (data) => queryClient.setQueryData(['setup', 'state'], data),
    onError: (mutationError) => setError(getErrorMessage(mutationError))
  });

  async function completeStep(id: string, completed = false) {
    await saveProgress.mutateAsync({ step: id, completed });
    if (!completed) setStep((current) => Math.min(steps.length - 1, current + 1));
  }

  const current = steps[step];
  const completed = Boolean(state.data?.completedAt);

  // Resume after a refresh or API restart from the last step the server persisted.
  useEffect(() => {
    if (resumeApplied.current || !state.data) return;
    resumeApplied.current = true;
    const persisted = state.data.currentStep as (typeof steps)[number] | null;
    const index = persisted ? steps.indexOf(persisted) : -1;
    if (state.data.completedAt) setStep(steps.length - 1);
    else if (index >= 0 && index < steps.length - 1) setStep(index + 1);
  }, [state.data]);

  const actions = useMemo(() => ({
    company: async () => {
      if (!settings.data) throw new Error('Settings have not loaded yet. Retry in a moment.');
      await saveSettings.mutateAsync({ ...settings.data, companyName: company.trim() });
      await completeStep('company');
    },
    timezone: async () => {
      if (!settings.data) throw new Error('Settings have not loaded yet. Retry in a moment.');
      await saveSettings.mutateAsync({ ...settings.data, timeZone: timeZone.trim(), defaultShiftId: settings.data.defaultShiftId });
      await completeStep('timezone');
    },
    licence: async () => completeStep('licence'),
    department: async () => {
      await api.post('/departments', { name: departmentName.trim(), isActive: true });
      void queryClient.invalidateQueries({ queryKey: ['setup'] });
      await completeStep('department');
    },
    shift: async () => {
      const holidayCalendarId = calendars.data?.[0]?.id ?? null;
      await api.post('/shifts', { ...shiftForm, startTime: shiftForm.startTime.length === 5 ? `${shiftForm.startTime}:00` : shiftForm.startTime, endTime: shiftForm.endTime.length === 5 ? `${shiftForm.endTime}:00` : shiftForm.endTime, name: shiftForm.name.trim(), graceMinutes: 0, breakMinutes: 0, halfDayThresholdMinutes: 0, isActive: true, holidayCalendarId });
      void queryClient.invalidateQueries({ queryKey: ['setup'] });
      await completeStep('shift');
    },
    policy: async () => {
      if (policyId) await api.post(`/punch-policies/${policyId}/set-default`);
      await completeStep('policy');
    },
    employee: async () => {
      await api.post('/employees', {
        empCode: employeeForm.empCode.trim(), fullName: employeeForm.fullName.trim(),
        departmentId: employeeForm.departmentId || departments.data?.items[0]?.id || null,
        shiftId: employeeForm.shiftId || shifts.data?.[0]?.id || null, accessLevelId: null, punchPolicyId: policyId || null
      });
      void queryClient.invalidateQueries({ queryKey: ['setup'] });
      await completeStep('employee');
    },
    device: async () => {
      const payload = {
        name: deviceForm.name.trim(), brand: deviceForm.brand, ipAddress: deviceForm.ipAddress.trim(), port: deviceForm.port,
        protocol: deviceForm.protocol, timeZone: deviceForm.timeZone, timeoutSeconds: 5, syncIntervalSeconds: 30, isEnabled: true,
        credentials: deviceForm.username ? { username: deviceForm.username, password: deviceForm.password || null } : undefined
      };
      const response = await api.post<DeviceRow>('/devices', payload);
      if (deviceForm.username) {
        try { await api.post(`/devices/${response.data.id}/test-connection`); } catch { /* connection test failure is reported by diagnostics, not fatal to setup */ }
      }
      void queryClient.invalidateQueries({ queryKey: ['setup'] });
      await completeStep('device');
    },
    finish: async () => { await completeStep('finish', true); navigate('/'); }
  }), [settings.data, company, timeZone, departmentName, shiftForm, policyId, employeeForm, deviceForm, departments.data, shifts.data, calendars.data, completeStep, saveSettings, queryClient, navigate]);

  function validate() {
    if (current === 'company' && !company.trim()) return 'Company name is required.';
    if (current === 'timezone' && !timeZone.trim()) return 'Installation time zone is required.';
    if (current === 'department' && !departmentName.trim()) return 'Department name is required.';
    if (current === 'shift' && !shiftForm.name.trim()) return 'Shift name is required.';
    if (current === 'employee' && (!employeeForm.empCode.trim() || !employeeForm.fullName.trim())) return 'Employee code and full name are required, or skip this step.';
    if (current === 'device' && (!deviceForm.name.trim() || !deviceForm.ipAddress.trim())) return 'Device name and address are required, or skip this step.';
    return '';
  }

  async function run() {
    if (busy) return;
    setError('');
    if (!state.data && current !== 'company') { setError('Setup state could not be loaded; reload the page.'); return; }
    const invalid = validate();
    if (invalid) { setError(invalid); return; }
    setBusy(true);
    try { await actions[current as keyof typeof actions](); }
    catch (mutationError) { setError(getErrorMessage(mutationError)); }
    finally { setBusy(false); }
  }

  async function skip() {
    if (busy) return;
    setError('');
    setBusy(true);
    try { await completeStep(current); }
    catch (mutationError) { setError(getErrorMessage(mutationError)); }
    finally { setBusy(false); }
  }

  const stepDone: Record<string, boolean | undefined> = {
    company: state.data?.companyConfigured, timezone: state.data?.timeZoneConfigured, licence: state.data?.licenseActive,
    department: state.data?.departmentConfigured, shift: state.data?.shiftConfigured, policy: state.data?.punchPolicyConfigured,
    employee: state.data?.employeeConfigured, device: state.data?.deviceConfigured, finish: completed
  };

  return (
    <div className="space-y-5">
      <PageHeader title="First-run setup" description="Guided onboarding. Every step writes real configuration; steps can be skipped safely and resumed later."
        actions={<Button variant="secondary" onClick={() => { setStep(0); void state.refetch(); }}>Reload state</Button>} />
      <div className="grid gap-4 lg:grid-cols-[240px_1fr]">
        <Card className="p-2">
          <ol className="space-y-1">
            {steps.map((name, index) => (
              <li key={name}>
                <button onClick={() => setStep(index)} className={`flex w-full items-center gap-2 rounded-lg px-3 py-2 text-left text-sm ${index === step ? 'bg-blue-50 font-semibold text-accent' : 'text-slate-600 hover:bg-slate-50'}`}>
                  <span className={`grid h-5 w-5 place-items-center rounded-full text-[10px] ${stepDone[name] ? 'bg-emerald-100 text-emerald-700' : 'bg-slate-100 text-slate-500'}`}>
                    {stepDone[name] ? <Check size={12} /> : index + 1}
                  </span>
                  {labels[name]}
                </button>
              </li>
            ))}
          </ol>
        </Card>
        <Card>
          <SectionTitle title={`Step ${step + 1}: ${labels[current]}`} action={<StatusBadge status={stepDone[current] ? 'active' : 'pending'} label={stepDone[current] ? 'Configured' : 'Pending'} />} />
          <div className="space-y-4 p-4">
            {current === 'company' && <Input label="Company name" value={company} onChange={(event) => setCompany(event.target.value)} maxLength={100} />}
            {current === 'timezone' && <FormGrid><Input label="Installation time zone" value={timeZone} onChange={(event) => setTimeZone(event.target.value)} hint="IANA or Windows identifier. Attendance calculations use this zone." /></FormGrid>}
            {current === 'licence' && <div className="space-y-2 text-sm text-slate-600">
              <p>Licence activation is optional at setup: the software works in read-only mode until a valid licence is imported.</p>
              <p>Open <b>License</b> to copy the hardware ID and import the issued <code>.lic</code> file. Then return here.</p>
              <StatusBadge status={state.data?.licenseActive ? 'active' : 'expired'} label={state.data?.licenseActive ? 'Licence active' : 'No active licence'} />
            </div>}
            {current === 'department' && <Input label="First department" value={departmentName} onChange={(event) => setDepartmentName(event.target.value)} maxLength={100}
              hint={departments.data?.items.length ? `Existing: ${departments.data.items.map((department) => department.name).join(', ')}` : 'Used to group employees and reporting.'} />}
            {current === 'shift' && <FormGrid columns={3}>
              <Input label="Shift name" value={shiftForm.name} onChange={(event) => setShiftForm({ ...shiftForm, name: event.target.value })} />
              <Input label="Start" type="time" value={shiftForm.startTime} onChange={(event) => setShiftForm({ ...shiftForm, startTime: event.target.value })} />
              <Input label="End" type="time" value={shiftForm.endTime} onChange={(event) => setShiftForm({ ...shiftForm, endTime: event.target.value })} />
              <Input label="Working days" value={shiftForm.workingDays} onChange={(event) => setShiftForm({ ...shiftForm, workingDays: event.target.value })} hint="0=Sunday … 6=Saturday" />
            </FormGrid>}
            {current === 'policy' && <div className="space-y-3">
              <Select label="Default punch policy" value={policyId} onChange={(event) => setPolicyId(event.target.value)}>
                {(policies.data ?? []).map((policy) => <option key={policy.id} value={policy.id}>{policy.name} · {policy.type.replace('_', ' ')}</option>)}
              </Select>
              <p className="text-xs text-slate-500">Set during setup only if a policy exists; otherwise create one in Punch policies.</p>
            </div>}
            {current === 'employee' && <FormGrid>
              <Input label="Employee code" value={employeeForm.empCode} onChange={(event) => setEmployeeForm({ ...employeeForm, empCode: event.target.value })} hint="Must match the badge number on the device" />
              <Input label="Full name" value={employeeForm.fullName} onChange={(event) => setEmployeeForm({ ...employeeForm, fullName: event.target.value })} />
              <Select label="Department" value={employeeForm.departmentId} onChange={(event) => setEmployeeForm({ ...employeeForm, departmentId: event.target.value })}>
                <option value="">First department</option>{(departments.data?.items ?? []).map((department) => <option key={department.id} value={department.id}>{department.name}</option>)}
              </Select>
              <Select label="Shift" value={employeeForm.shiftId} onChange={(event) => setEmployeeForm({ ...employeeForm, shiftId: event.target.value })}>
                <option value="">First shift</option>{(shifts.data ?? []).map((shift) => <option key={shift.id} value={shift.id}>{shift.name}</option>)}
              </Select>
            </FormGrid>}
            {current === 'device' && <div className="space-y-3">
              <FormGrid columns={2}>
                <Input label="Device name" value={deviceForm.name} onChange={(event) => setDeviceForm({ ...deviceForm, name: event.target.value })} />
                <Select label="Manufacturer" value={deviceForm.brand} onChange={(event) => setDeviceForm({ ...deviceForm, brand: event.target.value, protocol: event.target.value === 'hikvision' ? 'http' : 'tcp', port: event.target.value === 'hikvision' ? 80 : 4370 })}>
                  <option value="hikvision">Hikvision (ISAPI)</option><option value="zkteco">ZKTeco (needs Windows SDK)</option>
                </Select>
              </FormGrid>
              <FormGrid columns={3}>
                <Input label="IP address" value={deviceForm.ipAddress} onChange={(event) => setDeviceForm({ ...deviceForm, ipAddress: event.target.value })} />
                <Input label="Port" type="number" value={deviceForm.port} onChange={(event) => setDeviceForm({ ...deviceForm, port: Number(event.target.value) })} />
                <Input label="Time zone" value={deviceForm.timeZone} onChange={(event) => setDeviceForm({ ...deviceForm, timeZone: event.target.value })} />
              </FormGrid>
              <FormGrid columns={2}>
                <Input label="Device username" autoComplete="off" value={deviceForm.username} onChange={(event) => setDeviceForm({ ...deviceForm, username: event.target.value })} />
                <Input label="Device password" type="password" autoComplete="new-password" value={deviceForm.password} onChange={(event) => setDeviceForm({ ...deviceForm, password: event.target.value })} />
              </FormGrid>
              <p className="text-xs text-slate-500">A connection test runs automatically when credentials are provided. Hardware is optional to finish setup; the device can be configured later.</p>
            </div>}
            {current === 'finish' && <div className="space-y-3 text-sm text-slate-600">
              <p className="flex items-center gap-2 font-semibold text-ink"><Rocket size={16} />Ready to finish</p>
              <ul className="space-y-1">
                {Object.entries(stepDone).filter(([, value]) => value).map(([name]) => <li key={name} className="flex items-center gap-2"><Check size={14} className="text-emerald-600" />{name} configured</li>)}
              </ul>
              <p>Hardware connection and licence activation can be completed later from Devices and License.</p>
            </div>}
            {error && <ErrorState message={error} />}
            <div className="flex flex-wrap items-center justify-between gap-2 border-t border-line pt-3">
              <Button variant="secondary" onClick={() => setStep((value) => Math.max(0, value - 1))} disabled={step === 0 || busy}><ChevronLeft size={15} />Back</Button>
              <div className="flex gap-2">
                {!['licence', 'device', 'finish'].includes(current) && <Button variant="ghost" onClick={() => void skip()} disabled={busy}>Skip for now</Button>}
                {current === 'finish'
                  ? <Button loading={busy || saveProgress.isPending} onClick={() => void run()}><Check size={15} />Complete setup</Button>
                  : <Button loading={busy || saveProgress.isPending || saveSettings.isPending} onClick={() => void run()}>Save &amp; continue<ChevronRight size={15} /></Button>}
              </div>
            </div>
            {current === 'finish' && completed && <p className="text-sm text-emerald-700">Setup completed on {new Date(state.data!.completedAt!).toLocaleString()}.</p>}
            {current === 'device' && <p className="flex items-center gap-1 text-xs text-amber-700"><CircleAlert size={13} />ZKTeco remains unsupported in this build even if configured; the driver reports the missing SDK.</p>}
          </div>
        </Card>
      </div>
    </div>
  );
}
