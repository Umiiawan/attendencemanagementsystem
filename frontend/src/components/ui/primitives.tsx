import type { ReactNode } from 'react';
import { AlertTriangle, Inbox, LoaderCircle } from 'lucide-react';
import { Button } from './Button';

export function Skeleton({ rows = 5 }: { rows?: number }) {
  return (
    <div className="space-y-2 p-2" aria-hidden="true">
      {Array.from({ length: rows }, (_, index) => (
        <div key={index} className="ui-skeleton h-10 animate-pulse rounded-lg" />
      ))}
    </div>
  );
}

export function EmptyState({ title, description, action }: { title: string; description?: string; action?: ReactNode }) {
  return (
    <div className="grid place-items-center py-10 px-5 text-center">
      <div>
        <Inbox className="mx-auto text-slate-400" size={28} />
        <p className="mt-3 font-medium text-slate-700">{title}</p>
        {description && <p className="mt-1 max-w-md text-sm text-slate-500">{description}</p>}
        {action && <div className="mt-4 flex justify-center">{action}</div>}
      </div>
    </div>
  );
}

export function ErrorState({ message, onRetry }: { message: string; onRetry?: () => void }) {
  return (
    <div role="alert" className="flex flex-wrap items-center justify-between gap-3 rounded-xl border border-rose-200 bg-rose-50 p-4 text-sm text-rose-800">
      <span className="flex items-center gap-2"><AlertTriangle size={16} />{message}</span>
      {onRetry && <Button variant="secondary" className="px-3 py-1.5 text-xs" onClick={onRetry}>Retry</Button>}
    </div>
  );
}

export function Tooltip({ text, children, className = '' }: { text: string; children: ReactNode; className?: string }) {
  return (
    <span className={`group relative inline-flex ${className}`}>
      {children}
      <span role="tooltip" className="ui-tooltip pointer-events-none absolute left-1/2 top-full z-30 mt-1.5 hidden w-max max-w-64 -translate-x-1/2 rounded-lg px-2.5 py-1.5 text-xs font-normal shadow-lg group-hover:block group-focus-within:block">
        {text}
      </span>
    </span>
  );
}

export function SectionTitle({ title, action }: { title: string; action?: ReactNode }) {
  return (
    <div className="flex flex-wrap items-center justify-between gap-3 border-b border-line px-4 py-3">
      <h2 className="text-[15px] font-semibold text-ink">{title}</h2>
      {action}
    </div>
  );
}

export function Spinner({ label = 'Loading' }: { label?: string }) {
  return <span role="status" className="inline-flex items-center gap-2 text-sm text-slate-500"><LoaderCircle size={15} className="animate-spin text-[color:var(--loading-indicator)]" />{label}…</span>;
}
