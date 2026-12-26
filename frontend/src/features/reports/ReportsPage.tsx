import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { CalendarRange, Printer } from 'lucide-react';
import { Card } from '../../components/ui/Card';
import { Button } from '../../components/ui/Button';
import { BrandLogo } from '../../components/ui/Branding';
import { Input } from '../../components/ui/Input';
import { Select } from '../../components/ui/forms';
import { PageHeader } from '../../components/ui/PageHeader';
import { ReportViewer } from './components/ReportViewer';
import { api } from '../../lib/api';
import { branding } from '../../lib/branding';
import { useAuthStore } from '../../lib/auth';
import { userHasPermission } from '../../lib/permissions';
import { localDate, monthStart } from '../../lib/format';
import type { Department, Page } from '../../lib/types';
import type { EmployeeDto } from '../employees/types';

export function ReportsPage() {
  const user = useAuthStore((state) => state.user);
  const canDepartments = userHasPermission(user, 'departments.view');
  const canEmployees = userHasPermission(user, 'employees.view');
  const today = localDate();
  const [from,setFrom] = useState(today);
  const [to,setTo] = useState(today);
  const [dept,setDept] = useState('');
  const [employeeId,setEmployeeId] = useState('');
  const valid = Boolean(from && to && from <= to);
  const departments = useQuery({ queryKey:['report-departments'], enabled: canDepartments, queryFn:async()=> (await api.get<Page<Department>>('/departments',{params:{page:1,pageSize:100}})).data });
  const employees = useQuery({ queryKey:['report-employees',dept], enabled: canEmployees, queryFn:async()=> (await api.get<Page<EmployeeDto>>('/employees',{params:{page:1,pageSize:100,dept:dept||undefined}})).data });
  return <div className="space-y-5">
    <PageHeader title="Reports" description="Attendance summaries, access activity and authenticated exports."
      actions={<Button type="button" variant="secondary" onClick={()=>window.print()}><Printer size={16}/>Print open previews</Button>} />
    <div className="report-letterhead flex flex-wrap items-center justify-between gap-4 rounded-xl border border-line bg-white p-4">
      <div className="flex items-center gap-3">
        <BrandLogo size={44} decorative />
        <div>
          <p className="text-sm font-semibold text-ink">{branding.productName}</p>
          <p className="text-[10px] font-semibold uppercase tracking-[.16em] text-slate-500">{branding.clientBrand}</p>
        </div>
      </div>
      <div className="text-xs text-slate-500 sm:text-right">
        <p>Report period: <span className="font-medium text-ink">{from}</span> to <span className="font-medium text-ink">{to}</span></p>
        <p>Generated locally {new Date().toLocaleString()}</p>
      </div>
    </div>
    <Card className="p-4">
      <div className="mb-4 flex flex-wrap items-center gap-2">
        <span className="mr-2 text-sm font-semibold text-ink">Report period</span>
        <Button type="button" variant="secondary" className="px-3 py-1.5 text-xs" onClick={()=>{setFrom(today);setTo(today)}}>Today</Button>
        <Button type="button" variant="secondary" className="px-3 py-1.5 text-xs" onClick={()=>{setFrom(monthStart());setTo(today)}}>This month</Button>
      </div>
      <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
        <Input label="From" type="date" value={from} onChange={e=>setFrom(e.target.value)} leading={<CalendarRange size={16}/>}/>
        <Input label="To" type="date" value={to} onChange={e=>setTo(e.target.value)}/>
        {canDepartments && <Select label="Department" value={dept} onChange={e=>{setDept(e.target.value);setEmployeeId('')}}>
          <option value="">All departments</option>{dept && !departments.data?.items.some(d=>d.id===dept) && <option value={dept}>{dept}</option>}{departments.data?.items.map(d=><option key={d.id} value={d.id}>{d.name}</option>)}
        </Select>}
        {canEmployees && <Select label="Employee" value={employeeId} onChange={e=>setEmployeeId(e.target.value)}>
          <option value="">All employees</option>{employeeId && !employees.data?.items.some(e=>e.id===employeeId) && <option value={employeeId}>{employeeId}</option>}{employees.data?.items.map(e=><option key={e.id} value={e.id}>{e.fullName} · {e.empCode}</option>)}
        </Select>}
      </div>
      <details className="mt-3 text-xs text-slate-500"><summary className="cursor-pointer">Advanced ID filters</summary><div className="mt-3 grid gap-3 sm:grid-cols-2">
        <Input label="Department ID (advanced)" value={dept} onChange={e=>{setDept(e.target.value);setEmployeeId('')}}/>
        <Input label="Employee ID (advanced)" value={employeeId} onChange={e=>setEmployeeId(e.target.value)}/>
      </div></details>
      {!valid && <p role="alert" className="mt-3 text-sm text-rose-700">Choose a valid date range.</p>}
    </Card>
    {valid?<ReportViewer key={`${from}:${to}:${dept}:${employeeId}`} filters={{from,to,dept:dept||undefined,employeeId:employeeId||undefined}}/>:<p className="text-sm text-slate-500">Reports are available when the date range is valid.</p>}
  </div>;
}
