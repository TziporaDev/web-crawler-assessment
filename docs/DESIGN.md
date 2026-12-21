# Web Crawler – Design

## 1. Architecture

```mermaid
flowchart LR
    UI["React UI<br/>(Start / Job Details / History)"]
    API["Crawl API<br/>ASP.NET Core 8<br/>/health"]
    K[("Kafka<br/>topic: crawl-jobs")]
    DLQ[("Kafka<br/>topic: crawl-jobs-dlq")]
    W["Crawl Worker<br/>.NET 8 BackgroundService<br/>/health"]
    DB[("SQL Server<br/>Jobs / Pages / Edges")]
    WEB(("Target website"))

    UI -- "POST /api/jobs<br/>GET /api/jobs/{id}<br/>GET /api/jobs/{id}/tree<br/>GET /api/jobs?page=" --> API
    API -- "1. insert Job (Pending)" --> DB
    API -- "2. publish CrawlJobRequested" --> K
    K -- "3. consume" --> W
    W -- "4. HTTP GET pages" --> WEB
    W -- "5. upsert Pages / Edges,<br/>update progress + status" --> DB
    W -- "poison / retries exhausted" --> DLQ
    API -- "read status / tree / history" --> DB
```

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
    API->>DB: INSERT Job (status=Pending)
    API->>K: publish {jobId, url, maxDepth} key=jobId
    API-->>UI: 202 {jobId}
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
| 4 | API | Inserts a Job with `Status = Pending` | DB: Jobs |
| 5 | API | Publishes the message, key = jobId | Kafka: `crawl-jobs` |
| 6 | API | Returns `202 { jobId }` immediately | HTTP response |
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

    JOBS {
        uniqueidentifier Id PK
        nvarchar Url
        nvarchar StartHost
        int MaxDepth
        nvarchar Status
        datetime2 CreatedAt
        datetime2 StartedAt
        datetime2 CompletedAt
        nvarchar FailureReason
        int PagesCrawled
    }
    PAGES {
        bigint Id PK
        uniqueidentifier JobId FK
        nvarchar NormalizedUrl
        binary UrlHash
        bigint DiscoveredFromPageId
        int Depth
        bit IsInternal
        bit IsCrawled
        int HttpStatus
        int OutgoingLinks
        int InternalLinks
        decimal DomainLinkRatio
        nvarchar Error
    }
    EDGES {
        uniqueidentifier JobId PK
        bigint ParentPageId PK
        bigint ChildPageId PK
    }
```

**Indexes (performance)**
| Index | Why |
|---|---|
| `IX_Jobs_CreatedAt (CreatedAt DESC)` | History: most recent first + paging (`OFFSET/FETCH`) |
| `UX_Pages_JobId_UrlHash (JobId, UrlHash)` UNIQUE | Idempotency + de-dup. Hash (SHA-256) because SQL Server index keys are limited to 1700 bytes and URLs can be longer |
| `PK_Edges (JobId, ParentPageId, ChildPageId)` | Idempotency: the same edge cannot be inserted twice |
| `IX_Pages_JobId_Depth` | Building the tree for one job |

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

## 5. Idempotency
- Job already `Completed` / `Failed` / `Canceled` -> skip the message, commit.
- Pages: upsert by unique `(JobId, UrlHash)`.
- Edges: insert-if-not-exists by primary key `(JobId, ParentPageId, ChildPageId)`.
- Same message delivered twice -> same rows, no duplicates. Worker crash mid-job -> message is redelivered, crawl restarts, upserts skip existing rows.

## 6. Retries and DLQ
| Failure | Transient? | Handling |
|---|---|---|
| HTTP timeout, 5xx, 429, network error | Yes | 3 retries, exponential backoff (1s, 2s, 4s) |
| 4xx (404, 403) on a page | No | Save page with error, continue crawling |
| SQL transient error (deadlock, timeout) | Yes | EF Core retry on failure |
| Invalid JSON / unknown schema | No (poison) | Straight to DLQ |
| Job processing fails after 3 attempts | – | DLQ + job `Failed` with FailureReason |

## 7a. API

| Method + URL | Request | Response |
|---|---|---|
| `POST /api/jobs` | `{ url, maxDepth? }` | `202 { jobId }` · `400` invalid URL / maxDepth |
| `GET /api/jobs/{id}` | – | `200 { jobId, url, status, createdAt, startedAt, completedAt, pagesCrawled, failureReason }` · `404` |
| `GET /api/jobs/{id}/tree` | – | `200 { url, ratio, isInternal, children: [...] }` |
| `GET /api/jobs?page=1&pageSize=20` | – | `200 { items: [...], page, pageSize, total }` (most recent first) |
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
| `IMessagePublisher` / `IMessageConsumer` | Swap Kafka for RabbitMQ without touching the domain |
| `IPageFetcher` | Real HTTP in production, local HTML fixtures in the integration test |
| `IJobRepository` / `IPageRepository` | Domain logic independent of EF Core |

## 7. Edge cases
| Case | Behavior |
|---|---|
| Invalid URL, non-http(s) scheme | 400 Bad Request |
| maxDepth < 0 or > 5 | 400 Bad Request |
| Start URL unreachable | Job `Failed`, FailureReason |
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
| Duplicate Kafka message | Idempotent upserts, no duplicates |
| Kafka down when creating a job | Job stays `Pending`. With more time: transactional outbox |
