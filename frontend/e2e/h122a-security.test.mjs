import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
const read = (file) => readFile(new URL('../' + file, import.meta.url), 'utf8');
test('manual logout revokes server session before local clearing', async () => {
  const api = await read('src/lib/api.ts');
  assert.match(api, /export async function signOut\(/);
  assert.match(api, /await api\.post\('\/auth\/logout'/);
  assert.match(api, /finally\s*\{\s*useAuthStore\.getState\(\)\.logout\(\)/);
  for (const file of ['src/components/Layout/TopBar.tsx', 'src/pages/RenewalPage.tsx', 'src/pages/UnauthorizedPage.tsx']) {
    const source = await read(file);
    assert.match(source, /await revokeSession\(\)/);
  }
});
