# EDC Integration Tracker — v1 Design (fresh start)

**Date:** 2026-05-28
**Supersedes:** the deleted .NET clean-architecture + React scaffold. The three planning
PDFs in this folder remain the *product* reference; this doc defines the leaner v1 build.

## Goal

An internal tool for tracking how lender clients are onboarded onto the firm's Encompass
EDC integration. Onboarding is a deterministic 14-step sequence, run once for UAT and
again for Production per lender. The tool makes "who owns the next action", what's
blocked, and how long it's been stuck explicit — replacing an email-driven, no-system-of-
record process.

## Why this is a rebuild

The first attempt was abandoned as over-built for a solo-maintained internal tool: a
5-project clean-architecture .NET solution + a React/Vite SPA talking to a separate API
(two processes, a Node toolchain, DTO contracts, OpenAPI codegen) + a strict
warnings-as-errors analyzer gate + EF rowversion optimistic concurrency. The ceremony
cost far exceeded the value.

## Stack & shape

- **One ASP.NET Core 9 Razor Pages project** (`MortgageLaw.EdcTracker`) — server-rendered,
  single `dotnet run`, no JavaScript build, no separate API.
- **EF Core + SQLite**, single file DB. EF used directly from a thin `WorkflowEngine`
  service and page handlers — no repository/UnitOfWork/MediatR.
- **Styling:** Pico.css via CDN (clean default look, zero build step). No Node/Tailwind.
- **One xUnit test project** for the workflow engine (+ one page-level happy-path test).
- **Build settings:** defaults. No `TreatWarningsAsErrors`, no `Directory.Build.props`
  analyzer gate.

## Project layout

```
MortgageLaw.EdcTracker/
  Models/      LenderClient, LenderContact, OnboardingRun, WorkflowStep,
               WorkflowStepEvent, WorkflowTemplate, enums
  Data/        AppDbContext, Migrations/, Seed (UAT + Prod templates, optional sample lender)
  Services/    WorkflowEngine.cs   (the isolated, unit-tested core)
  Pages/       Index (dashboard), Lenders/Create, Lenders/Detail
  wwwroot/     site.css
Program.cs     (DI, EF, MigrateAsync + seed on startup, routing)
tests/EdcTracker.Tests/   WorkflowEngineTests + one integration/page test
```

## Data model (v1)

- **LenderClient** — Id, Name, Slug (unique), Status (Prospect | InOnboarding | LiveUAT |
  LiveProd | Paused | Cancelled), Notes, CreatedUtc. Owns Contacts and Runs.
- **LenderContact** — Id, LenderClientId, FullName, Email, Role (EncompassAdmin |
  ProjectLead | TechContact | Executive), IsPrimary.
- **OnboardingRun** — Id, LenderClientId, EnvironmentType (UAT | Production),
  WorkflowTemplateId + Version, Status (NotStarted | InProgress | Blocked | Completed |
  Cancelled), StartedUtc, CompletedUtc, ParentRunId (links a Prod run to its UAT run).
  Owns Steps.
- **WorkflowStep** — Id, OnboardingRunId, TemplateStepKey, DisplayName, SequenceNumber,
  Status (NotStarted | Waiting | InProgress | Blocked | Completed | Skipped), OwnerRole
  (MortgageLaw | LenderAdmin | ICEEncompass | MLInternal), DueDate?, BlockerReason?,
  Notes?, StartedUtc?, CompletedUtc?. Owns events.
- **WorkflowStepEvent** — append-only audit: Id, WorkflowStepId, ActorType, EventType
  (StatusChanged | NoteAdded | OwnerChanged), PayloadJson, OccurredUtc.
- **WorkflowTemplate** — Id, Version, EnvironmentType, Name, DefinitionJson (the canonical
  step list), IsActive, CreatedUtc.

Keys are client-assigned `Guid`s (no store generation). **No rowversion / concurrency
token** — single user.

## Workflow engine (the testable core)

- `StartRun(lender, env, template)` — seeds steps from the template, sets step 1 to
  InProgress, run to InProgress.
- `AdvanceStep(run, stepId, newStatus, note?, blockerReason?)` — validates the transition;
  completing requires all predecessor steps Completed/Skipped; on success auto-advances the
  next step to **InProgress** (if owner = MortgageLaw) or **Waiting** (otherwise), recomputes
  run status, and appends a `WorkflowStepEvent`.
- Run status recompute: Completed if all steps Completed/Skipped; Blocked if any step
  Blocked; else InProgress.
- `PromoteToProduction(uatRun)` — only when the UAT run is Completed; creates a linked
  Production run (ParentRunId set) from the Production template; lender → LiveUAT.

**Allowed step transitions:** NotStarted→{Waiting,InProgress,Skipped};
Waiting→{InProgress,Blocked,Completed,Skipped}; InProgress→{Waiting,Blocked,Completed,
Skipped}; Blocked→{InProgress,Waiting,Completed}. Blocked requires a reason.

### Canonical templates (seeded)

UAT v1 (owner): 1 request_credentials (ML) · 2 await_credentials (Lender) ·
3 store_credentials (ML) · 4 send_persona_instructions (ML) · 5 await_persona_creation
(Lender) · 6 await_test_loan (Lender) · 7 pull_test_loan (ML) · 8 return_documents (ML) ·
9 build_custom_form (ML) · 10 deliver_form_package (ML) · 11 await_form_install (Lender) ·
12 await_loan_through_form (Lender) · 13 verify_ml5_receipt (ML) · 14 signoff (ML).

Production v1 = UAT with `transition_from_uat` (ML) prepended as step 1,
`build_custom_form` replaced by `import_form_into_prod` (ML), and the separate
`deliver_form_package` step dropped (the form already exists); 14 steps total.

## Pages

- **Index (dashboard)** — table of active runs: lender, environment, current step, owner
  role, days in current step, blocker indicator. Sorted by aging/owner. Row → lender detail.
- **Lenders/Create** — one form: name, slug, primary contact (name + email), and a "start
  UAT now" toggle.
- **Lenders/Detail (status page)** — header (lender, status, primary contact); environment
  tabs (UAT / Production); a "next action" card (first non-completed step + its owner); the
  14-step timeline with per-step Mark complete / Mark blocked (+reason) / add note / reassign
  owner; contacts list; "Begin Production" action on a completed UAT run.

Server-rendered post-backs. No realtime — manual refresh (page reload).

## Explicitly out of v1 (later increments, in rough order)

1. Email-draft generation (templated next-step emails).
2. Encompass / ML5 / eFolder integration probes (token acquire, loan pull, doc push, ML5
   receipt) — auto-advancing the four "probable" steps.
3. Login + roles (Admin / Engineer / Viewer).
4. Real-time dashboard updates, artifact uploads, template admin UI, SLA/aging digests.

## Retained principle (not built yet)

The tracker writes only to its own SQLite DB. Firm-owned systems (ML5, eFolder, SSO) are
read-only when integrations arrive. No integration interfaces are built until there is a
probe that needs one.

## Testing

- xUnit unit tests on `WorkflowEngine`: transition table, predecessor-ordering guard,
  auto-advance by owner, run-status recompute, promote-to-production.
- One page-level happy-path test: create lender → start UAT → walk all 14 steps to
  Completed → Begin Production creates a linked run.

## Non-goals / decisions

- No clean-architecture layering, no separate Contracts/DTO project, no MediatR, no
  repository/UoW.
- No optimistic-concurrency tokens.
- No Docker, no SQL Server — SQLite file, migrations applied on startup.
- No git workflow assumptions; this folder is not yet a git repo.
