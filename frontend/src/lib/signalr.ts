import { create } from 'zustand';
import { HubConnection, HubConnectionBuilder, LogLevel } from '@microsoft/signalr';
import { useAuthStore } from './auth';

const base = import.meta.env.VITE_WS_BASE_URL ?? '';

export function createHubConnection(path: '/ws/attendance' | '/ws/doors' | '/ws/devices'): HubConnection {
  return new HubConnectionBuilder().withUrl(`${base}${path}`, { accessTokenFactory: () => useAuthStore.getState().token ?? '' }).withAutomaticReconnect().configureLogging(import.meta.env.DEV ? LogLevel.Warning : LogLevel.Error).build();
}

interface SignalRState {
  connection: HubConnection | null;
  isConnected: boolean;
  isConnecting: boolean;
  connectionError: string | null;
  start: () => Promise<void>;
  stop: () => Promise<void>;
  subscribeToDevice: (deviceId: string) => Promise<void>;
  unsubscribeFromDevice: (deviceId: string) => Promise<void>;
  subscribeToDiscovery: () => Promise<void>;
  unsubscribeFromDiscovery: () => Promise<void>;
  subscribeToNotifications: () => Promise<void>;
  unsubscribeFromNotifications: () => Promise<void>;
}

export const useSignalRStore = create<SignalRState>((set, get) => ({
  connection: null,
  isConnected: false,
  isConnecting: false,
  connectionError: null,

  start: async () => {
    const { connection, isConnected, isConnecting } = get();
    if (isConnected || isConnecting || connection) return;

    set({ isConnecting: true, connectionError: null });

    try {
      const newConnection = new HubConnectionBuilder()
        .withUrl(`${base}/ws/devices`, {
          accessTokenFactory: () => useAuthStore.getState().token ?? ''
        })
        .withAutomaticReconnect([0, 2000, 10000, 30000])
        .configureLogging(import.meta.env.DEV ? LogLevel.Information : LogLevel.Error)
        .build();

      newConnection.onreconnecting(() => {
        set({ isConnected: false, connectionError: 'Reconnecting...' });
      });

      newConnection.onreconnected(() => {
        set({ isConnected: true, connectionError: null });
      });

      newConnection.onclose((_) => {
        set({ isConnected: false, connectionError: 'Connection closed' });
      });

      await newConnection.start();
      set({ connection: newConnection, isConnected: true, isConnecting: false });
    } catch (err) {
      set({
        isConnecting: false,
        connectionError: err instanceof Error ? err.message : 'Failed to connect'
      });
    }
  },

  stop: async () => {
    const { connection } = get();
    if (connection) {
      await connection.stop();
      set({ connection: null, isConnected: false, isConnecting: false });
    }
  },

  subscribeToDevice: async (deviceId: string) => {
    const { connection } = get();
    if (connection?.state === 'Connected') {
      await connection.invoke('SubscribeToDevice', deviceId);
    }
  },

  unsubscribeFromDevice: async (deviceId: string) => {
    const { connection } = get();
    if (connection?.state === 'Connected') {
      await connection.invoke('UnsubscribeFromDevice', deviceId);
    }
  },

  subscribeToDiscovery: async () => {
    const { connection } = get();
    if (connection?.state === 'Connected') {
      await connection.invoke('SubscribeToDiscovery');
    }
  },

  unsubscribeFromDiscovery: async () => {
    const { connection } = get();
    if (connection?.state === 'Connected') {
      await connection.invoke('UnsubscribeFromDiscovery');
    }
  },

  subscribeToNotifications: async () => {
    const { connection } = get();
    if (connection?.state === 'Connected') {
      await connection.invoke('SubscribeToNotifications');
    }
  },

  unsubscribeFromNotifications: async () => {
    const { connection } = get();
    if (connection?.state === 'Connected') {
      await connection.invoke('UnsubscribeFromNotifications');
    }
  },
}));
