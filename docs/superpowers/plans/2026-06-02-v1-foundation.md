# v1.0a — Visual Shell + Kanban Index — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Adopt the handoff design system and rebuild the Dashboard (`/`) as a 5-column Kanban board. No new routes, no deletions; other Razor Pages keep working with temporarily inconsistent visual treatment until v1.0b.

**Architecture:** Pure additive — drop `styles.css` verbatim into `wwwroot/css`, swap the layout shell (Google Fonts + 60px top bar + theme toggle), add a `CardModelProjection` static class ported from `model.js`, six new shared partial views, and rewrite the Index page's body to render the Kanban. Client-side filtering via ~80 lines of vanilla JS — no framework added.

**Tech Stack:** .NET 9, ASP.NET Core Razor Pages, EF Core 9 + SQLite, xUnit + FluentAssertions. Pico.css CDN reference is removed; `styles.css` from the handoff becomes the canonical stylesheet.

Spec: `docs/superpowers/specs/2026-06-02-v1-foundation-design.md`.

Handoff source bundle: `C:\Users\Wendell.Richards\Downloads\edc integration\design_handoff_edc_tracker\` — read `README.md`, `styles.css`, `kanban.jsx`, `model.js` as needed for context. **`styles.css` is copied verbatim. Do NOT edit it.**

Branch is `master` (consistent with v0.1–v0.6). Targeted `git add` for every commit — `.claude/`, `run.*.log`, `data/` runtime contents, the SQLite DB, and the Downloads folder stay outside the repo.

---

### Task 1: `CardModelProjection` + records + tests (TDD)

**Files:**
- Create: `MortgageLaw.EdcTracker/Services/CardModelProjection.cs`
- Create: `tests/EdcTracker.Tests/CardModelProjectionTests.cs`

- [ ] **Step 1: Write the failing tests**

Create `tests/EdcTracker.Tests/CardModelProjectionTests.cs`:

```csharp
using FluentAssertions;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class CardModelProjectionTests
{
    private static OnboardingRun MakeRun(EnvironmentType env = EnvironmentType.UAT, int stepCount = 3, OwnerRole owner = OwnerRole.MortgageLaw)
    {
        var defs = Enumerable.Range(1, stepCount).Select(i => ($"key_{i}", $"Step {i}", owner));
        return OnboardingRun.Create(Guid.NewGuid(), env, Guid.NewGuid(), 1, defs);
    }

    [Fact]
    public void DeriveRunStatus_all_steps_NotStarted_returns_NotStarted()
    {
        var run = MakeRun();
        CardModelProjection.DeriveRunStatus(run).Should().Be(RunStatus.NotStarted);
    }

    [Fact]
    public void DeriveRunStatus_any_step_started_returns_InProgress()
    {
        var run = MakeRun();
        run.Start();
        CardModelProjection.DeriveRunStatus(run).Should().Be(RunStatus.InProgress);
    }

    [Fact]
    public void DeriveRunStatus_any_step_Blocked_returns_Blocked()
    {
        var run = MakeRun();
        run.Start();
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Blocked, ActorType.User, blockerReason: "auth pending");
        CardModelProjection.DeriveRunStatus(run).Should().Be(RunStatus.Blocked);
    }

    [Fact]
    public void DeriveRunStatus_all_steps_terminal_returns_Completed()
    {
        var run = MakeRun(stepCount: 2);
        run.Start();
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Completed, ActorType.User);
        run.AdvanceStep(run.Steps[1].Id, StepStatus.Completed, ActorType.User);
        CardModelProjection.DeriveRunStatus(run).Should().Be(RunStatus.Completed);
    }

    [Fact]
    public void DeriveRunStatus_Skipped_counts_as_terminal()
    {
        var run = MakeRun(stepCount: 2);
        run.Start();
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Skipped, ActorType.User);
        run.AdvanceStep(run.Steps[1].Id, StepStatus.Completed, ActorType.User);
        CardModelProjection.DeriveRunStatus(run).Should().Be(RunStatus.Completed);
    }

    [Fact]
    public void CurrentStep_returns_first_non_terminal_by_sequence()
    {
        var run = MakeRun(stepCount: 3);
        run.Start();
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Completed, ActorType.User);
        var cur = CardModelProjection.CurrentStep(run);
        cur.SequenceNumber.Should().Be(2);
    }

    [Fact]
    public void CurrentStep_when_all_terminal_returns_last_step()
    {
        var run = MakeRun(stepCount: 2);
        run.Start();
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Completed, ActorType.User);
        run.AdvanceStep(run.Steps[1].Id, StepStatus.Completed, ActorType.User);
        var cur = CardModelProjection.CurrentStep(run);
        cur.SequenceNumber.Should().Be(2);
    }

    [Fact]
    public void Progress_empty_run_is_handled()
    {
        // OnboardingRun.Create rejects empty steps; this guards CardModelProjection against
        // any caller that supplies a synthetic run. Verify the math, not the construction.
        var run = MakeRun(stepCount: 1);
        var p = CardModelProjection.Progress(run);
        p.Total.Should().Be(1);
        p.Done.Should().Be(0);
        p.Pct.Should().Be(0);
    }

    [Fact]
    public void Progress_three_of_ten_is_thirty_percent()
    {
        var run = MakeRun(stepCount: 10);
        run.Start();
        for (var i = 0; i < 3; i++)
            run.AdvanceStep(run.Steps[i].Id, StepStatus.Completed, ActorType.User);
        var p = CardModelProjection.Progress(run);
        p.Done.Should().Be(3);
        p.Total.Should().Be(10);
        p.Pct.Should().Be(30);
    }

    [Fact]
    public void Progress_Skipped_counts_as_done()
    {
        var run = MakeRun(stepCount: 4);
        run.Start();
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Skipped, ActorType.User);
        run.AdvanceStep(run.Steps[1].Id, StepStatus.Completed, ActorType.User);
        var p = CardModelProjection.Progress(run);
        p.Done.Should().Be(2);
        p.Total.Should().Be(4);
        p.Pct.Should().Be(50);
    }

    [Fact]
    public void BuildCardModel_no_runs_returns_no_run_card_in_NotStarted()
    {
        var lender = LenderClient.Create("Acme", "acme");
        var card = CardModelProjection.BuildCardModel(lender, Array.Empty<OnboardingRun>());
        card.LenderId.Should().Be(lender.Id);
        card.LenderName.Should().Be("Acme");
        card.RunId.Should().BeNull();
        card.Phase.Should().BeNull();
        card.Status.Should().Be(RunStatus.NotStarted);
        card.CurrentStep.Should().BeNull();
        card.Owner.Should().BeNull();
        card.HasPriorRun.Should().BeFalse();
        card.IsBlocked.Should().BeFalse();
        card.IsOverdue.Should().BeFalse();
        card.Due.Should().BeNull();
    }

    [Fact]
    public void BuildCardModel_multiple_runs_picks_latest_by_StartedUtc_and_sets_HasPriorRun()
    {
        var lender = LenderClient.Create("Acme", "acme");
        var older = MakeRun(EnvironmentType.UAT, stepCount: 2);
        older.Start();
        Thread.Sleep(20);
        var newer = MakeRun(EnvironmentType.Production, stepCount: 2);
        newer.Start();
        var card = CardModelProjection.BuildCardModel(lender, new[] { older, newer });
        card.RunId.Should().Be(newer.Id);
        card.Phase.Should().Be(EnvironmentType.Production);
        card.HasPriorRun.Should().BeTrue();
    }

    [Fact]
    public void BuildCardModel_blocked_run_lifts_BlockerReason_from_first_blocked_step()
    {
        var lender = LenderClient.Create("Acme", "acme");
        var run = MakeRun(stepCount: 3);
        run.Start();
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Blocked, ActorType.User, blockerReason: "awaiting marketplace approval");
        var card = CardModelProjection.BuildCardModel(lender, new[] { run });
        card.IsBlocked.Should().BeTrue();
        card.Status.Should().Be(RunStatus.Blocked);
        card.BlockerReason.Should().Be("awaiting marketplace approval");
    }
}
```

- [ ] **Step 2: Run to verify they fail**

Run from `C:\Users\Wendell.Richards\Documents\Claude\Projects\EDC Integration`: `dotnet build`
Expected: compile errors — `CardModelProjection`, `ProgressInfo`, `CardModel` don't exist.

- [ ] **Step 3: Implement `Services/CardModelProjection.cs`**

```csharp
using MortgageLaw.EdcTracker.Models;

namespace MortgageLaw.EdcTracker.Services;

public record ProgressInfo(int Done, int Total, int Pct);

public record StepSummary(int SequenceNumber, string DisplayName);

public record CardModel(
    Guid LenderId,
    string LenderName,
    LenderStatus LenderStatus,
    Guid? RunId,
    EnvironmentType? Phase,
    RunStatus Status,
    ProgressInfo Progress,
    StepSummary? CurrentStep,
    OwnerRole? Owner,
    DateTime? Due,
    bool IsBlocked,
    bool IsOverdue,
    string? BlockerReason,
    bool HasPriorRun);

public static class CardModelProjection
{
    private static readonly HashSet<StepStatus> Terminal = new()
    {
        StepStatus.Completed, StepStatus.Skipped
    };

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
        var ordered = run.Steps.OrderBy(s => s.SequenceNumber).ToList();
        var next = ordered.FirstOrDefault(s => !Terminal.Contains(s.Status));
        return next ?? ordered.Last();
    }

    public static ProgressInfo Progress(OnboardingRun run)
    {
        var total = run.Steps.Count;
        var done = run.Steps.Count(s => Terminal.Contains(s.Status));
        var pct = total == 0 ? 0 : (int)Math.Round(done * 100.0 / total);
        return new ProgressInfo(done, total, pct);
    }

    public static CardModel BuildCardModel(LenderClient lender, IReadOnlyList<OnboardingRun> runs)
    {
        if (runs.Count == 0)
        {
            return new CardModel(
                lender.Id, lender.Name, lender.Status,
                RunId: null, Phase: null, Status: RunStatus.NotStarted,
                Progress: new ProgressInfo(0, 0, 0),
                CurrentStep: null, Owner: null, Due: null,
                IsBlocked: false, IsOverdue: false,
                BlockerReason: null, HasPriorRun: false);
        }

        var latest = runs.OrderBy(r => r.StartedUtc ?? DateTime.MinValue).Last();
        var status = DeriveRunStatus(latest);
        var current = CurrentStep(latest);
        var prog = Progress(latest);
        var blockerReason = latest.Steps
            .OrderBy(s => s.SequenceNumber)
            .FirstOrDefault(s => s.Status == StepStatus.Blocked)?.BlockerReason;

        return new CardModel(
            lender.Id, lender.Name, lender.Status,
            RunId: latest.Id,
            Phase: latest.EnvironmentType,
            Status: status,
            Progress: prog,
            CurrentStep: new StepSummary(current.SequenceNumber, current.DisplayName),
            Owner: current.OwnerRole,
            Due: null,
            IsBlocked: status == RunStatus.Blocked,
            IsOverdue: false,
            BlockerReason: blockerReason,
            HasPriorRun: runs.Count > 1);
    }
}
```

- [ ] **Step 4: Run tests**

Run: `dotnet test`
Expected: **92/92 passing** (80 prior baseline from v0.6 + 12 new).

- [ ] **Step 5: Commit**

```bash
git add MortgageLaw.EdcTracker/Services/CardModelProjection.cs tests/EdcTracker.Tests/CardModelProjectionTests.cs
git commit -m "feat: CardModelProjection ports model.js derivations + 12 tests"
```

---

### Task 2: Layout shell — styles.css + Google Fonts + theme toggle

**Files:**
- Create: `MortgageLaw.EdcTracker/wwwroot/css/styles.css` (verbatim copy)
- Create: `MortgageLaw.EdcTracker/wwwroot/js/theme.js`
- Modify: `MortgageLaw.EdcTracker/Pages/Shared/_Layout.cshtml` (replace contents)

- [ ] **Step 1: Verify `wwwroot/` exists**

Run: `ls MortgageLaw.EdcTracker/wwwroot/`
Expected: directory exists (created automatically by `Microsoft.NET.Sdk.Web`). If missing, create `MortgageLaw.EdcTracker/wwwroot/css/` and `MortgageLaw.EdcTracker/wwwroot/js/` via `New-Item -ItemType Directory` or equivalent.

- [ ] **Step 2: Copy `styles.css` verbatim**

Source path: `C:\Users\Wendell.Richards\Downloads\edc integration\design_handoff_edc_tracker\styles.css`
Destination: `MortgageLaw.EdcTracker/wwwroot/css/styles.css`

PowerShell command (run from the working dir):
```powershell
Copy-Item "C:\Users\Wendell.Richards\Downloads\edc integration\design_handoff_edc_tracker\styles.css" "MortgageLaw.EdcTracker\wwwroot\css\styles.css"
```

DO NOT edit the copied file. It is the canonical reference.

Verify with `ls MortgageLaw.EdcTracker/wwwroot/css/styles.css` — file should exist and be ~37 KB.

- [ ] **Step 3: Create `wwwroot/js/theme.js`**

```js
(function () {
  const root = document.documentElement;
  const cookieMatch = document.cookie.match(/(?:^|;\s*)edc-theme=(light|dark)/);
  const stored = cookieMatch ? cookieMatch[1] : null;
  const prefers = window.matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light';
  const initial = stored || prefers;
  root.setAttribute('data-theme', initial);

  function paintIcon(theme) {
    const btn = document.getElementById('theme-toggle');
    if (!btn) return;
    btn.innerHTML = theme === 'dark'
      ? '<svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><circle cx="12" cy="12" r="4"/><path d="M12 2v2M12 20v2M4.93 4.93l1.41 1.41M17.66 17.66l1.41 1.41M2 12h2M20 12h2M4.93 19.07l1.41-1.41M17.66 6.34l1.41-1.41"/></svg>'
      : '<svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M21 12.79A9 9 0 1 1 11.21 3 7 7 0 0 0 21 12.79z"/></svg>';
  }

  function setTheme(next) {
    root.setAttribute('data-theme', next);
    document.cookie = 'edc-theme=' + next + '; max-age=31536000; path=/; samesite=lax';
    paintIcon(next);
  }

  paintIcon(initial);
  document.addEventListener('click', function (e) {
    const t = e.target.closest('#theme-toggle');
    if (!t) return;
    setTheme(root.getAttribute('data-theme') === 'dark' ? 'light' : 'dark');
  });
})();
```

- [ ] **Step 4: Replace `Pages/Shared/_Layout.cshtml`**

Replace the entire file contents with:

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
        <button id="theme-toggle" class="iconbtn" type="button" aria-label="Toggle theme"></button>
    </header>
    <main class="app-main">@RenderBody()</main>
    <script src="~/js/theme.js" asp-append-version="true"></script>
    @await RenderSectionAsync("Scripts", required: false)
</body>
</html>
```

Notes:
- The double `@@` is Razor's escape for the literal `@` in the Google Fonts URL.
- `~/css/...` and `~/js/...` resolve via the static-file middleware (already wired by `Microsoft.NET.Sdk.Web`).
- The Pico CDN reference and `<main class="container">` are gone — they are replaced by the topbar + `app-main` shell.

- [ ] **Step 5: Build + run tests**

Run: `dotnet build`
Expected: succeeds. Any pre-existing CS0618 warning from v0.2 T4 (`HandlebarsConfiguration.UnresolvedBindingFormatter`) is still present — expected.

Run: `dotnet test`
Expected: 92/92 passing.

- [ ] **Step 6: Manual sanity check (skip in subagent execution)**

This step is manual and is for the user/operator. Subagents skip it. The user will start the app and confirm `/` still loads (even though it'll look broken until Task 4) and no console errors fire from `theme.js`.

- [ ] **Step 7: Commit**

```bash
git add MortgageLaw.EdcTracker/wwwroot/css/styles.css MortgageLaw.EdcTracker/wwwroot/js/theme.js MortgageLaw.EdcTracker/Pages/Shared/_Layout.cshtml
git commit -m "feat: drop handoff styles.css, fonts, theme toggle, layout shell"
```

---

### Task 3: Component partials

**Files:**
- Create: `MortgageLaw.EdcTracker/Pages/Shared/Components/_Icon.cshtml`
- Create: `MortgageLaw.EdcTracker/Pages/Shared/Components/_StatusPill.cshtml`
- Create: `MortgageLaw.EdcTracker/Pages/Shared/Components/_OwnerBadge.cshtml`
- Create: `MortgageLaw.EdcTracker/Pages/Shared/Components/_PhaseBadge.cshtml`
- Create: `MortgageLaw.EdcTracker/Pages/Shared/Components/_ProgressBar.cshtml`

- [ ] **Step 1: Create `_Icon.cshtml`**

```html
@model string
@{
    var name = Model ?? "";
    var stroke = "currentColor";
}
@switch (name)
{
    case "circle":
        <svg viewBox="0 0 24 24" width="14" height="14" fill="none" stroke="@stroke" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><circle cx="12" cy="12" r="9"/></svg>
        break;
    case "progress":
        <svg viewBox="0 0 24 24" width="14" height="14" fill="none" stroke="@stroke" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><circle cx="12" cy="12" r="9"/><path d="M12 3a9 9 0 0 1 9 9"/></svg>
        break;
    case "alert":
        <svg viewBox="0 0 24 24" width="14" height="14" fill="none" stroke="@stroke" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M12 9v4"/><path d="M12 17h.01"/><path d="M10.29 3.86 1.82 18a2 2 0 0 0 1.71 3h16.94a2 2 0 0 0 1.71-3L13.71 3.86a2 2 0 0 0-3.42 0Z"/></svg>
        break;
    case "check":
        <svg viewBox="0 0 24 24" width="14" height="14" fill="none" stroke="@stroke" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><polyline points="20 6 9 17 4 12"/></svg>
        break;
    case "ban":
        <svg viewBox="0 0 24 24" width="14" height="14" fill="none" stroke="@stroke" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><circle cx="12" cy="12" r="9"/><line x1="5" y1="5" x2="19" y2="19"/></svg>
        break;
    case "clock":
        <svg viewBox="0 0 24 24" width="14" height="14" fill="none" stroke="@stroke" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><circle cx="12" cy="12" r="9"/><polyline points="12 7 12 12 15 14"/></svg>
        break;
    case "skip":
        <svg viewBox="0 0 24 24" width="14" height="14" fill="none" stroke="@stroke" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><polygon points="5 4 15 12 5 20 5 4"/><line x1="19" y1="5" x2="19" y2="19"/></svg>
        break;
    case "calendar":
        <svg viewBox="0 0 24 24" width="14" height="14" fill="none" stroke="@stroke" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><rect x="3" y="4" width="18" height="18" rx="2"/><line x1="3" y1="10" x2="21" y2="10"/><line x1="8" y1="2" x2="8" y2="6"/><line x1="16" y1="2" x2="16" y2="6"/></svg>
        break;
    case "search":
        <svg viewBox="0 0 24 24" width="14" height="14" fill="none" stroke="@stroke" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><circle cx="11" cy="11" r="7"/><line x1="21" y1="21" x2="16.65" y2="16.65"/></svg>
        break;
    case "filter":
        <svg viewBox="0 0 24 24" width="14" height="14" fill="none" stroke="@stroke" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><polygon points="22 3 2 3 10 12.46 10 19 14 21 14 12.46 22 3"/></svg>
        break;
    case "user":
        <svg viewBox="0 0 24 24" width="14" height="14" fill="none" stroke="@stroke" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M20 21v-2a4 4 0 0 0-4-4H8a4 4 0 0 0-4 4v2"/><circle cx="12" cy="7" r="4"/></svg>
        break;
    case "x":
        <svg viewBox="0 0 24 24" width="14" height="14" fill="none" stroke="@stroke" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><line x1="18" y1="6" x2="6" y2="18"/><line x1="6" y1="6" x2="18" y2="18"/></svg>
        break;
    case "inbox":
        <svg viewBox="0 0 24 24" width="22" height="22" fill="none" stroke="@stroke" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><polyline points="22 12 16 12 14 15 10 15 8 12 2 12"/><path d="M5.45 5.11 2 12v6a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2v-6l-3.45-6.89A2 2 0 0 0 16.76 4H7.24a2 2 0 0 0-1.79 1.11Z"/></svg>
        break;
    case "shield":
        <svg viewBox="0 0 24 24" width="22" height="22" fill="none" stroke="@stroke" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z"/></svg>
        break;
    case "sparkle":
        <svg viewBox="0 0 24 24" width="11" height="11" fill="none" stroke="@stroke" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M12 3v4M12 17v4M3 12h4M17 12h4"/></svg>
        break;
    case "scale":
        <svg viewBox="0 0 24 24" width="10" height="10" fill="none" stroke="@stroke" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M3 6h18M6 6v15M18 6v15M3 21h18"/></svg>
        break;
    case "building":
        <svg viewBox="0 0 24 24" width="10" height="10" fill="none" stroke="@stroke" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><rect x="4" y="2" width="16" height="20"/><path d="M9 6h.01M15 6h.01M9 10h.01M15 10h.01M9 14h.01M15 14h.01"/></svg>
        break;
    case "plug":
        <svg viewBox="0 0 24 24" width="10" height="10" fill="none" stroke="@stroke" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M9 2v6M15 2v6M6 8h12v4a6 6 0 0 1-12 0z"/><path d="M12 18v4"/></svg>
        break;
    case "gear":
        <svg viewBox="0 0 24 24" width="10" height="10" fill="none" stroke="@stroke" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><circle cx="12" cy="12" r="3"/><path d="M12 1v3M12 20v3M4.22 4.22l2.12 2.12M17.66 17.66l2.12 2.12M1 12h3M20 12h3M4.22 19.78l2.12-2.12M17.66 6.34l2.12-2.12"/></svg>
        break;
}
```

This dispatcher renders inline SVGs by name. Unknown names render nothing (no exception), per spec §10.

- [ ] **Step 2: Create `_StatusPill.cshtml`**

```html
@model (string Tone, string Label, string IconName)
<span class="pill tone-@Model.Tone">
    <partial name="Components/_Icon" model="@Model.IconName" />
    @Model.Label
</span>
```

- [ ] **Step 3: Create `_OwnerBadge.cshtml`**

```html
@using MortgageLaw.EdcTracker.Models
@model OwnerRole
@{
    var (tone, abbr, label, glyph) = Model switch
    {
        OwnerRole.MortgageLaw => ("owner-ml", "ML", "Mortgage Law", "scale"),
        OwnerRole.LenderAdmin => ("owner-lender", "LA", "Lender", "building"),
        OwnerRole.ICEEncompass => ("owner-ice", "ICE", "ICE", "plug"),
        OwnerRole.MLInternal => ("owner-int", "INT", "Internal", "gear"),
        _ => ("muted", "?", Model.ToString(), "user"),
    };
}
<span class="owner-badge tone-@tone">
    <span class="owner-dot"><partial name="Components/_Icon" model="@glyph" /></span>
    @label
</span>
```

- [ ] **Step 4: Create `_PhaseBadge.cshtml`**

```html
@using MortgageLaw.EdcTracker.Models
@model EnvironmentType
<span class="phase-badge" data-phase="@Model">
    <span class="dot"></span>
    @(Model == EnvironmentType.UAT ? "UAT" : "Production")
</span>
```

- [ ] **Step 5: Create `_ProgressBar.cshtml`**

```html
@model (int Pct, bool IsComplete, bool IsBlocked)
@{
    var cls = "progress";
    if (Model.IsComplete) cls += " is-complete";
    else if (Model.IsBlocked) cls += " is-blocked";
    var pct = Math.Max(0, Math.Min(100, Model.Pct));
}
<div class="@cls"><span style="width:@(pct)%"></span></div>
```

- [ ] **Step 6: Build + run tests**

Run: `dotnet build`
Expected: succeeds.

Run: `dotnet test`
Expected: 92/92 passing (no new tests; partials are visual).

- [ ] **Step 7: Commit**

```bash
git add MortgageLaw.EdcTracker/Pages/Shared/Components/
git commit -m "feat: shared partials for icons, pills, owner/phase badges, progress bar"
```

---

### Task 4: Kanban dashboard (Index page rewrite + KanbanCard partial + JS)

**Files:**
- Create: `MortgageLaw.EdcTracker/Pages/Shared/Components/_KanbanCard.cshtml`
- Create: `MortgageLaw.EdcTracker/wwwroot/js/kanban.js`
- Modify: `MortgageLaw.EdcTracker/Pages/Index.cshtml.cs` (replace contents)
- Modify: `MortgageLaw.EdcTracker/Pages/Index.cshtml` (replace contents)

- [ ] **Step 1: Create `_KanbanCard.cshtml`**

```html
@using MortgageLaw.EdcTracker.Models
@using MortgageLaw.EdcTracker.Services
@model CardModel
@{
    var statusTone = Model.Status switch
    {
        RunStatus.NotStarted => "neutral",
        RunStatus.InProgress => "info",
        RunStatus.Blocked => "danger",
        RunStatus.Completed => "success",
        RunStatus.Cancelled => "muted",
        _ => "neutral"
    };
    var ownerData = Model.Owner?.ToString() ?? "";
    var phaseData = Model.Phase?.ToString() ?? "";
    var cardClasses = "kcard" + (Model.IsBlocked ? " is-blocked" : "");
    var detailHref = "/Lenders/Detail?id=" + Model.LenderId;
}
<a href="@detailHref"
   class="@cardClasses"
   data-name="@Model.LenderName.ToLowerInvariant()"
   data-phase="@phaseData"
   data-owner="@ownerData"
   data-lender-status="@Model.LenderStatus"
   data-blocked="@(Model.IsBlocked ? "true" : "false")"
   data-status="@Model.Status">
    <div class="kcard-top">
        <div class="kcard-name">@Model.LenderName</div>
        <div class="kcard-flags">
            @if (Model.IsBlocked)
            {
                <span class="flag blocked">
                    <partial name="Components/_Icon" model="@("alert")" /> Blocked
                </span>
            }
            @if (Model.IsOverdue && !Model.IsBlocked)
            {
                <span class="flag overdue">
                    <partial name="Components/_Icon" model="@("clock")" /> Overdue
                </span>
            }
        </div>
    </div>

    <div class="kcard-meta">
        @if (Model.Phase is not null)
        {
            <partial name="Components/_PhaseBadge" model="Model.Phase.Value" />
        }
        @if (Model.HasPriorRun)
        {
            <span class="muted" style="font-size:11px; display:inline-flex; align-items:center; gap:4px;">
                <partial name="Components/_Icon" model="@("check")" /> UAT signed off
            </span>
        }
    </div>

    @if (Model.CurrentStep is not null)
    {
        <div class="kcard-step">
            <span class="seq mono">#@Model.CurrentStep.SequenceNumber</span>
            <span class="label" title="@Model.CurrentStep.DisplayName">@Model.CurrentStep.DisplayName</span>
        </div>
    }
    else
    {
        <div class="kcard-step"><span class="muted">No run yet</span></div>
    }

    <div class="kcard-prog">
        <div class="kcard-prog-top">
            <span>@Model.Progress.Done of @Model.Progress.Total steps</span>
            <span>@(Model.Progress.Pct)%</span>
        </div>
        <partial name="Components/_ProgressBar" model="(Model.Progress.Pct, Model.Status == RunStatus.Completed, Model.IsBlocked)" />
    </div>

    <div class="kcard-foot">
        @if (Model.Owner is not null)
        {
            <partial name="Components/_OwnerBadge" model="Model.Owner.Value" />
        }
        else
        {
            <span class="muted" style="font-size:11px">Unassigned</span>
        }
        <span class="kcard-due">
            <partial name="Components/_Icon" model="@("calendar")" />
            Unscheduled
        </span>
    </div>

    @if (Model.IsBlocked && !string.IsNullOrWhiteSpace(Model.BlockerReason))
    {
        <div class="kcard-blockreason">
            <partial name="Components/_Icon" model="@("alert")" />
            <span>@Model.BlockerReason</span>
        </div>
    }
</a>
```

- [ ] **Step 2: Rewrite `Pages/Index.cshtml.cs`**

Replace the file contents with:

```csharp
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;

namespace MortgageLaw.EdcTracker.Pages;

public class IndexModel : PageModel
{
    private readonly AppDbContext _db;
    public IndexModel(AppDbContext db) => _db = db;

    public List<CardModel> Cards { get; private set; } = new();
    public int LenderCount { get; private set; }
    public int TotalActive { get; private set; }
    public int BlockedCount { get; private set; }
    public int OverdueCount { get; private set; }

    public async Task OnGetAsync()
    {
        var lenders = await _db.Lenders.ToListAsync();
        var allRuns = await _db.Runs.Include(r => r.Steps).ToListAsync();
        var runsByLender = allRuns
            .GroupBy(r => r.LenderClientId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<OnboardingRun>)g.OrderBy(r => r.StartedUtc ?? DateTime.MinValue).ToList());

        LenderCount = lenders.Count;
        Cards = lenders
            .Select(l => CardModelProjection.BuildCardModel(l, runsByLender.GetValueOrDefault(l.Id, Array.Empty<OnboardingRun>())))
            .ToList();
        TotalActive = Cards.Count(c => c.Status != RunStatus.Cancelled);
        BlockedCount = Cards.Count(c => c.IsBlocked);
        OverdueCount = 0; // v1.0c
    }
}
```

- [ ] **Step 3: Rewrite `Pages/Index.cshtml`**

Replace the file contents with:

```html
@page
@using MortgageLaw.EdcTracker.Models
@model MortgageLaw.EdcTracker.Pages.IndexModel
@{ ViewData["Title"] = "Onboarding board"; }

<div class="board-head">
  <div class="board-title-row">
    <div>
      <div class="board-title serif">Onboarding Board</div>
      <div class="board-subtitle">@Model.TotalActive active runs across @Model.LenderCount lenders</div>
    </div>
    <div class="stat-row" style="margin-left:auto;">
      <div class="stat" style="min-width:104px;">
        <div class="num">@Model.TotalActive</div>
        <div class="lbl">In flight</div>
      </div>
      <div class="stat" style="min-width:104px;">
        <div class="num" style="@(Model.BlockedCount > 0 ? "color:var(--danger-fg)" : "")">@Model.BlockedCount</div>
        <div class="lbl"><span class="dot" style="background:var(--danger-fg)"></span> Blocked</div>
      </div>
      <div class="stat" style="min-width:104px;">
        <div class="num">@Model.OverdueCount</div>
        <div class="lbl"><span class="dot" style="background:var(--warning-fg)"></span> Overdue</div>
      </div>
    </div>
  </div>

  <div class="toolbar">
    <div class="search">
      <partial name="Components/_Icon" model="@("search")" />
      <input id="kanban-search" placeholder="Search lenders…" autocomplete="off" />
    </div>
    <div class="seg" data-filter="phase">
      <button type="button" aria-pressed="true" data-value="all">All phases</button>
      <button type="button" data-value="UAT">UAT</button>
      <button type="button" data-value="Production">Production</button>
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
    <button id="kanban-blocked-only" class="chip-toggle" type="button" aria-pressed="false">
      <span class="dot"></span> Blocked only
    </button>
    <button id="kanban-clear" class="btn btn--ghost btn--sm" type="button">
      <partial name="Components/_Icon" model="@("x")" /> Clear
    </button>
    <a href="/Lenders/Create" class="btn btn--primary btn--sm" style="margin-left:auto;">+ Add lender</a>
  </div>
</div>

<div class="board">
  @{
    var statusOrder = new[] { RunStatus.NotStarted, RunStatus.InProgress, RunStatus.Blocked, RunStatus.Completed, RunStatus.Cancelled };
  }
  @foreach (var status in statusOrder)
  {
    var bucket = Model.Cards
        .Where(c => c.Status == status)
        .OrderBy(c => c.IsBlocked ? 0 : (c.IsOverdue ? 1 : 2))
        .ThenBy(c => c.LenderName)
        .ToList();
    var tone = status switch
    {
        RunStatus.NotStarted => "neutral",
        RunStatus.InProgress => "info",
        RunStatus.Blocked => "danger",
        RunStatus.Completed => "success",
        RunStatus.Cancelled => "muted",
        _ => "neutral"
    };
    var label = status switch
    {
        RunStatus.NotStarted => "Not Started",
        RunStatus.InProgress => "In Progress",
        _ => status.ToString()
    };
    var emptyText = status == RunStatus.Blocked ? "Nothing blocked — all clear" : "No runs in this column";
    var emptyIcon = status == RunStatus.Blocked ? "shield" : "inbox";

    <div class="column" data-status="@status">
      <div class="column-head tone-@tone">
        <span class="dot"></span>
        <span class="column-title">@label</span>
        <span class="column-count">@bucket.Count</span>
      </div>
      <div class="column-body">
        @if (bucket.Count == 0)
        {
          <div class="column-empty">
            <partial name="Components/_Icon" model="@emptyIcon" />
            <div>@emptyText</div>
          </div>
        }
        else
        {
          foreach (var card in bucket)
          {
            <partial name="Components/_KanbanCard" model="card" />
          }
        }
        <div class="column-empty column-empty-filtered" hidden>
          <partial name="Components/_Icon" model="@("inbox")" />
          <div>No matches</div>
        </div>
      </div>
    </div>
  }
</div>

@section Scripts {
  <script src="~/js/kanban.js" asp-append-version="true"></script>
}
```

- [ ] **Step 4: Create `wwwroot/js/kanban.js`**

```js
(function () {
  const state = { search: '', phase: 'all', owner: 'all', pipeline: 'all', blockedOnly: false };

  function apply() {
    const q = state.search.trim().toLowerCase();
    document.querySelectorAll('.column').forEach(function (col) {
      const cards = col.querySelectorAll('.kcard');
      let visible = 0;
      cards.forEach(function (card) {
        let show = true;
        if (q && card.dataset.name.indexOf(q) === -1) show = false;
        if (show && state.phase !== 'all' && card.dataset.phase !== state.phase) show = false;
        if (show && state.owner !== 'all' && card.dataset.owner !== state.owner) show = false;
        if (show && state.pipeline !== 'all' && card.dataset.lenderStatus !== state.pipeline) show = false;
        if (show && state.blockedOnly && card.dataset.blocked !== 'true') show = false;
        card.classList.toggle('is-hidden', !show);
        if (show) visible += 1;
      });
      const emptyOrig = col.querySelector('.column-empty:not(.column-empty-filtered)');
      const emptyFiltered = col.querySelector('.column-empty-filtered');
      if (emptyOrig) emptyOrig.hidden = visible > 0 || cards.length === 0;
      if (emptyFiltered) emptyFiltered.hidden = !(visible === 0 && cards.length > 0);
    });
    const countEls = document.querySelectorAll('.column');
    countEls.forEach(function (col) {
      const visible = col.querySelectorAll('.kcard:not(.is-hidden)').length;
      const counter = col.querySelector('.column-count');
      if (counter) counter.textContent = visible;
    });
  }

  function init() {
    const search = document.getElementById('kanban-search');
    if (search) search.addEventListener('input', function (e) { state.search = e.target.value; apply(); });

    const seg = document.querySelector('.seg[data-filter="phase"]');
    if (seg) {
      seg.addEventListener('click', function (e) {
        const btn = e.target.closest('button');
        if (!btn) return;
        seg.querySelectorAll('button').forEach(function (b) { b.setAttribute('aria-pressed', 'false'); });
        btn.setAttribute('aria-pressed', 'true');
        state.phase = btn.dataset.value;
        apply();
      });
    }

    const owner = document.getElementById('kanban-owner');
    if (owner) owner.addEventListener('change', function (e) { state.owner = e.target.value; apply(); });

    const pipeline = document.getElementById('kanban-pipeline');
    if (pipeline) pipeline.addEventListener('change', function (e) { state.pipeline = e.target.value; apply(); });

    const blocked = document.getElementById('kanban-blocked-only');
    if (blocked) blocked.addEventListener('click', function () {
      state.blockedOnly = !state.blockedOnly;
      blocked.setAttribute('aria-pressed', state.blockedOnly ? 'true' : 'false');
      apply();
    });

    const clear = document.getElementById('kanban-clear');
    if (clear) clear.addEventListener('click', function () {
      state.search = ''; state.phase = 'all'; state.owner = 'all'; state.pipeline = 'all'; state.blockedOnly = false;
      if (search) search.value = '';
      if (seg) {
        seg.querySelectorAll('button').forEach(function (b) { b.setAttribute('aria-pressed', b.dataset.value === 'all' ? 'true' : 'false'); });
      }
      if (owner) owner.value = 'all';
      if (pipeline) pipeline.value = 'all';
      if (blocked) blocked.setAttribute('aria-pressed', 'false');
      apply();
    });

    apply();
  }

  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init);
  else init();
})();
```

- [ ] **Step 5: Build + run tests**

Run: `dotnet build`
Expected: succeeds. CS0618 warning from v0.2 T4 may still appear — expected, pre-existing.

Run: `dotnet test`
Expected: **92/92 passing** (no new tests; this slice is UI).

- [ ] **Step 6: Commit**

```bash
git add MortgageLaw.EdcTracker/Pages/Shared/Components/_KanbanCard.cshtml MortgageLaw.EdcTracker/wwwroot/js/kanban.js MortgageLaw.EdcTracker/Pages/Index.cshtml MortgageLaw.EdcTracker/Pages/Index.cshtml.cs
git commit -m "feat: rebuild Index dashboard as Kanban board"
```

---

### Task 5: README + v1.0a-visual-shell tag

**Files:**
- Modify: `README.md`

This task has no manual smoke step inside the subagent flow. The user will smoke-test against the mock after the tag lands.

- [ ] **Step 1: Append v1.0a section to `README.md`**

Append after the existing "Detail page sub-step rollup (v0.6)" section:

```markdown
## Visual shell + Kanban dashboard (v1.0a)

The Dashboard (`/`) is now a 5-column Kanban board styled to match the design handoff at `C:\Users\Wendell.Richards\Downloads\edc integration\design_handoff_edc_tracker\`.

- Columns: **Not Started · In Progress · Blocked · Completed · Cancelled**. Each card represents one lender's latest run.
- Filters (live, client-side): name search, phase (All / UAT / Production), owner, pipeline stage (`LenderStatus`), and a "Blocked only" toggle.
- Light/dark theme toggle in the top bar; preference persists via cookie.
- Card model + run-status derivation are ported from `model.js` to `Services/CardModelProjection.cs` and unit-tested (`tests/EdcTracker.Tests/CardModelProjectionTests.cs`).

### Deferred to follow-up slices

- **v1.0b — restyle remaining pages.** Detail / Step / EmailDraft / Credentials / Create still use leftover Pico-era markup and will look stylistically inconsistent until restyled.
- **v1.0c — SLA-based due dates, `IsOverdue` flag, audit timeline humanization, `AuditEventType` enum.**
- **Sub-step templates (v0.7)** — spec and plan are shelved at commits `9fa3f03` / `98f70b5`, pickable at any time.
- Drag-drop column override and SignalR live auto-move are intentionally not implemented.
```

- [ ] **Step 2: Final build + test pass**

Run: `dotnet build`
Expected: succeeds.

Run: `dotnet test`
Expected: 92/92 passing.

- [ ] **Step 3: Commit + tag**

```bash
git add README.md
git commit -m "docs: README v1.0a visual shell + Kanban section"
git tag v1.0a-visual-shell
```

- [ ] **Step 4: Verify the tag**

Run: `git tag -l v1.0a-visual-shell; git show v1.0a-visual-shell --no-patch --format="%H %s"`
Expected: outputs `v1.0a-visual-shell` and the most recent commit's SHA + subject (`docs: README v1.0a visual shell + Kanban section`).

---

## Self-review notes

- **Spec coverage:** every section of the spec maps to a task.
  - §1 (scope: drop styles, fonts, theme toggle, shell, projection, partials, kanban index) → Tasks 1-4.
  - §2 (file inventory) → matches Tasks 1-4.
  - §3 (CardModel shape) → Task 1.
  - §4 (projection logic) → Task 1 (with `BuildCardModel` body fully written, including the "no runs" branch).
  - §5 (layout shell) → Task 2 Step 4.
  - §6 (theme toggle) → Task 2 Step 3.
  - §7 (kanban.js) → Task 4 Step 4.
  - §8 (IndexModel rewrite) → Task 4 Step 2. Plan corrects the spec where it implied `lender.Runs` nav existed; it does not, so the IndexModel loads runs separately and groups them client-side.
  - §9 (Index view shape) → Task 4 Step 3.
  - §10 (partials) → Task 3.
  - §11 (tests) → Task 1 (12 tests, covering 4 of 5 RunStatus branches; Cancelled branch not testable via public API and called out below).
  - §12 (error handling — none) → respected.
  - §13 (migration/deployment) → no NuGet, no migration; tag in Task 5.
- **Placeholder scan:** zero TBD/TODO. Every step shows verbatim code or commands.
- **Type consistency:**
  - `CardModel(Guid LenderId, string LenderName, LenderStatus LenderStatus, Guid? RunId, EnvironmentType? Phase, RunStatus Status, ProgressInfo Progress, StepSummary? CurrentStep, OwnerRole? Owner, DateTime? Due, bool IsBlocked, bool IsOverdue, string? BlockerReason, bool HasPriorRun)` — used identically in Task 1 (definition), Task 4 Step 1 (KanbanCard partial), and Task 4 Step 2 (IndexModel).
  - `ProgressInfo(int Done, int Total, int Pct)` and `StepSummary(int SequenceNumber, string DisplayName)` consistent across Task 1 and Task 4.
  - Partial paths are `Components/_X` (no leading slash, no `.cshtml` extension), consistent across Task 3 and Task 4.
  - `_ProgressBar` model tuple `(int Pct, bool IsComplete, bool IsBlocked)` — consistent between Task 3 Step 5 and Task 4 Step 1.
- **Known testability gap:** `OnboardingRun.Cancel()` doesn't exist, so the `Cancelled` branch of `DeriveRunStatus` isn't tested via the public API. The branch is one line (`if (run.Status == RunStatus.Cancelled) return RunStatus.Cancelled;`) and is covered by inspection. If a future slice adds a `Cancel()` method, add the missing test then.
- **Cadence:** 5 tasks + 1 tag = 6 atomic commits. Same shape as v0.5 (medium-large slice).
- **Tag name:** `v1.0a-visual-shell` (consistent with `v0.1-spine` … `v0.6-detail-rollup`).
