import { chromium } from 'playwright-core';
import { ADMIN_PASSWORD } from './test-env.mjs';
const BASE = 'http://127.0.0.1:5084';
const suffix = Date.now().toString().slice(-6);
const browser = await chromium.launch({ channel: 'chrome', headless: true });
const page = await (await browser.newContext({ viewport: { width: 1440, height: 900 } })).newPage();
page.on('pageerror', (e) => console.log('PAGEERROR', String(e).slice(0, 160)));
await page.goto(`${BASE}/login`, { waitUntil: 'domcontentloaded' });
await page.getByRole('textbox').first().fill('e2e-admin');
await page.locator('input[type="password"]').fill(ADMIN_PASSWORD);
await page.getByRole('button', { name: /sign in/i }).click();
await page.waitForURL(`${BASE}/`);
await page.goto(`${BASE}/employees`, { waitUntil: 'domcontentloaded' });
await page.waitForSelector('h1:has-text("Employees")');
const code = `DBG-${suffix}`;
await page.getByRole('button', { name: /add employee/i }).click();
const dlg = page.getByRole('dialog');
await dlg.getByLabel(/employee code/i).fill(code);
await dlg.getByLabel(/full name/i).fill(`Debug ${suffix}`);
await dlg.getByRole('button', { name: /create employee/i }).click();
await page.waitForSelector(`text=Debug ${suffix}`, { timeout: 20000 });
console.log('created row visible');
await page.screenshot({ path: 'C:/tmp-none.png' }).catch(() => {});
const dialogs = await page.getByRole('dialog').count();
console.log('open dialogs after create:', dialogs);
if (dialogs > 0) await page.keyboard.press('Escape');
const editButtons = page.getByRole('button', { name: 'Edit' });
console.log('edit count:', await editButtons.count());
for (let i = 0; i < Math.min(3, await editButtons.count()); i++) {
  const b = editButtons.nth(i);
  const box = await b.boundingBox();
  console.log(`edit[${i}] visible=${await b.isVisible()} enabled=${await b.isEnabled()} box=${JSON.stringify(box)}`);
}
const row = page.getByRole('row').filter({ hasText: `Debug ${suffix}` });
console.log('row edit count:', await row.getByRole('button', { name: 'Edit' }).count());
try {
  await row.getByRole('button', { name: 'Edit' }).click({ timeout: 5000 });
  console.log('row edit clicked OK');
  await page.waitForSelector('dialog', { timeout: 5000 }).catch(() => {});
  console.log('dialog open after edit:', await page.getByRole('dialog').count());
} catch (error) {
  console.log('row edit click failed:', String(error).slice(0, 200));
  await page.screenshot({ path: '../docs/screenshots/debug-edit-failure.png' });
}
await browser.close();
