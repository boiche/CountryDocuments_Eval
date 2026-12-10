# Country Document Submission API

A small ASP.NET Core backend for the two-step country document workflow:

1. **Country decision**: an Editor uploads a document, picks an eligible Reviewer and submits. The assigned Reviewer approves it or returns it for revision. A returned submission can be revised and resubmitted as often as needed.
2. **Country distribution**: after approval, an Editor picks a recipient and the step is recorded as complete. Nothing is actually sent.

Every decision-step submission stores an immutable snapshot of the document. Every workflow action is written to an audit trail that you can read through the API.

**Stack:** .NET 10 (LTS), ASP.NET Core minimal APIs, EF Core 10 with SQLite, xUnit with `WebApplicationFactory`. .NET 8 reached end of support in November 2026, so .NET 10 is the supported LTS.

## Run it

You need the .NET 10 SDK.

```bash
dotnet run --project CountryDocumentSubmission.Api --launch-profile http
```

- The API listens on `http://localhost:5113`. **Swagger UI** is at [`/swagger`](http://localhost:5113/swagger) (the root redirects there), and the OpenAPI document is at `/openapi/v1.json`.
- In Swagger, click **Authorize**, enter a user id from the table below (for example `ard-editor-ana`), and every request sends it as `X-User-Id`. To act as someone else, for example the reviewer, log out and authorize again. The decision submit endpoint has a file picker for the upload.
- On startup it creates `country-documents.db` (SQLite) next to the project and seeds fictional data. Delete the file to start over.
- [`requests.http`](requests.http) walks through the whole workflow. You can run it from VS Code (REST Client), Rider or Visual Studio.

**Authentication (development only).** Send `X-User-Id: <seeded user id>` with each request. The handler looks the user up and issues `role` and `country` claims.

| User id                                 | Role                           | Country        |
| --------------------------------------- | ------------------------------ | -------------- |
| `bul-editor-ana`, `bul-editor-ivo`      | Country Editor                 | BUL (Bulgaria) |
| `bul-reviewer-mila`, `bul-reviewer-teo` | Country Reviewer               | BUL            |
| `bul-reviewer-old`                      | Country Reviewer, **inactive** | BUL            |
| `rom-editor-lea`                        | Country Editor                 | ROM (Romania)  |
| `rom-reviewer-sam`                      | Country Reviewer               | ROM            |

Recipients: `bul-ministry-health`, `bul-statistics-office`, `rom-ministry-health`.

## Test it

```bash
dotnet test
```

There are 34 tests in three groups:

- **Domain tests** (`SubmissionDomainTests`): the aggregate's rules with no host or database.
- **API tests** (`WorkflowTests`, `AuthorizationTests`): the real app over HTTP, with a fresh in-memory SQLite database per test. They cover the happy path, return and resubmit with history preserved, the rule that only the assigned reviewer can decide, country isolation, invalid state transitions, reviewer and recipient eligibility, and file validation.
- **Persistence tests** (`HistoryIntegrityTests`): snapshots and audit entries cannot be updated or deleted, and two concurrent decisions cannot both be saved.

> On Windows, if the repository sits in a very deep folder, `testhost.exe` can fail with "The directory name is invalid" because of the 260-character path limit. Clone it to a shorter path.