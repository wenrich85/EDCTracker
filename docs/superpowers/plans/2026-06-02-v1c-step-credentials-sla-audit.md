# v1.0c — Step + Credentials Restyle + SLA + Audit Timeline — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Restyle the last two visually-inconsistent pages (Step + Credentials) and add three mock-borrowed behaviors: SLA-based due dates with `IsOverdue` derivation, `AuditEventType` enum (replaces freeform `WorkflowStepEvent.EventType` string), and humanized audit timeline on the Step page.

**Architecture:** Mostly additive. The `AuditEventType` enum extends to cover all 12 currently-emitted event types (4 mock-defined + 6 sub-step + 2 attachment) so the refactor doesn't break v0.5 sub-step / attachment audit emission. A single data-migration UPDATE renames legacy `"ProbeRun"` rows to `"TokenProbe"`. All other CSS classes the new pages need are already shipped.

**Tech Stack:** .NET 9, ASP.NET Core Razor Pages, EF Core 9 + SQLite, xUnit + FluentAssertions. No new NuGet, no DI changes.

Spec: `docs/superpowers/specs/2026-06-02-v1c-step-credentials-sla-audit-design.md`.

Branch is `master`. Targeted `git add` only. Existing baseline: **93/93 tests passing** at `8cdde09` (`v1.0b-detail-create-restyle`) + `548f2be` hotfix.

---

### Task 1: 9 new icons added to `_Icon.cshtml`

**Files:**
- Modify: `MortgageLaw.EdcTracker/Pages/Shared/Components/_Icon.cshtml` (add 9 cases)

- [ ] **Step 1: Open `_Icon.cshtml` and add 9 new `case` arms after the existing `case "gear":` arm (or after the last existing case — order inside the switch is irrelevant)**

```csharp
    case "play":
        <svg viewBox="0 0 24 24" width="12" height="12" fill="none" stroke="@stroke" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><polygon points="6 4 20 12 6 20 6 4"/></svg>
        break;
    case "eye":
        <svg viewBox="0 0 24 24" width="14" height="14" fill="none" stroke="@stroke" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M1 12s4-7 11-7 11 7 11 7-4 7-11 7-11-7-11-7z"/><circle cx="12" cy="12" r="3"/></svg>
        break;
    case "refresh":
        <svg viewBox="0 0 24 24" width="14" height="14" fill="none" stroke="@stroke" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><polyline points="23 4 23 10 17 10"/><polyline points="1 20 1 14 7 14"/><path d="M3.51 9a9 9 0 0 1 14.85-3.36L23 10M1 14l4.64 4.36A9 9 0 0 0 20.49 15"/></svg>
        break;
    case "lock":
        <svg viewBox="0 0 24 24" width="14" height="14" fill="none" stroke="@stroke" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><rect x="3" y="11" width="18" height="11" rx="2"/><path d="M7 11V7a5 5 0 0 1 10 0v4"/></svg>
        break;
    case "paperclip":
        <svg viewBox="0 0 24 24" width="14" height="14" fill="none" stroke="@stroke" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M21.44 11.05l-9.19 9.19a6 6 0 0 1-8.49-8.49l9.19-9.19a4 4 0 0 1 5.66 5.66l-9.2 9.19a2 2 0 0 1-2.83-2.83l8.49-8.48"/></svg>
        break;
    case "download":
        <svg viewBox="0 0 24 24" width="14" height="14" fill="none" stroke="@stroke" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4"/><polyline points="7 10 12 15 17 10"/><line x1="12" y1="15" x2="12" y2="3"/></svg>
        break;
    case "file":
        <svg viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="@stroke" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M13 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V9z"/><polyline points="13 2 13 9 20 9"/></svg>
        break;
    case "send":
        <svg viewBox="0 0 24 24" width="14" height="14" fill="none" stroke="@stroke" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><line x1="22" y1="2" x2="11" y2="13"/><polygon points="22 2 15 22 11 13 2 9 22 2"/></svg>
        break;
    case "edit":
        <svg viewBox="0 0 24 24" width="14" height="14" fill="none" stroke="@stroke" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M11 4H4a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h14a2 2 0 0 0 2-2v-7"/><path d="M18.5 2.5a2.121 2.121 0 0 1 3 3L12 15l-4 1 1-4 9.5-9.5z"/></svg>
        break;
```

`edit` happens to use the same paths as `note` — that's intentional. `note` is sized for the inline step-table badge (14×14); `edit` is the button icon (also 14×14 in this case).

- [ ] **Step 2: Build + tests**

Run from `C:\Users\Wendell.Richards\Documents\Claude\Projects\EDC Integration`: `dotnet build`
Expected: succeeds. Pre-existing CS0618 warning is expected.

Run: `dotnet test`
Expected: 93/93 passing.

- [ ] **Step 3: Commit**

```bash
git add MortgageLaw.EdcTracker/Pages/Shared/Components/_Icon.cshtml
git commit -m "feat: 9 new icons for v1.0c (play/eye/refresh/lock/paperclip/download/file/send/edit)"
```

---

### Task 2: `AuditEventType` enum + entity / service refactor + migration

This is the highest-risk task. Strict TDD posture is impractical (the enum replaces a string property, so the change has to happen everywhere at once or nothing compiles). Approach: change the type, update every call site, run the test suite, fix any remaining literals until 93/93 stays green.

**Files modified (8):**
- `MortgageLaw.EdcTracker/Models/Enums.cs`
- `MortgageLaw.EdcTracker/Models/WorkflowStepEvent.cs`
- `MortgageLaw.EdcTracker/Models/WorkflowStep.cs`
- `MortgageLaw.EdcTracker/Models/OnboardingRun.cs`
- `MortgageLaw.EdcTracker/Services/WorkflowService.cs`
- `MortgageLaw.EdcTracker/Services/EncompassProbeService.cs`
- `MortgageLaw.EdcTracker/Services/AttachmentService.cs`
- `MortgageLaw.EdcTracker/Pages/Lenders/Credentials.cshtml.cs`
- `tests/EdcTracker.Tests/EncompassProbeServiceTests.cs`
- `tests/EdcTracker.Tests/AttachmentServiceTests.cs`

**Files created:**
- `MortgageLaw.EdcTracker/Migrations/<ts>_AddAuditEventType.cs` (generated by `dotnet-ef` then manually edited)
- `MortgageLaw.EdcTracker/Migrations/<ts>_AddAuditEventType.Designer.cs` (generated)
- `MortgageLaw.EdcTracker/Migrations/AppDbContextModelSnapshot.cs` (regenerated)

- [ ] **Step 1: Add the enum to `Models/Enums.cs`**

Append after the existing enums:

```csharp
public enum AuditEventType
{
    StatusChanged = 1,
    OwnerChanged = 2,
    NoteAdded = 3,
    TokenProbe = 4,

    SubStepAdded = 10,
    SubStepRenamed = 11,
    SubStepOwnerChanged = 12,
    SubStepStatusChanged = 13,
    SubStepNoteAdded = 14,
    SubStepDeleted = 15,

    AttachmentUploaded = 20,
    AttachmentDeleted = 21,
}
```

- [ ] **Step 2: Update `Models/WorkflowStepEvent.cs`**

```csharp
namespace MortgageLaw.EdcTracker.Models;

public class WorkflowStepEvent
{
    public long Id { get; private set; }
    public Guid WorkflowStepId { get; private set; }
    public ActorType ActorType { get; private set; }
    public AuditEventType EventType { get; private set; }
    public string PayloadJson { get; private set; } = "";
    public DateTime OccurredUtc { get; private set; } = DateTime.UtcNow;

    private WorkflowStepEvent() { }

    internal static WorkflowStepEvent Create(Guid stepId, ActorType actor, AuditEventType eventType, string payloadJson)
        => new() { WorkflowStepId = stepId, ActorType = actor, EventType = eventType, PayloadJson = payloadJson };
}
```

- [ ] **Step 3: Update `Models/WorkflowStep.cs`**

Three internal emission sites + the public `AppendSystemEvent` signature.

Replace line 58 (inside `TransitionTo`):
```csharp
_events.Add(WorkflowStepEvent.Create(Id, actor, AuditEventType.StatusChanged, $"{{\"from\":\"{from}\",\"to\":\"{newStatus}\"}}"));
```

Replace line 66 (inside `AppendNote`):
```csharp
_events.Add(WorkflowStepEvent.Create(Id, actor, AuditEventType.NoteAdded, $"{{\"length\":{note.Trim().Length}}}"));
```

Replace line 72 (inside `Reassign`):
```csharp
_events.Add(WorkflowStepEvent.Create(Id, actor, AuditEventType.OwnerChanged, $"{{\"to\":\"{owner}\"}}"));
```

Replace the `AppendSystemEvent` method (line 75-79):
```csharp
public void AppendSystemEvent(AuditEventType eventType, string payloadJson)
{
    _events.Add(WorkflowStepEvent.Create(Id, ActorType.System, eventType, payloadJson ?? ""));
}
```

The string-validation guard that was there (`if (string.IsNullOrWhiteSpace(eventType)) throw …`) is no longer needed — the enum itself enforces a valid value.

- [ ] **Step 4: Update `Models/OnboardingRun.cs`**

Replace the existing `AppendStepSystemEvent` method (line 60-62):
```csharp
public void AppendStepSystemEvent(Guid stepId, AuditEventType eventType, string payloadJson)
    => (_steps.FirstOrDefault(s => s.Id == stepId) ?? throw new WorkflowException("Step not found."))
        .AppendSystemEvent(eventType, payloadJson);
```

- [ ] **Step 5: Update `Services/WorkflowService.cs`**

Change the `AddSystemEventAsync` signature and 6 sub-step call sites.

At line ~70 — change the signature:
```csharp
public async Task AddSystemEventAsync(Guid stepId, AuditEventType eventType, string payloadJson)
{
    var step = await _db.Steps.FindAsync(stepId) ?? throw new WorkflowException("Step not found.");
    step.AppendSystemEvent(eventType, payloadJson);
    await _db.SaveChangesAsync();
}
```

At the 6 sub-step call sites — replace each string literal with the enum constant:
- Line 89: `"SubStepAdded"` → `AuditEventType.SubStepAdded`
- Line 99: `"SubStepRenamed"` → `AuditEventType.SubStepRenamed`
- Line 107: `"SubStepOwnerChanged"` → `AuditEventType.SubStepOwnerChanged`
- Line 124: `"SubStepStatusChanged"` → `AuditEventType.SubStepStatusChanged`
- Line 134: `"SubStepNoteAdded"` → `AuditEventType.SubStepNoteAdded`
- Line 147: `"SubStepDeleted"` → `AuditEventType.SubStepDeleted`

- [ ] **Step 6: Update `Services/EncompassProbeService.cs`**

At line 93:
```csharp
await _wf.AddSystemEventAsync(step.Id, AuditEventType.TokenProbe, payload);
```

If there's a `using MortgageLaw.EdcTracker.Models;` already in the file, the enum resolves. Otherwise add the using directive.

- [ ] **Step 7: Update `Services/AttachmentService.cs`**

At line 89:
```csharp
await _wf.AddSystemEventAsync(stepId, AuditEventType.AttachmentUploaded, payload);
```

At line 134:
```csharp
await _wf.AddSystemEventAsync(parentStepId, AuditEventType.AttachmentDeleted, payload);
```

- [ ] **Step 8: Update `Pages/Lenders/Credentials.cshtml.cs`**

At line 90, change the LINQ predicate:
```csharp
where e.EventType == AuditEventType.TokenProbe
```

- [ ] **Step 9: Update existing tests that reference event-type strings**

In `tests/EdcTracker.Tests/EncompassProbeServiceTests.cs`:
- Line 114, 116 (twice), 150, 178: `e.EventType == "ProbeRun"` → `e.EventType == AuditEventType.TokenProbe`
- Line 198: `e.EventType == "ProbeRun"` → `e.EventType == AuditEventType.TokenProbe`
- Add `using MortgageLaw.EdcTracker.Models;` if not already present.

In `tests/EdcTracker.Tests/AttachmentServiceTests.cs`:
- Line 139: `e.EventType == "AttachmentUploaded"` → `e.EventType == AuditEventType.AttachmentUploaded`
- Line 217: `e.EventType == "AttachmentDeleted"` → `e.EventType == AuditEventType.AttachmentDeleted`

- [ ] **Step 10: Build to verify everything compiles**

Run: `dotnet build`
Expected: succeeds. Pre-existing CS0618 warning is expected. If new compile errors appear, the affected file likely has another reference to the old string EventType — search for `EventType ==` and `EventType =` in the codebase and update.

- [ ] **Step 11: Generate the migration**

Run: `dotnet tool run dotnet-ef migrations add AddAuditEventType --project MortgageLaw.EdcTracker`
Expected: three new migration files created. The auto-generated `Up()` will be empty or contain only EF-detected schema changes (likely none, since the column type stays TEXT).

- [ ] **Step 12: Edit the migration to add the data-fix SQL**

Open `MortgageLaw.EdcTracker/Migrations/<ts>_AddAuditEventType.cs`. Edit the `Up()` method to include the legacy-value rename at the **top** (before any other operations):

```csharp
protected override void Up(MigrationBuilder migrationBuilder)
{
    migrationBuilder.Sql("UPDATE WorkflowStepEvents SET EventType = 'TokenProbe' WHERE EventType = 'ProbeRun';");

    // ... any EF-generated operations stay here (likely empty)
}

protected override void Down(MigrationBuilder migrationBuilder)
{
    // ... any EF-generated operations stay here (likely empty)

    migrationBuilder.Sql("UPDATE WorkflowStepEvents SET EventType = 'ProbeRun' WHERE EventType = 'TokenProbe';");
}
```

If EF generated no operations, the only content of `Up()` / `Down()` is the SQL block above.

- [ ] **Step 13: Run tests**

Run: `dotnet test`
Expected: **93/93 passing**. The migration ran against the test DBs (each test creates a fresh SQLite file and calls `Migrate()` per the v0.1 pattern), so the rename applied to empty event tables — a no-op. Passing tests confirm the enum refactor is intact across both runtime and EF roundtrip.

- [ ] **Step 14: Commit**

```bash
git add MortgageLaw.EdcTracker/Models/Enums.cs MortgageLaw.EdcTracker/Models/WorkflowStepEvent.cs MortgageLaw.EdcTracker/Models/WorkflowStep.cs MortgageLaw.EdcTracker/Models/OnboardingRun.cs MortgageLaw.EdcTracker/Services/WorkflowService.cs MortgageLaw.EdcTracker/Services/EncompassProbeService.cs MortgageLaw.EdcTracker/Services/AttachmentService.cs MortgageLaw.EdcTracker/Pages/Lenders/Credentials.cshtml.cs MortgageLaw.EdcTracker/Migrations/ tests/EdcTracker.Tests/EncompassProbeServiceTests.cs tests/EdcTracker.Tests/AttachmentServiceTests.cs
git commit -m "feat: AuditEventType enum replaces freeform EventType string + ProbeRun rename migration"
```

---

### Task 3: SLA + IsOverdue derivations + Kanban/Detail/Index consumption

**Files:**
- Modify: `MortgageLaw.EdcTracker/Services/CardModelProjection.cs`
- Create: `tests/EdcTracker.Tests/CardModelProjectionSlaTests.cs`
- Modify: `MortgageLaw.EdcTracker/Pages/Index.cshtml.cs`
- Modify: `MortgageLaw.EdcTracker/Pages/Lenders/Detail.cshtml`
- Modify: `MortgageLaw.EdcTracker/Pages/Shared/Components/_KanbanCard.cshtml`

- [ ] **Step 1: Write the failing SLA tests**

Create `tests/EdcTracker.Tests/CardModelProjectionSlaTests.cs`:

```csharp
using FluentAssertions;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class CardModelProjectionSlaTests
{
    private static OnboardingRun MakeRun(int stepCount = 3, OwnerRole owner = OwnerRole.MortgageLaw)
    {
        var defs = Enumerable.Range(1, stepCount).Select(i => ($"key_{i}", $"Step {i}", owner));
        return OnboardingRun.Create(Guid.NewGuid(), EnvironmentType.UAT, Guid.NewGuid(), 1, defs);
    }

    [Fact]
    public void DueDate_null_for_NotStarted_step()
    {
        var run = MakeRun();
        var step = run.Steps[0];
        CardModelProjection.DueDateForStep(step, DateTime.UtcNow).Should().BeNull();
    }

    [Fact]
    public void DueDate_null_for_Completed_step()
    {
        var run = MakeRun(stepCount: 2);
        run.Start();
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Completed, ActorType.User);
        CardModelProjection.DueDateForStep(run.Steps[0], DateTime.UtcNow).Should().BeNull();
    }

    [Fact]
    public void DueDate_5_days_from_StartedUtc_for_InProgress()
    {
        var run = MakeRun();
        run.Start();
        var step = run.Steps[0];
        var due = CardModelProjection.DueDateForStep(step, DateTime.UtcNow);
        due.Should().NotBeNull();
        due!.Value.Should().BeCloseTo(step.StartedUtc!.Value.AddDays(5), TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void DueDate_6_days_from_StartedUtc_for_Blocked()
    {
        var run = MakeRun();
        run.Start();
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Blocked, ActorType.User, blockerReason: "x");
        var step = run.Steps[0];
        var due = CardModelProjection.DueDateForStep(step, DateTime.UtcNow);
        due.Should().NotBeNull();
        due!.Value.Should().BeCloseTo(step.StartedUtc!.Value.AddDays(6), TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void DueDate_10_days_from_StartedUtc_for_Waiting()
    {
        // Status Waiting is auto-set when a non-MortgageLaw owned step is advanced to InProgress;
        // here we exercise the SLA table directly by mutating into Waiting via a Block→Waiting transition.
        var run = MakeRun();
        run.Start();
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Blocked, ActorType.User, blockerReason: "x");
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Waiting, ActorType.User);
        var step = run.Steps[0];
        var due = CardModelProjection.DueDateForStep(step, DateTime.UtcNow);
        due.Should().NotBeNull();
        due!.Value.Should().BeCloseTo(step.StartedUtc!.Value.AddDays(10), TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void IsOverdue_true_when_due_in_past_and_active()
    {
        var run = MakeRun();
        run.Start();
        var step = run.Steps[0];
        var future = step.StartedUtc!.Value.AddDays(6);  // 1 day past +5d SLA
        CardModelProjection.IsOverdue(step, future).Should().BeTrue();
    }

    [Fact]
    public void IsOverdue_false_when_Completed_even_if_past_due()
    {
        var run = MakeRun(stepCount: 2);
        run.Start();
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Completed, ActorType.User);
        var step = run.Steps[0];
        var future = DateTime.UtcNow.AddDays(100);
        CardModelProjection.IsOverdue(step, future).Should().BeFalse();
    }
}
```

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test --filter "FullyQualifiedName~CardModelProjectionSlaTests"`
Expected: 7 compile errors / failures — `DueDateForStep` and `IsOverdue` don't exist.

- [ ] **Step 3: Add SLA functions to `CardModelProjection.cs`**

Add inside the static class, after the existing `Progress` method:

```csharp
private static readonly HashSet<StepStatus> Active = new()
{
    StepStatus.InProgress, StepStatus.Waiting, StepStatus.Blocked,
};

public static DateTime? DueDateForStep(WorkflowStep step, DateTime now)
{
    if (Terminal.Contains(step.Status)) return null;
    if (step.Status == StepStatus.NotStarted) return null;
    if (step.StartedUtc is null) return null;
    var days = step.Status switch
    {
        StepStatus.Waiting => 10,
        StepStatus.Blocked => 6,
        _ => 5,
    };
    return step.StartedUtc.Value.AddDays(days);
}

public static bool IsOverdue(WorkflowStep step, DateTime now)
{
    var due = DueDateForStep(step, now);
    return due is not null && Active.Contains(step.Status) && due.Value < now;
}
```

- [ ] **Step 4: Update `BuildCardModel` to populate `Due` + `IsOverdue`**

Modify the existing method. Inside the `runs.Count > 0` branch, after `var current = CurrentStep(latest);`:

```csharp
var now = DateTime.UtcNow;
var due = DueDateForStep(current, now);
var isOverdue = IsOverdue(current, now);
```

Then in the final `return new CardModel(...)` call, replace `Due: null` with `Due: due` and `IsOverdue: false` with `IsOverdue: isOverdue`.

- [ ] **Step 5: Update `Pages/Index.cshtml.cs`**

Replace `OverdueCount = 0; // v1.0c` with:

```csharp
OverdueCount = Cards.Count(c => c.IsOverdue && !c.IsBlocked);
```

- [ ] **Step 6: Update `_KanbanCard.cshtml` to render real due date**

Find the existing footer block:
```html
<span class="kcard-due">
    <partial name="Components/_Icon" model="@("calendar")" />
    Unscheduled
</span>
```

Replace with:
```html
<span class="kcard-due @(Model.IsOverdue ? "overdue" : "")">
    <partial name="Components/_Icon" model="@("calendar")" />
    @if (Model.Due is not null) { @Model.Due.Value.ToString("MMM d") }
    else { <span>Unscheduled</span> }
</span>
```

The "Overdue" flag chip block (already present, conditional on `Model.IsOverdue && !Model.IsBlocked`) starts firing automatically now that `IsOverdue` is no longer hardcoded false.

- [ ] **Step 7: Update `Detail.cshtml` steps table to show per-step due dates**

Find the existing `<td class="step-due">—</td>` line in the steps table foreach loop. Replace with this block (place it after the `var ratio = Model.SubStepRatioFor(s.Id);` and `var isCurrent = ...;` variable declarations, then use the values):

```html
@{
    var stepDue = CardModelProjection.DueDateForStep(s, DateTime.UtcNow);
    var stepOverdue = CardModelProjection.IsOverdue(s, DateTime.UtcNow);
}
```

And replace the `<td class="step-due">—</td>` with:
```html
<td class="step-due @(stepOverdue ? "overdue" : "")">@(stepDue?.ToString("MMM d") ?? "—")</td>
```

The `@using MortgageLaw.EdcTracker.Services` directive at the top of `Detail.cshtml` is already present from v1.0b.

- [ ] **Step 8: Run tests**

Run: `dotnet test`
Expected: **100/100 passing** (93 prior + 7 new SLA tests).

- [ ] **Step 9: Commit**

```bash
git add MortgageLaw.EdcTracker/Services/CardModelProjection.cs MortgageLaw.EdcTracker/Pages/Index.cshtml.cs MortgageLaw.EdcTracker/Pages/Lenders/Detail.cshtml MortgageLaw.EdcTracker/Pages/Shared/Components/_KanbanCard.cshtml tests/EdcTracker.Tests/CardModelProjectionSlaTests.cs
git commit -m "feat: SLA-based DueDateForStep + IsOverdue + surface on Kanban/Detail/Index"
```

---

### Task 4: Audit timeline humanizer + tests

**Files:**
- Modify: `MortgageLaw.EdcTracker/Services/CardModelProjection.cs`
- Create: `tests/EdcTracker.Tests/AuditTimelineTests.cs`

- [ ] **Step 1: Write the failing tests**

Create `tests/EdcTracker.Tests/AuditTimelineTests.cs`:

```csharp
using FluentAssertions;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class AuditTimelineTests
{
    private static OnboardingRun MakeRun(int stepCount = 2, OwnerRole owner = OwnerRole.MortgageLaw)
    {
        var defs = Enumerable.Range(1, stepCount).Select(i => ($"key_{i}", $"Step {i}", owner));
        return OnboardingRun.Create(Guid.NewGuid(), EnvironmentType.UAT, Guid.NewGuid(), 1, defs);
    }

    [Fact]
    public void NotStarted_step_returns_empty_timeline()
    {
        var run = MakeRun();
        var items = CardModelProjection.AuditTimeline(run.Steps[0]);
        items.Should().BeEmpty();
    }

    [Fact]
    public void Started_step_emits_Step_started_item()
    {
        var run = MakeRun();
        run.Start();
        var items = CardModelProjection.AuditTimeline(run.Steps[0]);
        items.Should().Contain(i => i.Text == "Step started" && i.Icon == "play");
    }

    [Fact]
    public void StatusChanged_event_humanized_with_from_to()
    {
        var run = MakeRun();
        run.Start();
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Blocked, ActorType.User, blockerReason: "auth");
        var items = CardModelProjection.AuditTimeline(run.Steps[0]);
        items.Should().Contain(i => i.Text.Contains("Status changed") && i.Text.Contains("Blocked"));
    }

    [Fact]
    public void OwnerChanged_event_humanized_with_to()
    {
        var run = MakeRun();
        run.Start();
        run.ReassignStep(run.Steps[0].Id, OwnerRole.ICEEncompass, ActorType.User);
        var items = CardModelProjection.AuditTimeline(run.Steps[0]);
        items.Should().Contain(i => i.Text.Contains("Owner reassigned") && i.Text.Contains("ICEEncompass"));
    }

    [Fact]
    public void NoteAdded_event_humanized()
    {
        var run = MakeRun();
        run.Start();
        run.AppendStepNote(run.Steps[0].Id, "hello world", ActorType.User);
        var items = CardModelProjection.AuditTimeline(run.Steps[0]);
        items.Should().Contain(i => i.Text == "Note added" && i.Icon == "note");
    }

    [Fact]
    public void Completed_step_emits_Step_completed_item()
    {
        var run = MakeRun();
        run.Start();
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Completed, ActorType.User);
        var items = CardModelProjection.AuditTimeline(run.Steps[0]);
        items.Should().Contain(i => i.Text == "Step completed" && i.Icon == "check");
    }

    [Fact]
    public void Blocked_step_appends_blocker_item_with_reason()
    {
        var run = MakeRun();
        run.Start();
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Blocked, ActorType.User, blockerReason: "awaiting marketplace approval");
        var items = CardModelProjection.AuditTimeline(run.Steps[0]);
        items.Should().Contain(i => i.IsBlocker && i.Text == "awaiting marketplace approval");
    }

    [Fact]
    public void Timeline_sorted_chronologically()
    {
        var run = MakeRun();
        run.Start();
        Thread.Sleep(10);
        run.ReassignStep(run.Steps[0].Id, OwnerRole.ICEEncompass, ActorType.User);
        Thread.Sleep(10);
        run.AppendStepNote(run.Steps[0].Id, "note", ActorType.User);
        var items = CardModelProjection.AuditTimeline(run.Steps[0]);
        items.Select(i => i.When).Should().BeInAscendingOrder();
    }

    [Fact]
    public void TokenProbe_success_humanized_with_check_icon()
    {
        // Simulate: build a step with a TokenProbe event manually via the public AppendStepSystemEvent flow.
        var run = MakeRun();
        run.Start();
        run.AppendStepSystemEvent(run.Steps[0].Id, AuditEventType.TokenProbe, "{\"success\":true,\"env\":\"UAT\"}");
        var items = CardModelProjection.AuditTimeline(run.Steps[0]);
        items.Should().Contain(i => i.Icon == "check" && i.Text.Contains("Token probe succeeded"));
    }

    [Fact]
    public void TokenProbe_failure_humanized_with_alert_icon()
    {
        var run = MakeRun();
        run.Start();
        run.AppendStepSystemEvent(run.Steps[0].Id, AuditEventType.TokenProbe, "{\"success\":false,\"env\":\"Production\"}");
        var items = CardModelProjection.AuditTimeline(run.Steps[0]);
        items.Should().Contain(i => i.Icon == "alert" && i.Text.Contains("Token probe failed"));
    }
}
```

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test --filter "FullyQualifiedName~AuditTimelineTests"`
Expected: 10 failures — `AuditTimeline` method and `AuditTimelineItem` record don't exist.

- [ ] **Step 3: Add the humanizer to `CardModelProjection.cs`**

Add at the top of the file (after the existing using directives):
```csharp
using System.Text.Json;
```

Add inside the static class, after the existing methods:

```csharp
public record AuditTimelineItem(string Icon, string Text, string Actor, DateTime When, bool IsBlocker);

public static IReadOnlyList<AuditTimelineItem> AuditTimeline(WorkflowStep step)
{
    var items = new List<AuditTimelineItem>();

    if (step.StartedUtc is not null)
        items.Add(new AuditTimelineItem("play", "Step started", "A team member", step.StartedUtc.Value, false));

    foreach (var ev in step.Events)
        items.Add(Humanize(ev));

    if (step.CompletedUtc is not null)
        items.Add(new AuditTimelineItem("check", "Step completed", "A team member", step.CompletedUtc.Value, false));

    if (step.Status == StepStatus.Blocked && !string.IsNullOrEmpty(step.BlockerReason))
    {
        var firstEventWhen = step.Events.Count > 0 ? step.Events[0].OccurredUtc : (DateTime?)null;
        var when = firstEventWhen ?? step.StartedUtc;
        if (when is not null)
            items.Add(new AuditTimelineItem("alert", step.BlockerReason!, "A team member", when.Value, true));
    }

    var seen = new HashSet<string>();
    return items
        .Where(x => seen.Add($"{x.Text}|{x.When:O}"))
        .OrderBy(x => x.When)
        .ToList();
}

private static AuditTimelineItem Humanize(WorkflowStepEvent ev)
{
    var actor = ev.ActorType == ActorType.System ? "System" : "A team member";
    return ev.EventType switch
    {
        AuditEventType.StatusChanged => new AuditTimelineItem(
            "progress",
            $"Status changed from {ReadPayloadField(ev.PayloadJson, "from") ?? "?"} to {ReadPayloadField(ev.PayloadJson, "to") ?? "?"}",
            actor, ev.OccurredUtc, false),
        AuditEventType.OwnerChanged => new AuditTimelineItem(
            "user",
            $"Owner reassigned to {ReadPayloadField(ev.PayloadJson, "to") ?? "?"}",
            actor, ev.OccurredUtc, false),
        AuditEventType.NoteAdded => new AuditTimelineItem(
            "note", "Note added", actor, ev.OccurredUtc, false),
        AuditEventType.TokenProbe => HumanizeTokenProbe(ev, actor),
        _ => new AuditTimelineItem("circle", ev.EventType.ToString(), actor, ev.OccurredUtc, false),
    };
}

private static AuditTimelineItem HumanizeTokenProbe(WorkflowStepEvent ev, string actor)
{
    var success = ReadPayloadField(ev.PayloadJson, "success") == "true"
        || ReadPayloadField(ev.PayloadJson, "Success") == "True";
    var env = ReadPayloadField(ev.PayloadJson, "env") ?? ReadPayloadField(ev.PayloadJson, "Environment") ?? "";
    return new AuditTimelineItem(
        success ? "check" : "alert",
        $"Token probe {(success ? "succeeded" : "failed")}{(string.IsNullOrEmpty(env) ? "" : $" ({env})")}",
        "System", ev.OccurredUtc, false);
}

private static string? ReadPayloadField(string? json, string field)
{
    if (string.IsNullOrWhiteSpace(json)) return null;
    try
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.TryGetProperty(field, out var v))
            return v.ValueKind switch
            {
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.Null => null,
                _ => v.ToString(),
            };
    }
    catch { /* malformed payload → return null */ }
    return null;
}
```

- [ ] **Step 4: Run tests**

Run: `dotnet test`
Expected: **110/110 passing** (100 prior + 10 new).

- [ ] **Step 5: Commit**

```bash
git add MortgageLaw.EdcTracker/Services/CardModelProjection.cs tests/EdcTracker.Tests/AuditTimelineTests.cs
git commit -m "feat: humanized audit timeline + 10 unit tests"
```

---

### Task 5: Step page rewrite

**Files:**
- Modify: `MortgageLaw.EdcTracker/Pages/Lenders/Step.cshtml`
- Modify: `MortgageLaw.EdcTracker/Pages/Lenders/Step.cshtml.cs`

The new Step page keeps every existing form/handler. The visual change is large but functional behavior is preserved.

- [ ] **Step 1: Add `DueDate` + `IsOverdue` properties to `Step.cshtml.cs`**

Add the properties next to the existing ones:
```csharp
public DateTime? DueDate { get; private set; }
public bool IsOverdue { get; private set; }
```

In `OnGetAsync`, immediately after the `Step = step;` assignment line (and before the `Events = ...` line), add:
```csharp
var now = DateTime.UtcNow;
DueDate = CardModelProjection.DueDateForStep(step, now);
IsOverdue = CardModelProjection.IsOverdue(step, now);
```

- [ ] **Step 2: Replace `Step.cshtml`**

Replace the entire contents with:

```html
@page
@using MortgageLaw.EdcTracker.Models
@using MortgageLaw.EdcTracker.Services
@model MortgageLaw.EdcTracker.Pages.Lenders.StepModel
@{
    ViewData["Title"] = $"#{Model.Step.SequenceNumber} {Model.Step.DisplayName}";
    var stepNotTerminal = Model.Step.Status is not StepStatus.Completed and not StepStatus.Skipped;
    var allAttachments = Model.AttachmentsFor(null).Concat(Model.SubSteps.SelectMany(s => Model.AttachmentsFor(s.Id))).ToList();
    var timeline = CardModelProjection.AuditTimeline(Model.Step);
}

@functions {
    (string Tone, string Label, string IconName) StepStatusPill(StepStatus s) => s switch
    {
        StepStatus.NotStarted => ("neutral", "Not Started", "circle"),
        StepStatus.Waiting => ("warning", "Waiting", "clock"),
        StepStatus.InProgress => ("info", "In Progress", "progress"),
        StepStatus.Blocked => ("danger", "Blocked", "alert"),
        StepStatus.Completed => ("success", "Completed", "check"),
        StepStatus.Skipped => ("muted", "Skipped", "skip"),
        _ => ("neutral", s.ToString(), "circle")
    };

    string TimelineTone(string icon) => icon switch
    {
        "check" => "success",
        "alert" => "danger",
        "progress" or "play" => "info",
        _ => ""
    };
}

<div class="detail-wrap" style="max-width: 820px;">
    <p style="margin-bottom: var(--sp4);">
        <a href="/Lenders/Detail?id=@Model.Lender.Id" style="color: var(--text-3); font-size: 12px;">← Back to @Model.Lender.Name</a>
    </p>

    @if (TempData["Error"] is string err)
    {
        <div class="card" style="padding: 12px 16px; margin-bottom: var(--sp4); color: var(--danger-fg); background: var(--danger-bg); border-color: var(--danger-bd);">@err</div>
    }

    <div class="modal wide" style="position: static; box-shadow: var(--shadow-md); margin: 0;">
        <div class="sheet-head">
            <div style="flex: 1;">
                <div class="eyebrow" style="display: flex; gap: 8px; align-items: center; margin-bottom: 6px;">
                    <span class="mono">@Model.Lender.Name</span>
                    <partial name="Components/_PhaseBadge" model="Model.Run.EnvironmentType" />
                    <span>Step @Model.Step.SequenceNumber of @Model.Run.Steps.Count</span>
                </div>
                <div class="sh-title">@Model.Step.DisplayName</div>
                <div class="sh-sub mono" style="font-size: 11.5px;">Template: @Model.Step.TemplateStepKey</div>
            </div>
            <a class="btn btn--icon" href="/Lenders/Detail?id=@Model.Lender.Id" title="Close">
                <partial name="Components/_Icon" model="@("x")" />
            </a>
        </div>

        <div class="sheet-body">
            <div style="display: flex; gap: 10px; flex-wrap: wrap; margin-bottom: 18px; align-items: center;">
                <partial name="Components/_StatusPill" model="StepStatusPill(Model.Step.Status)" />
                <partial name="Components/_OwnerBadge" model="Model.Step.OwnerRole" />
                @if (Model.DueDate is not null)
                {
                    <span class="pill tone-@(Model.IsOverdue ? "warning" : "neutral")" style="font-size: 12.5px;">
                        <partial name="Components/_Icon" model="@("calendar")" />
                        @(Model.IsOverdue ? "Overdue — due " : "Due ")@Model.DueDate.Value.ToString("MMM d")
                    </span>
                }
            </div>

            @if (Model.Step.Status == StepStatus.Blocked && !string.IsNullOrWhiteSpace(Model.Step.BlockerReason))
            {
                <div class="blocker-callout" style="margin-bottom: 18px;">
                    <partial name="Components/_Icon" model="@("alert")" />
                    <div>
                        <strong>Blocked</strong>
                        @Model.Step.BlockerReason
                    </div>
                </div>
            }

            @if (stepNotTerminal)
            {
                <div style="display: flex; gap: 8px; flex-wrap: wrap; margin-bottom: 20px;">
                    <form method="post" asp-page-handler="Advance" asp-route-id="@Model.Lender.Id" asp-route-stepId="@Model.Step.Id" style="display: inline;">
                        <input type="hidden" name="status" value="@StepStatus.Completed" />
                        <button type="submit" class="btn btn--primary"><partial name="Components/_Icon" model="@("check")" /> Mark complete</button>
                    </form>
                    <a href="#block-form" class="btn btn--danger"><partial name="Components/_Icon" model="@("alert")" /> Block</a>
                    <a href="#note-form" class="btn"><partial name="Components/_Icon" model="@("note")" /> Add note</a>
                    <a href="#generate-email" class="btn"><partial name="Components/_Icon" model="@("send")" /> Email</a>
                    <a href="#reassign-owner" class="btn"><partial name="Components/_Icon" model="@("user")" /> Reassign</a>
                </div>

                <details id="block-form" style="margin-bottom: 16px;">
                    <summary class="muted" style="cursor: pointer; font-size: 12px; padding: 6px 0;">Block this step</summary>
                    <form method="post" asp-page-handler="Advance" asp-route-id="@Model.Lender.Id" asp-route-stepId="@Model.Step.Id" style="margin-top: 8px;">
                        <input type="hidden" name="status" value="@StepStatus.Blocked" />
                        <label class="field-label" for="blocker">Blocker reason</label>
                        <div style="display: flex; gap: 8px;">
                            <input id="blocker" name="blocker" class="input" required style="flex: 1;" />
                            <button type="submit" class="btn btn--danger">Save blocker</button>
                        </div>
                    </form>
                </details>

                <details id="note-form" style="margin-bottom: 16px;">
                    <summary class="muted" style="cursor: pointer; font-size: 12px; padding: 6px 0;">Add a note</summary>
                    <form method="post" asp-page-handler="Note" asp-route-id="@Model.Lender.Id" asp-route-stepId="@Model.Step.Id" style="margin-top: 8px;">
                        <label class="field-label" for="note">Note</label>
                        <textarea id="note" name="note" class="textarea" rows="3" required></textarea>
                        <div style="margin-top: 8px;"><button type="submit" class="btn">Add note</button></div>
                    </form>
                </details>
            }

            <div style="margin-bottom: 20px;">
                <partial name="Components/_SectionLabel" model='(Title: "Sub-steps", Aside: (string?)$"{Model.SubSteps.Count} total")' />
                @if (Model.SubSteps.Count == 0)
                {
                    <div class="muted" style="font-size: 13px;">No sub-steps yet.</div>
                }
                else
                {
                    <div class="card" style="overflow: hidden; margin-bottom: 10px;">
                        @foreach (var sub in Model.SubSteps)
                        {
                            var subDone = sub.Status == StepStatus.Completed;
                            var subInProgress = sub.Status == StepStatus.InProgress;
                            var checkClass = subDone ? "done" : (subInProgress ? "progress" : "");
                            var nameClass = subDone ? "done" : "";
                            <div class="substep">
                                @if (sub.Status is not StepStatus.Completed and not StepStatus.Skipped)
                                {
                                    <form method="post" asp-page-handler="AdvanceSubStep" asp-route-id="@Model.Lender.Id" asp-route-stepId="@Model.Step.Id" style="display: inline;">
                                        <input type="hidden" name="subStepId" value="@sub.Id" />
                                        <input type="hidden" name="status" value="@StepStatus.Completed" />
                                        <button type="submit" class="substep-check @checkClass" title="Mark complete"></button>
                                    </form>
                                }
                                else
                                {
                                    <span class="substep-check done"><partial name="Components/_Icon" model="@("check")" /></span>
                                }
                                <span class="substep-name @nameClass">@sub.DisplayName</span>
                                <partial name="Components/_OwnerBadge" model="sub.OwnerRole" />
                                <partial name="Components/_StatusPill" model="StepStatusPill(sub.Status)" />
                                <details style="margin-left: auto;">
                                    <summary class="btn btn--ghost btn--sm" style="list-style: none;"><partial name="Components/_Icon" model="@("edit")" /></summary>
                                    <div style="position: absolute; right: var(--sp4); background: var(--surface); border: 1px solid var(--border); padding: 12px; border-radius: var(--r); box-shadow: var(--shadow-md); margin-top: 4px; z-index: 5; min-width: 280px;">
                                        @if (sub.Status is not StepStatus.Completed and not StepStatus.Skipped)
                                        {
                                            <form method="post" asp-page-handler="RenameSubStep" asp-route-id="@Model.Lender.Id" asp-route-stepId="@Model.Step.Id" style="margin-bottom: 10px;">
                                                <input type="hidden" name="subStepId" value="@sub.Id" />
                                                <label class="field-label">Rename</label>
                                                <div style="display: flex; gap: 6px;">
                                                    <input name="displayName" value="@sub.DisplayName" class="input" required style="flex: 1;" />
                                                    <button type="submit" class="btn btn--sm">Save</button>
                                                </div>
                                            </form>
                                            <form method="post" asp-page-handler="ReassignSubStep" asp-route-id="@Model.Lender.Id" asp-route-stepId="@Model.Step.Id" style="margin-bottom: 10px;">
                                                <input type="hidden" name="subStepId" value="@sub.Id" />
                                                <label class="field-label">Reassign</label>
                                                <div style="display: flex; gap: 6px;">
                                                    <select name="owner" class="input" required style="flex: 1;">
                                                        @foreach (var role in Enum.GetValues<OwnerRole>())
                                                        { <option value="@role" selected="@(role == sub.OwnerRole)">@role</option> }
                                                    </select>
                                                    <button type="submit" class="btn btn--sm">Save</button>
                                                </div>
                                            </form>
                                            <form method="post" asp-page-handler="NoteSubStep" asp-route-id="@Model.Lender.Id" asp-route-stepId="@Model.Step.Id" style="margin-bottom: 10px;">
                                                <input type="hidden" name="subStepId" value="@sub.Id" />
                                                <label class="field-label">Add note</label>
                                                <div style="display: flex; gap: 6px;">
                                                    <input name="note" class="input" required style="flex: 1;" />
                                                    <button type="submit" class="btn btn--sm">Save</button>
                                                </div>
                                            </form>
                                            <form method="post" asp-page-handler="AdvanceSubStep" asp-route-id="@Model.Lender.Id" asp-route-stepId="@Model.Step.Id" style="margin-bottom: 10px;">
                                                <input type="hidden" name="subStepId" value="@sub.Id" />
                                                <input type="hidden" name="status" value="@StepStatus.Blocked" />
                                                <label class="field-label">Block reason</label>
                                                <div style="display: flex; gap: 6px;">
                                                    <input name="blocker" class="input" required style="flex: 1;" />
                                                    <button type="submit" class="btn btn--sm btn--danger">Block</button>
                                                </div>
                                            </form>
                                        }
                                        <form method="post" asp-page-handler="UploadAttachment" asp-route-id="@Model.Lender.Id" asp-route-stepId="@Model.Step.Id" enctype="multipart/form-data" style="margin-bottom: 10px;">
                                            <input type="hidden" name="subStepId" value="@sub.Id" />
                                            <label class="field-label">Attach file</label>
                                            <input type="file" name="file" required style="margin-bottom: 6px;" />
                                            <input name="caption" placeholder="Optional caption" class="input" style="margin-bottom: 6px;" />
                                            <button type="submit" class="btn btn--sm">Upload</button>
                                        </form>
                                        <form method="post" asp-page-handler="DeleteSubStep" asp-route-id="@Model.Lender.Id" asp-route-stepId="@Model.Step.Id">
                                            <input type="hidden" name="subStepId" value="@sub.Id" />
                                            <button type="submit" class="btn btn--danger btn--sm" style="width: 100%;">Delete sub-step</button>
                                        </form>
                                    </div>
                                </details>
                            </div>
                            @{
                                var subAtts = Model.AttachmentsFor(sub.Id);
                            }
                            @if (subAtts.Count > 0)
                            {
                                <div style="padding: 0 var(--sp5) 11px; display: flex; flex-direction: column; gap: 6px;">
                                    @foreach (var a in subAtts)
                                    {
                                        <div class="attach" style="font-size: 12px;">
                                            <span class="ic"><partial name="Components/_Icon" model="@("file")" /></span>
                                            <div style="flex: 1;">
                                                <div class="attach-name">@a.OriginalFileName</div>
                                                <div class="attach-meta">@MortgageLaw.EdcTracker.Pages.Lenders.StepModel.FormatBytes(a.SizeBytes)@(a.Caption is null ? "" : $" · {a.Caption}")</div>
                                            </div>
                                            <a class="btn btn--icon" href="/Lenders/Attachment?id=@a.Id" title="Download"><partial name="Components/_Icon" model="@("download")" /></a>
                                            <form method="post" asp-page-handler="DeleteAttachment" asp-route-id="@Model.Lender.Id" asp-route-stepId="@Model.Step.Id" style="display: inline;">
                                                <input type="hidden" name="attachmentId" value="@a.Id" />
                                                <button type="submit" class="btn btn--icon" title="Remove"><partial name="Components/_Icon" model="@("x")" /></button>
                                            </form>
                                        </div>
                                    }
                                </div>
                            }
                        }
                    </div>
                }

                <form method="post" asp-page-handler="AddSubStep" asp-route-id="@Model.Lender.Id" asp-route-stepId="@Model.Step.Id" style="display: flex; gap: 6px; align-items: flex-end;">
                    <div style="flex: 2;">
                        <label class="field-label">New sub-step</label>
                        <input name="displayName" class="input" required placeholder="e.g. Submit marketplace request" />
                    </div>
                    <div style="flex: 1;">
                        <label class="field-label">Owner</label>
                        <select name="ownerRole" class="input">
                            <option value="">(inherit: @Model.Step.OwnerRole)</option>
                            @foreach (var role in Enum.GetValues<OwnerRole>())
                            { <option value="@role">@role</option> }
                        </select>
                    </div>
                    <button type="submit" class="btn"><partial name="Components/_Icon" model="@("check")" /> Add</button>
                </form>
            </div>

            @if (!string.IsNullOrWhiteSpace(Model.Step.Notes))
            {
                <div style="margin-bottom: 20px;">
                    <partial name="Components/_SectionLabel" model='(Title: "Existing notes", Aside: (string?)null)' />
                    <pre style="background: var(--surface-sunken); border: 1px solid var(--border); border-radius: var(--r); padding: 12px 14px; font-size: 13px; line-height: 1.6; color: var(--text-2); white-space: pre-wrap; margin: 0;">@Model.Step.Notes</pre>
                </div>
            }

            @{
                var stepAtts = Model.AttachmentsFor(null);
            }
            <div style="margin-bottom: 20px;">
                <partial name="Components/_SectionLabel" model='(Title: "Step attachments", Aside: (string?)$"{stepAtts.Count} files")' />
                @if (stepAtts.Count > 0)
                {
                    <div style="display: flex; flex-direction: column; gap: 8px; margin-bottom: 10px;">
                        @foreach (var a in stepAtts)
                        {
                            <div class="attach">
                                <span class="ic"><partial name="Components/_Icon" model="@("file")" /></span>
                                <div style="flex: 1;">
                                    <div class="attach-name">@a.OriginalFileName</div>
                                    <div class="attach-meta">@MortgageLaw.EdcTracker.Pages.Lenders.StepModel.FormatBytes(a.SizeBytes) · @a.ContentType@(a.Caption is null ? "" : $" · {a.Caption}")</div>
                                </div>
                                <a class="btn btn--icon" href="/Lenders/Attachment?id=@a.Id" title="Download"><partial name="Components/_Icon" model="@("download")" /></a>
                                <form method="post" asp-page-handler="DeleteAttachment" asp-route-id="@Model.Lender.Id" asp-route-stepId="@Model.Step.Id" style="display: inline;">
                                    <input type="hidden" name="attachmentId" value="@a.Id" />
                                    <button type="submit" class="btn btn--icon" title="Remove"><partial name="Components/_Icon" model="@("x")" /></button>
                                </form>
                            </div>
                        }
                    </div>
                }
                else
                {
                    <div class="muted" style="font-size: 13px; margin-bottom: 10px;">No step-level attachments.</div>
                }
                <form method="post" asp-page-handler="UploadAttachment" asp-route-id="@Model.Lender.Id" asp-route-stepId="@Model.Step.Id" enctype="multipart/form-data" style="display: flex; gap: 6px; align-items: flex-end;">
                    <div style="flex: 2;">
                        <label class="field-label">Attach file</label>
                        <input type="file" name="file" required class="input" />
                    </div>
                    <div style="flex: 1;">
                        <label class="field-label">Caption</label>
                        <input name="caption" class="input" />
                    </div>
                    <button type="submit" class="btn"><partial name="Components/_Icon" model="@("paperclip")" /> Upload</button>
                </form>
            </div>

            <div style="margin-bottom: 20px;" id="generate-email">
                <partial name="Components/_SectionLabel" model='(Title: "Emails for this step", Aside: (string?)$"{Model.Drafts.Count} drafts")' />
                @if (Model.Drafts.Count > 0)
                {
                    <div style="margin-bottom: 10px;">
                        @foreach (var d in Model.Drafts)
                        {
                            var draftTone = d.Status == DraftStatus.Approved ? "success" : d.Status == DraftStatus.Draft ? "warning" : "muted";
                            <a class="draft-row" href="/Lenders/EmailDraft?id=@d.Id&lenderId=@Model.Lender.Id" style="color: inherit; text-decoration: none;">
                                <span class="draft-ic"><partial name="Components/_Icon" model="@("mail")" /></span>
                                <div style="flex: 1; min-width: 0;">
                                    <div class="draft-subj">@d.Subject</div>
                                    <div class="draft-prev">@d.TemplateKey · @d.CreatedUtc.ToString("MMM d, yyyy")</div>
                                </div>
                                <span class="pill tone-@draftTone" style="flex: none;">@d.Status</span>
                            </a>
                        }
                    </div>
                }
                @if (stepNotTerminal)
                {
                    <form method="post" asp-page-handler="GenerateEmail" asp-route-id="@Model.Lender.Id" asp-route-stepId="@Model.Step.Id" style="display: flex; gap: 6px; align-items: flex-end;">
                        <input type="hidden" name="runId" value="@Model.Run.Id" />
                        <div style="flex: 1;">
                            <label class="field-label">Generate from template</label>
                            <select name="templateKey" class="input" required>
                                <option value="" disabled selected>Choose template…</option>
                                @foreach (var t in Model.Templates) { <option value="@t.Key">@t.Label</option> }
                            </select>
                        </div>
                        <button type="submit" class="btn btn--primary"><partial name="Components/_Icon" model="@("send")" /> Generate</button>
                    </form>
                }
            </div>

            <div style="margin-bottom: 20px;" id="reassign-owner">
                <partial name="Components/_SectionLabel" model='(Title: "Reassign owner", Aside: (string?)null)' />
                <form method="post" asp-page-handler="Reassign" asp-route-id="@Model.Lender.Id" asp-route-stepId="@Model.Step.Id" style="display: flex; gap: 6px; align-items: flex-end;">
                    <div style="flex: 1;">
                        <label class="field-label">Owner role</label>
                        <select name="owner" class="input" required>
                            @foreach (var role in Enum.GetValues<OwnerRole>())
                            { <option value="@role" selected="@(role == Model.Step.OwnerRole)">@role</option> }
                        </select>
                    </div>
                    <button type="submit" class="btn">Save</button>
                </form>
            </div>

            <div>
                <partial name="Components/_SectionLabel" model='(Title: "Audit log", Aside: (string?)null)' />
                @if (timeline.Count == 0)
                {
                    <div class="muted" style="font-size: 13px;">No activity recorded yet.</div>
                }
                else
                {
                    <div class="timeline">
                        @foreach (var item in timeline)
                        {
                            var dotClass = TimelineTone(item.Icon);
                            <div class="tl-item">
                                <span class="tl-dot @dotClass"><partial name="Components/_Icon" model="@item.Icon" /></span>
                                <div class="tl-text @(item.IsBlocker ? "blocker" : "")">@item.Text</div>
                                <div class="tl-meta">@item.Actor · @item.When.ToString("MMM d, yyyy h:mm tt") UTC</div>
                            </div>
                        }
                    </div>
                }
            </div>
        </div>
    </div>
</div>
```

- [ ] **Step 3: Build + tests**

Run: `dotnet build`
Expected: succeeds.

Run: `dotnet test`
Expected: 110/110 passing (no new tests in this task; pure UI).

- [ ] **Step 4: Commit**

```bash
git add MortgageLaw.EdcTracker/Pages/Lenders/Step.cshtml MortgageLaw.EdcTracker/Pages/Lenders/Step.cshtml.cs
git commit -m "feat: restyle Step page with modal pattern, action bar, humanized timeline"
```

---

### Task 6: Credentials page rewrite

**Files:**
- Modify: `MortgageLaw.EdcTracker/Pages/Lenders/Credentials.cshtml`

The PageModel was updated in Task 2 (just the LINQ predicate). No further code-behind changes needed for this task.

- [ ] **Step 1: Replace `Credentials.cshtml`**

```html
@page
@using MortgageLaw.EdcTracker.Models
@model MortgageLaw.EdcTracker.Pages.Lenders.CredentialsModel
@{
    ViewData["Title"] = $"{Model.Lender.Name} — {Model.Env} credentials";
    var probeClass = Model.Current?.LastProbeSuccess == true ? "ok"
        : Model.Current?.LastProbeSuccess == false ? "fail"
        : "idle";
    var probeIcon = Model.Current?.LastProbeSuccess == true ? "check"
        : Model.Current?.LastProbeSuccess == false ? "alert"
        : "clock";
    var probeTitle = Model.Current?.LastProbeSuccess == true ? "Token acquired successfully"
        : Model.Current?.LastProbeSuccess == false ? "Token acquisition failed"
        : "Not yet probed";
    var probeSub = Model.Current?.LastProbeError
        ?? (Model.Current?.LastProbeUtc is not null
            ? $"Last checked {Model.Current.LastProbeUtc.Value:MMM d, yyyy h:mm tt} UTC"
            : "Run a probe to validate these credentials.");
}

<div class="detail-wrap" style="max-width: 820px;">
    <p style="margin-bottom: var(--sp4);">
        <a href="/Lenders/Detail?id=@Model.Lender.Id" style="color: var(--text-3); font-size: 12px;">← Back to @Model.Lender.Name</a>
    </p>

    @if (TempData["Error"] is string err)
    {
        <div class="card" style="padding: 12px 16px; margin-bottom: var(--sp4); color: var(--danger-fg); background: var(--danger-bg); border-color: var(--danger-bd);">@err</div>
    }
    @if (TempData["Info"] is string info)
    {
        <div class="card" style="padding: 12px 16px; margin-bottom: var(--sp4); color: var(--success-fg); background: var(--success-bg); border-color: var(--success-bd);">@info</div>
    }

    <div class="modal wide" style="position: static; box-shadow: var(--shadow-md); margin: 0;">
        <div class="sheet-head">
            <div style="flex: 1;">
                <div class="eyebrow" style="margin-bottom: 6px;">Credentials · @Model.Lender.Name</div>
                <div class="sh-title">Encompass token probe</div>
                <div class="sh-sub">Secrets are stored encrypted at rest. Probing acquires an OAuth token without persisting it.</div>
            </div>
            <a class="btn btn--icon" href="/Lenders/Detail?id=@Model.Lender.Id" title="Close">
                <partial name="Components/_Icon" model="@("x")" />
            </a>
        </div>

        <div class="sheet-body">
            <form method="get" class="run-toggle" style="margin-bottom: 18px;">
                <input type="hidden" name="id" value="@Model.Lender.Id" />
                <button type="submit" name="env" value="UAT" aria-pressed="@(Model.Env == EnvironmentType.UAT ? "true" : "false")">
                    <partial name="Components/_Icon" model="@("shield")" /> UAT
                </button>
                <button type="submit" name="env" value="Production" aria-pressed="@(Model.Env == EnvironmentType.Production ? "true" : "false")">
                    <partial name="Components/_Icon" model="@("lock")" /> Production
                </button>
            </form>

            <form method="post" asp-page-handler="Save" asp-route-id="@Model.Lender.Id" asp-route-env="@Model.Env">
                <div style="margin-bottom: 14px;">
                    <label class="field-label" for="ClientId">Client ID</label>
                    <input asp-for="ClientId" class="input mono" autocomplete="off" required
                           placeholder="@(Model.Current is null ? "" : "(re-enter to change)")" />
                </div>
                <div style="margin-bottom: 14px;">
                    <label class="field-label" for="ClientSecret">Client Secret</label>
                    <div style="display: flex; gap: 8px;">
                        <input asp-for="ClientSecret" class="input mono" type="password" autocomplete="off" required
                               placeholder="@(Model.Current is null ? "" : "(re-enter to change)")"
                               id="ClientSecret" style="flex: 1;" />
                        <button type="button" class="btn btn--icon" id="toggle-secret" title="Reveal">
                            <partial name="Components/_Icon" model="@("eye")" />
                        </button>
                    </div>
                </div>
                <div style="margin-bottom: 18px;">
                    <label class="field-label" for="InstanceId">Instance ID</label>
                    <input asp-for="InstanceId" class="input mono" required />
                </div>
                <div style="display: flex; gap: 8px; margin-bottom: 18px;">
                    <button type="submit" class="btn">
                        <partial name="Components/_Icon" model="@("check")" /> Save credentials
                    </button>
                </div>
            </form>

            @if (Model.Current is not null)
            {
                <div class="probe-result @probeClass" style="margin-bottom: 18px;">
                    <partial name="Components/_Icon" model="@probeIcon" />
                    <div>
                        <div style="font-weight: 600;">@probeTitle</div>
                        <div style="font-size: 11.5px; opacity: 0.85; margin-top: 2px;">@probeSub</div>
                    </div>
                </div>

                <partial name="Components/_SectionLabel" model='(Title: "Recent probes", Aside: (string?)null)' />
                @if (Model.RecentProbes.Count == 0)
                {
                    <div class="muted" style="font-size: 12.5px;">No probe history.</div>
                }
                else
                {
                    @foreach (var e in Model.RecentProbes)
                    {
                        var pipOk = e.PayloadJson.Contains("\"success\":true") || e.PayloadJson.Contains("\"Success\":true");
                        <div class="probe-hist">
                            <span class="pip @(pipOk ? "ok" : "fail")"></span>
                            <span>@(pipOk ? "Token acquired" : "Probe failed")</span>
                            <span class="when">@e.OccurredUtc.ToString("MMM d, yyyy h:mm tt") UTC</span>
                        </div>
                    }
                }
            }
        </div>

        <div class="sheet-foot">
            <span class="muted" style="font-size: 11.5px; display: flex; align-items: center; gap: 6px;">
                <partial name="Components/_Icon" model="@("lock")" /> Encrypted at rest
            </span>
            <span class="spacer"></span>
            <a class="btn" href="/Lenders/Detail?id=@Model.Lender.Id">Close</a>
            @if (Model.Current is not null)
            {
                <form method="post" asp-page-handler="Probe" asp-route-id="@Model.Lender.Id" asp-route-env="@Model.Env">
                    <button type="submit" class="btn btn--primary">
                        <partial name="Components/_Icon" model="@("refresh")" /> Test token
                    </button>
                </form>
            }
        </div>
    </div>
</div>

@section Scripts {
    <script>
        document.getElementById('toggle-secret')?.addEventListener('click', function () {
            var inp = document.getElementById('ClientSecret');
            if (!inp) return;
            inp.type = inp.type === 'password' ? 'text' : 'password';
        });
    </script>
}
```

- [ ] **Step 2: Build + tests**

Run: `dotnet build`
Expected: succeeds.

Run: `dotnet test`
Expected: 110/110 passing.

- [ ] **Step 3: Commit**

```bash
git add MortgageLaw.EdcTracker/Pages/Lenders/Credentials.cshtml
git commit -m "feat: restyle Credentials page with UAT/Production toggle and probe-result chip"
```

---

### Task 7: README + v1.0c-step-credentials-sla-audit tag

**Files:**
- Modify: `README.md`

- [ ] **Step 1: Append v1.0c section to `README.md`**

Append after the existing "Detail + Create restyle (v1.0b)" section:

```markdown
## Step + Credentials restyle + SLA + audit timeline (v1.0c)

The last two pages now match the design handoff, and three mock-borrowed behaviors are wired in.

### Step page (`/Lenders/Step`)
- Modal-pattern layout: eyebrow + serif title + close-X, then status pill + owner badge + due chip (with overdue treatment), blocker callout when applicable, action buttons (Complete / Block / Note / Email / Reassign), sub-steps card with check-button + advanced details, notes, attachments (step-level and per-sub-step), emails-for-this-step list with template generator, reassign-owner form, and a **humanized audit timeline** with tone-colored dots.
- All existing handlers preserved — Advance / Note / Reassign / GenerateEmail / AddSubStep / AdvanceSubStep / NoteSubStep / RenameSubStep / ReassignSubStep / DeleteSubStep / UploadAttachment / DeleteAttachment.

### Credentials page (`/Lenders/Credentials`)
- Modal pattern with sticky footer ("Encrypted at rest" note + Close + Test token).
- UAT / Production toggle (drives `?env=` query string).
- Client Secret has a reveal eye toggle (vanilla JS, ~10 lines inline).
- Probe-result chip shows current state (ok / fail / idle) with title + sub-message.
- Recent probes history list (~5 most recent).

### SLA-based due dates
- `CardModelProjection.DueDateForStep(step, now)` ports `model.js dueDateForStep`: `Waiting` → +10 days, `Blocked` → +6 days, `InProgress` → +5 days, all from `StartedUtc`. NotStarted and terminal steps return null.
- `CardModelProjection.IsOverdue(step, now)` returns true when active and past due.
- Kanban cards now show real due dates (with `.overdue` treatment), the "Overdue" flag chip lights up, the Detail steps table's Due column populates per row, and the dashboard's Overdue stat tile counts overdue runs.

### AuditEventType enum
- Replaces the freeform `WorkflowStepEvent.EventType` string with an enum covering all 12 currently-emitted types (4 mock-defined + 6 sub-step + 2 attachment).
- A migration (`AddAuditEventType`) renames legacy `"ProbeRun"` rows to `"TokenProbe"`.
- 4 mock-defined types are humanized in the timeline; the other 8 fall through to a generic render showing the enum name.

### Test count
93 → 110 (17 new: 7 SLA + 10 audit timeline).

### Deferred
- Drag-drop column override on Kanban.
- SignalR live auto-move + `cardLand` animation.
- `Run.ParentRunId` + "Promoted from UAT" hint.
- Sub-step events surfaced in the main step's audit timeline.
- Sub-step templates (v0.7) — shelved at `9fa3f03` / `98f70b5`, resume next.
```

- [ ] **Step 2: Final build + test pass**

Run: `dotnet build`
Expected: succeeds.

Run: `dotnet test`
Expected: 110/110 passing.

- [ ] **Step 3: Commit + tag**

```bash
git add README.md
git commit -m "docs: README v1.0c Step+Credentials restyle + SLA + audit timeline"
git tag v1.0c-step-credentials-sla-audit
```

- [ ] **Step 4: Verify the tag**

Run: `git tag -l v1.0c-step-credentials-sla-audit; git show v1.0c-step-credentials-sla-audit --no-patch --format="%H %s"`
Expected: outputs the tag name and the new commit's SHA + subject.

---

## Self-review notes

- **Spec coverage:** every section maps to a task.
  - §1 (in-scope items) → Tasks 2-6.
  - §2 (file inventory: 15 modified + 3 created + migration) → matches task file lists.
  - §3 (SLA logic) → Task 3.
  - §4 (full 12-value enum + 12 call sites + 2 test files) → Task 2.
  - §5 (migration data fix) → Task 2 Steps 11-12.
  - §6 (humanizer) → Task 4.
  - §7 (Step page structure) → Task 5.
  - §8 (Credentials page structure) → Task 6.
  - §9 (Kanban + Detail consumption) → Task 3 Steps 6-7.
  - §10 (9 new icons) → Task 1.
  - §11 (tests) → Task 3 (7 tests) + Task 4 (10 tests) = 17 new.
- **Placeholder scan:** zero TBD / TODO.
- **Type consistency:**
  - `AuditEventType` defined in Task 2 Step 1, consumed in all subsequent tasks; enum values match across spec §4 and plan Task 2.
  - `DueDateForStep(WorkflowStep, DateTime)` and `IsOverdue(WorkflowStep, DateTime)` consistent across Task 3 definition and consumption in Task 5 (Step page model props), Task 3 Steps 6-7 (Kanban + Detail consumption).
  - `AuditTimelineItem(string Icon, string Text, string Actor, DateTime When, bool IsBlocker)` consistent between Task 4 definition and Task 5 consumption.
  - `_KanbanCard` partial signature unchanged (just internal markup tweak in Task 3 Step 6).
- **Cadence:** 7 tasks + 1 tag = 8 atomic commits. Comparable to v0.5 (largest prior slice was 9 commits).
- **Risk acknowledgment:** Task 2 (enum refactor) is the highest-risk task. The plan front-loads it as Task 2 so subsequent tasks build on a known-good baseline.
- **Tag name:** `v1.0c-step-credentials-sla-audit` (consistent with prior tag naming).
