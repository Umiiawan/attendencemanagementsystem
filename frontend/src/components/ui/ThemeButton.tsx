import { Moon, Sun } from 'lucide-react';
import { useTheme } from '../../lib/theme';
export function ThemeButton() {
  const { theme, toggle } = useTheme();
  return <button type="button" onClick={toggle} aria-label={theme === 'dark' ? 'Switch to light theme' : 'Switch to dark theme'} className="rounded-lg border border-line bg-white p-2 text-slate-600 hover:bg-mist">{theme === 'dark' ? <Sun size={18} /> : <Moon size={18} />}</button>;
}
