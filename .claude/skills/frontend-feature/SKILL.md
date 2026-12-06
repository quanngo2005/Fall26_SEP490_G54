---
name: frontend-feature
description: Use when adding or changing G54 Angular components, HTML templates, SCSS styles, UI text, localization.json, VI/EN language switching, routes, services, interceptors, guards, API calls, environment variables, nginx config, or frontend tests.
---

# Frontend Feature (Strict Standard)

## Layout & Stack

```text
frontend/src/
  app/core/          Singleton API clients, models, auth interceptor, guards, i18n
  app/shared/        Shared UI kit (styles + standalone components), layout, target widgets, pipes
  app/features/<x>/  Lazy-loaded feature pages, drawers, modals, and feature utils
  environments/      environment.development.ts (dev), environment.ts (prod placeholders)
```

Stack: **Angular 22** standalone components, **strict TypeScript 6.0**, Signals, `@microsoft/signalr`, Node 22 LTS.

## Mandatory Pre-Flight Before Coding

1. **Click-by-Click UX Agreement**: For any new or changed UI flow, confirm exact clicks, target route/modal/drawer, prefilled values, validation, API call, and post-save state before writing code. Build only what was asked.
2. **GitNexus Impact Gate**: Run `impact({target: "<Symbol>", direction: "upstream", repo: "Fall26_SEP490_G54"})` or `node .gitnexus/run.cjs impact "<Symbol>" --direction upstream --repo .` before editing existing services, models, components, or shared helpers; confirm `UNKNOWN` results with a text search.
3. **Design System & Shared UI Kit First**: Read `frontend/docs/DESIGN.md` and reuse existing shared stylesheets and components (`src/app/shared/ui/data-table.scss`, `ui-controls.scss`, `metric-cards.scss`, `drawer.scss`, `workspace-page.scss`, `modal.scss`, `StatusBadgeComponent`, `TablePaginationComponent`, `UiSelectComponent`, `UiSearchInputComponent`, `RightDrawerComponent`) instead of duplicating CSS.

## API Contract & Auth Interceptor Discipline

Read `docs/api/API_CONVENTIONS.md` and `docs/api/<FEATURE>_CONTRACT.md` first (author the contract first if missing).

- **Root Resource Paths**: Call `${environment.apiUrl}/<plural-kebab-case-resource>` with **no `/api` or version prefix** and no trailing slash on `environment.apiUrl`. Use `HttpParams` for query strings.
- **Auth Interceptor Sync (`SEC-FE-H04` Gate)**: Whenever calling or adding an authenticated root resource path, verify it is listed in the allowlist regex in `frontend/src/app/core/auth.interceptor.ts` and covered in `auth.interceptor.spec.ts`. Missing entries drop the `Bearer` token and cause 401s in the real app.
- **Envelope & Typing**: Match `ApiResponse<T>` and `PagedResult<T>` (`app/core/api-response.model.ts`). Keep API wire interfaces separate from presentation view-models via explicit mappers. Zero `any` / `as any` in application `.ts` files (`FE-06` Gate).
- **Never Conceal Errors or Empty Data**: Never use `catchError` to return mock success on failed reads/writes/auth, and never replace valid empty server responses (`[]`) with sample rows. Surface real loading, empty, and error states.

## Component, State & Fail-Closed UX Rules

1. Use standalone components, lazy-loaded via `loadComponent` in `app.routes.ts`.
2. Model state with Angular Signals (`signal`, `computed`, `input`, `output`) and clean up RxJS streams with `takeUntilDestroyed()`.
3. Render all 4 states explicitly: **loading**, **empty**, **error** (localized message; never expose raw stack traces or SQL), and **success**.
4. **Fail-Closed Permissions**: Default capability flags (`canCreate`, `canApprove`, `canComplete`, `canAdjust`, etc.) to `false` until confirmed by the API/permission state. Route guards are UX only — backend enforces security.
5. **Money & Split Math**: Display VND in `triệu / trăm triệu / tỷ` captions/columns while keeping raw numeric values intact in form inputs and payloads. Distribute split remainders using **Largest Remainder** — never dump remainders onto Q4.

## Responsive CSS & 4 kB Style Budget (Blocking Gates)

Every UI change must hold cleanly at **`375px` (mobile)**, **`768px` (tablet)**, and **`1440px` (desktop)** with zero horizontal page overflow (`document.documentElement.scrollWidth <= window.innerWidth`):

- **Toolbar / Filter Bar / Header Actions**: Always set `display: flex; flex-wrap: wrap; gap: ...;` so controls wrap instead of clipping or overflowing narrow viewports.
- **Flex & Grid Children**: Set `min-width: 0` (and `max-width: 100%; box-sizing: border-box;`) on flex/grid children containing text, inputs, selects, or chips so long Vietnamese/English strings never blow out containers.
- **Data Tables**: Wrap wide tables in an `overflow-x: auto` container (using sticky first column where needed) or provide a responsive stacked card layout below `768px`.
- **Modals & Drawers**: Constrain width with `width: min(<max>px, calc(100vw - 32px))` (or `100vw` full-screen mobile sheet) and ensure header close (`Esc` + `×`) is never covered by the app header.
- **4.00 kB Component SCSS Budget (`FE-26` Gate)**: `angular.json` warns at `4kB` (`anyComponentStyle`) and `codereview-frontend.ps1` **fails on any build warning**. Reuse `src/app/shared/ui/*.scss`; when a component genuinely requires more styles, extract subcomponents or split into `*.part2.scss` and list both files in `styleUrls` on every consuming component.

## Localization (Strict VI / EN Parity — `FE-22` Gate)

Canonical dictionary: `frontend/src/app/core/i18n/localization.json`.

1. Expose translations via `LocalizedComponent` (`get localization()`) or a reactive signal/computed — **never** capture a one-time snapshot in `constructor()`.
2. Bind in templates with compact braces (no inner spaces, preserved by `prettier-angular-compact.mjs`):
   ```html
   <h1>{{localization.login.title}}</h1>
   <input [placeholder]="localization.login.passwordPlaceholder" />
   <button type="button" [attr.aria-label]="localization.common.close">{{localization.common.close}}</button>
   ```
3. Localize **all** visible text: headings, table headers, badges, placeholders, tooltips, `aria-label`s, validation errors, empty/loading/error states, toasts, and confirmation dialogs in **both** `translations.vi` and `translations.en` with real translations (never copy Vietnamese into English).
4. `FE-22` automatically blocks on:
   - Missing or extra keys between `translations.vi` and `translations.en`,
   - Empty or whitespace-only translation strings,
   - Mismatched `{placeholder}` interpolation tokens between `vi` and `en` (use `this.i18n.translate('section.key', { count })` for parameterized strings; never concatenate translated fragments),
   - Vietnamese diacritics copied into `translations.en`,
   - Any key in `formats.vi` / `formats.en` outside the 6 allowed formatting keys (`date`, `dateTime`, `currency`, `currencySymbol`, `thousandSeparator`, `decimalSeparator`),
   - Any `| translate` pipe in `*.html` or `as unknown as` cast on `localization`.
5. Never translate wire IDs, enum codes, route segments, or option values; never infer business state by comparing translated labels.

## Environment Variables & Deployment

To add a runtime variable (e.g. `FEATURE_X_URL`):
1. `src/environments/environment.development.ts`: dev value.
2. `src/environments/environment.ts`: placeholder `'__FEATURE_X_URL__'` (never `http://` in prod, `SEC-FE-H06`).
3. `frontend/scripts/replace_env.sh`: `sed` replacement `-e "s|__FEATURE_X_URL__|${FEATURE_X_URL}|g"` (enforced automatically by `FE-12` Gate).
4. `docker/docker-compose.yml`, `docker/.env.example`, and `frontend/nginx.conf` (if `connect-src` CSP or host routing changes).

## Testing & Verification Gates

- Every concrete component and service **must** be exercised by at least one `*.spec.ts` (`FE-27` Gate).
- Verify HTTP method, exact URL, query params, request body, `ApiResponse<T>` handling, empty/error states, and live `VI <-> EN` language switching via `HttpTestingController`.
- Keep frontend coverage above `FE-29` thresholds (`Lines >= 78%`, `Statements >= 76%`, `Functions >= 73%`, `Branches >= 58%`).
- Run `./scripts/codereview-frontend.ps1` until `## PASSED` with 0 blocking failures and 0 warnings.
- Drive the changed screen in the running app against the real API across `375px`, `768px`, and `1440px` in both `VI` and `EN`, run `node .gitnexus/run.cjs detect-changes --scope all --repo .`, and update `docs/FE_STATUS.md`.

## Never

- Hardcode API origins/URLs (`FE-11`), secrets (`SEC-FE-C01`), or UI strings in templates/TS.
- Leave `console.log`, `console.debug`, or `debugger` (`FE-15`), `TODO`/`FIXME`/`HACK` (`FE-28`), `fdescribe`/`fit` (`FE-23`), or `xdescribe`/`xit`/`pending` (`FE-24`).
- Use `any` / `as any` (`FE-06`), unreviewed `bypassSecurityTrust*` (`SEC-FE-C02`), `.innerHTML =` / `eval` (`SEC-FE-C03`), unreviewed `[innerHTML]` (`SEC-FE-H02`), or `target="_blank"` / `window.open()` without `noopener` (`SEC-FE-H07`).
- Weaken codereview scripts or edit generated reports manually.
