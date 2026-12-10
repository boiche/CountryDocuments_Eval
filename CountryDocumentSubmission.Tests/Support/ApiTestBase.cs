using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CountryDocumentSubmission.Api.Application;
using CountryDocumentSubmission.Api.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace CountryDocumentSubmission.Tests.Support;

/// <summary>Runs the real application against a private in-memory SQLite database per test.</summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    private readonly string _connectionString = $"Data Source=tests-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
    private readonly SqliteConnection _keepAlive;

    public ApiFactory()
    {
        // A shared-cache in-memory database lives only while at least one connection is open.
        _keepAlive = new SqliteConnection(_connectionString);
        _keepAlive.Open();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", _connectionString);
    }

    public AppDbContext CreateDbContext() =>
        Services.CreateScope().ServiceProvider.GetRequiredService<AppDbContext>();

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
            _keepAlive.Dispose();
    }
}

public abstract class ApiTestBase : IDisposable
{
    protected static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    protected ApiFactory Factory { get; } = new();

    protected HttpClient As(string? userId)
    {
        var client = Factory.CreateClient();
        if (userId is not null)
            client.DefaultRequestHeaders.Add(DevHeaderAuthenticationHandler.HeaderName, userId);
        return client;
    }

    protected static byte[] Pdf(string text) => Encoding.ASCII.GetBytes($"%PDF-1.7\n% {text}\n%%EOF");

    protected static byte[] Docx(string text) => [0x50, 0x4B, 0x03, 0x04, .. Encoding.ASCII.GetBytes(text)];

    protected async Task<SubmissionDetails> CreateSubmissionAsync(string editorId, string title = "Annual immunisation report")
    {
        var response = await As(editorId).PostAsJsonAsync("/api/submissions", new CreateSubmissionRequest(title), Json);
        await ExpectStatus(response, HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<SubmissionDetails>(Json))!;
    }

    protected Task<HttpResponseMessage> SubmitDecisionAsync(string editorId, Guid submissionId, string? reviewerId,
        byte[]? content, string fileName = "decision.pdf", string? note = null)
    {
        var form = new MultipartFormDataContent();
        if (reviewerId is not null)
            form.Add(new StringContent(reviewerId), "reviewerId");
        if (note is not null)
            form.Add(new StringContent(note), "note");
        if (content is not null)
        {
            var file = new ByteArrayContent(content);
            file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            form.Add(file, "file", fileName);
        }
        return As(editorId).PostAsync($"/api/submissions/{submissionId}/decision/submit", form);
    }

    protected Task<HttpResponseMessage> ApproveAsync(string reviewerId, Guid submissionId, string? comment = null) =>
        As(reviewerId).PostAsJsonAsync($"/api/submissions/{submissionId}/decision/approve", new DecisionRequest(comment), Json);

    protected Task<HttpResponseMessage> ReturnAsync(string reviewerId, Guid submissionId, string? comment) =>
        As(reviewerId).PostAsJsonAsync($"/api/submissions/{submissionId}/decision/return", new DecisionRequest(comment), Json);

    protected Task<HttpResponseMessage> DistributeAsync(string editorId, Guid submissionId, string recipientId, string? note = null) =>
        As(editorId).PostAsJsonAsync($"/api/submissions/{submissionId}/distribution", new DistributeRequest(recipientId, note), Json);

    protected async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        await ExpectStatus(response, expected);
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    protected static async Task ExpectStatus(HttpResponseMessage response, HttpStatusCode expected)
    {
        if (response.StatusCode != expected)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.Fail($"Expected {(int)expected} {expected} but got {(int)response.StatusCode} {response.StatusCode}: {body}");
        }
    }

    public void Dispose()
    {
        Factory.Dispose();
        GC.SuppressFinalize(this);
    }
}
