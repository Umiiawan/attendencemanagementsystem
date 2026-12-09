import { useEffect, useState } from 'react';

export interface HealthState { state: 'checking' | 'online' | 'offline'; checkedAt: string | null }

export function useHealth(intervalMs = 30_000): HealthState {
  const [health, setHealth] = useState<HealthState>({ state: 'checking', checkedAt: null });
  useEffect(() => {
    let active = true;
    async function check() {
      try {
        const response = await fetch('/health', { headers: { Accept: 'text/plain' } });
        const text = await response.text();
        if (!active) return;
        setHealth({ state: response.ok && /healthy/i.test(text) ? 'online' : 'offline', checkedAt: new Date().toISOString() });
      } catch {
        if (active) setHealth({ state: 'offline', checkedAt: new Date().toISOString() });
      }
    }
    void check();
    const timer = window.setInterval(() => void check(), intervalMs);
    return () => { active = false; window.clearInterval(timer); };
  }, [intervalMs]);
  return health;
}
