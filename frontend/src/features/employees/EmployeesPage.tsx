import { useEffect, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Plus, Search } from 'lucide-react';
import { api, getErrorMessage } from '../../lib/api';
import { useAuthStore } from '../../lib/auth';
import { useToast } from '../../components/ui/Toast';
import { Button } from '../../components/ui/Button';
import { Input } from '../../components/ui/Input';
import { PageHeader } from '../../components/ui/PageHeader';
import { Select } from '../../components/ui/forms';
import { Modal } from '../../components/ui/Modal';
import { DataTable, Pagination, Toolbar, type Column } from '../../components/ui/DataTable';
import { StatusBadge } from '../../components/ui/StatusBadge';
import { ConfirmDialog } from '../../components/ui/ConfirmDialog';
import { EmployeeDrawer } from './components/EmployeeDrawer';
import { EmployeeAvatar } from '../../components/ui/EmployeeAvatar';
import { removeEmployeePhoto, uploadEmployeePhoto, useAccessLevels, useEmployees, type EmployeeInput } from './hooks/useEmployees';
import type { Department, Page, PunchPolicy, Shift } from '../../lib/types';
import type { EmployeeDto } from './types';

const empty: EmployeeInput = { fullName: '', accessLevelId: null, departmentId: null, shiftId: null, punchPolicyId: null };

export function EmployeesPage() {
  const hasPermission = useAuthStore((state) => state.hasPermission);
  const admin = useAuthStore((state) => state.hasRole('admin'));
  const canCreate = hasPermission('employees.create');
  const canEdit = hasPermission('employees.edit');
  const canDelete = hasPermission('employees.delete');
  const canDepartments = hasPermission('departments.view');
  const canShifts = hasPermission('shifts.view');
  const canPolicies = hasPermission('punch-policies.view');
  const toast = useToast();
  const queryClient = useQueryClient();
  const [page, setPage] = useState(1);
  const [search, setSearch] = useState('');
  const [status, setStatus] = useState('');
  const [department, setDepartment] = useState('');
  const [sort, setSort] = useState('name');
  const [open, setOpen] = useState(false);
  const [editing, setEditing] = useState<EmployeeDto | null>(null);
  const [selected, setSelected] = useState<EmployeeDto | null>(null);
  const [form, setForm] = useState(empty);
  const [empCode, setEmpCode] = useState('');
  const [error, setError] = useState('');
  const [deactivating, setDeactivating] = useState<EmployeeDto | null>(null);
  const [photoFile, setPhotoFile] = useState<File | null>(null);
  const [previewUrl, setPreviewUrl] = useState<string | null>(null);
  const [photoBusy, setPhotoBusy] = useState(false);

  const employees = useEmployees(page, search, status, department, sort);
  const levels = useAccessLevels(admin);
  const departments = useQuery({ queryKey: ['departments', 'options'], enabled: canDepartments, queryFn: async () => (await api.get<Page<Department>>('/departments', { params: { page: 1, pageSize: 100, active: true } })).data });
  const shifts = useQuery({ queryKey: ['shifts', 'options'], enabled: canShifts, queryFn: async () => (await api.get<Shift[]>('/shifts', { params: { active: true } })).data });
  const policies = useQuery({ queryKey: ['policies', 'options'], enabled: canPolicies, queryFn: async () => (await api.get<PunchPolicy[]>('/punch-policies')).data });

  useEffect(() => {
    if (!selected) return;
    const refreshed = employees.data?.items.find((item) => item.id === selected.id);
    if (refreshed) setSelected(refreshed);
  }, [employees.data, selected]);

  useEffect(() => {
    if (!photoFile) { setPreviewUrl(null); return; }
    const url = URL.createObjectURL(photoFile);
    setPreviewUrl(url);
    return () => URL.revokeObjectURL(url);
  }, [photoFile]);

  function startCreate() { setEditing(null); setEmpCode(''); setForm(empty); setPhotoFile(null); setError(''); setOpen(true); }
  function startEdit(employee: EmployeeDto) {
    setEditing(employee);
    setEmpCode(employee.empCode);
    setForm({ fullName: employee.fullName, accessLevelId: employee.accessLevelId, departmentId: employee.departmentId, shiftId: employee.shiftId, punchPolicyId: employee.punchPolicyId });
    setPhotoFile(null); setError(''); setOpen(true);
  }
  function selectPhoto(file: File | null) {
    if (file && !['image/jpeg', 'image/png', 'image/webp'].includes(file.type)) { setError('Choose a JPEG, PNG or WebP image.'); return; }
    if (file && file.size > 5 * 1024 * 1024) { setError('Photo must be 5 MB or smaller.'); return; }
    setError(''); setPhotoFile(file);
  }
  async function submit() {
    setError('');
    try {
      const saved = editing
        ? await employees.update.mutateAsync({ id: editing.id, input: form })
        : await employees.create.mutateAsync({ ...form, empCode: empCode.trim() });
      if (photoFile) await uploadEmployeePhoto(saved.id, photoFile);
      await queryClient.invalidateQueries({ queryKey: ['employees'] });
      toast(editing ? 'Employee updated' : 'Employee created');
      setOpen(false);
    } catch (mutationError) {
      setError(getErrorMessage(mutationError));
    }
  }
  async function clearPhoto() {
    if (!editing) return;
    setPhotoBusy(true); setError('');
    try {
      await removeEmployeePhoto(editing.id);
      setEditing({ ...editing, hasPhoto: false, photoUrl: null, photoContentType: null });
      setPhotoFile(null);
      await queryClient.invalidateQueries({ queryKey: ['employees'] });
      toast('Employee photo removed');
    } catch (mutationError) {
      setError(getErrorMessage(mutationError));
    } finally { setPhotoBusy(false); }
  }

  const columns: Column<EmployeeDto>[] = [
    { key: 'name', header: 'Employee', render: (row) => <button className="text-left" onClick={() => setSelected(row)}>
      <span className="flex items-center gap-3"><EmployeeAvatar name={row.fullName} code={row.empCode} photoUrl={row.hasPhoto ? row.photoUrl : null} className="h-9 w-9 text-xs" />
        <span><span className="block font-medium text-ink hover:text-accent">{row.fullName}</span><span className="text-xs text-slate-500">{row.empCode}</span></span></span></button> },
    { key: 'department', header: 'Department', render: (row) => row.departmentName ?? <span className="text-slate-400">Unassigned</span> },
    { key: 'shift', header: 'Shift', render: (row) => row.shiftName ?? <span className="text-slate-400">None</span> },
    { key: 'access', header: 'Access level', render: (row) => row.accessLevelName ?? <span className="text-slate-400">None</span> },
    { key: 'policy', header: 'Punch policy', render: (row) => row.punchPolicyName ?? <span className="text-slate-400">Inherited</span> },
    { key: 'status', header: 'Status', render: (row) => <StatusBadge status={row.status} /> },
    { key: 'actions', header: '', align: 'right', render: (row) => (
      <div className="flex justify-end gap-2">
        <Button variant="secondary" className="px-2.5 py-1.5 text-xs" onClick={() => setSelected(row)}>Details</Button>
        {canEdit && <Button variant="secondary" className="px-2.5 py-1.5 text-xs" onClick={() => startEdit(row)}>Edit</Button>}
        {canDelete && row.status === 'active' && <Button variant="ghost" className="px-2.5 py-1.5 text-xs text-rose-700" onClick={() => setDeactivating(row)}>Deactivate</Button>}
      </div>
    ) }
  ];

  return (
    <div className="space-y-5">
      <PageHeader title="Employees" description="Directory, shift and policy assignment, credentials and access."
        actions={canCreate ? <Button onClick={startCreate}><Plus size={16} />Add employee</Button> : undefined} />
      <Toolbar>
        <div className="min-w-60 flex-1"><Input label="Search" value={search} onChange={(event) => { setSearch(event.target.value); setPage(1); }} placeholder="Name, employee code, department" leading={<Search size={15} />} /></div>
        <div className="min-w-36"><Select label="Status" value={status} onChange={(event) => { setStatus(event.target.value); setPage(1); }}>
          <option value="">All</option><option value="active">Active</option><option value="inactive">Inactive</option></Select></div>
        <div className="min-w-40"><Select label="Department" value={department} onChange={event => { setDepartment(event.target.value); setPage(1); }}>
          <option value="">All departments</option>{(departments.data?.items ?? []).map(item => <option key={item.id} value={item.id}>{item.name}</option>)}
        </Select></div>
        <div className="min-w-36"><Select label="Sort by" value={sort} onChange={event => { setSort(event.target.value); setPage(1); }}><option value="name">Name A–Z</option><option value="name-desc">Name Z–A</option><option value="code">Employee code</option></Select></div>
      </Toolbar>
      <DataTable columns={columns} rows={employees.data?.items ?? []} rowKey={(row) => row.id} loading={employees.isLoading} minWidth={1000}
        error={employees.isError ? getErrorMessage(employees.error) : null} onRetry={() => void employees.refetch()}
        empty={<div className="p-10 text-center text-sm text-slate-500">No employees match. Create an employee to begin.</div>} />
      {employees.data && <Pagination page={page} pageSize={15} total={employees.data.total} onPage={setPage} />}

      <Modal open={open} onClose={() => setOpen(false)} title={editing ? `Edit ${editing.fullName}` : 'Add employee'} wide>
        <form className="space-y-4" onSubmit={(event) => { event.preventDefault(); void submit(); }}>
          {!editing && <Input label="Employee code" required maxLength={50} value={empCode} onChange={(event) => setEmpCode(event.target.value)} hint="Must match the badge number reported by devices." />}
          <Input label="Full name" required maxLength={100} value={form.fullName} onChange={(event) => setForm({ ...form, fullName: event.target.value })} />
          <div className="grid gap-4 sm:grid-cols-2">
            {canDepartments && <Select label="Department" value={form.departmentId ?? ''} onChange={(event) => setForm({ ...form, departmentId: event.target.value || null })}>
              <option value="">Unassigned</option>{(departments.data?.items ?? []).map((department) => <option key={department.id} value={department.id}>{department.name}</option>)}
            </Select>}
            {canShifts && <Select label="Shift" value={form.shiftId ?? ''} onChange={(event) => setForm({ ...form, shiftId: event.target.value || null })}>
              <option value="">No shift (no absence marking)</option>{(shifts.data ?? []).map((shift) => <option key={shift.id} value={shift.id}>{shift.name} · {shift.startTime.slice(0, 5)}–{shift.endTime.slice(0, 5)}</option>)}
            </Select>}
            {admin && <Select label="Access level" value={form.accessLevelId ?? ''} onChange={(event) => setForm({ ...form, accessLevelId: event.target.value || null })}>
              <option value="">No access level</option>{(levels.data ?? []).map((level) => <option key={level.id} value={level.id}>{level.name}</option>)}
            </Select>}
            {canPolicies && <Select label="Punch policy" value={form.punchPolicyId ?? ''} onChange={(event) => setForm({ ...form, punchPolicyId: event.target.value || null })}>
              <option value="">Inherit department / global</option>{(policies.data ?? []).map((policy) => <option key={policy.id} value={policy.id}>{policy.name}</option>)}
            </Select>}
          </div>
          {canEdit && <div className="flex items-center gap-4 rounded-xl border border-line p-3">
            {previewUrl
              ? <img src={previewUrl} alt="Selected employee photo" className="h-20 w-20 rounded-full object-cover" />
              : <EmployeeAvatar name={form.fullName} code={empCode} photoUrl={editing?.hasPhoto ? editing.photoUrl : null} className="h-20 w-20 text-lg" />}
            <div className="min-w-0">
              <p className="text-sm font-medium text-ink">Employee photo</p>
              <p className="text-xs text-slate-500">Optional staff ID portrait (JPEG, PNG or WebP, up to 5 MB). Used for identification beside attendance.</p>
              <input type="file" accept="image/jpeg,image/png,image/webp" aria-label="Employee photo file" className="mt-2 block max-w-full text-xs" onChange={(event) => selectPhoto(event.target.files?.[0] ?? null)} />
              {editing?.hasPhoto && <Button type="button" variant="secondary" className="mt-2 px-2.5 py-1.5 text-xs" loading={photoBusy} onClick={() => void clearPhoto()}>Remove photo</Button>}
            </div>
          </div>}
          {error && <p role="alert" className="text-sm text-rose-700">{error}</p>}
          <div className="flex justify-end gap-2"><Button type="button" variant="secondary" onClick={() => setOpen(false)}>Cancel</Button>
            <Button type="submit" loading={employees.create.isPending || employees.update.isPending} disabled={!form.fullName.trim() || (!editing && !empCode.trim())}>{editing ? 'Save changes' : 'Create employee'}</Button></div>
        </form>
      </Modal>

      <ConfirmDialog open={Boolean(deactivating)} title="Deactivate employee" confirmLabel="Deactivate"
        description={`Deactivate ${deactivating?.fullName ?? ''}? Historical attendance and access evidence is preserved; the employee stops receiving policies.`}
        busy={employees.remove.isPending} onCancel={() => setDeactivating(null)}
        onConfirm={() => {
          if (!deactivating) return;
          employees.remove.mutate(deactivating.id, {
            onSuccess: () => { toast('Employee deactivated'); setDeactivating(null); void queryClient.invalidateQueries({ queryKey: ['employees'] }); },
            onError: (mutationError) => toast(getErrorMessage(mutationError), 'error')
          });
        }} />

      <EmployeeDrawer employee={selected} onClose={() => setSelected(null)} />
    </div>
  );
}
