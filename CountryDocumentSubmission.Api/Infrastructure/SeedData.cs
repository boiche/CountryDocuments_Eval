using CountryDocumentSubmission.Api.Domain;

namespace CountryDocumentSubmission.Api.Infrastructure;

/// <summary>Fictional countries, people and recipients used for local development and tests.</summary>
public static class SeedData
{
    public const string Bulgaria = "BUL";
    public const string Romania = "ROM";

    public static class Users
    {
        public const string ArdEditor = "bul-editor-ana";
        public const string ArdEditor2 = "bul-editor-ivo";
        public const string ArdReviewer = "bul-reviewer-mila";
        public const string ArdReviewer2 = "bul-reviewer-teo";
        public const string ArdInactiveReviewer = "bul-reviewer-old";
        public const string BrvEditor = "rom-editor-lea";
        public const string BrvReviewer = "rom-reviewer-sam";
    }

    public static class Recipients
    {
        public const string ArdHealthMinistry = "bul-ministry-health";
        public const string ArdStatsOffice = "bul-statistics-office";
        public const string BrvHealthMinistry = "rom-ministry-health";
    }

    public static void Seed(AppDbContext db)
    {
        if (db.Countries.Any())
            return;

        db.Countries.AddRange(
            new Country(Bulgaria, "Republic of Bulgaria"),
            new Country(Romania, "Kingdom of Romania"));

        db.Users.AddRange(
            new User(Users.ArdEditor, "Ana Petrel (Editor, Bulgaria)", UserRole.CountryEditor, Bulgaria),
            new User(Users.ArdEditor2, "Ivo Marsh (Editor, Bulgaria)", UserRole.CountryEditor, Bulgaria),
            new User(Users.ArdReviewer, "Mila Corran (Reviewer, Bulgaria)", UserRole.CountryReviewer, Bulgaria),
            new User(Users.ArdReviewer2, "Teo Valen (Reviewer, Bulgaria)", UserRole.CountryReviewer, Bulgaria),
            new User(Users.ArdInactiveReviewer, "Old Account (Reviewer, Bulgaria, inactive)", UserRole.CountryReviewer, Bulgaria, isActive: false),
            new User(Users.BrvEditor, "Lea Dunmore (Editor, Romania)", UserRole.CountryEditor, Romania),
            new User(Users.BrvReviewer, "Sam Okoro (Reviewer, Romania)", UserRole.CountryReviewer, Romania));

        db.Recipients.AddRange(
            new Recipient(Recipients.ArdHealthMinistry, "Bulgaria Ministry of Health – Records Office", Bulgaria),
            new Recipient(Recipients.ArdStatsOffice, "Bulgaria National Statistics Office", Bulgaria),
            new Recipient(Recipients.BrvHealthMinistry, "Romania Ministry of Health – Registry", Romania));

        db.SaveChanges();
    }
}
