# CHECKLIST – Web Crawler Assessment (deadline 14:30)

Legend: [MUST] core  ·  [NICE] if time  ·  [CUT] documented as cut

## Architecture
- [ ] [MUST] Service A – Crawl API (create jobs, serve status/results/history)
- [ ] [MUST] Service B – Crawl Worker (fetch, parse links, metrics, update progress)
- [ ] [MUST] Message broker: Kafka (local via Docker Compose)
- [ ] [MUST] SQL DB (SQL Server): persist jobs, pages, edges (parent -> child)
- [ ] [MUST] .NET 8 / ASP.NET Core

## Job lifecycle
- [ ] [MUST] jobId (GUID), input URL
- [ ] [MUST] status: Pending | Running | Completed | Failed | Canceled
- [ ] [MUST] timestamps: created, started, completed + optional failure reason
- [ ] [MUST] POST create job { url, maxDepth? (default 2) } -> { jobId }
- [ ] [MUST] GET job status + summary
- [ ] [MUST] GET hierarchical tree result
- [ ] [MUST] GET history (paginated, most recent first)
- [ ] [CUT]  Cancel job (optional)

## Crawling rules
- [ ] [MUST] HTML pages only
- [ ] [MUST] default depth 2
- [ ] [MUST] per page: absolute URL, outgoing links, Domain Link Ratio
- [ ] [MUST] relative links
- [ ] [MUST] anchors: ignore fragment when normalizing
- [ ] [MUST] no reprocessing of the same normalized URL within a job
- [ ] [MUST] max pages per job (default 200)
- [ ] [MUST] HTTP timeouts + retries

## Domain Link Ratio
- [ ] [MUST] internal links (same host as job URL) / total outgoing links
- [ ] [MUST] ignore mailto:, tel:, non-http(s)
- [ ] [MUST] zero links -> ratio 0

## Event-driven
- [ ] [MUST] idempotent worker: same message twice -> no duplicate page/edge rows
- [ ] [MUST] retries for transient failures
- [ ] [MUST] DLQ topic for poison messages
- [ ] [MUST] README: message schema, idempotency, retry policy, DLQ

## React
- [ ] [MUST] Start Crawl: URL, optional maxDepth, submit -> Job Details
- [ ] [MUST] Job Details: status, timestamps, progress (polling), tree when done
- [ ] [MUST] History: list, click -> Job Details
- [ ] [MUST] clear loading + error states
- [ ] [CUT]  SSE / SignalR (stretch)

## Quality
- [ ] [MUST] unit tests: URL normalization (relative, fragments)
- [ ] [MUST] unit tests: Domain Link Ratio
- [ ] [NICE] integration test with local HTML fixtures
- [ ] [MUST] structured logs with jobId
- [ ] [MUST] health endpoints: API + worker
- [ ] [MUST] separation: Api / Core (domain) / Infrastructure

## Delivery
- [ ] [MUST] docker-compose.yml: API, Worker, DB, Kafka (+ web)
- [ ] [MUST] README: run locally, architecture choices, known limitations
- [ ] [MUST] README: what first & why, what cut & why, what next
- [ ] [MUST] README: assumptions + trade-offs
- [ ] [NICE] GitHub Actions: build + test
- [ ] [MUST] reply to the email by 14:30 with repo link (or zip)
