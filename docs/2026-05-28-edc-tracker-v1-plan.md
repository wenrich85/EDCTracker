# EDC Tracker v1 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build a lean, server-rendered EDC onboarding tracker: create lenders, run the 14-step UAT/Production workflow manually, and see status on a dashboard and per-lender page.

**Architecture:** One ASP.NET Core 9 Razor Pages project. Rich domain entities hold the workflow state-machine logic (pure, unit-tested). A single `WorkflowService` persists via EF Core directly against SQLite. Razor Pages call the service. No separate API, no React, no clean-architecture layers, no concurrency tokens.

**Tech Stack:** .NET 9, ASP.NET Core Razor Pages, EF Core 9 + SQLite, Pico.css (CDN), xUnit + FluentAssertions.

Spec: `docs/2026-05-28-edc-tracker-v1-design.md`.

---

### Task 1: Solution skeleton + git

**Files:**
- Create: `EdcTracker.sln`, `MortgageLaw.EdcTracker/` (web project), `tests/EdcTracker.Tests/` (xunit)

- [ ] **Step 1: Create projects and solution**

Run from the project folder (`...\EDC Integration`):
```bash
dotnet new sln -n EdcTracker
dotnet new webapp -n MortgageLaw.EdcTracker -f net9.0
dotnet new xunit -o tests/EdcTracker.Tests -f net9.0
dotnet sln add MortgageLaw.EdcTracker/MortgageLaw.EdcTracker.csproj tests/EdcTracker.Tests/EdcTracker.Tests.csproj
dotnet add tests/EdcTracker.Tests reference MortgageLaw.EdcTracker/MortgageLaw.EdcTracker.csproj
```

- [ ] **Step 2: Add packages**

```bash
dotnet add MortgageLaw.EdcTracker package Microsoft.EntityFrameworkCore.Sqlite -v 9.0.0
dotnet add MortgageLaw.EdcTracker package Microsoft.EntityFrameworkCore.Design -v 9.0.0
dotnet add tests/EdcTracker.Tests package Microsoft.EntityFrameworkCore.Sqlite -v 9.0.0
dotnet add tests/EdcTracker.Tests package FluentAssertions -v 6.12.2
```

- [ ] **Step 3: Pin a local EF tool (the global one is v10; project targets net9)**

```bash
dotnet new tool-manifest
dotnet tool install dotnet-ef --version 9.0.0
```

- [ ] **Step 4: Build to verify**

Run: `dotnet build`
Expected: `Build succeeded. 0 Error(s)` (warnings OK — no strict gate this time).

- [ ] **Step 5: Init git (recommended — protects against another total loss) and commit**

```bash
git init
printf "bin/\nobj/\n*.db\n*.db-shm\n*.db-wal\ndata/\n.vs/\n" > .gitignore
git add -A
git commit -m "chore: scaffold solution (Razor Pages web + xunit tests)"
```

---

### Task 2: Domain enums and entities

**Files:**
- Create: `MortgageLaw.EdcTracker/Models/Enums.cs`
- Create: `MortgageLaw.EdcTracker/Models/LenderClient.cs`, `LenderContact.cs`, `OnboardingRun.cs`, `WorkflowStep.cs`, `WorkflowStepEvent.cs`, `WorkflowTemplate.cs`, `WorkflowException.cs`

- [ ] **Step 1: Create `Models/Enums.cs`**

```csharp
namespace MortgageLaw.EdcTracker.Models;

public enum EnvironmentType { UAT = 1, Production = 2 }
public enum LenderStatus { Prospect = 1, InOnboarding = 2, LiveUAT = 3, LiveProd = 4, Paused = 5, Cancelled = 6 }
public enum RunStatus { NotStarted = 1, InProgress = 2, Blocked = 3, Completed = 4, Cancelled = 5 }
public enum StepStatus { NotStarted = 1, Waiting = 2, InProgress = 3, Blocked = 4, Completed = 5, Skipped = 6 }
public enum OwnerRole { MortgageLaw = 1, LenderAdmin = 2, ICEEncompass = 3, MLInternal = 4 }
public enum ContactRole { EncompassAdmin = 1, ProjectLead = 2, TechContact = 3, Executive = 4 }
public enum ActorType { User = 1, System = 2 }
```

- [ ] **Step 2: Create `Models/WorkflowException.cs`**

```csharp
namespace MortgageLaw.EdcTracker.Models;

public class WorkflowException : Exception
{
    public WorkflowException(string message) : base(message) { }
}
```

- [ ] **Step 3: Create `Models/LenderContact.cs`**

```csharp
namespace MortgageLaw.EdcTracker.Models;

public class LenderContact
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid LenderClientId { get; private set; }
    public string FullName { get; private set; } = "";
    public string Email { get; private set; } = "";
    public ContactRole Role { get; private set; }
    public bool IsPrimary { get; private set; }

    private LenderContact() { }

    internal static LenderContact Create(Guid lenderId, string fullName, string email, ContactRole role, bool isPrimary)
    {
        if (string.IsNullOrWhiteSpace(fullName)) throw new WorkflowException("Contact name is required.");
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@')) throw new WorkflowException("A valid contact email is required.");
        return new LenderContact
        {
            LenderClientId = lenderId,
            FullName = fullName.Trim(),
            Email = email.Trim().ToLowerInvariant(),
            Role = role,
            IsPrimary = isPrimary
        };
    }

    internal void SetPrimary(bool isPrimary) => IsPrimary = isPrimary;
}
```

- [ ] **Step 4: Create `Models/LenderClient.cs`**

```csharp
namespace MortgageLaw.EdcTracker.Models;

public class LenderClient
{
    private readonly List<LenderContact> _contacts = new();

    public Guid Id { get; private set; } = Guid.NewGuid();
    public string Name { get; private set; } = "";
    public string Slug { get; private set; } = "";
    public LenderStatus Status { get; private set; } = LenderStatus.Prospect;
    public string? Notes { get; private set; }
    public DateTime CreatedUtc { get; private set; } = DateTime.UtcNow;

    public IReadOnlyList<LenderContact> Contacts => _contacts;

    private LenderClient() { }

    public static LenderClient Create(string name, string slug)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new WorkflowException("Lender name is required.");
        if (string.IsNullOrWhiteSpace(slug)) throw new WorkflowException("Slug is required.");
        return new LenderClient { Name = name.Trim(), Slug = slug.Trim().ToLowerInvariant() };
    }

    public LenderContact AddContact(string fullName, string email, ContactRole role, bool isPrimary)
    {
        if (isPrimary) foreach (var c in _contacts) c.SetPrimary(false);
        var contact = LenderContact.Create(Id, fullName, email, role, isPrimary);
        _contacts.Add(contact);
        return contact;
    }

    public void BeginOnboarding() { if (Status == LenderStatus.Prospect) Status = LenderStatus.InOnboarding; }
    public void MarkLiveUat() => Status = LenderStatus.LiveUAT;
    public void MarkLiveProd() => Status = LenderStatus.LiveProd;
}
```

- [ ] **Step 5: Create `Models/WorkflowStepEvent.cs`**

```csharp
namespace MortgageLaw.EdcTracker.Models;

public class WorkflowStepEvent
{
    public long Id { get; private set; }
    public Guid WorkflowStepId { get; private set; }
    public ActorType ActorType { get; private set; }
    public string EventType { get; private set; } = "";
    public string PayloadJson { get; private set; } = "";
    public DateTime OccurredUtc { get; private set; } = DateTime.UtcNow;

    private WorkflowStepEvent() { }

    internal static WorkflowStepEvent Create(Guid stepId, ActorType actor, string eventType, string payloadJson)
        => new() { WorkflowStepId = stepId, ActorType = actor, EventType = eventType, PayloadJson = payloadJson };
}
```

- [ ] **Step 6: Create `Models/WorkflowStep.cs`**

```csharp
namespace MortgageLaw.EdcTracker.Models;

public class WorkflowStep
{
    private readonly List<WorkflowStepEvent> _events = new();

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid OnboardingRunId { get; private set; }
    public string TemplateStepKey { get; private set; } = "";
    public string DisplayName { get; private set; } = "";
    public int SequenceNumber { get; private set; }
    public StepStatus Status { get; private set; } = StepStatus.NotStarted;
    public OwnerRole OwnerRole { get; private set; }
    public string? BlockerReason { get; private set; }
    public string? Notes { get; private set; }
    public DateTime? StartedUtc { get; private set; }
    public DateTime? CompletedUtc { get; private set; }

    public IReadOnlyList<WorkflowStepEvent> Events => _events;

    private WorkflowStep() { }

    internal static WorkflowStep Create(Guid runId, string key, string displayName, int seq, OwnerRole owner)
        => new() { OnboardingRunId = runId, TemplateStepKey = key, DisplayName = displayName, SequenceNumber = seq, OwnerRole = owner };

    public static bool IsValidTransition(StepStatus from, StepStatus to) => (from, to) switch
    {
        (StepStatus.NotStarted, StepStatus.Waiting) => true,
        (StepStatus.NotStarted, StepStatus.InProgress) => true,
        (StepStatus.NotStarted, StepStatus.Skipped) => true,
        (StepStatus.Waiting, StepStatus.InProgress) => true,
        (StepStatus.Waiting, StepStatus.Blocked) => true,
        (StepStatus.Waiting, StepStatus.Completed) => true,
        (StepStatus.Waiting, StepStatus.Skipped) => true,
        (StepStatus.InProgress, StepStatus.Waiting) => true,
        (StepStatus.InProgress, StepStatus.Blocked) => true,
        (StepStatus.InProgress, StepStatus.Completed) => true,
        (StepStatus.InProgress, StepStatus.Skipped) => true,
        (StepStatus.Blocked, StepStatus.InProgress) => true,
        (StepStatus.Blocked, StepStatus.Waiting) => true,
        (StepStatus.Blocked, StepStatus.Completed) => true,
        _ => false
    };

    internal void TransitionTo(StepStatus newStatus, ActorType actor, string? note = null, string? blockerReason = null)
    {
        if (!IsValidTransition(Status, newStatus))
            throw new WorkflowException($"Cannot move step '{DisplayName}' from {Status} to {newStatus}.");
        if (newStatus == StepStatus.Blocked && string.IsNullOrWhiteSpace(blockerReason))
            throw new WorkflowException("A blocker reason is required.");

        var from = Status;
        Status = newStatus;
        if (newStatus == StepStatus.InProgress && StartedUtc is null) StartedUtc = DateTime.UtcNow;
        if (newStatus is StepStatus.Completed or StepStatus.Skipped) CompletedUtc = DateTime.UtcNow;
        BlockerReason = newStatus == StepStatus.Blocked ? blockerReason!.Trim() : null;

        _events.Add(WorkflowStepEvent.Create(Id, actor, "StatusChanged", $"{{\"from\":\"{from}\",\"to\":\"{newStatus}\"}}"));
        if (!string.IsNullOrWhiteSpace(note)) AppendNote(note, actor);
    }

    internal void AppendNote(string note, ActorType actor)
    {
        if (string.IsNullOrWhiteSpace(note)) return;
        Notes = string.IsNullOrEmpty(Notes) ? note.Trim() : $"{Notes}\n---\n{note.Trim()}";
        _events.Add(WorkflowStepEvent.Create(Id, actor, "NoteAdded", $"{{\"length\":{note.Trim().Length}}}"));
    }

    internal void Reassign(OwnerRole owner, ActorType actor)
    {
        OwnerRole = owner;
        _events.Add(WorkflowStepEvent.Create(Id, actor, "OwnerChanged", $"{{\"to\":\"{owner}\"}}"));
    }
}
```

- [ ] **Step 7: Create `Models/OnboardingRun.cs`**

```csharp
namespace MortgageLaw.EdcTracker.Models;

public class OnboardingRun
{
    private readonly List<WorkflowStep> _steps = new();

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid LenderClientId { get; private set; }
    public EnvironmentType EnvironmentType { get; private set; }
    public Guid WorkflowTemplateId { get; private set; }
    public int WorkflowTemplateVersion { get; private set; }
    public RunStatus Status { get; private set; } = RunStatus.NotStarted;
    public DateTime? StartedUtc { get; private set; }
    public DateTime? CompletedUtc { get; private set; }
    public Guid? ParentRunId { get; private set; }

    public IReadOnlyList<WorkflowStep> Steps => _steps;

    private OnboardingRun() { }

    public static OnboardingRun Create(Guid lenderId, EnvironmentType env, Guid templateId, int version,
        IEnumerable<(string Key, string DisplayName, OwnerRole Owner)> stepDefs, Guid? parentRunId = null)
    {
        var run = new OnboardingRun
        {
            LenderClientId = lenderId, EnvironmentType = env,
            WorkflowTemplateId = templateId, WorkflowTemplateVersion = version, ParentRunId = parentRunId
        };
        var seq = 1;
        foreach (var d in stepDefs)
            run._steps.Add(WorkflowStep.Create(run.Id, d.Key, d.DisplayName, seq++, d.Owner));
        if (run._steps.Count == 0) throw new WorkflowException("A template must define at least one step.");
        return run;
    }

    public void Start(ActorType actor = ActorType.User)
    {
        if (Status != RunStatus.NotStarted) throw new WorkflowException($"Run is already {Status}.");
        Status = RunStatus.InProgress;
        StartedUtc = DateTime.UtcNow;
        _steps.OrderBy(s => s.SequenceNumber).First().TransitionTo(StepStatus.InProgress, actor);
    }

    public void AdvanceStep(Guid stepId, StepStatus newStatus, ActorType actor, string? note = null, string? blockerReason = null)
    {
        var step = _steps.FirstOrDefault(s => s.Id == stepId) ?? throw new WorkflowException("Step not found.");
        if (newStatus == StepStatus.Completed && !PredecessorsClosed(step))
            throw new WorkflowException($"Finish earlier steps before completing step #{step.SequenceNumber}.");
        step.TransitionTo(newStatus, actor, note, blockerReason);
        Recompute();
        AdvanceNextStep(actor);
    }

    public void AppendStepNote(Guid stepId, string note, ActorType actor)
        => (_steps.FirstOrDefault(s => s.Id == stepId) ?? throw new WorkflowException("Step not found.")).AppendNote(note, actor);

    public void ReassignStep(Guid stepId, OwnerRole owner, ActorType actor)
        => (_steps.FirstOrDefault(s => s.Id == stepId) ?? throw new WorkflowException("Step not found.")).Reassign(owner, actor);

    public bool CanPromoteToProduction => EnvironmentType == EnvironmentType.UAT && Status == RunStatus.Completed;

    private bool PredecessorsClosed(WorkflowStep step) =>
        _steps.Where(s => s.SequenceNumber < step.SequenceNumber)
              .All(s => s.Status is StepStatus.Completed or StepStatus.Skipped);

    private void Recompute()
    {
        if (_steps.All(s => s.Status is StepStatus.Completed or StepStatus.Skipped))
        {
            Status = RunStatus.Completed; CompletedUtc = DateTime.UtcNow; return;
        }
        Status = _steps.Any(s => s.Status == StepStatus.Blocked) ? RunStatus.Blocked : RunStatus.InProgress;
    }

    private void AdvanceNextStep(ActorType actor)
    {
        if (Status is RunStatus.Completed or RunStatus.Cancelled) return;
        var next = _steps.OrderBy(s => s.SequenceNumber).FirstOrDefault(s => s.Status == StepStatus.NotStarted);
        if (next is null) return;
        if (!_steps.Where(s => s.SequenceNumber < next.SequenceNumber).All(s => s.Status is StepStatus.Completed or StepStatus.Skipped)) return;
        next.TransitionTo(next.OwnerRole == OwnerRole.MortgageLaw ? StepStatus.InProgress : StepStatus.Waiting, actor);
    }
}
```

- [ ] **Step 8: Create `Models/WorkflowTemplate.cs`**

```csharp
using System.Text.Json;

namespace MortgageLaw.EdcTracker.Models;

public record TemplateStep(string Key, string DisplayName, int SequenceNumber, OwnerRole OwnerRole);

public class WorkflowTemplate
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public int Version { get; private set; }
    public EnvironmentType EnvironmentType { get; private set; }
    public string Name { get; private set; } = "";
    public string DefinitionJson { get; private set; } = "[]";
    public bool IsActive { get; private set; } = true;
    public DateTime CreatedUtc { get; private set; } = DateTime.UtcNow;

    private WorkflowTemplate() { }

    public static WorkflowTemplate Create(EnvironmentType env, int version, string name, IReadOnlyList<TemplateStep> steps)
        => new() { EnvironmentType = env, Version = version, Name = name, DefinitionJson = JsonSerializer.Serialize(steps) };

    public IReadOnlyList<TemplateStep> GetSteps()
        => JsonSerializer.Deserialize<List<TemplateStep>>(DefinitionJson) ?? new();

    public IEnumerable<(string, string, OwnerRole)> StepDefs()
        => GetSteps().OrderBy(s => s.SequenceNumber).Select(s => (s.Key, s.DisplayName, s.OwnerRole));
}
```

- [ ] **Step 9: Build + commit**

Run: `dotnet build`  → Expected: succeeds.
```bash
git add -A && git commit -m "feat: domain models and workflow state machine"
```

---

### Task 3: WorkflowEngine unit tests (TDD)

**Files:**
- Create: `tests/EdcTracker.Tests/WorkflowEngineTests.cs`

- [ ] **Step 1: Write the failing tests**

```csharp
using FluentAssertions;
using MortgageLaw.EdcTracker.Models;
using Xunit;

namespace EdcTracker.Tests;

public class WorkflowEngineTests
{
    private static OnboardingRun NewUatRun()
    {
        var steps = new (string, string, OwnerRole)[]
        {
            ("s1", "Step 1", OwnerRole.MortgageLaw),
            ("s2", "Step 2", OwnerRole.LenderAdmin),
            ("s3", "Step 3", OwnerRole.MortgageLaw),
        };
        var run = OnboardingRun.Create(Guid.NewGuid(), EnvironmentType.UAT, Guid.NewGuid(), 1, steps);
        run.Start();
        return run;
    }

    [Fact]
    public void Start_sets_first_step_in_progress_and_run_in_progress()
    {
        var run = NewUatRun();
        run.Status.Should().Be(RunStatus.InProgress);
        run.Steps.Single(s => s.SequenceNumber == 1).Status.Should().Be(StepStatus.InProgress);
        run.Steps.Single(s => s.SequenceNumber == 2).Status.Should().Be(StepStatus.NotStarted);
    }

    [Fact]
    public void Completing_a_step_advances_lender_owned_next_step_to_waiting()
    {
        var run = NewUatRun();
        var s1 = run.Steps.Single(s => s.SequenceNumber == 1);
        run.AdvanceStep(s1.Id, StepStatus.Completed, ActorType.User);
        run.Steps.Single(s => s.SequenceNumber == 2).Status.Should().Be(StepStatus.Waiting); // LenderAdmin -> Waiting
    }

    [Fact]
    public void Completing_a_step_advances_mortgagelaw_next_step_to_in_progress()
    {
        var run = NewUatRun();
        run.AdvanceStep(run.Steps.Single(s => s.SequenceNumber == 1).Id, StepStatus.Completed, ActorType.User);
        run.AdvanceStep(run.Steps.Single(s => s.SequenceNumber == 2).Id, StepStatus.Completed, ActorType.User);
        run.Steps.Single(s => s.SequenceNumber == 3).Status.Should().Be(StepStatus.InProgress); // MortgageLaw -> InProgress
    }

    [Fact]
    public void Cannot_complete_a_step_out_of_order()
    {
        var run = NewUatRun();
        var s3 = run.Steps.Single(s => s.SequenceNumber == 3);
        var act = () => run.AdvanceStep(s3.Id, StepStatus.Completed, ActorType.User);
        act.Should().Throw<WorkflowException>().WithMessage("*earlier steps*");
    }

    [Fact]
    public void Blocking_requires_a_reason_and_blocks_the_run()
    {
        var run = NewUatRun();
        var s1 = run.Steps.Single(s => s.SequenceNumber == 1);
        var act = () => run.AdvanceStep(s1.Id, StepStatus.Blocked, ActorType.User);
        act.Should().Throw<WorkflowException>().WithMessage("*blocker reason*");

        run.AdvanceStep(s1.Id, StepStatus.Blocked, ActorType.User, blockerReason: "waiting on lender");
        run.Status.Should().Be(RunStatus.Blocked);
        s1.BlockerReason.Should().Be("waiting on lender");
    }

    [Fact]
    public void Completing_all_steps_completes_the_run()
    {
        var run = NewUatRun();
        foreach (var seq in new[] { 1, 2, 3 })
            run.AdvanceStep(run.Steps.Single(s => s.SequenceNumber == seq).Id, StepStatus.Completed, ActorType.User);
        run.Status.Should().Be(RunStatus.Completed);
        run.CompletedUtc.Should().NotBeNull();
        run.CanPromoteToProduction.Should().BeTrue();
    }

    [Fact]
    public void Each_change_writes_an_audit_event()
    {
        var run = NewUatRun();
        var s1 = run.Steps.Single(s => s.SequenceNumber == 1);
        run.AdvanceStep(s1.Id, StepStatus.Completed, ActorType.User, note: "done");
        s1.Events.Select(e => e.EventType).Should().Contain("StatusChanged").And.Contain("NoteAdded");
    }
}
```

- [ ] **Step 2: Run to verify they pass** (the logic is implemented in Task 2)

Run: `dotnet test`
Expected: all WorkflowEngineTests PASS. If any fail, fix `Models/OnboardingRun.cs` / `WorkflowStep.cs` until green.

- [ ] **Step 3: Commit**

```bash
git add -A && git commit -m "test: workflow state-machine unit tests"
```

---

### Task 4: EF Core DbContext, conventions, and template seed

**Files:**
- Create: `MortgageLaw.EdcTracker/Data/AppDbContext.cs`
- Create: `MortgageLaw.EdcTracker/Data/WorkflowTemplates.cs`
- Create: `MortgageLaw.EdcTracker/Data/DbSeeder.cs`

- [ ] **Step 1: Create `Data/AppDbContext.cs`**

```csharp
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using MortgageLaw.EdcTracker.Models;

namespace MortgageLaw.EdcTracker.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<LenderClient> Lenders => Set<LenderClient>();
    public DbSet<LenderContact> Contacts => Set<LenderContact>();
    public DbSet<OnboardingRun> Runs => Set<OnboardingRun>();
    public DbSet<WorkflowStep> Steps => Set<WorkflowStep>();
    public DbSet<WorkflowStepEvent> StepEvents => Set<WorkflowStepEvent>();
    public DbSet<WorkflowTemplate> Templates => Set<WorkflowTemplate>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<LenderClient>(e =>
        {
            e.HasIndex(x => x.Slug).IsUnique();
            e.HasMany(x => x.Contacts).WithOne().HasForeignKey(c => c.LenderClientId).OnDelete(DeleteBehavior.Cascade);
            e.Navigation(x => x.Contacts).UsePropertyAccessMode(PropertyAccessMode.Field);
        });
        b.Entity<LenderContact>(e => e.HasIndex(x => new { x.LenderClientId, x.Email }).IsUnique());
        b.Entity<OnboardingRun>(e =>
        {
            e.HasMany(x => x.Steps).WithOne().HasForeignKey(s => s.OnboardingRunId).OnDelete(DeleteBehavior.Cascade);
            e.Navigation(x => x.Steps).UsePropertyAccessMode(PropertyAccessMode.Field);
            e.HasIndex(x => new { x.LenderClientId, x.EnvironmentType });
        });
        b.Entity<WorkflowStep>(e =>
        {
            e.HasMany(x => x.Events).WithOne().HasForeignKey(ev => ev.WorkflowStepId).OnDelete(DeleteBehavior.Cascade);
            e.Navigation(x => x.Events).UsePropertyAccessMode(PropertyAccessMode.Field);
            e.HasIndex(x => new { x.OnboardingRunId, x.SequenceNumber });
        });
        b.Entity<WorkflowTemplate>().HasIndex(x => new { x.EnvironmentType, x.Version }).IsUnique();

        foreach (var entity in b.Model.GetEntityTypes())
        {
            // Domain assigns its own Guid keys: stop EF treating a populated key as an existing row.
            var id = entity.FindProperty("Id");
            if (id is not null && id.ClrType == typeof(Guid)) id.ValueGenerated = ValueGenerated.Never;
            // Store enums as readable strings.
            foreach (var p in entity.GetProperties())
                if (p.ClrType.IsEnum) p.SetProviderClrType(typeof(string));
        }
    }
}
```

> Note: the `ValueGenerated.Never` convention is the fix for a real bug hit last time — without it EF issues UPDATE-instead-of-INSERT for child entities added to a tracked parent.

- [ ] **Step 2: Create `Data/WorkflowTemplates.cs` (canonical step lists)**

```csharp
using MortgageLaw.EdcTracker.Models;
using static MortgageLaw.EdcTracker.Models.OwnerRole;

namespace MortgageLaw.EdcTracker.Data;

public static class WorkflowTemplates
{
    public static IReadOnlyList<TemplateStep> Uat() =>
    [
        new("request_credentials",      "Request lender credentials via Encompass Marketplace", 1, MortgageLaw),
        new("await_credentials",        "Await lender credentials (Client ID/Secret, instance)", 2, LenderAdmin),
        new("store_credentials",        "Store credentials and validate token acquisition",      3, MortgageLaw),
        new("send_persona_instructions","Send lender persona/API user creation instructions",    4, MortgageLaw),
        new("await_persona_creation",   "Await lender confirmation of persona/user creation",     5, LenderAdmin),
        new("await_test_loan",          "Receive test loan number from lender",                   6, LenderAdmin),
        new("pull_test_loan",           "Pull loan data and documents from Encompass",            7, MortgageLaw),
        new("return_documents",         "Return generated documents to lender eFolder",           8, MortgageLaw),
        new("build_custom_form",        "Build custom order form in Form Builder, export .empkg", 9, MortgageLaw),
        new("deliver_form_package",     "Deliver .empkg to lender with install instructions",    10, MortgageLaw),
        new("await_form_install",       "Lender installs form in their Encompass environment",   11, LenderAdmin),
        new("await_loan_through_form",  "Lender sends a loan through the new form",               12, LenderAdmin),
        new("verify_ml5_receipt",       "Confirm loan received and processed in ML5",            13, MortgageLaw),
        new("signoff",                  "Environment sign-off and record completion",            14, MortgageLaw),
    ];

    public static IReadOnlyList<TemplateStep> Production() =>
    [
        new("transition_from_uat",      "Verify UAT complete and lender ready for Production",     1, MortgageLaw),
        new("request_credentials",      "Request lender Production credentials via Marketplace",   2, MortgageLaw),
        new("await_credentials",        "Await lender Production credentials",                      3, LenderAdmin),
        new("store_credentials",        "Store credentials and validate token acquisition",        4, MortgageLaw),
        new("send_persona_instructions","Send lender persona/API user creation instructions",      5, MortgageLaw),
        new("await_persona_creation",   "Await lender confirmation of persona/user creation",       6, LenderAdmin),
        new("await_test_loan",          "Receive a Production test loan number from lender",        7, LenderAdmin),
        new("pull_test_loan",           "Pull loan data and documents from Production Encompass",   8, MortgageLaw),
        new("return_documents",         "Return generated documents to Production eFolder",         9, MortgageLaw),
        new("import_form_into_prod",    "Import the existing custom form into Production",         10, MortgageLaw),
        new("await_form_install",       "Lender installs form in Production",                      11, LenderAdmin),
        new("await_loan_through_form",  "Lender sends a Production loan through the new form",     12, LenderAdmin),
        new("verify_ml5_receipt",       "Confirm Production loan received and processed in ML5",   13, MortgageLaw),
        new("signoff",                  "Production sign-off and go-live record",                 14, MortgageLaw),
    ];
}
```

- [ ] **Step 3: Create `Data/DbSeeder.cs`**

```csharp
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Models;

namespace MortgageLaw.EdcTracker.Data;

public static class DbSeeder
{
    public static async Task SeedAsync(AppDbContext db)
    {
        if (!await db.Templates.AnyAsync(t => t.EnvironmentType == EnvironmentType.UAT && t.Version == 1))
            db.Templates.Add(WorkflowTemplate.Create(EnvironmentType.UAT, 1, "UAT v1", WorkflowTemplates.Uat()));
        if (!await db.Templates.AnyAsync(t => t.EnvironmentType == EnvironmentType.Production && t.Version == 1))
            db.Templates.Add(WorkflowTemplate.Create(EnvironmentType.Production, 1, "Production v1", WorkflowTemplates.Production()));
        await db.SaveChangesAsync();
    }
}
```

- [ ] **Step 4: Build + commit**

Run: `dotnet build` → Expected: succeeds.
```bash
git add -A && git commit -m "feat: EF Core DbContext, conventions, and workflow template seed"
```

---

### Task 5: WorkflowService + Program wiring + migration

**Files:**
- Create: `MortgageLaw.EdcTracker/Services/WorkflowService.cs`
- Modify: `MortgageLaw.EdcTracker/Program.cs`
- Modify: `MortgageLaw.EdcTracker/appsettings.json`

- [ ] **Step 1: Create `Services/WorkflowService.cs`**

```csharp
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;

namespace MortgageLaw.EdcTracker.Services;

public class WorkflowService
{
    private readonly AppDbContext _db;
    public WorkflowService(AppDbContext db) => _db = db;

    public async Task<LenderClient> CreateLenderAsync(string name, string slug, string contactName, string contactEmail, bool startUat)
    {
        slug = slug.Trim().ToLowerInvariant();
        if (await _db.Lenders.AnyAsync(l => l.Slug == slug))
            throw new WorkflowException($"A lender with slug '{slug}' already exists.");
        var lender = LenderClient.Create(name, slug);
        lender.AddContact(contactName, contactEmail, ContactRole.ProjectLead, isPrimary: true);
        _db.Lenders.Add(lender);
        await _db.SaveChangesAsync();
        if (startUat) await StartRunAsync(lender.Id, EnvironmentType.UAT);
        return lender;
    }

    public async Task<OnboardingRun> StartRunAsync(Guid lenderId, EnvironmentType env)
    {
        var lender = await _db.Lenders.FindAsync(lenderId) ?? throw new WorkflowException("Lender not found.");
        if (await _db.Runs.AnyAsync(r => r.LenderClientId == lenderId && r.EnvironmentType == env && r.Status != RunStatus.Cancelled))
            throw new WorkflowException($"An active {env} run already exists.");
        var template = await ActiveTemplateAsync(env);
        var run = OnboardingRun.Create(lenderId, env, template.Id, template.Version, template.StepDefs());
        run.Start();
        if (env == EnvironmentType.UAT) lender.BeginOnboarding();
        _db.Runs.Add(run);
        await _db.SaveChangesAsync();
        return run;
    }

    public async Task AdvanceStepAsync(Guid stepId, StepStatus status, string? note, string? blockerReason)
    {
        var run = await RunForStepAsync(stepId);
        run.AdvanceStep(stepId, status, ActorType.User, note, blockerReason);
        await _db.SaveChangesAsync();
    }

    public async Task AddNoteAsync(Guid stepId, string note)
    {
        var run = await RunForStepAsync(stepId);
        run.AppendStepNote(stepId, note, ActorType.User);
        await _db.SaveChangesAsync();
    }

    public async Task ReassignAsync(Guid stepId, OwnerRole owner)
    {
        var run = await RunForStepAsync(stepId);
        run.ReassignStep(stepId, owner, ActorType.User);
        await _db.SaveChangesAsync();
    }

    public async Task<OnboardingRun> PromoteToProductionAsync(Guid uatRunId)
    {
        var uat = await _db.Runs.Include(r => r.Steps).FirstOrDefaultAsync(r => r.Id == uatRunId)
            ?? throw new WorkflowException("Run not found.");
        if (!uat.CanPromoteToProduction) throw new WorkflowException("UAT run must be Completed first.");
        var lender = await _db.Lenders.FindAsync(uat.LenderClientId) ?? throw new WorkflowException("Lender not found.");
        var template = await ActiveTemplateAsync(EnvironmentType.Production);
        var prod = OnboardingRun.Create(lender.Id, EnvironmentType.Production, template.Id, template.Version, template.StepDefs(), parentRunId: uat.Id);
        prod.Start();
        lender.MarkLiveUat();
        _db.Runs.Add(prod);
        await _db.SaveChangesAsync();
        return prod;
    }

    private async Task<WorkflowTemplate> ActiveTemplateAsync(EnvironmentType env) =>
        await _db.Templates.Where(t => t.EnvironmentType == env && t.IsActive)
            .OrderByDescending(t => t.Version).FirstOrDefaultAsync()
        ?? throw new WorkflowException($"No active {env} template.");

    private async Task<OnboardingRun> RunForStepAsync(Guid stepId)
    {
        var step = await _db.Steps.FindAsync(stepId) ?? throw new WorkflowException("Step not found.");
        return await _db.Runs.Include(r => r.Steps).FirstAsync(r => r.Id == step.OnboardingRunId);
    }
}
```

- [ ] **Step 2: Replace `Program.cs`**

```csharp
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Services;

var builder = WebApplication.CreateBuilder(args);

var dbPath = builder.Configuration["Database:Path"] ?? "./data/edc-tracker.db";
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(dbPath))!);
builder.Services.AddDbContext<AppDbContext>(o => o.UseSqlite($"Data Source={dbPath}"));
builder.Services.AddScoped<WorkflowService>();
builder.Services.AddRazorPages();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();
    await DbSeeder.SeedAsync(db);
}

app.UseStaticFiles();
app.MapRazorPages();
app.Run();

public partial class Program { } // for WebApplicationFactory in tests
```

- [ ] **Step 3: Set `appsettings.json` Database path**

Add to `MortgageLaw.EdcTracker/appsettings.json` (alongside the existing `Logging`/`AllowedHosts` keys):
```json
"Database": { "Path": "./data/edc-tracker.db" }
```

- [ ] **Step 4: Create the initial migration**

```bash
dotnet tool run dotnet-ef migrations add Initial --project MortgageLaw.EdcTracker
```
Expected: a `Migrations/` folder appears under the web project; `Build succeeded`.

- [ ] **Step 5: Run once to confirm DB + seed**

```bash
dotnet run --project MortgageLaw.EdcTracker &
sleep 8
curl -s http://localhost:5000/ -o /dev/null -w "%{http_code}\n"   # expect 200 (or the port shown in console)
```
Stop the app (Ctrl+C / kill). Expected: `data/edc-tracker.db` exists; console shows migration + no errors.

- [ ] **Step 6: Commit**

```bash
git add -A && git commit -m "feat: WorkflowService, DI/startup wiring, initial migration"
```

---

### Task 6: Dashboard page (Index)

**Files:**
- Modify: `MortgageLaw.EdcTracker/Pages/Index.cshtml` and `Index.cshtml.cs`
- Modify: `MortgageLaw.EdcTracker/Pages/Shared/_Layout.cshtml` (add Pico.css)

- [ ] **Step 1: Add Pico.css to `_Layout.cshtml`**

In `<head>`, add:
```html
<link rel="stylesheet" href="https://cdn.jsdelivr.net/npm/@@picocss/pico@2/css/pico.min.css">
```
(Note the doubled `@@` — Razor escapes `@`.) Replace the default body content with `<main class="container">@RenderBody()</main>`.

- [ ] **Step 2: Replace `Pages/Index.cshtml.cs`**

```csharp
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;

namespace MortgageLaw.EdcTracker.Pages;

public class IndexModel : PageModel
{
    private readonly AppDbContext _db;
    public IndexModel(AppDbContext db) => _db = db;

    public record Row(Guid LenderId, string Lender, string Env, string RunStatus, int StepNo, string? Step, string? Owner, int Days, bool Blocked);
    public List<Row> Rows { get; private set; } = new();

    public async Task OnGetAsync()
    {
        var runs = await _db.Runs.Include(r => r.Steps).Where(r => r.Status != RunStatus.Cancelled).ToListAsync();
        var lenders = await _db.Lenders.ToDictionaryAsync(l => l.Id, l => l.Name);
        Rows = runs.Select(r =>
        {
            var cur = r.Steps.Where(s => s.Status is not StepStatus.Completed and not StepStatus.Skipped)
                             .OrderBy(s => s.SequenceNumber).FirstOrDefault();
            var days = cur?.StartedUtc is null ? 0 : Math.Max(0, (int)(DateTime.UtcNow - cur.StartedUtc.Value).TotalDays);
            return new Row(r.LenderClientId, lenders.GetValueOrDefault(r.LenderClientId, "?"), r.EnvironmentType.ToString(),
                r.Status.ToString(), cur?.SequenceNumber ?? r.Steps.Count, cur?.DisplayName, cur?.OwnerRole.ToString(),
                days, r.Steps.Any(s => s.Status == StepStatus.Blocked));
        }).OrderByDescending(x => x.Days).ToList();
    }
}
```

- [ ] **Step 3: Replace `Pages/Index.cshtml`**

```html
@page
@model MortgageLaw.EdcTracker.Pages.IndexModel
@{ ViewData["Title"] = "Dashboard"; }

<hgroup><h1>Onboarding dashboard</h1><p>Active UAT and Production runs</p></hgroup>
<p><a role="button" href="/Lenders/Create">+ Add lender</a></p>

@if (Model.Rows.Count == 0)
{
    <article>No lenders yet. <a href="/Lenders/Create">Add your first lender</a>.</article>
}
else
{
    <table>
      <thead><tr><th>Lender</th><th>Env</th><th>Run</th><th>Current step</th><th>Owner</th><th>Days</th><th></th></tr></thead>
      <tbody>
      @foreach (var r in Model.Rows)
      {
        <tr>
          <td><a href="/Lenders/Detail?id=@r.LenderId">@r.Lender</a></td>
          <td>@r.Env</td>
          <td>@r.RunStatus @(r.Blocked ? "🚩" : "")</td>
          <td>#@r.StepNo @r.Step</td>
          <td>@r.Owner</td>
          <td>@r.Days</td>
          <td><a href="/Lenders/Detail?id=@r.LenderId">open</a></td>
        </tr>
      }
      </tbody>
    </table>
}
```

- [ ] **Step 4: Build + commit**

Run: `dotnet build` → succeeds.
```bash
git add -A && git commit -m "feat: dashboard page"
```

---

### Task 7: Create-lender page

**Files:**
- Create: `MortgageLaw.EdcTracker/Pages/Lenders/Create.cshtml` and `Create.cshtml.cs`

- [ ] **Step 1: Create `Pages/Lenders/Create.cshtml.cs`**

```csharp
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;

namespace MortgageLaw.EdcTracker.Pages.Lenders;

public class CreateModel : PageModel
{
    private readonly WorkflowService _svc;
    public CreateModel(WorkflowService svc) => _svc = svc;

    [BindProperty] public string Name { get; set; } = "";
    [BindProperty] public string Slug { get; set; } = "";
    [BindProperty] public string ContactName { get; set; } = "";
    [BindProperty] public string ContactEmail { get; set; } = "";
    [BindProperty] public bool StartUat { get; set; } = true;

    public void OnGet() { }

    public async Task<IActionResult> OnPostAsync()
    {
        try
        {
            var lender = await _svc.CreateLenderAsync(Name, Slug, ContactName, ContactEmail, StartUat);
            return RedirectToPage("Detail", new { id = lender.Id });
        }
        catch (WorkflowException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            return Page();
        }
    }
}
```

- [ ] **Step 2: Create `Pages/Lenders/Create.cshtml`**

```html
@page
@model MortgageLaw.EdcTracker.Pages.Lenders.CreateModel
@{ ViewData["Title"] = "Add lender"; }

<h1>Add lender</h1>
<p><a href="/">&larr; Dashboard</a></p>
<div asp-validation-summary="All" class="contrast"></div>

<form method="post">
  <label>Lender name <input asp-for="Name" required></label>
  <label>Slug (url id) <input asp-for="Slug" required placeholder="acme-mortgage"></label>
  <label>Primary contact name <input asp-for="ContactName" required></label>
  <label>Primary contact email <input asp-for="ContactEmail" type="email" required></label>
  <label><input asp-for="StartUat" type="checkbox"> Start UAT run immediately</label>
  <button type="submit">Create</button>
</form>
```

- [ ] **Step 3: Build + commit**

Run: `dotnet build` → succeeds.
```bash
git add -A && git commit -m "feat: create-lender page"
```

---

### Task 8: Lender detail / status page

**Files:**
- Create: `MortgageLaw.EdcTracker/Pages/Lenders/Detail.cshtml` and `Detail.cshtml.cs`

- [ ] **Step 1: Create `Pages/Lenders/Detail.cshtml.cs`**

```csharp
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;

namespace MortgageLaw.EdcTracker.Pages.Lenders;

public class DetailModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly WorkflowService _svc;
    public DetailModel(AppDbContext db, WorkflowService svc) { _db = db; _svc = svc; }

    public LenderClient Lender { get; private set; } = null!;
    public List<OnboardingRun> Runs { get; private set; } = new();

    public async Task<IActionResult> OnGetAsync(Guid id)
    {
        var lender = await _db.Lenders.Include(l => l.Contacts).FirstOrDefaultAsync(l => l.Id == id);
        if (lender is null) return NotFound();
        Lender = lender;
        Runs = await _db.Runs.Include(r => r.Steps).Where(r => r.LenderClientId == id)
                             .OrderBy(r => r.EnvironmentType).ToListAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAdvanceAsync(Guid id, Guid stepId, StepStatus status, string? note, string? blocker)
        => await Run(id, () => _svc.AdvanceStepAsync(stepId, status, note, blocker));

    public async Task<IActionResult> OnPostNoteAsync(Guid id, Guid stepId, string note)
        => await Run(id, () => _svc.AddNoteAsync(stepId, note));

    public async Task<IActionResult> OnPostStartAsync(Guid id, EnvironmentType env)
        => await Run(id, () => _svc.StartRunAsync(id, env));

    public async Task<IActionResult> OnPostPromoteAsync(Guid id, Guid runId)
        => await Run(id, () => _svc.PromoteToProductionAsync(runId));

    private async Task<IActionResult> Run(Guid id, Func<Task> action)
    {
        try { await action(); }
        catch (WorkflowException ex) { TempData["Error"] = ex.Message; }
        return RedirectToPage("Detail", new { id });
    }
}
```

> The page-handler methods set `TempData["Error"]` on a `WorkflowException`; the view reads `TempData["Error"]`. Handler names map to the `asp-page-handler` values in the form tags below (`Advance`, `Note`, `Start`, `Promote`).

- [ ] **Step 2: Create `Pages/Lenders/Detail.cshtml`**

```html
@page
@using MortgageLaw.EdcTracker.Models
@model MortgageLaw.EdcTracker.Pages.Lenders.DetailModel
@{ ViewData["Title"] = Model.Lender.Name; }

<p><a href="/">&larr; Dashboard</a></p>
<hgroup><h1>@Model.Lender.Name</h1><p>Status: @Model.Lender.Status</p></hgroup>

@if (TempData["Error"] is string err) { <article class="contrast">@err</article> }

<h3>Contacts</h3>
<ul>@foreach (var c in Model.Lender.Contacts) { <li>@c.FullName — @c.Email (@c.Role)@(c.IsPrimary ? " ⭐" : "")</li> }</ul>

@foreach (var env in new[] { EnvironmentType.UAT, EnvironmentType.Production })
{
    var run = Model.Runs.FirstOrDefault(r => r.EnvironmentType == env);
    <article>
      <header><strong>@env</strong> @(run is null ? "(not started)" : $"— {run.Status}")</header>

      @if (run is null)
      {
        <form method="post" asp-page-handler="Start" asp-route-id="@Model.Lender.Id">
          <input type="hidden" name="env" value="@env" />
          <button type="submit">Start @env run</button>
        </form>
      }
      else
      {
        var next = run.Steps.Where(s => s.Status is not StepStatus.Completed and not StepStatus.Skipped)
                            .OrderBy(s => s.SequenceNumber).FirstOrDefault();
        if (next is not null) { <p><strong>Next action:</strong> #@next.SequenceNumber @next.DisplayName — owner @next.OwnerRole</p> }

        <table>
          <thead><tr><th>#</th><th>Step</th><th>Owner</th><th>Status</th><th>Actions</th></tr></thead>
          <tbody>
          @foreach (var s in run.Steps.OrderBy(x => x.SequenceNumber))
          {
            <tr>
              <td>@s.SequenceNumber</td>
              <td>@s.DisplayName @(string.IsNullOrEmpty(s.Notes) ? "" : "📝")@(s.BlockerReason is null ? "" : $" 🚩 {s.BlockerReason}")</td>
              <td>@s.OwnerRole</td>
              <td>@s.Status</td>
              <td>
                @if (s.Status is not StepStatus.Completed and not StepStatus.Skipped)
                {
                  <form method="post" asp-page-handler="Advance" asp-route-id="@Model.Lender.Id" style="display:inline">
                    <input type="hidden" name="stepId" value="@s.Id" />
                    <input type="hidden" name="status" value="@StepStatus.Completed" />
                    <button type="submit">Complete</button>
                  </form>
                  <details style="display:inline">
                    <summary role="button" class="secondary outline">Block</summary>
                    <form method="post" asp-page-handler="Advance" asp-route-id="@Model.Lender.Id">
                      <input type="hidden" name="stepId" value="@s.Id" />
                      <input type="hidden" name="status" value="@StepStatus.Blocked" />
                      <input name="blocker" placeholder="reason" required />
                      <button type="submit">Save blocker</button>
                    </form>
                  </details>
                  <details style="display:inline">
                    <summary role="button" class="secondary outline">Note</summary>
                    <form method="post" asp-page-handler="Note" asp-route-id="@Model.Lender.Id">
                      <input type="hidden" name="stepId" value="@s.Id" />
                      <input name="note" placeholder="note" required />
                      <button type="submit">Add note</button>
                    </form>
                  </details>
                }
              </td>
            </tr>
          }
          </tbody>
        </table>

        @if (run.CanPromoteToProduction && Model.Runs.All(r => r.EnvironmentType != EnvironmentType.Production))
        {
          <form method="post" asp-page-handler="Promote" asp-route-id="@Model.Lender.Id">
            <input type="hidden" name="runId" value="@run.Id" />
            <button type="submit">Begin Production onboarding</button>
          </form>
        }
      }
    </article>
}
```

- [ ] **Step 3: Build + run, click through the golden path in a browser**

Run: `dotnet run --project MortgageLaw.EdcTracker`
Manually: create a lender (Start UAT on) → on detail, Complete each step top-to-bottom → run shows Completed → "Begin Production onboarding" appears → click → Production run appears with its own steps. Try Block (requires reason) and Note. Verify dashboard reflects current step + days.

- [ ] **Step 4: Commit**

```bash
git add -A && git commit -m "feat: lender detail/status page with step actions and promote"
```

---

### Task 9: Happy-path integration test

**Files:**
- Create: `tests/EdcTracker.Tests/HappyPathTests.cs`

- [ ] **Step 1: Write the test (drives WorkflowService against a real SQLite file DB)**

```csharp
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class HappyPathTests
{
    private static AppDbContext NewDb(out string path)
    {
        path = Path.Combine(Path.GetTempPath(), $"edc-test-{Guid.NewGuid():N}.db");
        var opts = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={path}").Options;
        var db = new AppDbContext(opts);
        db.Database.Migrate();
        DbSeeder.SeedAsync(db).GetAwaiter().GetResult();
        return db;
    }

    [Fact]
    public async Task Create_walk_uat_then_promote_to_production()
    {
        using var db = NewDb(out var path);
        var svc = new WorkflowService(db);

        var lender = await svc.CreateLenderAsync("Acme", $"acme-{Guid.NewGuid():N}"[..12], "Dana", "dana@acme.test", startUat: true);

        var uat = await db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        uat.Status.Should().Be(RunStatus.InProgress);
        uat.Steps.Should().HaveCount(14);

        for (var guard = 0; guard < 20; guard++)
        {
            var run = await db.Runs.Include(r => r.Steps).FirstAsync(r => r.Id == uat.Id);
            if (run.Status == RunStatus.Completed) break;
            var active = run.Steps.OrderBy(s => s.SequenceNumber)
                .First(s => s.Status is not StepStatus.Completed and not StepStatus.Skipped);
            await svc.AdvanceStepAsync(active.Id, StepStatus.Completed, null, null);
        }

        (await db.Runs.FirstAsync(r => r.Id == uat.Id)).Status.Should().Be(RunStatus.Completed);

        var prod = await svc.PromoteToProductionAsync(uat.Id);
        prod.EnvironmentType.Should().Be(EnvironmentType.Production);
        prod.ParentRunId.Should().Be(uat.Id);
        prod.Steps.Should().HaveCount(14);

        db.Dispose();
        try { File.Delete(path); } catch { /* best effort */ }
    }
}
```

- [ ] **Step 2: Run the full suite**

Run: `dotnet test`
Expected: all unit tests + this happy-path test PASS.

- [ ] **Step 3: Commit**

```bash
git add -A && git commit -m "test: end-to-end create -> walk UAT -> promote to production"
```

---

### Task 10: README + tag

**Files:**
- Create: `README.md`

- [ ] **Step 1: Write a short `README.md`**

Include: what it is (one paragraph), "Run locally" (`dotnet run --project MortgageLaw.EdcTracker`, open the printed URL), "Tests" (`dotnet test`), "Where the data lives" (`MortgageLaw.EdcTracker/data/edc-tracker.db`), and a link to `docs/2026-05-28-edc-tracker-v1-design.md`.

- [ ] **Step 2: Commit + tag**

```bash
git add -A && git commit -m "docs: README"
git tag v0.1-spine
```

---

## Self-Review notes

- **Spec coverage:** lenders+contacts (Task 2,7), runs+14-step templates (Task 2,4), state machine + auto-advance + promote (Task 2,3,5), dashboard (Task 6), status page with complete/block/note/promote (Task 8), seed on startup (Task 4,5), tests (Task 3,9). Deferred items (email, probes, auth, realtime) intentionally absent.
- **Known correction baked in:** `ValueGenerated.Never` convention (Task 4) — the EF insert-vs-update bug from the prior attempt.
- **Error handling:** page handlers catch `WorkflowException` → `TempData["Error"]` → shown on the detail page; no Result<T> ceremony.
- **No concurrency tokens, no analyzer gate, no Node** — by design.
