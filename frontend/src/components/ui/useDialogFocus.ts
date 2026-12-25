import { useEffect, useRef } from 'react';

const stack: HTMLElement[] = [];
const selector = 'a[href],button:not([disabled]),input:not([disabled]):not([type=hidden]),select:not([disabled]),textarea:not([disabled]),[tabindex]:not([tabindex="-1"])';

export function useDialogFocus<T extends HTMLElement>(open: boolean, onClose: () => void) {
  const panel = useRef<T>(null);
  const close = useRef(onClose);
  close.current = onClose;
  useEffect(() => {
    const element = panel.current;
    if (!open || !element) return;
    const previous = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    stack.push(element);
    const focusables = () => Array.from(element.querySelectorAll<HTMLElement>(selector)).filter(node => node.getClientRects().length > 0 && node.tabIndex >= 0);
    const frame = requestAnimationFrame(() => { if (stack[stack.length - 1] === element) (focusables()[0] ?? element).focus(); });
    function key(event: KeyboardEvent) {
      if (stack[stack.length - 1] !== element) return;
      if (event.key === 'Escape') { event.preventDefault(); event.stopImmediatePropagation(); close.current(); }
      if (event.key !== 'Tab') return;
      const items = focusables();
      const first = items[0], last = items[items.length - 1];
      if (!first) { event.preventDefault(); element!.focus(); return; }
      if (!element!.contains(document.activeElement) || (event.shiftKey && document.activeElement === first) || (!event.shiftKey && document.activeElement === last)) {
        event.preventDefault(); (event.shiftKey ? last : first).focus();
      }
    }
    document.addEventListener('keydown', key);
    return () => {
      cancelAnimationFrame(frame);
      document.removeEventListener('keydown', key);
      const index = stack.indexOf(element);
      if (index >= 0) stack.splice(index, 1);
      if (previous?.isConnected && (stack.length === 0 || stack[stack.length - 1]?.contains(previous))) previous.focus();
    };
  }, [open]);
  return panel;
}
