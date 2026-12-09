import { create } from 'zustand';
import { createJSONStorage, persist } from 'zustand/middleware';

export interface AuthUser { id: string; username: string; role: 'admin' | 'hr' | 'guard' | string; fullName?: string | null }
interface AuthState { token: string | null; expiresAt: string | null; user: AuthUser | null; login: (token: string, expiresAt: string, user: AuthUser) => void; logout: () => void; hasRole: (...roles: string[]) => boolean }
export const useAuthStore = create<AuthState>()(persist((set, get) => ({
  token: null, expiresAt: null, user: null,
  login: (token, expiresAt, user) => set({ token, expiresAt, user }),
  logout: () => set({ token: null, expiresAt: null, user: null }),
  hasRole: (...roles) => !!get().user && roles.includes(get().user!.role.toLowerCase()),
}), { name: 'attendance.auth', storage: createJSONStorage(() => localStorage), partialize: (state) => ({ token: state.token, expiresAt: state.expiresAt, user: state.user }) }));
