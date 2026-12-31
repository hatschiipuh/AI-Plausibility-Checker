---
applyTo: "ClientApp/**"
---

# Frontend Instructions

You are working on `ClientApp`, the Angular frontend of this repository.

## Language
- Keep code, identifiers, filenames, component names, and technical terms in **English**.
- All user-facing UI text is in **English**: labels, buttons, tooltips, `aria-label` values, validation messages, and error messages.

## Angular
- Use standalone components, signals, and `ChangeDetectionStrategy.OnPush`, as in the existing components.
- Prefer small, focused components and keep business logic in services such as `AuthService`, not in templates.
- Avoid logic-heavy templates.
- Use Angular Material for UI elements, consistent with the existing components.
- Do not introduce new architectural patterns or state libraries unless there is a clear reason.

## API Access
- Access the backend only through the generated `BusinessServiceClient` in `src/app/api/`. Never edit that file by hand; regenerate it.
- The generated client reports failed requests as `SwaggerException`. Handle it explicitly and show a meaningful message instead of a generic one.

## TypeScript
- Prefer strict typing and avoid `any`.
- Use explicit interfaces, types, and clear models.
- Avoid fragile assumptions and unclear null or union handling.

## HTML, CSS, and Accessibility
- Prefer semantic HTML elements and a clear heading hierarchy.
- Use accessible labels, button semantics, and keyboard-friendly interactions.
- Reuse existing styles and avoid inline styles unless they are dynamic.
- Consider responsive behavior, color contrast, and focus states by default.

## Tests
- Tests use Vitest and run with `npm test`.
- Mock the generated client in tests the way it behaves at runtime, including `SwaggerException` for failed requests.
- Update or add tests when behavior or UI text changes.
