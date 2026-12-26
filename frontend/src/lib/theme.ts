import { useEffect, useState } from 'react';

export type Theme = 'light' | 'dark';
const key = 'attendance.theme';
export function initialTheme(): Theme {
  try {
    const saved = localStorage.getItem(key);
    if (saved === 'light' || saved === 'dark') return saved;
  } catch { /* storage may be unavailable */ }
  return window.matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light';
}
export function applyTheme(theme: Theme) {
  document.documentElement.dataset.theme = theme;
  document.querySelector('meta[name="theme-color"]')?.setAttribute('content', theme === 'dark' ? '#101010' : '#F4F4F5');
}
export function useTheme() {
  const [theme, setTheme] = useState<Theme>(initialTheme);
  useEffect(() => {
    applyTheme(theme);
    try { localStorage.setItem(key, theme); } catch { /* theme still works for this session */ }
  }, [theme]);
  return { theme, toggle: () => setTheme(current => current === 'dark' ? 'light' : 'dark') };
}
