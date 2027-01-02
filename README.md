# AI-Assisted Plausibility Checker

![CI](https://github.com/hatschiipuh/AI-Plausibility-Checker/actions/workflows/ci.yml/badge.svg)

A small end-to-end web application showcasing microservice architecture and LLM integration, built around a simple plausibility-checking use case.

## About this project

This is a **showcase project** demonstrating practical patterns for microservice architecture and LLM integration in a small, end-to-end system — authentication, service-to-service communication, Docker Compose orchestration, and calling an external LLM API (Perplexity) from a backend service. The use case: users provide a question and an answer, and the system iteratively evaluates via LLM (Perplexity) how plausible/consistent the answer is, returning a score and an explanation. The score rates plausibility, from 0 (implausible) to 1 (highly plausible). It does not say whether the answer is true: the LLM cannot verify the facts. The "plausibility checking" domain itself is intentionally simple; it mainly serves as a concrete, testable example to demonstrate these patterns.

Across steps and validations, the system also keeps a claim memory per user (retrieval-augmented scoring): factual claims are extracted from the user's answers, stored with embeddings in `ClaimMemoryService`, and related earlier claims are retrieved and passed to the LLM, which judges whether a new claim is the same, consistent, contradictory, an update, or unrelated.

## Architecture

The repo consists of four independent sub-projects:

| Project | Description | Tech Stack |
|---|---|---|
| `BusinessService` | Core domain "Validation" including authentication (register/login/JWT), ownership management, persistence | ASP.NET Core 10 Web API, EF Core (SQLite) |
| `ValidationScoringService` | Encapsulates the LLM integration (Perplexity Agent API), performs the actual scoring/evaluation | ASP.NET Core 10 Web API |
| `ClaimMemoryService` | Stores user claims, creates embeddings, and searches for related claims | ASP.NET Core 10 Web API, EF Core (SQLite) |
| `ClientApp` | Single-page frontend with login, account management, and the validation flow | Angular 22 (standalone components, `OnPush`), Angular Material |

`BusinessService` calls `ValidationScoringService` and `ClaimMemoryService` over REST. The scoring service extracts and compares claims; the memory service stores them and searches embeddings. `ClientApp` talks exclusively to `BusinessService` (via a generated NSwag client) and authenticates using JWT. `BusinessService` passes the user's JWT on to `ClaimMemoryService` and authenticates itself to `ValidationScoringService` with a shared service key; see [Authentication](#authentication).

```
ClientApp --HTTP/JWT--> BusinessService --HTTP/API key--> ValidationScoringService --> Perplexity Agent API
                               |
                               +--HTTP/JWT--> ClaimMemoryService --> Perplexity Embeddings API
```

<img alt="System architecture" src="SystemArchitecture.png" />

The image is rendered from `SystemArchitecture.svg`; change the SVG and render the PNG again instead of editing the PNG.

Claim texts and the original answers they were extracted from, including permitted health information or statements about other people, are sent to Perplexity. ClaimMemoryService stores only a reference to the source step; the original wording stays in BusinessService. Embeddings remain inside ClaimMemoryService. Claim memory is optional during scoring; account deletion requires successful claim deletion. Synchronization between steps and account deletion assumes a single BusinessService instance.

## Prerequisites

- .NET 10 SDK
- Node.js + npm
- (optional) `dotnet-ef` CLI tool for migrations, version 10.0.4 or later (`dotnet tool update --global dotnet-ef`). On Linux and macOS, 10.0.2 and 10.0.3 create directories with a literal backslash in their name (`bin\Debug`), which can break later builds.

## Docker Compose

Docker Engine with the Compose v2 plugin is required. Create the local environment file from the example:

```bash
cp .env.example .env
```

The `.env` file is ignored by Git and must not be committed. It holds four values, which are empty in the example. Compose refuses to start until all of them are filled in, so the stack never runs with a key that is published in this repository:

| Variable | Used by | Value |
|---|---|---|
| `PERPLEXITY_API_KEY` | `ValidationScoringService`, `ClaimMemoryService` | your own Perplexity API key |
| `JWT_SIGNING_KEY` | `BusinessService`, `ClaimMemoryService` | generated, at least 32 characters |
| `CLAIM_MEMORY_ADMIN_API_KEY` | `ClaimMemoryService` | generated |
| `SCORING_SERVICE_API_KEY` | `BusinessService`, `ValidationScoringService` | generated |

Generate each of the three generated values separately, for example, with:

```bash
openssl rand -hex 32
```

Validate the Compose configuration and start all services:

```bash
docker compose config --quiet
docker compose up --build
```

The application is then available at `http://localhost:4200`. None of the three backend services is published on a host port. The browser reaches `BusinessService` only through the nginx of `ClientApp` under `/api`, which is why `BusinessService` can trust the client address that nginx forwards; the ValidationScoringService and ClaimMemoryService are reachable only inside the Compose backend network. All three authenticate their callers, see [Authentication](#authentication). SQLite databases are stored in the named `business-data` and `claim-memory-data` volumes. `docker compose down` keeps the data; `docker compose down -v` removes the volumes and their data.

Each backend service answers `GET /health` without authentication. The check covers only the service itself: it does not call the neighbouring services or Perplexity, so a failure there does not mark a healthy service as unhealthy, and it causes no costs. Compose uses it to start `BusinessService` after `ValidationScoringService`, and `ClientApp` after `BusinessService`. It does not wait for `ClaimMemoryService`, because the claim memory is optional. nginx forwards only `/api`, so the endpoint is not reachable from outside. Containers restart after a crash and when Docker starts, until they are stopped with `docker compose stop` or `down`.

No container runs as root. The .NET services use the user `app` of the base image, and nginx uses the user `nginx` and listens on port 8080. The database volumes of a stack that was created before this change still belong to root, and the services cannot write to them. Either discard the data with `docker compose down -v`, or change the owner once:

```bash
docker compose down
docker compose build
docker compose run --rm --no-deps --user root --entrypoint chown business-service -R app:app /data
docker compose run --rm --no-deps --user root --entrypoint chown claim-memory-service -R app:app /data
```

## Setup & Run

### 1. BusinessService (port 5030/5031)

```bash
cd BusinessService
dotnet build BusinessService.sln
dotnet ef database update --project BusinessService.Infrastructure --startup-project BusinessService.Api
dotnet user-secrets set "Jwt:SigningKey" "<your-signing-key>" --project BusinessService.Api
dotnet user-secrets set "ValidationScoringService:ApiKey" "<your-service-key>" --project BusinessService.Api
dotnet run --project BusinessService.Api
```

The JWT signing key is intentionally not stored in `appsettings.json`. Generate it with `openssl rand -hex 32` and configure the same value in BusinessService and ClaimMemoryService using .NET User Secrets for local development or `Jwt__SigningKey` in a deployment.

The service key is a second generated value. BusinessService sends it to ValidationScoringService, so both need the same value: `ValidationScoringService:ApiKey` here and `ServiceAuth:ApiKey` there. Neither service starts without it.

Runs by default at `https://localhost:5030` (HTTPS) / `http://localhost:5031` (HTTP). Uses a local SQLite database (`business.db`).

### 2. ValidationScoringService (port 5040/5041)

Requires a Perplexity API key and the service key that BusinessService sends. Neither is stored in `appsettings.json`; both are configured via .NET User Secrets or an environment variable:

```bash
cd ValidationScoringService/ValidationScoringService.Api
dotnet user-secrets set "Perplexity:ApiKey" "<your-api-key>"
dotnet user-secrets set "ServiceAuth:ApiKey" "<your-service-key>"
dotnet run
```

Runs by default at `https://localhost:5040` (HTTPS) / `http://localhost:5041` (HTTP).

### 3. ClaimMemoryService (port 5051)

Use the same JWT signing key as BusinessService, a Perplexity API key, and a separate admin API key:

```bash
cd ClaimMemoryService
dotnet user-secrets set "Jwt:SigningKey" "<your-signing-key>" --project ClaimMemoryService.Api
dotnet user-secrets set "Perplexity:ApiKey" "<your-api-key>" --project ClaimMemoryService.Api
dotnet user-secrets set "Admin:ApiKey" "<your-admin-key>" --project ClaimMemoryService.Api
dotnet ef database update --project ClaimMemoryService.Infrastructure --startup-project ClaimMemoryService.Api
dotnet run --project ClaimMemoryService.Api
```

The service runs at `http://localhost:5051` and uses its own SQLite database. To re-embed claims after changing the configured embedding model:

```bash
curl -X POST http://localhost:5051/api/ClaimMemory/Admin/Reembed -H "X-Api-Key: <your-admin-key>"
```

Claims are embedded with `input_type: "document"` both when they are stored and when they are searched. The Embeddings API reserves `query` for text that a user types to search. Here the search text is itself an extracted claim, so both sides of the comparison are statements of the same kind. The service therefore refuses to start with another input type.

Embeddings are stored as the int8 values that the API returns, one byte per dimension. Claims that an earlier version stored with four bytes per dimension are not converted: the search skips them and logs a warning. Remove such a database (the `claim-memory-data` volume, or the local `claimmemory.db`) and let the service create a new one.

When the LLM judges a new claim to be an update of a stored one, the new claim supersedes it: the stored claim ends on the day before the new one starts, or is marked as superseded when the new claim has no start date or the same one. A new claim that starts before the stored one describes an earlier period and cannot end it; it is stored as a claim of its own, and the stored claim stays unchanged.

For this showcase, both services validate user JWTs using the same symmetric signing key. A service holding that key can also issue tokens; production deployments should use asymmetric signatures instead.

### 4. ClientApp (port 4200)

```bash
cd ClientApp
npm ci
npm start
```

Opens at `http://localhost:4200`. Requests to `/api` are forwarded via the dev proxy (`proxy.conf.json`) to `BusinessService` (`https://localhost:5030`).

State that several components share lives in `AuthService` as signals. `AppComponent` keeps the state of the validation flow in plain fields and marks itself for change detection after each asynchronous change.

The ID of the open validation is part of the URL (`?validation=<id>`). After a reload, or a new login when the session has expired, the page loads that validation again, including its history and an open follow-up question. Signing out removes the ID. The ID grants no access: `BusinessService` returns a validation only to its owner.

The access token is kept in `localStorage`. A `401` for a request that carried it ends the session: the token is removed and the page says that the session has expired. Any other failure while the stored login is restored on page load, for example while `BusinessService` is down, keeps the token; the page then offers to try again.

The Compose setup serves the built app through nginx with a Content Security Policy that allows scripts, fonts, and requests only from its own origin, so fonts and icons are bundled from npm packages instead of a CDN. nginx also sets `X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`, and `Permissions-Policy`. It sets no `Strict-Transport-Security` header, because it serves plain HTTP; that header belongs to the proxy that terminates TLS in front of it. The development server (`npm start`) sends none of these headers.

## Tests

```bash
# BusinessService
dotnet test BusinessService/BusinessService.sln

# ValidationScoringService
dotnet test ValidationScoringService/ValidationScoringService.sln

# ClaimMemoryService
dotnet test ClaimMemoryService/ClaimMemoryService.sln

# ClientApp
cd ClientApp && npm test
```

The backend suites contain unit tests and integration tests. The integration tests host each service in memory, with a SQLite database created by the migrations where the service has one. They replace only the network to the neighbouring services and to Perplexity, so they cover authentication, the JSON contracts, the status codes, and the resilience pipeline.

All four test suites are also automated in the CI pipeline (`.github/workflows/ci.yml`) and run on every push/PR against `main`. The pipeline also checks the formatting of `ClientApp`, builds the Docker images, and starts the Compose stack to check that the page and the API answer.

Dependabot (`.github/dependabot.yml`) opens pull requests for outdated NuGet and npm packages, Docker base images, and GitHub Actions once a week. Test packages, minor and patch updates, and major updates arrive in separate pull requests, each covering all services. Major versions of .NET, Node, and Angular, and every NSwag version, are left out because they need manual steps; check them by hand from time to time.

## Authentication

`BusinessService` provides JWT-based authentication:

- `POST /api/Auth/register` – registration
- `POST /api/Auth/login` – login, returns a JWT
- `GET /api/Auth/me` – current user (authenticated)
- `DELETE /api/Auth/me` – delete account (authenticated; first deletes the user's claims in ClaimMemoryService, then cascades to all related validations)

Ownership of validations is determined exclusively from the JWT claim, never from client-supplied IDs.

Registration and login are protected in three ways:

- **Input limits:** the email must be well-formed and at most 254 characters long, the display name at most 100 characters, and the password between 8 and 128 characters. Other input gets `400`. An email that is already registered gets `409`, also when two registrations arrive at the same time.
- **Rate limit:** `register` and `login` share a budget of 10 attempts per client address and minute (`AuthRateLimit:PermitLimit`, `AuthRateLimit:WindowSeconds`). Further attempts get `429` with a `Retry-After` header. The limit slows down password guessing and mass registration; it is kept in memory, so it does not span several instances or survive a restart.
- **Deleted accounts:** each authenticated request checks that the account of the token still exists. The token of a deleted account gets `401` at once instead of staying valid until it expires.

**Known limitations:** signing out removes the token only from the browser. The service does not keep a list of revoked tokens, so a token that was copied before stays valid until it expires, at most 120 minutes after the login (`Jwt:ExpirationMinutes`), or until its account is deleted. The token is kept in `localStorage`, where a script injected into the page could read it; the Content Security Policy is the protection against that. A production system would use short-lived access tokens with a refresh token in an `HttpOnly` cookie.

An outsider can find out whether an email has an account. `register` answers `409` for an email that is already taken, and `login` answers faster for an unknown email, because it checks a password hash only when the account exists; the error message itself is the same in both cases. The rate limit slows such attempts down but does not prevent them. Closing the gap would require registration to confirm every email by mail and `login` to check a dummy hash for unknown accounts, which this showcase leaves out.

The rate limit of `register` and `login` needs the address of the client. Behind a reverse proxy that is the address the proxy forwards in `X-Forwarded-For`, and `BusinessService` uses it only when `ReverseProxy:TrustForwardedHeaders` is `true`, as in the Compose setup. The setting is safe only while the proxy is the sole way to reach the service: a client that reaches it directly could send any address in the header and get a fresh budget each time. It is therefore `false` by default, and the Compose setup does not publish the port of `BusinessService`.

A second rate limit bounds the LLM costs that one account can cause. `CreateValidation` and `ValidateStep` share a budget of 60 requests per user and hour (`ValidationRateLimit:PermitLimit`, `ValidationRateLimit:WindowSeconds`). It is keyed by the user of the JWT, counts every request including failed ones, and is kept in memory like the first one. It does not bound the total costs: registration is open, so someone with several accounts has several budgets.

The two internal services authenticate their callers as well:

| Service | Caller | Credential |
|---|---|---|
| `ClaimMemoryService` | `BusinessService`, on behalf of a user | the user's JWT, passed on unchanged, because the service separates the claims per user |
| `ClaimMemoryService`, admin endpoint | operator | `X-Api-Key` header with `Admin:ApiKey` |
| `ValidationScoringService` | `BusinessService` | `X-Api-Key` header with the service key (`ServiceAuth:ApiKey`) |

`ValidationScoringService` keeps no user data, but every call costs a request to the LLM provider. The service key ensures that these calls pass through `BusinessService` and its checks, even if the service becomes reachable from outside the backend network. A user's JWT would not achieve that, because anyone can register. A request without the key or with a wrong key gets `401`; `BusinessService` reports a rejected key to its client as `502`. The key is a shared static secret: changing it means updating both services and restarting them. A production deployment would use mutual TLS or tokens from an identity provider instead.

## Validation Flow

A validation is an ordered list of steps. Each step holds one inquiry and the user's answer to it, and it is pending until it has been scored. All endpoints are authenticated and live under `/api/BusinessService/Validations`:

1. `POST CreateValidation` stores the question and the initial answer as the first, still unscored step and returns its ID as `pendingStepId`.
2. `POST ValidateStep?validationId=<id>` scores the pending step named by `stepId`. The initial step already contains its answer; for a follow-up step the request also carries `userAnswer`.
3. If the LLM asks a follow-up question, BusinessService stores it as the next pending step and returns it as `nextInquiry` together with `nextStepId`. Otherwise the step is final and the validation is completed.
4. `GET GetValidationDetails?validationId=<id>` returns the validation with all steps in order, including a pending one.

Follow-up inquiries are server state. The client sends only the step ID and the answer, and BusinessService reads the inquiry from the stored step, so a client cannot submit its own inquiry text. The answer, its score, and the next pending step are saved together after successful scoring:

| Situation | Result |
|---|---|
| Unknown validation or step, or one that belongs to another user | `404` |
| Answer sent for the initial step, or no answer for a follow-up step | `400` |
| Step already scored (for example a retry after a lost response), or validation completed | `409` |
| Request budget of the user is used up | `429` with a `Retry-After` header, nothing is stored and the request can be repeated later |
| Scoring fails, or a non-final result contains no follow-up inquiry | `502`, nothing is stored and the step can be retried |
| Scoring does not answer in time | `504`, nothing is stored and the step can be retried |

Error messages in a `400` response are written for the client and contain no parameter names. Timestamps are stored in UTC and returned with the `Z` marker, so the browser shows them in local time.

Steps are ordered by their `Sequence`, which is unique per validation and starts at 1 for the initial step. A database that was created before this column existed and contains validations with more than one step cannot be migrated; remove it (`docker compose down -v`, or delete the local `business.db`) and let the service create a new one.

## Resilience

Calls to the Perplexity API run through the standard resilience pipeline of `Microsoft.Extensions.Http.Resilience`. It limits each attempt and the whole call, and it retries timeouts, network errors, and the status `408`, `429`, and `5xx` with exponential backoff.

| Call | Per attempt | Retries | In total | Configuration |
|---|---|---|---|---|
| Agent API in `ValidationScoringService` | 30 s | 2 | 80 s | `Perplexity:AttemptTimeoutSeconds`, `Perplexity:MaxRetryAttempts`, `Perplexity:TotalTimeoutSeconds` |
| Embeddings API in `ClaimMemoryService` | 10 s | 3 | 30 s | library defaults |

`ValidationScoringService` also limits the output of a response with `Perplexity:MaxOutputTokens` (default 4000) and rejects a response whose status is not `completed`, for example one that was cut off at this limit.

The limits are ordered from the inside out, so that an inner limit always ends a call before the outer one:

| Waiting component | Limit | Covers |
|---|---|---|
| `BusinessService` for one call to `ValidationScoringService` | 100 s | the 80 s of an LLM call |
| `BusinessService` for one call to `ClaimMemoryService` | 35 s | the 30 s of an embeddings call |
| `BusinessService` for all claim memory writes after a scored step | 35 s together | several calls in a row |
| nginx for `BusinessService` | 300 s | one step: two LLM calls, one claim search, and the writes, at most 270 s |

The two limits for the claim memory come from `ClaimMemory:TimeoutSeconds`. A search or write that exceeds them is logged and skipped, and the step is scored without it. nginx gives up after 5 seconds when it cannot connect to `BusinessService` at all. A timeout reaches the client as `504`, every other failure of a downstream service as `502`.

## API Client Generation

The TypeScript client for `ClientApp` is generated from `BusinessService`'s OpenAPI specification via [NSwag](https://github.com/RicoSuter/NSwag) and **must not be edited manually**:

```bash
cd ClientApp
npm ci
npm run generate:businessServiceClient-client
```

Prerequisite: `BusinessService` must be running locally at `https://localhost:5030` so the OpenAPI specification can be fetched. The Compose setup does not serve it: it publishes no port for `BusinessService` and runs without Swagger.

The C# client used by `BusinessService` is generated from `ValidationScoringService`'s OpenAPI specification:

```bash
cd BusinessService/BusinessService.Api/Clients/ValidationScoringService
npm ci
npm run generate-validationScoringService
```

Prerequisite: `ValidationScoringService` must be running locally at `http://localhost:5041`. The OpenAPI specification itself is served without the service key.

The ClaimMemoryService client is generated in the same way:

```bash
cd BusinessService/BusinessService.Api/Clients/ClaimMemoryService
npm ci
npm run generate-claimMemoryService
```

Prerequisite: `ClaimMemoryService` must be running locally at `http://localhost:5051`. Generated clients are source artifacts and must be regenerated with NSwag after their OpenAPI configuration changes.

## License

This project is licensed under the [MIT License](LICENSE).
