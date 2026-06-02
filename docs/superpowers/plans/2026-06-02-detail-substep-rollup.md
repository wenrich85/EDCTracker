# Detail Page Sub-Step Rollup (v0.6) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add a 5th "Sub-steps" column to the lender Detail page's steps table, rendering an HTML5 `<progress>` bar plus a `done / total` text for each step that has at least one sub-step. Empty cell otherwise.

**Architecture:** Pure additive against v0.5-substeps-and-attachments. One additional EF aggregate query in `DetailModel.OnGetAsync`, one new private dictionary + accessor on `DetailModel`, and two surgical edits to `Detail.cshtml` (header + per-row cell). Zero new entities, services, NuGet deps, migrations, or tests.

**Tech Stack:** .NET 9, ASP.NET Core Razor Pages, EF Core 9 + SQLite, Pico.css (default `<progress>` styling).

Spec: `docs/superpowers/specs/2026-06-02-detail-substep-rollup-design.md`.

Branch is `master` (consistent with v0.1–v0.5). Targeted `git add` for every commit — `.claude/`, `run.*.log`, `data/` runtime contents, and the SQLite DB stay untracked.

---

### Task 1: Detail page rollup (PageModel + view)

**Files:**
- Modify: `MortgageLaw.EdcTracker/Pages/Lenders/Detail.cshtml.cs`
- Modify: `MortgageLaw.EdcTracker/Pages/Lenders/Detail.cshtml`

Both files land in the same commit because the dictionary and the view that consumes it are tightly coupled — the view's `Model.SubStepRatioFor(...)` call won't resolve without the page-model field.

- [ ] **Step 1: Update `Detail.cshtml.cs` — add the record, field, accessor, and query**

In `MortgageLaw.EdcTracker/Pages/Lenders/Detail.cshtml.cs`:

**(a)** Add this nested record near the top of the `DetailModel` class (alongside the existing properties — before `OnGetAsync`):

```csharp
    public record SubStepRatio(int Done, int Total);
```

**(b)** Add the field and accessor next to the existing `EnvCreds` / `CredsFor` and `_draftsByRun` / `DraftsFor` block:

```csharp
    private IReadOnlyDictionary<Guid, SubStepRatio> _subStepRatiosByStep = new Dictionary<Guid, SubStepRatio>();
    public SubStepRatio? SubStepRatioFor(Guid stepId) =>
        _subStepRatiosByStep.TryGetValue(stepId, out var r) ? r : null;
```

**(c)** In `OnGetAsync`, insert the following block **after** the existing `EnvCreds = await _db.EncompassEnvironments.Where(...).ToListAsync();` line and **before** the final `return Page();`:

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

No `using` directive changes. `StepStatus` is already imported via the existing `using MortgageLaw.EdcTracker.Models;`.

- [ ] **Step 2: Update `Detail.cshtml` — add the column header**

Find the existing steps `<table>` header inside the env-loop `<article>`. It currently reads:

```html
<thead><tr><th>#</th><th>Step</th><th>Owner</th><th>Status</th></tr></thead>
```

Replace with:

```html
<thead><tr><th>#</th><th>Step</th><th>Owner</th><th>Status</th><th>Sub-steps</th></tr></thead>
```

- [ ] **Step 3: Update `Detail.cshtml` — add the rollup cell per row**

In the same table, find the existing step `<tr>` template. After v0.5 it reads:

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

Append a new `<td>` at the end of the row (after the Status cell, before the closing `</tr>`):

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

The full `<tr>` after this edit:

```html
<tr>
  <td>@s.SequenceNumber</td>
  <td>
    <a asp-page="Step" asp-route-id="@Model.Lender.Id" asp-route-stepId="@s.Id">@s.DisplayName</a>
    @(string.IsNullOrEmpty(s.Notes) ? "" : "📝")@(s.BlockerReason is null ? "" : $" 🚩 {s.BlockerReason}")
  </td>
  <td>@s.OwnerRole</td>
  <td>@s.Status</td>
  <td>
    @{ var ratio = Model.SubStepRatioFor(s.Id); }
    @if (ratio is not null)
    {
      <progress value="@ratio.Done" max="@ratio.Total"></progress>
      <small>@ratio.Done / @ratio.Total</small>
    }
  </td>
</tr>
```

- [ ] **Step 4: Build + run tests**

Run from `C:\Users\Wendell.Richards\Documents\Claude\Projects\EDC Integration`: `dotnet build`
Expected: succeeds. The pre-existing CS0618 warning on `HandlebarsTemplateRenderer.UnresolvedBindingFormatter` (carried since v0.2 T4) is still present — that's expected, not introduced by this task.

Run: `dotnet test`
Expected: **80/80 passing** (no regressions; no new tests in this task).

- [ ] **Step 5: Commit**

```bash
git add MortgageLaw.EdcTracker/Pages/Lenders/Detail.cshtml MortgageLaw.EdcTracker/Pages/Lenders/Detail.cshtml.cs
git commit -m "feat: Detail page sub-step rollup column with HTML5 progress bar"
```

---

### Task 2: README + v0.6 tag

**Files:**
- Modify: `README.md`

The manual smoke step is interactive (browser). Skip in subagent execution; the user will run it manually. Complete Steps 2-5 only.

- [ ] **Step 1 (MANUAL — SKIP IN SUBAGENT EXECUTION):** Manual smoke test. Start the app, open a lender that has sub-steps on at least one step, verify the new column shows a bar + `done / total` text. Open a lender with zero sub-steps anywhere, verify the column is present but every cell is empty.

- [ ] **Step 2: Append a "Detail page rollup" section to `README.md`**

After the existing "Sub-steps and attachments (v0.5)" section, add:

```markdown
## Detail page sub-step rollup (v0.6)

The lender Detail page's steps table now shows sub-step completion progress at a glance.

- A new "Sub-steps" column renders an HTML5 `<progress>` bar plus `done / total` text whenever a step has at least one sub-step.
- "Done" counts steps in `Completed` or `Skipped` status — matching the v0.5 parent-completion guard.
- Steps with zero sub-steps show an empty cell.
```

- [ ] **Step 3: Final build + test pass**

Run: `dotnet build`
Expected: succeeds.

Run: `dotnet test`
Expected: 80/80 passing.

- [ ] **Step 4: Commit + tag**

The commit subject is plain ASCII — no em-dash trap. Standard `git commit -m` works:

```bash
git add README.md
git commit -m "docs: README v0.6 detail page sub-step rollup section"
git tag v0.6-detail-rollup
```

- [ ] **Step 5: Verify the tag**

Run: `git tag -l v0.6-detail-rollup; git show v0.6-detail-rollup --no-patch --format="%H %s"`
Expected: outputs `v0.6-detail-rollup` and the most recent commit's SHA + subject (`docs: README v0.6 detail page sub-step rollup section`).

---

## Self-review notes

- **Spec coverage:** every spec section maps to a task:
  - §3 (DetailModel additions: record, field, accessor, query) → Task 1 Step 1.
  - §4.1 (table header change) → Task 1 Step 2.
  - §4.2 (new `<td>` per row) → Task 1 Step 3.
  - §5 (error handling) → woven through (no new error paths; nothing to do).
  - §6 (testing posture: no new tests, 80/80 stays) → Task 1 Step 4, Task 2 Step 3.
  - §7 (deferrals) → none of those features appear in any task — correctly absent.
  - §8 (migration / deployment): no migration, no NuGet, no appsettings — confirmed by file list.
- **Test count:** stays at 80 throughout. No new tests.
- **Placeholder scan:** zero TBD / TODO. Every code change has the exact diff or full replacement shown.
- **Type consistency:**
  - `SubStepRatio(int Done, int Total)` is consistent across Task 1 Step 1(a) (definition) and Step 3 (consumption via `Model.SubStepRatioFor(...)`).
  - `Model.SubStepRatioFor(Guid stepId)` returns `SubStepRatio?` (nullable record); the view's `if (ratio is not null)` guard matches.
  - `_subStepRatiosByStep` is typed `IReadOnlyDictionary<Guid, SubStepRatio>` consistently in declaration and assignment.
  - `StepStatus.Completed` and `StepStatus.Skipped` are the existing enum values from v0.1's `Models/Enums.cs` — no new types.
- **Cadence:** 2 tasks + 1 tag = 3 atomic commits. Same shape as v0.4 (3 tasks).
- **Tag name:** `v0.6-detail-rollup` (consistent with `v0.1-spine`, `v0.2-emails`, `v0.3-token-probe`, `v0.4-step-page`, `v0.5-substeps-and-attachments`).
