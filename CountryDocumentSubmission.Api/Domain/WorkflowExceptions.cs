namespace CountryDocumentSubmission.Api.Domain;

/// <summary>Base type for expected workflow failures; mapped to ProblemDetails responses by the API.</summary>
public abstract class WorkflowException(string message) : Exception(message);

/// <summary>The resource does not exist, or the caller's country scope hides it (404).</summary>
public sealed class NotFoundException(string message) : WorkflowException(message);

/// <summary>The caller can see the resource but is not allowed to perform this action (403).</summary>
public sealed class ForbiddenException(string message) : WorkflowException(message);

/// <summary>The action is not valid in the submission's current state (409).</summary>
public sealed class InvalidStateException(string message) : WorkflowException(message);

/// <summary>The request itself is invalid (400).</summary>
public sealed class ValidationException(string field, string message) : WorkflowException(message)
{
    public string Field { get; } = field;
}
