using System.Text.Json.Serialization;
using CountryDocumentSubmission.Api.Application;
using CountryDocumentSubmission.Api.Domain;
using CountryDocumentSubmission.Api.Endpoints;
using CountryDocumentSubmission.Api.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<AppDbContext>((sp, options) =>
    options.UseSqlite(sp.GetRequiredService<IConfiguration>().GetConnectionString("Default")));

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<SubmissionService>();

builder.Services
    .AddAuthentication(DevHeaderAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, DevHeaderAuthenticationHandler>(DevHeaderAuthenticationHandler.SchemeName, null);
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(Policies.Editor, p => p.RequireRole(nameof(UserRole.CountryEditor)))
    .AddPolicy(Policies.Reviewer, p => p.RequireRole(nameof(UserRole.CountryReviewer)));

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<WorkflowExceptionHandler>();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();

var app = builder.Build();

if (app.Environment.IsProduction())
    throw new InvalidOperationException(
        "The X-User-Id development authentication must not run in Production. Configure a real identity provider first.");

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureCreated();
    SeedData.Seed(db);
}

app.UseExceptionHandler();
app.UseStatusCodePages(); // ProblemDetails bodies for bare 401/403 from the auth middleware
app.UseAuthentication();
app.UseAuthorization();

app.MapOpenApi();
app.MapGet("/", () => Results.Redirect("/openapi/v1.json")).ExcludeFromDescription();
app.MapApi();

app.Run();

public partial class Program; // for WebApplicationFactory in tests
