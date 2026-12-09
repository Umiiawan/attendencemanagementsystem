import { HubConnection, HubConnectionBuilder, LogLevel } from '@microsoft/signalr';
import { useAuthStore } from './auth';
const base = import.meta.env.VITE_WS_BASE_URL ?? '';
export function createHubConnection(path: '/ws/attendance' | '/ws/doors' | '/ws/devices'): HubConnection {
  return new HubConnectionBuilder().withUrl(`${base}${path}`, { accessTokenFactory: () => useAuthStore.getState().token ?? '' }).withAutomaticReconnect().configureLogging(import.meta.env.DEV ? LogLevel.Warning : LogLevel.Error).build();
}
