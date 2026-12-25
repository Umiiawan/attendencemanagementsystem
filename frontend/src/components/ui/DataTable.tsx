import type { ReactNode } from 'react';
import { Card } from './Card';
import { Button } from './Button';
import { EmptyState, ErrorState, Skeleton } from './primitives';

export interface Column<T> { key: string; header: string; render: (row: T) => ReactNode; className?: string; align?: 'left' | 'right' }

export function DataTable<T>({ columns, rows, rowKey, loading, error, onRetry, empty, minWidth = 760 }: {
  columns: Column<T>[]; rows: T[]; rowKey: (row: T) => string; loading?: boolean; error?: string | null;
  onRetry?: () => void; empty?: ReactNode; minWidth?: number;
}) {
  if (error) return <Card className="p-4"><ErrorState message={error} onRetry={onRetry} /></Card>;
  if (loading) return <Card><Skeleton rows={6} /></Card>;
  if (rows.length === 0) return <Card>{empty ?? <EmptyState title="Nothing to show" description="No records match the current filters." />}</Card>;
  return (
    <Card className="overflow-hidden">
      <div className="table-scroll overflow-x-auto" tabIndex={0} role="region" aria-label="Scrollable data table">
        <table className="w-full text-left text-sm" style={{ minWidth }}>
          <thead>
            <tr className="border-b border-line bg-slate-50/70 text-xs tracking-wide text-slate-500">
              {columns.map((column) => (
                <th key={column.key} scope="col" className={`px-4 py-2.5 font-semibold ${column.align === 'right' ? 'text-right' : ''} ${column.className ?? ''}`}>{column.header}</th>
              ))}
            </tr>
          </thead>
          <tbody className="divide-y divide-line">
            {rows.map((row) => (
              <tr key={rowKey(row)} className="align-middle hover:bg-slate-50/60">
                {columns.map((column) => (
                  <td key={column.key} className={`px-4 py-3 ${column.align === 'right' ? 'text-right' : ''} ${column.className ?? ''}`}>{column.render(row)}</td>
                ))}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </Card>
  );
}

export function Pagination({ page, pageSize, total, onPage }: { page: number; pageSize: number; total: number; onPage: (page: number) => void }) {
  const pages = Math.max(1, Math.ceil(total / pageSize));
  return (
    <div className="flex flex-wrap items-center justify-between gap-3 text-sm text-slate-500">
      <span>{total} {total === 1 ? 'record' : 'records'}</span>
      <div className="flex items-center gap-2">
        <Button variant="secondary" className="px-3 py-1.5 text-xs" disabled={page <= 1} onClick={() => onPage(page - 1)}>Previous</Button>
        <span aria-live="polite">Page {page} of {pages}</span>
        <Button variant="secondary" className="px-3 py-1.5 text-xs" disabled={page >= pages} onClick={() => onPage(page + 1)}>Next</Button>
      </div>
    </div>
  );
}

export function Toolbar({ children }: { children: ReactNode }) {
  return <div className="filter-toolbar flex flex-wrap items-end gap-3 rounded-xl border border-line bg-white p-3 shadow-panel">{children}</div>;
}
