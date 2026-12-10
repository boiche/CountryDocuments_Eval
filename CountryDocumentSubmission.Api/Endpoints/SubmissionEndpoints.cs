using System.Security.Claims;
using CountryDocumentSubmission.Api.Application;
using CountryDocumentSubmission.Api.Domain;
using CountryDocumentSubmission.Api.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace CountryDocumentSubmission.Api.Endpoints;

public static class SubmissionEndpoints
{
    public static void MapApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();

        api.MapGet("/me", (ClaimsPrincipal user, SubmissionService svc, CancellationToken ct) =>
            svc.GetUserAsync(user.ToActor().UserId, ct));

        // Lookups the Editor needs to fill in the two steps, already scoped to the caller's country.
        api.MapGet("/reviewers", (ClaimsPrincipal user, SubmissionService svc, CancellationToken ct) =>
            svc.ListEligibleReviewersAsync(user.ToActor(), ct));
        api.MapGet("/recipients", (ClaimsPrincipal user, SubmissionService svc, CancellationToken ct) =>
            svc.ListRecipientsAsync(user.ToActor(), ct));

        var submissions = api.MapGroup("/submissions").WithTags("Submissions");

        submissions.MapGet("/", (SubmissionStatus? status, ClaimsPrincipal user, SubmissionService svc, CancellationToken ct) =>
            svc.ListAsync(user.ToActor(), status, ct));

        submissions.MapPost("/", async (CreateSubmissionRequest request, ClaimsPrincipal user, SubmissionService svc, CancellationToken ct) =>
        {
            var created = await svc.CreateAsync(user.ToActor(), request, ct);
            return Results.Created($"/api/submissions/{created.Id}", created);
        }).RequireAuthorization(Policies.Editor);

        submissions.MapGet("/{id:guid}", (Guid id, ClaimsPrincipal user, SubmissionService svc, CancellationToken ct) =>
            svc.GetAsync(user.ToActor(), id, ct));

        // Step 1 (Editor): upload the document, choose the reviewer, submit. multipart/form-data.
        submissions.MapPost("/{id:guid}/decision/submit", async (
                Guid id,
                [FromForm] string? reviewerId,
                [FromForm] string? note,
                IFormFile? file,
                ClaimsPrincipal user,
                SubmissionService svc,
                CancellationToken ct) =>
            {
                if (string.IsNullOrWhiteSpace(reviewerId))
                    throw new ValidationException("reviewerId", "A reviewer must be selected.");
                if (file is null)
                    throw new ValidationException("file", "A document file is required.");
                if (file.Length > DocumentRules.MaxSizeBytes)
                    throw new ValidationException("file", $"The document exceeds the {DocumentRules.MaxSizeBytes / (1024 * 1024)} MB limit.");

                using var buffer = new MemoryStream((int)file.Length);
                await file.CopyToAsync(buffer, ct);
                // Content type comes from the validated extension, not from the client header.
                var document = new IncomingDocument(file.FileName, DocumentRules.ContentTypeFor(file.FileName), buffer.ToArray());

                return await svc.SubmitDecisionAsync(user.ToActor(), id, reviewerId.Trim(), document, note, ct);
            })
            .RequireAuthorization(Policies.Editor)
            .DisableAntiforgery() // API is called with a header credential, not cookies, so CSRF does not apply.
            .WithMetadata(new RequestSizeLimitAttribute(DocumentRules.MaxSizeBytes + 64 * 1024));

        // Step 1 (assigned Reviewer): approve or return.
        submissions.MapPost("/{id:guid}/decision/approve", (Guid id, DecisionRequest? request, ClaimsPrincipal user, SubmissionService svc, CancellationToken ct) =>
            svc.ApproveAsync(user.ToActor(), id, request?.Comment, ct))
            .RequireAuthorization(Policies.Reviewer);

        submissions.MapPost("/{id:guid}/decision/return", (Guid id, DecisionRequest request, ClaimsPrincipal user, SubmissionService svc, CancellationToken ct) =>
            svc.ReturnAsync(user.ToActor(), id, request.Comment, ct))
            .RequireAuthorization(Policies.Reviewer);

        // Step 2 (Editor): record the recipient; completes the workflow.
        submissions.MapPost("/{id:guid}/distribution", (Guid id, DistributeRequest request, ClaimsPrincipal user, SubmissionService svc, CancellationToken ct) =>
            svc.DistributeAsync(user.ToActor(), id, request, ct))
            .RequireAuthorization(Policies.Editor);

        // History.
        submissions.MapGet("/{id:guid}/documents", (Guid id, ClaimsPrincipal user, SubmissionService svc, CancellationToken ct) =>
            svc.ListDocumentsAsync(user.ToActor(), id, ct));

        submissions.MapGet("/{id:guid}/documents/{snapshotId:guid}/content", async (Guid id, Guid snapshotId, ClaimsPrincipal user, SubmissionService svc, CancellationToken ct) =>
        {
            var (snapshot, content) = await svc.GetDocumentAsync(user.ToActor(), id, snapshotId, ct);
            return Results.File(content, snapshot.ContentType, snapshot.FileName);
        });

        submissions.MapGet("/{id:guid}/audit", (Guid id, ClaimsPrincipal user, SubmissionService svc, CancellationToken ct) =>
            svc.GetAuditTrailAsync(user.ToActor(), id, ct));
    }
}

public static class Policies
{
    public const string Editor = nameof(Editor);
    public const string Reviewer = nameof(Reviewer);
}
