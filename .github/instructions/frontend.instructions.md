---
applyTo: "ClientApp/**"
---

# Frontend Instructions

You are working on `ClientApp`, the Angular frontend of this repository.

## Language
- Keep code, identifiers, filenames, component names, and technical terms in **English**.
- All user-facing UI text is in **English**: labels, buttons, tooltips, `aria-label` values, validation messages, and error messages.

## Angular
- Use standalone components and `ChangeDetectionStrategy.OnPush`, as in the existing components.
- Keep state that several components share in a service as signals, as `AuthService` does. `AppComponent` keeps its state in plain fields and calls `markForCheck` after each asynchronous change; follow the pattern of the file you change.
- Prefer small, focused components and keep business logic in services such as `AuthService`, not in templates.
- Avoid logic-heavy templates.
- Use Angular Material for UI elements, consistent with the existing components.
- Do not introduce new architectural patterns or state libraries unless there is a clear reason.

## API Access
- Access the backend only through the generated `BusinessServiceClient` in `src/app/api/`. Never edit that file by hand; regenerate it.
- The generated client reports failed requests as `SwaggerException`. Handle it explicitly and show a meaningful message instead of a generic one.
- `authTokenInterceptor` adds the access token and ends the session on a `401`. Do not handle an expired session in a component.
- A request can still be on its way when the user is signed out. Ignore its answer, as the handlers in `AppComponent` do.

## TypeScript
- Prefer strict typing and avoid `any`.
- Use explicit interfaces, types, and clear models.
- Avoid fragile assumptions and unclear null or union handling.

## HTML, CSS, and Accessibility
- Prefer semantic HTML elements and a clear heading hierarchy.
- Use accessible labels, button semantics, and keyboard-friendly interactions.
- Reuse existing styles and avoid inline styles unless they are dynamic.
- The Content Security Policy in `nginx.conf` allows scripts, fonts, images, and requests only from the app's own origin. Do not add inline scripts or resources from a CDN; add fonts and icons as npm packages in `angular.json`.
- Consider responsive behavior, color contrast, and focus states by default.

## Tests
- Tests use Vitest and run with `npm test`.
- Mock the generated client in tests the way it behaves at runtime, including `SwaggerException` for failed requests.
- Update or add tests when behavior or UI text changes.
