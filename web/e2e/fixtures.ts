import { expect, Page, test as base } from '@playwright/test';

export const TARGET = process.env['E2E_TARGET'] === 'api' ? 'api' : 'demo';

/** Monday 21 Dec 2026, 10:30 — the same pinned clinic day the shared rule vectors use (API: Clinic:FixedNow). */
export const NOW = '2026-12-21T10:30';

/** Every test fails if the page logs a console error or throws. Google Fonts is stubbed so runs don't depend on the network. */
export const test = base.extend<{ errors: string[] }>({
  errors: async ({ page }, use) => {
    const errors: string[] = [];
    page.on('console', (m) => {
      // Against the real API the browser itself logs every 4xx response; an expected 400 (validation) is not an app error.
      if (m.type() === 'error' && !(TARGET === 'api' && /^Failed to load resource: .* 400 \(Bad Request\)$/.test(m.text()))) errors.push(m.text());
    });
    page.on('pageerror', (e) => errors.push(e.message));
    await page.route(/fonts\.(googleapis|gstatic)\.com/, (r) => r.fulfill({ status: 200, contentType: 'text/css', body: '' }));
    await use(errors);
    expect(errors, 'console errors').toEqual([]);
  }
});
export { expect };

export async function signIn(page: Page, role: 'front-desk' | 'doctor' | 'admin', theme?: 'light' | 'dark'): Promise<void> {
  if (theme) await page.addInitScript((t) => localStorage.setItem('clinic-fullstack:theme', t), theme);
  await page.goto(`?now=${NOW}#/login`);
  await page.locator(`#login-${role}`).click();
  await expect(page.locator('#today-title')).toHaveText('Monday, December 21, 2026');
}
