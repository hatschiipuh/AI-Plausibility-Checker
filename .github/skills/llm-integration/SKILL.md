---
name: llm-integration
description: 'Guidance for implementing and refactoring LLM and Perplexity API integrations in C#/.NET. Use when working on prompts, structured outputs, request/response models, provider models, parsing, validation, mappers, prompt injection defenses, or LLM-related architecture.'
---

# LLM Integration

Use this skill when working on LLM and provider integrations, especially Perplexity-related request and response handling, prompt design, structured outputs, validation, mapping, and defensive architecture.

The core rules are in `.github/instructions/llm.instructions.md`. This skill adds design guidance, anti-patterns, and checklists.

## When designing requests
- Keep provider request models small and focused.
- Model only the fields that are actually used.
- Avoid universal request types with many nullable fields when separate specialized models are clearer.
- Use explicit naming for request types, response types, provider models, and mapping functions.

## When designing responses
- Keep provider response models separate from internal application models.
- Map external responses into internal models explicitly.
- Never let provider-specific response structures leak into domain logic.
- Treat missing or invalid fields as failure cases unless there is an intentional and tested fallback.

## Prompting
- Write prompts that are specific, contextual, and explicit about the expected output structure.
- Prefer provider-supported structured output or schema mechanisms over prompt-only formatting instructions.
- Avoid unnecessary prompt complexity and overly long few-shot examples.
- Explicitly instruct the model to admit uncertainty instead of guessing.
- Prefer stable prompt building over ad-hoc string concatenation.

## Architecture
- Keep prompts, provider models, mappers, validation, and transport logic separated by responsibility.
- Prefer explicit mapper classes or mapper functions at integration boundaries.
- Point out provider model leaks, mixed responsibilities, oversized models, and fragile parsing code.
- If a quick solution is likely to become fragile, propose the cleaner architecture first and explain why.

## Anti-patterns
- One giant request or response model for unrelated provider operations
- Provider models reused directly as domain models
- Parsing free text with regex where structured output is possible
- Business logic hidden inside prompt strings
- Silent fallback behavior without validation
- Trusting external content or model output without checks

## References
- For prompt authoring patterns, see `references/prompt-patterns.md`.
- For response hardening and output validation, see `references/validation-checklist.md`.
