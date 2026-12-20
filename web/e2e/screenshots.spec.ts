// Screenshot pass for README and visual review: `SHOTS=1 npx playwright test screenshots`.
// Writes ../shots/<width>-<theme>-<view>.png. Skipped in normal runs.
import { Page } from '@playwright/test';
import { expect, signIn, test } from './fixtures';

const OUT = '../shots';
test.skip(!process.env['SHOTS'], 'set SHOTS=1 to capture screenshots');

for (const width of [1440, 1240, 375]) {
  for (const theme of ['light', 'dark'] as const) {
    test(`${width} ${theme}`, async ({ page, errors }) => {
      void errors;
      test.setTimeout(120_000);
      await page.setViewportSize({ width, height: width > 1300 ? 900 : width > 600 ? 860 : 812 });
      const shot = async (name: string, p: Page = page) => { await p.waitForTimeout(350); await p.screenshot({ path: `${OUT}/${width}-${theme}-${name}.png` }); };
      await page.addInitScript((t) => localStorage.setItem('clinic-fullstack:theme', t), theme);
      await page.goto(`?now=2026-12-21T10:30#/login`);
      await expect(page.locator('#login-front-desk')).toBeVisible();
      await shot('login');
      await signIn(page, 'front-desk', theme);
      await shot('today');
      // Booking dialog with a server-side overlap error.
      await page.locator('#new-booking').click();
      await page.locator('#bk-client-filter').fill('chen');
      await page.locator('#bk-client').selectOption({ index: 0 });
      await page.locator('#bk-service').selectOption('s1');
      await page.locator('#bk-doctor').selectOption('d1');
      await page.locator('#bk-date').fill('2026-12-21');
      await page.locator('#bk-time').selectOption({ index: 1 });
      await page.locator('#bk-save').click();
      await expect(page.locator('#bk-errors')).toBeVisible();
      await shot('booking-error');
      await page.keyboard.press('Escape');
      if (width > 600) {
        await page.locator('.appt.st-confirmed:not(.d15) button.pill').first().click();
        await expect(page.getByRole('menu')).toBeVisible();
        await shot('status-menu');
        await page.keyboard.press('Escape');
      }
      await page.locator('#nav-clients').click();
      await page.locator('#client-search').fill('ortiz');
      await page.locator('#client-1').click();
      await expect(page.locator('#client-name')).toHaveText('Jane Ortiz');
      await shot('client');
      await page.locator('#nav-reminders').click();
      await expect(page.locator('.rem-list li').first()).toBeVisible();
      await shot('reminders');
      await page.locator('#nav-stats').click();
      await expect(page.locator('#kpi-revenue')).toBeVisible();
      await shot('stats');
      await page.locator('#sign-out').click();
      await page.locator('#login-admin').click();
      await page.locator('#nav-audit').click();
      await expect(page.locator('.audit-row').first()).toBeVisible();
      await shot('audit');
      await page.locator('#sign-out').click();
      await page.locator('#login-doctor').click();
      await expect(page.locator('#today-title')).toBeVisible();
      await page.waitForTimeout(400);
      await shot('doctor');
    });
  }
}
