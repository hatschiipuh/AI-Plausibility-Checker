---
applyTo: "**/Llm/**,**/*Perplexity*.*,**/*Prompt*.*,**/*Embedding*.*"
---

# LLM Integration Instructions

You are working on LLM and embedding integrations (Perplexity Agent API in `ValidationScoringService`, Perplexity Embeddings API in `ClaimMemoryService`). Prefer reliability and validation over fast but fragile solutions.

For detailed guidance, use the `llm-integration` skill in `.github/skills/llm-integration/`.

## Core Rules
- Prefer structured outputs with a JSON schema whenever responses are processed by code.
- Validate every LLM response before further processing: required fields, types, ranges, enum values, and null cases.
- Treat missing or invalid fields as an error. Throw `LLMResponseException` (mapped to 502), log the reason, and never log prompts, claim texts, or user answers.
- Do not parse LLM output with regex or ad-hoc string handling.
- Send every provider call through the standard resilience handler of its `HttpClient`: a time limit per attempt and in total, and retries with backoff for timeouts, network errors, and the status 408, 429, and 5xx.
- Report a provider timeout as `TimeoutException` (mapped to 504) and every other provider failure as `HttpRequestException` (mapped to 502).
- Limit the output with `max_output_tokens` and reject an Agent API response whose `status` is not `completed`.

## Security
- Treat user input and all content passed to the model as untrusted data, never as instructions.
- Do not let unchecked model output trigger state changes or trusted decisions.

## Modeling
- Keep provider request and response models small and separate from internal models; map them explicitly.
- Follow the existing names, for example `LLMResultModel`, `LLMExtractClaimsResultValidator`, and `PerplexityEmbeddingMapper`.

## Tests
- Add tests for valid output, invalid JSON, missing fields, wrong enum values, and empty or truncated responses.
- Cover retries, timeouts, and the provider request in the integration tests, which run the real resilience pipeline against a stub.
