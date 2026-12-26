import type { Config } from 'tailwindcss';
export default { content: ['./index.html', './src/**/*.{ts,tsx}'], theme: { extend: { colors: { ink: '#141414', mist: '#F4F4F5', line: '#E4E4E7', accent: '#E30613' }, boxShadow: { panel: '0 1px 2px rgba(20,20,20,.06), 0 12px 32px -24px rgba(20,20,20,.18)' } } }, plugins: [] } satisfies Config;
