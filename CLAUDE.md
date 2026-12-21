# Rules for this project (timed take-home assessment)

Context: I'm a backend engineer (Java/Spring background) doing a 4.5-hour assessment in .NET + React + Docker. I am new to C# and React, so explain briefly what you write.

## How to work with me
- Do ONE small step at a time. After each step, stop and tell me how to run/check it.
- Keep it simple. No extra layers, libraries or patterns that the task does not need.
- Use clear layers in the API: Controllers -> Services -> Repositories, Models/DTOs.
- When the task lists several types or rules, suggest an interface + one class each, and say the tradeoff.
- Money = decimal. Validation errors = 400 with a clear message.
- React: simple and plain (Vite + TypeScript), a table and a form are enough. Use a Vite proxy for /api.
- Docker: one docker-compose.yml that runs everything with `docker compose up`.
- After each working step, remind me to commit with a short, clear message.
- Never invent requirements. If something is unclear, tell me and suggest an assumption for the README.
- Write xUnit tests for the main business rules and edge cases.
- No secrets, real personal data or real credentials in the code.

## Explaining
- After writing a file, give me 2-3 short sentences on what it does, comparing to Spring Boot when useful.

## Project-wide rules (apply in every step)
- Every table has CreatedAt and UpdatedAt (UTC), set automatically by an EF Core SaveChanges interceptor.
- Structured logs: every log line about a job has jobId in the log scope (and messageId in the worker). Use the event names in docs/DESIGN.md section 6c.
- Metrics with System.Diagnostics.Metrics + OpenTelemetry, exposed at /metrics (see docs/DESIGN.md 6c).
- Errors: use our exception classes from docs/DESIGN.md 6d, and one global IExceptionHandler that returns ProblemDetails with jobId and traceId (like Spring's @ControllerAdvice). Never return stack traces to the client.
- Configuration: no hard-coded limits, timeouts, topics or connection strings. Use IOptions<T> classes from appsettings.json, overridable by environment variables (see docs/DESIGN.md 6e). Validate options on startup. No real secrets in the repo; a throwaway local dev default with an environment-variable override is OK.
- Language: everything in the repository is in English only: code, comments, log messages, error messages, tests, docs, README and commit messages. Never write Hebrew in any file, even if I write to you in Hebrew.
- Commit messages: Conventional Commits format, in English: `feat: ...`, `fix: ...`, `test: ...`, `docs: ...`, `refactor: ...`, `build: ...` (Docker, packages), `ci: ...`, `chore: ...`. One working step per commit.
- Before every push: run `dotnet build -c Release`, `dotnet test -c Release --no-build` and `docker compose build` locally. Push only if all three pass.
