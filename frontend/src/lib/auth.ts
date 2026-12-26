import { create } from 'zustand';
import { createJSONStorage, persist } from 'zustand/middleware';
import { userHasAnyPermission, userHasPermission } from './permissions';

export interface AuthUser { id: string; username: string; role: 'admin' | 'user' | string; fullName?: string | null; permissions?: string[] }
interface AuthState { token: string | null; expiresAt: string | null; user: AuthUser | null; login: (token: string, expiresAt: string, user: AuthUser) => void; logout: () => void; hasRole: (...roles: string[]) => boolean; hasPermission: (permission: string) => boolean; hasAnyPermission: (...permissions: string[]) => boolean }
export const useAuthStore = create<AuthState>()(persist((set, get) => ({
  token: null, expiresAt: null, user: null,
  login: (token, expiresAt, user) => set({ token, expiresAt, user }),
  logout: () => set({ token: null, expiresAt: null, user: null }),
  hasRole: (...roles) => !!get().user && roles.includes(get().user!.role.toLowerCase()),
  hasPermission: (permission) => userHasPermission(get().user, permission),
  hasAnyPermission: (...permissions) => userHasAnyPermission(get().user, permissions),
}), { name: 'attendance.auth', storage: createJSONStorage(() => localStorage), partialize: (state) => ({ token: state.token, expiresAt: state.expiresAt, user: state.user }) }));
