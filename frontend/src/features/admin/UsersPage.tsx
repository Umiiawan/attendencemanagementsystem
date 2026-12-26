import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Plus, ShieldCheck } from 'lucide-react';
import { api, getErrorMessage } from '../../lib/api';
import { useToast } from '../../components/ui/Toast';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import { Input } from '../../components/ui/Input';
import { Modal } from '../../components/ui/Modal';
import { PageHeader } from '../../components/ui/PageHeader';
import { Checkbox, Select } from '../../components/ui/forms';
import { ConfirmDialog } from '../../components/ui/ConfirmDialog';
import { StatusBadge } from '../../components/ui/StatusBadge';
import { DataTable, Pagination, Toolbar, type Column } from '../../components/ui/DataTable';
import { formatDateTime } from '../../lib/format';
import { PERMISSION_GROUPS, permissionLabel } from '../../lib/permissions';
import type { Page, UserRow } from '../../lib/types';

interface UserForm {
  username: string; fullName: string; role: 'admin' | 'user'; password: string; isActive: boolean; permissions: string[];
}

const emptyForm: UserForm = { username: '', fullName: '', role: 'user', password: '', isActive: true, permissions: [] };
const snapshot = (form: UserForm) => JSON.stringify(form);

export function UsersPage() {
  const toast = useToast();
  const queryClient = useQueryClient();
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const [open, setOpen] = useState(false);
  const [editing, setEditing] = useState<UserRow | null>(null);
  const [form, setForm] = useState<UserForm>(emptyForm);
  const [baseline, setBaseline] = useState(snapshot(emptyForm));
  const [error, setError] = useState('');
  const [discardOpen, setDiscardOpen] = useState(false);
  const [confirmSave, setConfirmSave] = useState(false);
  const [resetting, setResetting] = useState<UserRow | null>(null);
  const [newPassword, setNewPassword] = useState('');
  const [resetError, setResetError] = useState('');

  const users = useQuery({ queryKey: ['users', page, search], queryFn: async () => (await api.get<Page<UserRow>>('/users', { params: { page, pageSize: 20, search: search || undefined } })).data });
  const save = useMutation({
    mutationFn: async () => {
      const permissions = form.role === 'admin' ? [] : form.permissions;
      return editing
        ? api.put(`/users/${editing.id}`, { fullName: form.fullName.trim(), role: form.role, isActive: form.isActive, permissions })
        : api.post('/users', { username: form.username.trim(), fullName: form.fullName.trim(), role: form.role, password: form.password, permissions });
    },
    onSuccess: () => { toast(editing ? 'User updated' : 'User created'); setOpen(false); setEditing(null); setError(''); void queryClient.invalidateQueries({ queryKey: ['users'] }); },
    onError: (mutationError) => { setConfirmSave(false); setError(getErrorMessage(mutationError)); }
  });
  const reset = useMutation({
    mutationFn: async () => api.post(`/users/${resetting?.id}/reset-password`, { newPassword }),
    onSuccess: () => { toast('Password reset'); setResetting(null); setNewPassword(''); setResetError(''); },
    onError: (mutationError) => setResetError(getErrorMessage(mutationError))
  });

  const dirty = open && snapshot(form) !== baseline;

  function startCreate() {
    const next = emptyForm;
    setEditing(null); setForm(next); setBaseline(snapshot(next)); setError(''); setOpen(true);
  }
  function startEdit(user: UserRow) {
    const next: UserForm = { username: user.username, fullName: user.fullName, role: user.role === 'admin' ? 'admin' : 'user', password: '', isActive: user.isActive, permissions: user.permissions ?? [] };
    setEditing(user); setForm(next); setBaseline(snapshot(next)); setError(''); setOpen(true);
  }
  function applyPermissions(next: string[]) { setForm({ ...form, permissions: [...new Set(next)] }); }
  function togglePermission(permission: string, checked: boolean) {
    let next = checked ? [...form.permissions, permission] : form.permissions.filter((item) => item !== permission);
    // Export requires report data access; keep the dependency explicit in the UI.
    if (permission === 'reports.export' && checked) next = [...next, 'reports.view'];
    if (permission === 'reports.view' && !checked) next = next.filter((item) => item !== 'reports.export');
    applyPermissions(next);
  }
  function setGroup(groupIds: string[], selected: boolean) {
    applyPermissions(selected ? [...form.permissions, ...groupIds] : form.permissions.filter((item) => !groupIds.includes(item)));
  }
  function requestClose() {
    if (save.isPending) return;
    if (dirty) setDiscardOpen(true);
    else { setOpen(false); setError(''); }
  }
  function submit() {
    setError('');
    if (editing && ((editing.role === 'admin' && form.role !== 'admin') || (editing.isActive && !form.isActive))) {
      setConfirmSave(true);
      return;
    }
    save.mutate();
  }

  const columns: Column<UserRow>[] = [
    { key: 'user', header: 'User', render: (row) => <div><p className="font-medium text-ink">{row.fullName || row.username}</p><p className="text-xs text-slate-500">{row.username}</p></div> },
    { key: 'role', header: 'Role', render: (row) => <StatusBadge status="active" label={row.role === 'admin' ? 'Administrator' : 'User'} /> },
    { key: 'permissions', header: 'Permissions', render: (row) => row.role === 'admin' ? <span className="text-xs text-slate-500">All administrative access</span> : <span className="text-xs text-slate-500">{row.permissions?.length ?? 0} assigned</span> },
    { key: 'active', header: 'Status', render: (row) => <StatusBadge status={row.isActive ? 'active' : 'disabled'} /> },
    { key: 'last', header: 'Last login', render: (row) => row.lastLoginAt ? formatDateTime(row.lastLoginAt) : 'Never' },
    { key: 'actions', header: '', align: 'right', render: (row) => (
      <div className="flex justify-end gap-2"><Button variant="secondary" className="px-2.5 py-1.5 text-xs" onClick={() => startEdit(row)}>Edit</Button>
        <Button variant="secondary" className="px-2.5 py-1.5 text-xs" onClick={() => { setResetting(row); setNewPassword(''); setResetError(''); }}>Reset password</Button></div>
    ) }
  ];

  return (
    <div className="space-y-5">
      <PageHeader title="Users and roles" description="Administrators manage accounts and assign granular permissions to Users. New Users receive no access until permissions are assigned."
        actions={<Button onClick={startCreate}><Plus size={16} />New user</Button>} />
      <Toolbar><div className="min-w-60 flex-1"><Input label="Search" value={search} onChange={(event) => { setSearch(event.target.value); setPage(1); }} placeholder="Username or full name" /></div></Toolbar>
      <DataTable columns={columns} rows={users.data?.items ?? []} rowKey={(row) => row.id} loading={users.isLoading} minWidth={900}
        error={users.isError ? getErrorMessage(users.error) : null} onRetry={() => void users.refetch()}
        empty={<Card className="p-10 text-center text-sm text-slate-500">No users. Create one to delegate access.</Card>} />
      {users.data && <Pagination page={page} pageSize={20} total={users.data.total} onPage={setPage} />}

      <Modal open={open} onClose={requestClose} title={editing ? `Edit ${editing.username}` : 'New user'} wide>
        <form className="space-y-4" onSubmit={(event) => { event.preventDefault(); submit(); }}>
          {!editing && <Input label="Username" required minLength={3} maxLength={50} autoComplete="off" value={form.username} onChange={(event) => setForm({ ...form, username: event.target.value })} />}
          <Input label="Full name" required maxLength={100} autoComplete="off" value={form.fullName} onChange={(event) => setForm({ ...form, fullName: event.target.value })} />
          <Select label="Role" value={form.role} onChange={(event) => setForm({ ...form, role: event.target.value as UserForm['role'] })}>
            <option value="user">User — assigned permissions only</option>
            <option value="admin">Administrator — full administrative access</option>
          </Select>
          {form.role === 'admin' ? (
            <div className="flex items-start gap-2 rounded-xl border border-line bg-mist p-3 text-xs text-slate-600">
              <ShieldCheck size={15} className="mt-0.5 shrink-0 text-accent" />
              <p>Administrators receive full access to administrative and operational modules, including user management, settings, audit, and licensing. Owner credentials, signing keys and unrestricted license generation are not granted by this role.</p>
            </div>
          ) : (
            <div className="space-y-3 rounded-xl border border-line p-3">
              <div className="flex flex-wrap items-center justify-between gap-2">
                <div>
                  <p className="text-sm font-semibold text-ink">Permissions</p>
                  <p className="text-xs text-slate-500">{form.permissions.length} of {PERMISSION_GROUPS.reduce((count, group) => count + group.permissions.length, 0)} permissions selected. Access is deny-by-default.</p>
                </div>
              </div>
              {PERMISSION_GROUPS.map((group) => {
                const groupIds = group.permissions.map((permission) => permission.id);
                const selected = groupIds.filter((id) => form.permissions.includes(id)).length;
                return <section key={group.id} className="rounded-lg border border-line p-3">
                  <div className="flex flex-wrap items-center justify-between gap-2 border-b border-line pb-2">
                    <h3 className="text-sm font-semibold text-ink">{group.label} <span className="font-normal text-slate-500">({selected}/{groupIds.length})</span></h3>
                    <div className="flex gap-1">
                      <Button type="button" variant="ghost" className="px-2 py-1 text-xs" onClick={() => setGroup(groupIds, true)}>Select all</Button>
                      <Button type="button" variant="ghost" className="px-2 py-1 text-xs" onClick={() => setGroup(groupIds, false)}>Clear</Button>
                    </div>
                  </div>
                  <div className="mt-2 grid gap-2 sm:grid-cols-2">
                    {group.permissions.map((permission) => <div key={permission.id}>
                      <Checkbox label={permission.label} checked={form.permissions.includes(permission.id)} onChange={(checked) => togglePermission(permission.id, checked)} />
                      <p className="ml-6 text-xs text-slate-500">{permission.description}</p>
                    </div>)}
                  </div>
                </section>;
              })}
              {form.permissions.length > 0 && <div className="rounded-lg bg-mist p-3">
                <p className="text-xs font-semibold text-slate-700">Permission summary</p>
                <div className="mt-1 flex flex-wrap gap-1.5">
                  {form.permissions.map((permission) => <span key={permission} className="rounded-full bg-white px-2 py-0.5 text-[10px] font-medium text-slate-600 ring-1 ring-inset ring-line">{permissionLabel(permission)}</span>)}
                </div>
              </div>}
              {form.permissions.length === 0 && <p className="rounded-lg bg-mist p-3 text-xs text-slate-600">This User will be able to sign in but cannot open any module until an administrator assigns permissions.</p>}
            </div>
          )}
          {!editing && <Input label="Initial password" type="password" required minLength={12} value={form.password} onChange={(event) => setForm({ ...form, password: event.target.value })}
            hint="At least 12 characters with upper, lower, number and symbol." />}
          {editing && <Checkbox label="Account is active" checked={form.isActive} onChange={(value) => setForm({ ...form, isActive: value })} />}
          {error && <p role="alert" className="text-sm text-rose-700">{error}</p>}
          <div className="flex justify-end gap-2"><Button type="button" variant="secondary" onClick={requestClose} disabled={save.isPending}>Cancel</Button>
            <Button type="submit" loading={save.isPending} disabled={!form.fullName.trim() || (!editing && (form.username.trim().length < 3 || form.password.length < 12))}>{editing ? 'Save changes' : 'Create user'}</Button></div>
        </form>
      </Modal>

      <ConfirmDialog open={discardOpen} title="Discard unsaved changes" requireReason={false} tone="primary" confirmLabel="Discard changes"
        description="Close this form and lose the changes you have made?"
        onCancel={() => setDiscardOpen(false)} onConfirm={() => { setDiscardOpen(false); setOpen(false); setError(''); }} />

      <ConfirmDialog open={confirmSave} title="Confirm account change" requireReason={false} tone="danger" confirmLabel="Apply change"
        description={`This change will update ${editing?.username ?? 'the account'}${editing?.isActive && !form.isActive ? ' and deactivate it' : ''}${editing?.role === 'admin' && form.role !== 'admin' ? ' and remove administrator access' : ''}. Existing sessions may be revoked.`}
        busy={save.isPending} onCancel={() => setConfirmSave(false)} onConfirm={() => { setConfirmSave(false); save.mutate(); }} />

      <Modal open={Boolean(resetting)} onClose={() => { setResetting(null); setResetError(''); }} title="Reset password">
        <form className="space-y-4" onSubmit={(event) => { event.preventDefault(); setResetError(''); reset.mutate(); }}>
          <p className="text-sm text-slate-600">Set a new password for {resetting?.username}. Existing sessions are revoked by this operation.</p>
          <Input label="New password" type="password" required minLength={12} value={newPassword} onChange={(event) => setNewPassword(event.target.value)}
            hint="At least 12 characters with upper, lower, number and symbol." />
          {resetError && <p role="alert" className="text-sm text-rose-700">{resetError}</p>}
          <div className="flex justify-end gap-2"><Button type="button" variant="secondary" onClick={() => { setResetting(null); setResetError(''); }}>Cancel</Button>
            <Button type="submit" loading={reset.isPending} disabled={newPassword.length < 12}>Reset password</Button></div>
        </form>
      </Modal>
    </div>
  );
}
