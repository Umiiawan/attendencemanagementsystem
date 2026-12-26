import type { AttendanceDashboardDay } from '../lib/types';
import { trendSegments } from "./dashboardMetrics";
import { EmptyState } from '../components/ui/primitives';

export function AttendanceTrend({ days }: { days: AttendanceDashboardDay[] }) {
  if (!days.some(day => day.total > 0)) return <EmptyState title="No calculated attendance" description="Select a different date or wait for the attendance engine to process records." />;
  const width = 640, height = 200, left = 40, right = 14, top = 15, bottom = 26;
  const maximum = Math.max(4, Math.ceil(Math.max(...days.map(day => Math.max(day.total, day.late))) / 4) * 4);
  const x = (index: number) => left + (width - left - right) * index / Math.max(1, days.length - 1);
  const y = (value: number) => top + (height - top - bottom) * (1 - value / maximum);
  const series = [
    { key: 'present' as const, label: 'Present (includes late)', color: 'var(--chart-present)' },
    { key: 'absent' as const, label: 'Absent', color: 'var(--chart-absent)' },
    { key: 'late' as const, label: 'Late (overlapping)', color: 'var(--chart-late)' },
  ];
  return <div className="p-4">
    <div className="flex flex-wrap gap-x-4 gap-y-2 pb-3 text-xs text-slate-500">
      {series.map(s => <span key={s.key} className="flex items-center gap-1.5"><i className="h-2.5 w-2.5 rounded-full" style={{background:s.color}} />{s.label}</span>)}
    </div>
    <svg viewBox={`0 0 ${width} ${height}`} className="chart-enter w-full" role="img" aria-label="Daily present, absent and late counts; late overlaps present. Exact values are in the data table below.">
      {[0,1,2,3,4].map(i => { const value=maximum*i/4; return <g key={i}><line x1={left} x2={width-right} y1={y(value)} y2={y(value)} stroke="var(--chart-grid)" strokeDasharray="4 4"/><text x={left-7} y={y(value)+4} textAnchor="end" fontSize="11" fill="var(--chart-text)">{value}</text></g>; })}
      {series.map(s => <g key={s.key}>
        {trendSegments(days,s.key).map(segment => <line key={segment.date} x1={x(segment.start)} y1={y(segment.from)} x2={x(segment.end)} y2={y(segment.to)} stroke={s.color} strokeWidth="2.5" strokeLinecap="round" />)}
        {days.map((day,i) => day.total > 0 && <circle key={day.date} cx={x(i)} cy={y(day[s.key])} r="3.5" fill={s.color} stroke="var(--surface)" strokeWidth="1.5"><title>{day.date}: {day[s.key]} {s.label}</title></circle>)}
      </g>)}
      {days.map((day,i) => (days.length <= 7 || i % 3 === 0 || i === days.length-1) && <text key={day.date} x={x(i)} y={height-6} fontSize="11" textAnchor="middle" fill="var(--chart-text)">{day.date.slice(5)}</text>)}
    </svg>
    <details className="mt-2 text-xs text-slate-500"><summary className="cursor-pointer font-medium">View daily figures</summary>
      <div className="overflow-x-auto"><table className="mt-2 w-full text-left"><thead><tr>{['Date','Present','Absent','Late'].map(label => <th key={label} scope="col" className="p-1">{label}</th>)}</tr></thead><tbody>{days.map(day => <tr key={day.date} className="border-t border-line"><th scope="row" className="p-1 font-normal">{day.date}</th>{series.map(s => <td key={s.key} className="p-1 tabular-nums">{day.total ? day[s.key] : '—'}</td>)}</tr>)}</tbody></table></div>
    </details>
  </div>;
}

export function DeviceDonut({ total, online, offline, remaining }: { total: number; online: number; offline: number; remaining: number }) {
  if (total === 0) return <EmptyState title="No registered devices" />;
  const parts = [{ label: 'Online', value: online, color: 'var(--chart-present)' }, { label: 'Needs attention', value: offline, color: 'var(--chart-absent)' }, { label: 'Other / disabled', value: remaining, color: 'var(--chart-neutral)' }];
  const first = online / total * 100, second = (online + offline) / total * 100;
  return <div className="flex flex-wrap items-center justify-center gap-6 p-5">
    <div role="img" aria-label={parts.map(p => `${p.value} ${p.label}`).join(', ')} className="chart-enter grid h-32 w-32 shrink-0 place-items-center rounded-full" style={{background: `conic-gradient(var(--chart-present) 0 ${first}%, var(--chart-absent) ${first}% ${second}%, var(--chart-neutral) ${second}% 100%)`}}>
      <div className="grid h-[98px] w-[98px] place-content-center rounded-full bg-white text-center"><strong className="text-[27px] leading-tight text-ink tabular-nums">{total}</strong><span className="text-xs text-slate-500">Devices</span></div>
    </div>
    <dl className="min-w-[130px] flex-1 space-y-2">{parts.map(p => <div key={p.label} className="flex items-center justify-between gap-3 text-xs"><dt className="flex items-center gap-2 text-slate-600"><i className="h-2.5 w-2.5 rounded-full" style={{background:p.color}}/>{p.label}</dt><dd className="font-semibold tabular-nums text-ink">{p.value}</dd></div>)}</dl>
  </div>;
}
