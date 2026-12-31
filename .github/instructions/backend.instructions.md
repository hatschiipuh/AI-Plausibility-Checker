---
applyTo: "**/*.cs,**/*.csproj"
---

# Backend Instructions

You are working on the ASP.NET Core backend services of this repository.

## Architecture and Naming
- Use **Controller** and **Manager** consistently.
- `Controller` types are entry points: they validate the request context, call a manager, and map results and exceptions to HTTP responses.
- `Manager` types contain workflow logic and business logic.
- Do not introduce alternative types such as `Service`, `Handler`, `Processor`, `Coordinator`, or `Orchestrator` unless explicitly requested.
- Exception: types that must derive from a framework base class keep the framework's naming, for example `AdminApiKeyAuthenticationHandler : AuthenticationHandler<T>`.
- Respect the existing project layers: `*.Api` (controllers, managers, contracts, clients), `*.Domain` (entities), `*.Infrastructure` (EF Core).

## Models and Mapping
- API contract models end with `Model`, for example `ClaimModel`. Requests and responses keep the `Request` and `Response` suffix.
- Domain types have no suffix, for example `Claim`. Never use a `DTO` suffix.
- Do not expose domain entities through the API. Map between contract models and domain types with Mapperly.
- Keep external provider models separate and model only the fields that are actually used.
- `ClaimMemoryService` already follows these naming rules; apply them to new and changed contracts in the other services as well.

## C# and .NET
- Use modern C# in line with the project's language version when it improves clarity.
- Classes are `sealed` unless inheritance is required.
- Pass a `CancellationToken` through every async call chain.
- Use `ConfigureAwait(false)` on every `await`.
- Prefer small methods, clear responsibilities, and expressive naming.
- Avoid unnecessary abstractions, premature optimization, and over-engineering.

## Errors
- Use guard clauses with understandable error messages.
- Map exceptions in the controller consistently with the existing controllers of the service: `ArgumentException` to 400, `KeyNotFoundException` to 404, a dedicated conflict exception such as `ClaimConflictException` to 409, and failures of downstream services (`HttpRequestException`, generated client exceptions) to 502.

## Tests
- Tests use xUnit and Moq and live in the `tests` folder of each service.
- Never call real external APIs in tests. Use test doubles such as `FakeEmbeddingClient`.
- Add or update tests when behavior changes, including negative cases.
