import { useMemo, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Search } from 'lucide-react';
import { api } from '../../lib/api';
import { Input } from './Input';
import { StatusBadge } from './StatusBadge';
import { EmptyState, Spinner } from './primitives';
import type { Page } from '../../lib/types';
import type { EmployeeDto } from '../../features/employees/types';

export interface PickedEmployee { id: string; empCode: string; fullName: string; departmentName: string | null; accessLevelName: string | null; status: string }

/** Searchable employee selector backed by the authenticated employee API. */
export function EmployeePicker({ multiple = false, selected, onSelect, excludeIds = [], label = 'Employee' }: {
  multiple?: boolean;
  selected: string[];
  onSelect: (ids: string[]) => void;
  excludeIds?: string[];
  label?: string;
}) {
  const [search, setSearch] = useState('');
  const query = useQuery({
    queryKey: ['employee-picker', search],
    queryFn: async () => (await api.get<Page<EmployeeDto>>('/employees', { params: { page: 1, pageSize: 20, search: search || undefined, status: 'active' } })).data
  });
  const items = useMemo(() => (query.data?.items ?? []).filter((employee) => !excludeIds.includes(employee.id)), [query.data, excludeIds]);
  const toggle = (id: string) => multiple
    ? onSelect(selected.includes(id) ? selected.filter((value) => value !== id) : [...selected, id])
    : onSelect([id]);

  return (
    <div className="space-y-3">
      <Input label={`Search ${label.toLowerCase()}`} value={search} onChange={(event) => setSearch(event.target.value)}
        placeholder="Name, employee code, department" leading={<Search size={15} />} />
      {selected.length > 0 && (
        <div className="flex flex-wrap gap-1.5">
          {selected.map((id) => {
            const employee = query.data?.items.find((item) => item.id === id);
            return <button type="button" key={id} onClick={() => toggle(id)}
              className="rounded-full bg-blue-50 px-2.5 py-1 text-xs font-medium text-blue-700 hover:bg-blue-100">
              {employee ? `${employee.fullName} · ${employee.empCode}` : id.slice(0, 8)} ✕
            </button>;
          })}
        </div>
      )}
      <div className="max-h-72 overflow-y-auto rounded-xl border border-line">
        {query.isLoading ? <div className="p-4"><Spinner label="Loading employees" /></div>
          : query.isError ? <p role="alert" className="p-4 text-sm text-rose-700">Employees could not be loaded.</p>
          : items.length === 0 ? <EmptyState title="No matching employees" description="Adjust the search or create the employee first." />
          : <ul className="divide-y divide-line">
            {items.map((employee) => {
              const isSelected = selected.includes(employee.id);
              return <li key={employee.id}>
                <button type="button" onClick={() => toggle(employee.id)} aria-pressed={isSelected}
                  className={`flex w-full items-center justify-between gap-3 px-3 py-2.5 text-left text-sm ${isSelected ? 'bg-blue-50' : 'hover:bg-slate-50'}`}>
                  <span className="min-w-0">
                    <span className="block truncate font-medium text-ink">{employee.fullName}</span>
                    <span className="block text-xs text-slate-500">
                      {employee.empCode} · {employee.departmentName ?? 'No department'} · {employee.accessLevelName ?? 'No access level'}
                    </span>
                  </span>
                  <span className="flex shrink-0 items-center gap-2"><StatusBadge status={employee.status} />
                    <span className={`h-4 w-4 rounded border ${isSelected ? 'border-accent bg-accent' : 'border-slate-300'}`} aria-hidden="true" /></span>
                </button>
              </li>;
            })}
          </ul>}
      </div>
    </div>
  );
}
