using Microsoft.OpenApi;

namespace Clinic.Api.Infrastructure;

/// <summary>
/// OpenAPI 3.1 from ASP.NET Core's built-in generator (Microsoft.AspNetCore.OpenApi) at /openapi/v1.json,
/// with Swagger UI at /docs.
/// </summary>
public static class OpenApiDocument
{
    public static IServiceCollection AddClinicOpenApi(this IServiceCollection services) =>
        services.AddOpenApi(o => o.AddDocumentTransformer((doc, _, _) =>
        {
            doc.Info = new OpenApiInfo
            {
                Title = "Linden Street Clinic API",
                Version = "v1",
                Description = "Clinic booking API: roles, server-side booking rules with exact user-facing messages, SMS reminder job, audit log. Errors are RFC 9457 problem details with a traceId.",
            };
            doc.Components ??= new OpenApiComponents();
            doc.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
            doc.Components.SecuritySchemes["bearer"] = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http, Scheme = "bearer", Description = "Token from POST /api/auth/login",
            };
            doc.Security ??= [];
            doc.Security.Add(new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("bearer", doc)] = [] });
            return Task.CompletedTask;
        }));

    public static void MapClinicOpenApi(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapOpenApi("/openapi/{documentName}.json").AllowAnonymous();
        app.MapGet("/docs", () => Results.Content(SwaggerUi, "text/html")).AllowAnonymous().ExcludeFromDescription();
        app.MapGet("/docs/init.js", () => Results.Content(SwaggerInit, "text/javascript")).AllowAnonymous().ExcludeFromDescription();
    }

    // Swagger UI from unpkg, pinned to an exact version with Subresource Integrity (hashes of the npm package files).
    // The init script is served by the API itself, so a strict CSP needs no 'unsafe-inline'.
    private const string SwaggerUi = """
        <!doctype html>
        <html lang="en"><head><meta charset="utf-8"><title>Linden Street Clinic API</title>
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <link rel="stylesheet" href="https://unpkg.com/swagger-ui-dist@5.36.0/swagger-ui.css"
              integrity="sha384-z/AtSaOHGn5MJ5auAHXUypohywlIWLBZo1jeGmhdpVIbCnFhxAH92cwdV41oyINc" crossorigin="anonymous"></head>
        <body><div id="ui"></div>
        <script src="https://unpkg.com/swagger-ui-dist@5.36.0/swagger-ui-bundle.js"
                integrity="sha384-fUpRgC19yPykTqzdrUbdAg8NTiu16NEKf9U12J+IJWCg8/1mEI8f2+PEIz60Wyd+" crossorigin="anonymous"></script>
        <script src="docs/init.js"></script>
        </body></html>
        """;

    private const string SwaggerInit = "SwaggerUIBundle({ url: './openapi/v1.json', dom_id: '#ui', persistAuthorization: true });\n";
}
