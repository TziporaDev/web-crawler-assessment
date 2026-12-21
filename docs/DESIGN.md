# Web Crawler – Design

## 1. Architecture

```mermaid
flowchart TB
    UI["React UI<br/>Start Crawl · Job Details · History"]
    API["Crawl API<br/>ASP.NET Core 8 · /health"]
    DB[("SQL Server<br/>Jobs · Pages · Edges")]
    K[("Kafka<br/>topic: crawl-jobs")]
    W["Crawl Worker<br/>.NET 8 BackgroundService · /health"]
    WEB(("Target website"))
    DLQ[("Kafka<br/>topic: crawl-jobs-dlq")]

    UI -- "① POST /api/jobs {url, maxDepth}" --> API
    API -- "② ONE transaction: INSERT Job (Pending) + INSERT OutboxMessage" --> DB
    API -. "③ 202 Accepted {jobId} (returned immediately)" .-> UI
    DB -- "④ Outbox publisher (API background service) reads unsent rows" --> K
    K -- "⑤ consume" --> W
    W -- "⑥ HTTP GET pages (timeout + retries)" --> WEB
    W -- "⑦ Running → upsert Pages / Edges + progress → Completed" --> DB
    W -. "poison message / retries exhausted" .-> DLQ
    UI -- "⑧ every 2s: GET /api/jobs/{jobId}<br/>⑨ when Completed: GET /api/jobs/{jobId}/tree" --> API
    API -- "read status · tree · history" --> DB
```

**Numbered flow:** ① the UI sends the URL → ② the API saves the Pending job **and** an outbox message **in one transaction** → ③ **returns the jobId to the UI immediately** → ④ the outbox publisher sends the message to Kafka and marks it sent → ⑤ the worker consumes the message → ⑥ fetches the pages → ⑦ saves pages, edges and progress, and marks the job Completed → ⑧ the UI polls the status with the jobId → ⑨ when Completed, the UI loads the tree.

**Migrations:** only the API applies EF Core migrations on startup (EF Core 8 has no migration lock); compose starts the worker after the API is healthy.

**Projects**
| Project | Responsibility |
|---|---|
| `Crawler.Api` | REST endpoints, validation, creates jobs, publishes messages |
| `Crawler.Worker` | Kafka consumer, crawling, progress updates |
| `Crawler.Core` | Domain: URL normalization, link extraction, Domain Link Ratio, entities (no I/O) |
| `Crawler.Infrastructure` | EF Core DbContext, repositories, Kafka producer/consumer |
| `Crawler.Tests` | Unit tests (normalization, ratio) + integration test with HTML fixtures |
| `web/` | React + Vite + TypeScript |

## 2. Flow (sequence)

```mermaid
sequenceDiagram
    actor U as User
    participant UI as React
    participant API as Crawl API
    participant DB as SQL Server
    participant K as Kafka
    participant W as Worker

    U->>UI: enter URL, click Start Crawl
    UI->>API: POST /api/jobs {url, maxDepth}
    API->>API: validate URL (http/https, absolute)
    API->>DB: BEGIN TRAN · INSERT Job (Pending) · INSERT OutboxMessage · COMMIT
    API-->>UI: 202 {jobId}
    Note over API,K: Outbox publisher (background service in the API), every 1s
    API->>DB: SELECT unsent OutboxMessages
    API->>K: publish {jobId, url, maxDepth} key=jobId
    API->>DB: UPDATE OutboxMessage SET SentAt = now
    UI->>UI: navigate to /jobs/{jobId}
    K->>W: deliver message
    W->>DB: status=Running, StartedAt
    loop BFS until maxDepth or 200 pages
        W->>W: fetch page (timeout + retries)
        W->>W: extract + normalize links, compute ratio
        W->>DB: upsert Page + Edges, PagesCrawled++
    end
    W->>DB: status=Completed, CompletedAt
    W->>K: commit offset
    loop every 2s while Pending/Running
        UI->>API: GET /api/jobs/{jobId}
        API-->>UI: status + progress
    end
    UI->>API: GET /api/jobs/{jobId}/tree
    API-->>UI: tree JSON
```

### Step by step

| # | Who | What happens | Stored / sent |
|---|---|---|---|
| 1 | User | Enters `https://example.com`, clicks Start Crawl | – |
| 2 | React | `POST /api/jobs { url, maxDepth: 2 }` | HTTP request |
| 3 | API | Validates the URL (absolute, http/https). Invalid -> 400 | – |
| 4 | API | **One transaction:** inserts the Job (`Status = Pending`) and an OutboxMessage | DB: Jobs + OutboxMessages |
| 5 | API | Returns `202 { jobId }` immediately | HTTP response |
| 6 | Outbox publisher | Every 1s: reads unsent outbox rows, publishes them (key = jobId), sets `SentAt` | Kafka: `crawl-jobs` |
| 7 | React | Navigates to Job Details, polls every 2s | – |
| 8 | Worker | Consumes the message. Job already finished -> skip (idempotency) | – |
| 9 | Worker | `Status = Running`, `StartedAt` | DB: Jobs |
| 10 | Worker | Fetches the page (timeout + retries) | HTTP GET |
| 11 | Worker | Extracts `<a href>`, normalizes, computes the ratio | – |
| 12 | Worker | Upserts the page, its links and edges; `PagesCrawled++` | DB: Pages, Edges, Jobs |
| 13 | Worker | Queues new internal links; repeats 10–12 until maxDepth or 200 pages | – |
| 14 | Worker | `Status = Completed`, `CompletedAt`; commits the Kafka offset | DB + Kafka |
| 15 | React | Sees Completed, stops polling, calls `GET /api/jobs/{id}/tree` | – |
| 16 | React | Shows the tree with the ratio of each page | – |

## 2b. Worked example

Site: `example.com` links to `/about`, `/blog` and `google.com`. `/about` links back to `example.com`. `/blog` has no links.

**Pages**
| Id | NormalizedUrl | Depth | DiscoveredFrom | Internal | Crawled | Links | Internal links | Ratio |
|---|---|---|---|---|---|---|---|---|
| 1 | https://example.com | 0 | – | yes | yes | 3 | 2 | 0.67 |
| 2 | https://example.com/about | 1 | 1 | yes | yes | 1 | 1 | 1.00 |
| 3 | https://example.com/blog | 1 | 1 | yes | yes | 0 | 0 | 0 (no links) |
| 4 | https://google.com | 1 | 1 | no | no | – | – | – |

**Edges**
| Parent | Child | Meaning |
|---|---|---|
| 1 | 2 | example.com -> /about |
| 1 | 3 | example.com -> /blog |
| 1 | 4 | example.com -> google.com |
| 2 | 1 | /about -> example.com (cycle: stored, not crawled again) |

**Tree returned by the API** (built from `DiscoveredFromPageId`, no cycles)
```
example.com (0.67)
├── /about (1.00)
├── /blog (0)
└── google.com (external)
```

## 3. Database

```mermaid
erDiagram
    JOBS ||--o{ PAGES : contains
    JOBS ||--o{ EDGES : contains
    PAGES ||--o{ EDGES : "parent of"
    PAGES ||--o{ EDGES : "child of"
    PAGES ||--o{ PAGES : "discovered (tree)"

    JOBS {
        uniqueidentifier Id PK "sequential GUID"
        nvarchar(2048) Url
        nvarchar StartHost
        int MaxDepth
        nvarchar Status
        datetime2 CreatedAt
        datetime2 StartedAt
        datetime2 CompletedAt
        nvarchar(1000) FailureReason
        int PagesCrawled
        int PagesFailed
        int Attempts
        bit LimitReached
        decimal AverageRatio
        nvarchar LeaseOwner
        datetime2 LeaseUntil
        datetime2 UpdatedAt
    }
    PAGES {
        bigint Id PK
        uniqueidentifier JobId FK
        nvarchar(2048) NormalizedUrl
        binary UrlHash
        bigint DiscoveredFromPageId FK "Pages.Id, null for the start page"
        int Depth
        bit IsInternal
        bit IsCrawled
        int HttpStatus
        int OutgoingLinks
        int InternalLinks
        decimal DomainLinkRatio
        nvarchar(1000) Error
        int FetchDurationMs
        datetime2 CreatedAt
        datetime2 UpdatedAt
    }
    JOBS ||--o{ OUTBOX_MESSAGES : "published by"
    OUTBOX_MESSAGES {
        bigint Id PK
        uniqueidentifier MessageId
        uniqueidentifier JobId
        nvarchar Topic
        nvarchar Payload
        datetime2 CreatedAt
        datetime2 SentAt
        int Attempts
        nvarchar LastError
        datetime2 UpdatedAt
    }
    EDGES {
        uniqueidentifier JobId PK
        bigint ParentPageId PK
        bigint ChildPageId PK
        datetime2 CreatedAt
        datetime2 UpdatedAt
    }
```

**Keys and column sizes**
| | Decision | Why |
|---|---|---|
| `Jobs.Id` | `uniqueidentifier`, a **sequential GUID** (`SequentialGuid.Next()`, in the order SQL Server sorts GUIDs) | It is the clustered key. Random GUIDs insert into random places of the index (page splits, fragmentation); sequential GUIDs always append. The id is created in the API, because the outbox message needs it before the job is saved |
| `Pages.Id` | `bigint identity` | Grows by itself. The clustered index is `(JobId, Id)`, the primary key is a nonclustered index on `Id` |
| `Jobs.Url`, `Pages.NormalizedUrl` | `nvarchar(2048)` = `MaxUrlLength` | The setting can't be higher than the column (validated on startup). The API checks the raw **and** the normalized length (percent-encoding makes non-ASCII URLs longer). The worker does not store a link that is longer (it still counts in the ratio) |
| `Jobs.FailureReason`, `Pages.Error` | `nvarchar(1000)` | Text for people. It is cut to 1000 characters (ending with `...`) before it is saved, so a long exception message can't make a save fail |
| `Jobs.StartHost`, `LeaseOwner`, `Status` | `nvarchar(255)`, `(200)`, `(20)` | Host names are at most 253 characters |

**Isolation level: READ_COMMITTED_SNAPSHOT**
The migration `EnableReadCommittedSnapshot` turns on `READ_COMMITTED_SNAPSHOT` for the database. By default SQL Server readers take shared locks, so a `SELECT` waits while the worker has an uncommitted write on the same row (the job counters, the lease heartbeat, the pages of a page save). With row versioning, readers see the last committed version of the row and never wait, and the worker never waits for readers. The UI polls the job status every 2 seconds, so this matters: polling can't slow the crawl down. Checked on SQL Server: with an open write on a job row, a read of that row times out (error 1222) with the setting off, and answers in 0 ms with it on.
- Why a migration: it is a database setting, so it must be repeatable on every environment, and a plain `CREATE DATABASE` does not set it (new databases are copied from `model`).
- `ALTER DATABASE` can't run in a transaction, so the migration uses `suppressTransaction: true`. It uses `WITH ROLLBACK IMMEDIATE` (the switch needs exclusive access; other open connections are ended and reconnect) and `DB_NAME()`, so no database name is written in the code. It runs at API startup, before the worker starts.
- Cost: row versions are kept in `tempdb`. Our transactions are short, so this is small.

**Foreign keys and delete behavior**
| Foreign key | On delete | Why |
|---|---|---|
| `Pages.JobId`, `Edges.JobId`, `OutboxMessages.JobId` → `Jobs.Id` | **CASCADE** | Deleting a job deletes all its rows in one statement (used by the retention job, 6f) |
| `Edges.ParentPageId`, `Edges.ChildPageId` → `Pages.Id` | **NO ACTION** | See below |
| `Pages.DiscoveredFromPageId` → `Pages.Id` | **NO ACTION** | The tree can't point to a page that does not exist. See below |

Why every key to `Pages` is NO ACTION: SQL Server allows only **one cascade path** from a table to another table. `Jobs → Edges` and `Jobs → Pages → Edges` would be two paths, and a cascading key from `Pages` to itself is a cycle; SQL Server rejects both when the migration runs ("may cause cycles or multiple cascade paths"). The cascade comes from `Jobs` only. It is safe: the cascade from `Jobs` removes the pages and the edges in one statement, and NO ACTION is checked at the end of the statement, when nothing points to a deleted row any more. Deleting a single page by hand is blocked (error 547) while an edge or another page still points to it. Checked on SQL Server: deleting a job with 3,964 pages and 9,193 edges takes about 0.3 s.

**Indexes (performance)**
| Index | Why |
|---|---|
| `IX_Edges_ParentPageId`, `IX_Edges_ChildPageId`, `IX_Pages_DiscoveredFromPageId`, `IX_OutboxMessages_JobId` | Foreign-key indexes (added by EF Core): fast cascade deletes and joins |
| `IX_Jobs_CompletedAt` | Retention cleanup finds expired jobs |
| `IX_Jobs_Status_LeaseUntil (Status, LeaseUntil)` | Finds jobs whose worker died (lease expired) |
| `IX_Jobs_CreatedAt (CreatedAt DESC)` | History: most recent first + paging (`OFFSET/FETCH`) |
| `UX_Pages_JobId_UrlHash (JobId, UrlHash)` UNIQUE | Idempotency + de-dup. Hash (SHA-256) because SQL Server index keys are limited to 1700 bytes and URLs can be longer |
| `PK_Edges (JobId, ParentPageId, ChildPageId)` | Idempotency: the same edge cannot be inserted twice |
| Pages clustered on `(JobId, Id)`, nonclustered primary key on `Id` | All pages of one job are stored together, so the tree query reads one contiguous range, with no duplicated covering index |
| `UX_OutboxMessages_MessageId` UNIQUE | No duplicate message rows |
| `IX_OutboxMessages_SentAt` (filtered: `SentAt IS NULL`) | The publisher finds unsent messages fast |

**Index column order rule:** equality columns first (`WHERE JobId = @x AND Status = @y`), then the range / ORDER BY column last (`CreatedAt`, `LeaseUntil`). A date used for sorting or ranges goes at the end, otherwise the index can't be used for the equality filter.

Checked against our queries:
| Query | Index | Order OK? |
|---|---|---|
| History: `ORDER BY CreatedAt DESC` (no filter) | `(CreatedAt DESC)` | yes – only a sort column |
| History per user (future): `WHERE UserId = @u ORDER BY CreatedAt DESC` | `(UserId, CreatedAt DESC)` | yes – equality, then sort |
| Is this URL already in the job? `WHERE JobId = @j AND UrlHash = @h` | `(JobId, UrlHash)` UNIQUE | yes – two equalities |
| Tree: `WHERE JobId = @j` | clustered `(JobId, Id)` | yes – one contiguous range |
| The pages that one page links to: `WHERE JobId = @j AND UrlHash IN (...)` | `(JobId, UrlHash)` UNIQUE | yes – equality, then a seek per hash (checked in the query plan). The worker never reads all pages of a job to save one page |
| Outbox: `WHERE SentAt IS NULL ORDER BY CreatedAt` | filtered `(CreatedAt) WHERE SentAt IS NULL` | yes – filter in the index, sort column |
| Stuck jobs: `WHERE Status = 'Running' AND LeaseUntil < @now` | `(Status, LeaseUntil)` | yes – equality, then range |
| Retention: `WHERE CompletedAt < @cutoff` | `(CompletedAt)` | yes – only a range |

**Tree vs graph:** links form a graph (A→B and B→A). The tree uses `DiscoveredFromPageId` (the first parent that found the page in BFS), so there are no cycles. `Edges` keeps all links.

**External links:** stored as Pages with `IsInternal = 0`, `IsCrawled = 0` (counted in the ratio, never fetched).

## 4. Kafka

| Topic | Key | Purpose |
|---|---|---|
| `crawl-jobs` | jobId | Crawl requests. Key = jobId keeps one job on one partition |
| `crawl-jobs-dlq` | jobId | Poison messages / retries exhausted, with headers: error, attempts, original topic |

**Message schema (v1)**
```json
{
  "messageId": "guid",
  "jobId": "guid",
  "url": "https://example.com",
  "maxDepth": 2,
  "requestedAt": "2026-12-21T10:30:00Z",
  "schemaVersion": 1
}
```

**Delivery:** manual offset commit **after** processing = at-least-once.

## 4b. Creating a job: the transactional outbox

Why: saving the job and publishing to Kafka are two different systems. Without an outbox, if the DB insert succeeds and Kafka is down, the job stays `Pending` forever.

1. `POST /api/jobs` validates the request.
2. **One SQL transaction:** `INSERT Jobs` (Pending) + `INSERT OutboxMessages` (payload = the Kafka message). Both are saved, or neither.
3. The API returns `202 { jobId }` immediately.
4. `OutboxPublisher` (a `BackgroundService` inside the API) polls every 1s for rows with `SentAt IS NULL`, publishes them to `crawl-jobs`, then sets `SentAt`.
5. If Kafka is down, the row stays unsent and is retried on the next poll.
6. If the publisher crashes after publishing but before `SentAt`, the message is sent twice. That is safe because the worker is idempotent (at-least-once end to end).

## 5. Idempotency
- Job already `Completed` / `Failed` / `Canceled` -> skip the message, commit.
- Pages: upsert by unique `(JobId, UrlHash)`.
- Edges: insert-if-not-exists by primary key `(JobId, ParentPageId, ChildPageId)`.
- Same message delivered twice -> same rows, no duplicates. Worker crash mid-job -> message is redelivered, crawl restarts, upserts skip existing rows.

## 5b. Same Kafka message delivered again while it is still being processed

**How it happens:** the worker is still crawling, but it doesn't commit the offset in time (for example the crawl takes longer than `max.poll.interval.ms`, or the consumer group rebalances). Kafka gives the **same message** to a worker again, so the same job can start again, even while the first run is still in the middle.

**What must NOT happen:** a crash because the second run inserts rows that already exist, or two workers crawling the same job at the same time.

**1. Job lease (compare-and-set, only one worker owns a job):**
```sql
UPDATE Jobs
SET Status = 'Running', LeaseOwner = @workerId, LeaseUntil = @now + 2 min,
    StartedAt = COALESCE(StartedAt, @now), UpdatedAt = @now
WHERE Id = @jobId
  AND (Status = 'Pending' OR (Status = 'Running' AND LeaseUntil < @now))
```
- 1 row updated → this worker owns the job and starts (or resumes) it.
- 0 rows and the job is finished → log `DuplicateDeliverySkipped`, commit the offset, done.
- 0 rows and the job is `Running` with a valid lease → **do not commit and do not skip**: wait until `LeaseUntil`, then try to claim again. Either the other run finishes (the job is now finished → skip) or its worker died (the lease expires → this run takes over). The message is never lost.
- Lease length 30s; the owner renews it every 10s (heartbeat). A dead worker is detected within 30s.

**2. Every write is safe to repeat (no crash on duplicate rows):**
- Pages: the worker first reads the ids of the pages that this page links to (`WHERE JobId = @j AND UrlHash IN (...)`), then inserts only the missing pages and edges, all in one `SaveChanges`. If two workers race, the unique-key violation (SQL errors 2601 / 2627) is caught and the save runs again (the lookup now finds the rows), not treated as a failure.
- Edges: the same lookup and the primary key `(JobId, ParentPageId, ChildPageId)`.
- Raw SQL and `ExecuteUpdate` statements (lease UPDATE, progress, finish) bypass the EF audit interceptor, so they set `UpdatedAt` themselves.
- Counters (`PagesCrawled`) are recalculated from the Pages table at the end, not only incremented, so a retry can't double-count.

**3. Resume instead of restart:** pages already in the table with `IsCrawled = 1` are not fetched again; the BFS frontier is rebuilt from the table.

**4. Kafka settings:** `AutoOffsetReset = Earliest` (a message published before the worker joins is not lost); topics are created at startup (`crawl-jobs` with 3 partitions, `crawl-jobs-dlq`); `max.poll.interval.ms` is above the job time limit (`Crawler__JobTimeoutMinutes`, default 10), so a normal job never triggers a rebalance.

## 5c. Worker rules (final, after design review)
- **Claim:** compare-and-set (5b); `Jobs.Attempts` is incremented on every claim. After `Kafka__MaxProcessingAttempts` (3) the message goes to the DLQ and the job is `Failed`.
- **Poison message** (can't be parsed): straight to the DLQ; the Kafka key is the jobId, so the job is marked `Failed` too. The offset is committed only after the DLQ write succeeds.
- **Start page unreachable / 404 / 403:** job `Failed` with a reason. No DLQ, no job-level retry (it is a result, not a crash).
- **Start page redirects to another host** (e.g. `example.com` → `www.example.com`): follow it once and use the final host as `StartHost` (saved on the job), so the crawl isn't empty.
- **Redirects inside the crawl:** the final URL is normalized; if it was already visited, the page is not crawled again.
- **Every page is saved atomically:** the page result, its new child pages and its edges in **one** `SaveChanges`. Existing hashes for the job are loaded once per page, new rows are added with `AddRange` (no per-link round trips); on a unique-key violation the page is reloaded and retried.
- **Failed page** (retries exhausted, over 2 MB, not HTML): saved with `Error`, the crawl continues. On resume, only pages with no result and no error are fetched.
- **Job time limit:** `Crawler__JobTimeoutMinutes` (10). On timeout the job is `Failed` ("Job time limit reached") and the partial tree is kept.
- **Finish:** `AverageRatio`, `PagesCrawled`, `PagesFailed` and `LimitReached` are computed from the Pages table and saved on the job.
- **SSRF:** the IP is checked in the HTTP `ConnectCallback`, so every connection, including redirects, is checked.
- **Scaling:** 3 partitions; each worker runs one job at a time; `docker compose up --scale worker=2` works (no fixed host port on the worker).

## 6. Retries and DLQ
| Failure | Transient? | Handling |
|---|---|---|
| HTTP timeout, 5xx, 429, network error | Yes | 3 retries, exponential backoff (1s, 2s, 4s) |
| 4xx (404, 403) on a page | No | Save page with error, continue crawling |
| SQL transient error (deadlock, timeout) | Yes | EF Core retry on failure |
| Invalid JSON / unknown schema | No (poison) | Straight to DLQ |
| Job processing fails after 3 attempts | – | DLQ + job `Failed` with FailureReason |

## 6b. Audit columns
Every table has `CreatedAt` and `UpdatedAt` (UTC, `datetime2`). They are set automatically in one place: an EF Core `SaveChanges` interceptor, so no code can forget them.

## 6c. Observability: tracking any job, message or failure

**Correlation:** every log line, metric and message carries the `jobId`. The `jobId` is also the correlation id (one job = one business flow); `messageId` identifies a single Kafka delivery.
| Where | How |
|---|---|
| API request | `jobId` and `traceId` added to the log scope; returned in error responses |
| Outbox → Kafka | `jobId` = message key; headers `correlationId`, `messageId`, `attempt` |
| Worker | `using (logger.BeginScope({ jobId, messageId }))` → every log line inside has them |

**Structured logs** (JSON console, ready for Kibana / Seq). Key events, each with `jobId`:
| Event | Level | Extra fields |
|---|---|---|
| `JobCreated` | Information | url, maxDepth |
| `OutboxMessagePublished` / `OutboxPublishFailed` | Info / Warning | messageId, attempt, error |
| `JobStarted` | Information | messageId, attempt |
| `PageCrawled` | Debug | url, depth, statusCode, durationMs, links, ratio |
| `PageFetchFailed` | Warning | url, statusCode, attempt, transient (true/false) |
| `JobCompleted` | Information | pagesCrawled, pagesFailed, durationMs, limitReached |
| `JobFailed` | Error | reason, exception |
| `MessageSentToDlq` | Error | messageId, attempts, error |

**Metrics** (`System.Diagnostics.Metrics` + OpenTelemetry, exposed at `/metrics` in Prometheus format):
| Metric | Type | Tags |
|---|---|---|
| `crawler_jobs_created_total` | Counter | – |
| `crawler_jobs_finished_total` | Counter | status (Completed / Failed) |
| `crawler_job_duration_seconds` | Histogram | status |
| `crawler_pages_crawled_total` | Counter | result (ok / error) |
| `crawler_page_fetch_duration_ms` | Histogram | statusCode |
| `crawler_fetch_retries_total` | Counter | reason |
| `crawler_dlq_messages_total` | Counter | reason |
| `crawler_outbox_pending` | Gauge | – |

**Per-job statistics** in `GET /api/jobs/{id}`: pagesCrawled, pagesFailed, durationMs, averageRatio, limitReached. `AverageRatio` is computed once when the job finishes and stored on the job, so polling every 2s reads one row and never aggregates the Pages table.

**Health:** `/health` checks SQL Server and Kafka. In the API, Kafka down is **Degraded** (the outbox keeps accepting jobs); in the worker it is **Unhealthy**. Compose uses `restart: unless-stopped` for the API and the worker.

## 6d. Error handling

**Our exception classes** (in `Crawler.Core`):
| Exception | Meaning | HTTP / worker behavior |
|---|---|---|
| `CrawlerException` (base) | All our errors | – |
| `InvalidCrawlRequestException` | Bad URL / maxDepth | 400 |
| `JobNotFoundException` | Unknown jobId | 404 |
| `FetchException` (abstract base of the two below, has `StatusCode`) | Any failed page download | The engine catches this one type: save the page with the error, continue |
| `TransientFetchException` | Timeout, 5xx, 429, network | The fetcher retries with backoff; after the last retry it is a page error |
| `PermanentFetchException` | 404, 403, not HTML | Save page with error, continue |
| `PoisonMessageException` | Message can't be parsed / invalid | Straight to DLQ |

**Global handler** (the .NET equivalent of Spring's `@ControllerAdvice`): one `IExceptionHandler` registered with `app.UseExceptionHandler()`. It maps our exceptions to **ProblemDetails** (RFC 7807) responses:
```json
{ "type": "https://httpstatuses.io/404", "title": "Job not found", "status": 404,
  "detail": "Job 3f2a... does not exist", "jobId": "3f2a...", "traceId": "00-abc..." }
```
Unexpected exceptions → 500 with a generic message (no stack trace to the client), full details in the log with the `traceId`.

## 6e. Configuration (per-request vs. system settings)

**Per request (stored on the Job):** `url` and `maxDepth`. The user chooses them in `POST /api/jobs`, so they are saved on the job: the worker reads them, the UI shows them, and we know later what each job was asked to do.

**System settings (never hard-coded):** strongly typed options classes (`IOptions<CrawlerOptions>`, like Spring's `@ConfigurationProperties`), read from `appsettings.json` and overridden by **environment variables**, which CI/CD and docker-compose inject per environment.

| Setting | Default | Environment variable |
|---|---|---|
| Default maxDepth (when the request has none) | 2 | `Crawler__DefaultMaxDepth` |
| Max allowed maxDepth (validation) | 5 | `Crawler__MaxAllowedDepth` |
| Max pages per job | 200 | `Crawler__MaxPagesPerJob` |
| HTTP timeout | 10s | `Crawler__HttpTimeoutSeconds` |
| HTTP retries | 3 | `Crawler__HttpRetryCount` |
| Max page size | 2 MB | `Crawler__MaxPageSizeBytes` |
| Delay before the first HTTP retry (doubles each time: 1s, 2s, 4s) | 1000 ms | `Crawler__HttpRetryBaseDelayMs` |
| Max redirects followed for one page | 5 | `Crawler__MaxRedirects` |
| User agent sent to the crawled sites | `WebCrawler/1.0` | `Crawler__UserAgent` |
| Max URL length (validation; at most 2048, the size of the database column) | 2048 | `Crawler__MaxUrlLength` |
| Job time limit | 10 min | `Crawler__JobTimeoutMinutes` |
| Job lease length / renew interval (5b) | 30s / 10s | `Crawler__LeaseSeconds`, `Crawler__LeaseRenewSeconds` |
| Message processing attempts before DLQ | 3 | `Kafka__MaxProcessingAttempts` |
| Partitions of `crawl-jobs` (the most workers that can run at the same time) | 3 | `Kafka__Partitions` |
| Consumer group of the workers | `crawl-worker` | `Kafka__ConsumerGroup` |
| Wait before the worker handles a failed message again | 5s | `Kafka__RetryDelaySeconds` |
| Kafka data | persisted in a Docker volume, like SQL Server, so `docker compose down` doesn't lose unconsumed messages | – |
| Kafka bootstrap servers | `kafka:29092` inside Docker, `localhost:9092` from the host | `Kafka__BootstrapServers` |
| Topics | crawl-jobs / crawl-jobs-dlq | `Kafka__Topic`, `Kafka__DlqTopic` |
| Outbox poll interval | 1s | `Outbox__PollIntervalSeconds` |
| Outbox batch size | 50 | `Outbox__BatchSize` |
| Kafka request timeout | 5s | `Kafka__RequestTimeoutSeconds` |
| History default / max page size | 20 / 100 | `History__DefaultPageSize`, `History__MaxPageSize` |
| SQL connection string | – | `ConnectionStrings__Crawler` |
| SQL password | local dev default in compose: `${MSSQL_SA_PASSWORD:-<dev default>}` | `MSSQL_SA_PASSWORD` (from `.env` or a CI secret in real environments) |

Rules: no real secrets in the repo (the local SQL password is a throwaway dev default, overridable by an environment variable, so `docker compose up` works with one command); every value has a safe default for local runs; options are validated on startup (`ValidateOnStart`), so a bad value fails fast.

## 6e-2. Environments and secrets (future – not implemented)
The assessment runs locally with Docker Compose only. In a real deployment:

| | Local (this repo) | Dev | Prod |
|---|---|---|---|
| Runs on | Docker Compose | Kubernetes (namespace `crawler-dev`) | Kubernetes (namespace `crawler-prod`) |
| Non-secret settings (6e) | `appsettings.json` + compose env | ConfigMap per environment (Helm values-dev.yaml) | ConfigMap per environment (Helm values-prod.yaml) |
| SQL password / connection string | throwaway dev default | Kubernetes Secret, injected as an environment variable | Kubernetes Secret (from Azure Key Vault via CSI driver / External Secrets) |
| Where the secret value lives | `.env` (git-ignored) | CI/CD secret store (GitHub Actions secrets / Azure DevOps library) | Key Vault, never in git or in CI logs |
| Deployed by | `docker compose up` | CI/CD pipeline on merge to `main` | CI/CD pipeline with manual approval |

Principles: the same Docker image runs in every environment; only configuration and secrets change. Secrets are never committed, printed in logs, or baked into images.

## 6f. Data retention
Pages and Edges grow fast: a job crawls up to 200 pages, but every discovered link (including external ones) becomes a Pages row, so one job can have thousands of rows. Old data is deleted:
- A `RetentionCleanupService` (BackgroundService) runs once a day and deletes jobs completed more than `Retention__Days` days ago (default 30).
- Foreign keys from Jobs use `ON DELETE CASCADE` (Jobs → Pages, Jobs → Edges, Jobs → OutboxMessages). Pages → Edges and Pages → Pages use `NO ACTION`, because SQL Server rejects two cascade paths to the same table (see section 3).
- Deletes run in batches of 1,000 to avoid long locks.
- Index `IX_Jobs_CompletedAt` finds expired jobs fast.

Status: documented; implemented only if time allows (see README "What I would do next").

## 6g. Tests (what proves correctness)

**Unit tests (Crawler.Core) – required:**
- URL normalization: every row of the table in 7c (relative, `../`, fragments, host case, trailing slash, default ports, protocol-relative, query kept).
- Ignored schemes: `mailto:`, `tel:`, `javascript:` are not counted.
- Domain Link Ratio: 2 of 4 internal = 0.5; zero links = 0; all internal = 1; duplicate links on a page counted once.
- Link extraction: `<a href>` only, unique per page, invalid hrefs skipped.

**Integration test – recommended by the spec (keep, do not cut):** uses SQLite in-memory (or the compose SQL Server), not EF InMemory, because EF InMemory ignores unique indexes.
- `CrawlEngine` with a fake `IPageFetcher` that serves local HTML fixtures (`tests/fixtures/site/*.html`), and the real repositories on a test database (or EF Core in-memory).
- Asserts: the right pages and edges, depth limit respected, max-pages limit respected, cycles crawled once, the ratio of each page, Completed status.
- **Idempotency test:** make the crawl fail after N pages, run it again, and check there are no duplicate Pages or Edges rows and the result equals a clean run.

**API tests (if time):** POST validation returns 400 ProblemDetails; unknown job returns 404.

**CI:** `.github/workflows/ci.yml` runs on every push to main and on pull requests: restore, build and test (.NET SDK from global.json), plus `docker compose build` to prove the images build.

## 7a. API

| Method + URL | Request | Response |
|---|---|---|
| `POST /api/jobs` | `{ url, maxDepth? }` | `202 { jobId }` · `400` invalid URL / maxDepth |
| `GET /api/jobs/{id}` | – | `200 { jobId, url, maxDepth, status, createdAt, startedAt, completedAt, pagesCrawled, pagesFailed, limitReached, failureReason }` · `404` |
| `GET /api/jobs/{id}/tree` | – | `200 { url, ratio, isInternal, isCrawled, httpStatus, error, outgoingLinks: [urls], children: [...] }` – each node lists its discovered outgoing links (required by the spec). Pending job → empty tree; Failed job → the partial tree saved so far |
| `GET /api/jobs?page=1&pageSize=20` | – | `200 { items: [...], page, pageSize, total }` (most recent first). `page < 1` or `pageSize` outside 1–100 → 400 |
| `GET /health` | – | `200 Healthy` (API and Worker) |

## 7b. React screens

| Screen | API calls | Shows |
|---|---|---|
| Start Crawl | `POST /api/jobs` | URL + maxDepth + button, then navigates to `/jobs/{id}` |
| Job Details | `GET /api/jobs/{id}` every 2s, then `/tree` once | Status, timestamps, "12 pages crawled", then the tree |
| History | `GET /api/jobs?page=` | Table: URL, status, created time. Click -> Job Details |

Every screen has a loading state and an error message.

## 7c. URL normalization

| Input (on page `https://example.com/blog/`) | Normalized |
|---|---|
| `/about` | `https://example.com/about` |
| `post-1` | `https://example.com/blog/post-1` |
| `../contact` | `https://example.com/contact` |
| `/about#team` | `https://example.com/about` |
| `HTTPS://Example.COM/About/` | `https://example.com/About` |
| `https://example.com:443/` | `https://example.com/` |
| `mailto:`, `tel:`, `javascript:` | ignored (not counted) |

## 7d. Interfaces (extensibility)

| Interface | Why |
|---|---|
| `IMessagePublisher` | Swap Kafka for RabbitMQ on the publishing side without touching the domain (consumers stay broker-specific: offsets and partitions don't map cleanly) |
| `IPageFetcher` | Real HTTP in production, local HTML fixtures in the integration test |
| `IJobRepository` / `IPageRepository` | Domain logic independent of EF Core |

## 7. Edge cases
| Case | Behavior |
|---|---|
| Invalid URL, non-http(s) scheme, or longer than 2,048 characters | 400 Bad Request |
| maxDepth < 0 or > 5 | 400 Bad Request |
| Start URL unreachable, or returns 404 / 403 | Job `Failed`, FailureReason (e.g. "Start page returned 404") |
| Start URL is not HTML | Job `Completed`, 1 page, ratio 0 |
| Relative links `/a`, `../b`, `c` | Resolved against the page URL |
| `#fragment` | Removed in normalization |
| Host case `Example.COM` | Lower-cased |
| Trailing slash `/about/` vs `/about` | Treated as the same (trailing slash removed, except root) |
| Default ports `:80` / `:443` | Removed |
| `mailto:`, `tel:`, `javascript:` | Ignored, not counted |
| Page with zero links | Ratio = 0 |
| Cycles A→B→A | Visited set per job, no reprocessing |
| 200 pages reached | Stop, job `Completed`, note "page limit reached" |
| Redirect to another host | Not followed further (outside the start domain) |
| `maxDepth = 0` | Only the start page is crawled |
| Protocol-relative link `//cdn.example.com/x` | Resolved with the page's scheme (`https://cdn.example.com/x`) |
| Link to the page itself (`/`, `#top`) | Counted as an internal link; not crawled again |
| Query strings `?a=1` | Kept (different query = different URL) |
| Content-Type `application/xhtml+xml` | Treated as HTML |
| Invalid jobId in the route (not a GUID) | 400; unknown GUID → 404 |
| Tree of a Pending job / Failed job | Empty tree / partial tree saved so far |
| **SSRF:** URL pointing to `localhost`, private IPs (10.x, 192.168.x, 172.16–31.x), `169.254.169.254`, or numeric tricks like `http://2130706433` | API: rejected with 400 |
| **SSRF via DNS:** a public host name that resolves to a private IP, or a redirect to one | Worker: resolves the IP and checks it **before connecting** (custom `ConnectCallback`), and again after every redirect; blocked pages are saved with an error |
| Duplicate Kafka message | Idempotent upserts, no duplicates |
| Same message redelivered while the first run is still crawling | Job lease: the second run sees a valid lease and skips; unique-key violations are treated as "already saved" (section 5b) |
| Worker crashes mid-job | Lease expires after 2 min; the redelivered message takes over and resumes from the saved pages |
| Kafka down when creating a job | Job and outbox row are saved anyway; the publisher retries until Kafka is back (transactional outbox) |
| Publisher sends, then crashes before `SentAt` | Message is sent again → the worker is idempotent, no duplicates |
