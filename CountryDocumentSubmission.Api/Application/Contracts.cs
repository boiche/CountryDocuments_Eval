using CountryDocumentSubmission.Api.Domain;

namespace CountryDocumentSubmission.Api.Application;

// Requests

public sealed record CreateSubmissionRequest(string Title);

public sealed record DecisionRequest(string? Comment);

public sealed record DistributeRequest(string RecipientId, string? Note);

// Responses

public sealed record UserSummary(string Id, string DisplayName, UserRole Role, string CountryCode);

public sealed record RecipientSummary(string Id, string Name, string CountryCode);

public sealed record SubmissionSummary(
    Guid Id,
    string Title,
    string CountryCode,
    SubmissionStatus Status,
    string CreatedById,
    DateTimeOffset CreatedAt,
    string? AssignedReviewerId);

public sealed record SubmissionDetails(
    Guid Id,
    string Title,
    string CountryCode,
    SubmissionStatus Status,
    string CreatedById,
    DateTimeOffset CreatedAt,
    int Version,
    DecisionStepView DecisionStep,
    DistributionStepView DistributionStep,
    IReadOnlyList<SnapshotView> Documents);

public enum StepStatus
{
    NotStarted,
    AwaitingDecision,
    Returned,
    Approved,
    Locked,
    Completed,
}

public sealed record DecisionStepView(
    StepStatus Status,
    string? AssignedReviewerId,
    Guid? ApprovedSnapshotId,
    IReadOnlyList<DecisionRoundView> Rounds);

public sealed record DecisionRoundView(
    int RoundNumber,
    Guid SnapshotId,
    int DocumentVersion,
    string ReviewerId,
    string SubmittedById,
    DateTimeOffset SubmittedAt,
    string? SubmissionNote,
    DecisionOutcome Outcome,
    DateTimeOffset? DecidedAt,
    string? DecisionComment);

public sealed record DistributionStepView(
    StepStatus Status,
    string? RecipientId,
    string? DistributedById,
    DateTimeOffset? DistributedAt,
    string? Note);

public sealed record SnapshotView(
    Guid Id,
    int VersionNumber,
    string FileName,
    string ContentType,
    long SizeBytes,
    string Sha256,
    string UploadedById,
    DateTimeOffset UploadedAt);

public sealed record AuditEntryView(
    int Sequence,
    AuditAction Action,
    string ActorId,
    UserRole ActorRole,
    DateTimeOffset OccurredAt,
    string Details,
    Guid? SnapshotId);

public static class Mapping
{
    public static SubmissionSummary ToSummary(this Submission s) => new(
        s.Id, s.Title, s.CountryCode, s.Status, s.CreatedById, s.CreatedAt,
        s.Status == SubmissionStatus.AwaitingDecision ? s.CurrentRound?.ReviewerId : null);

    public static SubmissionDetails ToDetails(this Submission s)
    {
        var versionBySnapshot = s.Snapshots.ToDictionary(x => x.Id, x => x.VersionNumber);

        var decisionStatus = s.Status switch
        {
            SubmissionStatus.Draft => StepStatus.NotStarted,
            SubmissionStatus.AwaitingDecision => StepStatus.AwaitingDecision,
            SubmissionStatus.Returned => StepStatus.Returned,
            _ => StepStatus.Approved,
        };
        var distributionStatus = s.Status switch
        {
            SubmissionStatus.Approved => StepStatus.NotStarted,
            SubmissionStatus.Distributed => StepStatus.Completed,
            _ => StepStatus.Locked,
        };

        var decision = new DecisionStepView(
            decisionStatus,
            s.CurrentRound?.ReviewerId,
            s.ApprovedRound?.SnapshotId,
            s.DecisionRounds.OrderBy(r => r.RoundNumber).Select(r => new DecisionRoundView(
                r.RoundNumber, r.SnapshotId, versionBySnapshot[r.SnapshotId], r.ReviewerId, r.SubmittedById,
                r.SubmittedAt, r.SubmissionNote, r.Outcome, r.DecidedAt, r.DecisionComment)).ToList());

        var distribution = new DistributionStepView(
            distributionStatus, s.DistributionRecipientId, s.DistributedById, s.DistributedAt, s.DistributionNote);

        return new SubmissionDetails(
            s.Id, s.Title, s.CountryCode, s.Status, s.CreatedById, s.CreatedAt, s.Version,
            decision, distribution,
            s.Snapshots.OrderBy(x => x.VersionNumber).Select(ToView).ToList());
    }

    public static SnapshotView ToView(this DocumentSnapshot d) => new(
        d.Id, d.VersionNumber, d.FileName, d.ContentType, d.SizeBytes, d.Sha256, d.UploadedById, d.UploadedAt);

    public static AuditEntryView ToView(this AuditEntry a) => new(
        a.Sequence, a.Action, a.ActorId, a.ActorRole, a.OccurredAt, a.Details, a.SnapshotId);

    public static UserSummary ToSummary(this User u) => new(u.Id, u.DisplayName, u.Role, u.CountryCode);

    public static RecipientSummary ToSummary(this Recipient r) => new(r.Id, r.Name, r.CountryCode);
}
