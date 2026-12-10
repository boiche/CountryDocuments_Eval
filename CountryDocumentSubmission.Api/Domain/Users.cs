namespace CountryDocumentSubmission.Api.Domain;

public enum UserRole
{
    CountryEditor,
    CountryReviewer,
}

/// <summary>A person who can sign in. Each user has exactly one role in exactly one country.</summary>
public sealed class User
{
    private User() { } // EF

    public User(string id, string displayName, UserRole role, string countryCode, bool isActive = true)
    {
        Id = id;
        DisplayName = displayName;
        Role = role;
        CountryCode = countryCode;
        IsActive = isActive;
    }

    public string Id { get; private set; } = null!;
    public string DisplayName { get; private set; } = null!;
    public UserRole Role { get; private set; }
    public string CountryCode { get; private set; } = null!;
    public bool IsActive { get; private set; }

    public bool IsEligibleReviewerFor(string countryCode) =>
        IsActive && Role == UserRole.CountryReviewer && CountryCode == countryCode;
}

/// <summary>A distribution target inside a country (for example a ministry office). No delivery happens.</summary>
public sealed class Recipient
{
    private Recipient() { } // EF

    public Recipient(string id, string name, string countryCode, bool isActive = true)
    {
        Id = id;
        Name = name;
        CountryCode = countryCode;
        IsActive = isActive;
    }

    public string Id { get; private set; } = null!;
    public string Name { get; private set; } = null!;
    public string CountryCode { get; private set; } = null!;
    public bool IsActive { get; private set; }
}

public sealed class Country
{
    private Country() { } // EF

    public Country(string code, string name)
    {
        Code = code;
        Name = name;
    }

    public string Code { get; private set; } = null!;
    public string Name { get; private set; } = null!;
}

/// <summary>The authenticated caller, as the workflow sees them.</summary>
public sealed record Actor(string UserId, UserRole Role, string CountryCode);
