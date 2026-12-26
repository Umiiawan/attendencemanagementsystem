import { useId, type InputHTMLAttributes, type ReactNode } from 'react';
interface Props extends InputHTMLAttributes<HTMLInputElement>{label:string;error?:string;hint?:string;leading?:ReactNode}
export function Input({label,error,hint,leading,...props}:Props){
  const generated = useId();
  const id = props.id ?? generated;
  return <div className="block space-y-1.5">
    <label htmlFor={id} className="text-sm font-medium text-slate-700">{label}</label>
    <span className="relative block">{leading&&<span className="absolute left-3 top-1/2 -translate-y-1/2 text-slate-400">{leading}</span>}<input {...props} id={id} aria-invalid={error ? true : undefined} className={`ui-input w-full rounded-lg border px-3.5 py-2.5 text-sm ${leading?'pl-10':''}`}/></span>
    {error&&<span role="alert" className="block text-xs text-rose-600">{error}</span>}
    {hint&&!error&&<span className="block text-xs text-slate-500">{hint}</span>}
  </div>;
}
