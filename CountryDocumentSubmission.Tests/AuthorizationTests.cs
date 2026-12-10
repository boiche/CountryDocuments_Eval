using System.Net;
using System.Net.Http.Json;
using CountryDocumentSubmission.Api.Application;
using CountryDocumentSubmission.Api.Domain;
using CountryDocumentSubmission.Tests.Support;
using static CountryDocumentSubmission.Api.Infrastructure.SeedData;

namespace CountryDocumentSubmission.Tests;

/// <summary>Who may do what: roles, the assigned reviewer, and country scope.</summary>
public sealed class AuthorizationTests : ApiTestBase
{
    [Fact]
    public async Task Requests_without_a_known_active_user_are_unauthenticated()
    {
        await ExpectStatus(await As(null).GetAsync("/api/submissions"), HttpStatusCode.Unauthorized);
        await ExpectStatus(await As("nobody").GetAsync("/api/submissions"), HttpStatusCode.Unauthorized);
        await ExpectStatus(await As(Users.ArdInactiveReviewer).GetAsync("/api/submissions"), HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Reviewers_cannot_create_submit_or_distribute()
    {
        var response = await As(Users.ArdReviewer).PostAsJsonAsync("/api/submissions", new CreateSubmissionRequest("x"), Json);
        await ExpectStatus(response, HttpStatusCode.Forbidden);

        var id = (await CreateSubmissionAsync(Users.ArdEditor)).Id;
        await ExpectStatus(await SubmitDecisionAsync(Users.ArdReviewer, id, Users.ArdReviewer, Pdf("v1")), HttpStatusCode.Forbidden);

        await ExpectStatus(await SubmitDecisionAsync(Users.ArdEditor, id, Users.ArdReviewer, Pdf("v1")), HttpStatusCode.OK);
        await ExpectStatus(await ApproveAsync(Users.ArdReviewer, id), HttpStatusCode.OK);
        await ExpectStatus(await DistributeAsync(Users.ArdReviewer, id, Recipients.ArdHealthMinistry), HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Editors_cannot_approve_or_return()
    {
        var id = (await CreateSubmissionAsync(Users.ArdEditor)).Id;
        await ExpectStatus(await SubmitDecisionAsync(Users.ArdEditor, id, Users.ArdReviewer, Pdf("v1")), HttpStatusCode.OK);

        await ExpectStatus(await ApproveAsync(Users.ArdEditor, id), HttpStatusCode.Forbidden);
        await ExpectStatus(await ReturnAsync(Users.ArdEditor2, id, "no"), HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Only_the_assigned_reviewer_can_decide()
    {
        var id = (await CreateSubmissionAsync(Users.ArdEditor)).Id;
        await ExpectStatus(await SubmitDecisionAsync(Users.ArdEditor, id, Users.ArdReviewer, Pdf("v1")), HttpStatusCode.OK);

        // Same country, same role, but not the one assigned.
        await ExpectStatus(await ApproveAsync(Users.ArdReviewer2, id), HttpStatusCode.Forbidden);
        await ExpectStatus(await ReturnAsync(Users.ArdReviewer2, id, "no"), HttpStatusCode.Forbidden);

        var details = await ReadAsync<SubmissionDetails>(await As(Users.ArdReviewer).GetAsync($"/api/submissions/{id}"));
        Assert.Equal(SubmissionStatus.AwaitingDecision, details.Status);
        Assert.Equal(DecisionOutcome.Pending, details.DecisionStep.Rounds.Single().Outcome);
    }

    [Fact]
    public async Task Previous_reviewer_loses_the_decision_when_a_resubmission_goes_to_someone_else()
    {
        var id = (await CreateSubmissionAsync(Users.ArdEditor)).Id;
        await ExpectStatus(await SubmitDecisionAsync(Users.ArdEditor, id, Users.ArdReviewer, Pdf("v1")), HttpStatusCode.OK);
        await ExpectStatus(await ReturnAsync(Users.ArdReviewer, id, "revise"), HttpStatusCode.OK);
        await ExpectStatus(await SubmitDecisionAsync(Users.ArdEditor, id, Users.ArdReviewer2, Pdf("v2")), HttpStatusCode.OK);

        await ExpectStatus(await ApproveAsync(Users.ArdReviewer, id), HttpStatusCode.Forbidden);
        await ExpectStatus(await ApproveAsync(Users.ArdReviewer2, id), HttpStatusCode.OK);
    }

    [Theory]
    [InlineData(Users.BrvReviewer)]          // reviewer in another country
    [InlineData(Users.ArdInactiveReviewer)]  // inactive reviewer
    [InlineData(Users.ArdEditor2)]           // not a reviewer
    [InlineData("does-not-exist")]
    public async Task Only_active_reviewers_of_the_submission_country_can_be_assigned(string reviewerId)
    {
        var id = (await CreateSubmissionAsync(Users.ArdEditor)).Id;
        await ExpectStatus(await SubmitDecisionAsync(Users.ArdEditor, id, reviewerId, Pdf("v1")), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Distribution_recipient_must_be_in_the_submission_country()
    {
        var id = (await CreateSubmissionAsync(Users.ArdEditor)).Id;
        await ExpectStatus(await SubmitDecisionAsync(Users.ArdEditor, id, Users.ArdReviewer, Pdf("v1")), HttpStatusCode.OK);
        await ExpectStatus(await ApproveAsync(Users.ArdReviewer, id), HttpStatusCode.OK);

        await ExpectStatus(await DistributeAsync(Users.ArdEditor, id, Recipients.BrvHealthMinistry), HttpStatusCode.BadRequest);
        await ExpectStatus(await DistributeAsync(Users.ArdEditor, id, "unknown-recipient"), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Users_from_another_country_cannot_see_or_act_on_a_submission()
    {
        var id = (await CreateSubmissionAsync(Users.ArdEditor)).Id;
        var submitted = await ReadAsync<SubmissionDetails>(
            await SubmitDecisionAsync(Users.ArdEditor, id, Users.ArdReviewer, Pdf("v1")));
        var snapshotId = submitted.Documents.Single().Id;

        var brvEditor = As(Users.BrvEditor);
        await ExpectStatus(await brvEditor.GetAsync($"/api/submissions/{id}"), HttpStatusCode.NotFound);
        await ExpectStatus(await brvEditor.GetAsync($"/api/submissions/{id}/audit"), HttpStatusCode.NotFound);
        await ExpectStatus(await brvEditor.GetAsync($"/api/submissions/{id}/documents"), HttpStatusCode.NotFound);
        await ExpectStatus(await brvEditor.GetAsync($"/api/submissions/{id}/documents/{snapshotId}/content"), HttpStatusCode.NotFound);
        await ExpectStatus(await ApproveAsync(Users.BrvReviewer, id), HttpStatusCode.NotFound);
        await ExpectStatus(await ReturnAsync(Users.BrvReviewer, id, "no"), HttpStatusCode.NotFound);

        var brvList = await ReadAsync<List<SubmissionSummary>>(await brvEditor.GetAsync("/api/submissions"));
        Assert.Empty(brvList);
        var ardList = await ReadAsync<List<SubmissionSummary>>(await As(Users.ArdReviewer2).GetAsync("/api/submissions"));
        Assert.Equal(id, ardList.Single().Id);
    }

    [Fact]
    public async Task Editors_create_submissions_only_for_their_own_country()
    {
        var created = await CreateSubmissionAsync(Users.BrvEditor);
        Assert.Equal(Borvania, created.CountryCode);
    }

    [Fact]
    public async Task Lookups_only_offer_eligible_reviewers_and_recipients_in_the_callers_country()
    {
        var reviewers = await ReadAsync<List<UserSummary>>(await As(Users.ArdEditor).GetAsync("/api/reviewers"));
        Assert.Equal([Users.ArdReviewer, Users.ArdReviewer2], reviewers.Select(r => r.Id).Order());

        var recipients = await ReadAsync<List<RecipientSummary>>(await As(Users.BrvEditor).GetAsync("/api/recipients"));
        Assert.Equal([Recipients.BrvHealthMinistry], recipients.Select(r => r.Id));
    }
}
