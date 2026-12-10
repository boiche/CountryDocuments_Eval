using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace CountryDocumentSubmission.Api.Infrastructure;

public static class OpenApiSetup
{
    private const string SchemeId = "DevUser";

    /// <summary>
    /// Built-in OpenAPI document, plus the X-User-Id header declared as an API-key scheme so Swagger UI
    /// shows an "Authorize" box and sends the header on every call.
    /// </summary>
    public static IServiceCollection AddApiDocumentation(this IServiceCollection services) =>
        services.AddOpenApi(options => options
            .AddSchemaTransformer(DescribeEnumsAsStrings)
            .AddDocumentTransformer((document, _, _) =>
        {
            document.Info.Title = "Country Document Submission API";
            document.Components ??= new OpenApiComponents();
            document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
            document.Components.SecuritySchemes[SchemeId] = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.ApiKey,
                In = ParameterLocation.Header,
                Name = DevHeaderAuthenticationHandler.HeaderName,
                Description = "Development only. Enter a seeded user id, e.g. bul-editor-ana",
            };
            document.Security ??= [];
            document.Security.Add(new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference(SchemeId, document)] = [],
            });
            return Task.CompletedTask;
        }));

    /// <summary>
    /// Enums are serialized by name (JsonStringEnumConverter), but the generated schema only lists the names
    /// without a type, so Swagger UI shows the field as "any". Mark enum schemas as strings and spell out
    /// the allowed values, so parameters such as <c>?status=</c> render as a labelled dropdown.
    /// </summary>
    private static Task DescribeEnumsAsStrings(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken _)
    {
        var type = Nullable.GetUnderlyingType(context.JsonTypeInfo.Type) ?? context.JsonTypeInfo.Type;
        if (!type.IsEnum)
            return Task.CompletedTask;

        var names = Enum.GetNames(type);
        schema.Type = JsonSchemaType.String;
        schema.Enum = names.Select(n => (JsonNode)JsonValue.Create(n)).ToList();
        schema.Description ??= $"One of: {string.Join(", ", names)}.";
        return Task.CompletedTask;
    }

    /// <summary>Serves /openapi/v1.json and, outside Production, Swagger UI at /swagger.</summary>
    public static WebApplication UseApiDocumentation(this WebApplication app)
    {
        app.MapOpenApi();
        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint("/openapi/v1.json", "Country Document Submission API v1");
            options.DocumentTitle = "Country Document Submission API";
            options.EnablePersistAuthorization(); // keep the chosen user across page reloads
        });
        app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();
        return app;
    }
}
