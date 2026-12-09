import type { Config } from 'tailwindcss';
export default { content: ['./index.html', './src/**/*.{ts,tsx}'], theme: { extend: { colors: { ink: '#101a2c', mist: '#f4f6fa', line: '#e6eaf0', accent: '#3467eb' }, boxShadow: { panel: '0 12px 38px rgba(20, 32, 58, .06)' } } }, plugins: [] } satisfies Config;
