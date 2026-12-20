using Clinic.Infrastructure;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Clinic.Api.Infrastructure;

/// <summary>Ready = the database answers.</summary>
public sealed class DatabaseHealthCheck(ClinicDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        return await db.Database.CanConnectAsync(cancellationToken).ConfigureAwait(false)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("The database is not reachable.");
    }
}
