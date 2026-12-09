import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { api, getErrorMessage } from '../../lib/api';
import { PageHeader } from '../../components/ui/PageHeader';
import { Select } from '../../components/ui/forms';
import { Card } from '../../components/ui/Card';
import { ErrorState } from '../../components/ui/primitives';
import { DataTable, type Column } from '../../components/ui/DataTable';
import { StatusBadge } from '../../components/ui/StatusBadge';
import { formatDate } from '../../lib/format';
import type { EmployeeOverride, Page } from '../../lib/types';
import type { EmployeeDto } from '../employees/types';

export function OverridesPage() {
  const [employeeId, setEmployeeId] = useState('');
  const employees = useQuery({ queryKey: ['overrides', 'employees'], queryFn: async () => (await api.get<Page<EmployeeDto>>('/employees', { params: { page: 1, pageSize: 100, status: 'active' } })).data });
  const overrides = useQuery({
    queryKey: ['overrides', employeeId], enabled: Boolean(employeeId),
    queryFn: async () => (await api.get<EmployeeOverride[]>(`/employees/${employeeId}/overrides`)).data
  });
  const columns: Column<EmployeeOverride>[] = [
    { key: 'door', header: 'Door', render: (row) => row.doorName ?? '—' },
    { key: 'effect', header: 'Effect', render: (row) => <StatusBadge status={row.allowed ? 'granted' : 'denied'} label={row.allowed ? 'Allow' : 'Deny'} /> },
    { key: 'from', header: 'Valid from', render: (row) => row.validFrom ? formatDate(row.validFrom) : 'No start' },
    { key: 'to', header: 'Valid until', render: (row) => row.validTo ? formatDate(row.validTo) : 'No expiry' },
    { key: 'reason', header: 'Reason', render: (row) => <span className="text-slate-500">{row.reason ?? '—'}</span> },
    { key: 'active', header: 'State', render: (row) => <StatusBadge status={row.isActive ? 'active' : 'disabled'} label={row.isActive ? 'Active' : 'Expired'} /> }
  ];
  return (
    <div className="space-y-5">
      <PageHeader title="Employee access overrides" description="Temporary allow/deny rules for a specific employee and door. Overrides are evaluated before the access level and never modify hardware by themselves." />
      <Card className="p-4">
        <Select label="Employee" value={employeeId} onChange={(event) => setEmployeeId(event.target.value)} className="max-w-md">
          <option value="">Select an employee</option>{(employees.data?.items ?? []).map((employee) => <option key={employee.id} value={employee.id}>{employee.fullName} · {employee.empCode}</option>)}
        </Select>
        {employees.isError && <p className="mt-2 text-sm text-rose-700">{getErrorMessage(employees.error)}</p>}
      </Card>
      {!employeeId ? <Card className="p-10 text-center text-sm text-slate-500">Choose an employee to review and manage overrides.</Card>
        : overrides.isError ? <ErrorState message={getErrorMessage(overrides.error)} onRetry={() => void overrides.refetch()} />
        : <DataTable columns={columns} rows={overrides.data ?? []} rowKey={(row) => row.id} loading={overrides.isLoading}
          empty={<Card className="p-10 text-center text-sm text-slate-500">No overrides. Add one from the employee profile.</Card>} />}
      <p className="text-xs text-slate-500">Add or remove overrides from the employee profile drawer (Employees → Details → Access overrides), where validation and audit are handled by the same endpoint.</p>
    </div>
  );
}
