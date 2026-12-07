# BPMS – AI Agent Context (as of 02/12/2026)

> Paste at the start of any AI session on BPMS. On conflict with older docs (Report 1 rev 12/10, Report 3 rev 21/10) **this file wins**. ⚠ = not final, ask before relying on it. All documents are in **English**.

## 1. Project
- **BPMS – Banking Employee Work Management and Performance Evaluation System**, SEP490-G54 capstone, web app. The development seed models Chi nhánh Hà Nội (`CN-HN`).
- Team: Ngô Thế Quân (leader, DevOps + overview docs), Nguyễn Tiến Thành (tech lead + AI), Trương Duy Mạnh (dev + QA), Dương Xuân Phú (dev), Nguyễn Tuấn Kiệt (dev).
- Jira `sep490-bpms`, project `GB`. Planning: 5h/day × 7 days/week. Coding phase: 5 weeks from 12/10/2026; code ships with design spec + sequence diagrams.
- Report 3: https://docs.google.com/document/d/1Pa0Qo6Vf8U1EleIWR2EXi63MIRLBnxAS/edit

## 2. Scope
- **Main focus = performance evaluation**; task management is supporting. Mentor (18/10): do not drift toward schedule/task management.
- Core chain: Business Objective → KPI Definition → Target Allocation → Work → Result (transaction/CIF code) → Reconciliation with imported data → KPI Contribution (immutable ledger) → Performance Evaluation → Ranking → HR export.
- Principles: traceability (score → evidence/imported transaction); KPI actuals never entered manually; role-specific evaluation profiles.
- **Standalone**: no real-time/API integration. Data in/out only via Excel (.xlsx) fixed templates.
- **Individual-customer Sales only.** Điểm giao dịch Trụ sở and PGD Cửa Bắc each have two teams. PGD Cổ Linh and PGD Hàng Đậu report directly to their PGD directors. A team lead keeps the `SALES` position and `EMPLOYEE` role. The head office uses `SALES_MANAGER`. Each PGD uses `PGD_DIRECTOR` with the `DEPT_MANAGER` role and no evaluation profile. The branch also seeds `BRANCH_MANAGER`, `QA`, `HR_OFFICER` and `SYS_ADMIN`.
- Out of scope: Credit Officer/loans/NPL, Delegation, AI scoring/alerts, priority customers, queue system (JCM/VCM), email, self-service forgot-password, employee transfer UC, session management UC, Head Office actor, regional director, mobile.

## 3. Actors (6)
| Actor | Responsibilities |
|---|---|
| System Admin | Accounts (manual or via employee import; deactivate, never delete; reset passwords), permission matrix (Resource×Action×Scope), system parameters, KPI Definitions, WorkTypes, Evaluation Profiles, product multipliers, quality ratio per period, **all data imports (Admin only)**, except the campaign customer (lead) file, which the Dept Manager imports into their campaign (23/11), audit log |
| Sales Officer | Serves individual customers, creates work, submits transaction/CIF codes, views their own KPIs and files appeals |
| Department Manager | Allocates targets to staff, assigns work, approves only work outside WorkType list, evaluates & ranks department, first-level disputes, campaign plans; has a personal KPI separate from department KPI |
| Branch Manager | Objectives, branch/dept targets, approves KPI definitions, campaigns, multipliers, rankings; pre-close, publish, lock period; second-level appeals. Does not adjust employee targets directly |
| QA / Inspector | Risk events (penalty points), reconciliation review, quality flags, QA dashboard |
| HR Officer | Views/exports locked ranking records (xlsx/PDF) |

### Roles (6, no aliases)
The database, JWT role claims and sidebar use exactly these codes (`RoleCodes.cs` in the backend, `role-codes.ts` in the frontend). Migration `ConsolidateRoles` merged ADMIN → SYSTEM_ADMIN, MANAGER → DEPT_MANAGER, QA → VERIFIER.
| Actor | Role code | Sidebar workspace | Notes |
|---|---|---|---|
| Sales Officer | `EMPLOYEE` | employee | |
| Department Manager | `DEPT_MANAGER` | departmentManager | |
| Branch Manager | `BRANCH_MANAGER` | branchManager | holds `evaluation:finalize` (Branch) |
| HR Officer | `HR_OFFICER` | hr | read-only: employees, organization, evaluation results |
| QA / Inspector | `VERIFIER` | qa | |
| System Admin | `SYSTEM_ADMIN` | admin | explicit grants for every permission except department / employee / job position write (view- or import-only) |

## 4. Key business decisions
- **KPI sources (23/10):** all results come from Core Banking transaction imports + service-rating imports. Matched results are auto-approved; manual approval only for work outside the WorkType list.
- Employee submits a **transaction or CIF code** per work item; system reconciles with imported data → Matched / Not Matched / In Review.
- **Targets (23/10):** system auto-splits into month/week/day (replaces manual monthly split + suggested daily).
- Admin sets the **quality ratio** (weights between groups) before each quarterly or annual period.
- **Product multipliers** follow bank rules, entered by Admin, approved by Branch Manager.
- KPI Definitions created by Admin, approved by Branch Manager; Branch Manager can request a missing KPI while creating an objective.
- **Period-end:** pre-close check (pending In Review results carry to next period after deadline) → Dept ranking → Branch approval → **Publish** (appeal window opens) → **Lock** (snapshot).
- **Disputes:** 2 levels (Dept Manager → Branch Manager). One shared appeal modal for result dispute and score appeal; employee may withdraw.
- **Ranking:** within department + job position; groups too small rank at branch level per position. Tiers by forced distribution (top %); qualitative score has a configurable cap. ⚠ Mentor (05/11): ranking should be a criteria matrix (criterion A met? B met? → rank, best fit takes higher slots first), the period (quarter/year) is configurable, the **Dept Manager proposes** (not the system), and the manager sets the final rank with a reason (ties, special cases such as someone leaving). Reconcile with forced distribution.
- Employee data changes only via import (no Update Employee UC); missing employees are not deleted, only TERMINATED deactivates. Department / Job Position are view-only.
- Sales deposit KPI = new-opening volume, not balance.
- Work Details (SCR-WRK-03) has no Accept/Reject section.
- QA randomly samples 5% of approved results, independent of any approver (25/10).

## 5. Artifact conventions
- **Use cases:** 118 UCs (UC01–UC118, list as of 15/10). No generic "Manage X"; split Create/Update/View/Delete with explicit actors. Descriptions: "As a <actor>, I want to …, so that …".
- **UC diagrams:** draw.io, black-and-white, one A4 portrait page, FCM style (actor → few main UCs, others via visible <<include>>/<<extend>>), compact ellipses, no UC numbers, actor lines attach at UC upper-left.
- **Swimlanes:** UML activity, black-and-white, single start node, one continuous flow, black-box actor interactions only, no text on connectors, no overlapping lines. AS-IS before TO-BE.
- **Context diagram:** BPMS as center circle, actors around, no external systems, one line per data flow, straight/orthogonal connectors.
- **Screen flow:** one diagram per actor, complete; Arial, square boxes; list / details / create-edit are separate screens. Codes: SCR-AUTH, USR, NTF, ADM, ORG, STRAT, CFG, CMP, WRK, REV, PRF, EVL, RSK, APL (106 screens in Screen_Descriptions.md).
- **ERD:** Chen style, black-and-white, cardinality on every relationship; no WorkflowInstance; associative tables for M:N; **no import entities** (imported data maps directly into business tables).

## 6. Tech stack
- Backend: ASP.NET Core 8 Web API, 3-tier (G54.Api, G54.BLL, G54.DAL, G54.DbMigrator), EF Core 8 + PostgreSQL, Redis, JWT Bearer, Serilog, xUnit.
- Frontend: Angular 22, TypeScript 6, Karma/Jasmine, ESLint, Prettier, Husky.
- Docker Compose (postgres, redis, pgadmin, migrator, api, frontend; separate prod file). GitHub Actions: backend-ci, frontend-ci, codeql.

## 7. Known document inconsistencies to fix
- Update Report 1 to reflect the Sales scope and two-branch organization.
- Report 3 entities list ImportBatch / ImportRowError / ImportedTransaction / ImportedServiceRating (conflicts with ERD decision); NFR-09 depends on ImportBatch ID.
- Report 3 screen list (43) ≠ Screen_Descriptions.md (106); the 106 version is current.
- Handover approval/SLA remnants (removed 23/10): SCR-WRK-05, SLA parameter in SCR-ADM-04, non-screen function #5, MSG16, NFR-11 wording.
- SCR-REV-04 Verification Queue/Decision assumes manual approval of all results → now only non-WorkType work.
- Report 3 still allows Dept Manager Excel import of employee targets; SCR-STRAT-05 manual monthly split vs auto-split.
- BR-39, BR-42 missing; re-check MSG references to BR numbers.

## 8. BR decisions (25/10/2026)

This table records the 25/10 decisions. Teller-related BR-01 and BR-07 predate the Sales-only scope.

| BR | Decision | Rule / follow-up |
|---|---|---|
| BR-01 | Keep | Requests ≥ configurable amount (e.g. 50M VND) → Teller hands over to Sales Officer. Threshold is a parameter (SCR-ADM-04) |
| BR-02 | Narrowed | Maker ≠ Checker only for work outside WorkType list |
| BR-07 | Rewrite | Teller (referrer) and Sales Officer (processor) credited under different KPI items via transaction/customer code + Refer ID. Missing/wrong Refer ID → credit processor only; row reported as import error for referral part |
| BR-09 | Rewrite | Matched → auto-approved; no data yet → In Review; mismatch → Not Matched (employee fixes code or appeals) |
| BR-13 / BR-45 | Move | To Assumptions section (system storage assumptions) |
| BR-21 | Delete | Also MSG16, handover SLA parameter (SCR-ADM-04), handover part of non-screen function #5 |
| BR-22 | Keep | Importing employee with TERMINATED deactivates account, returns pending work to department pool |
| BR-23 | Delete | Also MSG29 |
| BR-30 | Rewrite | Approved leave does not change targets (total/annual unchanged). Delete MSG25 |
| BR-32 | Rewrite | 5% sampling of approved results for QA; no link to or penalty for approver. Update MSG26 |
| BR-34 | Rewrite | Dept Manager has personal KPI separate from department KPI (dept KPI still rolls up from staff) |
| BR-37 | Delete | |
| BR-38 | Delete | Also MSG19 |
| BR-44 | Delete | Also MSG31; mandatory training → Limitations |
| BR-46 | ⏸ Hold | Waiting to confirm whether the employee file has PENDING_RESIGNATION status |

### Lead rules (BR-25, BR-43) – source decided, rules open
- Lead = potential customer assigned to a Sales Officer in a campaign (usually one work item). BR-25 locks lead + credit to assignee for 7 days; BR-43 returns an unstarted lead to the pool after 72h and records a Missed Lead violation.
- Problem: only employee, transaction and service-rating files are imported → no lead source.
- Options: (1) drop leads; campaigns only generate work from targets; delete BR-25/43, MSG30; (2) lead = work with a CIF, created manually or via Batch Work Generator, keep both rules; (3) add a lead import file (conflicts with 3-file decision).
- **Decision (23/11): option 3.** A campaign customer file (CIF, name, phone, note) is the 4th import. The Dept Manager imports it, splits customers to participants, and employees update contact status. A customer marked closed becomes a campaign Work with its CIF, so KPI still comes only from reconciliation. BR-25 / BR-43 remain open (not implemented). Contract: `docs/api/CAMPAIGN_CONTRACT.md` §5.

## 9. Open BR questions
| BR | Current text | Question |
|---|---|---|
| BR-06 / BR-49 | Weights per profile | Confirm weights = Admin-set quality ratio per period |
| BR-10 | Submitted gives no points | Keep; does "Approved" include auto-approval? |
| BR-12 | Campaign deadline + 5-min grace | Relevant if points use transaction date, not submission time? |
| BR-15 | Mid-period target change: freeze/new/recalc | Confirm with auto month/week/day split |
| BR-16 / BR-29 | Reversal entry; hard-lock month at 23:59:59 | Lock per month or per evaluation period (Publish → Lock)? |
| BR-17 / BR-18 | 1-star → alert; rating mapped by employee + transaction code | Keep; alert recipient still Dept Manager? |
| BR-20 / BR-35 | Veto cap; ≥50% per category for Good | Keep? Which tiers (A1–C)? |
| BR-31 | Dispute rejected results within 48h | Still 48h with 2-level (Dept → Branch)? |
| BR-33 | Multipliers 1.5x / 1.0x | Confirm: Admin enters, Branch Manager approves, examples only |
| BR-40a/b | Sales uncapped, Operations capped 150% | Keep; cap configurable? |
| BR-41 | Unit < 70% → individual × 0.8 | Keep? Configurable? |
| BR-48 | Contribution = Σ(Actual/Target × Multiplier) | Confirm with auto-split targets |
| BR-39, BR-42 | Missing | Removed or renumber? |

## 10. Mentor guidance on the problem (meetings W6–W11 and W13, 18/10–03/12/2026)
Source: team meeting minutes (Note GG Meet), weeks 6–11 and 13 (W12 not recorded here).

### Problem framing
- Input data comes from import/export (or API) — never hardcoded.
- Start from the actor and the problems they face; confirm findings before designing. No solution before the problem is identified.
- Each screen shows only what is useful to its user in that situation; extra data hurts UX. Wording must state the meaning (e.g. "Behind schedule", not "Push now").
- Lists must handle large volumes.

### Screen feedback
| Screen | Mentor feedback |
|---|---|
| Complaint handling (18/10) | Goal: see which complaints exist and which need resolving first. Too much info; inconsistent style; list does not handle large volume |
| Department performance dashboard (22/10) | Purpose over chart count. Show key info and important notices fast; what matters differs per department. Manager sees department summary/KPI first, staff detail after |
| Annual target allocation (29/10) | Show annual target vs previous year (higher/lower); compare by year and quarter to justify the split (growth rate, season); target vs actual columns with colour for growth/loss; % growth vs previous locked quarter; guidance when allocating to reduce errors. Two needs: review last year, compare/plan next year |
| Department ranking (05/11) | See ranking decision in §4 |
| Daily staff & work monitoring (12/11) | For following, not controlling staff. Show daily progress toward targets (KPI is only the evaluation criterion); all work to date for staff + manager; upcoming milestones (schedule, evaluations) linking to target-setting screen to adjust; no per-person daily raw numbers |
| Branch/target progress (19/11) | Annual KPI is back-loaded (Q1 ~10%, Q2 20–30%, most in Q3–Q4). Compare against seasonal patterns of the fiscal year/quarter and a reference curve; charts over raw numbers so the remaining period can be adjusted. Top tiers usually need special, higher-impact KPIs |
| My Performance (19/11) | KPI progress list first (summary stats less important); track daily progress per KPI and per work item; show actual units, not only %; alerts must point to the exact work to fix; show which KPIs each work type needs; ⚠ open: how to order KPIs that carry more points/urgency |

### Council review 2 and instructor feedback (W13, 03/12/2026)
- **Result:** the team did not grasp the problem and must rework it. Screen design has issues: build accurate mockups. The team's working attitude must be corrected before solutions can be found.
- **Main focus is KPI.** Dig deep into what a KPI is, what it is for, how it is evaluated and how to track it effectively. Concrete problem to solve: one department has many KPIs; how is progress tracked, and how does the manager see which KPI is urgent?
- **Regional director scope (open scope risk):** treat it as a simple option — one more management layer, more data and small handling, little value to assess. Do not stop at it. Ask the instructor about the real business to be implemented. Do not ask about mockups again.
- **Domain method:** learn the financial concepts, then find who handles them and where they get stuck → extract the problem → find the solution. Present problem first, then feature (solution).
- **Testing:** state the numbers to reach and which problem they solve. The team must explain what testing is for, the test types and steps, and why each case or user is tested. If unanswerable before the council, it looks like the work was generated without understanding.
- **Capstone mindset:** not a pass-the-course subject; it tests applying everything learned. Meeting the council's requirements is the minimum.
- **Presentation:** the council has 1 hour, so it only finds flaws visible in that hour, not all system problems; discuss the rest with the mentor. Unclear explanation makes the council misunderstand the problem or solution, which directly hurts the team's result. Keep asking and confirming, even what is thought known.
