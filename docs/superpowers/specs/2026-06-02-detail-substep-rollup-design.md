# Detail Page Sub-Step Rollup (v0.6) — Design

**Status:** approved 2026-06-02 (pending file-level review)
**Builds on:** v0.5-substeps-and-attachments (`docs/superpowers/specs/2026-06-02-substeps-and-attachments-design.md`, tag `v0.5-substeps-and-attachments`).
**Architectural posture:** UI-only addition. One additional EF query in `DetailModel.OnGetAsync`, one new column in the Detail page's steps table. Zero new entities, services, NuGet deps, migrations, or tests.

---

## 1. Goal and scope

Show sub-step completion progress at-a-glance on the lender Detail page. The steps table currently shows `#`, `Step`, `Owner`, `Status` with 📝/🚩 indicators next to the step name. Add a 5th column "Sub-steps" rendering a `<progress>` bar plus a `done / total` text whenever a step has at least one sub-step. Empty cell when the step has no sub-steps.

This pays back the v0.5 sub-step feature — once an operator starts adding sub-steps to drive a step's checklist, the parent Detail view should reflect that progress without forcing a click into the Step page.

**In scope for v0.6.**
- One additional EF query in `DetailModel.OnGetAsync`: server-side `GroupBy` aggregate over `_db.SubSteps`, filtered to this lender's step IDs, projecting `(StepId, DoneCount, TotalCount)`. One round-trip.
- New private dictionary `_subStepRatiosByStep` on `DetailModel`. Accessor method `SubStepRatioFor(Guid stepId)` returning `SubStepRatio?`.
- New record `SubStepRatio(int Done, int Total)` nested in `DetailModel`.
- New 5th column "Sub-steps" in the steps `<table>`'s `<thead>`.
- New `<td>` per step row rendering `<progress value=done max=total>` plus a `<small>done / total</small>` text when the ratio is non-null.

**Out of scope for v0.6 (explicitly deferred).**
- Sub-step templates / seeded checklists per main step key (v0.7 — separate brainstorm + spec + plan + execute cycle already agreed on).
- Aggregating sub-step state into a parent step badge (e.g. 🟡 partial vs 🟢 all done) — emoji noise not worth the complexity.
- Click-through from the progress cell. The step name link in the existing column already navigates to the Step page.
- Filtering / sorting the Detail steps table by sub-step progress.
- Rollup on the Dashboard (`/`) — would need a separate per-run summary, out of scope.
- Humanized audit log on the Step page (still deferred from v0.5; the original v0.6 candidate ahead of this slice).
- Adding `WorkflowStep.SubSteps` as an EF navigation property (explicitly rejected — would reverse a v0.5 design decision).

---

## 2. Architecture

**Files modified (2):**
- `MortgageLaw.EdcTracker/Pages/Lenders/Detail.cshtml.cs`
- `MortgageLaw.EdcTracker/Pages/Lenders/Detail.cshtml`

**Files unchanged:** all entities, services, migrations, `Program.cs`, `appsettings.json`, every other page, every test file. Suite stays at 80/80.

**Data flow:** Detail page GET → `OnGetAsync` runs the existing lender/runs/drafts/credentials loads, then runs ONE additional aggregate query against `_db.SubSteps`, materializes the result into a dictionary keyed by parent step id, returns `Page()`. The view loops through each env's steps as today and renders the new 5th cell using the dictionary lookup.

**Performance characteristics:**
- One additional DB round-trip per Detail page load. Server-side `GROUP BY` aggregates; no N+1.
- Result set size is bounded by the number of *distinct parent step IDs that have at least one sub-step* — at most 14 (UAT) + 14 (Production) = 28 rows per lender. Trivial.
- The accessor `SubStepRatioFor(Guid stepId)` is an O(1) dictionary lookup per render row.

---

## 3. DetailModel additions

Three additions to `MortgageLaw.EdcTracker/Pages/Lenders/Detail.cshtml.cs`.

### 3.1 Nested record

```csharp
public record SubStepRatio(int Done, int Total);
```

Placed near the existing `EnvCreds` / `CredsFor(EnvironmentType)` shape so related read-only projections sit together.

### 3.2 Field and accessor

```csharp
private IReadOnlyDictionary<Guid, SubStepRatio> _subStepRatiosByStep = new Dictionary<Guid, SubStepRatio>();

public SubStepRatio? SubStepRatioFor(Guid stepId) =>
    _subStepRatiosByStep.TryGetValue(stepId, out var r) ? r : null;
```

Same shape as the existing `_draftsByRun` / `DraftsFor` and `_attachmentsByOwner` / `AttachmentsFor` patterns established in v0.4 / v0.5.

### 3.3 Query in OnGetAsync

Inserted **after** the existing `EnvCreds = await ...` load and **before** the final `return Page();`:

```csharp
var stepIds = Runs.SelectMany(r => r.Steps).Select(s => s.Id).ToList();
var ratios = await _db.SubSteps
    .Where(s => stepIds.Contains(s.WorkflowStepId))
    .GroupBy(s => s.WorkflowStepId)
    .Select(g => new
    {
        StepId = g.Key,
        Done = g.Count(s => s.Status == StepStatus.Completed || s.Status == StepStatus.Skipped),
        Total = g.Count(),
    })
    .ToListAsync();
_subStepRatiosByStep = ratios.ToDictionary(r => r.StepId, r => new SubStepRatio(r.Done, r.Total));
```

**Notes:**
- `stepIds` is built from the already-loaded `Runs` (no extra DB round-trip to enumerate steps).
- `Where(s => stepIds.Contains(...))` translates to a SQL `IN (...)` parameter list (bounded at 28).
- The `GroupBy → Select` translates to a single SQL aggregate with `COUNT(CASE WHEN ...)` for `Done`.
- "Done" = `Completed` OR `Skipped`. Matches the v0.5 parent-completion guard semantics exactly (a parent step can complete when every sub-step is Completed or Skipped).
- Result rows only exist for steps with ≥1 sub-step. Steps with zero sub-steps don't appear in `_subStepRatiosByStep` and the accessor returns `null` for them.

---

## 4. Detail.cshtml changes

Two surgical edits, both inside the existing env-loop's steps `<table>`.

### 4.1 Table header

Change the existing `<thead>`:
```diff
- <thead><tr><th>#</th><th>Step</th><th>Owner</th><th>Status</th></tr></thead>
+ <thead><tr><th>#</th><th>Step</th><th>Owner</th><th>Status</th><th>Sub-steps</th></tr></thead>
```

### 4.2 Step row

Append a new `<td>` at the end of each existing step row:

```html
<td>
  @{ var ratio = Model.SubStepRatioFor(s.Id); }
  @if (ratio is not null)
  {
    <progress value="@ratio.Done" max="@ratio.Total"></progress>
    <small>@ratio.Done / @ratio.Total</small>
  }
</td>
```

**Rendering details:**
- `<progress value="2" max="3">` is HTML5; Pico.css styles it by default (slim horizontal bar that fills as `value/max`).
- The small text `2 / 3` keeps the value readable even when the bar is short — and acts as a screen-reader-friendly fallback.
- Empty cell when `ratio is null` (step has zero sub-steps). Keeps the row visually clean.
- A step with a single sub-step that's Done renders a full bar + `1 / 1`.
- A step with all sub-steps Done shows a full bar — the visual proxy for "parent step can now be completed."

The existing 📝 / 🚩 indicators inside the `Step` column are unchanged. They reflect the parent step's `Notes` / `BlockerReason` only (sub-step notes/blockers are not aggregated into them, which is consistent with how 📝 / 🚩 worked before this slice).

---

## 5. Error handling

No new error paths. The new query is read-only and bounded; if `_db.SubSteps` is empty (no lender has any sub-steps yet), `ratios` is empty and every cell renders empty. If the DB is unreachable, the existing `OnGetAsync` would already fail before reaching this code; the new query inherits that posture.

No `WorkflowException` paths to surface. No `TempData["Error"]` involvement. No new defensive checks.

---

## 6. Testing

**No new tests.** Consistent with the v0.4 / v0.5 posture for UI-only changes:
- The aggregate query is straightforward EF; correctness is observable in the rendered page.
- "Done = Completed OR Skipped" is already locked in by `SubStepBlocksParentTests.cs` (v0.5 T5) at the service layer.
- A test would need to spin up `DetailModel` against an in-memory or SQLite-file DbContext, manually seed sub-steps, and assert `SubStepRatioFor` returns the right tuple — meaningful coverage but disproportionate effort for a one-query rollup.

Suite stays at **80/80**.

**Implementer manual smoke at T-last:** start the app, open a lender that has sub-steps on at least one step, verify the new column appears with a bar and `done / total` text. Open a lender with no sub-steps anywhere, verify the column appears but every cell is empty.

---

## 7. Out-of-scope: explicit deferrals

| Deferred | Reason |
|---|---|
| Sub-step templates / seeded checklists | v0.7 will brainstorm storage location, seeding trigger, interaction with ad-hoc adds. |
| Aggregated emoji indicator (🟡 partial / 🟢 all done) | Adds visual noise; `<progress>` plus text already conveys the same info. |
| Click-through on the rollup cell | Step name in the existing column already navigates. |
| Sort / filter Detail steps by sub-step progress | YAGNI; small step list. |
| Dashboard (`/`) per-run rollup | Out of scope; would need separate per-run summary projection. |
| Humanized audit log rendering | Original v0.6 candidate; deferred again, still on the v0.7+ list. |
| `WorkflowStep.SubSteps` navigation property | Explicitly rejected — would reverse v0.5 §3.2 design decision. |
| Persist sub-step ratio history | YAGNI. Current state is always derivable from the live `SubSteps` table. |

---

## 8. Migration / deployment notes

- No NuGet dependencies added.
- No EF migration (no schema change).
- No `appsettings.json` changes.
- No DI graph changes.
- No new pages, no new services, no new entities.
- Tag at end: `v0.6-detail-rollup`.

---

## 9. Self-review

- **Placeholder scan:** zero TBD / TODO. Every code-block sketch shows literal code that compiles against v0.5's existing types (`WorkflowSubStep`, `StepStatus`).
- **Internal consistency:** "Done = Completed or Skipped" stated identically in §1 (scope), §3.3 (query notes), and §6 (test rationale). The dictionary type `IReadOnlyDictionary<Guid, SubStepRatio>` is consistent across §3.2 (field declaration), §3.3 (assignment), and §4.2 (accessor consumption).
- **Scope:** the smallest slice we've done. Modifies exactly 2 files, adds ~20 lines of code, ~5 lines of view changes. Smaller than v0.4's 3-task slice.
- **Ambiguity:** the one possible ambiguity — whether a step with zero sub-steps should render `0 / 0` or empty — is resolved explicitly in §4.2 (empty cell, gated by `ratio is not null`).
