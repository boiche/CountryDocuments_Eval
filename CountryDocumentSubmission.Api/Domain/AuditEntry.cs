namespace CountryDocumentSubmission.Api.Domain;

public enum AuditAction
{
    SubmissionCreated,
    DecisionSubmitted,
    DecisionApproved,
    DecisionReturned,
    DistributionCompleted,
}

/// <summary>
/// Append-only record of a workflow action. Written by the <see cref="Submission"/> aggregate in the same
/// transaction as the state change it describes, so the trail cannot drift from the data.
/// </summary>
public sealed class AuditEntry
{
    private AuditEntry() { } // EF

    internal AuditEntry(Guid submissionId, int sequence, AuditAction action, string actorId, UserRole actorRole,
        DateTimeOffset occurredAt, string details, Guid? snapshotId)
    {
        SubmissionId = submissionId;
        Sequence = sequence;
        Action = action;
        ActorId = actorId;
        ActorRole = actorRole;
        OccurredAt = occurredAt;
        Details = details;
        SnapshotId = snapshotId;
    }

    public long Id { get; private set; }
    public Guid SubmissionId { get; private set; }

    /// <summary>1-based position within the submission's trail; unique per submission.</summary>
    public int Sequence { get; private set; }

    public AuditAction Action { get; private set; }
    public string ActorId { get; private set; } = null!;
    public UserRole ActorRole { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }
    public string Details { get; private set; } = null!;
    public Guid? SnapshotId { get; private set; }
}
