using System.Security.Claims;
using System.Text.Encodings.Web;
using CountryDocumentSubmission.Api.Domain;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CountryDocumentSubmission.Api.Infrastructure;

/// <summary>
/// Local-development stand-in for a real identity provider: the caller names a seeded user in the
/// <c>X-User-Id</c> header and gets that user's role and country as claims. Swapping in JWT bearer / OIDC
/// only needs a handler that produces the same three claims; nothing downstream changes.
/// </summary>
public sealed class DevHeaderAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    AppDbContext db)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "DevHeader";
    public const string HeaderName = "X-User-Id";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(HeaderName, out var values) || string.IsNullOrWhiteSpace(values.ToString()))
            return AuthenticateResult.NoResult();

        var userId = values.ToString().Trim();
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, Context.RequestAborted);
        if (user is null || !user.IsActive)
            return AuthenticateResult.Fail("Unknown or inactive user.");

        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, user.Id),
            new Claim(ClaimTypes.Name, user.DisplayName),
            new Claim(ClaimTypes.Role, user.Role.ToString()),
            new Claim(AppClaims.Country, user.CountryCode),
        ], SchemeName);

        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }
}

public static class AppClaims
{
    public const string Country = "country";

    /// <summary>Builds the workflow's view of the caller from the authenticated principal.</summary>
    public static Actor ToActor(this ClaimsPrincipal principal)
    {
        var id = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        var role = principal.FindFirstValue(ClaimTypes.Role);
        var country = principal.FindFirstValue(Country);
        if (id is null || country is null || !Enum.TryParse<UserRole>(role, out var parsedRole))
            throw new InvalidOperationException("Authenticated principal is missing required claims.");
        return new Actor(id, parsedRole, country);
    }
}
