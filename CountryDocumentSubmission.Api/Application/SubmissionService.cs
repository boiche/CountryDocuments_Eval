using CountryDocumentSubmission.Api.Domain;
using CountryDocumentSubmission.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CountryDocumentSubmission.Api.Application;

/// <summary>
/// Thin orchestration layer: load the aggregate and the users/recipients it needs, call the domain method,
/// save. Workflow and authorization rules live in <see cref="Submission"/>, not here.
/// </summary>
public sealed class SubmissionService(AppDbContext db, TimeProvider clock)
{
    public async Task<SubmissionDetails> CreateAsync(Actor actor, CreateSubmissionRequest request, CancellationToken ct)
    {
        var submission = Submission.Create(actor, request.Title, clock.GetUtcNow());
        db.Submissions.Add(submission);
        await db.SaveChangesAsync(ct);
        return submission.ToDetails();
    }

    public async Task<IReadOnlyList<SubmissionSummary>> ListAsync(Actor actor, SubmissionStatus? status, CancellationToken ct)
    {
        var query = db.Submissions.AsNoTracking()
            .Include(s => s.DecisionRounds)
            .Where(s => s.CountryCode == actor.CountryCode);
        if (status is not null)
            query = query.Where(s => s.Status == status);

        var submissions = await query.OrderByDescending(s => s.CreatedAt).ToListAsync(ct);
        return submissions.Select(s => s.ToSummary()).ToList();
    }

    public async Task<SubmissionDetails> GetAsync(Actor actor, Guid id, CancellationToken ct) =>
        (await LoadVisibleAsync(actor, id, ct, tracking: false)).ToDetails();

    public async Task<SubmissionDetails> SubmitDecisionAsync(
        Actor actor, Guid id, string reviewerId, IncomingDocument document, string? note, CancellationToken ct)
    {
        var submission = await LoadVisibleAsync(actor, id, ct);
        var reviewer = await db.Users.SingleOrDefaultAsync(u => u.Id == reviewerId, ct)
            ?? throw new ValidationException("reviewerId", $"Reviewer '{reviewerId}' does not exist.");

        submission.SubmitForDecision(actor, reviewer, document, note, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return submission.ToDetails();
    }

    public async Task<SubmissionDetails> ApproveAsync(Actor actor, Guid id, string? comment, CancellationToken ct)
    {
        var submission = await LoadVisibleAsync(actor, id, ct);
        submission.Approve(actor, comment, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return submission.ToDetails();
    }

    public async Task<SubmissionDetails> ReturnAsync(Actor actor, Guid id, string? comment, CancellationToken ct)
    {
        var submission = await LoadVisibleAsync(actor, id, ct);
        submission.Return(actor, comment, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return submission.ToDetails();
    }

    public async Task<SubmissionDetails> DistributeAsync(Actor actor, Guid id, DistributeRequest request, CancellationToken ct)
    {
        var submission = await LoadVisibleAsync(actor, id, ct);
        var recipient = await db.Recipients.SingleOrDefaultAsync(r => r.Id == request.RecipientId, ct)
            ?? throw new ValidationException("recipientId", $"Recipient '{request.RecipientId}' does not exist.");

        submission.Distribute(actor, recipient, request.Note, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return submission.ToDetails();
    }

    public async Task<IReadOnlyList<SnapshotView>> ListDocumentsAsync(Actor actor, Guid id, CancellationToken ct) =>
        (await LoadVisibleAsync(actor, id, ct, tracking: false)).Snapshots
            .OrderBy(s => s.VersionNumber).Select(s => s.ToView()).ToList();

    public async Task<(DocumentSnapshot Snapshot, byte[] Content)> GetDocumentAsync(
        Actor actor, Guid id, Guid snapshotId, CancellationToken ct)
    {
        await LoadVisibleAsync(actor, id, ct, tracking: false);
        var snapshot = await db.DocumentSnapshots.AsNoTracking()
            .Include(s => s.Content)
            .SingleOrDefaultAsync(s => s.Id == snapshotId && s.SubmissionId == id, ct)
            ?? throw new NotFoundException($"Document {snapshotId} was not found on submission {id}.");
        return (snapshot, snapshot.Content.Data);
    }

    public async Task<IReadOnlyList<AuditEntryView>> GetAuditTrailAsync(Actor actor, Guid id, CancellationToken ct) =>
        (await LoadVisibleAsync(actor, id, ct, tracking: false)).AuditTrail
            .OrderBy(a => a.Sequence).Select(a => a.ToView()).ToList();

    public async Task<IReadOnlyList<UserSummary>> ListEligibleReviewersAsync(Actor actor, CancellationToken ct) =>
        (await db.Users.AsNoTracking()
            .Where(u => u.CountryCode == actor.CountryCode && u.Role == UserRole.CountryReviewer && u.IsActive)
            .OrderBy(u => u.DisplayName)
            .ToListAsync(ct)).Select(u => u.ToSummary()).ToList();

    public async Task<IReadOnlyList<RecipientSummary>> ListRecipientsAsync(Actor actor, CancellationToken ct) =>
        (await db.Recipients.AsNoTracking()
            .Where(r => r.CountryCode == actor.CountryCode && r.IsActive)
            .OrderBy(r => r.Name)
            .ToListAsync(ct)).Select(r => r.ToSummary()).ToList();

    public async Task<UserSummary> GetUserAsync(string userId, CancellationToken ct) =>
        (await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId, ct)).ToSummary();

    /// <summary>Loads the aggregate (without document bytes) and applies the country scope.</summary>
    private async Task<Submission> LoadVisibleAsync(Actor actor, Guid id, CancellationToken ct, bool tracking = true)
    {
        var query = db.Submissions
            .Include(s => s.Snapshots)
            .Include(s => s.DecisionRounds)
            .Include(s => s.AuditTrail)
            .AsSplitQuery();
        if (!tracking)
            query = query.AsNoTracking();

        var submission = await query.SingleOrDefaultAsync(s => s.Id == id, ct)
            ?? throw new NotFoundException($"Submission {id} was not found.");
        submission.EnsureVisibleTo(actor);
        return submission;
    }
}
