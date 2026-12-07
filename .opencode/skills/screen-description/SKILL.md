---
name: screen-description
description: ALWAYS use this skill when the user's message starts with or contains "Doc: Screen Description" (any casing, e.g. "Doc: Screen Description Audit Log"). Write a "Function Details" screen description (Preconditions, Process steps, Postconditions, Error Handling, Security Measures, then the screen picture at the end) for a G54 screen and export it to a Word .docx (also uploadable as a Google Doc). Use this whenever the user asks to write/describe/đặc tả/mô tả màn hình, "screen description", "function details", "mô tả chức năng màn", or wants a screen spec for SRS/SDD/report in Word or Google Docs — even if they don't say "docx".
---

# Screen Description → Word / Google Docs

Goal: one `.docx` per screen (or several screens in one file) in the team's "Function Details" format, grounded in real code, with the screenshot at the end.

**Shortcut:** `Doc: Screen Description <screen name(s)>` — treat the text after the prefix as the screen(s) to document (comma-separated = several screens in one file). If no screen is named, ask which one.

## 0. Cost & Tooling Rules (read first)

- **Never read big existing specs whole.** `docs/screen-descriptions/*.spec.json` can be 30 KB+. Locate screens with `Select-String -Path docs/screen-descriptions/<file>.spec.json -Pattern '"screen"'`, then call `read_file` with `StartLine` and `EndLine` covering only the screen you reuse. Reuse its verified facts and existing images in `docs/screen-descriptions/img/` instead of re-deriving or re-capturing.
- **Write `spec.json` once with `write_file`.** Do not generate it through long `pwsh` command strings or throwaway generator scripts. Fix small errors with `edit_file`, not by rewriting the whole file.
- **Never dump `localization.json`.** It has very long lines. Use [lookup_i18n.py](./scripts/lookup_i18n.py):
  ```powershell
  python .claude/skills/screen-description/scripts/lookup_i18n.py --prefix auditLogs
  python .claude/skills/screen-description/scripts/lookup_i18n.py --key login.signIn campaigns.title
  python .claude/skills/screen-description/scripts/lookup_i18n.py --text "audit" --contains
  ```
  It prints `path | vi | en` per hit. Do not write your own dictionary filter.
- **Read only targeted code slices.** Locate lines via `Select-String` (or GitNexus `query_graph_tool` / `node .gitnexus/run.cjs` with `repo: "Fall26_SEP490_G54"`), then call `read_file` with `StartLine` and `EndLine`. Controllers give route + `[HasPermission(...)]` cheaply; open a service only for validation rules and error codes.
- **Parallelize independent work.** Send independent `read_file` / `invoke_subagent` calls in the same turn.
- **Ask once if ambiguous.** If the user pastes a list without clarifying grouping (one file vs per screen/UC) or language (English vs Vietnamese), ask before scanning code.
- **Keep images out of the model context.** Never call `read_file` on screenshots for spec writing, and do not use the `browser` subagent for this workflow. Capture via [capture_screen.mjs](./scripts/capture_screen.mjs), which prints only the saved file path.
- **No running app → no screenshot hunt.** Reuse existing images in `docs/screen-descriptions/img/`; omit `image` for screens that have none and report it. Only start the app if the user asks for new screenshots.
- **API-only UCs.** If the endpoint exists with no frontend caller, describe it from the controller/service in one pass, mark `"API only, not verified on screen."` in Preconditions, and stop searching the frontend.
- **Keep scratch files clean.** Put any temporary helper files in the Antigravity scratch directory (`<appDataDir>\brain\<conversation-id>\scratch\`), never inside `docs/`.

## 1. Gather Facts From Code (do not invent)

Reviewers compare the doc against the running app, so every step, button label, and message must come from code:

- **Frontend**: `frontend/src/app/features/<feature>/` — component `.ts`/`.html` for init calls, displayed regions/columns, buttons, filters, navigation targets, and empty/error states. Pull user-facing texts from `frontend/src/app/core/i18n/localization.json` via `lookup_i18n.py` (`translations.en` for English docs, `translations.vi` for Vietnamese docs).
- **Backend**: `backend/src/G54.Api/Controllers/` and `backend/src/G54.BLL/` — endpoints, `[HasPermission(...)]` (→ actor + preconditions + security), data scope / active filters (→ security), validation attributes & `ErrorCodes.*` / exceptions (→ error handling).
- **Actor names**: use G54's real roles (e.g., `Admin`, `Branch Manager`, `Department Manager`, `Employee`), never generic `"User"` unless the screen is public.

If something cannot be verified in code, write it plainly and report it as unverified.

**Delegate code scanning to `research` subagents:**
For each screen (run in parallel when documenting multiple screens), invoke a subagent with `invoke_subagent`:
- `TypeName: "research"`
- `Model: "flash"`
- `Role: "Screen Scanner - <Screen Name>"`
- Remind the subagent: **do not call `update_plan` or `wrap_up`**.

Require this exact structured reply and nothing else (no code dumps):

```text
route:              <frontend route>
actor/permission:   <roles>, <HasPermission codes>
endpoints:          <METHOD /path> per call
on init:            <what loads, request params>
fields shown:       <columns/regions, in order>
actions:            <buttons, filters, search, paging, navigation targets>
data scope:         <branch/owner/active filters>
validation/errors:  <rule or code> -> "<exact vi | en message>"
empty/error states: <condition> -> "<message>"
i18n pairs:         <path | vi | en> for every label and message used
unverified:         <anything not found in code>
```

If the `research` subagent's read-only sandbox cannot execute Python (`lookup_i18n.py`), have it return the exact i18n keys/paths used in the template/TS file, and run `lookup_i18n.py` once in the parent turn. Open source files directly only to resolve items listed under `unverified`.

## 2. Content Format

Mirror this structure exactly (English by default; Vietnamese if the user writes/asks in Vietnamese):

- **Function Details** (bold section heading)
- **Preconditions** — 2–4 bullets: who can access, required permission/login, data that must exist.
- **Process** — numbered steps, each `**Short Step Title:**` followed by one indented bullet sentence. Order: actor opens screen → system sends request → server retrieves data (list real fields) → system displays each region → actor interacts (filter, search, paginate, open detail, submit…) → result/navigation. Usually 5–9 steps. Use `"The system…"`, `"The server…"`, `"The <Actor>…"`.
- **Postconditions** — what is true after success, plus one bullet per navigation/outcome branch.
- **Error Handling** — bullets `**Case Name:** Display … such as "<exact message>".` Cover: empty data, load failure, validation errors, permission denied (403) / session expired (401) when applicable, unexpected errors.
- **Security Measures** — bullets: permission checks, data scope (branch/owner), server-side source of truth, auth for user-specific actions, audit logging if any.
- **Screen picture** — at the end, with caption `Figure: <Screen name>`.

Reference example: [sample.md](./references/sample.md).

## 2b. Plain-Writing Pass (mandatory)

1. Write every text field (`preconditions`, `process`, `postconditions`, `errors`, `security`) in a neutral, plain technical-spec voice — no opinions, no marketing filler.
2. After writing `spec.json`, run a re-scan in `pwsh` and fix any matches with `edit_file` (do not re-read the whole file):
   ```powershell
   Select-String -Path docs/screen-descriptions/<name>.spec.json -Pattern "ensur|seamless|robust|comprehensive|crucial|enhanc|leverag|intuitive|user-friendly|serves as|allows the user|—|–"
   ```
3. State in the final report (Section 6) that this re-scan was run.

Do not change JSON keys, paths, or structure.

**What to fix:**
- Inflated or AI words: `seamlessly`, `robust`, `ensures`, `comprehensive`, `crucial`, `enhance`, `leverage`, `intuitive`, `user-friendly` → state what the screen actually does.
- Trailing `-ing` riders (`"..., ensuring data integrity"`): keep the concrete fact; drop the rider unless code explicitly performs it.
- `"serves as"` / `"provides"` / `"allows the user to"` → `"is"` / `"has"` / `"the <Actor> can"`.
- Padded lists or triads: list only fields, buttons, and filters present in code.
- Not-X-but-Y contrasts, repetitive closers, staged openers.
- Em/en dashes (`—`, `–`) in prose → comma, colon, or period.
- Missing actor: every Process step names who acts (`"The Admin…"`, `"The system…"`, `"The server…"`).

**Keep what the template requires:**
- Bold section headings and `Short Step Title:` / `Case Name:` labels.
- Exact UI labels and messages from `localization.json` (preserving quotes and casing).
- Exact endpoint routes, permission codes, and error codes from code.
- Verify no step, field, message, permission, or error case was dropped or invented relative to Section 1.

## 3. Screenshot

Use a screenshot provided by the user, or reuse an existing one in `docs/screen-descriptions/img/`. Otherwise, if the G54 app is running, run [capture_screen.mjs](./scripts/capture_screen.mjs):

```powershell
node .claude/skills/screen-description/scripts/capture_screen.mjs --route audit-logs --out audit-log-list
```

**Important for Windows / Antigravity:**
- Because `capture_screen.mjs` connects to a local server (`http://localhost:4200` or Docker `http://localhost:<FRONTEND_PORT>`), run this single command with `BypassSandbox: true` when targeting an externally running app.
- Avoid a leading `/` on `--route` (pass `audit-logs`, not `/audit-logs`).
- The script opens a `1440x900` headless Chromium window, sets `bpms_language = 'vi'` in `localStorage` (team reports use Vietnamese screenshots even for English specs), logs in with `BOOTSTRAP_ADMIN_*` from `docker/.env`, navigates to the route, saves `docs/screen-descriptions/img/<out>.png`, and prints ONLY the saved path.
- Flags: `--base <url>` (default `http://localhost:4200`), `--email` / `--password` or `--demo` (uses `SEED_DEMO_PASSWORD`) for non-admin accounts, `--full` for full page, `--wait <ms>`.
- Prerequisites if missing: `npm i --no-save playwright` inside `frontend/` (`BypassSandbox: true` only if network install is needed) and `npx playwright install chromium`.
- Do NOT call `read_file` on the captured PNG unless troubleshooting a capture error.
- If the app is not running or capture fails, omit `image` (script renders `[Screen picture not available]`) and note it in the final report.

## 4. Build the `.docx`

Write `docs/screen-descriptions/<screen-name>.spec.json` with `write_file`:

```json
[
  {
    "screen": "Audit Log List",
    "preconditions": ["..."],
    "process": [
      { "title": "Access Screen", "detail": "The Admin opens ..." }
    ],
    "postconditions": ["..."],
    "errors": [
      { "title": "No Logs Available", "detail": "Display a message such as \"...\"" }
    ],
    "security": ["..."],
    "image": "docs/screen-descriptions/img/audit-log-list.png"
  }
]
```

Then run [build_screen_doc.py](./scripts/build_screen_doc.py) (requires `python-docx` and `typing_extensions`):

```powershell
python .claude/skills/screen-description/scripts/build_screen_doc.py docs/screen-descriptions/<screen-name>.spec.json docs/screen-descriptions/<screen-name>.docx
```

Verify the command prints `Saved ... (<N> screen(s))` and exits with code 0. Default output folder: `docs/screen-descriptions/<screen-name>.docx` unless the user specifies another path.

## 5. Google Docs

- By default, return the `.docx` path — it opens directly in Google Docs when uploaded to Google Drive.
- Only if the user explicitly asks to upload/convert to Google Docs directly: check `list_plugin_accounts` for a connected Google Docs/Drive plugin. If none is installed/connected, use `search_marketplace` (e.g., `["google docs", "google drive", "gdocs"]`) to suggest the plugin rather than inventing credentials or workarounds. Always confirm with the user before creating files in their Drive.

## 6. Report

Keep the report concise:
1. Clickable links to the generated `.docx` (and `.spec.json`) files.
2. List of screens included.
3. Confirmation that the plain-writing re-scan (`Select-String`, step 2b) was completed and clean.
4. Any unverified items (API-only UCs, missing screenshots, unverified messages).
