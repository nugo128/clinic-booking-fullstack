using System.Security.Claims;
using Clinic.Api.Features;
using Clinic.Api.Infrastructure;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Clinic.Api;

/// <summary>The endpoint table (see docs/ARCHITECTURE.md). Handlers stay thin: parse → service → DTO.</summary>
public static class Endpoints
{
    public static WebApplication MapClinicApi(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var api = app.MapGroup("/api").RequireAuthorization(Auth.Staff)
            .ProducesProblem(StatusCodes.Status401Unauthorized).ProducesProblem(StatusCodes.Status403Forbidden);

        var auth = api.MapGroup("/auth").WithTags("Auth");
        auth.MapPost("/login", async Task<Ok<LoginResponse>> (LoginRequest body, AccountService svc, HttpContext http, CancellationToken ct) =>
                TypedResults.Ok(await svc.LoginAsync(body, http.Connection.RemoteIpAddress?.ToString(), ct)))
            .AllowAnonymous().RequireRateLimiting("login")
            .WithSummary("Sign in; returns a 60-minute bearer token").ProducesProblem(StatusCodes.Status429TooManyRequests);
        auth.MapGet("/me", (ClaimsPrincipal user) => TypedResults.Ok(AccountService.ToDto(CurrentUser.From(user))))
            .WithSummary("The signed-in staff member");

        api.MapGet("/meta", (AccountService svc) => TypedResults.Ok(svc.Meta()))
            .WithTags("Meta").WithSummary("Doctors, services and the clinic's today/now");

        var appts = api.MapGroup("/appointments").WithTags("Appointments");
        appts.MapGet("/", async ([FromQuery] string? date, [FromQuery] string? doctorId, AppointmentService svc, ClaimsPrincipal user, CancellationToken ct) =>
                TypedResults.Ok(await svc.ListAsync(CurrentUser.From(user), date, doctorId, ct)))
            .WithSummary("One day's appointments (doctors always get only their own)").ProducesValidationProblem();
        appts.MapGet("/{id:int}", async (int id, AppointmentService svc, ClaimsPrincipal user, CancellationToken ct) =>
                TypedResults.Ok(await svc.GetAsync(CurrentUser.From(user), id, ct)))
            .WithSummary("One appointment").ProducesProblem(StatusCodes.Status404NotFound);
        appts.MapPost("/", async (CreateAppointmentRequest body, AppointmentService svc, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var a = await svc.CreateAsync(CurrentUser.From(user), body, ct);
                return TypedResults.Created($"/api/appointments/{a.Id}", a);
            })
            .RequireAuthorization(Auth.CanBook)
            .WithSummary("Book (existing client or new client); creates the SMS reminder").ProducesValidationProblem();
        appts.MapPut("/{id:int}", async (int id, UpdateAppointmentRequest body, AppointmentService svc, ClaimsPrincipal user, CancellationToken ct) =>
                TypedResults.Ok(await svc.UpdateAsync(CurrentUser.From(user), id, body, ct)))
            .RequireAuthorization(Auth.CanBook)
            .WithSummary("Edit or move; requires the current version").ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);
        appts.MapPost("/{id:int}/status", async (int id, ChangeStatusRequest body, AppointmentService svc, ClaimsPrincipal user, CancellationToken ct) =>
                TypedResults.Ok(await svc.ChangeStatusAsync(CurrentUser.From(user), id, body, ct)))
            .WithSummary("Change status (cancel = cancelled, restore = confirmed); doctors: own, in-room statuses only")
            .ProducesValidationProblem().ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        api.MapGet("/availability", async ([FromQuery] string? doctorId, [FromQuery] string? date, [FromQuery] string? serviceId, [FromQuery] int? excludeId, AppointmentService svc, CancellationToken ct) =>
                TypedResults.Ok(await svc.AvailabilityAsync(doctorId, date, serviceId, excludeId, ct)))
            .RequireAuthorization(Auth.CanBook).WithTags("Appointments")
            .WithSummary("Start times for a doctor/date/service with busy and past flags").ProducesValidationProblem();

        var clients = api.MapGroup("/clients").WithTags("Clients");
        clients.MapGet("/", async ([FromQuery] string? q, [FromQuery] int? page, [FromQuery] int? pageSize, ClientService svc, ClaimsPrincipal user, CancellationToken ct) =>
                TypedResults.Ok(await svc.SearchAsync(CurrentUser.From(user), q, page, pageSize, ct)))
            .WithSummary("Search by name (case/accent-insensitive) or 3+ phone digits; doctors see only their own patients");
        clients.MapGet("/{id:int}", async (int id, ClientService svc, ClaimsPrincipal user, CancellationToken ct) =>
                TypedResults.Ok(await svc.GetAsync(CurrentUser.From(user), id, ct)))
            .WithSummary("Profile, tiles, upcoming visits and history").ProducesProblem(StatusCodes.Status404NotFound);

        var reminders = api.MapGroup("/reminders").WithTags("Reminders").RequireAuthorization(Auth.CanManage);
        reminders.MapGet("/", async ([FromQuery] string? status, [FromQuery] int? page, [FromQuery] int? pageSize, ReminderService svc, CancellationToken ct) =>
                TypedResults.Ok(await svc.ListAsync(status, page, pageSize, ct)))
            .WithSummary("Reminder queue: pending | failed | sent | all");
        reminders.MapGet("/counts", async (ReminderService svc, CancellationToken ct) => TypedResults.Ok(await svc.CountsAsync(ct)))
            .WithSummary("Counts per tab");
        reminders.MapPost("/{id:int}/send", async (int id, ReminderService svc, ClaimsPrincipal user, CancellationToken ct) =>
                TypedResults.Ok(await svc.SendNowAsync(CurrentUser.From(user), id, ct)))
            .WithSummary("Send now / retry through the same sender as the background job")
            .ProducesValidationProblem().ProducesProblem(StatusCodes.Status404NotFound);

        api.MapGet("/stats/week", async ([FromQuery] string? start, ReportService svc, CancellationToken ct) => TypedResults.Ok(await svc.WeekAsync(start, ct)))
            .RequireAuthorization(Auth.CanManage).WithTags("Stats")
            .WithSummary("KPIs and chart series for the week starting on `start` (a Monday)").ProducesValidationProblem();

        api.MapGet("/audit", async ([FromQuery] string? entityType, [FromQuery] string? entityId, [FromQuery] string? actor, [FromQuery] string? action,
                [FromQuery] int? page, [FromQuery] int? pageSize, ReportService svc, CancellationToken ct) =>
                TypedResults.Ok(await svc.AuditAsync(entityType, entityId, actor, action, page, pageSize, ct)))
            .RequireAuthorization(Auth.AdminOnly).WithTags("Audit").WithSummary("Append-only audit log, newest first");

        api.MapPost("/admin/demo-reset", async (ReportService svc, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await svc.ResetAsync(CurrentUser.From(user), ct);
                return TypedResults.NoContent();
            })
            .RequireAuthorization(Auth.AdminOnly).WithTags("Admin").WithSummary("Rebuild the sample data around today (demo deployments only)");

        app.MapHealthChecks("/health/live", new() { Predicate = _ => false }).AllowAnonymous();
        app.MapHealthChecks("/health/ready").AllowAnonymous();
        return app;
    }
}
