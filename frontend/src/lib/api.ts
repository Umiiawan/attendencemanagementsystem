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
  if (axios.isAxiosError<{ detail?: string; title?: string; error?: string }>(error)) return error.response?.data?.detail ?? error.response?.data?.title ?? (typeof error.response?.data?.error === 'string' ? error.response.data.error : error.message);
  return error instanceof Error ? error.message : 'An unexpected error occurred.';
}
