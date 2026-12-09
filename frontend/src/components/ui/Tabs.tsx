export interface TabItem { id: string; label: string; badge?: number | string }

export function Tabs({ items, active, onChange }: { items: TabItem[]; active: string; onChange: (id: string) => void }) {
  return (
    <div role="tablist" aria-label="Sections" className="flex gap-1 overflow-x-auto border-b border-line">
      {items.map((item) => (
        <button key={item.id} role="tab" aria-selected={active === item.id} onClick={() => onChange(item.id)}
          className={`whitespace-nowrap border-b-2 px-3 py-2.5 text-sm font-medium transition ${active === item.id ? 'border-accent text-accent' : 'border-transparent text-slate-500 hover:border-slate-200 hover:text-slate-700'}`}>
          {item.label}
          {item.badge !== undefined && <span className="ml-1.5 rounded-full bg-slate-100 px-1.5 py-0.5 text-[10px] text-slate-600">{item.badge}</span>}
        </button>
      ))}
    </div>
  );
}
