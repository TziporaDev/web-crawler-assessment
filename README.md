# Web Crawler – Senior Software Engineer Assessment

A job-based web crawler: submit a URL, the crawl runs asynchronously through Kafka, results are stored in SQL Server and shown in a React UI.

## Design in short
- **Two services:** `Crawler.Api` (creates jobs, serves status / tree / history) and `Crawler.Worker` (Kafka consumer that crawls, parses links and computes the Domain Link Ratio).
- **Layers:** `Crawler.Core` (domain, no I/O) · `Crawler.Infrastructure` (EF Core, Kafka) · `Api` / `Worker` (hosts).
- **Data model:** `Jobs` · `Pages` (unique `JobId + UrlHash`) · `Edges` (parent → child, primary key `JobId + ParentPageId + ChildPageId`).
- **Messaging:** one message per job on topic `crawl-jobs` (key = jobId), dead-letter topic `crawl-jobs-dlq`, manual commit after processing (at-least-once).
- **Endpoints:** `POST /api/jobs` · `GET /api/jobs/{id}` · `GET /api/jobs/{id}/tree` · `GET /api/jobs?page=&pageSize=` · `GET /health`.
- **React ↔ API:** the UI calls the REST API only (never the DB). Job Details polls `GET /api/jobs/{id}` every 2s and loads the tree once the job is Completed.

Full design with diagrams, tables, worked example and edge cases: **[docs/DESIGN.md](docs/DESIGN.md)**

## How to run locally
<!-- TODO: docker compose up, URLs, ports -->

## How to run the tests
<!-- TODO -->

## Key architectural choices
<!-- TODO: Kafka, one message per job, SQL Server, interfaces -->

## Message schema
<!-- TODO -->

## Idempotency strategy
<!-- TODO -->

## Retry policy and DLQ
<!-- TODO -->

## Assumptions
<!-- TODO: from README-NOTES.md -->

## What I implemented first (and why)
<!-- TODO -->

## What I cut (and why)
<!-- TODO -->

## Known limitations
<!-- TODO -->

## What I would do next with more time
<!-- TODO: from README-NOTES.md -->

## How I used AI
<!-- TODO: Claude Code, CLAUDE.md rules, what I checked myself -->

## Time spent
<!-- TODO -->
