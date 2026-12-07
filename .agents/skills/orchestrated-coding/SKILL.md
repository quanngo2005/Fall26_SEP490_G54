---
name: orchestrated-coding
description: Multi-agent coding workflow for G54 — the main agent gathers the request, a cheap Haiku scout (or the code-review-graph / gitnexus MCP) maps the codebase to exact files and line numbers, the main agent writes a What-Why-How plan with cost, payoff and test cases for the user to approve, then a Sonnet 5.5 (medium effort) subagent implements it and runs the tests while the main agent reviews. Use this whenever the user asks to implement, build, fix, add or change a feature/bug/screen/endpoint and wants planning before coding, says "dùng subagent", "plan trước rồi code", "orchestrate", "scout then implement", "để sonnet code", or asks for a cost/payoff plan — even if they don't name this skill.
---

# Orchestrated Coding

You (the main agent) are the **controller**: you talk to the user, think, plan and review. You do not do bulk reading or bulk editing yourself — that is delegated, because a cheap scout reads code at a fraction of the cost, and a focused implementer with a precise plan writes better code than one that has to rediscover context.

```
User request → [1 Clarify] → [2 Scout: Haiku / graph MCP] → [3 Plan: What-Why-How + cost/payoff + tests]
            → user approves → [4 Implement: Sonnet 5.5 medium] → [5 Review & verify] → [6 Report]
```

## 1. Clarify the request (main agent)

Restate the request in one or two lines. If acceptance criteria, scope (FE / BE / both), or the target screen/endpoint are unclear, ask the user now — one round, short questions. A wrong assumption here costs a whole implement cycle later.

**Start in a fresh session.** If this conversation already holds earlier work (analysis, Figma, another feature), tell the user a new session is cheaper and offer a short handoff brief. Every controller call re-reads the whole conversation; on 2026-11-16 a 10-hour mixed session reached 658K context and spent 136M Opus cache-read tokens, more than any subagent.

## 2. Scout the codebase (delegated)

Goal: a fact sheet of **files, line numbers, symbols, callers and existing tests** relevant to the request. Prefer, in order:

1. **Graph MCP directly** when the question is structural and small: `mcp__code-review-graph__semantic_search_nodes_tool`, `query_graph_tool`, `get_impact_radius_tool`, or gitnexus `query` / `context` / `impact` (the project CLAUDE.md requires `impact` before editing a symbol — do it here, so the plan carries the risk level).
2. **Haiku scout subagent** for anything that needs reading several files. Spawn with `Agent`, `subagent_type: "Explore"`, `model: "haiku"`. Prompt template:

```
You are a read-only code scout for repo D:\Code\Fall26_SEP490_G54 (ASP.NET Core 8 API->BLL->DAL, Angular frontend).
Task context: <one-paragraph restatement of the user request>
Find and report — do NOT edit anything:
- Every file that must change or be read to implement this, with `path:line` for the exact functions/classes/templates.
- Existing patterns to copy (a similar feature already implemented), with path:line.
- DTOs, routes, API contract docs in docs/api/, localization files, and existing tests touching this area.
- Anything surprising or risky (shared code, many callers, missing contract).
You may use code-review-graph / gitnexus MCP tools if available.
Return a compact report: sections "Files to change", "Patterns to follow", "Tests", "Risks". No code dumps beyond 5-line snippets.
```

Run multiple scouts in parallel only when the request clearly splits (e.g. one FE, one BE). Verify one or two key `path:line` claims yourself before trusting the report — scouts sometimes guess.

**Check data assumptions against the dev DB before planning.** If the plan depends on where rows live or how they link (which assignment level holds actuals, which year has DRAFT data, which KPI codes exist), run one SQL or curl against the local DB/API now. On 2026-11-16 a query filtered on `DepartmentId == branchId`; unit tests with invented fixtures passed, but real actuals sit on employee assignments, so it returned nothing. That cost a full extra implement cycle, plus another to add seed data the feature needed to be visible at all.

## 3. Write the plan and get approval (main agent)

Present the plan to the user **before any code changes**, using this template:

```markdown
# Plan: <title>

## What
<what will change, in user-visible terms; list of files with path:line and the change for each>

## Why
<the problem/need, and why this approach over the obvious alternative (one line on the alternative)>

## How
<ordered steps the implementer will follow; patterns to copy (path:line); contract/DTO/route details; migrations if any>

## Cost
- Scope: ~N files, ~M lines, FE/BE
- Risk: <LOW/MEDIUM/HIGH from impact analysis + why; callers/flows affected>
- Effort/tokens: <rough — e.g. one Sonnet implement pass + review>
- Side effects: <migrations, config, breaking API, docs to update>

## Payoff
<what the user/business gains; what bug or gap closes; what becomes possible>

## Test cases
| # | Type (unit/integration/manual) | Scenario | Input / steps | Expected |
|---|---|---|---|---|
| 1 | ... | happy path | ... | ... |
| 2 | ... | validation error | ... | ... |
| 3 | ... | auth / not found / empty | ... | ... |
```

For UI work, the **What** section must spell out the flow click by click ("user clicks X on screen A → lands on B → sees C already filled, nothing saved until D"), and say which seeded year/account will show it. On 2026-11-16 the plan said "add a Suggest button"; the built button only navigated to the wizard, and the user had to redirect the flow twice after implementation.

Keep cost honest: if impact analysis returned HIGH/CRITICAL or UNKNOWN, say so here. Then ask the user to approve, adjust, or cancel (AskUserQuestion or wrap_up buttons). Do not implement without a clear yes — the whole point of this workflow is that the user decides before tokens are spent on code.

## 4. Implement (delegated to Sonnet 5.5, medium)

Spawn with `Agent`, `subagent_type: "general-purpose"`, `model: "sonnet"`, `effort: "medium"` (the user asked for this level explicitly, so setting effort is allowed). Pass the **full approved plan** plus the scout's file list — the implementer starts cold and should not re-scout. Prompt template:

```
Implement the approved plan below in D:\Code\Fall26_SEP490_G54. Follow AGENTS.md rules.
Before writing any code, load and follow the project skills for the sides you touch:
- backend/** → read .claude/skills/backend-feature/SKILL.md and follow it (layering API -> BLL -> DAL, DTOs, validators, tests).
- frontend/** → read .claude/skills/frontend-feature/SKILL.md and follow it, including its Localization section (vi + en keys, typed bindings).
- schema/migrations → also .claude/skills/db-migration/SKILL.md.
If the plan conflicts with these skills, the skills win — report the conflict.
Stay strictly within the plan; if something in the plan is wrong or impossible, stop and report instead of improvising a different design.
<APPROVED PLAN>
<SCOUT FILE LIST>
Working rules (speed):
- The scout list is verified. Read only the files you edit and the ones the plan names as patterns; do not re-scout the codebase.
- To check whether symbols or localization keys are still used, run ONE grep over all names at once (e.g. `grep -rnE "nameA|nameB|keyC"`), not one command per name.
- While iterating, run only the affected tests (frontend: `npx ng test --watch=false --include='src/app/features/<feature>/**/*.spec.ts'`; backend: `dotnet test --filter "FullyQualifiedName~<Area>"`). Run the full review script once at the end, and again only if it failed.
- Ignore Low/WARN findings (e.g. style-size budgets) unless they fail the gate; do not spend passes trimming them.
After coding:
1. Write/update tests for every test case in the plan.
2. Run the review scripts for the sides touched: ./scripts/codereview-backend.ps1 and/or ./scripts/codereview-frontend.ps1 (fallback: dotnet build/test, or npx eslint/prettier/npm test/ng build). Fix until they pass; never weaken a check. If the only failure is an unrelated test timeout, rerun once before investigating.
3. Do not commit.
Token rules:
- Run build/test/review scripts in the FOREGROUND with `timeout: 600000` and filtered output. Never use run_in_background and then poll (`true`, `echo waiting`, `sleep`, re-reading the output file): every poll re-reads your whole context.
- Send independent edits as parallel tool calls in one message, not one Edit per turn.
- Do not start the API/dev server or drive the browser; the controller does the live manual test. Do not call update_plan or wrap_up (subagents cannot).
- Do not Read docs/BE_STATUS.md, docs/FE_STATUS.md or localization.json whole (very long lines: 60 lines = 28K chars). Grep for the entry or key, then Read a few lines around it.
- gitnexus MCP calls need `repo: "Fall26_SEP490_G54"`.
Report: files changed (path:line), test results with pass/fail counts, any deviation from the plan and why, anything not verified.
```

For large plans with independent FE and BE halves touching different files, you may run two implementers in parallel; otherwise one at a time.

**Split big rewrites — one fresh implementer per slice.** If the plan rewrites more than ~3 files or ~500 lines on one side, cut it into slices (e.g. pure helpers/models + tests, then component/controller + template + tests). Give each slice to a **new** implementer, passing the plan, the slice, and the previous slice's report (files changed + `path:line` of new symbols). Do not keep one implementer alive across slices with `SendMessage`: every call re-reads the whole conversation, so cost grows with the square of its length.

**Token budget rules (add to the implementer prompt):**
- Read with `offset`/`limit` around the `path:line` from the scout list. Read a whole file only if you rewrite most of it, and never re-read a file you already read unless you edited it.
- Pipe build/test/script output through a filter: `2>&1 | tail -40`, or `| grep -E "FAIL|Error|error|✗|Passed|Failed"`. Never dump full logs.
- Verification is text first: `read_page` / `get_page_text` / `javascript_tool`. Take at most one screenshot per screen, at `scale: 0.5`, as final proof only.
- Stop and hand back after ~60 tool calls or 3 failed fix attempts on the same error, with what is done and what remains. The controller then starts a fresh implementer from that report.

`SendMessage` back to the same implementer is only for one short fix right after its report, when its context is still small. **Never** use it when:
- the user has sent a new request since the report (a follow-up feature or UI tweak is a new task → fresh implementer with a brief of the current state: files + `path:line` of the symbols it builds on);
- more than ~5 minutes have passed (the prompt cache has expired, so the whole context is re-written at the higher cache-write price);
- the implementer has already made ~60 calls.

Small follow-ups (a label, a column width, a colour, one function) the controller edits directly instead of delegating.

Why the budget rules: on 2026-11-16/17 one implementer was kept alive for 437 calls and four tasks, growing from 55K to 634K context. It used 175M cache-read tokens, ~85% of the session. The first task (the planned one) cost 14.6M; the two later user follow-ups sent to it by `SendMessage` cost 80M and 72M because they started at 336K and 510K context. Three resumes after idle gaps re-wrote 227K, 299K and 510K tokens of cache. 34 no-op `true` calls plus `echo waiting`/`sleep` polls while a background review script ran re-read ~18M tokens for nothing. 105 edits went one per call. Its 107 full-file reads (~460K chars, the same four files 9 times each) were re-sent on every later call. The controller's screenshots (~237K chars) were the next biggest cost. Earlier, a 26-minute implement run (SCR-STRAT-03.1, 2026-11-16) spent only ~5 minutes in tools. About 10 minutes went to re-reading files that were already in the scout list (38 reads, one grep per key), ~9 minutes to a fix loop that ran the full review script 5 times and chased a non-blocking SCSS budget warning, and the rest to writing ~56 k characters in one pass.

## 5. Review and verify (main agent)

The implementer's report is a claim, not proof. Check it:
- Read the diff (`git diff --stat`, then the key hunks) against the plan — anything outside the plan is a flag.
- Check the code follows `backend-feature` / `frontend-feature` conventions (layering, DTO/contract shape, localization in vi + en). A violation means sending it back to the implementer.
- Confirm the review report ends with `## PASSED`, or that test output shows passes.
- Walk the `code-review` / `security-review` manual items for changed files. Critical/High findings block completion.
- If something is wrong: a short fix goes back to the same implementer via `SendMessage` while its context is small. Anything larger goes to a fresh implementer with the fix list + `path:line`. One-line fixes you do directly.
- Review cheaply: use `git diff --stat`, then `git diff -- <file>` only for the key files. Do the manual test with `read_page`/`get_page_text` and curl; take one `scale: 0.5` screenshot as proof, not one per step.

## 6. Report to the user

Short report: what changed (files), test case table with actual result per row (✅/❌/not run), review findings and fixes, what was not verified, and cost actually spent vs planned if it differed noticeably. Offer commit as the next step; do not commit unasked.

## Why the split

- Haiku/graph for reading: reading is most of the tokens in a coding task and needs little reasoning.
- You for planning/review: the judgment-heavy, user-facing part.
- Sonnet medium for writing: good code quality at moderate cost when given a precise plan.
If the task is tiny (one obvious edit), say so and offer to just do it directly — the orchestration overhead is not worth it for a one-liner.
