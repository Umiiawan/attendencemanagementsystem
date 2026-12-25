import type { ReactNode, SelectHTMLAttributes, TextareaHTMLAttributes } from 'react';

export function Field({ label, children, hint, error, required }: { label: string; children: ReactNode; hint?: string; error?: string; required?: boolean }) {
  return (
    <label className="block space-y-1.5">
      <span className="text-sm font-medium text-slate-700">{label}{required && <span className="text-rose-600"> *</span>}</span>
      {children}
      {error ? <span role="alert" className="block text-xs text-rose-600">{error}</span>
        : hint ? <span className="block text-xs text-slate-500">{hint}</span> : null}
    </label>
  );
}

export function Select({ label, children, hint, error, className = '', ...props }: SelectHTMLAttributes<HTMLSelectElement> & { label: string; hint?: string; error?: string }) {
  return (
    <Field label={label} hint={hint} error={error}>
      <select {...props} aria-invalid={error ? true : undefined} className={`w-full rounded-lg border border-line bg-white px-3 py-2.5 text-sm text-ink focus:border-accent focus:outline-none focus:ring-4 focus:ring-blue-100 ${className}`}>
        {children}
      </select>
    </Field>
  );
}

export function Textarea({ label, hint, error, className = '', ...props }: TextareaHTMLAttributes<HTMLTextAreaElement> & { label: string; hint?: string; error?: string }) {
  return (
    <Field label={label} hint={hint} error={error}>
      <textarea {...props} aria-invalid={error ? true : undefined} className={`w-full rounded-lg border border-line bg-white px-3.5 py-2.5 text-sm text-ink focus:border-accent focus:outline-none focus:ring-4 focus:ring-blue-100 ${className}`} />
    </Field>
  );
}

export function Checkbox({ label, checked, onChange, disabled }: { label: string; checked: boolean; onChange: (checked: boolean) => void; disabled?: boolean }) {
  return (
    <label className={`flex items-center gap-2 text-sm ${disabled ? 'text-slate-400' : 'text-slate-700'}`}>
      <input type="checkbox" checked={checked} disabled={disabled} onChange={(event) => onChange(event.target.checked)}
        className="h-4 w-4 rounded border-slate-300 text-accent focus:ring-2 focus:ring-blue-200" />
      {label}
    </label>
  );
}

export function FormGrid({ children, columns = 2 }: { children: ReactNode; columns?: 1 | 2 | 3 }) {
  const map = { 1: '', 2: 'sm:grid-cols-2', 3: 'sm:grid-cols-3' } as const;
  return <div className={`grid gap-4 ${map[columns]}`}>{children}</div>;
}

export function Switch({ checked, onChange, label, disabled }: { checked: boolean; onChange: (value: boolean) => void; label: string; disabled?: boolean }) {
  return (
    <button type="button" role="switch" aria-checked={checked} disabled={disabled} onClick={() => onChange(!checked)}
      className={`inline-flex items-center gap-2 rounded-full border px-3 py-1.5 text-xs font-semibold transition ${checked ? 'border-emerald-200 bg-emerald-50 text-emerald-700' : 'border-line bg-white text-slate-500'} ${disabled ? 'opacity-50' : ''}`}>
      <span className={`h-2 w-2 rounded-full ${checked ? 'bg-emerald-500' : 'bg-slate-300'}`} />
      {label}
    </button>
  );
}
