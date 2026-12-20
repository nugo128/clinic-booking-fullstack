# Linden Street Clinic — full-stack clinic booking (ASP.NET Core 10 + Angular 22)

A clinic booking system built the way a real client project is: an **ASP.NET Core 10 API** with roles, server-side booking rules, a background **SMS reminder job** and an append-only **audit log**, and an **Angular 22** front end (standalone components, signals, zoneless). The browser demo runs the same UI against an in-browser copy of the back end, so you can click through it without installing anything.

**Live demo (browser-only):** https://nugo128.github.io/clinic-booking-fullstack/ — sign in with one click as Front desk, Doctor or Admin.
**Run the full stack:** `docker compose up --build` → http://localhost:8080 (API docs at `/docs`).

### What this shows
- **A secure, role-based API**: front desk, doctors and admins each see and do only what their role allows, enforced on the server.
- **Business rules enforced server-side** with clear, specific messages the UI shows next to the right field.
- **A background job with retries** (SMS reminders 24 h before each visit) and an **audit trail** of every change.
- **Tested end to end** (rules shared by C# and TypeScript, API integration tests, browser tests) with **CI** and a **one-command Docker run**.

[![CI](https://github.com/nugo128/clinic-booking-fullstack/actions/workflows/ci.yml/badge.svg)](https://github.com/nugo128/clinic-booking-fullstack/actions/workflows/ci.yml)

| Today — front desk | Booking rejected by the server | Audit log — admin |
|---|---|---|
| ![Day schedule with four doctor columns and the now-line](docs/screenshots/1240-light-today.png) | ![Booking dialog showing "This time has already passed."](docs/screenshots/1240-light-booking-error.png) | ![Audit log with sign-ins and changes](docs/screenshots/1240-light-audit.png) |
| **Doctor — own column only** | **Weekly stats** | **Phone, dark mode** |
| ![Doctor view with one column](docs/screenshots/1240-light-doctor.png) | ![KPI tiles and charts](docs/screenshots/1240-light-stats.png) | ![Phone agenda in dark mode](docs/screenshots/375-dark-today.png) |

## Try it
Demo accounts (sample data, **demo only**; password for all: `Demo123!`):

| Role | Email | Can do |
|---|---|---|
| Front desk | `frontdesk@linden.demo` | schedule, bookings, clients, reminders, stats |
| Doctor | `dr.okafor@linden.demo` (also `dr.reyes@`, `dr.lindqvist@`, `dr.brooks@linden.demo`) | own schedule and own patients only; check in, done, no-show |
| Admin | `admin@linden.demo` | everything, plus the audit log and demo reset |

## Features
- **Day schedule by doctor** with a live now-line, faded past visits and one-click Check in → Done.
- **No double booking.** The server re-checks every booking and returns the exact reason ("Dr. Hannah Lindqvist is already booked 9:30–10:15 AM with Jane Ortiz."), shown inline next to the field.
- **Roles enforced by the API**, not just hidden buttons: doctors only ever receive their own appointments and their own patients.
- **SMS reminders by a background job** 24 h before each visit, with retries after 1, 5 and 15 minutes and a queue for failures (simulated provider; no real messages).
- **Audit log** of every sign-in, booking, move, status change and reminder, with before → after values.
- **Clients** with accent-insensitive search, visit history, no-shows and lifetime spend.
- **Weekly stats**: bookings, no-show rate, cancellations, revenue done vs. projected, accessible SVG charts with data tables.
- **Works on a phone**, keyboard-only, light and dark themes, AA contrast.

## Architecture
```
Angular 22 SPA ──HTTP/JSON──► ASP.NET Core 10 Minimal API ──► EF Core 10 ──► PostgreSQL 18 (or SQLite for zero-setup runs)
 (ClinicApi interface)          auth · rules · ProblemDetails
   ├─ HttpClinicApi              ReminderDispatcher (BackgroundService) ──► ISmsSender (fake provider; Twilio-ready seam)
   └─ DemoClinicApi ─► FakeBackend (same rules + DTOs, runs in the browser for GitHub Pages)
```
- **One set of rules, two languages.** `Clinic.Domain` (C#) and `web/src/app/domain` (TypeScript) implement the booking rules, status transitions, reminder policy and stats. Both are tested against the same file, [`shared/rule-cases.json`](shared/rule-cases.json) (39 booking cases, 19 transitions, formats, reminders, stats), and both sample-data generators must reproduce the same 923-row snapshot.
- **Double booking is impossible at the database level.** PostgreSQL holds an exclusion constraint over each doctor's appointment time ranges; the API checks the rules first and, if a concurrent request wins the race, returns the same specific error. Ten parallel requests for one slot create exactly one appointment (tested on PostgreSQL).
- **Append-only audit log**, enforced by a database trigger; every change is written in the same transaction as the audit entry.
- **Errors are RFC 9457 ProblemDetails** with a `traceId`; validation errors carry per-field messages *and* machine codes, which the UI maps onto the form.
- **Optimistic concurrency**: every appointment has a `version` (an EF Core concurrency token); a stale edit gets `409` "This appointment was changed by someone else."
- **OpenAPI 3.1** from ASP.NET Core's built-in generator at `/openapi/v1.json`, Swagger UI at `/docs`.
- **Lean dependencies:** EF Core (Npgsql, SQLite) and Microsoft.AspNetCore.OpenApi; auth uses ASP.NET Core's built-in bearer tokens and `PasswordHasher`. Code-first migrations are committed. Details: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Run locally
**Docker (recommended):** `docker compose up --build`, then open http://localhost:8080. This starts PostgreSQL 18, the API (migrates and seeds the sample clinic on start-up) and the web app behind nginx. `docker compose down -v` deletes the database volume.

**Without Docker** (.NET 10 SDK + Node 22.12+):
```sh
# API on http://localhost:5080 (docs: /docs). Development settings expect PostgreSQL on localhost (user/password clinic) …
cd api && dotnet run --project src/Clinic.Api
# … or run with no database server at all (SQLite file):
cd api && dotnet run --project src/Clinic.Api -- --Database:Provider=Sqlite "--ConnectionStrings:Clinic=Data Source=clinic.db"
cd web && npm ci && npm start                           # app on http://localhost:4200, proxies /api to :5080
```
Browser-only demo: `cd web && npm run build:demo && npm run serve:demo` → http://localhost:4317/clinic-booking-fullstack/

Useful settings (env vars or `appsettings.json`): `ConnectionStrings__Clinic`, `Database__Provider` (`Postgres` | `Sqlite`), `Clinic__TimeZone` (default `America/Los_Angeles`), `Clinic__FixedNow=2026-12-21T10:30` (pin the clock for demos), `Sms__FakeFailureRate`, `Reminders__PollSeconds`, `Demo__Seed` / `Demo__AllowReset` (sample data and the admin reset; off by default, on in Development and Docker).

## Tests
```sh
cd api && dotnet test      # xUnit v3: 88 domain checks (shared rule vectors, generator parity) + 18 integration tests on PostgreSQL
                           # (WebApplicationFactory; TEST_PG=Host=localhost;Username=clinic;Password=clinic is the default)
cd web && npm test                                         # 141 Vitest tests: shared vectors, demo back end, guards, interceptors, session
cd web && npm run build:demo && npx playwright test smoke                 # E2E vs the browser-only build (0 console errors, 0 server calls)
cd web && npm run build && E2E_TARGET=api npx playwright test smoke       # same E2E vs the real API (fresh SQLite database)
```
The integration tests cover login lockout, the role matrix, doctor data scoping, the overlap message and code, `409`, parallel booking, the reminder job with retries, the audit log, OpenAPI, and the exclusion constraint and append-only trigger directly in the database. CI (GitHub Actions) runs all of it against a `postgres:18` service container, checks the migrations match the model, and builds the Docker images on every push.

## Project structure
```
api/      Clinic.Domain (pure C#) · Clinic.Infrastructure (EF Core, migrations, SMS, seeding, audit) · Clinic.Api (endpoints, auth, job, OpenAPI) · tests/
web/      Angular app: core/ (API interface, auth, guards) · domain/ (TS rules) · data/ (demo back end) · features/ (pages) · e2e/ (Playwright)
shared/   rule-cases.json + generator snapshot, used by both test suites
docs/     ARCHITECTURE.md, screenshots
```

## What a production build adds
A real SMS/email provider behind `ISmsSender`; refresh tokens, lockout and MFA; hosting, backups and monitoring; a privacy/compliance review (HIPAA/GDPR as applicable). This demo stores no real patient data and claims no compliance.

## Related
The front-end-only version of the same product (github.com/nugo128/clinic-booking-demo) shares this design system and these messages; this repository adds the real back end, sign-in, roles, the background job and the audit trail.

## License
[MIT](LICENSE) © 2026 Nugzari Rostiashvili
