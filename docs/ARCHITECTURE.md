# Architecture

What is in this repository and how the parts fit. Everything below exists and is tested; planned work is listed separately under **Roadmap**.

## Layers
```
web/  Angular 22 SPA ──HTTP/JSON──► api/src/Clinic.Api        endpoints, auth, ProblemDetails, OpenAPI, reminder job
                                     api/src/Clinic.Infrastructure   EF Core (PostgreSQL 18; SQLite option), migrations, clock, SMS sender, seeding, audit writer
                                     api/src/Clinic.Domain           pure C#: booking rules, status transitions, reminder policy, stats, sample data
shared/  rule-cases.json + generator snapshot — the same test vectors for the C# and TypeScript domains
```
- **Dependency rule:** Domain ← Infrastructure ← Api. The domain has no ASP.NET or storage references and never reads the clock; "today" and "now" are passed in.
- **Packages:** EF Core 10 with Npgsql (PostgreSQL) and SQLite providers, and Microsoft.AspNetCore.OpenApi. Everything else is the ASP.NET Core 10 shared framework: built-in bearer tokens, `PasswordHasher<T>`, rate limiting, health checks, `BackgroundService`. Versions are pinned centrally in `api/Directory.Packages.props`.
- **Time:** all dates and times in the API are wall-clock times in `Clinic:TimeZone` (default `America/Los_Angeles`). `ClinicClock` is the only reader of `TimeProvider`; tests swap the provider.

## Storage
EF Core 10, code-first. `ClinicDbContext` maps users, clients, appointments, reminders, the audit log and a small settings table (snake_case columns, clinic-local times as `timestamp without time zone`).
- **PostgreSQL (default; 18 in Docker and CI).** Migrations live in `Clinic.Infrastructure/Migrations` and are applied on start-up (`Database:MigrateOnStartup`). The second migration adds what the model can't express:
  - an **exclusion constraint** `EXCLUDE USING gist (doctor_id WITH =, date WITH =, int4range(start_min, start_min + duration_min) WITH &&) WHERE status IN ('confirmed','checked_in','done')`, so two blocking appointments for one doctor can never overlap, even when requests race;
  - an **append-only audit log**: a trigger rejects `UPDATE` and `DELETE` on `audit_log` (the demo reset uses `TRUNCATE`).
- **SQLite (`Database:Provider=Sqlite`)** is a zero-setup option for local runs and the browser tests against the real API. The schema comes from `EnsureCreated`; writes that check-then-insert are serialised in-process (`WriteGate`), since SQLite has no exclusion constraint.
- **Writes:** each service re-runs the domain rules against fresh rows (the doctor's appointments that day, the edited appointment, the chosen client and any client with the same phone), then saves the change, its reminder and its audit entry in one transaction. If PostgreSQL rejects the insert (exclusion or unique violation) because another request won the race, the rules run again and the client gets the same `400` overlap/duplicate message as a normal rule failure (10 parallel bookings of one slot → 1 created, 9 × `400`, tested).
- **Optimistic concurrency:** `appointments.version` is an EF concurrency token incremented on every change; a stale `version` from the client or a lost update in the database both return `409`.
- **Seeding:** with `Demo:Seed=true` the deterministic sample clinic (same generator as the browser demo) is written for the clinic's today in one transaction; `POST /api/admin/demo-reset` rebuilds it.

## Auth and roles
- `POST /api/auth/login` checks a PBKDF2 hash (`PasswordHasher`) and returns a 60-minute bearer token (ASP.NET Core `BearerToken` handler, encrypted with Data Protection; keys persist to `DataProtection:KeysPath`, a volume in Docker). These are opaque tokens only this API can read, which fits a single API serving its own SPA; JWT (JwtBearer) would only pay off once other services need to validate tokens, so it is on the roadmap rather than built.
- Failed sign-ins are audited and limited to 5 per minute per email + client IP; a coarse 30/min per-IP limiter protects the endpoint. Behind nginx the client IP comes from `X-Forwarded-For`, trusted only from `Proxy:TrustedNetworks`.

| Policy | Roles | Used by |
|---|---|---|
| Staff (default for `/api`) | any signed-in user | meta, appointments (read), clients (read), status changes |
| CanBook | FrontDesk, Admin | create/edit appointments, availability |
| CanManage | FrontDesk, Admin | reminders, stats |
| AdminOnly | Admin | audit log, demo reset |

Resource rules in the services: a doctor only receives their own appointments (another doctor's id answers `404`), only sees clients who have a visit with them, and may only set Checked in / Done / No-show.

## Endpoints (`/api`, JSON camelCase)
| Method & path | Purpose |
|---|---|
| POST `/auth/login` · GET `/auth/me` | sign in, current user |
| GET `/meta` | doctors, services, clinic today/now and time zone |
| GET `/appointments?date=&doctorId=` · GET `/appointments/{id}` | day list (with `allowedTransitions` and `mainAction` per row), one appointment |
| POST `/appointments` · PUT `/appointments/{id}` | book (existing or new client), edit/move (needs `version`) |
| POST `/appointments/{id}/status` | change status (`version` required) |
| GET `/availability?doctorId=&date=&serviceId=&excludeId=` | start times with busy/past flags |
| GET `/clients?q=&page=&pageSize=` · GET `/clients/{id}` | search, profile with visit tiles and history |
| GET `/reminders?status=` · GET `/reminders/counts` · POST `/reminders/{id}/send` | reminder queue, counts, send now / retry |
| GET `/stats/week?start=` | KPIs and chart series for a week |
| GET `/audit?action=&actor=&entityType=&entityId=` | audit log, newest first |
| POST `/admin/demo-reset` | rebuild sample data (only when `Demo:AllowReset` is true) |
| GET `/health/live` · `/health/ready` · `/openapi/v1.json` · `/docs` | health (ready = database reachable), OpenAPI 3.1 (Microsoft.AspNetCore.OpenApi), Swagger UI (pinned, SRI) |

Paging: `?page=&pageSize=` (max 200) → `{ items, page, pageSize, total }`.

## Error contract
Every error is RFC 9457 problem details with a `traceId`.
- `400`: `errors: { field: [message] }` plus `codes: { field: [code] }`, e.g. `start: ["overlap"]` → "Dr. Hannah Lindqvist is already booked 9:30–10:15 AM with Jane Ortiz." Field names are DTO properties; the web app shows each message next to its field.
- `401` not signed in · `403` role not allowed · `404` not found (including other doctors' data) · `409` `/problems/concurrency` stale `version` · `429` too many sign-in attempts · `500` generic, details only in logs.

## Reminder job
`ReminderDispatcher` (a `BackgroundService` with `PeriodicTimer`, every `Reminders:PollSeconds`) claims due reminders of confirmed, upcoming visits with a 2-minute lease (`UPDATE … WHERE id IN (SELECT … FOR UPDATE SKIP LOCKED)` on PostgreSQL, so several API instances never send the same reminder), sends each through `ISmsSender` outside the lock, then records the result. A reminder is scheduled 24 hours before the visit (or now, if that has passed) and moves with the appointment. Transient failures retry after 1, 5 and 15 minutes, then the reminder is marked failed; an invalid number fails at once. "Send now" / "Retry" use the same path once. The current `ISmsSender` is a fake provider (no messages leave the system).

## Web app
- `ClinicApi` (abstract class used as the DI token) has two implementations: `HttpClinicApi` (the endpoints above) and `DemoClinicApi`, which answers every call in the browser from `FakeBackend` (same rules, DTOs and problem details, data in localStorage). The `demo` build configuration swaps `api-provider.ts`, so each bundle contains only one of them.
- Standalone components, signals, zoneless change detection, `@if`/`@for`, typed reactive forms. Hash routing, so the static demo needs no server rewrites.
- `?now=YYYY-MM-DDTHH:mm` pins the demo clock (and turns off random SMS failures) for repeatable tests and screenshots; the API equivalent is `Clinic:FixedNow`.

## Tests
| Suite | Runs | Covers |
|---|---|---|
| `api/tests/Clinic.Domain.Tests` (xUnit v3) | `dotnet test` | every vector in `shared/rule-cases.json`; C# generator reproduces the TypeScript snapshot row for row; parsing, search keys, wire names |
| `api/tests/Clinic.Api.Tests` (xUnit v3 + WebApplicationFactory) | `dotnet test` (needs PostgreSQL; `TEST_PG` connection string, a fresh database per test) | login and lockout, role matrix, doctor data scoping, overlap message and code, 409, 10 parallel bookings → 1, reminder job and retries, demo reset, OpenAPI, the exclusion constraint and the append-only trigger directly in the database |
| `web` Vitest | `npm test` | the same shared vectors in TypeScript, the demo back end, guards, interceptors, session |
| Playwright | `npx playwright test smoke` (`E2E_TARGET=api` for the real API on SQLite) | sign in → book → overlap error → cancel → undo → send reminder; doctor and admin views; 0 console errors |

CI runs the .NET tests against a `postgres:18` service container and checks that the committed migrations match the model.

## Roadmap (not built yet)
- JWT tokens with refresh rotation, account lockout and MFA (JwtBearer), if other services need to validate tokens.
- A real SMS provider behind `ISmsSender`.
- Coverage reports in CI.
