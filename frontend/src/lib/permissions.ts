export const ROLES = ['admin', 'hr', 'guard'] as const;
export type Role = (typeof ROLES)[number];
export const isAdmin = (role?: string | null) => role?.toLowerCase() === 'admin';
export const canManageWorkforce = (role?: string | null) => ['admin', 'hr'].includes(role?.toLowerCase() ?? '');
export const canOperateDoors = (role?: string | null) => ['admin', 'guard'].includes(role?.toLowerCase() ?? '');
