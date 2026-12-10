using CountryDocumentSubmission.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CountryDocumentSubmission.Api.Infrastructure;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Country> Countries => Set<Country>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Recipient> Recipients => Set<Recipient>();
    public DbSet<Submission> Submissions => Set<Submission>();
    public DbSet<DocumentSnapshot> DocumentSnapshots => Set<DocumentSnapshot>();
    public DbSet<DocumentContent> DocumentContents => Set<DocumentContent>();
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        // SQLite cannot compare/sort DateTimeOffset stored as text; store UTC ticks instead.
        builder.Properties<DateTimeOffset>().HaveConversion<DateTimeOffsetToBinaryConverter>();
        builder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(32);
    }

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Country>(e =>
        {
            e.HasKey(x => x.Code);
            e.Property(x => x.Code).HasMaxLength(3);
            e.Property(x => x.Name).HasMaxLength(100);
        });

        model.Entity<User>(e =>
        {
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.DisplayName).HasMaxLength(100);
            e.HasOne<Country>().WithMany().HasForeignKey(x => x.CountryCode);
        });

        model.Entity<Recipient>(e =>
        {
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.Name).HasMaxLength(200);
            e.HasOne<Country>().WithMany().HasForeignKey(x => x.CountryCode);
        });

        model.Entity<Submission>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Version).IsConcurrencyToken();
            e.HasIndex(x => new { x.CountryCode, x.Status });
            e.HasOne<Country>().WithMany().HasForeignKey(x => x.CountryCode);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Recipient>().WithMany().HasForeignKey(x => x.DistributionRecipientId).OnDelete(DeleteBehavior.Restrict);

            e.HasMany(x => x.Snapshots).WithOne().HasForeignKey(x => x.SubmissionId);
            e.HasMany(x => x.DecisionRounds).WithOne().HasForeignKey(x => x.SubmissionId);
            e.HasMany(x => x.AuditTrail).WithOne().HasForeignKey(x => x.SubmissionId);
            e.Navigation(x => x.Snapshots).HasField("_snapshots");
            e.Navigation(x => x.DecisionRounds).HasField("_decisionRounds");
            e.Navigation(x => x.AuditTrail).HasField("_auditTrail");
            e.Ignore(x => x.CurrentRound);
            e.Ignore(x => x.ApprovedRound);
        });

        model.Entity<DocumentSnapshot>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.FileName).HasMaxLength(255);
            e.Property(x => x.ContentType).HasMaxLength(100);
            e.Property(x => x.Sha256).HasMaxLength(64);
            e.HasIndex(x => new { x.SubmissionId, x.VersionNumber }).IsUnique();
            e.HasOne(x => x.Content).WithOne().HasForeignKey<DocumentContent>(x => x.SnapshotId);
        });

        model.Entity<DocumentContent>(e =>
        {
            e.HasKey(x => x.SnapshotId);
            e.Property(x => x.SnapshotId).ValueGeneratedNever();
        });

        model.Entity<DecisionRound>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasIndex(x => new { x.SubmissionId, x.RoundNumber }).IsUnique();
            e.HasOne<DocumentSnapshot>().WithMany().HasForeignKey(x => x.SnapshotId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ReviewerId).OnDelete(DeleteBehavior.Restrict);
        });

        model.Entity<AuditEntry>(e =>
        {
            e.HasIndex(x => new { x.SubmissionId, x.Sequence }).IsUnique();
            e.Property(x => x.Details).HasMaxLength(2000);
        });
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        GuardAppendOnlyEntities();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        GuardAppendOnlyEntities();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>
    /// Document snapshots and audit entries are history: they may be inserted, never changed or removed.
    /// The domain already gives no way to change them; this is the backstop at the persistence boundary.
    /// </summary>
    private void GuardAppendOnlyEntities()
    {
        ChangeTracker.DetectChanges();
        var violation = ChangeTracker.Entries()
            .Where(e => e.Entity is DocumentSnapshot or DocumentContent or AuditEntry)
            .FirstOrDefault(e => e.State is EntityState.Modified or EntityState.Deleted);
        if (violation is not null)
            throw new InvalidOperationException(
                $"{violation.Entity.GetType().Name} is append-only and cannot be {violation.State.ToString().ToLowerInvariant()}.");
    }
}
