import { useId, type ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { useDialogFocus } from './useDialogFocus';
import { X } from 'lucide-react';
export function Modal({open,onClose,title,children,wide=false}:{open:boolean;onClose:()=>void;title:string;children:ReactNode;wide?:boolean}){
 const titleId = useId();
 const panel = useDialogFocus<HTMLElement>(open,onClose);
 if(!open)return null;return createPortal(<div className="fixed inset-0 z-50 flex items-center justify-center bg-slate-950/40 p-4" onMouseDown={e=>{if(e.target===e.currentTarget)onClose()}}><section ref={panel} tabIndex={-1} role="dialog" aria-modal="true" aria-labelledby={titleId} className={`dialog-enter max-h-[90dvh] w-full overflow-y-auto rounded-2xl bg-white shadow-2xl ${wide?'max-w-3xl':'max-w-xl'}`}><header className="sticky top-0 z-10 flex items-center justify-between border-b border-line bg-white px-4 py-4 sm:px-6"><h2 id={titleId} className="text-lg font-semibold text-ink">{title}</h2><button aria-label="Close dialog" onClick={onClose} className="rounded-lg p-2 text-slate-500 hover:bg-slate-100"><X size={18}/></button></header><div className="p-4 sm:p-6">{children}</div></section></div>, document.body);
}
