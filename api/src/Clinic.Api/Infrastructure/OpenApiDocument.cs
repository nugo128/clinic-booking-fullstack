using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ApiExplorer;

namespace Clinic.Api.Infrastructure;

/// <summary>
/// OpenAPI 3.1 document built from the endpoint metadata (ApiExplorer) and System.Text.Json's schema exporter —
/// both in the shared framework, so no Swashbuckle/Microsoft.AspNetCore.OpenApi package is needed.
/// Served at /openapi/v1.json, with Swagger UI at /docs.
/// </summary>
public static class OpenApiDocument
{
    public static void MapOpenApiDocument(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapGet("/openapi/v1.json", (IApiDescriptionGroupCollectionProvider explorer, Microsoft.Extensions.Options.IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json) =>
                Results.Text(Build(explorer, json.Value.SerializerOptions).ToJsonString(new JsonSerializerOptions { WriteIndented = true }), "application/json"))
            .AllowAnonymous().ExcludeFromDescription();
        app.MapGet("/docs", () => Results.Content(SwaggerUi, "text/html")).AllowAnonymous().ExcludeFromDescription();
        app.MapGet("/docs/init.js", () => Results.Content(SwaggerInit, "text/javascript")).AllowAnonymous().ExcludeFromDescription();
    }

    public static JsonObject Build(IApiDescriptionGroupCollectionProvider explorer, JsonSerializerOptions json)
    {
        ArgumentNullException.ThrowIfNull(explorer);
        var schemas = new JsonObject();
        JsonNode Ref(Type t)
        {
            t = Nullable.GetUnderlyingType(t) ?? t;
            if (t.IsPrimitive || t == typeof(string) || t == typeof(DateTimeOffset)) return json.GetJsonSchemaAsNode(t);
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(IReadOnlyList<>)) return new JsonObject { ["type"] = "array", ["items"] = Ref(t.GetGenericArguments()[0]) };
            var name = t.IsGenericType ? t.Name.Split('`')[0] + "Of" + string.Concat(t.GetGenericArguments().Select(a => a.Name)) : t.Name;
            if (!schemas.ContainsKey(name)) schemas[name] = json.GetJsonSchemaAsNode(t, new JsonSchemaExporterOptions { TreatNullObliviousAsNonNullable = true });
            return new JsonObject { ["$ref"] = $"#/components/schemas/{name}" };
        }

        var paths = new JsonObject();
        foreach (var d in explorer.ApiDescriptionGroups.Items.SelectMany(g => g.Items).OrderBy(d => d.RelativePath, StringComparer.Ordinal))
        {
            var path = "/" + (d.RelativePath ?? "").Split('?')[0].Replace(":int", "", StringComparison.Ordinal).TrimEnd('/');
            var item = paths[path] as JsonObject ?? new JsonObject();
            paths[path] = item;
            var meta = d.ActionDescriptor.EndpointMetadata;
            var op = new JsonObject
            {
                ["operationId"] = $"{d.HttpMethod?.ToLowerInvariant()}{path.Replace("/", "_", StringComparison.Ordinal).Replace("{", "", StringComparison.Ordinal).Replace("}", "", StringComparison.Ordinal)}",
                ["summary"] = meta.OfType<IEndpointSummaryMetadata>().LastOrDefault()?.Summary,
                ["tags"] = new JsonArray([.. meta.OfType<ITagsMetadata>().SelectMany(t => t.Tags).Distinct().Select(t => (JsonNode)t)]),
            };
            var roles = meta.OfType<IAuthorizeData>().Select(a => a.Policy).Where(p => p is not null and not Auth.Staff).Distinct().ToList();
            if (meta.OfType<IAllowAnonymous>().Any()) op["security"] = new JsonArray();
            else if (roles.Count > 0) op["description"] = "Policy: " + string.Join(", ", roles);

            var parameters = new JsonArray();
            foreach (var p in d.ParameterDescriptions)
            {
                if (p.Source == BindingSource.Body)
                {
                    op["requestBody"] = new JsonObject { ["required"] = true, ["content"] = new JsonObject { ["application/json"] = new JsonObject { ["schema"] = Ref(p.Type) } } };
                }
                else if (p.Source == BindingSource.Query || p.Source == BindingSource.Path)
                {
                    parameters.Add(new JsonObject
                    {
                        ["name"] = p.Name, ["in"] = p.Source == BindingSource.Path ? "path" : "query", ["required"] = p.Source == BindingSource.Path,
                        ["schema"] = json.GetJsonSchemaAsNode(Nullable.GetUnderlyingType(p.Type) ?? p.Type),
                    });
                }
            }
            if (parameters.Count > 0) op["parameters"] = parameters;

            var responses = new JsonObject();
            foreach (var r in d.SupportedResponseTypes.OrderBy(r => r.StatusCode))
            {
                var resp = new JsonObject { ["description"] = ReasonPhrase(r.StatusCode) };
                if (r.Type is { } t && t != typeof(void))
                {
                    var ct = r.StatusCode >= 400 ? "application/problem+json" : "application/json";
                    resp["content"] = new JsonObject { [ct] = new JsonObject { ["schema"] = Ref(t) } };
                }
                responses[r.StatusCode.ToString(System.Globalization.CultureInfo.InvariantCulture)] = resp;
            }
            op["responses"] = responses;
            item[d.HttpMethod!.ToLowerInvariant()] = op;
        }

        return new JsonObject
        {
            ["openapi"] = "3.1.1",
            ["info"] = new JsonObject
            {
                ["title"] = "Linden Street Clinic API",
                ["version"] = "v1",
                ["description"] = "Clinic booking API: roles, server-side booking rules with exact UI messages, SMS reminder job, audit log. Errors are RFC 9457 problem details with a traceId.",
            },
            ["paths"] = paths,
            ["components"] = new JsonObject
            {
                ["schemas"] = schemas,
                ["securitySchemes"] = new JsonObject { ["bearer"] = new JsonObject { ["type"] = "http", ["scheme"] = "bearer", ["description"] = "Token from POST /api/auth/login" } },
            },
            ["security"] = new JsonArray(new JsonObject { ["bearer"] = new JsonArray() }),
        };
    }

    private static string ReasonPhrase(int status) => status switch
    {
        200 => "OK", 201 => "Created", 204 => "No Content", 400 => "Validation failed (errors + codes per field)", 401 => "Not signed in",
        403 => "Not allowed for this role", 404 => "Not found", 409 => "Changed by someone else (stale version)", 429 => "Too many attempts",
        _ => Microsoft.AspNetCore.WebUtilities.ReasonPhrases.GetReasonPhrase(status),
    };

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
