// Browser-test credentials are supplied through the environment and are never committed.
// Set E2E_ADMIN_PASSWORD before running the suites that sign in to pre-seeded test users.
export const ADMIN_USER = process.env.E2E_ADMIN_USER ?? 'e2e-admin';
export const ADMIN_PASSWORD = process.env.E2E_ADMIN_PASSWORD ?? '';

if (!ADMIN_PASSWORD) {
  throw new Error('E2E_ADMIN_PASSWORD must be set before running this browser suite. It is intentionally not stored in the repository.');
}
