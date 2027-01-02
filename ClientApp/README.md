# ClientApp

Angular single-page frontend of the AI Plausibility Checker: login, account management, and the validation flow. It talks only to `BusinessService`, through the generated client in `src/app/api/`.

Setup, configuration, and the architecture of the whole system are described in the [README of the repository](../README.md).

## Commands

| Command | Purpose |
|---|---|
| `npm ci` | Install the dependencies |
| `npm start` | Development server at `http://localhost:4200`; requests to `/api` are forwarded to `BusinessService` at `https://localhost:5030` (`proxy.conf.json`) |
| `npm test -- --watch=false` | Unit tests (Vitest) |
| `npm run build` | Production build |
| `npx prettier --check "src/**/*.{ts,html,scss}"` | Formatting check |
| `npm run generate:businessServiceClient-client` | Regenerate the API client with NSwag; `BusinessService` must be running locally |

`src/app/api/business-service-client.ts` is generated. Regenerate it instead of editing it.
