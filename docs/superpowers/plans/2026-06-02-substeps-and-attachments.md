# Sub-Steps + Attachments (v0.5) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add (a) a `WorkflowSubStep` mini-workflow per step with status state machine + strict-block parent-completion guard, and (b) file `Attachment` uploads (any type, ≤25 MB) attached to either a parent step or a sub-step, stored under `data/artifacts/{lenderId}/{stepId}/`.

**Architecture:** Pure additive against v0.4-step-page. Two new aggregates (`WorkflowSubStep`, `Attachment`), one combined migration, one new service (`AttachmentService`), one new download page (`/Lenders/Attachment`), and ~8 new handlers + 2 new sections on the existing Step page. Audit events for both features ride on the parent step's existing `WorkflowStepEvent` log. Zero new NuGet dependencies.

**Tech Stack:** .NET 9, ASP.NET Core Razor Pages, EF Core 9 + SQLite, Pico.css, xUnit + FluentAssertions, ASP.NET Core Data Protection (already in v0.3), `Microsoft.AspNetCore.Http.FormFile` for test fixtures.

Spec: `docs/superpowers/specs/2026-06-02-substeps-and-attachments-design.md`.

Branch is `master` (consistent with v0.1–v0.4). Targeted `git add` for every commit — `.claude/`, `run.*.log`, `data/` runtime contents, and the SQLite DB stay untracked.

---

### Task 1: WorkflowSubStep aggregate + invariant/state-machine tests (TDD)

**Files:**
- Create: `MortgageLaw.EdcTracker/Models/WorkflowSubStep.cs`
- Create: `tests/EdcTracker.Tests/WorkflowSubStepTests.cs`

- [ ] **Step 1: Write the failing tests**

Create `tests/EdcTracker.Tests/WorkflowSubStepTests.cs`:

```csharp
using FluentAssertions;
using MortgageLaw.EdcTracker.Models;
using Xunit;

namespace EdcTracker.Tests;

public class WorkflowSubStepTests
{
    private static WorkflowSubStep New(string name = "Do thing", OwnerRole owner = OwnerRole.MortgageLaw) =>
        WorkflowSubStep.Create(Guid.NewGuid(), name, sequenceNumber: 1, owner);

    [Fact]
    public void Create_rejects_empty_name()
    {
        var act = () => WorkflowSubStep.Create(Guid.NewGuid(), "  ", 1, OwnerRole.MortgageLaw);
        act.Should().Throw<WorkflowException>().WithMessage("*name*");
    }

    [Fact]
    public void Create_sets_default_status_NotStarted()
    {
        var sub = New();
        sub.Status.Should().Be(StepStatus.NotStarted);
        sub.OwnerRole.Should().Be(OwnerRole.MortgageLaw);
        sub.SequenceNumber.Should().Be(1);
        sub.DisplayName.Should().Be("Do thing");
    }

    [Fact]
    public void Create_sets_CreatedUtc()
    {
        var before = DateTime.UtcNow.AddSeconds(-1);
        var sub = New();
        sub.CreatedUtc.Should().BeAfter(before);
    }

    [Fact]
    public void Create_trims_name()
    {
        var sub = WorkflowSubStep.Create(Guid.NewGuid(), "  Padded  ", 1, OwnerRole.MortgageLaw);
        sub.DisplayName.Should().Be("Padded");
    }

    [Fact]
    public void Rename_rejects_empty()
    {
        var sub = New();
        var act = () => sub.Rename("   ");
        act.Should().Throw<WorkflowException>().WithMessage("*name*");
    }

    [Fact]
    public void Rename_trims_and_applies()
    {
        var sub = New();
        sub.Rename("  New name ");
        sub.DisplayName.Should().Be("New name");
    }

    [Fact]
    public void TransitionTo_rejects_invalid_transition()
    {
        var sub = New();
        var act = () => sub.TransitionTo(StepStatus.Completed);
        act.Should().Throw<WorkflowException>().WithMessage("*NotStarted*Completed*");
    }

    [Fact]
    public void TransitionTo_to_Blocked_requires_reason()
    {
        var sub = New();
        sub.TransitionTo(StepStatus.InProgress);
        var act = () => sub.TransitionTo(StepStatus.Blocked);
        act.Should().Throw<WorkflowException>().WithMessage("*blocker reason*");
    }

    [Fact]
    public void TransitionTo_to_InProgress_first_time_stamps_StartedUtc()
    {
        var sub = New();
        sub.StartedUtc.Should().BeNull();
        sub.TransitionTo(StepStatus.InProgress);
        sub.StartedUtc.Should().NotBeNull();
        var firstStarted = sub.StartedUtc;
        sub.TransitionTo(StepStatus.Blocked, blockerReason: "waiting");
        sub.TransitionTo(StepStatus.InProgress);
        sub.StartedUtc.Should().Be(firstStarted);
    }

    [Fact]
    public void TransitionTo_to_Completed_stamps_CompletedUtc()
    {
        var sub = New();
        sub.TransitionTo(StepStatus.InProgress);
        sub.TransitionTo(StepStatus.Completed);
        sub.Status.Should().Be(StepStatus.Completed);
        sub.CompletedUtc.Should().NotBeNull();
    }

    [Fact]
    public void TransitionTo_leaving_Blocked_clears_BlockerReason()
    {
        var sub = New();
        sub.TransitionTo(StepStatus.InProgress);
        sub.TransitionTo(StepStatus.Blocked, blockerReason: "halt");
        sub.BlockerReason.Should().Be("halt");
        sub.TransitionTo(StepStatus.InProgress);
        sub.BlockerReason.Should().BeNull();
    }

    [Fact]
    public void AppendNote_silently_ignores_empty()
    {
        var sub = New();
        sub.AppendNote("  ");
        sub.Notes.Should().BeNull();
    }

    [Fact]
    public void AppendNote_appends_separator_between_entries()
    {
        var sub = New();
        sub.AppendNote("first");
        sub.AppendNote("second");
        sub.Notes.Should().Be("first\n---\nsecond");
    }
}
```

- [ ] **Step 2: Run to verify they fail**

Run from `C:\Users\Wendell.Richards\Documents\Claude\Projects\EDC Integration`: `dotnet build`
Expected: compile errors — `WorkflowSubStep` doesn't exist yet.

- [ ] **Step 3: Implement `Models/WorkflowSubStep.cs`**

```csharp
namespace MortgageLaw.EdcTracker.Models;

public class WorkflowSubStep
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid WorkflowStepId { get; private set; }
    public int SequenceNumber { get; private set; }
    public string DisplayName { get; private set; } = "";
    public StepStatus Status { get; private set; } = StepStatus.NotStarted;
    public OwnerRole OwnerRole { get; private set; }
    public string? BlockerReason { get; private set; }
    public string? Notes { get; private set; }
    public DateTime CreatedUtc { get; private set; } = DateTime.UtcNow;
    public DateTime? StartedUtc { get; private set; }
    public DateTime? CompletedUtc { get; private set; }

    private WorkflowSubStep() { }

    public static WorkflowSubStep Create(Guid workflowStepId, string displayName, int sequenceNumber, OwnerRole ownerRole)
    {
        if (string.IsNullOrWhiteSpace(displayName)) throw new WorkflowException("Sub-step name is required.");
        if (sequenceNumber <= 0) throw new WorkflowException("Sequence number must be positive.");
        return new WorkflowSubStep
        {
            WorkflowStepId = workflowStepId,
            DisplayName = displayName.Trim(),
            SequenceNumber = sequenceNumber,
            OwnerRole = ownerRole,
        };
    }

    public void Rename(string newName)
    {
        if (string.IsNullOrWhiteSpace(newName)) throw new WorkflowException("Sub-step name is required.");
        DisplayName = newName.Trim();
    }

    public void Reassign(OwnerRole owner) => OwnerRole = owner;

    public void TransitionTo(StepStatus newStatus, string? note = null, string? blockerReason = null)
    {
        if (!WorkflowStep.IsValidTransition(Status, newStatus))
            throw new WorkflowException($"Cannot move sub-step '{DisplayName}' from {Status} to {newStatus}.");
        if (newStatus == StepStatus.Blocked && string.IsNullOrWhiteSpace(blockerReason))
            throw new WorkflowException("A blocker reason is required.");

        Status = newStatus;

        if (newStatus == StepStatus.InProgress && StartedUtc is null)
            StartedUtc = DateTime.UtcNow;
        if (newStatus is StepStatus.Completed or StepStatus.Skipped)
            CompletedUtc = DateTime.UtcNow;

        BlockerReason = newStatus == StepStatus.Blocked ? blockerReason!.Trim() : null;

        if (!string.IsNullOrWhiteSpace(note))
            AppendNote(note);
    }

    public void AppendNote(string note)
    {
        if (string.IsNullOrWhiteSpace(note)) return;
        var trimmed = note.Trim();
        Notes = string.IsNullOrEmpty(Notes) ? trimmed : $"{Notes}\n---\n{trimmed}";
    }
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test`
Expected: 60/60 passing (47 prior + 13 new).

(Test count note: 13 sub-step tests are added here. We'll cross-check the final count at each task.)

- [ ] **Step 5: Commit**

```bash
git add MortgageLaw.EdcTracker/Models/WorkflowSubStep.cs tests/EdcTracker.Tests/WorkflowSubStepTests.cs
git commit -m "feat: WorkflowSubStep aggregate + state-machine invariants"
```

---

### Task 2: Attachment aggregate + invariant tests (TDD)

**Files:**
- Create: `MortgageLaw.EdcTracker/Models/Attachment.cs`
- Create: `tests/EdcTracker.Tests/AttachmentTests.cs`

- [ ] **Step 1: Write the failing tests**

Create `tests/EdcTracker.Tests/AttachmentTests.cs`:

```csharp
using FluentAssertions;
using MortgageLaw.EdcTracker.Models;
using Xunit;

namespace EdcTracker.Tests;

public class AttachmentTests
{
    private static Attachment NewAttachment(string? caption = null) =>
        Attachment.Create(
            id: Guid.NewGuid(),
            workflowStepId: Guid.NewGuid(),
            workflowSubStepId: null,
            originalFileName: "screenshot.png",
            storedFileName: "abcdef.png",
            contentType: "image/png",
            sizeBytes: 12345,
            caption: caption);

    [Fact]
    public void Create_rejects_empty_originalFileName()
    {
        var act = () => Attachment.Create(Guid.NewGuid(), Guid.NewGuid(), null,
            originalFileName: "  ", storedFileName: "abc.png", contentType: "image/png",
            sizeBytes: 1, caption: null);
        act.Should().Throw<WorkflowException>().WithMessage("*File name*");
    }

    [Fact]
    public void Create_rejects_empty_storedFileName()
    {
        var act = () => Attachment.Create(Guid.NewGuid(), Guid.NewGuid(), null,
            originalFileName: "x.png", storedFileName: "", contentType: "image/png",
            sizeBytes: 1, caption: null);
        act.Should().Throw<WorkflowException>().WithMessage("*Stored file name*");
    }

    [Fact]
    public void Create_rejects_caption_longer_than_500()
    {
        var longCaption = new string('x', 501);
        var act = () => NewAttachment(caption: longCaption);
        act.Should().Throw<WorkflowException>().WithMessage("*Caption*");
    }

    [Fact]
    public void Create_trims_caption()
    {
        var att = NewAttachment(caption: "  hi  ");
        att.Caption.Should().Be("hi");
    }

    [Fact]
    public void Create_allows_null_caption()
    {
        var att = NewAttachment(caption: null);
        att.Caption.Should().BeNull();
    }

    [Fact]
    public void EditCaption_allows_null_to_clear()
    {
        var att = NewAttachment(caption: "had one");
        att.EditCaption(null);
        att.Caption.Should().BeNull();
    }

    [Fact]
    public void EditCaption_rejects_too_long()
    {
        var att = NewAttachment();
        var act = () => att.EditCaption(new string('y', 501));
        act.Should().Throw<WorkflowException>().WithMessage("*Caption*");
    }
}
```

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet build`
Expected: compile errors — `Attachment` doesn't exist yet.

- [ ] **Step 3: Implement `Models/Attachment.cs`**

```csharp
namespace MortgageLaw.EdcTracker.Models;

public class Attachment
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid WorkflowStepId { get; private set; }
    public Guid? WorkflowSubStepId { get; private set; }
    public string OriginalFileName { get; private set; } = "";
    public string StoredFileName { get; private set; } = "";
    public string ContentType { get; private set; } = "";
    public long SizeBytes { get; private set; }
    public string? Caption { get; private set; }
    public DateTime UploadedUtc { get; private set; } = DateTime.UtcNow;

    private Attachment() { }

    public static Attachment Create(
        Guid id,
        Guid workflowStepId,
        Guid? workflowSubStepId,
        string originalFileName,
        string storedFileName,
        string contentType,
        long sizeBytes,
        string? caption)
    {
        if (string.IsNullOrWhiteSpace(originalFileName)) throw new WorkflowException("File name is required.");
        if (string.IsNullOrWhiteSpace(storedFileName)) throw new WorkflowException("Stored file name is required.");
        if (string.IsNullOrWhiteSpace(contentType)) throw new WorkflowException("Content type is required.");
        if (sizeBytes < 0) throw new WorkflowException("Size must be non-negative.");

        var trimmedCaption = caption?.Trim();
        if (trimmedCaption is { Length: > 500 })
            throw new WorkflowException("Caption too long (max 500 chars).");

        return new Attachment
        {
            Id = id,
            WorkflowStepId = workflowStepId,
            WorkflowSubStepId = workflowSubStepId,
            OriginalFileName = originalFileName.Trim(),
            StoredFileName = storedFileName,
            ContentType = contentType,
            SizeBytes = sizeBytes,
            Caption = string.IsNullOrEmpty(trimmedCaption) ? null : trimmedCaption,
        };
    }

    public void EditCaption(string? caption)
    {
        var trimmed = caption?.Trim();
        if (trimmed is { Length: > 500 })
            throw new WorkflowException("Caption too long (max 500 chars).");
        Caption = string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
```

- [ ] **Step 4: Run tests**

Run: `dotnet test`
Expected: 67/67 passing (60 prior + 7 new).

- [ ] **Step 5: Commit**

```bash
git add MortgageLaw.EdcTracker/Models/Attachment.cs tests/EdcTracker.Tests/AttachmentTests.cs
git commit -m "feat: Attachment aggregate + invariants"
```

---

### Task 3: EF mapping + AddSubStepsAndAttachments migration

**Files:**
- Modify: `MortgageLaw.EdcTracker/Data/AppDbContext.cs`
- Create: `MortgageLaw.EdcTracker/Migrations/{ts}_AddSubStepsAndAttachments.cs` (generated)
- Create: `MortgageLaw.EdcTracker/Migrations/{ts}_AddSubStepsAndAttachments.Designer.cs` (generated)
- Modify: `MortgageLaw.EdcTracker/Migrations/AppDbContextModelSnapshot.cs` (generated)

- [ ] **Step 1: Add DbSets and entity configs to `AppDbContext.cs`**

Add these properties next to the other `DbSet` declarations:
```csharp
public DbSet<WorkflowSubStep> SubSteps => Set<WorkflowSubStep>();
public DbSet<Attachment> Attachments => Set<Attachment>();
```

In `OnModelCreating`, insert these two blocks **before** the `foreach (var entity in b.Model.GetEntityTypes())` convention loop (alongside the existing entity configs):

```csharp
b.Entity<WorkflowSubStep>(e =>
{
    e.HasOne<WorkflowStep>().WithMany().HasForeignKey(x => x.WorkflowStepId).OnDelete(DeleteBehavior.Cascade);
    e.HasIndex(x => new { x.WorkflowStepId, x.SequenceNumber });
});

b.Entity<Attachment>(e =>
{
    e.HasOne<WorkflowStep>().WithMany().HasForeignKey(x => x.WorkflowStepId).OnDelete(DeleteBehavior.Cascade);
    e.HasOne<WorkflowSubStep>().WithMany().HasForeignKey(x => x.WorkflowSubStepId).OnDelete(DeleteBehavior.NoAction);
    e.HasIndex(x => x.WorkflowStepId);
    e.HasIndex(x => x.WorkflowSubStepId);
});
```

- [ ] **Step 2: Build to verify**

Run: `dotnet build`
Expected: succeeds.

- [ ] **Step 3: Generate the migration**

Run: `dotnet tool run dotnet-ef migrations add AddSubStepsAndAttachments --project MortgageLaw.EdcTracker`
Expected: three new files under `MortgageLaw.EdcTracker/Migrations/`: `{ts}_AddSubStepsAndAttachments.cs`, `.Designer.cs`, and an updated `AppDbContextModelSnapshot.cs`.

- [ ] **Step 4: Sanity-check the generated migration**

Open `MortgageLaw.EdcTracker/Migrations/{ts}_AddSubStepsAndAttachments.cs` and confirm:
- `Up()` calls **two** `CreateTable` operations: `SubSteps` and `Attachments`. Nothing else.
- `SubSteps` columns: `Id`, `WorkflowStepId`, `SequenceNumber`, `DisplayName`, `Status` (TEXT for enum-as-string), `OwnerRole` (TEXT), `BlockerReason` nullable, `Notes` nullable, `CreatedUtc`, `StartedUtc` nullable, `CompletedUtc` nullable.
- `Attachments` columns: `Id`, `WorkflowStepId`, `WorkflowSubStepId` nullable, `OriginalFileName`, `StoredFileName`, `ContentType`, `SizeBytes` (INTEGER), `Caption` nullable, `UploadedUtc`.
- FK from `SubSteps` to `Steps` with cascade.
- FK from `Attachments` to `Steps` with cascade.
- FK from `Attachments` to `SubSteps` with no-action.
- Index `IX_SubSteps_WorkflowStepId_SequenceNumber`.
- Indexes `IX_Attachments_WorkflowStepId` and `IX_Attachments_WorkflowSubStepId`.

EF may also auto-emit covering FK indexes (e.g., `IX_SubSteps_WorkflowStepId` alone) — that's normal, not a defect.

If `Up()` touches any other table, STOP and report BLOCKED.

- [ ] **Step 5: Run tests**

Run: `dotnet test`
Expected: 67/67 passing. `HappyPathTests` (from v0.1) does a fresh `Migrate()` so it validates the new migration applies cleanly.

- [ ] **Step 6: Commit**

```bash
git add MortgageLaw.EdcTracker/Data/AppDbContext.cs MortgageLaw.EdcTracker/Migrations/
git commit -m "feat: EF mapping + AddSubStepsAndAttachments migration"
```

---

### Task 4: WorkflowService sub-step methods + parent-completion guard

**Files:**
- Modify: `MortgageLaw.EdcTracker/Services/WorkflowService.cs`

- [ ] **Step 1: Add the 6 sub-step methods**

Append these methods to `WorkflowService.cs`, after the existing `AddSystemEventAsync` method (which was added in v0.3):

```csharp
    public async Task<WorkflowSubStep> AddSubStepAsync(Guid stepId, string displayName, OwnerRole? ownerRole = null)
    {
        var step = await _db.Steps.FindAsync(stepId) ?? throw new WorkflowException("Step not found.");
        var owner = ownerRole ?? step.OwnerRole;
        var maxSeq = await _db.SubSteps
            .Where(s => s.WorkflowStepId == stepId)
            .Select(s => (int?)s.SequenceNumber)
            .MaxAsync() ?? 0;
        var sub = WorkflowSubStep.Create(stepId, displayName, maxSeq + 1, owner);
        _db.SubSteps.Add(sub);

        var payload = System.Text.Json.JsonSerializer.Serialize(new { subStepId = sub.Id, name = sub.DisplayName });
        await AddSystemEventAsync(stepId, "SubStepAdded", payload);
        await _db.SaveChangesAsync();
        return sub;
    }

    public async Task RenameSubStepAsync(Guid subStepId, string newName)
    {
        var sub = await _db.SubSteps.FindAsync(subStepId) ?? throw new WorkflowException("Sub-step not found.");
        var oldName = sub.DisplayName;
        sub.Rename(newName);
        var payload = System.Text.Json.JsonSerializer.Serialize(new { subStepId = sub.Id, from = oldName, to = sub.DisplayName });
        await AddSystemEventAsync(sub.WorkflowStepId, "SubStepRenamed", payload);
        await _db.SaveChangesAsync();
    }

    public async Task ReassignSubStepAsync(Guid subStepId, OwnerRole owner)
    {
        var sub = await _db.SubSteps.FindAsync(subStepId) ?? throw new WorkflowException("Sub-step not found.");
        sub.Reassign(owner);
        var payload = System.Text.Json.JsonSerializer.Serialize(new { subStepId = sub.Id, name = sub.DisplayName, to = owner.ToString() });
        await AddSystemEventAsync(sub.WorkflowStepId, "SubStepOwnerChanged", payload);
        await _db.SaveChangesAsync();
    }

    public async Task AdvanceSubStepAsync(Guid subStepId, StepStatus status, string? note, string? blockerReason)
    {
        var sub = await _db.SubSteps.FindAsync(subStepId) ?? throw new WorkflowException("Sub-step not found.");
        var from = sub.Status;
        sub.TransitionTo(status, note, blockerReason);
        var payload = System.Text.Json.JsonSerializer.Serialize(new
        {
            subStepId = sub.Id,
            name = sub.DisplayName,
            from = from.ToString(),
            to = status.ToString(),
            note = Truncate(note, 500),
            blocker = Truncate(blockerReason, 500),
        });
        await AddSystemEventAsync(sub.WorkflowStepId, "SubStepStatusChanged", payload);
        await _db.SaveChangesAsync();
    }

    public async Task AppendSubStepNoteAsync(Guid subStepId, string note)
    {
        var sub = await _db.SubSteps.FindAsync(subStepId) ?? throw new WorkflowException("Sub-step not found.");
        sub.AppendNote(note);
        var len = note?.Trim().Length ?? 0;
        if (len == 0) return;   // domain ignores empty notes; mirror that here so audit isn't spammed
        var payload = System.Text.Json.JsonSerializer.Serialize(new { subStepId = sub.Id, name = sub.DisplayName, length = len });
        await AddSystemEventAsync(sub.WorkflowStepId, "SubStepNoteAdded", payload);
        await _db.SaveChangesAsync();
    }

    public async Task DeleteSubStepAsync(Guid subStepId)
    {
        var sub = await _db.SubSteps.FindAsync(subStepId) ?? throw new WorkflowException("Sub-step not found.");
        var hasAttachments = await _db.Attachments.AnyAsync(a => a.WorkflowSubStepId == subStepId);
        if (hasAttachments)
            throw new WorkflowException("Cannot delete sub-step: it has attachments. Remove them first.");
        var name = sub.DisplayName;
        var parentStepId = sub.WorkflowStepId;
        _db.SubSteps.Remove(sub);
        var payload = System.Text.Json.JsonSerializer.Serialize(new { subStepId = sub.Id, name });
        await AddSystemEventAsync(parentStepId, "SubStepDeleted", payload);
        await _db.SaveChangesAsync();
    }

    private static string? Truncate(string? s, int maxLen)
        => s is null ? null : (s.Length > maxLen ? s[..maxLen] : s);
```

- [ ] **Step 2: Modify the existing `AdvanceStepAsync` to add the parent-completion guard**

Find the existing `AdvanceStepAsync` method. It currently looks like:
```csharp
public async Task AdvanceStepAsync(Guid stepId, StepStatus status, string? note, string? blockerReason)
{
    var run = await RunForStepAsync(stepId);
    run.AdvanceStep(stepId, status, ActorType.User, note, blockerReason);
    await _db.SaveChangesAsync();
}
```

Replace with:
```csharp
public async Task AdvanceStepAsync(Guid stepId, StepStatus status, string? note, string? blockerReason)
{
    var run = await RunForStepAsync(stepId);

    if (status == StepStatus.Completed)
    {
        var anyOpenSubStep = await _db.SubSteps
            .Where(s => s.WorkflowStepId == stepId)
            .AnyAsync(s => s.Status != StepStatus.Completed && s.Status != StepStatus.Skipped);
        if (anyOpenSubStep)
            throw new WorkflowException("Complete all sub-steps before completing this step.");
    }

    run.AdvanceStep(stepId, status, ActorType.User, note, blockerReason);
    await _db.SaveChangesAsync();
}
```

The guard runs *before* the existing domain call. Non-`Completed` transitions (Block, InProgress, etc.) skip the guard entirely.

- [ ] **Step 3: Build + run tests**

Run: `dotnet build`
Expected: succeeds.

Run: `dotnet test`
Expected: 67/67 passing. No new tests in this task; behavior tests for the guard land in Task 5.

If any existing test in `HappyPathTests` or `EmailServiceTests` fails because a step it tries to complete now has sub-steps (it shouldn't — none of those tests create sub-steps), STOP and report — something is off.

- [ ] **Step 4: Commit**

```bash
git add MortgageLaw.EdcTracker/Services/WorkflowService.cs
git commit -m "feat: WorkflowService sub-step lifecycle + parent-completion guard"
```

---

### Task 5: Parent-completion-guard integration tests

**Files:**
- Create: `tests/EdcTracker.Tests/SubStepBlocksParentTests.cs`

- [ ] **Step 1: Write the tests**

Create `tests/EdcTracker.Tests/SubStepBlocksParentTests.cs`:

```csharp
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class SubStepBlocksParentTests
{
    private static AppDbContext NewDb(out string path)
    {
        path = Path.Combine(Path.GetTempPath(), $"edc-substep-{Guid.NewGuid():N}.db");
        var opts = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={path}").Options;
        var db = new AppDbContext(opts);
        db.Database.Migrate();
        DbSeeder.SeedAsync(db).GetAwaiter().GetResult();
        return db;
    }

    [Fact]
    public async Task Cannot_complete_parent_step_while_open_sub_step_exists()
    {
        using var db = NewDb(out var path);
        var wf = new WorkflowService(db);
        var lender = await wf.CreateLenderAsync("Acme", $"acme-{Guid.NewGuid():N}"[..12], "Dana", "dana@acme.test", startUat: true);
        var run = await db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        var step1 = run.Steps.Single(s => s.SequenceNumber == 1);

        await wf.AddSubStepAsync(step1.Id, "Send marketplace request");

        var act = () => wf.AdvanceStepAsync(step1.Id, StepStatus.Completed, null, null);
        await act.Should().ThrowAsync<WorkflowException>().WithMessage("*sub-step*");

        db.Dispose();
        try { File.Delete(path); } catch { }
    }

    [Fact]
    public async Task Can_complete_parent_step_when_all_sub_steps_Completed_or_Skipped()
    {
        using var db = NewDb(out var path);
        var wf = new WorkflowService(db);
        var lender = await wf.CreateLenderAsync("Beta", $"beta-{Guid.NewGuid():N}"[..12], "Alex", "alex@beta.test", startUat: true);
        var run = await db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        var step1 = run.Steps.Single(s => s.SequenceNumber == 1);

        var subA = await wf.AddSubStepAsync(step1.Id, "First sub-step");
        var subB = await wf.AddSubStepAsync(step1.Id, "Second sub-step");

        // Walk subA NotStarted -> InProgress -> Completed
        await wf.AdvanceSubStepAsync(subA.Id, StepStatus.InProgress, null, null);
        await wf.AdvanceSubStepAsync(subA.Id, StepStatus.Completed, null, null);
        // Skip subB
        await wf.AdvanceSubStepAsync(subB.Id, StepStatus.Skipped, null, null);

        // Now the parent must complete cleanly.
        await wf.AdvanceStepAsync(step1.Id, StepStatus.Completed, null, null);

        var step1After = await db.Steps.FirstAsync(s => s.Id == step1.Id);
        step1After.Status.Should().Be(StepStatus.Completed);

        db.Dispose();
        try { File.Delete(path); } catch { }
    }
}
```

- [ ] **Step 2: Run tests**

Run: `dotnet test`
Expected: 69/69 passing (67 prior + 2 new).

- [ ] **Step 3: Commit**

```bash
git add tests/EdcTracker.Tests/SubStepBlocksParentTests.cs
git commit -m "test: parent step blocked by open sub-step; passes when all sub-steps closed"
```

---

### Task 6: AttachmentService + storage options + integration tests

**Files:**
- Create: `MortgageLaw.EdcTracker/Services/AttachmentStorageOptions.cs`
- Create: `MortgageLaw.EdcTracker/Services/AttachmentService.cs`
- Create: `tests/EdcTracker.Tests/AttachmentServiceTests.cs`
- Modify: `MortgageLaw.EdcTracker/Program.cs`
- Modify: `MortgageLaw.EdcTracker/appsettings.json`

- [ ] **Step 1: Create `AttachmentStorageOptions.cs`**

```csharp
namespace MortgageLaw.EdcTracker.Services;

public class AttachmentStorageOptions
{
    public string RootPath { get; set; } = "./data/artifacts";
    public long MaxBytes { get; set; } = 26_214_400;
}
```

- [ ] **Step 2: Write the failing tests**

Create `tests/EdcTracker.Tests/AttachmentServiceTests.cs`:

```csharp
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class AttachmentServiceTests : IDisposable
{
    private readonly string _root;
    private readonly string _dbPath;
    private readonly AppDbContext _db;
    private readonly WorkflowService _wf;
    private readonly AttachmentService _svc;

    public AttachmentServiceTests()
    {
        _root = Path.Combine(Path.GetTempPath(), $"edc-att-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_root);

        _dbPath = Path.Combine(Path.GetTempPath(), $"edc-att-{Guid.NewGuid():N}.db");
        var opts = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={_dbPath}").Options;
        _db = new AppDbContext(opts);
        _db.Database.Migrate();
        DbSeeder.SeedAsync(_db).GetAwaiter().GetResult();
        _wf = new WorkflowService(_db);
        var options = Options.Create(new AttachmentStorageOptions { RootPath = _root, MaxBytes = 1024 * 1024 });
        _svc = new AttachmentService(_db, options, _wf);
    }

    public void Dispose()
    {
        _db.Dispose();
        try { File.Delete(_dbPath); } catch { }
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private async Task<(LenderClient lender, WorkflowStep step)> NewLenderAndStep1()
    {
        var lender = await _wf.CreateLenderAsync("Acme",
            $"acme-{Guid.NewGuid():N}"[..12], "Dana", "dana@acme.test", startUat: true);
        var run = await _db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        var step1 = run.Steps.Single(s => s.SequenceNumber == 1);
        return (lender, step1);
    }

    private static IFormFile MakeFile(string name, string contentType, byte[] bytes)
    {
        var stream = new MemoryStream(bytes);
        return new FormFile(stream, 0, bytes.Length, "file", name)
        {
            Headers = new HeaderDictionary(),
            ContentType = contentType,
        };
    }

    [Fact]
    public async Task Upload_creates_row_and_file_on_disk()
    {
        var (lender, step) = await NewLenderAndStep1();
        var bytes = Encoding.UTF8.GetBytes("hello world");
        var file = MakeFile("hello.txt", "text/plain", bytes);

        var att = await _svc.UploadAsync(step.Id, subStepId: null, file: file, caption: "greeting");

        att.Should().NotBeNull();
        att.OriginalFileName.Should().Be("hello.txt");
        att.WorkflowStepId.Should().Be(step.Id);
        att.WorkflowSubStepId.Should().BeNull();
        att.SizeBytes.Should().Be(bytes.Length);
        att.Caption.Should().Be("greeting");

        var expectedDir = Path.Combine(_root, lender.Id.ToString("N"), step.Id.ToString("N"));
        Directory.Exists(expectedDir).Should().BeTrue();
        var expectedPath = Path.Combine(expectedDir, att.StoredFileName);
        File.Exists(expectedPath).Should().BeTrue();
        (await File.ReadAllBytesAsync(expectedPath)).Should().BeEquivalentTo(bytes);

        (await _db.Attachments.FindAsync(att.Id)).Should().NotBeNull();
    }

    [Fact]
    public async Task Upload_rejects_oversized_file()
    {
        var (_, step) = await NewLenderAndStep1();
        var big = new byte[1024 * 1024 + 1];   // 1 byte over MaxBytes
        var file = MakeFile("big.bin", "application/octet-stream", big);

        var act = () => _svc.UploadAsync(step.Id, null, file, null);
        await act.Should().ThrowAsync<WorkflowException>().WithMessage("*too large*");
    }

    [Fact]
    public async Task Upload_rejects_empty_file()
    {
        var (_, step) = await NewLenderAndStep1();
        var file = MakeFile("empty.txt", "text/plain", Array.Empty<byte>());
        var act = () => _svc.UploadAsync(step.Id, null, file, null);
        await act.Should().ThrowAsync<WorkflowException>().WithMessage("*empty*");
    }

    [Fact]
    public async Task Upload_rejects_subStep_not_belonging_to_step()
    {
        var (_, step) = await NewLenderAndStep1();
        // Add a sub-step on a *different* step so subStepId is real but doesn't belong to `step`.
        var run = await _db.Runs.Include(r => r.Steps).FirstAsync(r => r.Id == step.OnboardingRunId);
        var step2 = run.Steps.Single(s => s.SequenceNumber == 2);
        var foreignSub = await _wf.AddSubStepAsync(step2.Id, "foreign");

        var file = MakeFile("x.png", "image/png", new byte[] { 1, 2, 3 });
        var act = () => _svc.UploadAsync(step.Id, foreignSub.Id, file, null);
        await act.Should().ThrowAsync<WorkflowException>().WithMessage("*does not belong*");
    }

    [Fact]
    public async Task Upload_to_subStep_links_correctly()
    {
        var (_, step) = await NewLenderAndStep1();
        var sub = await _wf.AddSubStepAsync(step.Id, "sub a");
        var file = MakeFile("x.png", "image/png", new byte[] { 1, 2, 3 });
        var att = await _svc.UploadAsync(step.Id, sub.Id, file, null);
        att.WorkflowSubStepId.Should().Be(sub.Id);
    }

    [Fact]
    public async Task Upload_writes_AttachmentUploaded_audit_event_on_parent_step()
    {
        var (_, step) = await NewLenderAndStep1();
        var file = MakeFile("hi.png", "image/png", new byte[] { 1, 2, 3 });
        var att = await _svc.UploadAsync(step.Id, null, file, null);

        var events = await _db.StepEvents
            .Where(e => e.WorkflowStepId == step.Id && e.EventType == "AttachmentUploaded")
            .ToListAsync();
        events.Should().HaveCount(1);
        events[0].PayloadJson.Should().Contain(att.Id.ToString());
        events[0].PayloadJson.Should().Contain("hi.png");
    }

    [Fact]
    public async Task OpenForDownload_returns_stream_and_metadata()
    {
        var (_, step) = await NewLenderAndStep1();
        var bytes = Encoding.UTF8.GetBytes("payload");
        var file = MakeFile("doc.txt", "text/plain", bytes);
        var att = await _svc.UploadAsync(step.Id, null, file, null);

        var (stream, returned) = await _svc.OpenForDownloadAsync(att.Id);
        using (stream)
        {
            var read = new MemoryStream();
            await stream.CopyToAsync(read);
            read.ToArray().Should().BeEquivalentTo(bytes);
        }
        returned.Id.Should().Be(att.Id);
        returned.OriginalFileName.Should().Be("doc.txt");
    }

    [Fact]
    public async Task OpenForDownload_throws_when_file_missing_from_disk()
    {
        var (lender, step) = await NewLenderAndStep1();
        var file = MakeFile("doc.txt", "text/plain", Encoding.UTF8.GetBytes("payload"));
        var att = await _svc.UploadAsync(step.Id, null, file, null);

        // Manually delete the underlying file.
        var path = Path.Combine(_root, lender.Id.ToString("N"), step.Id.ToString("N"), att.StoredFileName);
        File.Delete(path);

        var act = () => _svc.OpenForDownloadAsync(att.Id);
        await act.Should().ThrowAsync<WorkflowException>().WithMessage("*missing from disk*");
    }

    [Fact]
    public async Task Delete_removes_row_and_file()
    {
        var (lender, step) = await NewLenderAndStep1();
        var file = MakeFile("doc.txt", "text/plain", Encoding.UTF8.GetBytes("x"));
        var att = await _svc.UploadAsync(step.Id, null, file, null);
        var path = Path.Combine(_root, lender.Id.ToString("N"), step.Id.ToString("N"), att.StoredFileName);
        File.Exists(path).Should().BeTrue();

        await _svc.DeleteAsync(att.Id);

        (await _db.Attachments.FindAsync(att.Id)).Should().BeNull();
        File.Exists(path).Should().BeFalse();
    }

    [Fact]
    public async Task Delete_succeeds_when_disk_file_already_missing()
    {
        var (lender, step) = await NewLenderAndStep1();
        var file = MakeFile("doc.txt", "text/plain", Encoding.UTF8.GetBytes("x"));
        var att = await _svc.UploadAsync(step.Id, null, file, null);
        var path = Path.Combine(_root, lender.Id.ToString("N"), step.Id.ToString("N"), att.StoredFileName);
        File.Delete(path);

        await _svc.DeleteAsync(att.Id);   // should not throw

        (await _db.Attachments.FindAsync(att.Id)).Should().BeNull();
    }

    [Fact]
    public async Task Delete_writes_AttachmentDeleted_audit_event()
    {
        var (_, step) = await NewLenderAndStep1();
        var file = MakeFile("doc.txt", "text/plain", Encoding.UTF8.GetBytes("x"));
        var att = await _svc.UploadAsync(step.Id, null, file, null);
        await _svc.DeleteAsync(att.Id);

        var events = await _db.StepEvents
            .Where(e => e.WorkflowStepId == step.Id && e.EventType == "AttachmentDeleted")
            .ToListAsync();
        events.Should().HaveCount(1);
        events[0].PayloadJson.Should().Contain("doc.txt");
    }
}
```

- [ ] **Step 3: Run to verify they fail**

Run: `dotnet build`
Expected: compile errors — `AttachmentService` doesn't exist yet.

- [ ] **Step 4: Implement `Services/AttachmentService.cs`**

```csharp
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;

namespace MortgageLaw.EdcTracker.Services;

public class AttachmentService
{
    private static readonly Regex SafeExtension = new(@"^\.?[a-z0-9]{0,15}$", RegexOptions.Compiled);

    private readonly AppDbContext _db;
    private readonly AttachmentStorageOptions _options;
    private readonly WorkflowService _wf;

    public AttachmentService(AppDbContext db, IOptions<AttachmentStorageOptions> options, WorkflowService wf)
    {
        _db = db;
        _options = options.Value;
        _wf = wf;
    }

    public async Task<Attachment> UploadAsync(Guid stepId, Guid? subStepId, IFormFile file, string? caption, CancellationToken ct = default)
    {
        if (file is null || file.Length == 0)
            throw new WorkflowException("File is empty.");
        if (file.Length > _options.MaxBytes)
            throw new WorkflowException($"File too large ({file.Length:N0} bytes; max {_options.MaxBytes:N0}).");

        var step = await _db.Steps.FindAsync(new object?[] { stepId }, ct)
            ?? throw new WorkflowException("Step not found.");

        var lenderId = await _db.Runs
            .Where(r => r.Id == step.OnboardingRunId)
            .Select(r => r.LenderClientId)
            .FirstAsync(ct);

        if (subStepId is { } subId)
        {
            var belongs = await _db.SubSteps.AnyAsync(s => s.Id == subId && s.WorkflowStepId == stepId, ct);
            if (!belongs) throw new WorkflowException("Sub-step does not belong to this step.");
        }

        var attachmentId = Guid.NewGuid();
        var rawExt = Path.GetExtension(file.FileName).ToLowerInvariant();
        var ext = (rawExt.Length <= 16 && SafeExtension.IsMatch(rawExt)) ? rawExt : "";
        var storedFileName = $"{attachmentId:N}{ext}";

        var dir = Path.Combine(_options.RootPath, lenderId.ToString("N"), stepId.ToString("N"));
        Directory.CreateDirectory(dir);
        var diskPath = Path.Combine(dir, storedFileName);

        try
        {
            await using var fs = File.Create(diskPath);
            await file.CopyToAsync(fs, ct);
        }
        catch (IOException)
        {
            try { File.Delete(diskPath); } catch { }
            throw new WorkflowException("Failed to save uploaded file.");
        }

        var contentType = string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType;
        var att = Attachment.Create(
            id: attachmentId,
            workflowStepId: stepId,
            workflowSubStepId: subStepId,
            originalFileName: file.FileName,
            storedFileName: storedFileName,
            contentType: contentType,
            sizeBytes: file.Length,
            caption: caption);

        _db.Attachments.Add(att);

        var payload = JsonSerializer.Serialize(new
        {
            attachmentId = att.Id,
            originalFileName = att.OriginalFileName,
            subStepId,
        });

        try
        {
            await _wf.AddSystemEventAsync(stepId, "AttachmentUploaded", payload);
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            try { File.Delete(diskPath); } catch { }
            throw;
        }

        return att;
    }

    public async Task<(Stream stream, Attachment attachment)> OpenForDownloadAsync(Guid attachmentId, CancellationToken ct = default)
    {
        var att = await _db.Attachments.FindAsync(new object?[] { attachmentId }, ct)
            ?? throw new WorkflowException("Attachment not found.");

        var lenderId = await _db.Runs
            .Where(r => r.Steps.Any(s => s.Id == att.WorkflowStepId))
            .Select(r => r.LenderClientId)
            .FirstAsync(ct);

        var path = Path.Combine(_options.RootPath, lenderId.ToString("N"), att.WorkflowStepId.ToString("N"), att.StoredFileName);
        if (!File.Exists(path))
            throw new WorkflowException("Attachment file missing from disk.");

        return (File.OpenRead(path), att);
    }

    public async Task DeleteAsync(Guid attachmentId, CancellationToken ct = default)
    {
        var att = await _db.Attachments.FindAsync(new object?[] { attachmentId }, ct)
            ?? throw new WorkflowException("Attachment not found.");

        var lenderId = await _db.Runs
            .Where(r => r.Steps.Any(s => s.Id == att.WorkflowStepId))
            .Select(r => r.LenderClientId)
            .FirstAsync(ct);

        var path = Path.Combine(_options.RootPath, lenderId.ToString("N"), att.WorkflowStepId.ToString("N"), att.StoredFileName);
        var originalName = att.OriginalFileName;
        var parentStepId = att.WorkflowStepId;

        _db.Attachments.Remove(att);

        var payload = JsonSerializer.Serialize(new { attachmentId = att.Id, originalFileName = originalName });
        await _wf.AddSystemEventAsync(parentStepId, "AttachmentDeleted", payload);
        await _db.SaveChangesAsync(ct);

        try { File.Delete(path); } catch { /* orphan file is OK */ }
    }
}
```

- [ ] **Step 5: Add the `Attachments` section to `appsettings.json`**

Insert this top-level key (alongside existing `Database`, `Logging`, `Encompass`, etc.):
```json
"Attachments": {
  "RootPath": "./data/artifacts",
  "MaxBytes": 26214400
}
```

Watch the trailing commas — JSON is strict.

- [ ] **Step 6: Register DI in `Program.cs`**

Alongside the existing `builder.Services.Configure<EncompassClientOptions>(...)` and `AddScoped<EncompassProbeService>()` lines from v0.3, add:

```csharp
builder.Services.Configure<AttachmentStorageOptions>(builder.Configuration.GetSection("Attachments"));
builder.Services.AddScoped<AttachmentService>();
```

`using MortgageLaw.EdcTracker.Services;` is already at the top.

- [ ] **Step 7: Run tests**

Run: `dotnet test`
Expected: 80/80 passing (69 prior + 11 new).

If a test fails with `Directory.Delete` race issues on Windows (the `try {} catch {}` swallows them, but xUnit may report a flaky teardown), that's harmless — tests still pass.

- [ ] **Step 8: Commit**

```bash
git add MortgageLaw.EdcTracker/Services/AttachmentStorageOptions.cs MortgageLaw.EdcTracker/Services/AttachmentService.cs MortgageLaw.EdcTracker/Program.cs MortgageLaw.EdcTracker/appsettings.json tests/EdcTracker.Tests/AttachmentServiceTests.cs
git commit -m "feat: AttachmentService + storage options + DI + integration tests"
```

---

### Task 7: Attachment download page

**Files:**
- Create: `MortgageLaw.EdcTracker/Pages/Lenders/Attachment.cshtml`
- Create: `MortgageLaw.EdcTracker/Pages/Lenders/Attachment.cshtml.cs`

- [ ] **Step 1: Create the PageModel**

```csharp
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;

namespace MortgageLaw.EdcTracker.Pages.Lenders;

public class AttachmentModel : PageModel
{
    private readonly AttachmentService _svc;
    public AttachmentModel(AttachmentService svc) => _svc = svc;

    public async Task<IActionResult> OnGetAsync(Guid id, CancellationToken ct)
    {
        try
        {
            var (stream, attachment) = await _svc.OpenForDownloadAsync(id, ct);
            return File(stream, attachment.ContentType, attachment.OriginalFileName);
        }
        catch (WorkflowException ex)
        {
            return NotFound(ex.Message);
        }
    }
}
```

- [ ] **Step 2: Create the view**

`MortgageLaw.EdcTracker/Pages/Lenders/Attachment.cshtml`:

```html
@page
@model MortgageLaw.EdcTracker.Pages.Lenders.AttachmentModel
@* No view content — OnGetAsync returns File(...) directly. *@
```

- [ ] **Step 3: Build + run tests**

Run: `dotnet build`
Expected: succeeds.

Run: `dotnet test`
Expected: 80/80 passing.

- [ ] **Step 4: Commit**

```bash
git add MortgageLaw.EdcTracker/Pages/Lenders/Attachment.cshtml MortgageLaw.EdcTracker/Pages/Lenders/Attachment.cshtml.cs
git commit -m "feat: /Lenders/Attachment download streaming page"
```

---

### Task 8: Step page sub-step + attachment UI sections + 8 new handlers

**Files:**
- Modify: `MortgageLaw.EdcTracker/Pages/Lenders/Step.cshtml.cs`
- Modify: `MortgageLaw.EdcTracker/Pages/Lenders/Step.cshtml`

This is the largest single task in the slice. Layout the diffs in two stages: PageModel first (adds the data loading + 8 handlers), then the view (adds the two new sections).

- [ ] **Step 1: Update `Step.cshtml.cs`**

Replace the entire file with:

```csharp
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;

namespace MortgageLaw.EdcTracker.Pages.Lenders;

public class StepModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly WorkflowService _wf;
    private readonly EmailService _email;
    private readonly AttachmentService _attachments;

    public StepModel(AppDbContext db, WorkflowService wf, EmailService email, AttachmentService attachments)
    {
        _db = db; _wf = wf; _email = email; _attachments = attachments;
    }

    public LenderClient Lender { get; private set; } = null!;
    public OnboardingRun Run { get; private set; } = null!;
    public WorkflowStep Step { get; private set; } = null!;
    public IReadOnlyList<WorkflowStepEvent> Events { get; private set; } = Array.Empty<WorkflowStepEvent>();
    public IReadOnlyList<EmailDraft> Drafts { get; private set; } = Array.Empty<EmailDraft>();
    public IReadOnlyList<TemplateDescriptor> Templates { get; private set; } = Array.Empty<TemplateDescriptor>();
    public IReadOnlyList<WorkflowSubStep> SubSteps { get; private set; } = Array.Empty<WorkflowSubStep>();

    private IReadOnlyDictionary<Guid?, List<Attachment>> _attachmentsByOwner = new Dictionary<Guid?, List<Attachment>>();
    public IReadOnlyList<Attachment> AttachmentsFor(Guid? subStepId) =>
        _attachmentsByOwner.TryGetValue(subStepId, out var list) ? list : Array.Empty<Attachment>();

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1000) return $"{bytes} B";
        if (bytes < 1_000_000) return $"{bytes / 1000.0:F1} KB";
        return $"{bytes / 1_000_000.0:F1} MB";
    }

    public async Task<IActionResult> OnGetAsync(Guid id, Guid stepId)
    {
        var lender = await _db.Lenders.FindAsync(id);
        if (lender is null) return NotFound();
        Lender = lender;

        var step = await _db.Steps
            .Include(s => s.Events)
            .FirstOrDefaultAsync(s => s.Id == stepId);
        if (step is null) return NotFound();
        Step = step;

        var run = await _db.Runs.FirstOrDefaultAsync(r => r.Id == step.OnboardingRunId);
        if (run is null || run.LenderClientId != id) return NotFound();
        Run = run;

        Events = step.Events.OrderByDescending(e => e.OccurredUtc).ToList();
        Drafts = await _db.EmailDrafts
            .Where(d => d.WorkflowStepId == stepId)
            .OrderByDescending(d => d.CreatedUtc)
            .ToListAsync();
        Templates = _email.TemplatesForRun(run);

        SubSteps = await _db.SubSteps
            .Where(s => s.WorkflowStepId == stepId)
            .OrderBy(s => s.SequenceNumber)
            .ToListAsync();

        var attachments = await _db.Attachments
            .Where(a => a.WorkflowStepId == stepId)
            .OrderBy(a => a.UploadedUtc)
            .ToListAsync();
        _attachmentsByOwner = attachments
            .GroupBy(a => a.WorkflowSubStepId)
            .ToDictionary(g => g.Key, g => g.ToList());

        return Page();
    }

    public Task<IActionResult> OnPostAdvanceAsync(Guid id, Guid stepId, StepStatus status, string? note, string? blocker)
        => RunSvc(id, stepId, () => _wf.AdvanceStepAsync(stepId, status, note, blocker));

    public Task<IActionResult> OnPostNoteAsync(Guid id, Guid stepId, string note)
        => RunSvc(id, stepId, () => _wf.AddNoteAsync(stepId, note));

    public Task<IActionResult> OnPostReassignAsync(Guid id, Guid stepId, OwnerRole owner)
        => RunSvc(id, stepId, () => _wf.ReassignAsync(stepId, owner));

    public async Task<IActionResult> OnPostGenerateEmailAsync(Guid id, Guid stepId, Guid runId, string templateKey)
    {
        try
        {
            var draft = await _email.GenerateDraftAsync(runId, stepId, templateKey);
            return RedirectToPage("EmailDraft", new { id = draft.Id, lenderId = id });
        }
        catch (WorkflowException ex)
        {
            TempData["Error"] = ex.Message;
            return RedirectToPage("Step", new { id, stepId });
        }
    }

    public Task<IActionResult> OnPostAddSubStepAsync(Guid id, Guid stepId, string displayName, OwnerRole? ownerRole)
        => RunSvc(id, stepId, () => _wf.AddSubStepAsync(stepId, displayName, ownerRole));

    public Task<IActionResult> OnPostAdvanceSubStepAsync(Guid id, Guid stepId, Guid subStepId, StepStatus status, string? note, string? blocker)
        => RunSvc(id, stepId, () => _wf.AdvanceSubStepAsync(subStepId, status, note, blocker));

    public Task<IActionResult> OnPostNoteSubStepAsync(Guid id, Guid stepId, Guid subStepId, string note)
        => RunSvc(id, stepId, () => _wf.AppendSubStepNoteAsync(subStepId, note));

    public Task<IActionResult> OnPostRenameSubStepAsync(Guid id, Guid stepId, Guid subStepId, string displayName)
        => RunSvc(id, stepId, () => _wf.RenameSubStepAsync(subStepId, displayName));

    public Task<IActionResult> OnPostReassignSubStepAsync(Guid id, Guid stepId, Guid subStepId, OwnerRole owner)
        => RunSvc(id, stepId, () => _wf.ReassignSubStepAsync(subStepId, owner));

    public Task<IActionResult> OnPostDeleteSubStepAsync(Guid id, Guid stepId, Guid subStepId)
        => RunSvc(id, stepId, () => _wf.DeleteSubStepAsync(subStepId));

    public Task<IActionResult> OnPostUploadAttachmentAsync(Guid id, Guid stepId, IFormFile file, string? caption, Guid? subStepId)
        => RunSvc(id, stepId, async () => { await _attachments.UploadAsync(stepId, subStepId, file, caption); });

    public Task<IActionResult> OnPostDeleteAttachmentAsync(Guid id, Guid stepId, Guid attachmentId)
        => RunSvc(id, stepId, () => _attachments.DeleteAsync(attachmentId));

    private async Task<IActionResult> RunSvc(Guid id, Guid stepId, Func<Task> action)
    {
        try { await action(); }
        catch (WorkflowException ex) { TempData["Error"] = ex.Message; }
        return RedirectToPage("Step", new { id, stepId });
    }
}
```

The constructor now takes 4 services. The 8 new handlers and the 2 new properties (`SubSteps`, `_attachmentsByOwner`) are added alongside the v0.4 ones. `RunSvc` is unchanged. The `FormatBytes` static helper supports the view.

- [ ] **Step 2: Update `Step.cshtml`**

Find the existing view. The current section order (after v0.4) is: Back link → header → TempData → Step details → Actions → Reassign → Emails → Audit log.

Insert two new sections **between Reassign and Emails**:

```html
@* ========== Sub-steps ========== *@
<article>
  <header><strong>Sub-steps</strong></header>

  <form method="post" asp-page-handler="AddSubStep"
        asp-route-id="@Model.Lender.Id" asp-route-stepId="@Model.Step.Id">
    <label>Add sub-step <input name="displayName" required placeholder="e.g. Submit marketplace request"></label>
    <label>Owner
      <select name="ownerRole">
        <option value="">(inherit parent: @Model.Step.OwnerRole)</option>
        @foreach (var role in Enum.GetValues<OwnerRole>())
        { <option value="@role">@role</option> }
      </select>
    </label>
    <button type="submit">Add</button>
  </form>

  @if (Model.SubSteps.Count == 0) { <small>No sub-steps yet.</small> }
  else
  {
    <table>
      <thead><tr><th>#</th><th>Name</th><th>Owner</th><th>Status</th><th>Actions</th></tr></thead>
      <tbody>
      @foreach (var sub in Model.SubSteps)
      {
        <tr>
          <td>@sub.SequenceNumber</td>
          <td>
            @sub.DisplayName
            @(string.IsNullOrEmpty(sub.Notes) ? "" : "📝")@(sub.BlockerReason is null ? "" : $" 🚩 {sub.BlockerReason}")
          </td>
          <td>@sub.OwnerRole</td>
          <td>@sub.Status</td>
          <td>
            @if (sub.Status is not StepStatus.Completed and not StepStatus.Skipped)
            {
              <form method="post" asp-page-handler="AdvanceSubStep"
                    asp-route-id="@Model.Lender.Id" asp-route-stepId="@Model.Step.Id"
                    style="display:inline">
                <input type="hidden" name="subStepId" value="@sub.Id" />
                <input type="hidden" name="status" value="@StepStatus.Completed" />
                <button type="submit">Done</button>
              </form>

              <details style="display:inline">
                <summary role="button" class="secondary outline">More</summary>

                <form method="post" asp-page-handler="AdvanceSubStep"
                      asp-route-id="@Model.Lender.Id" asp-route-stepId="@Model.Step.Id">
                  <input type="hidden" name="subStepId" value="@sub.Id" />
                  <input type="hidden" name="status" value="@StepStatus.Blocked" />
                  <label>Block reason <input name="blocker" required></label>
                  <button type="submit">Block</button>
                </form>

                <form method="post" asp-page-handler="NoteSubStep"
                      asp-route-id="@Model.Lender.Id" asp-route-stepId="@Model.Step.Id">
                  <input type="hidden" name="subStepId" value="@sub.Id" />
                  <label>Note <input name="note" required></label>
                  <button type="submit">Add note</button>
                </form>

                <form method="post" asp-page-handler="RenameSubStep"
                      asp-route-id="@Model.Lender.Id" asp-route-stepId="@Model.Step.Id">
                  <input type="hidden" name="subStepId" value="@sub.Id" />
                  <label>Rename <input name="displayName" value="@sub.DisplayName" required></label>
                  <button type="submit">Rename</button>
                </form>

                <form method="post" asp-page-handler="ReassignSubStep"
                      asp-route-id="@Model.Lender.Id" asp-route-stepId="@Model.Step.Id">
                  <input type="hidden" name="subStepId" value="@sub.Id" />
                  <label>Reassign
                    <select name="owner" required>
                      @foreach (var role in Enum.GetValues<OwnerRole>())
                      { <option value="@role" selected="@(role == sub.OwnerRole)">@role</option> }
                    </select>
                  </label>
                  <button type="submit">Reassign</button>
                </form>

                <form method="post" asp-page-handler="DeleteSubStep"
                      asp-route-id="@Model.Lender.Id" asp-route-stepId="@Model.Step.Id">
                  <input type="hidden" name="subStepId" value="@sub.Id" />
                  <button type="submit" class="contrast">Delete sub-step</button>
                </form>
              </details>

              <details style="display:inline">
                <summary role="button" class="secondary outline">Attach</summary>
                <form method="post" asp-page-handler="UploadAttachment"
                      asp-route-id="@Model.Lender.Id" asp-route-stepId="@Model.Step.Id"
                      enctype="multipart/form-data">
                  <input type="hidden" name="subStepId" value="@sub.Id" />
                  <label>File <input type="file" name="file" required></label>
                  <label>Caption <input name="caption"></label>
                  <button type="submit">Upload</button>
                </form>
              </details>
            }
            else
            {
              <details style="display:inline">
                <summary role="button" class="secondary outline">More</summary>
                <form method="post" asp-page-handler="DeleteSubStep"
                      asp-route-id="@Model.Lender.Id" asp-route-stepId="@Model.Step.Id">
                  <input type="hidden" name="subStepId" value="@sub.Id" />
                  <button type="submit" class="contrast">Delete sub-step</button>
                </form>
              </details>
            }

            @{ var subAtts = Model.AttachmentsFor(sub.Id); }
            @if (subAtts.Count > 0)
            {
              <ul>
              @foreach (var a in subAtts)
              {
                <li>
                  <small>
                    <a asp-page="Attachment" asp-route-id="@a.Id">@a.OriginalFileName</a>
                    (@MortgageLaw.EdcTracker.Pages.Lenders.StepModel.FormatBytes(a.SizeBytes))
                    @(a.Caption is null ? "" : $" · {a.Caption}")
                  </small>
                  <form method="post" asp-page-handler="DeleteAttachment"
                        asp-route-id="@Model.Lender.Id" asp-route-stepId="@Model.Step.Id"
                        style="display:inline">
                    <input type="hidden" name="attachmentId" value="@a.Id" />
                    <button type="submit" class="secondary outline">Remove</button>
                  </form>
                </li>
              }
              </ul>
            }
          </td>
        </tr>
      }
      </tbody>
    </table>
  }
</article>

@* ========== Step attachments ========== *@
<article>
  <header><strong>Step attachments</strong></header>

  <form method="post" asp-page-handler="UploadAttachment"
        asp-route-id="@Model.Lender.Id" asp-route-stepId="@Model.Step.Id"
        enctype="multipart/form-data">
    <label>File <input type="file" name="file" required></label>
    <label>Caption <input name="caption"></label>
    <button type="submit">Upload</button>
  </form>

  @{ var stepAtts = Model.AttachmentsFor(null); }
  @if (stepAtts.Count == 0) { <small>No attachments.</small> }
  else
  {
    <ul>
    @foreach (var a in stepAtts)
    {
      <li>
        <a asp-page="Attachment" asp-route-id="@a.Id">@a.OriginalFileName</a>
        <small>
          (@MortgageLaw.EdcTracker.Pages.Lenders.StepModel.FormatBytes(a.SizeBytes))
          · @a.ContentType · uploaded @a.UploadedUtc.ToString("yyyy-MM-dd HH:mm 'UTC'")
          @(a.Caption is null ? "" : $" · {a.Caption}")
        </small>
        <form method="post" asp-page-handler="DeleteAttachment"
              asp-route-id="@Model.Lender.Id" asp-route-stepId="@Model.Step.Id"
              style="display:inline">
          <input type="hidden" name="attachmentId" value="@a.Id" />
          <button type="submit" class="secondary outline">Remove</button>
        </form>
      </li>
    }
    </ul>
  }
</article>
```

These two `<article>` blocks go **between** the existing Reassign `<article>` block and the existing "Emails for this step" `<article>` block. The Audit log block remains last.

- [ ] **Step 3: Build + run tests**

Run: `dotnet build`
Expected: succeeds.

Run: `dotnet test`
Expected: 80/80 passing. No new tests in this task; behavior is verified via service-level tests from Tasks 1–6.

- [ ] **Step 4: Commit**

```bash
git add MortgageLaw.EdcTracker/Pages/Lenders/Step.cshtml MortgageLaw.EdcTracker/Pages/Lenders/Step.cshtml.cs
git commit -m "feat: Step page sub-step + attachment sections + 8 new handlers"
```

---

### Task 9: README + manual smoke + v0.5 tag

**Files:**
- Modify: `README.md`

The manual smoke step is interactive (browser + file uploads). Skip it in subagent execution; the user will run it manually. Complete Steps 2-5: README update, final build/test pass, commit, tag.

- [ ] **Step 1 (MANUAL — SKIP IN SUBAGENT EXECUTION):** Manual smoke test.

- [ ] **Step 2: Append a "Sub-steps and attachments" section to `README.md`**

After the existing "Per-step page (v0.4)" section, add:

```markdown
## Sub-steps and attachments (v0.5)

Every workflow step can be broken into ad-hoc sub-steps with their own status state machine, and any step or sub-step can host file attachments (any type, ≤25 MB).

- **Sub-steps** show up on the step page under a "Sub-steps" article. Add a sub-step with a name + owner, then walk it through the same status states the parent uses (NotStarted → InProgress → Blocked / Completed / Skipped). Completing the parent step is blocked while any sub-step is still open.
- **Attachments** attach to either a parent step or a sub-step. Click "Upload" on the parent's "Step attachments" article (parent-level) or "Attach" on a sub-step row (sub-step-level). Files stream to `data/artifacts/{lenderId}/{stepId}/` on disk; metadata lives in the SQLite database.
- Audit events for both features land on the parent step's existing event log.

Storage path and size cap are configurable in `appsettings.json` under the `Attachments` section.
```

- [ ] **Step 3: Final build + test pass**

Run: `dotnet build`
Expected: succeeds.

Run: `dotnet test`
Expected: 80/80 passing.

- [ ] **Step 4: Commit + tag**

The em-dash trap from v0.2 T10 / v0.3 T9 / v0.4 T3 is irrelevant here — the commit subject in this slice doesn't contain an em-dash. Plain `git commit -m` works:

```bash
git add README.md
git commit -m "docs: README v0.5 sub-steps and attachments section"
git tag v0.5-substeps-and-attachments
```

- [ ] **Step 5: Verify the tag**

Run: `git tag -l v0.5-substeps-and-attachments; git show v0.5-substeps-and-attachments --no-patch --format="%H %s"`
Expected: outputs `v0.5-substeps-and-attachments` and the most recent commit's SHA + subject (`docs: README v0.5 sub-steps and attachments section`).

---

## Self-review notes

- **Spec coverage:** every spec section maps to a task:
  - §3 (sub-step domain) → Task 1.
  - §4 (attachment domain + storage) → Task 2.
  - §5 (EF + migration) → Task 3.
  - §5.1 (WorkflowService sub-step methods + AdvanceStepAsync guard) → Task 4.
  - §5.2-5.6 (AttachmentService + DI + appsettings) → Task 6.
  - §6.5 (download page) → Task 7.
  - §6.1-6.4 (Step page sections + StepModel additions + handlers) → Task 8.
  - §7 (error handling) → woven through Tasks 1, 2, 4, 6.
  - §8 (testing) → Task 1 (10 tests), Task 2 (7 tests), Task 5 (2 tests), Task 6 (11 tests). Total ~30 new tests; suite ends at 80.
  - §9 (deferrals) → none of those features appear in any task — correctly absent.
  - §10 (migration / deployment) → Task 3 (migration) + Task 6 (DI + appsettings).
- **Test count:** 47 (prior) + 13 (T1) + 7 (T2) + 2 (T5) + 11 (T6) = **80 passing at end**.
- **Placeholder scan:** zero TBD / TODO. Every code change has the exact diff or full replacement shown.
- **Type consistency:**
  - `WorkflowSubStep.Create(Guid workflowStepId, string displayName, int sequenceNumber, OwnerRole ownerRole)` is consistent across T1 (definition), T4 (used by `WorkflowService.AddSubStepAsync`), and T5 (used by integration tests).
  - `Attachment.Create(Guid id, Guid workflowStepId, Guid? workflowSubStepId, string originalFileName, string storedFileName, string contentType, long sizeBytes, string? caption)` is consistent across T2 (definition) and T6 (consumption).
  - `WorkflowService.AddSubStepAsync(Guid stepId, string displayName, OwnerRole? ownerRole = null)` — same signature in T4 (definition), T5 (test usage), and T8 (`OnPostAddSubStepAsync` handler).
  - `AttachmentService.UploadAsync(Guid stepId, Guid? subStepId, IFormFile file, string? caption, CancellationToken ct = default)` — same in T6 (definition), T6 (test usage), and T8 (`OnPostUploadAttachmentAsync` handler — `ct` defaulted).
  - `StepStatus`, `OwnerRole`, `WorkflowException` references are project-wide enums/types from v0.1 — unchanged.
  - `WorkflowService.AddSystemEventAsync` was added in v0.3 — referenced verbatim in T4 and T6.
- **Cadence:** 9 tasks + 1 tag = 10 atomic commits. Larger than v0.4 (3) but smaller than v0.3 (10) — reflects the combined-slice scope the user chose.
- **Tag name:** `v0.5-substeps-and-attachments` (consistent with `v0.1-spine`, `v0.2-emails`, `v0.3-token-probe`, `v0.4-step-page`).
