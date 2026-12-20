# Architecture

What is in this repository and how the parts fit. Everything below exists and is tested; planned work is listed separately under **Roadmap**.

## Layers
```
web/  Angular 22 SPA ──HTTP/JSON──► api/src/Clinic.Api        endpoints, auth, ProblemDetails, OpenAPI, reminder job
                                     api/src/Clinic.Infrastructure   IClinicStore (JSON file), clock, SMS sender, seeding, audit writer
                                     api/src/Clinic.Domain           pure C#: booking rules, status transitions, reminder policy, stats, sample data
shared/  rule-cases.json + generator snapshot — the same test vectors for the C# and TypeScript domains
```
- **Dependency rule:** Domain ← Infrastructure ← Api. The domain has no ASP.NET or storage references and never reads the clock; "today" and "now" are passed in.
- **Zero third-party packages.** The API uses only the ASP.NET Core 10 shared framework: built-in bearer tokens, `System.Text.Json` (including `JsonSchemaExporter` for OpenAPI), `PasswordHasher<T>`, rate limiting, health checks, `BackgroundService`.
- **Time:** all dates and times in the API are wall-clock times in `Clinic:TimeZone` (default `America/Los_Angeles`). `ClinicClock` is the only reader of `TimeProvider`; tests swap the provider.

## Storage
`IClinicStore` has two operations: `ReadAsync` and `WriteAsync`. The current implementation, `JsonFileClinicStore`:
- runs one write at a time, on a deep copy of the data; the copy replaces the live data only if the whole change succeeds (validate → insert → reminder → audit), so a failed rule check leaves nothing behind;
- writes the file atomically (temp file + rename);
- because writes are serialised, "check for overlap, then insert" cannot race inside one API process (10 parallel bookings of one slot → exactly 1 succeeds, tested).

The audit log is append-only by construction: the code only ever adds entries; the admin demo reset rebuilds the whole database and starts a new log with a `demo.reset` entry.

## Auth and roles
- `POST /api/auth/login` checks a PBKDF2 hash (`PasswordHasher`) and returns a 60-minute bearer token (ASP.NET Core `BearerToken` handler, encrypted with Data Protection; keys persist to `DataProtection:KeysPath`, a volume in Docker).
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
| GET `/health/live` · `/health/ready` · `/openapi/v1.json` · `/docs` | health, OpenAPI 3.1, Swagger UI |

Paging: `?page=&pageSize=` (max 200) → `{ items, page, pageSize, total }`.

## Error contract
Every error is RFC 9457 problem details with a `traceId`.
- `400`: `errors: { field: [message] }` plus `codes: { field: [code] }`, e.g. `start: ["overlap"]` → "Dr. Hannah Lindqvist is already booked 9:30–10:15 AM with Jane Ortiz." Field names are DTO properties; the web app shows each message next to its field.
- `401` not signed in · `403` role not allowed · `404` not found (including other doctors' data) · `409` `/problems/concurrency` stale `version` · `429` too many sign-in attempts · `500` generic, details only in logs.

## Reminder job
`ReminderDispatcher` (a `BackgroundService` with `PeriodicTimer`, every `Reminders:PollSeconds`) claims due reminders of confirmed, upcoming visits with a 2-minute lease, sends each through `ISmsSender` outside the lock, then records the result. A reminder is scheduled 24 hours before the visit (or now, if that has passed) and moves with the appointment. Transient failures retry after 1, 5 and 15 minutes, then the reminder is marked failed; an invalid number fails at once. "Send now" / "Retry" use the same path once. The current `ISmsSender` is a fake provider (no messages leave the system).

## Web app
- `ClinicApi` (abstract class used as the DI token) has two implementations: `HttpClinicApi` (the endpoints above) and `DemoClinicApi`, which answers every call in the browser from `FakeBackend` (same rules, DTOs and problem details, data in localStorage). The `demo` build configuration swaps `api-provider.ts`, so each bundle contains only one of them.
- Standalone components, signals, zoneless change detection, `@if`/`@for`, typed reactive forms. Hash routing, so the static demo needs no server rewrites.
- `?now=YYYY-MM-DDTHH:mm` pins the demo clock (and turns off random SMS failures) for repeatable tests and screenshots; the API equivalent is `Clinic:FixedNow`.

## Tests
| Suite | Runs | Covers |
|---|---|---|
| `api/tests/Clinic.Domain.Tests` | `dotnet run --project …` | every vector in `shared/rule-cases.json`; C# generator reproduces the TypeScript snapshot row for row; parsing, search keys, wire names |
| `api/tests/Clinic.Api.Tests` | `dotnet run --project …` | the real API on a random port: login and lockout, role matrix, doctor data scoping, overlap message and code, 409, parallel booking, reminder job and retries, demo reset, OpenAPI |
| `web` Vitest | `npm test` | the same shared vectors in TypeScript, the demo back end, guards, interceptors, session |
| Playwright | `npx playwright test smoke` (`E2E_TARGET=api` for the real API) | sign in → book → overlap error → cancel → undo → send reminder; doctor and admin views; 0 console errors |

The .NET test sources are written against the xUnit API. By default they compile against `api/tests/TestKit/MiniXunit.cs`, a small in-repo implementation of the attributes and asserts they use, and run as console apps, so the repository needs no package restore. `-p:UseXunit=true` switches them to xunit.v3 and `dotnet test`.

## Roadmap (not built yet)
- A PostgreSQL store (EF Core) behind `IClinicStore`, with an exclusion constraint so double booking is impossible across several API instances, and `FOR UPDATE SKIP LOCKED` for the reminder claim.
- JWT tokens with refresh rotation; lockout and MFA.
- A real SMS provider behind `ISmsSender`.
- Test runs under xunit.v3 with coverage reports in CI.
