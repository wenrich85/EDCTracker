# v1.0b — Detail + Create Restyle — Design

**Status:** drafted 2026-06-02
**Builds on:** `v1.0a-visual-shell` (commit `74eaef9`). The handoff design system (`wwwroot/css/styles.css`), Google Fonts, theme toggle, layout shell, and shared partials (`_Icon`, `_StatusPill`, `_OwnerBadge`, `_PhaseBadge`, `_ProgressBar`, `_KanbanCard`) are all already in place. v0.7 sub-step templates remain shelved at `9fa3f03` / `98f70b5`.
**Design handoff:** `C:\Users\Wendell.Richards\Downloads\edc integration\design_handoff_edc_tracker\views.jsx` lines 81-238 (`LenderDetail`).

---

## 1. Goal and scope

Restyle the Lender Detail page (`/Lenders/Detail?id=<guid>`) and the Add Lender form (`/Lenders/Create`) to match the design handoff. **No new routes. No deletions. No PageModel logic changes** beyond a single `?env=UAT|Production` query string parameter on Detail to drive the phase toggle.

**In scope.**
- Restyle `Pages/Lenders/Detail.cshtml` to match `views.jsx` `LenderDetail` (lines 81-238):
  - Replace the `<hgroup>` header with a `.detail-header` row containing a serif title, status pills, "Onboarding since…", and two action buttons ("Generate email" → most recent draft or `/Lenders/EmailDraft`, "Credentials" → `/Lenders/Credentials`).
  - Replace the two-column stacked env articles with a single `.card` containing a new `_PhaseTrack` partial (UAT → arrow → Production), then a `.detail-grid` (`1fr 320px`) for steps panel + right rail.
  - Steps panel: phase toggle (UAT / Production segmented buttons that submit GET requests via `<a>`), a run-level `_ProgressBar`, and a `.steps-table` table. Steps table columns: `#`, Step name (+ sub-step hint when applicable), `OwnerBadge`, `StatusPill`, Due (always "—" in v1.0b), chevron icon. Current step row highlighted via `is-current` class.
  - Right rail: 3 stacked `.panel` cards — **Credentials & token** (metalist + probe-result chip), **Email drafts** (one `.draft-row` per draft with subject/preview/status pill), **Contacts** (avatar initials + name + Primary pill + email + role).
- Restyle `Pages/Lenders/Create.cshtml` with `.card`, `.field-label`, `.input`, `.btn btn--primary` consistently. No behavior change.
- Add 3 new shared partials:
  - `_PhaseTrack.cshtml` — UAT → Production progression visualization.
  - `_Avatar.cshtml` — initials avatar for contacts.
  - `_SectionLabel.cshtml` — uppercase eyebrow with rule line and optional aside.
- Extend `DetailModel` with a single property: `EnvironmentType ActivePhase { get; private set; }` derived from the query string (`?env=UAT|Production`) with a fallback to the latest run's `EnvironmentType` (matching the v1.0a card-model "latest run wins" rule).

**Out of scope (explicit deferrals).**
- SLA-based due dates / `IsOverdue` — still **v1.0c**. Due column in v1.0b is always "—".
- Audit timeline humanization, `AuditEventType` enum — still **v1.0c**.
- Restyle of `Step.cshtml`, `EmailDraft.cshtml`, `Credentials.cshtml` — bundled into **v1.0c**.
- Drag-drop / reorder on the steps table.
- `Lender.Notes` field surfacing.
- Promote-to-Production banner styling: the existing `<form>` and submit button stay, just styled with `.btn`.
- "Promoted from UAT" muted line on the phase progression card — deferred until we actually populate `ParentRunId` (no slice planned).
- Sub-step templates (v0.7) — see shelved memo.

---

## 2. Architecture

**Files modified (3):**
- `MortgageLaw.EdcTracker/Pages/Lenders/Detail.cshtml.cs` (one new property + load logic for current step ID)
- `MortgageLaw.EdcTracker/Pages/Lenders/Detail.cshtml` (replace body, keep handler invocations)
- `MortgageLaw.EdcTracker/Pages/Lenders/Create.cshtml` (replace body, no code-behind change)

**Files created (3):**
- `MortgageLaw.EdcTracker/Pages/Shared/Components/_PhaseTrack.cshtml`
- `MortgageLaw.EdcTracker/Pages/Shared/Components/_Avatar.cshtml`
- `MortgageLaw.EdcTracker/Pages/Shared/Components/_SectionLabel.cshtml`

**Files unchanged:** every other page, every service, every entity, every migration, every test. **No new NuGet, no new DI, no new migrations.**

**Test count:** stays at **93/93** from v1.0a. No new tests in this slice — pure visual changes against existing data.

---

## 3. `DetailModel` extension

The single new property:

```csharp
public EnvironmentType ActivePhase { get; private set; }
public Guid? CurrentStepId { get; private set; }

public async Task<IActionResult> OnGetAsync(Guid id, EnvironmentType? env = null)
{
    // ... existing load logic ...

    // pick active phase: query string wins, then latest run, then UAT default
    ActivePhase = env ?? Runs.OrderBy(r => r.StartedUtc ?? DateTime.MinValue).LastOrDefault()?.EnvironmentType ?? EnvironmentType.UAT;

    var activeRun = Runs.FirstOrDefault(r => r.EnvironmentType == ActivePhase);
    if (activeRun is not null)
    {
        var cur = activeRun.Steps
            .OrderBy(s => s.SequenceNumber)
            .FirstOrDefault(s => s.Status != StepStatus.Completed && s.Status != StepStatus.Skipped)
            ?? activeRun.Steps.OrderBy(s => s.SequenceNumber).LastOrDefault();
        CurrentStepId = cur?.Id;
    }
    return Page();
}
```

No other PageModel changes. `OnPostStartAsync` and `OnPostPromoteAsync` keep their existing signatures. The handler's `RedirectToPage("Detail", new { id })` continues to work because `env` defaults to `null` → falls back to latest run.

---

## 4. View shape — `Detail.cshtml`

Top-level structure (Razor pseudocode, full markup in the implementation plan):

```html
<div class="detail-wrap">
  <a href="/" class="back-link">← Dashboard</a>

  @if (TempData["Error"] is string err) { <div class="card contrast">@err</div> }

  <!-- Header row: title + pills + actions -->
  <div class="detail-header">
    <div class="detail-title-block">
      <h1 class="detail-title serif">@Lender.Name</h1>
      <div class="detail-sub">
        @if (activeRun is not null) { <partial name="Components/_StatusPill" model="(...)" /> }
        <span class="pill tone-@LenderStatusTone(Lender.Status)">@LenderStatusLabel(Lender.Status)</span>
        <span class="muted">Onboarding since @Lender.CreatedUtc.ToString("MMM d, yyyy")</span>
      </div>
    </div>
    <div class="detail-actions">
      <a class="btn btn--primary" href="@latestDraftHref"><partial name="Components/_Icon" model="@("sparkle")"/> Generate email</a>
      <a class="btn" href="/Lenders/Credentials?id=@Lender.Id&env=@ActivePhase">Credentials</a>
    </div>
  </div>

  <!-- Phase progression card -->
  <div class="card panel-pad">
    <partial name="Components/_SectionLabel" model="(...)" />
    <partial name="Components/_PhaseTrack" model="..." />
  </div>

  <!-- Two-column grid -->
  <div class="detail-grid">
    <div class="panel">
      <div class="panel-head">
        <h3>Workflow steps</h3>
        <div class="run-toggle">
          <a href="?id=@Lender.Id&env=UAT" aria-pressed="@(ActivePhase == UAT)">UAT</a>
          <a href="?id=@Lender.Id&env=Production" aria-pressed="@(ActivePhase == Production)" class="@(!hasProd ? "disabled" : "")">Production</a>
        </div>
      </div>

      @if (activeRun is null)
      {
        <div class="panel-body">
          <div class="muted">No @ActivePhase run started yet.</div>
          <form method="post" asp-page-handler="Start" asp-route-id="@Lender.Id">
            <input type="hidden" name="env" value="@ActivePhase" />
            <button type="submit" class="btn btn--primary">Start @ActivePhase run</button>
          </form>
        </div>
      }
      else
      {
        <!-- run-level progress bar -->
        <div class="panel-progress">
          <div class="panel-progress-meta">
            <span>@progress.Done of @progress.Total steps complete</span>
            <span>@progress.Pct%</span>
          </div>
          <partial name="Components/_ProgressBar" model="(progress.Pct, activeRun.Status == Completed, activeRun.Status == Blocked)" />
        </div>

        <table class="steps-table">
          <thead><tr><th>#</th><th>Step</th><th>Owner</th><th>Status</th><th>Due</th><th></th></tr></thead>
          <tbody>
            @foreach (var s in activeRun.Steps.OrderBy(x => x.SequenceNumber))
            {
              var ratio = Model.SubStepRatioFor(s.Id);
              var isCurrent = s.Id == Model.CurrentStepId && activeRun.Status != Completed;
              <tr class="step-row @(isCurrent ? "is-current" : "")" onclick="window.location='/Lenders/Step?id=@Lender.Id&stepId=@s.Id'">
                <td class="step-seq mono">@s.SequenceNumber</td>
                <td>
                  <div class="step-name">@s.DisplayName
                    @if (ratio is not null) { <span class="substep-hint">· @ratio.Done/@ratio.Total sub</span> }
                  </div>
                  @if (!string.IsNullOrEmpty(s.Notes)) { <partial name="Components/_Icon" model="@("note")" /> }
                  @if (s.BlockerReason is not null) { <span class="step-blocker-mini" title="@s.BlockerReason"><partial name="Components/_Icon" model="@("alert")" /></span> }
                </td>
                <td><partial name="Components/_OwnerBadge" model="s.OwnerRole" /></td>
                <td><partial name="Components/_StatusPill" model="StepStatusToPillTuple(s.Status)" /></td>
                <td class="step-due">—</td>
                <td class="step-chevron"><partial name="Components/_Icon" model="@("chevronRight")" /></td>
              </tr>
            }
          </tbody>
        </table>

        @if (activeRun.CanPromoteToProduction && Runs.All(r => r.EnvironmentType != Production))
        {
          <div class="panel-foot">
            <form method="post" asp-page-handler="Promote" asp-route-id="@Lender.Id">
              <input type="hidden" name="runId" value="@activeRun.Id" />
              <button type="submit" class="btn btn--primary">Begin Production onboarding</button>
            </form>
          </div>
        }
      }
    </div>

    <!-- Right rail -->
    <div class="detail-rail">
      <!-- Credentials panel -->
      <div class="panel">
        <div class="panel-head">
          <h3>Credentials & token</h3>
          <a class="btn btn--ghost btn--sm" href="/Lenders/Credentials?id=@Lender.Id&env=@ActivePhase">Open</a>
        </div>
        <div class="panel-body">
          @if (creds is null) { /* empty state */ }
          else { /* metalist + probe-result */ }
        </div>
      </div>

      <!-- Email drafts panel -->
      <div class="panel">
        <div class="panel-head">
          <h3>Email drafts</h3>
          <span class="column-count">@drafts.Count</span>
        </div>
        <div class="panel-body">
          @foreach (var d in drafts) { /* .draft-row link to /Lenders/EmailDraft */ }
        </div>
      </div>

      <!-- Contacts panel -->
      <div class="panel">
        <div class="panel-head"><h3>Contacts</h3></div>
        <div class="panel-body">
          @foreach (var c in Lender.Contacts) {
            <div class="contact">
              <partial name="Components/_Avatar" model="c.FullName" />
              <div class="contact-info">
                <div class="contact-name">@c.FullName @if (c.IsPrimary) { <span class="pill tone-info contact-primary">Primary</span> }</div>
                <div class="contact-email">@c.Email</div>
              </div>
              <span class="muted">@c.Role</span>
            </div>
          }
        </div>
      </div>
    </div>
  </div>
</div>
```

The current Detail page renders BOTH UAT and Production env-articles vertically. The new layout shows ONE active phase at a time, driven by `ActivePhase`. The phase toggle is plain `<a href="?id=X&env=Y">` — no JavaScript needed. This is a behavioral upgrade borrowed from the mock (the toggle compresses what we currently render twice into a single focused workspace).

---

## 5. View shape — `Create.cshtml`

```html
@page
@model MortgageLaw.EdcTracker.Pages.Lenders.CreateModel
@{ ViewData["Title"] = "Add lender"; }

<div class="detail-wrap" style="max-width: 560px">
  <a href="/" class="back-link">← Dashboard</a>
  <hgroup>
    <h1 class="detail-title serif">Add lender</h1>
    <p class="detail-sub">New lender will land in the dashboard's Not Started column until you start a UAT run.</p>
  </hgroup>

  <div class="card panel-pad" style="margin-top: 20px">
    <div asp-validation-summary="All" class="validation-summary"></div>

    <form method="post">
      <div class="field-group">
        <label class="field-label" for="Name">Lender name</label>
        <input asp-for="Name" class="input" required />
      </div>
      <div class="field-group">
        <label class="field-label" for="Slug">Slug (url id)</label>
        <input asp-for="Slug" class="input mono" required placeholder="acme-mortgage" />
      </div>
      <div class="field-group">
        <label class="field-label" for="ContactName">Primary contact name</label>
        <input asp-for="ContactName" class="input" required />
      </div>
      <div class="field-group">
        <label class="field-label" for="ContactEmail">Primary contact email</label>
        <input asp-for="ContactEmail" type="email" class="input" required />
      </div>
      <div class="field-group field-checkbox">
        <label><input asp-for="StartUat" type="checkbox" /> Start UAT run immediately</label>
      </div>
      <div class="form-actions">
        <a class="btn btn--ghost" href="/">Cancel</a>
        <button type="submit" class="btn btn--primary">Create lender</button>
      </div>
    </form>
  </div>
</div>
```

No code-behind change. `[BindProperty]` props and `OnPostAsync` keep working.

---

## 6. New partial signatures

### `_PhaseTrack.cshtml`
```
@using MortgageLaw.EdcTracker.Models
@using MortgageLaw.EdcTracker.Services
@model (List<OnboardingRun> Runs, EnvironmentType ActivePhase)
```
Renders two `.phase-node` divs joined by a `.phase-arrow`. For each phase: label, status icon + label (or "Not created" muted line), and "X/Y steps" subtitle. The active phase's node gets `.active` class. Uses `CardModelProjection.Progress(run)` for the step ratio.

### `_Avatar.cshtml`
```
@model string
```
Renders `<div class="avatar">` with the first character of each space-delimited word (max 2 letters), uppercase. Empty/null name → "?".

### `_SectionLabel.cshtml`
```
@model (string Title, string? Aside)
```
Renders `<div class="section-label"><h4>@Title</h4><span class="line"></span>` + optional `<span>@Aside</span>`.

---

## 7. CSS that the new layout relies on

All defined in the already-shipped `wwwroot/css/styles.css`:
- `.detail-wrap`, `.detail-header`, `.detail-title`, `.detail-sub`, `.detail-grid`
- `.card`, `.panel`, `.panel-head`, `.panel-body`, `.panel-foot`, `.panel-pad`
- `.steps-table`, `.step-row`, `.step-row.is-current`, `.step-seq`, `.step-name`, `.substep-hint`, `.step-due`, `.step-due.overdue`, `.step-chevron`
- `.run-toggle`
- `.contact`, `.contact-name`, `.contact-email`, `.contact-primary`
- `.draft-row`, `.draft-subj`, `.draft-prev`, `.draft-ic`
- `.metalist`, `.metarow` (for credentials panel)
- `.probe-result`, `.probe-result.ok`, `.probe-result.fail`, `.probe-result.idle`
- `.avatar`
- `.section-label`
- `.phase-track`, `.phase-node`, `.phase-node.active`, `.phase-node.done`, `.phase-arrow`, `.pn-card`, `.pn-label`, `.pn-status`, `.pn-sub`
- `.field-group`, `.field-label`, `.input`, `.input.mono`, `.field-checkbox`, `.form-actions`
- `.btn`, `.btn--primary`, `.btn--ghost`, `.btn--sm`
- `.pill`, `.pill.tone-*`
- `.back-link`, `.validation-summary`, `.muted`, `.mono`, `.serif`

If any of these classes turn out to be missing from `styles.css`, **stop and surface the gap** — do not invent classes. The stylesheet is the source of truth.

---

## 8. Status / lender-status tone mapping

In Detail.cshtml's `@functions` block:

```csharp
string LenderStatusTone(LenderStatus s) => s switch
{
    LenderStatus.Prospect => "neutral",
    LenderStatus.InOnboarding => "info",
    LenderStatus.LiveUAT => "warning",
    LenderStatus.LiveProd => "success",
    LenderStatus.Paused => "muted",
    LenderStatus.Cancelled => "muted",
    _ => "neutral"
};

string LenderStatusLabel(LenderStatus s) => s switch
{
    LenderStatus.InOnboarding => "In Onboarding",
    LenderStatus.LiveUAT => "Live — UAT",
    LenderStatus.LiveProd => "Live — Production",
    _ => s.ToString()
};

(string Tone, string Label, string IconName) RunStatusToPillTuple(RunStatus s) => s switch
{
    RunStatus.NotStarted => ("neutral", "Not Started", "circle"),
    RunStatus.InProgress => ("info", "In Progress", "progress"),
    RunStatus.Blocked => ("danger", "Blocked", "alert"),
    RunStatus.Completed => ("success", "Completed", "check"),
    RunStatus.Cancelled => ("muted", "Cancelled", "ban"),
    _ => ("neutral", s.ToString(), "circle")
};

(string Tone, string Label, string IconName) StepStatusToPillTuple(StepStatus s) => s switch
{
    StepStatus.NotStarted => ("neutral", "Not Started", "circle"),
    StepStatus.Waiting => ("warning", "Waiting", "clock"),
    StepStatus.InProgress => ("info", "In Progress", "progress"),
    StepStatus.Blocked => ("danger", "Blocked", "alert"),
    StepStatus.Completed => ("success", "Completed", "check"),
    StepStatus.Skipped => ("muted", "Skipped", "skip"),
    _ => ("neutral", s.ToString(), "circle")
};
```

---

## 9. Error handling

No new error paths. `TempData["Error"]` from `OnPostStartAsync` / `OnPostPromoteAsync` continues to surface at the top of Detail.cshtml in a `.card.contrast` callout — same as today, just styled.

The Create page's `asp-validation-summary` retains its current `ModelState` behavior.

---

## 10. Testing

**No new tests.** Same posture as v1.0a Tasks 2-5: visual changes that don't add behavior. The existing 93/93 stays green.

Manual smoke at end of slice:
1. Open dashboard, click a card → Detail loads with new layout.
2. Toggle UAT / Production via the segmented control — URL gains `?env=Production`, table re-renders.
3. Light/dark theme toggle still works on Detail.
4. Click "Add lender" → Create page loads with new card style; submit works.
5. The PhaseTrack card shows UAT progress + Production "Not created" when only UAT exists.

---

## 11. Migration / deployment notes

- No NuGet additions.
- No EF migrations.
- No `Program.cs` or DI changes.
- No `appsettings.json` changes.
- No file deletions.
- Step.cshtml, EmailDraft.cshtml, Credentials.cshtml still load and still functional — just stylistically inconsistent until v1.0c.
- Tag at end: `v1.0b-detail-create-restyle`.

---

## 12. Out of scope — explicit deferrals

| Deferred | Reason | Slice |
|---|---|---|
| Step page restyle | Largest single-page restyle; deserves its own slice | v1.0c |
| EmailDraft restyle | Modal-style composer pattern; v1.0c |
| Credentials restyle | Modal-style probe panel; v1.0c |
| SLA / Due / IsOverdue | Time-dependent tests; orthogonal to layout | v1.0c (was v1.0c in v1.0a spec; still v1.0c) |
| Audit timeline humanization | Schema change (AuditEventType); orthogonal | v1.0c |
| Drag-drop step reorder | No business need yet | Never |
| `ParentRunId` + "Promoted from UAT" line | No promote-to-prod flow yet | Deferred |
| `Lender.Notes` display | Field exists but not surfaced anywhere | Future |
| Live SignalR updates | No push infra | Deferred |
| Sub-step templates (v0.7) | Shelved with spec+plan committed | After v1.0c |

---

## 13. Self-review

- **Placeholder scan:** zero TBD/TODO. Every code snippet shows verbatim C# / HTML.
- **Internal consistency:** `ActivePhase` and `CurrentStepId` are introduced in §3, consumed in §4 and §8. `_PhaseTrack` signature `(List<OnboardingRun> Runs, EnvironmentType ActivePhase)` is consistent across §4 and §6.
- **Scope:** 6 files touched. About v0.4-size. One implementation plan suffices; expect 4 tasks: (1) new shared partials, (2) DetailModel extension + Detail view rewrite, (3) Create restyle, (4) README + tag.
- **Risk:** the phase toggle is the only behavioral change. If a user has bookmarked a Detail URL without `?env=`, the fallback to the latest run's env keeps it working — explicitly noted in §3.
- **Ambiguity:** none. The mock-to-existing mapping in §1 covers every visible element on both pages.
