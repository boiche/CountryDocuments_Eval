namespace CountryDocumentSubmission.Api.Domain;

public enum DecisionOutcome
{
    Pending,
    Approved,
    Returned,
}

/// <summary>
/// One submission of the Country decision step: which snapshot was sent, to whom, and what the reviewer decided.
/// A returned submission gets a new round on resubmission; old rounds are never modified after they close.
/// </summary>
public sealed class DecisionRound
{
    private DecisionRound() { } // EF

    public Guid Id { get; private set; }
    public Guid SubmissionId { get; private set; }
    public int RoundNumber { get; private set; }
    public Guid SnapshotId { get; private set; }
    public string ReviewerId { get; private set; } = null!;
    public string SubmittedById { get; private set; } = null!;
    public DateTimeOffset SubmittedAt { get; private set; }
    public string? SubmissionNote { get; private set; }
    public DecisionOutcome Outcome { get; private set; }
    public DateTimeOffset? DecidedAt { get; private set; }
    public string? DecisionComment { get; private set; }

    internal static DecisionRound Open(Guid submissionId, int roundNumber, Guid snapshotId, string reviewerId,
        string submittedById, string? note, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        SubmissionId = submissionId,
        RoundNumber = roundNumber,
        SnapshotId = snapshotId,
        ReviewerId = reviewerId,
        SubmittedById = submittedById,
        SubmittedAt = now,
        SubmissionNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
        Outcome = DecisionOutcome.Pending,
    };

    internal void Close(DecisionOutcome outcome, string? comment, DateTimeOffset now)
    {
        if (Outcome != DecisionOutcome.Pending)
            throw new InvalidStateException($"Decision round {RoundNumber} is already closed.");
        Outcome = outcome;
        DecidedAt = now;
        DecisionComment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
    }
}
