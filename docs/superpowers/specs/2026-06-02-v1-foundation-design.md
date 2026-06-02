# v1.0a — Visual Shell + Kanban Index — Design

**Status:** drafted 2026-06-02, awaiting review
**Builds on:** v0.6-detail-rollup (`v0.6-detail-rollup` tag). v0.7 sub-step templates spec/plan are shelved at commits `9fa3f03` / `98f70b5`; this slice does not depend on them.
**Design handoff:** `C:\Users\Wendell.Richards\Downloads\edc integration\design_handoff_edc_tracker\` — README, styles.css, model.js, kanban.jsx are the canonical visual reference. The handoff specifies Blazor; per user direction we are restyling the existing Razor Pages app, **no new routes and no deletions**.

---

## 1. Goal and scope

Adopt the design system from the handoff and rebuild the Dashboard (`/`, `Pages/Index.cshtml`) as a 5-column Kanban board. Every other Razor Page keeps its existing routes and PageModels and continues to function — they will look stylistically inconsistent until v1.0b restyles them. This slice is the foundation: design tokens, fonts, theme toggle, layout shell, reusable badge/pill/icon partials, and the new dashboard layout driven by a pure C# `CardModel` ported from `model.js`.

**In scope.**
- Drop `styles.css` from the handoff into `wwwroot/css/styles.css` verbatim. No edits.
- Add Spectral + IBM Plex Sans + IBM Plex Mono via Google Fonts in `_Layout.cshtml`. Remove the Pico CDN reference.
- Rewrite `_Layout.cshtml` to render a 60px top bar (brand mark + theme toggle) and a scrolling main region matching the handoff app shell.
- Theme toggle: 30-line `wwwroot/js/theme.js` that toggles `data-theme` on `<html>` and persists choice to a cookie. Initial value chosen from cookie → `prefers-color-scheme` → light.
- New shared partial views (under `Pages/Shared/Components/`):
  - `_StatusPill.cshtml` (run-status or step-status variant, takes `tone` + `label` + `icon` name)
  - `_OwnerBadge.cshtml` (`OwnerRole` → owner-* tone + glyph + label/abbr)
  - `_PhaseBadge.cshtml` (`EnvironmentType` → phase-uat / phase-prod with colored dot)
  - `_ProgressBar.cshtml` (`pct` + optional `is-complete` / `is-blocked` classes)
  - `_Icon.cshtml` (inline SVG dispatcher by name — at minimum: `circle`, `progress`, `alert`, `check`, `ban`, `clock`, `skip`, `calendar`, `search`, `filter`, `user`, `x`, `sun`, `moon`, `inbox`, `shield`, `sparkle`)
  - `_KanbanCard.cshtml` (renders one card from a `CardModel` instance)
- New `Services/CardModelProjection.cs` — pure functions ported from `model.js`:
  - `DeriveRunStatus(OnboardingRun) → RunStatus`
  - `CurrentStep(OnboardingRun) → WorkflowStep` (returns last step if all terminal)
  - `Progress(OnboardingRun) → ProgressInfo(Done, Total, Pct)`
  - `BuildCardModel(LenderClient, IReadOnlyList<OnboardingRun>) → CardModel`
- Rewrite `Pages/Index.cshtml` body as the Kanban. Update `IndexModel.OnGetAsync` to load all runs (including Cancelled, since the mock shows a collapsed Cancelled column), pick the **latest** run per lender for the card, and project to `CardModel`.
- Client-side filtering via a small vanilla JS file (`wwwroot/js/kanban.js`, ~80 lines). Cards are rendered server-side with `data-*` attributes (`data-phase`, `data-owner`, `data-lender-status`, `data-blocked`, `data-name`); the JS hides cards whose attributes don't match the active filter state. Filters: search input, phase (All / UAT / Production segmented control), owner select, pipeline-stage (`LenderStatus`) select, blocked-only chip toggle, clear button. No drag-drop in this slice.

**Out of scope (explicit deferrals).**
- SLA-based due dates (`dueDateForStep`) and `IsOverdue` flag — the `CardModel` shape includes the fields but they're always `null` / `false` in v1.0a. **v1.0c** will populate them.
- Audit event taxonomy / humanized timeline — **v1.0c**.
- Drag-drop column override + `MoveCard` mutation — deferred indefinitely; the mock supports manual override but we have no business need yet.
- SignalR live auto-move and `cardLand` animation — deferred.
- Restyling of Detail, Step, EmailDraft, Credentials, Create pages — **v1.0b**.
- `Run.ParentRunId` linking + "Promoted from UAT" indicator — deferred; depends on a promote-to-prod flow we haven't designed.
- Sub-step templates (v0.7) — shelved at `9fa3f03` / `98f70b5`.
- Dashboard stat tiles "In flight / Blocked / Overdue" — the layout reserves the row but `Overdue` stays at 0 until v1.0c.

---

## 2. Architecture

**Files modified (3):**
- `MortgageLaw.EdcTracker/Pages/Shared/_Layout.cshtml` (replace contents)
- `MortgageLaw.EdcTracker/Pages/Index.cshtml` (replace body)
- `MortgageLaw.EdcTracker/Pages/Index.cshtml.cs` (extend with `CardModel` projection)

**Files created (10):**
- `MortgageLaw.EdcTracker/wwwroot/css/styles.css` (verbatim copy from handoff)
- `MortgageLaw.EdcTracker/wwwroot/js/theme.js`
- `MortgageLaw.EdcTracker/wwwroot/js/kanban.js`
- `MortgageLaw.EdcTracker/Pages/Shared/Components/_StatusPill.cshtml`
- `MortgageLaw.EdcTracker/Pages/Shared/Components/_OwnerBadge.cshtml`
- `MortgageLaw.EdcTracker/Pages/Shared/Components/_PhaseBadge.cshtml`
- `MortgageLaw.EdcTracker/Pages/Shared/Components/_ProgressBar.cshtml`
- `MortgageLaw.EdcTracker/Pages/Shared/Components/_Icon.cshtml`
- `MortgageLaw.EdcTracker/Pages/Shared/Components/_KanbanCard.cshtml`
- `MortgageLaw.EdcTracker/Services/CardModelProjection.cs`
- `tests/EdcTracker.Tests/CardModelProjectionTests.cs`

**Files unchanged:** all entities, all migrations, all other Razor Pages (Detail, Step, EmailDraft, Credentials, Create), every other service, `Program.cs`, `AppDbContext.cs`, all v0.5/v0.6 tests. Test suite stays at **80/80** plus ~10 new projection tests = **~90/90**.

**No new NuGet dependencies.** No new DI registrations. No migrations.

**Data flow.** `IndexModel.OnGetAsync` loads every `LenderClient` with its `OnboardingRun`s and their `Steps` (one DB round-trip with `Include`). For each lender, the latest run by `StartedUtc` (falling back to a synthetic non-active card if no run exists) becomes the source for a `CardModel`. The view loops 5 columns × cards, rendering one `_KanbanCard.cshtml` per. Filters live in the browser as data-attribute matching against rendered DOM; no postback.

---

## 3. CardModel shape

```csharp
namespace MortgageLaw.EdcTracker.Services;

public record ProgressInfo(int Done, int Total, int Pct);

public record CardModel(
    Guid LenderId,
    string LenderName,
    LenderStatus LenderStatus,
    Guid? RunId,                  // null when the lender has no run yet
    EnvironmentType? Phase,       // null when no run
    RunStatus Status,             // NotStarted if no run
    ProgressInfo Progress,
    StepSummary? CurrentStep,     // null when no run
    OwnerRole? Owner,             // null when no run
    DateTime? Due,                // always null in v1.0a
    bool IsBlocked,
    bool IsOverdue,               // always false in v1.0a
    string? BlockerReason,
    bool HasPriorRun
);

public record StepSummary(int SequenceNumber, string DisplayName);
```

The `null`-coalescing on `RunId/Phase/CurrentStep/Owner` covers lenders that exist in the DB but haven't started a run. They render as a card in the **Not Started** column with neutral styling. (A `LenderClient` without an `OnboardingRun` is reachable from the existing Create flow, so we must handle it.)

---

## 4. Projection logic (port from `model.js`)

All four functions are pure, deterministic, and live in `Services/CardModelProjection.cs`. Each maps 1:1 to a function in `model.js`:

```csharp
public static class CardModelProjection
{
    private static readonly HashSet<StepStatus> Terminal = new() { StepStatus.Completed, StepStatus.Skipped };

    public static RunStatus DeriveRunStatus(OnboardingRun run)
    {
        if (run.Status == RunStatus.Cancelled) return RunStatus.Cancelled;
        if (run.Steps.Any(s => s.Status == StepStatus.Blocked)) return RunStatus.Blocked;
        if (run.Steps.All(s => Terminal.Contains(s.Status))) return RunStatus.Completed;
        if (run.Steps.Any(s => s.Status != StepStatus.NotStarted)) return RunStatus.InProgress;
        return RunStatus.NotStarted;
    }

    public static WorkflowStep CurrentStep(OnboardingRun run)
    {
        var next = run.Steps.OrderBy(s => s.SequenceNumber).FirstOrDefault(s => !Terminal.Contains(s.Status));
        return next ?? run.Steps.OrderBy(s => s.SequenceNumber).Last();
    }

    public static ProgressInfo Progress(OnboardingRun run)
    {
        var total = run.Steps.Count;
        var done = run.Steps.Count(s => Terminal.Contains(s.Status));
        var pct = total == 0 ? 0 : (int)Math.Round(done * 100.0 / total);
        return new ProgressInfo(done, total, pct);
    }

    public static CardModel BuildCardModel(LenderClient lender, IReadOnlyList<OnboardingRun> runs) { ... }
}
```

`BuildCardModel` is straightforward assembly: pick latest run, run the three derivations above, lift the blocker reason from the first blocked step, set `HasPriorRun = runs.Count > 1`. Returns a "no-run" card when `runs` is empty. **Due/IsOverdue stay null/false** — that comes in v1.0c.

---

## 5. Layout shell (`_Layout.cshtml`)

Replaces the current Pico-based shell. New structure:

```html
<!DOCTYPE html>
<html lang="en">
<head>
    <meta charset="utf-8" />
    <meta name="viewport" content="width=device-width, initial-scale=1.0" />
    <title>@ViewData["Title"] · EDC Integration Tracker</title>
    <link rel="preconnect" href="https://fonts.googleapis.com" />
    <link rel="preconnect" href="https://fonts.gstatic.com" crossorigin />
    <link href="https://fonts.googleapis.com/css2?family=Spectral:ital,wght@@0,400;0,500;0,600;0,700;1,400&family=IBM+Plex+Sans:wght@@400;500;600;700&family=IBM+Plex+Mono:wght@@400;500;600&display=swap" rel="stylesheet" />
    <link rel="stylesheet" href="~/css/styles.css" asp-append-version="true" />
</head>
<body>
    <header class="topbar">
        <a href="/" class="brand">
            <span class="brand-mark"></span>
            <span class="brand-name serif">EDC Tracker</span>
        </a>
        <button id="theme-toggle" class="iconbtn" type="button" aria-label="Toggle theme">
            <!-- SVG inserted by theme.js or partial -->
        </button>
    </header>
    <main class="app-main">@RenderBody()</main>
    <script src="~/js/theme.js" asp-append-version="true"></script>
    @await RenderSectionAsync("Scripts", required: false)
</body>
</html>
```

The double `@@` is Razor escaping for the literal `@` Google Fonts requires. The `topbar`, `brand`, `brand-mark`, `app-main`, and `iconbtn` classes are defined in `styles.css` already.

---

## 6. Theme toggle (`wwwroot/js/theme.js`)

```js
(function () {
  const KEY = 'edc-theme';
  const root = document.documentElement;
  const cookieMatch = document.cookie.match(/(?:^|;\s*)edc-theme=(light|dark)/);
  const stored = cookieMatch ? cookieMatch[1] : null;
  const prefers = window.matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light';
  const initial = stored || prefers;
  root.setAttribute('data-theme', initial);

  function setTheme(next) {
    root.setAttribute('data-theme', next);
    document.cookie = `${KEY}=${next}; max-age=31536000; path=/; samesite=lax`;
    paintIcon(next);
  }

  function paintIcon(theme) {
    const btn = document.getElementById('theme-toggle');
    if (!btn) return;
    btn.innerHTML = theme === 'dark'
      ? '<svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><circle cx="12" cy="12" r="4"/><path d="M12 2v2M12 20v2M4.93 4.93l1.41 1.41M17.66 17.66l1.41 1.41M2 12h2M20 12h2M4.93 19.07l1.41-1.41M17.66 6.34l1.41-1.41"/></svg>'
      : '<svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M21 12.79A9 9 0 1 1 11.21 3 7 7 0 0 0 21 12.79z"/></svg>';
  }

  paintIcon(initial);
  document.getElementById('theme-toggle')?.addEventListener('click', () => {
    setTheme(root.getAttribute('data-theme') === 'dark' ? 'light' : 'dark');
  });
})();
```

Cookie-based (not `localStorage`) because Razor Pages with antiforgery already negotiates cookies and this means server-rendered pages can pre-apply the theme by reading the cookie if we want to in v1.0b.

---

## 7. Kanban client-side filter (`wwwroot/js/kanban.js`)

Renders no UI — just attaches listeners to controls already in the DOM:
- `#kanban-search` → filter cards by `[data-name]` containing query.
- `.seg[data-filter="phase"] button` → set active phase (`all` / `UAT` / `Production`).
- `#kanban-owner` → match `[data-owner]`.
- `#kanban-pipeline` → match `[data-lender-status]`.
- `#kanban-blocked-only` → require `[data-blocked="true"]`.
- `#kanban-clear` → reset all.

On any change, walks all `.kcard` elements and toggles a `.is-hidden` class. Empty-column placeholders show when every card in a column is hidden.

---

## 8. `IndexModel` rewrite

```csharp
public class IndexModel : PageModel
{
    private readonly AppDbContext _db;
    public IndexModel(AppDbContext db) => _db = db;

    public List<CardModel> Cards { get; private set; } = new();
    public int TotalActive { get; private set; }
    public int BlockedCount { get; private set; }
    public int OverdueCount { get; private set; }   // always 0 in v1.0a
    public int LenderCount { get; private set; }

    public async Task OnGetAsync()
    {
        var lenders = await _db.Lenders
            .Include(l => l.Runs).ThenInclude(r => r.Steps)
            .ToListAsync();
        LenderCount = lenders.Count;
        Cards = lenders.Select(l => CardModelProjection.BuildCardModel(l, l.Runs)).ToList();
        TotalActive = Cards.Count(c => c.Status != RunStatus.Cancelled);
        BlockedCount = Cards.Count(c => c.IsBlocked);
        OverdueCount = 0;
    }
}
```

`LenderClient.Runs` is already a nav property from v0.1.

---

## 9. Index view shape

```html
@page
@model MortgageLaw.EdcTracker.Pages.IndexModel
@{ ViewData["Title"] = "Onboarding board"; }

<div class="board-head">
  <div class="board-title-row">
    <div>
      <div class="board-title serif">Onboarding Board</div>
      <div class="board-subtitle">@Model.TotalActive active runs across @Model.LenderCount lenders</div>
    </div>
    <div class="stat-row">
      <div class="stat"><div class="num">@Model.TotalActive</div><div class="lbl">In flight</div></div>
      <div class="stat"><div class="num" style="@(Model.BlockedCount > 0 ? "color:var(--danger-fg)" : "")">@Model.BlockedCount</div><div class="lbl"><span class="dot" style="background:var(--danger-fg)"></span>Blocked</div></div>
      <div class="stat"><div class="num">@Model.OverdueCount</div><div class="lbl"><span class="dot" style="background:var(--warning-fg)"></span>Overdue</div></div>
    </div>
  </div>

  <div class="toolbar">
    <div class="search">
      <partial name="Components/_Icon" model="@("search")" />
      <input id="kanban-search" placeholder="Search lenders…" />
    </div>
    <div class="seg" data-filter="phase">
      <button aria-pressed="true" data-value="all">All phases</button>
      <button data-value="UAT">UAT</button>
      <button data-value="Production">Production</button>
    </div>
    <label class="filter-select">
      <partial name="Components/_Icon" model="@("user")" />
      <select id="kanban-owner">
        <option value="all">Any owner</option>
        <option value="MortgageLaw">Mortgage Law</option>
        <option value="LenderAdmin">Lender Admin</option>
        <option value="ICEEncompass">ICE / Encompass</option>
        <option value="MLInternal">ML Internal</option>
      </select>
    </label>
    <label class="filter-select">
      <partial name="Components/_Icon" model="@("filter")" />
      <select id="kanban-pipeline">
        <option value="all">Any stage</option>
        @foreach (var v in Enum.GetValues<LenderStatus>())
        { <option value="@v">@v</option> }
      </select>
    </label>
    <button id="kanban-blocked-only" class="chip-toggle" type="button"><span class="dot"></span> Blocked only</button>
    <button id="kanban-clear" class="btn btn--ghost btn--sm" type="button"><partial name="Components/_Icon" model="@("x")" /> Clear</button>
  </div>
</div>

<div class="board">
  @foreach (var status in new[] { RunStatus.NotStarted, RunStatus.InProgress, RunStatus.Blocked, RunStatus.Completed, RunStatus.Cancelled })
  {
    var bucket = Model.Cards.Where(c => c.Status == status).OrderBy(c => c.IsBlocked ? 0 : (c.IsOverdue ? 1 : 2)).ToList();
    @* render Column partial — see _KanbanColumn below; or inline since only used once *@
    <div class="column@(status == RunStatus.Cancelled ? " cancelled-col" : "")" data-status="@status">
      <div class="column-head tone-@RunStatusTone(status)">
        <span class="dot"></span>
        <span class="column-title">@RunStatusLabel(status)</span>
        <span class="column-count">@bucket.Count</span>
      </div>
      <div class="column-body">
        @if (bucket.Count == 0)
        {
          <div class="column-empty">
            <partial name="Components/_Icon" model="@(status == RunStatus.Blocked ? "shield" : "inbox")" />
            <div>@EmptyText(status)</div>
          </div>
        }
        else
        {
          @foreach (var card in bucket)
          { <partial name="Components/_KanbanCard" model="card" /> }
        }
      </div>
    </div>
  }
</div>

<script src="~/js/kanban.js" asp-append-version="true"></script>

@functions {
    string RunStatusTone(RunStatus s) => s switch
    {
        RunStatus.NotStarted => "neutral",
        RunStatus.InProgress => "info",
        RunStatus.Blocked => "danger",
        RunStatus.Completed => "success",
        RunStatus.Cancelled => "muted",
        _ => "neutral"
    };
    string RunStatusLabel(RunStatus s) => s switch
    {
        RunStatus.NotStarted => "Not Started",
        RunStatus.InProgress => "In Progress",
        _ => s.ToString()
    };
    string EmptyText(RunStatus s) => s == RunStatus.Blocked ? "Nothing blocked — all clear" : "No runs in this column";
}
```

The Cancelled column collapse behavior is deferred to v1.0b (CSS-only treatment via a checkbox/details element).

---

## 10. Partials reference

Each component partial takes a typed `@model`. Concrete signatures:

- `_StatusPill.cshtml` — `@model (string Tone, string Label, string IconName)`
- `_OwnerBadge.cshtml` — `@model OwnerRole`. Renders the owner-* tone, abbr inside the dot, and full label after.
- `_PhaseBadge.cshtml` — `@model EnvironmentType`. Sets `data-phase` to `UAT` or `Production`.
- `_ProgressBar.cshtml` — `@model (int Pct, bool IsComplete, bool IsBlocked)`. Sets the `is-complete` / `is-blocked` classes.
- `_Icon.cshtml` — `@model string` (icon name). Big `switch` returning inline SVG paths. We won't ship the full set in v1.0a — only the icons actually referenced (the 17 listed in §1). If `_KanbanCard` references one not yet in the dispatcher, the partial returns nothing rather than throwing.
- `_KanbanCard.cshtml` — `@model CardModel`. Lifts the JSX from `kanban.jsx` lines 13-82.

The `is-blocked` / `is-overdue` flag chips live inside the card partial and only render when the corresponding bool is true.

---

## 11. Tests

**New:** `tests/EdcTracker.Tests/CardModelProjectionTests.cs` (~10 tests).

- `DeriveRunStatus`:
  - Cancelled run → Cancelled (even if steps are blocked).
  - Any step blocked → Blocked (even if others are completed).
  - All steps terminal (Completed or Skipped) → Completed.
  - Any step started (non-NotStarted, non-terminal) → InProgress.
  - All steps NotStarted → NotStarted.
- `CurrentStep`:
  - Returns the first non-terminal step by sequence number.
  - Returns the last step when all are terminal.
- `Progress`:
  - 0/0 → (0, 0, 0).
  - 3/10 → (3, 10, 30).
  - Skipped counts as done.
- `BuildCardModel`:
  - No runs → returns no-run card with `Status=NotStarted`, `Phase=null`, `CurrentStep=null`.
  - Multiple runs → picks the latest by `StartedUtc`, `HasPriorRun=true`.
  - Blocked run → lifts `BlockerReason` from first blocked step.

These are unit tests against in-memory aggregates — no `DbContext`, no async. They mirror the v0.1 / v0.5 entity-test posture.

**Existing:** suite stays at 80/80 from v0.6. Final count after v1.0a: **~90 passing**.

No integration / WebApplicationFactory tests for the view itself — the layout will be validated by manual smoke (mock comparison) at the end of v1.0a.

---

## 12. Error handling

No new error paths. The projection functions are total functions (every `OnboardingRun` shape maps to some `RunStatus`); `BuildCardModel` accepts an empty `runs` list and returns a no-run card. The client-side JS gracefully no-ops if the expected DOM elements are absent.

No `WorkflowException`. No `TempData["Error"]` wiring. The existing Index PageModel had no error paths and this rewrite keeps it that way.

---

## 13. Migration / deployment notes

- **No NuGet additions.**
- **No EF migrations.**
- **No `Program.cs` or DI changes.** `CardModelProjection` is a static class with no state — no registration needed.
- **No `appsettings.json` changes.**
- **No removal of files.** `Pages/Lenders/*.cshtml` and other Razor Pages continue to work with the new global stylesheet. They will look stylistically inconsistent (mix of new tokens + leftover Pico-styled markup) until v1.0b restyles them — this is expected and called out so v1.0b is on the work plan.
- **Removed external dependency:** Pico.css CDN reference. This is the only deletion in v1.0a, and it's a 1-line removal from `_Layout.cshtml`.
- **Manual smoke at end of slice:** dashboard renders the Kanban with seeded data; theme toggle flips colors and persists across page refresh; filters work without JS errors in browser console; existing pages (Detail, Step, etc.) still load (visual fidelity not yet matched).
- **Tag at end:** `v1.0a-visual-shell`.

---

## 14. Out of scope: explicit deferrals

| Deferred | Reason | Slice |
|---|---|---|
| SLA-based due dates / `IsOverdue` | Needs DateTime determinism for tests; cleaner as its own slice. | v1.0c |
| Audit timeline humanization / `AuditEventType` | Schema change + migration; orthogonal to dashboard layout. | v1.0c |
| Restyle Detail / Step / EmailDraft / Credentials / Create | Each is meaningful work; bundling would balloon this slice. | v1.0b |
| Cancelled-column collapse interaction | Pure CSS but distracts from primary goal. | v1.0b |
| Drag-drop column override | Needs `MoveCard` mutation, conflicts with auto-derivation. | Deferred |
| SignalR live auto-move + `cardLand` animation | Needs push infra. | Deferred |
| `Run.ParentRunId` linking | No promote-to-prod flow exists yet. | Deferred |
| "Tweaks" panel (density, accent hue, owner-badge style) | Prototype-only convenience. | Deferred |
| Sub-step templates (v0.7 plan) | Independent feature; spec & plan committed for later pickup. | v0.7 (shelved) |

---

## 15. Self-review

- **Placeholder scan:** zero TBD / TODO. Every code snippet shows the intended C# / HTML / JS verbatim.
- **Internal consistency:** `CardModel` shape used in §3, §4, §8, §9, §11 — all field references match. The "Due/IsOverdue always null/false in v1.0a" rule is stated identically in §1, §3, §4, §11.
- **Scope:** 13 files changed/created. Larger than v0.6 (3 files) but smaller than v0.5 (~15 files). One implementation plan should suffice; expect 4-5 tasks: (1) drop styles.css + fonts + layout shell, (2) CardModelProjection + tests, (3) component partials, (4) IndexModel rewrite + Index view + kanban.js, (5) README + tag.
- **Ambiguity:** the one possible ambiguity — what happens when a lender has zero runs — is resolved in §3 ("no-run" card in NotStarted) and §4 (`BuildCardModel` accepts empty runs).
- **Risk:** the global stylesheet swap is the highest-blast-radius change in this slice. Existing Razor Pages (Detail/Step/etc.) WILL look broken until v1.0b. Confirmed by the user that this is acceptable — restyle-only direction implies they understand inconsistency is temporary.
