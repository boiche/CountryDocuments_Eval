using System.Text;
using CountryDocumentSubmission.Api.Domain;

namespace CountryDocumentSubmission.Tests;

/// <summary>Fast tests of the aggregate's rules, with no web host or database.</summary>
public sealed class SubmissionDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly Actor Editor = new("ed", UserRole.CountryEditor, "ARD");
    private static readonly Actor ForeignEditor = new("ed-x", UserRole.CountryEditor, "BRV");
    private static readonly User ReviewerUser = new("rev", "Reviewer", UserRole.CountryReviewer, "ARD");
    private static readonly Actor Reviewer = new("rev", UserRole.CountryReviewer, "ARD");

    private static IncomingDocument Pdf(string text) =>
        new("doc.pdf", "application/pdf", Encoding.ASCII.GetBytes("%PDF-1.7 " + text));

    [Fact]
    public void Snapshot_is_a_copy_of_the_uploaded_bytes()
    {
        var submission = Submission.Create(Editor, "Report", Now);
        var document = Pdf("original");
        var snapshot = submission.SubmitForDecision(Editor, ReviewerUser, document, null, Now);

        document.Content[^1] = (byte)'X'; // caller mutates its buffer afterwards

        Assert.EndsWith("original", Encoding.ASCII.GetString(snapshot.Content.Data));
        Assert.NotSame(document.Content, snapshot.Content.Data);
    }

    [Fact]
    public void Each_submission_of_the_decision_step_creates_a_new_numbered_snapshot_and_round()
    {
        var submission = Submission.Create(Editor, "Report", Now);
        var v1 = submission.SubmitForDecision(Editor, ReviewerUser, Pdf("1"), null, Now);
        submission.Return(Reviewer, "fix", Now.AddHours(1));
        var v2 = submission.SubmitForDecision(Editor, ReviewerUser, Pdf("2"), null, Now.AddHours(2));
        submission.Approve(Reviewer, null, Now.AddHours(3));

        Assert.Equal([1, 2], submission.Snapshots.Select(s => s.VersionNumber));
        Assert.Equal([v1.Id, v2.Id], submission.DecisionRounds.Select(r => r.SnapshotId));
        Assert.Equal(v2.Id, submission.ApprovedRound!.SnapshotId);
        Assert.Equal(DecisionOutcome.Returned, submission.DecisionRounds[0].Outcome);
    }

    [Fact]
    public void Every_state_change_bumps_the_concurrency_version()
    {
        var submission = Submission.Create(Editor, "Report", Now);
        var start = submission.Version;
        submission.SubmitForDecision(Editor, ReviewerUser, Pdf("1"), null, Now);
        submission.Approve(Reviewer, null, Now);
        Assert.Equal(start + 2, submission.Version);
    }

    [Fact]
    public void Only_editors_create_and_the_country_comes_from_the_editor()
    {
        Assert.Throws<ForbiddenException>(() => Submission.Create(Reviewer, "Report", Now));
        Assert.Equal("BRV", Submission.Create(ForeignEditor, "Report", Now).CountryCode);
    }

    [Fact]
    public void Out_of_country_editor_is_told_the_submission_does_not_exist()
    {
        var submission = Submission.Create(Editor, "Report", Now);
        Assert.Throws<NotFoundException>(() =>
            submission.SubmitForDecision(ForeignEditor, ReviewerUser, Pdf("1"), null, Now));
    }

    [Fact]
    public void Failed_actions_leave_no_trace()
    {
        var submission = Submission.Create(Editor, "Report", Now);
        var foreignReviewer = new User("rev-x", "Other", UserRole.CountryReviewer, "BRV");

        Assert.Throws<ValidationException>(() =>
            submission.SubmitForDecision(Editor, foreignReviewer, Pdf("1"), null, Now));

        Assert.Equal(SubmissionStatus.Draft, submission.Status);
        Assert.Empty(submission.Snapshots);
        Assert.Empty(submission.DecisionRounds);
        Assert.Single(submission.AuditTrail); // only "created"
    }

    [Fact]
    public void Oversized_documents_are_rejected()
    {
        var big = new byte[DocumentRules.MaxSizeBytes + 1];
        "%PDF"u8.CopyTo(big);
        var ex = Assert.Throws<ValidationException>(() => DocumentRules.Validate(new("big.pdf", "application/pdf", big)));
        Assert.Equal("file", ex.Field);
    }
}
