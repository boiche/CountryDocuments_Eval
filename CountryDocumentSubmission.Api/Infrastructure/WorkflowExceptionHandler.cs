using CountryDocumentSubmission.Api.Domain;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CountryDocumentSubmission.Api.Infrastructure;

/// <summary>Turns expected workflow failures into RFC 9457 problem responses with the right status code.</summary>
public sealed class WorkflowExceptionHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        var problem = exception switch
        {
            ValidationException e => new ValidationProblemDetails(new Dictionary<string, string[]> { [e.Field] = [e.Message] })
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "The request is invalid.",
                Detail = e.Message,
            },
            NotFoundException e => Problem(StatusCodes.Status404NotFound, "Not found.", e.Message),
            ForbiddenException e => Problem(StatusCodes.Status403Forbidden, "Not allowed.", e.Message),
            InvalidStateException e => Problem(StatusCodes.Status409Conflict, "Invalid workflow state.", e.Message),
            DbUpdateException e when IsConcurrentWrite(e) => Problem(StatusCodes.Status409Conflict, "Concurrent update.",
                "The submission was changed by someone else. Reload it and try again."),
            _ => null,
        };
        if (problem is null)
            return false;

        context.Response.StatusCode = problem.Status!.Value;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = problem,
            Exception = exception,
        });
    }

    /// <summary>
    /// Two writers racing on one submission are stopped either by the Version concurrency token or, when EF
    /// inserts the new child rows first, by the unique (SubmissionId, Sequence/RoundNumber/VersionNumber)
    /// indexes. Both mean "someone else got there first". The unique-constraint check is SQLite-specific.
    /// </summary>
    private static bool IsConcurrentWrite(DbUpdateException e) =>
        e is DbUpdateConcurrencyException
        || e.InnerException is SqliteException { SqliteErrorCode: 19, SqliteExtendedErrorCode: 2067 }; // SQLITE_CONSTRAINT_UNIQUE

    private static ProblemDetails Problem(int status, string title, string detail) =>
        new() { Status = status, Title = title, Detail = detail };
}
