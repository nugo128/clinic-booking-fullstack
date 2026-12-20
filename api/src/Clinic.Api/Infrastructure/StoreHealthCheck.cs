using Clinic.Infrastructure;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Clinic.Api.Infrastructure;

/// <summary>Ready = the store answers (the EF Core version checks the database connection instead).</summary>
public sealed class StoreHealthCheck(IClinicStore store) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var users = await store.ReadAsync(d => d.Users.Count, cancellationToken).ConfigureAwait(false);
        return users > 0 ? HealthCheckResult.Healthy() : HealthCheckResult.Degraded("No users seeded yet.");
    }
}
