using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using CountryDocumentSubmission.Api.Application;
using CountryDocumentSubmission.Api.Domain;
using CountryDocumentSubmission.Tests.Support;
using static CountryDocumentSubmission.Api.Infrastructure.SeedData;

namespace CountryDocumentSubmission.Tests;

/// <summary>End-to-end workflow behaviour through the HTTP API.</summary>
public sealed class WorkflowTests : ApiTestBase
{
    [Fact]
    public async Task Happy_path_completes_both_steps_and_records_every_action()
    {
        var created = await CreateSubmissionAsync(Users.ArdEditor);
        Assert.Equal(SubmissionStatus.Draft, created.Status);
        Assert.Equal(Bulgaria, created.CountryCode);

        var submitted = await ReadAsync<SubmissionDetails>(
            await SubmitDecisionAsync(Users.ArdEditor, created.Id, Users.ArdReviewer, Pdf("v1"), note: "Please review"));
        Assert.Equal(SubmissionStatus.AwaitingDecision, submitted.Status);
        Assert.Equal(Users.ArdReviewer, submitted.DecisionStep.AssignedReviewerId);
        Assert.Equal(StepStatus.Locked, submitted.DistributionStep.Status);

        var approved = await ReadAsync<SubmissionDetails>(await ApproveAsync(Users.ArdReviewer, created.Id, "Looks good"));
        Assert.Equal(SubmissionStatus.Approved, approved.Status);
        Assert.Equal(StepStatus.NotStarted, approved.DistributionStep.Status);

        var distributed = await ReadAsync<SubmissionDetails>(
            await DistributeAsync(Users.ArdEditor, created.Id, Recipients.ArdHealthMinistry));
        Assert.Equal(SubmissionStatus.Distributed, distributed.Status);
        Assert.Equal(StepStatus.Completed, distributed.DistributionStep.Status);
        Assert.Equal(Recipients.ArdHealthMinistry, distributed.DistributionStep.RecipientId);
        Assert.Equal(Users.ArdEditor, distributed.DistributionStep.DistributedById);

        var audit = await ReadAsync<List<AuditEntryView>>(await As(Users.ArdReviewer).GetAsync($"/api/submissions/{created.Id}/audit"));
        Assert.Equal(
            [AuditAction.SubmissionCreated, AuditAction.DecisionSubmitted, AuditAction.DecisionApproved, AuditAction.DistributionCompleted],
            audit.Select(a => a.Action));
        Assert.Equal([1, 2, 3, 4], audit.Select(a => a.Sequence));
        Assert.Equal([Users.ArdEditor, Users.ArdEditor, Users.ArdReviewer, Users.ArdEditor], audit.Select(a => a.ActorId));
    }

    [Fact]
    public async Task Return_and_resubmit_keeps_every_snapshot_and_approval_points_at_the_approved_one()
    {
        var id = (await CreateSubmissionAsync(Users.ArdEditor)).Id;
        var v1 = Pdf("first draft");
        var v2 = Pdf("revised draft");

        await ExpectStatus(await SubmitDecisionAsync(Users.ArdEditor, id, Users.ArdReviewer, v1, "draft.pdf"), HttpStatusCode.OK);
        var returned = await ReadAsync<SubmissionDetails>(await ReturnAsync(Users.ArdReviewer, id, "Section 3 needs sources"));
        Assert.Equal(SubmissionStatus.Returned, returned.Status);

        // A different Editor in the same country revises it and sends it to a different reviewer.
        await ExpectStatus(await SubmitDecisionAsync(Users.ArdEditor2, id, Users.ArdReviewer2, v2, "draft-revised.pdf"), HttpStatusCode.OK);
        var approved = await ReadAsync<SubmissionDetails>(await ApproveAsync(Users.ArdReviewer2, id));

        Assert.Equal(2, approved.Documents.Count);
        var (snap1, snap2) = (approved.Documents[0], approved.Documents[1]);
        Assert.Equal((1, "draft.pdf"), (snap1.VersionNumber, snap1.FileName));
        Assert.Equal((2, "draft-revised.pdf"), (snap2.VersionNumber, snap2.FileName));

        var rounds = approved.DecisionStep.Rounds;
        Assert.Equal(2, rounds.Count);
        Assert.Equal((snap1.Id, Users.ArdReviewer, DecisionOutcome.Returned, "Section 3 needs sources"),
            (rounds[0].SnapshotId, rounds[0].ReviewerId, rounds[0].Outcome, rounds[0].DecisionComment));
        Assert.Equal((snap2.Id, Users.ArdReviewer2, DecisionOutcome.Approved),
            (rounds[1].SnapshotId, rounds[1].ReviewerId, rounds[1].Outcome));
        Assert.Equal(snap2.Id, approved.DecisionStep.ApprovedSnapshotId);

        // The original bytes are still retrievable, unchanged.
        var client = As(Users.ArdEditor);
        var first = await client.GetByteArrayAsync($"/api/submissions/{id}/documents/{snap1.Id}/content");
        var second = await client.GetByteArrayAsync($"/api/submissions/{id}/documents/{snap2.Id}/content");
        Assert.Equal(v1, first);
        Assert.Equal(v2, second);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(v1)), snap1.Sha256);

        // Distribution after approval references the approved snapshot in the audit trail.
        await ExpectStatus(await DistributeAsync(Users.ArdEditor, id, Recipients.ArdStatsOffice), HttpStatusCode.OK);
        var audit = await ReadAsync<List<AuditEntryView>>(await client.GetAsync($"/api/submissions/{id}/audit"));
        Assert.Equal(snap2.Id, audit.Single(a => a.Action == AuditAction.DistributionCompleted).SnapshotId);
        Assert.Equal(
            [AuditAction.SubmissionCreated, AuditAction.DecisionSubmitted, AuditAction.DecisionReturned,
             AuditAction.DecisionSubmitted, AuditAction.DecisionApproved, AuditAction.DistributionCompleted],
            audit.Select(a => a.Action));
    }

    [Fact]
    public async Task Enums_are_returned_as_readable_names()
    {
        var response = await As(Users.ArdEditor).PostAsJsonAsync("/api/submissions", new CreateSubmissionRequest("Readable"), Json);
        await ExpectStatus(response, HttpStatusCode.Created);

        using var json = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;
        Assert.Equal("Draft", root.GetProperty("status").GetString());
        Assert.Equal("NotStarted", root.GetProperty("decisionStep").GetProperty("status").GetString());
        Assert.Equal("Locked", root.GetProperty("distributionStep").GetProperty("status").GetString());

        var me = await As(Users.ArdEditor).GetStringAsync("/api/me");
        Assert.Contains("\"role\":\"CountryEditor\"", me);
    }

    [Fact]
    public async Task Docx_documents_are_accepted()
    {
        var id = (await CreateSubmissionAsync(Users.ArdEditor)).Id;
        var details = await ReadAsync<SubmissionDetails>(
            await SubmitDecisionAsync(Users.ArdEditor, id, Users.ArdReviewer, Docx("word"), "decision.docx"));
        Assert.Equal("application/vnd.openxmlformats-officedocument.wordprocessingml.document", details.Documents.Single().ContentType);
    }

    [Fact]
    public async Task Invalid_state_transitions_are_rejected_with_409()
    {
        var id = (await CreateSubmissionAsync(Users.ArdEditor)).Id;

        // Nothing to approve or distribute yet.
        await ExpectStatus(await ApproveAsync(Users.ArdReviewer, id), HttpStatusCode.Conflict);
        await ExpectStatus(await DistributeAsync(Users.ArdEditor, id, Recipients.ArdHealthMinistry), HttpStatusCode.Conflict);

        await ExpectStatus(await SubmitDecisionAsync(Users.ArdEditor, id, Users.ArdReviewer, Pdf("v1")), HttpStatusCode.OK);
        // Cannot resubmit while a decision is pending, nor distribute before approval.
        await ExpectStatus(await SubmitDecisionAsync(Users.ArdEditor, id, Users.ArdReviewer, Pdf("v2")), HttpStatusCode.Conflict);
        await ExpectStatus(await DistributeAsync(Users.ArdEditor, id, Recipients.ArdHealthMinistry), HttpStatusCode.Conflict);

        await ExpectStatus(await ApproveAsync(Users.ArdReviewer, id), HttpStatusCode.OK);
        // Decisions are final; an approved submission cannot be re-decided or resubmitted.
        await ExpectStatus(await ApproveAsync(Users.ArdReviewer, id), HttpStatusCode.Conflict);
        await ExpectStatus(await ReturnAsync(Users.ArdReviewer, id, "too late"), HttpStatusCode.Conflict);
        await ExpectStatus(await SubmitDecisionAsync(Users.ArdEditor, id, Users.ArdReviewer, Pdf("v2")), HttpStatusCode.Conflict);

        await ExpectStatus(await DistributeAsync(Users.ArdEditor, id, Recipients.ArdHealthMinistry), HttpStatusCode.OK);
        await ExpectStatus(await DistributeAsync(Users.ArdEditor, id, Recipients.ArdStatsOffice), HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Returning_requires_a_comment()
    {
        var id = (await CreateSubmissionAsync(Users.ArdEditor)).Id;
        await ExpectStatus(await SubmitDecisionAsync(Users.ArdEditor, id, Users.ArdReviewer, Pdf("v1")), HttpStatusCode.OK);

        await ExpectStatus(await ReturnAsync(Users.ArdReviewer, id, "   "), HttpStatusCode.BadRequest);

        var details = await ReadAsync<SubmissionDetails>(await As(Users.ArdReviewer).GetAsync($"/api/submissions/{id}"));
        Assert.Equal(SubmissionStatus.AwaitingDecision, details.Status);
    }

    [Theory]
    [InlineData("notes.txt", "plain text")]
    [InlineData("fake.pdf", "not really a pdf")]
    [InlineData("fake.docx", "not a zip")]
    public async Task Unsupported_or_mislabelled_files_are_rejected(string fileName, string text)
    {
        var id = (await CreateSubmissionAsync(Users.ArdEditor)).Id;
        var response = await SubmitDecisionAsync(Users.ArdEditor, id, Users.ArdReviewer, System.Text.Encoding.ASCII.GetBytes(text), fileName);
        await ExpectStatus(response, HttpStatusCode.BadRequest);

        var details = await ReadAsync<SubmissionDetails>(await As(Users.ArdEditor).GetAsync($"/api/submissions/{id}"));
        Assert.Equal(SubmissionStatus.Draft, details.Status);
        Assert.Empty(details.Documents);
    }

    [Fact]
    public async Task Missing_file_or_reviewer_is_rejected()
    {
        var id = (await CreateSubmissionAsync(Users.ArdEditor)).Id;
        await ExpectStatus(await SubmitDecisionAsync(Users.ArdEditor, id, Users.ArdReviewer, content: null), HttpStatusCode.BadRequest);
        await ExpectStatus(await SubmitDecisionAsync(Users.ArdEditor, id, reviewerId: null, Pdf("v1")), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Empty_title_is_rejected()
    {
        var response = await As(Users.ArdEditor).PostAsJsonAsync("/api/submissions", new CreateSubmissionRequest(" "), Json);
        await ExpectStatus(response, HttpStatusCode.BadRequest);
    }
}
