import type { ButtonHTMLAttributes, ReactNode } from 'react';
import { LoaderCircle } from 'lucide-react';
interface Props extends ButtonHTMLAttributes<HTMLButtonElement> { variant?: 'primary'|'secondary'|'ghost'|'danger'; loading?: boolean; children: ReactNode }
export function Button({ variant='primary', loading=false, disabled, className='', children, ...props }: Props) {
 const styles={primary:'ui-button-primary shadow-sm',secondary:'ui-button-secondary',ghost:'ui-button-ghost',danger:'ui-button-danger'};
 return <button {...props} disabled={disabled||loading} className={`ui-button inline-flex items-center justify-center gap-2 rounded-lg px-4 py-2.5 text-sm font-semibold transition disabled:cursor-not-allowed ${styles[variant]} ${className}`}>{loading&&<LoaderCircle size={16} className="animate-spin"/>}{children}</button>;
}
