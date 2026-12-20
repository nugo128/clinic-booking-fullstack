import { defineConfig, devices } from '@playwright/test';
import { tmpdir } from 'node:os';
import { resolve } from 'node:path';

/**
 * Two targets, same smoke tests:
 *  - demo (default): the GitHub Pages build, no server (`npm run build:demo` first).
 *  - api (E2E_TARGET=api): the real ASP.NET Core API serving the production build (`npm run build` first),
 *    clock pinned with Clinic:FixedNow, a fresh SQLite database, SMS delays off.
 * Uses the installed Chrome (channel 'chrome'), no browser download.
 */
const api = process.env['E2E_TARGET'] === 'api';
const port = api ? 5081 : 4317;
// The API target uses the zero-setup SQLite option with a fresh file per run (PostgreSQL is covered by the .NET integration tests).
const e2eDb = resolve(tmpdir(), 'clinic-e2e.db');
const baseURL = api ? `http://localhost:${port}/` : `http://localhost:${port}/clinic-booking-fullstack/`;

export default defineConfig({
  testDir: './e2e',
  fullyParallel: false,
  workers: 1,
  forbidOnly: !!process.env['CI'],
  retries: process.env['CI'] ? 1 : 0,
  reporter: process.env['CI'] ? [['github'], ['html', { open: 'never' }]] : 'list',
  use: { baseURL, channel: 'chrome', trace: 'retain-on-failure' },
  projects: [{ name: api ? 'api' : 'demo', use: { ...devices['Desktop Chrome'], channel: 'chrome' } }],
  webServer: api
    ? {
        command: `rm -f ${e2eDb} && dotnet run --project ../api/src/Clinic.Api --no-launch-profile -- --urls http://localhost:${port} --Database:Provider=Sqlite "--ConnectionStrings:Clinic=Data Source=${e2eDb}" --Demo:Seed=true --Demo:AllowReset=true --Clinic:FixedNow=2026-12-21T10:30 --Sms:MaxDelayMs=0 --Sms:FakeFailureRate=0 --Web:Root=${resolve('dist/web/browser')}`,
        url: `http://localhost:${port}/health/ready`,
        timeout: 180_000,
        reuseExistingServer: false
      }
    : { command: `node scripts/serve-demo.mjs ${port}`, url: baseURL, reuseExistingServer: !process.env['CI'] }
});
