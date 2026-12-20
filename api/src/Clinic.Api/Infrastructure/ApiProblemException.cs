using System.Diagnostics;
using Clinic.Domain;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Clinic.Api.Infrastructure;

/// <summary>A failure the client should see as RFC 9457 problem details. Thrown by feature services.</summary>
public sealed class ApiProblemException(int status, string title, string? detail = null, string? type = null) : Exception(detail ?? title)
{
    public int Status { get; } = status;
    public string Title { get; } = title;
    public string? Detail { get; } = detail;
    public string? Type { get; } = type;
    public IReadOnlyList<RuleError>? Errors { get; private init; }

    public static ApiProblemException Validation(IReadOnlyList<RuleError> errors) =>
        new(StatusCodes.Status400BadRequest, "One or more validation errors occurred.", errors.Count > 0 ? errors[0].Message : null,
            "https://tools.ietf.org/html/rfc9110#section-15.5.1") { Errors = errors };

    public static ApiProblemException Field(string field, string code, string message) => Validation([new RuleError(field, code, message)]);

    public static ApiProblemException NotFound(string what, object id) => new(StatusCodes.Status404NotFound, "Not Found", $"{what} {id} not found.");

    public static ApiProblemException Forbidden() => new(StatusCodes.Status403Forbidden, "Forbidden", "You don't have permission to do that.");

    public static ApiProblemException Concurrency() =>
        new(StatusCodes.Status409Conflict, "Conflict", "This appointment was changed by someone else. Reload and try again.", "/problems/concurrency");
}

/// <summary>Turns ApiProblemException into ProblemDetails (validation: errors + parallel codes); anything else is a generic 500.</summary>
public sealed class ApiProblemHandler(IProblemDetailsService problems) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        var http = httpContext;
        if (exception is not ApiProblemException p) return false; // the default handler logs it and writes a plain 500
        http.Response.StatusCode = p.Status;
        ProblemDetails details;
        if (p.Errors is { } errors)
        {
            var v = new HttpValidationProblemDetails(errors.GroupBy(e => e.Field).ToDictionary(g => g.Key, g => g.Select(e => e.Message).ToArray()));
            v.Extensions["codes"] = errors.GroupBy(e => e.Field).ToDictionary(g => g.Key, g => g.Select(e => e.Code).ToArray());
            details = v;
        }
        else
        {
            details = new ProblemDetails();
        }
        details.Status = p.Status;
        details.Title = p.Title;
        details.Detail = p.Detail;
        details.Type = p.Type;
        return await problems.TryWriteAsync(new() { HttpContext = http, ProblemDetails = details, Exception = exception }).ConfigureAwait(false);
    }
}

public static class ProblemSetup
{
    /// <summary>Every problem response carries a traceId that matches the server logs.</summary>
    public static IServiceCollection AddClinicProblemDetails(this IServiceCollection services) =>
        services.AddProblemDetails(o => o.CustomizeProblemDetails = c =>
        {
            c.ProblemDetails.Extensions["traceId"] = Activity.Current?.Id ?? c.HttpContext.TraceIdentifier;
            c.ProblemDetails.Type ??= $"https://httpstatuses.io/{c.ProblemDetails.Status}";
        }).AddExceptionHandler<ApiProblemHandler>();
}
