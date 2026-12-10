using CountryDocumentSubmission.Api.Domain;

namespace CountryDocumentSubmission.Api.Infrastructure;

/// <summary>Fictional countries, people and recipients used for local development and tests.</summary>
public static class SeedData
{
    public const string Arendia = "ARD";
    public const string Borvania = "BRV";

    public static class Users
    {
        public const string ArdEditor = "ard-editor-ana";
        public const string ArdEditor2 = "ard-editor-ivo";
        public const string ArdReviewer = "ard-reviewer-mila";
        public const string ArdReviewer2 = "ard-reviewer-teo";
        public const string ArdInactiveReviewer = "ard-reviewer-old";
        public const string BrvEditor = "brv-editor-lea";
        public const string BrvReviewer = "brv-reviewer-sam";
    }

    public static class Recipients
    {
        public const string ArdHealthMinistry = "ard-ministry-health";
        public const string ArdStatsOffice = "ard-statistics-office";
        public const string BrvHealthMinistry = "brv-ministry-health";
    }

    public static void Seed(AppDbContext db)
    {
        if (db.Countries.Any())
            return;

        db.Countries.AddRange(
            new Country(Arendia, "Republic of Arendia"),
            new Country(Borvania, "Kingdom of Borvania"));

        db.Users.AddRange(
            new User(Users.ArdEditor, "Ana Petrel (Editor, Arendia)", UserRole.CountryEditor, Arendia),
            new User(Users.ArdEditor2, "Ivo Marsh (Editor, Arendia)", UserRole.CountryEditor, Arendia),
            new User(Users.ArdReviewer, "Mila Corran (Reviewer, Arendia)", UserRole.CountryReviewer, Arendia),
            new User(Users.ArdReviewer2, "Teo Valen (Reviewer, Arendia)", UserRole.CountryReviewer, Arendia),
            new User(Users.ArdInactiveReviewer, "Old Account (Reviewer, Arendia, inactive)", UserRole.CountryReviewer, Arendia, isActive: false),
            new User(Users.BrvEditor, "Lea Dunmore (Editor, Borvania)", UserRole.CountryEditor, Borvania),
            new User(Users.BrvReviewer, "Sam Okoro (Reviewer, Borvania)", UserRole.CountryReviewer, Borvania));

        db.Recipients.AddRange(
            new Recipient(Recipients.ArdHealthMinistry, "Arendia Ministry of Health – Records Office", Arendia),
            new Recipient(Recipients.ArdStatsOffice, "Arendia National Statistics Office", Arendia),
            new Recipient(Recipients.BrvHealthMinistry, "Borvania Ministry of Health – Registry", Borvania));

        db.SaveChanges();
    }
}
