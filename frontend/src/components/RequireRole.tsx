import type { ReactNode } from 'react';
import { Navigate } from 'react-router-dom';
import { useAuthStore } from '../lib/auth';

export function RequireRole({ roles, children }: { roles: string[]; children: ReactNode }) {
  const user = useAuthStore((state) => state.user);
  const token = useAuthStore((state) => state.token);
  if (!token) return <Navigate to="/login" replace />;
  if (!user || !roles.includes(user.role.toLowerCase())) return <Navigate to="/" replace />;
  return <>{children}</>;
}
