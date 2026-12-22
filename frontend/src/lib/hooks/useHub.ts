import { useEffect, useRef, useState } from 'react';
import type { HubConnection } from '@microsoft/signalr';
import { createHubConnection } from '../signalr';

export type HubState = 'connecting' | 'connected' | 'reconnecting' | 'disconnected';

export function useHub<T>(path: '/ws/attendance' | '/ws/doors' | '/ws/devices', handlers: Record<string, (payload: T) => void>, onReconnected?: () => void) {
  const [state, setState] = useState<HubState>('connecting');
  const handlerRef = useRef(handlers);
  handlerRef.current = handlers;
  useEffect(() => {
    const connection: HubConnection = createHubConnection(path);
    let closed = false;
    for (const name of Object.keys(handlerRef.current)) {
      connection.on(name, (payload: T) => { if (!closed) handlerRef.current[name]?.(payload); });
    }
    connection.onreconnecting(() => setState('reconnecting'));
    connection.onreconnected(() => { setState('connected'); onReconnected?.(); });
    connection.onclose(() => setState('disconnected'));
    void connection.start().then(() => setState('connected')).catch(() => setState('disconnected'));
    return () => { closed = true; void connection.stop(); };
  }, [path]);
  return state;
}
