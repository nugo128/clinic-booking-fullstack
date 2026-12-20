import { expect, signIn, TARGET, test } from './fixtures';

test.describe('smoke', () => {
  test('front desk: book → overlap error → cancel → undo → reminder', async ({ page, errors }) => {
    void errors;
    const requests: string[] = [];
    page.on('request', (r) => { if (new URL(r.url()).pathname.includes('/api/')) requests.push(r.url()); });
    await signIn(page, 'front-desk');
    await expect(page.locator('.appt').first()).toBeVisible();
    await expect(page.locator('#now-label')).toContainText('10:30');

    // Book tomorrow 10:00 with Dr. Lindqvist for Jane Ortiz.
    await page.locator('#day-next').click();
    await expect(page.locator('#today-title')).toHaveText('Tuesday, December 22, 2026');
    await page.locator('#new-booking').click();
    const dlg = page.locator('#booking-dialog');
    await expect(dlg).toBeVisible();
    await page.locator('#bk-client-filter').fill('ortiz');
    await expect(page.locator('#bk-client option')).toHaveCount(1);
    await page.locator('#bk-client').selectOption({ index: 0 });
    await page.locator('#bk-service').selectOption('s6');
    await page.locator('#bk-doctor').selectOption('d3');
    await page.locator('#bk-time').selectOption('10:00');
    await page.locator('#bk-save').click();
    await expect(page.locator('.toast')).toContainText('Booked Jane Ortiz · Tue, Dec 22, 10:00 AM');
    await expect(dlg).toBeHidden();
    const block = page.locator('.appt', { hasText: 'Jane Ortiz' }).filter({ hasText: '10:00' });
    await expect(block).toBeVisible();

    // Same slot again: the server rejects it with the exact rule message, shown inline and in the summary.
    await page.locator('#new-booking').click();
    await page.locator('#bk-mode-new').check();
    await page.locator('#bk-first').fill('Mark');
    await page.locator('#bk-last').fill('Twain');
    await page.locator('#bk-phone').fill('(415) 555-0199');
    await page.locator('#bk-service').selectOption('s6');
    await page.locator('#bk-doctor').selectOption('d3');
    await page.locator('#bk-time').selectOption('10:00');
    await page.locator('#bk-save').click();
    await expect(page.locator('#bk-time-error')).toHaveText('Dr. Hannah Lindqvist is already booked 10:00–10:30 AM with Jane Ortiz.');
    await expect(page.locator('#bk-errors')).toContainText('Fix 1 field to save');
    await expect(page.locator('#bk-time')).toBeFocused();
    await page.keyboard.press('Escape');
    await expect(dlg).toBeHidden();

    // Its reminder is queued (scheduled for now, since 24 h before is already past).
    await page.locator('#nav-reminders').click();
    const rem = page.locator('.rem-list li', { hasText: 'Jane Ortiz' }).filter({ hasText: 'Tue, Dec 22 · 10:00 AM' });
    await expect(rem).toBeVisible();
    await expect(rem.locator('.pill')).toContainText('Pending');

    // Cancel from the status menu, then Undo from the toast.
    await page.locator('#nav-today').click();
    await page.locator('#day-next').click();
    await block.locator('button.pill').click();
    await expect(page.getByRole('menu')).toBeVisible();
    await page.getByRole('menuitem', { name: 'Cancel appointment' }).click();
    await expect(page.locator('.toast')).toContainText('Appointment cancelled · Jane Ortiz');
    await expect(block).toHaveCount(0);
    await expect(page.locator('#cancelled-summary')).toContainText('Cancelled');
    await page.locator('.toast').getByRole('button', { name: 'Undo' }).click();
    await expect(page.locator('.toast')).toContainText('Appointment restored · Jane Ortiz');
    await expect(block).toBeVisible();

    // Send the reminder now; the fake SMS provider delivers it.
    await page.locator('#nav-reminders').click();
    await rem.getByRole('button', { name: /Send reminder now to Jane Ortiz/ }).click();
    await expect(page.locator('.toast')).toContainText('Reminder sent to Jane Ortiz');
    await page.locator('#rem-tab-sent').click();
    await expect(page.locator('.rem-list li', { hasText: 'Tue, Dec 22 · 10:00 AM' }).first()).toContainText('Sent');

    if (TARGET === 'demo') expect(requests, 'demo mode never calls a server').toEqual([]);
    else expect(requests.length, 'api mode talks to the server').toBeGreaterThan(0);
  });

  test('doctor sees only their own column and no booking controls', async ({ page, errors }) => {
    void errors;
    await signIn(page, 'doctor');
    await expect(page.locator('.doc-head')).toHaveCount(1);
    await expect(page.locator('.doc-head')).toContainText('Dr. Maya Okafor');
    await expect(page.locator('#new-booking')).toHaveCount(0);
    await expect(page.locator('#nav-reminders')).toHaveCount(0);
    await expect(page.locator('#nav-audit')).toHaveCount(0);
  });

  test('admin sees sign-ins and seeding in the audit log', async ({ page, errors }) => {
    void errors;
    await signIn(page, 'admin');
    await page.locator('#nav-audit').click();
    await expect(page.locator('#audit-title')).toBeVisible();
    await expect(page.locator('.audit-row').first()).toContainText('Clinic admin signed in');
    await expect(page.locator('.audit-list')).toContainText('Sample data generated');
  });

  test('deep link while signed out goes to sign-in and back', async ({ page, errors }) => {
    void errors;
    await page.goto('#/stats');
    await expect(page.locator('#login-front-desk')).toBeVisible();
    await page.locator('#login-front-desk').click();
    await expect(page.locator('#stats-title')).toBeVisible();
  });
});
