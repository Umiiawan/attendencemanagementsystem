import axios from 'axios';
import { useAuthStore } from './auth';

export const api = axios.create({ baseURL: import.meta.env.VITE_API_BASE_URL ?? '/api/v1', headers: { 'Content-Type': 'application/json' } });
api.interceptors.request.use((config) => {
  const token = useAuthStore.getState().token;
  if (token) config.headers.Authorization = `Bearer ${token}`;
  return config;
});
api.interceptors.response.use((response) => response, (error: unknown) => {
  if (axios.isAxiosError(error) && error.response?.status === 401) {
    useAuthStore.getState().logout();
    window.dispatchEvent(new CustomEvent('attendance:unauthorized'));
  }
  if (axios.isAxiosError(error) && error.response?.status === 402) {
    window.dispatchEvent(new CustomEvent('attendance:license-restricted'));
  }
  return Promise.reject(error);
});
export function getErrorMessage(error: unknown): string {
  if (axios.isAxiosError<{ detail?: string; title?: string; error?: string; message?: string }>(error)) {
    const data = error.response?.data;
    return data?.detail ?? data?.title ?? (typeof data?.message === 'string' ? data.message : typeof data?.error === 'string' ? data.error : error.message);
  }
  return error instanceof Error ? error.message : 'An unexpected error occurred.';
}


// Server revokes all existing sessions for the account using TokenVersion.
// Keep local sign-out available if offline, but do not claim remote revocation succeeded.
export async function signOut(): Promise<void> {
  const token = useAuthStore.getState().token;
  try {
    if (token) await api.post('/auth/logout', undefined, { timeout: 5000 });
  } catch (error) {
    if (!axios.isAxiosError(error) || error.response?.status !== 401)
      window.alert('Signed out locally. Server session revocation could not be confirmed.');
  } finally {
    useAuthStore.getState().logout();
  }
}
