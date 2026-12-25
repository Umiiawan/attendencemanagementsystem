import type { ButtonHTMLAttributes, ReactNode } from 'react';
import { LoaderCircle } from 'lucide-react';
interface Props extends ButtonHTMLAttributes<HTMLButtonElement> { variant?: 'primary'|'secondary'|'ghost'|'danger'; loading?: boolean; children: ReactNode }
export function Button({ variant='primary', loading=false, disabled, className='', children, ...props }: Props) {
 const styles={primary:'bg-accent text-white hover:bg-blue-700 shadow-sm',secondary:'bg-white text-slate-700 border border-line hover:bg-slate-50',ghost:'text-slate-600 hover:bg-slate-100',danger:'bg-rose-600 text-white hover:bg-rose-700'};
 return <button {...props} disabled={disabled||loading} className={`ui-button inline-flex items-center justify-center gap-2 rounded-lg px-4 py-2.5 text-sm font-semibold transition disabled:cursor-not-allowed disabled:opacity-50 ${styles[variant]} ${className}`}>{loading&&<LoaderCircle size={16} className="animate-spin"/>}{children}</button>;
}
