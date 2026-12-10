using CountryDocumentSubmission.Api.Domain;
using CountryDocumentSubmission.Tests.Support;
using Microsoft.EntityFrameworkCore;
using static CountryDocumentSubmission.Api.Infrastructure.SeedData;

namespace CountryDocumentSubmission.Tests;

/// <summary>Snapshots and audit entries cannot be rewritten, and concurrent decisions cannot both win.</summary>
public sealed class HistoryIntegrityTests : ApiTestBase
{
    private static readonly Actor Editor = new(Users.ArdEditor, UserRole.CountryEditor, Bulgaria);
    private static readonly Actor Reviewer = new(Users.ArdReviewer, UserRole.CountryReviewer, Bulgaria);

    private async Task<Guid> SeedSubmittedAsync()
    {
        using var db = Factory.CreateDbContext();
        var reviewer = await db.Users.SingleAsync(u => u.Id == Users.ArdReviewer);
        var submission = Submission.Create(Editor, "Report", DateTimeOffset.UtcNow);
        submission.SubmitForDecision(Editor, reviewer, new IncomingDocument("a.pdf", "application/pdf", Pdf("v1")), null, DateTimeOffset.UtcNow);
        db.Submissions.Add(submission);
        await db.SaveChangesAsync();
        return submission.Id;
    }

    [Fact]
    public async Task Saved_document_snapshots_cannot_be_modified_or_deleted()
    {
        var id = await SeedSubmittedAsync();

        using (var db = Factory.CreateDbContext())
        {
            var snapshot = await db.DocumentSnapshots.SingleAsync(s => s.SubmissionId == id);
            db.Entry(snapshot).Property(s => s.FileName).CurrentValue = "tampered.pdf";
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            Assert.Contains("append-only", ex.Message);
        }

        using (var db = Factory.CreateDbContext())
        {
            var content = await db.DocumentContents.SingleAsync();
            db.Remove(content);
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }
    }

    [Fact]
    public async Task Saved_audit_entries_cannot_be_modified_or_deleted()
    {
        var id = await SeedSubmittedAsync();

        using var db = Factory.CreateDbContext();
        var entry = await db.AuditEntries.FirstAsync(a => a.SubmissionId == id);
        db.AuditEntries.Remove(entry);
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Concurrent_decisions_on_the_same_round_cannot_both_be_saved()
    {
        var id = await SeedSubmittedAsync();

        using var first = Factory.CreateDbContext();
        using var second = Factory.CreateDbContext();
        var a = await Load(first, id);
        var b = await Load(second, id);

        a.Approve(Reviewer, null, DateTimeOffset.UtcNow);
        await first.SaveChangesAsync();

        // The stale context still believes the round is pending, so the domain lets it through;
        // the database must refuse the write (version token or unique audit sequence, whichever EF hits first).
        b.Return(Reviewer, "changed my mind", DateTimeOffset.UtcNow);
        await Assert.ThrowsAnyAsync<DbUpdateException>(() => second.SaveChangesAsync());

        using var check = Factory.CreateDbContext();
        Assert.Equal(SubmissionStatus.Approved, (await Load(check, id)).Status);

        static Task<Submission> Load(Api.Infrastructure.AppDbContext db, Guid id) => db.Submissions
            .Include(s => s.Snapshots).Include(s => s.DecisionRounds).Include(s => s.AuditTrail)
            .SingleAsync(s => s.Id == id);
    }
}
