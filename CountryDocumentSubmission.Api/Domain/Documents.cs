using System.Security.Cryptography;

namespace CountryDocumentSubmission.Api.Domain;

/// <summary>A file as received from the client, before it becomes a snapshot.</summary>
public sealed record IncomingDocument(string FileName, string ContentType, byte[] Content);

/// <summary>
/// Immutable copy of the document taken at the moment the decision step was submitted.
/// Metadata lives here; the bytes live in <see cref="DocumentContent"/> so loading a submission
/// does not pull every file into memory. The DbContext rejects any update or delete of either.
/// </summary>
public sealed class DocumentSnapshot
{
    private DocumentSnapshot() { } // EF

    public Guid Id { get; private set; }
    public Guid SubmissionId { get; private set; }
    public int VersionNumber { get; private set; }
    public string FileName { get; private set; } = null!;
    public string ContentType { get; private set; } = null!;
    public long SizeBytes { get; private set; }
    public string Sha256 { get; private set; } = null!;
    public string UploadedById { get; private set; } = null!;
    public DateTimeOffset UploadedAt { get; private set; }
    public DocumentContent Content { get; private set; } = null!;

    internal static DocumentSnapshot Create(Guid submissionId, int versionNumber, IncomingDocument document,
        string uploadedById, DateTimeOffset now)
    {
        DocumentRules.Validate(document);
        var id = Guid.NewGuid();
        // Copy the bytes so later changes to the caller's buffer cannot alter the snapshot.
        var bytes = document.Content.ToArray();
        return new DocumentSnapshot
        {
            Id = id,
            SubmissionId = submissionId,
            VersionNumber = versionNumber,
            FileName = Path.GetFileName(document.FileName.Trim()),
            ContentType = document.ContentType,
            SizeBytes = bytes.LongLength,
            Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)),
            UploadedById = uploadedById,
            UploadedAt = now,
            Content = new DocumentContent(id, bytes),
        };
    }
}

public sealed class DocumentContent
{
    private DocumentContent() { } // EF

    internal DocumentContent(Guid snapshotId, byte[] data)
    {
        SnapshotId = snapshotId;
        Data = data;
    }

    public Guid SnapshotId { get; private set; }
    public byte[] Data { get; private set; } = null!;
}

/// <summary>What the service accepts as a decision document.</summary>
public static class DocumentRules
{
    public const long MaxSizeBytes = 10 * 1024 * 1024;

    private static readonly Dictionary<string, (string ContentType, byte[] Signature)> Allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = ("application/pdf", "%PDF"u8.ToArray()),
        // DOCX is a ZIP container.
        [".docx"] = ("application/vnd.openxmlformats-officedocument.wordprocessingml.document", [0x50, 0x4B, 0x03, 0x04]),
    };

    public static IReadOnlyCollection<string> AllowedExtensions => Allowed.Keys;

    public static void Validate(IncomingDocument document)
    {
        if (string.IsNullOrWhiteSpace(document.FileName))
            throw new ValidationException("file", "A file name is required.");
        if (document.Content.Length == 0)
            throw new ValidationException("file", "The document is empty.");
        if (document.Content.LongLength > MaxSizeBytes)
            throw new ValidationException("file", $"The document exceeds the {MaxSizeBytes / (1024 * 1024)} MB limit.");

        var extension = Path.GetExtension(document.FileName);
        if (!Allowed.TryGetValue(extension, out var rule))
            throw new ValidationException("file", $"Only {string.Join(", ", Allowed.Keys)} files are accepted.");

        // Check the file's leading bytes rather than trusting the extension or the client's content type.
        if (!document.Content.AsSpan().StartsWith(rule.Signature))
            throw new ValidationException("file", $"The file content does not match the {extension} format.");
    }

    public static string ContentTypeFor(string fileName) =>
        Allowed.TryGetValue(Path.GetExtension(fileName), out var rule) ? rule.ContentType : "application/octet-stream";
}
