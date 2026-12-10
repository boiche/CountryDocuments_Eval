namespace CountryDocumentSubmission.Api.Domain;

/// <summary>
/// Overall position of a submission in the fixed two-step workflow:
/// Country decision (Draft → AwaitingDecision → Approved, or → Returned → AwaitingDecision again),
/// then Country distribution (Approved → Distributed).
/// </summary>
public enum SubmissionStatus
{
    Draft,
    AwaitingDecision,
    Returned,
    Approved,
    Distributed,
}

/// <summary>
/// The workflow record and aggregate root. Every state change and every authorization rule that depends
/// on the submission lives here, so the rules hold no matter which endpoint (or test) drives them.
/// </summary>
public sealed class Submission
{
    private readonly List<DocumentSnapshot> _snapshots = [];
    private readonly List<DecisionRound> _decisionRounds = [];
    private readonly List<AuditEntry> _auditTrail = [];

    private Submission() { } // EF

    public Guid Id { get; private set; }
    public string CountryCode { get; private set; } = null!;
    public string Title { get; private set; } = null!;
    public string CreatedById { get; private set; } = null!;
    public DateTimeOffset CreatedAt { get; private set; }
    public SubmissionStatus Status { get; private set; }

    /// <summary>Optimistic concurrency token; bumped on every state change.</summary>
    public int Version { get; private set; }

    // Country distribution step. Null until the step is completed.
    public string? DistributionRecipientId { get; private set; }
    public string? DistributedById { get; private set; }
    public DateTimeOffset? DistributedAt { get; private set; }
    public string? DistributionNote { get; private set; }

    public IReadOnlyList<DocumentSnapshot> Snapshots => _snapshots;
    public IReadOnlyList<DecisionRound> DecisionRounds => _decisionRounds;
    public IReadOnlyList<AuditEntry> AuditTrail => _auditTrail;

    public DecisionRound? CurrentRound => _decisionRounds.MaxBy(r => r.RoundNumber);
    public DecisionRound? ApprovedRound => _decisionRounds.SingleOrDefault(r => r.Outcome == DecisionOutcome.Approved);

    public static Submission Create(Actor editor, string title, DateTimeOffset now)
    {
        RequireRole(editor, UserRole.CountryEditor, "Only Country Editors can create submissions.");
        if (string.IsNullOrWhiteSpace(title))
            throw new ValidationException("title", "Title is required.");
        if (title.Length > 200)
            throw new ValidationException("title", "Title must be 200 characters or fewer.");

        var submission = new Submission
        {
            Id = Guid.NewGuid(),
            CountryCode = editor.CountryCode, // an Editor can only create submissions for their own country
            Title = title.Trim(),
            CreatedById = editor.UserId,
            CreatedAt = now,
            Status = SubmissionStatus.Draft,
            Version = 1,
        };
        submission.Audit(AuditAction.SubmissionCreated, editor, now, $"Created '{submission.Title}'.");
        return submission;
    }

    /// <summary>Access is scoped by country. Out-of-country callers get 404 so they cannot probe for ids.</summary>
    public void EnsureVisibleTo(Actor actor)
    {
        if (actor.CountryCode != CountryCode)
            throw new NotFoundException($"Submission {Id} was not found.");
    }

    /// <summary>
    /// Step 1, Editor side: snapshot the uploaded document and assign it to an eligible Reviewer.
    /// Allowed from Draft (first submission) or Returned (resubmission after revision).
    /// </summary>
    public DocumentSnapshot SubmitForDecision(Actor editor, User reviewer, IncomingDocument document, string? note, DateTimeOffset now)
    {
        EnsureVisibleTo(editor);
        RequireRole(editor, UserRole.CountryEditor, "Only Country Editors can submit the decision step.");
        if (Status is not (SubmissionStatus.Draft or SubmissionStatus.Returned))
            throw new InvalidStateException($"The decision step cannot be submitted while the submission is {Status}.");
        if (!reviewer.IsEligibleReviewerFor(CountryCode))
            throw new ValidationException("reviewerId", $"User '{reviewer.Id}' is not an active Country Reviewer for {CountryCode}.");

        var snapshot = DocumentSnapshot.Create(Id, _snapshots.Count + 1, document, editor.UserId, now);
        _snapshots.Add(snapshot);

        var round = DecisionRound.Open(Id, _decisionRounds.Count + 1, snapshot.Id, reviewer.Id, editor.UserId, note, now);
        _decisionRounds.Add(round);

        Status = SubmissionStatus.AwaitingDecision;
        Touch();
        Audit(AuditAction.DecisionSubmitted, editor, now,
            $"Round {round.RoundNumber}: document v{snapshot.VersionNumber} ('{snapshot.FileName}') assigned to reviewer '{reviewer.Id}'.",
            snapshot.Id);
        return snapshot;
    }

    /// <summary>Step 1, Reviewer side: approve the snapshot that was submitted in the current round.</summary>
    public void Approve(Actor reviewer, string? comment, DateTimeOffset now)
    {
        var round = RequireDecisionByAssignedReviewer(reviewer, "approve");
        round.Close(DecisionOutcome.Approved, comment, now);
        Status = SubmissionStatus.Approved;
        Touch();
        Audit(AuditAction.DecisionApproved, reviewer, now,
            $"Round {round.RoundNumber} approved.{FormatComment(comment)}", round.SnapshotId);
    }

    /// <summary>Step 1, Reviewer side: send the submission back to the Editor for revision. A reason is required.</summary>
    public void Return(Actor reviewer, string? comment, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(comment))
            throw new ValidationException("comment", "A comment explaining what to revise is required when returning a submission.");

        var round = RequireDecisionByAssignedReviewer(reviewer, "return");
        round.Close(DecisionOutcome.Returned, comment, now);
        Status = SubmissionStatus.Returned;
        Touch();
        Audit(AuditAction.DecisionReturned, reviewer, now,
            $"Round {round.RoundNumber} returned for revision.{FormatComment(comment)}", round.SnapshotId);
    }

    /// <summary>Step 2: after approval, the Editor records the recipient and the step is complete.</summary>
    public void Distribute(Actor editor, Recipient recipient, string? note, DateTimeOffset now)
    {
        EnsureVisibleTo(editor);
        RequireRole(editor, UserRole.CountryEditor, "Only Country Editors can complete the distribution step.");
        if (Status != SubmissionStatus.Approved)
            throw new InvalidStateException($"Distribution requires an approved decision step; the submission is {Status}.");
        if (!recipient.IsActive || recipient.CountryCode != CountryCode)
            throw new ValidationException("recipientId", $"Recipient '{recipient.Id}' is not an active recipient in {CountryCode}.");

        DistributionRecipientId = recipient.Id;
        DistributedById = editor.UserId;
        DistributedAt = now;
        DistributionNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        Status = SubmissionStatus.Distributed;
        Touch();
        Audit(AuditAction.DistributionCompleted, editor, now,
            $"Distributed approved document to recipient '{recipient.Id}'.", ApprovedRound!.SnapshotId);
    }

    private DecisionRound RequireDecisionByAssignedReviewer(Actor reviewer, string verb)
    {
        EnsureVisibleTo(reviewer);
        RequireRole(reviewer, UserRole.CountryReviewer, $"Only Country Reviewers can {verb} the decision step.");
        if (Status != SubmissionStatus.AwaitingDecision)
            throw new InvalidStateException($"There is no decision awaiting review; the submission is {Status}.");

        var round = CurrentRound!;
        if (round.ReviewerId != reviewer.UserId)
            throw new ForbiddenException($"Only the assigned reviewer can {verb} this submission.");
        return round;
    }

    private static void RequireRole(Actor actor, UserRole role, string message)
    {
        if (actor.Role != role)
            throw new ForbiddenException(message);
    }

    private void Touch() => Version++;

    private void Audit(AuditAction action, Actor actor, DateTimeOffset now, string details, Guid? snapshotId = null) =>
        _auditTrail.Add(new AuditEntry(Id, _auditTrail.Count + 1, action, actor.UserId, actor.Role, now, details, snapshotId));

    private static string FormatComment(string? comment) =>
        string.IsNullOrWhiteSpace(comment) ? string.Empty : $" Comment: {comment.Trim()}";
}
