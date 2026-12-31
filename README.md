# AI-Assisted Plausibility Checker

![CI](https://github.com/hatschiipuh/AI-Plausibility-Checker/actions/workflows/ci.yml/badge.svg)

A small end-to-end web application showcasing microservice architecture and LLM integration, built around a simple plausibility-checking use case.

## About this project

This is a **showcase project** demonstrating practical patterns for microservice architecture and LLM integration in a small, end-to-end system — authentication, service-to-service communication, Docker Compose orchestration, and calling an external LLM API (Perplexity) from a backend service. The use case: users provide a question and an answer, and the system iteratively evaluates via LLM (Perplexity) how plausible/consistent the answer is, returning a score and an explanation. The "plausibility checking" domain itself is intentionally simple; it mainly serves as a concrete, testable example to demonstrate these patterns.

Across steps and validations, the system also keeps a claim memory per user (retrieval-augmented scoring): factual claims are extracted from the user's answers, stored with embeddings in `ClaimMemoryService`, and related earlier claims are retrieved and passed to the LLM, which judges whether a new claim is the same, consistent, contradictory, an update, or unrelated.

## Architecture

The repo consists of four independent sub-projects:

| Project | Description | Tech Stack |
|---|---|---|
| `BusinessService` | Core domain "Validation" including authentication (register/login/JWT), ownership management, persistence | ASP.NET Core 10 Web API, EF Core (SQLite) |
| `ValidationScoringService` | Encapsulates the LLM integration (Perplexity Agent API), performs the actual scoring/evaluation | ASP.NET Core 10 Web API |
| `ClaimMemoryService` | Stores user claims, creates embeddings, and searches for related claims | ASP.NET Core 10 Web API, EF Core (SQLite) |
| `ClientApp` | Single-page frontend with login, account management, and the validation flow | Angular 22 (standalone components, signals), Angular Material |

`BusinessService` calls `ValidationScoringService` and `ClaimMemoryService` over REST. The scoring service extracts and compares claims; the memory service stores them and searches embeddings. `ClientApp` talks exclusively to `BusinessService` (via a generated NSwag client) and authenticates using JWT.

```
ClientApp --HTTP/JWT--> BusinessService --HTTP--> ValidationScoringService --> Perplexity Agent API
                               |
                               +--HTTP/JWT--> ClaimMemoryService --> Perplexity Embeddings API
```

<img alt="System architecture" src="SystemArchitecture.png" />

Claim texts and the original answers they were extracted from, including permitted health information or statements about other people, are sent to Perplexity. ClaimMemoryService stores only a reference to the source step; the original wording stays in BusinessService. Embeddings remain inside ClaimMemoryService. Claim memory is optional during scoring; account deletion requires successful claim deletion. Synchronization between steps and account deletion assumes a single BusinessService instance.

## Prerequisites

- .NET 10 SDK
- Node.js + npm
- (optional) `dotnet-ef` CLI tool for migrations

## Docker Compose

Docker Engine with the Compose v2 plugin is required. Create the local environment file from the example and replace all placeholder values before starting the stack:

```bash
cp .env.example .env
```

The `.env` file is ignored by Git and must not be committed. Generate a local signing key, for example, with:

```bash
openssl rand -hex 32
```

Use the generated value for `JWT_SIGNING_KEY` in `.env`, generate a separate value for `CLAIM_MEMORY_ADMIN_API_KEY`, and set `PERPLEXITY_API_KEY` to your own key.

Validate the Compose configuration and start all services:

```bash
docker compose config --quiet
docker compose up --build
```

The application is then available at `http://localhost:4200`. The BusinessService API is exposed at `http://localhost:5030`; the ValidationScoringService and ClaimMemoryService are reachable only inside the Compose backend network and are not published on host ports. SQLite databases are stored in the named `business-data` and `claim-memory-data` volumes. `docker compose down` keeps the data; `docker compose down -v` removes the volumes and their data.

## Setup & Run

### 1. BusinessService (port 5030/5031)

```bash
cd BusinessService
dotnet build BusinessService.sln
dotnet ef database update --project BusinessService.Infrastructure --startup-project BusinessService.Api
dotnet user-secrets set "Jwt:SigningKey" "<your-signing-key>" --project BusinessService.Api
dotnet run --project BusinessService.Api
```

The JWT signing key is intentionally not stored in `appsettings.json`. Generate it with `openssl rand -hex 32` and configure the same value in BusinessService and ClaimMemoryService using .NET User Secrets for local development or `Jwt__SigningKey` in a deployment.

Runs by default at `https://localhost:5030` (HTTPS) / `http://localhost:5031` (HTTP). Uses a local SQLite database (`business.db`).

### 2. ValidationScoringService (port 5040/5041)

Requires a Perplexity API key. This is **not** stored in `appsettings.json`, but configured via .NET User Secrets or an environment variable:

```bash
cd ValidationScoringService/ValidationScoringService.Api
dotnet user-secrets set "Perplexity:ApiKey" "<your-api-key>"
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

For this showcase, both services validate user JWTs using the same symmetric signing key. A service holding that key can also issue tokens; production deployments should use asymmetric signatures instead.

### 4. ClientApp (port 4200)

```bash
cd ClientApp
npm ci
npm start
```

Opens at `http://localhost:4200`. Requests to `/api` are forwarded via the dev proxy (`proxy.conf.json`) to `BusinessService` (`https://localhost:5030`).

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

All four test suites are also automated in the CI pipeline (`.github/workflows/ci.yml`) and run on every push/PR against `main`.

## Authentication

`BusinessService` provides JWT-based authentication:

- `POST /api/Auth/register` – registration
- `POST /api/Auth/login` – login, returns a JWT
- `GET /api/Auth/me` – current user (authenticated)
- `DELETE /api/Auth/me` – delete account (authenticated; first deletes the user's claims in ClaimMemoryService, then cascades to all related validations)

Ownership of validations is determined exclusively from the JWT claim, never from client-supplied IDs.

## API Client Generation

The TypeScript client for `ClientApp` is generated from `BusinessService`'s OpenAPI specification via [NSwag](https://github.com/RicoSuter/NSwag) and **must not be edited manually**:

```bash
cd ClientApp
npm ci
npm run generate:businessServiceClient-client
```

Prerequisite: `BusinessService` must be running so the OpenAPI specification can be fetched.

The C# client used by `BusinessService` is generated from `ValidationScoringService`'s OpenAPI specification:

```bash
cd BusinessService/BusinessService.Api/Clients/ValidationScoringService
npm ci
npm run generate-validationScoringService
```

Prerequisite: `ValidationScoringService` must be running locally at `http://localhost:5041`.

The ClaimMemoryService client is generated in the same way:

```bash
cd BusinessService/BusinessService.Api/Clients/ClaimMemoryService
npm ci
npm run generate-claimMemoryService
```

Prerequisite: `ClaimMemoryService` must be running locally at `http://localhost:5051`. Generated clients are source artifacts and must be regenerated with NSwag after their OpenAPI configuration changes.

## License

This project is licensed under the [MIT License](LICENSE).
