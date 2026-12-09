import type { ReactNode } from 'react';
import { Card } from './Card';

export function Kpi({ label, value, hint, icon, tone = 'blue', loading }: {
  label: string; value: ReactNode; hint?: string; icon?: ReactNode; loading?: boolean;
  tone?: 'blue' | 'green' | 'amber' | 'red' | 'violet' | 'slate';
}) {
  const tones = {
    blue: 'bg-blue-50 text-blue-600', green: 'bg-emerald-50 text-emerald-600',
    amber: 'bg-amber-50 text-amber-600', red: 'bg-rose-50 text-rose-600', violet: 'bg-violet-50 text-violet-600', slate: 'bg-slate-100 text-slate-600'
  } as const;
  return (
    <Card className="p-4 sm:p-5">
      <div className="flex items-start justify-between gap-3">
        <div className="min-w-0">
          <p className="truncate text-xs font-medium uppercase tracking-wide text-slate-500">{label}</p>
          {loading ? <div className="mt-3 h-8 w-20 animate-pulse rounded bg-slate-100" />
            : <p className="mt-2 text-2xl font-semibold tracking-tight text-ink">{value}</p>}
          {hint && <p className="mt-1 text-xs text-slate-400">{hint}</p>}
        </div>
        {icon && <span className={`grid h-10 w-10 shrink-0 place-items-center rounded-xl ${tones[tone]}`}>{icon}</span>}
      </div>
    </Card>
  );
}
