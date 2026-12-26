import type { ReactNode } from 'react';
import { Navigate } from 'react-router-dom';
import { useAuthStore } from '../lib/auth';
import { isAdminRole, userHasAllPermissions, userHasAnyPermission } from '../lib/permissions';

export function RequireAccess({ adminOnly = false, anyOf, allOf, children }: {
  adminOnly?: boolean; anyOf?: string[]; allOf?: string[]; children: ReactNode;
}) {
  const user = useAuthStore((state) => state.user);
  const token = useAuthStore((state) => state.token);
  if (!token || !user) return <Navigate to="/login" replace />;
  const allowed = adminOnly
    ? isAdminRole(user.role)
    : anyOf ? userHasAnyPermission(user, anyOf) : allOf ? userHasAllPermissions(user, allOf) : true;
  return allowed ? <>{children}</> : <Navigate to="/unauthorized" replace />;
}
