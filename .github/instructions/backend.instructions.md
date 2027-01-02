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

## C# and .NET
- Use modern C# in line with the project's language version when it improves clarity.
- Classes are `sealed` unless inheritance is required.
- Pass a `CancellationToken` through every async call chain.
- Use `ConfigureAwait(false)` on every `await`. The root `.editorconfig` enforces this with CA2007 as an error outside the test projects.
- Prefer small methods, clear responsibilities, and expressive naming.
- Avoid unnecessary abstractions, premature optimization, and over-engineering.

## Errors
- Use guard clauses with understandable error messages. Check GUIDs with `ArgumentException.ThrowIfEmpty` from the service's `Extensions/ArgumentExceptionExtensions.cs`.
- Map exceptions in the controller consistently across all services:
  1. `ArgumentException` to 400 with its `ClientMessage` from `Extensions/ArgumentExceptionExtensions.cs`. It omits the parameter name, which is an internal detail.
  2. `UnauthorizedAccessException` to 401 with its message.
  3. `KeyNotFoundException` to 404.
  4. A dedicated conflict exception such as `ConflictException` or `ClaimConflictException` to 409.
  5. Invalid LLM output (`LLMResponseException`) and failures of downstream services (`HttpRequestException`, generated client exceptions) to 502.
  6. A timeout of a downstream call to 504: a `TimeoutException` from the service's own clients, the timeout of an `HttpClient` behind a generated client, and a 504 answered by a downstream service.
- Order time limits from the inside out, as the table in the "Resilience" section of `README.md` shows. When you change a limit or add a downstream call, check the limits around it, including `proxy_read_timeout` in `ClientApp/nginx.conf`.
- Store timestamps in UTC as `DateTime`. The `UtcDateTimeConverter` of each `DbContext` restores the UTC kind that SQLite drops, so that JSON carries the `Z` marker.
- Do not catch or map `InvalidOperationException`. It signals a programming error and ends as 500.

## Authentication
- Every controller requires authorization. Only `register` and `login` in `AuthController` allow anonymous calls. Outside the controllers, only `/health` is anonymous; it reports the service itself and must not call other services or the LLM provider.
- `BusinessService` and `ClaimMemoryService` validate the user's JWT. `BusinessService` passes the token on to `ClaimMemoryService`, which separates the claims per user.
- `ValidationScoringService` keeps no user data and authenticates the calling service instead: `BusinessService` sends the shared service key in the `X-Api-Key` header (`ValidationScoringService:ApiKey` there, `ServiceAuth:ApiKey` in the scoring service).
- `register` and `login` carry the rate limit policy `AuthRateLimitSettings.PolicyName`. Add it to every new endpoint that accepts credentials without a token.
- Endpoints that create validations or cause LLM calls carry the policy `ValidationRateLimitSettings.PolicyName`, which is keyed by the user of the JWT. `UseRateLimiter` must therefore stay after `UseAuthentication`.
- The rate limit of `register` and `login` is keyed by the client address. `BusinessService` reads `X-Forwarded-For` only when `ReverseProxy:TrustForwardedHeaders` is set, which is safe only while the reverse proxy is the sole way to reach the service. Do not publish its port in `docker-compose.yml`.
- `AccountJwtBearerEvents` rejects the token of an account that no longer exists. Do not rely on the expiry of a token to end access.
- Limit the length of every string that a request accepts. Keep the limits of the auth requests in `AuthInputLimits`, and check them in the manager as well, because the attributes on the contract only apply to HTTP requests.
- Keys and signing keys are required settings that are validated on start. Never put them into `appsettings.json`, and compare a supplied key in constant time as `ServiceApiKeyAuthenticationHandler` does.

## Tests
- Tests use xUnit and Moq and live in the `tests` folder of each service.
- Never call real external APIs in tests. Use test doubles such as `FakeEmbeddingClient`.
- Integration tests host a service with `WebApplicationFactory`, a SQLite database created by the migrations, and a `StubHttpMessageHandler` in place of the network. Use them for behavior that crosses a service boundary: authentication, JSON contracts, status codes, and the requests sent to other services.
- Add or update tests when behavior changes, including negative cases.
