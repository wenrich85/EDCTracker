# Per-Step Page (v0.4) — Design

**Status:** approved 2026-06-01 (pending file-level review)
**Builds on:** v0.3-token-probe (`docs/superpowers/specs/2026-06-01-encompass-token-probe-design.md`, tag `v0.3-token-probe`).
**Architectural posture:** extend v0.1-spine in place. No new entities, no new services, no new NuGet dependencies, no migrations. Pure UI surface change: one new Razor Page, three handlers relocate from `Detail` to `Step`, the Detail page's steps table simplifies.

---

## 1. Goal and scope

Give every workflow step its own page so the operator can see full context (audit log, all emails generated for that step, blocker, full notes) and act (Complete / Block / Note / Reassign / Generate email) without working through a single dense table on Detail.

**In scope for v0.4.**
- New `/Lenders/Step?id={lenderId}&stepId={stepId}` page.
- 5 action forms on the Step page: Complete, Block (with blocker reason), Note (with note text), Reassign (with `OwnerRole` select), Generate email (with template select).
- Read sections on the Step page: Step details (template key, started/completed timestamps, blocker, notes), Emails for this step, Audit log (all `WorkflowStepEvent`s newest-first).
- Detail page's steps table simplifies: drop the Actions column, wrap step name in a link to the Step page. 📝 / 🚩 emoji indicators stay.
- Three POST handlers move from `Detail.cshtml.cs` to `Step.cshtml.cs`: `OnPostAdvanceAsync` (Complete/Block), `OnPostNoteAsync`, `OnPostGenerateEmailAsync`.
- One new handler on the Step page: `OnPostReassignAsync` exposing `WorkflowService.ReassignAsync` (service method has existed since v0.1, no UI ever called it).

**Out of scope for v0.4 (explicitly deferred).**
- Humanized audit log rendering (e.g., "Status: NotStarted → InProgress" instead of raw JSON). v0.5 candidate.
- Step page `WebApplicationFactory` smoke test. No new tests in this slice — handlers are thin wrappers over already-tested services.
- New step actions beyond the 5 listed (e.g., "Re-open completed step", "Skip step", "Run probe"). Out of v0.4.
- Real-time updates / SSE.
- Authentication / role-based visibility of buttons.
- Artifact upload/download on the step page.
- Restoring deleted notes or undo of completed steps.

---

## 2. Architecture

```
MortgageLaw.EdcTracker/Pages/Lenders/
├── Step.cshtml                   NEW: full step view + 5 action forms
├── Step.cshtml.cs                NEW: PageModel with 5 handlers + 1 GET
├── Detail.cshtml                 MODIFIED: step name linkified;
│                                            Actions column REMOVED
└── Detail.cshtml.cs              MODIFIED: 3 handlers removed
                                            (OnPostAdvanceAsync,
                                             OnPostNoteAsync,
                                             OnPostGenerateEmailAsync);
                                            EmailService dependency removed;
                                            TemplatesFor projection removed
```

**Routing:** `/Lenders/Step?id={lenderId}&stepId={stepId}`. Matches v0.2 `EmailDraft?id=&lenderId=` and v0.3 `Credentials?id=&env=` conventions.

**Data flow (happy path):**

1. User on Detail page clicks the linked step name → GET `/Lenders/Step?id={lenderId}&stepId={stepId}`.
2. `StepModel.OnGetAsync` loads `Lender`, `Step` (with `Events`), parent `Run`, `Drafts` (filtered by `WorkflowStepId == stepId`), `Templates` (env-filtered for the run).
3. Page renders: header (#, name, status), action forms (if step open), reassign form (always), step details, emails-for-step list, audit log.
4. User clicks **Mark complete** → POST `?handler=Advance` with hidden `status=Completed` → `_wf.AdvanceStepAsync(stepId, Completed, null, null)` → on success, redirect to Step (refreshed view shows step Completed, audit log gains the StatusChanged event); on `WorkflowException`, `TempData["Error"]` set and redirect to Step.
5. Block / Note / Reassign follow the same shape — same `RunSvc` helper that wraps try/catch and redirects.
6. **Generate email** is the only handler that redirects elsewhere on success: `_email.GenerateDraftAsync(...)` → success returns `RedirectToPage("EmailDraft", new { id = draft.Id, lenderId = id })`; on `WorkflowException`, redirect back to Step with error.

**Defensive cross-lender check:** `OnGetAsync` verifies the loaded step's `OnboardingRunId.LenderClientId` equals the route `id` parameter. If not, returns `NotFound()`. Protects against deep-link URLs that paste a stepId from one lender into another lender's URL.

**Zero new dependencies.** No NuGet adds, no DB migration, no service additions, no DI changes.

---

## 3. PageModel

```csharp
namespace MortgageLaw.EdcTracker.Pages.Lenders;

public class StepModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly WorkflowService _wf;
    private readonly EmailService _email;

    public StepModel(AppDbContext db, WorkflowService wf, EmailService email)
    {
        _db = db; _wf = wf; _email = email;
    }

    public LenderClient Lender { get; private set; } = null!;
    public OnboardingRun Run { get; private set; } = null!;
    public WorkflowStep Step { get; private set; } = null!;
    public IReadOnlyList<WorkflowStepEvent> Events { get; private set; } = Array.Empty<WorkflowStepEvent>();
    public IReadOnlyList<EmailDraft> Drafts { get; private set; } = Array.Empty<EmailDraft>();
    public IReadOnlyList<TemplateDescriptor> Templates { get; private set; } = Array.Empty<TemplateDescriptor>();

    public async Task<IActionResult> OnGetAsync(Guid id, Guid stepId);
    public Task<IActionResult> OnPostAdvanceAsync(Guid id, Guid stepId, StepStatus status, string? note, string? blocker);
    public Task<IActionResult> OnPostNoteAsync(Guid id, Guid stepId, string note);
    public Task<IActionResult> OnPostReassignAsync(Guid id, Guid stepId, OwnerRole owner);
    public async Task<IActionResult> OnPostGenerateEmailAsync(Guid id, Guid stepId, Guid runId, string templateKey);

    private async Task<IActionResult> RunSvc(Guid id, Guid stepId, Func<Task> action)
    {
        try { await action(); }
        catch (WorkflowException ex) { TempData["Error"] = ex.Message; }
        return RedirectToPage("Step", new { id, stepId });
    }
}
```

**`OnGetAsync` order of operations:**
1. Load `Lender` via `FindAsync(id)` → 404 if missing.
2. Load `Step` via `Steps.Include(s => s.Events).FirstOrDefaultAsync(s => s.Id == stepId)` → 404 if missing.
3. Load `Run` via `Runs.FirstOrDefaultAsync(r => r.Id == step.OnboardingRunId)` → 404 if missing.
4. Verify `Run.LenderClientId == id` → 404 if mismatch (defensive cross-lender guard).
5. Build `Events` from `step.Events` ordered descending by `OccurredUtc`.
6. Load `Drafts` via `EmailDrafts.Where(d => d.WorkflowStepId == stepId).OrderByDescending(d => d.CreatedUtc).ToListAsync()`.
7. Load `Templates` via `_email.TemplatesForRun(run)` (env-filtered).
8. Return `Page()`.

**`OnPostAdvanceAsync`** handles both Complete and Block: the form's hidden `status` field carries `Completed` or `Blocked`, and `blocker` is required for the Blocked branch (enforced by domain via `WorkflowStep.TransitionTo` — `WorkflowException("A blocker reason is required.")`). Same dispatch pattern as Detail's prior implementation.

**`OnPostNoteAsync`** wraps `_wf.AddNoteAsync(stepId, note)`. Domain validates `note` non-empty.

**`OnPostReassignAsync`** wraps `_wf.ReassignAsync(stepId, owner)`. `OwnerRole` enum binds via standard model binder.

**`OnPostGenerateEmailAsync`** is the only handler that *doesn't* go through `RunSvc`: on success it returns `RedirectToPage("EmailDraft", new { id = draft.Id, lenderId = id })` to navigate to the draft composer. On `WorkflowException`, it sets `TempData["Error"]` and redirects back to Step.

**`RunSvc` naming:** named `RunSvc` rather than `Run` (the existing Detail page's helper) because `StepModel` has a public property `Run` of type `OnboardingRun` — using the same name as the helper would shadow.

---

## 4. View

The view has five `<article>` sections in order:

1. **Header** — `<hgroup>` with the step `#`+name and a one-line context bar (`{Lender.Name} · {Run.EnvironmentType} · Owner {Step.OwnerRole} · Status {Step.Status}`).
2. **Step details** — template key, started/completed timestamps, blocker (rendered as `<article class="contrast">` when present), notes (rendered in `<details open><pre>` to preserve newlines and the `\n---\n` separators that `AppendNote` writes between entries).
3. **Actions block** — conditional `@if (Step.Status is not Completed and not Skipped)`. Inside: Mark complete button, Block `<details>`, Note `<details>`, Generate email `<details>`. Mirrors v0.2 Detail's step action UI.
4. **Reassign block** — always shown (regardless of step status). `<select>` listing `Enum.GetValues<OwnerRole>()` with the current owner pre-selected via `selected="@(role == Step.OwnerRole)"`.
5. **Emails for this step** — list of `Drafts` (clickable subject link to EmailDraft composer), status + ApprovedUtc (if Approved), template key, created timestamp. Empty state: `<small>No drafts generated for this step.</small>`.
6. **Audit log** — `Events` newest-first. Each event line: `OccurredUtc · ActorType · EventType · {raw PayloadJson in <code>}`. Empty state: `<small>No events yet.</small>`. Raw JSON, no humanization (deferred to v0.5).

Pico.css `<details>`/`<summary role="button" class="secondary outline">` pattern for the Block / Note / Email action forms (same as Detail's prior pattern, same as v0.3 Credentials).

`TempData["Error"]` banner renders at the top, between header and the first content `<article>`, using `<article class="contrast">@err</article>`.

Back-link to Detail at the very top: `<a asp-page="Detail" asp-route-id="@Model.Lender.Id">← Back to lender</a>`.

---

## 5. Detail page changes

**Two surgical edits.**

### 5.1 `Detail.cshtml.cs` (handler removal)

Three handlers move out:

- `OnPostAdvanceAsync(Guid id, Guid stepId, StepStatus status, string? note, string? blocker)` — removed (moved to Step).
- `OnPostNoteAsync(Guid id, Guid stepId, string note)` — removed (moved to Step).
- `OnPostGenerateEmailAsync(Guid id, Guid runId, Guid stepId, string templateKey)` — removed (moved to Step).

Service dependency cleanup:

- `EmailService _email` field, constructor parameter, and assignment are removed. Detail no longer calls any `EmailService` method directly. (The Recent emails card per run continues to load drafts via `AppDbContext` — no EmailService call needed for read.)
- `public IReadOnlyList<TemplateDescriptor> TemplatesFor(OnboardingRun run)` projection method is removed (its only caller was the Detail Email dropdown, which moves to Step).

**Constructor becomes:**
```csharp
public DetailModel(AppDbContext db, WorkflowService svc)
{
    _db = db; _svc = svc;
}
```

**What stays on `Detail.cshtml.cs`:**
- `OnPostStartAsync(Guid id, EnvironmentType env)` — run-level.
- `OnPostPromoteAsync(Guid id, Guid runId)` — run-level.
- Private `Run(Guid id, Func<Task> action)` helper — used by Start/Promote.
- `LenderClient Lender`, `List<OnboardingRun> Runs` properties, `_draftsByRun` field, `DraftsFor(run)` accessor, `EnvCreds` property, `CredsFor(env)` accessor.
- `OnGetAsync` body — unchanged.

### 5.2 `Detail.cshtml` (steps table simplification)

In each env-loop `<article>`, inside the steps `<table>`:

- Remove the `<th>Actions</th>` column header.
- Remove the action `<td>` containing the four `<details>` blocks (Complete / Block / Note / Email).
- Wrap the step's `DisplayName` in a link: `<a asp-page="Step" asp-route-id="@Model.Lender.Id" asp-route-stepId="@s.Id">@s.DisplayName</a>`.
- Keep the 📝 / 🚩 indicators outside the link, immediately after the step name.

**New `<tr>` content:**
```html
<tr>
  <td>@s.SequenceNumber</td>
  <td>
    <a asp-page="Step" asp-route-id="@Model.Lender.Id" asp-route-stepId="@s.Id">@s.DisplayName</a>
    @(string.IsNullOrEmpty(s.Notes) ? "" : "📝")@(s.BlockerReason is null ? "" : $" 🚩 {s.BlockerReason}")
  </td>
  <td>@s.OwnerRole</td>
  <td>@s.Status</td>
</tr>
```

**New `<thead>`:**
```html
<thead><tr><th>#</th><th>Step</th><th>Owner</th><th>Status</th></tr></thead>
```

The "Next action:" hint line above the table (showing current step's owner + name) stays. The Promote button block below the table stays. The Recent emails card stays. The per-env credentials block (v0.3) stays.

---

## 6. Error handling

| Where | Failure | Surface |
|---|---|---|
| `OnGetAsync` | Lender or step not found, or step belongs to a run for a different lender | `NotFound()` (404) |
| `OnPostAdvanceAsync` Complete path | Predecessors not closed, or invalid status transition | `WorkflowException` from `OnboardingRun.AdvanceStep` → `TempData["Error"]` → redirect to Step |
| `OnPostAdvanceAsync` Block path | Empty `blocker` text | `WorkflowException("A blocker reason is required.")` from `WorkflowStep.TransitionTo` → same |
| `OnPostNoteAsync` | Empty note | `WorkflowException` from domain → same |
| `OnPostReassignAsync` | None expected (OwnerRole is a closed enum) | DB exception bubbles |
| `OnPostGenerateEmailAsync` | Template not in env, no primary contact, missing placeholder, etc. | `WorkflowException` from `EmailService.GenerateDraftAsync` → `TempData["Error"]` → redirect to Step (NOT EmailDraft) |
| Anywhere | DB / framework exception | Bubbles to 500, consistent with v0.1-spine |

**Concurrency:** no rowversion / If-Match. Two tabs editing the same step are last-write-wins. Acceptable for single-user deployment.

**Cross-lender safety:** the defensive 404 in `OnGetAsync` prevents a user from operating on a step belonging to a different lender by manipulating URL parameters. Not a security measure (no auth), just a UX guard against malformed deep links.

---

## 7. Testing

**No new test files.**

- The Step page handlers are thin wrappers over `WorkflowService.AdvanceStepAsync`, `AddNoteAsync`, `ReassignAsync`, and `EmailService.GenerateDraftAsync` — all already covered by service-level integration tests (`HappyPathTests`, `EmailServiceTests`, `EncompassProbeServiceTests`).
- Removing the same handlers from `Detail.cshtml.cs` doesn't break tests — no existing test posts to those handlers.
- Suite stays at **47 passing tests**. No regressions expected.
- After implementation, an implementer smoke step (not in CI): start app, open a lender, click any step → page loads, action forms work end-to-end, audit log renders, emails-for-step list renders, back-link returns to Detail.

A `WebApplicationFactory` smoke test for the Step page is deferred. If the page misbehaves at runtime, we add one then. v0.2's `EmailDraftPageTests` is the pattern to copy if/when needed.

---

## 8. Out-of-scope: explicit deferrals

| Deferred | Reason |
|---|---|
| Humanized audit log (event-type-aware rendering) | v0.5 polish. Raw JSON works for v0.4 operators. |
| Step page page-level smoke test | Handlers are thin wrappers; service tests cover behavior. |
| New step actions (Skip, Re-open, Run probe) | YAGNI for this slice. The "Re-open" scenario specifically is rare and not in v1.1 design either. |
| Real-time updates (SSE) | Phase 4 of v1.1 plan. |
| Authentication / per-role action visibility | No auth in v0.1-spine; v0.5+ if multi-user lands. |
| Artifact upload/download | Out of scope; v0.5+ candidate. |
| Mass actions (e.g., reassign all MortgageLaw steps to a different role) | YAGNI. |
| Search / filter on the audit log | Not enough events per step to justify. |
| Edit/delete past notes | The `Notes` field is append-only by design (audit invariant). |

---

## 9. Migration / deployment notes

- No NuGet dependencies added.
- No EF migration. (No new entity, no new column.)
- No `appsettings.json` changes.
- No DI registration changes (Step page reuses existing `AppDbContext`/`WorkflowService`/`EmailService` registrations).
- The Detail page's `EmailService` injection is *removed* — that's the only DI graph change, and it's pure subtraction.
- Tag at end: `v0.4-step-page`.

---

## 10. Self-review

- **Placeholder scan:** zero TBD / TODO.
- **Internal consistency:** PageModel signatures (§3) match the view's form handler names (§4). Detail page removals (§5) reconcile with what gets moved to Step (§3) — same handler bodies, just relocated and with the redirect target changed from `Detail` to `Step`. The DI change (drop `EmailService` from Detail's constructor) is explicit in §5.1.
- **Scope:** sized as the user's stated "one step at a time" cadence — single page, no new types, no migration, no dependencies. Smaller than v0.3, smaller than v0.2.
- **Ambiguity:** the only ambiguity worth calling out is the Reassign block's "always shown" rule — explicitly stated in §4 (regardless of step status) so a future contributor doesn't add a guard.
