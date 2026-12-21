# Web Crawler – Senior Software Engineer Assessment

A job-based web crawler. You submit a URL, the crawl runs asynchronously through Kafka, results are stored in SQL Server, and a React UI shows the progress, the page tree and the Domain Link Ratio of every page.

Full design with diagrams, tables, a worked example and all edge cases: **[docs/DESIGN.md](docs/DESIGN.md)**

## How to run locally

### Prerequisites

| To do this | You need |
|---|---|
| Run the system | **Docker Desktop** (Docker Compose v2). Nothing else |
| Run the tests (`dotnet test`) | **.NET 8 SDK** (`global.json` asks for 8.0.100 or a newer 8.0 feature band) |
| Run the browser check (`web/e2e`) | **Node 22+** and **Google Chrome** (or set `CHROME_PATH`) |

**Apple Silicon (M1/M2/M3/M4):** the SQL Server image (`mcr.microsoft.com/mssql/server:2022-latest`) is built only for amd64, so Docker runs it under emulation (turn on "Use Rosetta for x86_64/amd64 emulation" in Docker Desktop). It starts more slowly (allow a minute or two for the first start) and needs at least 2 GB of memory for Docker. The other images run natively.

### Start

```bash
docker compose up -d --build --wait
```

The first build downloads the NuGet and npm packages and takes a few minutes. `--wait` returns when everything is healthy.

Ports on your machine (they must be free):

| Port | What |
|---|---|
| 3000 | React UI (nginx) |
| 8080 | Crawl API |
| 1433 | SQL Server (user `sa`, see the password note below) |
| 9092 | Kafka (for tools on your machine; the services talk to `kafka:29092` inside Docker) |
| random | Each worker (health and metrics): see `docker compose ps` |

| What | URL |
|---|---|
| React UI | http://localhost:3000 (nginx serves the app and forwards `/api` to the API) |
| Crawl API | http://localhost:8080/api/jobs |
| API health | http://localhost:8080/health |
| API metrics (Prometheus) | http://localhost:8080/metrics |

Try it from the command line:
```bash
curl -X POST http://localhost:8080/api/jobs -H "Content-Type: application/json" -d '{"url":"https://example.com","maxDepth":2}'
curl http://localhost:8080/api/jobs/{jobId}
curl http://localhost:8080/api/jobs/{jobId}/tree
curl "http://localhost:8080/api/jobs?page=1&pageSize=20"
```

More workers: `docker compose up -d --scale worker=2` (the `crawl-jobs` topic has 3 partitions, so up to 3 workers share the jobs; each worker gets a free host port, see `docker compose ps`).

Stop: `docker compose down` (add `-v` to delete the data).

The local SQL Server password is a throwaway development default. Override it with `MSSQL_SA_PASSWORD` in a `.env` file (see `.env.example`).

### Follow one job in the logs

The logs are JSON, one line per event, and every line about a job has its `jobId` in the log scope (API → outbox → worker). Put the id that `POST /api/jobs` returned in the command:

```bash
docker compose logs -t --no-log-prefix api worker | grep <jobId> | sort | grep -oE '"Message":"(Job|Outbox|Page|Message)[A-Za-z]+[^"]*"' | awk '!seen[$0]++'
```
```
"Message":"JobCreated https://example.com 2"
"Message":"OutboxMessagePublished 1"
"Message":"JobStarted 1"
"Message":"JobCompleted 1 0 4273 False"
```
For the complete lines, use only `docker compose logs --no-log-prefix api worker | grep <jobId>`. (`PageCrawled` is logged at Debug level, so it is not shown with the default settings.)

### Inspect the DLQ

Messages that can't be processed (not valid JSON, or a job that failed 3 times) go to the topic `crawl-jobs-dlq`, with the reason in the headers. The key is the `jobId`:

```bash
docker compose exec kafka /opt/kafka/bin/kafka-console-consumer.sh --bootstrap-server localhost:9092 --topic crawl-jobs-dlq --from-beginning --timeout-ms 5000 --formatter-property print.key=true --formatter-property print.headers=true
```
```
error:The message is not valid JSON,attempts:0,originalTopic:crawl-jobs,messageId:,correlationId:...   <key>   <message>
```
After 5 seconds without messages the consumer stops with a `TimeoutException`: that is normal. To create a message for a try: `echo "broken" | docker compose exec -T kafka /opt/kafka/bin/kafka-console-producer.sh --bootstrap-server localhost:9092 --topic crawl-jobs`.

## How to run the tests

```bash
dotnet test
```
No test needs Docker or the internet.
- **Unit tests:** URL normalization, link extraction, the Domain Link Ratio, request validation (including SSRF), exceptions, the audit interceptor, the outbox publisher, the tree builder, paging, and the HTTP fetcher (retries, redirects, size limit, private addresses blocked before connecting).
- **Integration tests:** the real crawl engine and repositories on an in-memory SQLite database (unlike EF Core's InMemory provider, SQLite enforces unique indexes), with local HTML files in `tests/fixtures/site` as the website. They check pages, edges, ratios, depth and page limits, cycles, redirects and a failed start page. The idempotency test crashes the crawl after 0 to 4 pages, runs it again, and checks that the rows are identical to a clean run.
- **Message handler tests:** job lease, duplicate delivery, waiting for a dead worker's lease, retries, the DLQ, poison messages and shutdown.
- **HTTP tests:** the real API and worker run in memory (`WebApplicationFactory`, SQLite, no Kafka): status codes and ProblemDetails, `/health`, and the `jobId` in the log scope.

**Every test case, with the edge case it covers and where it is tested: [docs/TESTS.md](docs/TESTS.md).**
- **Not covered by automated tests:** the React UI, and SQL Server itself. I checked both by hand: the whole flow in a headless browser against `http://localhost:3000` (start, progress, tree, history and error states), and the unique keys, cascade deletes and a killed worker against the real SQL Server and Kafka in Docker.

Check the UI end to end (with the system running; needs Node 22+ and Chrome, no `npm install`): `node web/e2e/ui-check.mjs`. It starts a crawl of `https://www.iana.org/` (depth 1) in a headless browser and checks progress, the tree, history and the error screens.


## Architecture in short

```
React UI ──REST──▶ Crawl API ──(one transaction: Job + Outbox)──▶ SQL Server
                       │                                             ▲
                       └─ Outbox publisher ──▶ Kafka crawl-jobs ──▶ Crawl Worker ──▶ target website
                                                     │                    │
                                                     └── crawl-jobs-dlq ◀─┘
```

| Project | Responsibility |
|---|---|
| `Crawler.Api` | REST endpoints, validation, creates jobs, outbox publisher |
| `Crawler.Worker` | Kafka consumer, crawling, progress updates |
| `Crawler.Core` | Domain: URL normalization, link extraction, Domain Link Ratio, entities, exceptions (no I/O) |
| `Crawler.Infrastructure` | EF Core (SQL Server), Kafka producer / consumer |
| `Crawler.Tests` | Unit and integration tests |
| `web/` | React + Vite + TypeScript, served by nginx |

## Key architectural choices

| Decision | Why | Alternative I rejected |
|---|---|---|
| **Kafka** | I know it well from production, so I could build retries, idempotency and a DLQ with confidence | RabbitMQ – fine too; the publisher is behind `IMessagePublisher` |
| **One message per job** (the worker crawls the whole job with BFS) | Completion detection and progress stay simple under the time limit | One message per page – better parallelism, more coordination (listed under next steps) |
| **Transactional outbox** | A DB transaction can't include Kafka; saving the job and publishing would be a dual write | Publish directly from the API – a job can stay Pending forever if Kafka is down |
| **SQL Server + EF Core** | Alteva's stack; migrations generated from the entities | – |
| **Idempotency in the database** (unique keys) | Correct even with several workers and redeliveries | In-memory de-duplication – lost on restart |
| **Job lease (compare-and-set)** | Only one worker processes a job; a dead worker's job is taken over | No lease – two workers could crawl the same job after a rebalance |
| **Tree from the first discovering parent; all links in Edges** | Links form a graph with cycles; the tree can't loop, and no link is lost | Build the tree from Edges – infinite with cycles |
| **Polling every 2s** | Simple and allowed by the spec | SSE / SignalR (stretch, listed under next steps) |

## Data model and SQL performance

Tables: `Jobs`, `Pages`, `Edges`, `OutboxMessages`. Every table has `CreatedAt` / `UpdatedAt`, set by one EF Core interceptor (statements that bypass it, like `ExecuteUpdate`, set `UpdatedAt` themselves).

| Choice | Why |
|---|---|
| `Jobs.Id` is a **sequential GUID** | It is the clustered key. Random GUIDs cause page splits and a fragmented table; sequential ones always append at the end |
| `Jobs.Url`, `Pages.NormalizedUrl` are `nvarchar(2048)`; `FailureReason`, `Error` are `nvarchar(1000)` | Not `nvarchar(max)`: the limit is explicit and a value can not grow without bound. The code respects it: messages are cut, the API checks the normalized URL length, and the worker does not store a link that is too long (it still counts in the ratio) |
| `READ_COMMITTED_SNAPSHOT` is on (a migration) | Readers see the last committed row instead of waiting for locks, so the UI polling the status every 2 seconds never blocks the worker's writes (and the worker never blocks the UI). Checked: with an open write on a job row, a read times out without it and answers in 0 ms with it |
| `Pages.DiscoveredFromPageId` has a foreign key to `Pages.Id` | The tree can't point to a page that does not exist |
| Only the keys to `Jobs` **cascade**; every key to `Pages` is `NO ACTION` | SQL Server allows one cascade path per table. Deleting a job removes its pages and edges in one statement (about 0.3 s for 3,964 pages and 9,193 edges). Deleting one page that is still referenced is blocked. See the comment in `CrawlerDbContext` |

| Index | Query it serves |
|---|---|
| `Jobs (CreatedAt DESC)` | History, most recent first, with `OFFSET / FETCH` |
| `Jobs (Status, LeaseUntil)` | Finding jobs whose worker died |
| `UNIQUE Pages (JobId, UrlHash)` | De-duplication and idempotency. SHA-256 hash, because SQL Server index keys are limited to 1,700 bytes and URLs can be longer |
| Pages clustered on `(JobId, Id)` | The tree query reads one contiguous range per job |
| `UrlHash IN (...)` lookup on `(JobId, UrlHash)` | Saving a page reads only the pages that it links to (an index seek per link), never all the pages of the job |
| `IX_Pages_DiscoveredFromPageId`, `IX_Edges_ParentPageId`, `IX_Edges_ChildPageId` | Foreign-key indexes: cascade deletes and joins do not scan the table |
| `PK Edges (JobId, ParentPageId, ChildPageId)` | Idempotent edges |
| `OutboxMessages (CreatedAt) WHERE SentAt IS NULL` | Filtered index: the publisher finds unsent messages fast |

Index column order: equality columns first, the range / sort column last.

## Message schema

Topic `crawl-jobs`, key = `jobId`, headers `correlationId` (= jobId), `messageId`, `attempt`.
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

## Idempotency strategy

The worker assumes at-least-once delivery. The same message delivered twice must not create duplicate rows:
- **Job claim:** a compare-and-set `UPDATE` that succeeds only if the job is Pending, or Running with an expired lease. A finished job is skipped; a job with a valid lease is retried after the lease expires, so no message is lost.
- **Pages:** unique index on `(JobId, UrlHash)`; a unique-key violation is treated as "already saved".
- **Edges:** composite primary key.
- **Each page is saved atomically:** the page result, its new child pages and edges in one `SaveChanges`.
- **Counters** (`PagesCrawled`, `AverageRatio`, ...) are recalculated from the table at the end, so a retry can't double-count.
- A crashed job resumes from the pages already saved.

## Retry policy and DLQ

| Failure | Transient? | Handling |
|---|---|---|
| HTTP timeout, 5xx, 429, network error | Yes | 3 retries with exponential backoff |
| 404 / 403 / not HTML / over 2 MB on a page | No | Page saved with the error, crawl continues |
| Start page unreachable, 404 or 403 | No | Job `Failed` with a reason (a result, not a crash – no DLQ) |
| SQL transient error | Yes | EF Core retry on failure |
| Message can't be parsed (poison) | No | Straight to `crawl-jobs-dlq`; the job (from the message key) is marked `Failed` |
| Job processing fails 3 times | – | `crawl-jobs-dlq` + job `Failed` |
| Kafka down when a job is created | Yes | The outbox keeps the message and retries every second |

The offset is committed only after the job is finished or the DLQ write succeeds.

## Observability

- **Structured JSON logs** with `jobId` in the log scope everywhere (API → outbox → Kafka headers → worker), so one `jobId` shows the whole path. Event names: `JobCreated`, `OutboxMessagePublished`, `JobStarted`, `PageCrawled`, `PageFetchFailed`, `JobCompleted`, `JobFailed`, `MessageSentToDlq`.
- **Metrics** at `/metrics` (OpenTelemetry, Prometheus format).
- **Health** at `/health` in the API and the worker: checks SQL Server and Kafka (Kafka down = Degraded in the API, because the outbox keeps working).
- **Errors:** our own exception classes and one global `IExceptionHandler` returning ProblemDetails with `jobId` and `traceId`. No stack traces are returned to the client.

## Security

- **SSRF protection:** the API rejects `localhost`, private and link-local IPs (including `169.254.169.254` and tricks like `http://2130706433`); the worker checks the resolved IP of every connection, including redirects.
- No real secrets in the repository; configuration through `IOptions<T>` + environment variables, validated on startup.
- The API and worker containers run as a non-root user.

## Assumptions

- The spec has no users or authentication, so this is a single-user system and the history shows all jobs.
- Only pages on the same host as the start URL are crawled; external links count in the ratio but are not followed. If the start page redirects to another host (e.g. `www.`), the final host is used.
- `www.example.com` and `example.com` are different hosts.
- The start page is depth 0; default `maxDepth` is 2 (max 5, configurable).
- The ratio is computed on unique links after normalization; `mailto:`, `tel:` and non-http(s) links are ignored.
- The same URL submitted twice creates two independent jobs.
- The same link twice on one page counts once; a URL found on several pages is crawled once, with an edge from every parent.
- Limits (configurable): 200 pages per job, 10s HTTP timeout, 3 retries, 2 MB per page, 10 minutes per job.
- The page limit (`Crawler__MaxPagesPerJob`, default 200) counts attempts, not successes: failed pages count too, because each one cost an HTTP request.
- A page that redirects to a page that was already crawled is saved as a failed page ("redirected to a page that was already crawled"). It uses one place in the limit, and the target page is not crawled twice.

## What I implemented first (and why)

1. **The design and the rules for the AI** (`docs/DESIGN.md`, `CLAUDE.md`) – under time pressure, decisions made up front save the most time.
2. **The domain logic with tests** (normalization, link extraction, ratio) – it is 30% of the grade (correctness) and has no dependencies.
3. **The database and the API with the outbox** – the contract the worker and the UI build on.
4. **The worker** with idempotency, retries and the DLQ – the event-driven core.
5. **The React UI** – kept simple.
6. **README and CI.**

## CI/CD

**CI today** (`.github/workflows/ci.yml`): on every push and pull request it restores, builds and tests the solution, and runs `docker compose build`. The build on `main` is green.

**The configuration is ready for CD.** Every limit is an `IOptions` setting with a default in `appsettings.json`, overridden by environment variables (for example `Crawler__MaxPagesPerJob`), and validated on startup, so a wrong value stops the application at once. The full table is in [docs/DESIGN.md](docs/DESIGN.md) section 6e.

**CD (designed, not implemented)** (see DESIGN.md 6e-2):
1. Build the images **once**, tag them with the commit SHA, and push them to a registry (for example Azure Container Registry).
2. Deploy to **dev** automatically with Helm (`values-dev.yaml` becomes a ConfigMap). Run the EF Core migrations as a Kubernetes Job **before** the pods start.
3. Deploy to **prod** after a manual approval (`values-prod.yaml`).
4. Secrets (the SQL password) come from the CI secret store or Azure Key Vault into Kubernetes Secrets, and are never in values files or in git.
5. The **same image** runs in every environment; only the configuration changes.

## What I cut (and why)

- **Cancel job** – optional in the spec; the `Canceled` status exists in the model.
- **SSE / SignalR** – a stretch goal; polling is allowed.
- **robots.txt and per-host rate limiting** – needed for a production crawler, not for the assessment.
- **Data retention job** – designed (docs/DESIGN.md 6f), not implemented.
- **Authentication / users** – not in the spec.

## Known limitations

- One worker processes one job at a time; a very large site is limited by the page limit and the job time limit.
- If a worker dies, another worker takes over only after the 30 second job lease expires (I killed the owning worker in the middle of a crawl: the job was claimed again after 30 seconds, resumed from the saved pages, and had no duplicate rows).
- Only static HTML is read. Links that JavaScript adds to the page are not found.
- A link longer than 2048 characters is counted in the ratio but not stored as a page (it does not fit the column).
- Every discovered link, including external ones, becomes a `Pages` row. A depth-1 crawl of `www.iana.org` (20 pages visited) stored 1,848 rows, because one page links to 1,623 URLs. The tree endpoint returns the whole tree in one response (about 1 MB for a 200-page crawl of that site); the UI renders only the branches that are open.
- URLs that differ only in the query string are different pages, so a calendar or a filter can use up the page limit. The limit counts failed pages too.
- A page that redirects to a page that was already crawled is saved with an explanation and counted in `pagesFailed`, although it is not really an error.
- A site that blocks bots, or a network proxy that blocks the site, answers 403 or 418. If that happens on the start page, the job is `Failed` with "Start page returned 418".
- The worker ignores HTTP proxy settings (`UseProxy = false`), because the SSRF check must see the real IP address of the site.
- The React UI polls every 2 seconds. It has no automated tests.
- With several API instances the outbox could publish a message twice (safe, because the worker is idempotent).
- The API applies the EF Core migrations at startup, which is right for one instance. With several API pods, run the migrations as a separate Kubernetes Job before the pods: EF Core 8 has no migration lock, so two pods that migrate at the same time can collide. (The `READ_COMMITTED_SNAPSHOT` migration also ends other open connections of the database while it runs.)
- OpenTelemetry is pinned to 1.16.0 (the newest version does not support .NET 8); the Prometheus exporter is a beta package.
- Behind a TLS-inspecting proxy, put its CA certificate in the git-ignored `certs/` folder before building the images.

## What I would do next with more time

- One message per page (fan-out), so several workers crawl one job in parallel.
- Cancel job; SSE / SignalR instead of polling.
- Data retention: a daily cleanup of jobs older than 30 days, with cascade deletes in batches.
- Outbox with `WITH (UPDLOCK, READPAST)` for several API instances, and the migrations as a Kubernetes Job (see Known limitations).
- Authentication and a `UserId` column, with an index on `(UserId, CreatedAt)`.
- Dev and prod environments on Kubernetes: ConfigMaps for settings, Kubernetes Secrets from Azure Key Vault for the SQL password, the same image everywhere.
- robots.txt and per-host rate limiting.

## How I used AI

I used **Claude Code** for the implementation, as the assignment suggests. I wrote the design (`docs/DESIGN.md`) and the working rules (`CLAUDE.md`) first, then had Claude implement **one small step at a time**. After each step I read the code, ran the tests and checked it live in Docker, and I corrected the design when the review found problems. I also ran a separate review session against the assignment and the rubric, which found real issues (for example, a lease edge case that could lose a message) that I then fixed.

## Time spent

About 4 hours. The first project file was created at about 09:45; the commit times in `git log` show the rest of the timeline.
