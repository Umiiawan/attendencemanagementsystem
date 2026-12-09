import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Plus } from 'lucide-react';
import { api, getErrorMessage } from '../../lib/api';
import { useToast } from '../../components/ui/Toast';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import { Input } from '../../components/ui/Input';
import { Modal } from '../../components/ui/Modal';
import { PageHeader } from '../../components/ui/PageHeader';
import { Checkbox, Select } from '../../components/ui/forms';
import { StatusBadge } from '../../components/ui/StatusBadge';
import { DataTable, Pagination, Toolbar, type Column } from '../../components/ui/DataTable';
import { formatDateTime } from '../../lib/format';
import type { Page, UserRow } from '../../lib/types';

export function UsersPage() {
  const toast = useToast();
  const queryClient = useQueryClient();
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const [open, setOpen] = useState(false);
  const [editing, setEditing] = useState<UserRow | null>(null);
  const [form, setForm] = useState({ username: '', fullName: '', role: 'guard', password: '', isActive: true });
  const [error, setError] = useState('');
  const [resetting, setResetting] = useState<UserRow | null>(null);
  const [newPassword, setNewPassword] = useState('');

  const users = useQuery({ queryKey: ['users', page, search], queryFn: async () => (await api.get<Page<UserRow>>('/users', { params: { page, pageSize: 20, search: search || undefined } })).data });
  const save = useMutation({
    mutationFn: async () => editing
      ? api.put(`/users/${editing.id}`, { fullName: form.fullName.trim(), role: form.role, isActive: form.isActive })
      : api.post('/users', { username: form.username.trim(), fullName: form.fullName.trim(), role: form.role, password: form.password }),
    onSuccess: () => { toast(editing ? 'User updated' : 'User created'); setOpen(false); void queryClient.invalidateQueries({ queryKey: ['users'] }); },
    onError: (mutationError) => setError(getErrorMessage(mutationError))
  });
  const reset = useMutation({
    mutationFn: async () => api.post(`/users/${resetting?.id}/reset-password`, { newPassword }),
    onSuccess: () => { toast('Password reset'); setResetting(null); setNewPassword(''); },
    onError: (mutationError) => setError(getErrorMessage(mutationError))
  });

  function startCreate() { setEditing(null); setForm({ username: '', fullName: '', role: 'guard', password: '', isActive: true }); setError(''); setOpen(true); }
  function startEdit(user: UserRow) { setEditing(user); setForm({ username: user.username, fullName: user.fullName, role: user.role, password: '', isActive: user.isActive }); setError(''); setOpen(true); }

  const columns: Column<UserRow>[] = [
    { key: 'user', header: 'User', render: (row) => <div><p className="font-medium text-ink">{row.fullName || row.username}</p><p className="text-xs text-slate-500">{row.username}</p></div> },
    { key: 'role', header: 'Role', render: (row) => <StatusBadge status="active" label={row.role.toUpperCase()} /> },
    { key: 'active', header: 'Status', render: (row) => <StatusBadge status={row.isActive ? 'active' : 'disabled'} /> },
    { key: 'last', header: 'Last login', render: (row) => row.lastLoginAt ? formatDateTime(row.lastLoginAt) : 'Never' },
    { key: 'actions', header: '', align: 'right', render: (row) => (
      <div className="flex justify-end gap-2"><Button variant="secondary" className="px-2.5 py-1.5 text-xs" onClick={() => startEdit(row)}>Edit</Button>
        <Button variant="secondary" className="px-2.5 py-1.5 text-xs" onClick={() => { setResetting(row); setNewPassword(''); setError(''); }}>Reset password</Button></div>
    ) }
  ];

  return (
    <div className="space-y-5">
      <PageHeader title="Users and roles" description="Administrators manage accounts. The last active administrator cannot be demoted or deactivated."
        actions={<Button onClick={startCreate}><Plus size={16} />New user</Button>} />
      <Toolbar><div className="min-w-60 flex-1"><Input label="Search" value={search} onChange={(event) => { setSearch(event.target.value); setPage(1); }} placeholder="Username or full name" /></div></Toolbar>
      <DataTable columns={columns} rows={users.data?.items ?? []} rowKey={(row) => row.id} loading={users.isLoading}
        error={users.isError ? getErrorMessage(users.error) : null} onRetry={() => void users.refetch()}
        empty={<Card className="p-10 text-center text-sm text-slate-500">No users. Create one to delegate access.</Card>} />
      {users.data && <Pagination page={page} pageSize={20} total={users.data.total} onPage={setPage} />}

      <Modal open={open} onClose={() => setOpen(false)} title={editing ? `Edit ${editing.username}` : 'New user'}>
        <form className="space-y-4" onSubmit={(event) => { event.preventDefault(); setError(''); save.mutate(); }}>
          {!editing && <Input label="Username" required minLength={3} maxLength={50} value={form.username} onChange={(event) => setForm({ ...form, username: event.target.value })} />}
          <Input label="Full name" required maxLength={100} value={form.fullName} onChange={(event) => setForm({ ...form, fullName: event.target.value })} />
          <Select label="Role" value={form.role} onChange={(event) => setForm({ ...form, role: event.target.value })}>
            <option value="guard">Guard — doors and live monitoring</option><option value="hr">HR — workforce and attendance</option><option value="admin">Administrator — full access</option>
          </Select>
          {!editing && <Input label="Initial password" type="password" required minLength={12} value={form.password} onChange={(event) => setForm({ ...form, password: event.target.value })}
            hint="At least 12 characters with upper, lower, number and symbol." />}
          {editing && <Checkbox label="Account is active" checked={form.isActive} onChange={(value) => setForm({ ...form, isActive: value })} />}
          {error && <p role="alert" className="text-sm text-rose-700">{error}</p>}
          <div className="flex justify-end gap-2"><Button type="button" variant="secondary" onClick={() => setOpen(false)}>Cancel</Button>
            <Button type="submit" loading={save.isPending} disabled={!form.fullName.trim() || (!editing && (form.username.trim().length < 3 || form.password.length < 12))}>{editing ? 'Save changes' : 'Create user'}</Button></div>
        </form>
      </Modal>

      <Modal open={Boolean(resetting)} onClose={() => setResetting(null)} title="Reset password">
        <form className="space-y-4" onSubmit={(event) => { event.preventDefault(); setError(''); reset.mutate(); }}>
          <p className="text-sm text-slate-600">Set a new password for {resetting?.username}. Existing sessions are not revoked by this operation.</p>
          <Input label="New password" type="password" required minLength={12} value={newPassword} onChange={(event) => setNewPassword(event.target.value)}
            hint="At least 12 characters with upper, lower, number and symbol." />
          {error && <p role="alert" className="text-sm text-rose-700">{error}</p>}
          <div className="flex justify-end gap-2"><Button type="button" variant="secondary" onClick={() => setResetting(null)}>Cancel</Button>
            <Button type="submit" loading={reset.isPending} disabled={newPassword.length < 12}>Reset password</Button></div>
        </form>
      </Modal>
    </div>
  );
}
