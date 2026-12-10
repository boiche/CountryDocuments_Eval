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

- The API listens on `http://localhost:5113`. The OpenAPI document is at `/openapi/v1.json`.
- On startup it creates `country-documents.db` (SQLite) next to the project and seeds fictional data. Delete the file to start over.
- [`requests.http`](requests.http) walks through the whole workflow. You can run it from VS Code (REST Client), Rider or Visual Studio.

**Authentication (development only).** Send `X-User-Id: <seeded user id>` with each request. The handler looks the user up and issues `role` and `country` claims. The app refuses to start in the `Production` environment so this shortcut cannot ship by accident.

| User id | Role | Country |
|---|---|---|
| `ard-editor-ana`, `ard-editor-ivo` | Country Editor | ARD (Arendia) |
| `ard-reviewer-mila`, `ard-reviewer-teo` | Country Reviewer | ARD |
| `ard-reviewer-old` | Country Reviewer, **inactive** | ARD |
| `brv-editor-lea` | Country Editor | BRV (Borvania) |
| `brv-reviewer-sam` | Country Reviewer | BRV |

Recipients: `ard-ministry-health`, `ard-statistics-office`, `brv-ministry-health`.

## Test it

```bash
dotnet test
```

There are 33 tests in three groups:

- **Domain tests** (`SubmissionDomainTests`): the aggregate's rules with no host or database.
- **API tests** (`WorkflowTests`, `AuthorizationTests`): the real app over HTTP, with a fresh in-memory SQLite database per test. They cover the happy path, return and resubmit with history preserved, the rule that only the assigned reviewer can decide, country isolation, invalid state transitions, reviewer and recipient eligibility, and file validation.
- **Persistence tests** (`HistoryIntegrityTests`): snapshots and audit entries cannot be updated or deleted, and two concurrent decisions cannot both be saved.

> On Windows, if the repository sits in a very deep folder, `testhost.exe` can fail with "The directory name is invalid" because of the 260-character path limit. Clone it to a shorter path.

## API

All routes are under `/api` and require `X-User-Id`.

| Method & route | Who | What |
|---|---|---|
| `GET /me` | any | Current user |
| `GET /reviewers` | any | Active reviewers in the caller's country |
| `GET /recipients` | any | Active recipients in the caller's country |
| `GET /submissions?status=` | any | Submissions in the caller's country |
| `POST /submissions` `{title}` | Editor | Create a draft in the Editor's own country |
| `GET /submissions/{id}` | any (same country) | Status, both steps, all decision rounds, all document versions |
| `POST /submissions/{id}/decision/submit` | Editor | multipart: `file`, `reviewerId`, optional `note`. Snapshots the file and assigns the reviewer |
| `POST /submissions/{id}/decision/approve` `{comment?}` | assigned Reviewer | Approve the current round |
| `POST /submissions/{id}/decision/return` `{comment}` | assigned Reviewer | Return for revision (comment required) |
| `POST /submissions/{id}/distribution` `{recipientId, note?}` | Editor | Complete step 2 |
| `GET /submissions/{id}/documents` | any (same country) | All snapshots (metadata) |
| `GET /submissions/{id}/documents/{snapshotId}/content` | any (same country) | Download a snapshot |
| `GET /submissions/{id}/audit` | any (same country) | Audit trail in order |

Errors use RFC 9457 problem details:

| Status | Meaning |
|---|---|
| 400 | Invalid input (missing file, ineligible reviewer, missing return comment) |
| 401 | No known, active user |
| 403 | Wrong role, or not the assigned reviewer |
| 404 | Not found, **or in another country** |
| 409 | Not allowed in the current state, or a concurrent update |

### State machine

```
Draft â”€â”€submitâ”€â”€â–¶ AwaitingDecision â”€â”€approveâ”€â”€â–¶ Approved â”€â”€distributeâ”€â”€â–¶ Distributed
                     â–²        â”‚
             submit  â”‚        â”‚ return (comment required)
                     â”‚        â–¼
                     â””â”€â”€â”€â”€ Returned
```

## Design

```
CountryDocumentSubmission.Api
  Domain/          Submission aggregate, DecisionRound, DocumentSnapshot, AuditEntry, users, rules
  Application/     SubmissionService (load â†’ call domain â†’ save) and request/response contracts
  Infrastructure/  EF Core DbContext, seed data, dev auth handler, exception â†’ ProblemDetails mapping
  Endpoints/       Minimal API route definitions
CountryDocumentSubmission.Tests
```

**`Submission` is the aggregate root, and it owns the rules.** Its methods `SubmitForDecision`, `Approve`, `Return` and `Distribute` check role, country, assignment and state before they change anything. When they change something, they also append the audit entry. The service only loads data, calls the method and saves. The rules therefore hold no matter which endpoint drives them, and they can be unit-tested without HTTP. The endpoints also have declarative role policies (`Editor` and `Reviewer`) as a first line of defence. The domain checks stay authoritative, because "the assigned reviewer for this submission" can only be decided with the data loaded.

**Data model.**

- `Submission`: the workflow record. It holds the status, the country, and the distribution fields for step 2.
- `DecisionRound`: one per submission of step 1. It records which snapshot was sent, to which reviewer, by whom, and the outcome and comment.
- `DocumentSnapshot`: metadata plus a SHA-256 hash.
- `DocumentContent`: the bytes. They sit in a separate table so that loading a submission never loads files.
- `AuditEntry`: one row per action, with a per-submission sequence number.

The approved round points at the exact snapshot that was approved. Returned rounds and their snapshots stay in place.

**How history is protected**, from the inside out:

1. The domain gives no way to change a snapshot, an audit entry or a closed round. Snapshot bytes are copied when the snapshot is created.
2. `AppDbContext.SaveChanges` refuses any update or delete of `DocumentSnapshot`, `DocumentContent` or `AuditEntry`.
3. Unique indexes on (submission, version), (submission, round) and (submission, sequence).
4. Each snapshot stores a SHA-256 hash, so tampering can be detected later.

**Concurrency.** `Submission.Version` is an optimistic concurrency token that goes up on every change. When two decisions race, one wins and the other gets 409. Depending on the order EF writes rows, the unique indexes may catch the loser first; that is also mapped to 409.

**Audit entries are written with the state change, in the same transaction.** The trail can therefore never disagree with the data. The trade-off is that only workflow actions are audited. Reads such as document downloads are not.

## Assumptions

- Each user has **one role in one country**. Real deployments might need several. That would change `User` and the claims, not the workflow.
- **Any Editor in the submission's country** may submit, resubmit or distribute it, not only its creator. Country teams share the work, and the audit trail records who did what.
- An Editor can create submissions **only in their own country**, so the request has no country field.
- A resubmission may go to a **different reviewer**. The previous reviewer loses any say over the new round.
- Each submit **requires a file upload**, even if nothing changed, so every round has its own snapshot as the brief asks. A "resubmit the previous version" option would be easy to add by copying the previous snapshot.
- A **return requires a comment**. An approval comment is optional.
- A decision is final: an approved submission cannot be reopened, and distribution happens once, to one recipient.
- **Out-of-country access returns 404 rather than 403**, so callers cannot find out which submission IDs exist.
- Accepted files: **PDF and DOCX, up to 10 MB**. The file's first bytes are checked, not just the extension, and the stored content type comes from the validated extension.
- Recipients are a small seeded per-country directory. Distribution only records the choice.

## Trade-offs and what I'd do next

| Choice here | Why | In production |
|---|---|---|
| Header-based dev auth | The brief allows simplified auth | OIDC/JWT (for example Entra ID) issuing the same `role` and `country` claims. Nothing downstream changes |
| SQLite, `EnsureCreated`, no migrations | Runs anywhere with no setup | SQL Server or PostgreSQL with EF migrations |
| Files stored in the database | Simple, and the file is saved in the same transaction | Blob storage holding content-addressed (SHA-256), write-once objects, with only the metadata in SQL, plus virus scanning on upload |
| One project with folders | Easy to read for a small service | Split Domain, Application and Infrastructure into projects if it grows |
| Synchronous, no notifications | The brief says none are needed | Domain events with an outbox for notifications and delivery |

Other things I would add: paging and filtering on lists, rate limiting, structured audit details (JSON), audit of document downloads, and soft-deactivation workflows for users and recipients.

## Bonus: AI-assisted document preparation (sketch)

**Goal:** help an Editor draft a decision document from the country's existing library of PDF and DOCX files. The Editor stays the author, and the normal review workflow is unchanged.

1. **Ingest.** A background worker reads the repository. It extracts text and structure with a PDF parser (and OCR for scans) and with OpenXML for DOCX. It splits the text into chunks along headings, embeds each chunk, and stores it in a vector index together with metadata: country, document type, date, source file and page. Each chunk carries the same country scope as the rest of the system, so retrieval cannot leak documents across countries.
2. **Assist.** In a "Prepare draft" view, the Editor chooses a template (for example a decision memo) and states the purpose. The tool retrieves relevant passages from that country's documents only. An LLM fills in the template section by section, and **every statement cites its source file and page**. It can also flag conflicting figures between sources, missing required sections, and outdated references.
3. **Human in the loop.** The output is a DOCX draft that the Editor edits. The tool never submits anything. Once the Editor uploads the final file, it goes through `decision/submit` like any other. The audit trail records which sources and which model version contributed, for traceability.
4. **Safeguards.** Retrieval is filtered by the caller's country. Prompts and outputs are logged for review, with no training on the data. Answers must come from retrieved sources; uncited text is flagged. The model is chosen and hosted within the organisation's data-residency rules.

This fits the existing service as a separate "drafting" module. It calls the same authorization (country claims) and produces input for the existing workflow, without changing it.
