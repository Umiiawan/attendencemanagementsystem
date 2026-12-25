import type { HTMLAttributes, ReactNode } from 'react';
export function Card({children,className='',...props}:HTMLAttributes<HTMLDivElement>&{children:ReactNode}){return <div {...props} className={`surface-card min-w-0 rounded-xl border border-line bg-white shadow-panel ${className}`}>{children}</div>}
