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
