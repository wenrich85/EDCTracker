# Sub-Step Templates (v0.7) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add admin-editable sub-step templates keyed by `(TemplateStepKey, EnvironmentType)` plus eager seeding into `WorkflowService.StartRunAsync` so that creating a new lender run materializes the default sub-step checklist for every matching step.

**Architecture:** Two new aggregates (`SubStepTemplate` + `SubStepTemplateItem`) with a parent-child relationship, one new service (`SubStepTemplateService`) for editor CRUD, two new Razor Pages (`/Templates` list + `/Templates/Edit` editor), a one-line dashboard link, and a single new `SeedSubStepsFromTemplatesAsync` helper call inside the existing `WorkflowService.StartRunAsync`. Zero new NuGet dependencies. One combined migration.

**Tech Stack:** .NET 9, ASP.NET Core Razor Pages, EF Core 9 + SQLite, Pico.css, xUnit + FluentAssertions.

Spec: `docs/superpowers/specs/2026-06-02-substep-templates-design.md`.

Branch is `master` (consistent with v0.1–v0.6). Targeted `git add` for every commit — `.claude/`, `run.*.log`, `data/` runtime contents, and the SQLite DB stay untracked.

---

### Task 1: SubStepTemplate + SubStepTemplateItem entities (TDD)

**Files:**
- Create: `MortgageLaw.EdcTracker/Models/SubStepTemplate.cs`
- Create: `MortgageLaw.EdcTracker/Models/SubStepTemplateItem.cs`
- Create: `tests/EdcTracker.Tests/SubStepTemplateTests.cs`

- [ ] **Step 1: Write the failing tests**

Create `tests/EdcTracker.Tests/SubStepTemplateTests.cs`:

```csharp
using FluentAssertions;
using MortgageLaw.EdcTracker.Models;
using Xunit;

namespace EdcTracker.Tests;

public class SubStepTemplateTests
{
    [Fact]
    public void Template_Create_rejects_empty_step_key()
    {
        var act = () => SubStepTemplate.Create("  ", EnvironmentType.UAT);
        act.Should().Throw<WorkflowException>().WithMessage("*Template step key*");
    }

    [Fact]
    public void Template_Create_trims_step_key()
    {
        var t = SubStepTemplate.Create("  request_credentials  ", EnvironmentType.UAT);
        t.TemplateStepKey.Should().Be("request_credentials");
        t.EnvironmentType.Should().Be(EnvironmentType.UAT);
    }

    [Fact]
    public void Template_EditNotes_rejects_too_long()
    {
        var t = SubStepTemplate.Create("k", EnvironmentType.UAT);
        var act = () => t.EditNotes(new string('x', 501));
        act.Should().Throw<WorkflowException>().WithMessage("*Notes too long*");
    }

    [Fact]
    public void Template_EditNotes_clears_on_whitespace()
    {
        var t = SubStepTemplate.Create("k", EnvironmentType.UAT);
        t.EditNotes("hello");
        t.Notes.Should().Be("hello");
        t.EditNotes("   ");
        t.Notes.Should().BeNull();
    }

    [Fact]
    public void Template_TouchUpdated_advances_UpdatedUtc()
    {
        var t = SubStepTemplate.Create("k", EnvironmentType.UAT);
        var before = t.UpdatedUtc;
        Thread.Sleep(5);
        t.TouchUpdated();
        t.UpdatedUtc.Should().BeAfter(before);
    }

    [Fact]
    public void Item_Create_rejects_empty_name()
    {
        var act = () => SubStepTemplateItem.Create(Guid.NewGuid(), "  ", 1, OwnerRole.MortgageLaw);
        act.Should().Throw<WorkflowException>().WithMessage("*Item name*");
    }

    [Fact]
    public void Item_Create_rejects_non_positive_sequence()
    {
        var act = () => SubStepTemplateItem.Create(Guid.NewGuid(), "Name", 0, OwnerRole.MortgageLaw);
        act.Should().Throw<WorkflowException>().WithMessage("*Sequence number*");
    }

    [Fact]
    public void Item_Create_accepts_null_owner_role()
    {
        var i = SubStepTemplateItem.Create(Guid.NewGuid(), "Name", 1, null);
        i.OwnerRole.Should().BeNull();
    }

    [Fact]
    public void Item_Rename_rejects_empty()
    {
        var i = SubStepTemplateItem.Create(Guid.NewGuid(), "Original", 1, null);
        var act = () => i.Rename("  ");
        act.Should().Throw<WorkflowException>().WithMessage("*Item name*");
    }

    [Fact]
    public void Item_Rename_trims_and_applies()
    {
        var i = SubStepTemplateItem.Create(Guid.NewGuid(), "Original", 1, null);
        i.Rename("  New  ");
        i.DisplayName.Should().Be("New");
    }

    [Fact]
    public void Item_Reassign_accepts_null_for_inherit()
    {
        var i = SubStepTemplateItem.Create(Guid.NewGuid(), "Name", 1, OwnerRole.MortgageLaw);
        i.Reassign(null);
        i.OwnerRole.Should().BeNull();
    }

    [Fact]
    public void Item_SetSequence_rejects_non_positive()
    {
        var i = SubStepTemplateItem.Create(Guid.NewGuid(), "Name", 1, null);
        var act = () => i.SetSequence(0);
        act.Should().Throw<WorkflowException>().WithMessage("*Sequence number*");
    }
}
```

- [ ] **Step 2: Run to verify they fail**

Run from `C:\Users\Wendell.Richards\Documents\Claude\Projects\EDC Integration`: `dotnet build`
Expected: compile errors — `SubStepTemplate` and `SubStepTemplateItem` don't exist yet.

- [ ] **Step 3: Implement `Models/SubStepTemplate.cs`**

```csharp
namespace MortgageLaw.EdcTracker.Models;

public class SubStepTemplate
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public string TemplateStepKey { get; private set; } = "";
    public EnvironmentType EnvironmentType { get; private set; }
    public string? Notes { get; private set; }
    public DateTime CreatedUtc { get; private set; } = DateTime.UtcNow;
    public DateTime UpdatedUtc { get; private set; } = DateTime.UtcNow;

    private SubStepTemplate() { }

    public static SubStepTemplate Create(string templateStepKey, EnvironmentType environmentType)
    {
        if (string.IsNullOrWhiteSpace(templateStepKey)) throw new WorkflowException("Template step key is required.");
        return new SubStepTemplate
        {
            TemplateStepKey = templateStepKey.Trim(),
            EnvironmentType = environmentType,
        };
    }

    public void EditNotes(string? notes)
    {
        var trimmed = notes?.Trim();
        if (trimmed is { Length: > 500 }) throw new WorkflowException("Notes too long (max 500 chars).");
        Notes = string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    public void TouchUpdated() => UpdatedUtc = DateTime.UtcNow;
}
```

- [ ] **Step 4: Implement `Models/SubStepTemplateItem.cs`**

```csharp
namespace MortgageLaw.EdcTracker.Models;

public class SubStepTemplateItem
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid SubStepTemplateId { get; private set; }
    public int SequenceNumber { get; private set; }
    public string DisplayName { get; private set; } = "";
    public OwnerRole? OwnerRole { get; private set; }
    public string? Notes { get; private set; }
    public DateTime CreatedUtc { get; private set; } = DateTime.UtcNow;

    private SubStepTemplateItem() { }

    public static SubStepTemplateItem Create(Guid subStepTemplateId, string displayName, int sequenceNumber, OwnerRole? ownerRole)
    {
        if (string.IsNullOrWhiteSpace(displayName)) throw new WorkflowException("Item name is required.");
        if (sequenceNumber <= 0) throw new WorkflowException("Sequence number must be positive.");
        return new SubStepTemplateItem
        {
            SubStepTemplateId = subStepTemplateId,
            SequenceNumber = sequenceNumber,
            DisplayName = displayName.Trim(),
            OwnerRole = ownerRole,
        };
    }

    public void Rename(string newName)
    {
        if (string.IsNullOrWhiteSpace(newName)) throw new WorkflowException("Item name is required.");
        DisplayName = newName.Trim();
    }

    public void Reassign(OwnerRole? ownerRole) => OwnerRole = ownerRole;

    public void EditNotes(string? notes)
    {
        var trimmed = notes?.Trim();
        if (trimmed is { Length: > 500 }) throw new WorkflowException("Notes too long (max 500 chars).");
        Notes = string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    public void SetSequence(int newSequence)
    {
        if (newSequence <= 0) throw new WorkflowException("Sequence number must be positive.");
        SequenceNumber = newSequence;
    }
}
```

- [ ] **Step 5: Run tests**

Run: `dotnet test`
Expected: **92/92 passing** (80 prior + 12 new).

- [ ] **Step 6: Commit**

```bash
git add MortgageLaw.EdcTracker/Models/SubStepTemplate.cs MortgageLaw.EdcTracker/Models/SubStepTemplateItem.cs tests/EdcTracker.Tests/SubStepTemplateTests.cs
git commit -m "feat: SubStepTemplate + SubStepTemplateItem aggregates"
```

---

### Task 2: EF mapping + AddSubStepTemplates migration

**Files:**
- Modify: `MortgageLaw.EdcTracker/Data/AppDbContext.cs`
- Create: `MortgageLaw.EdcTracker/Migrations/{ts}_AddSubStepTemplates.cs` (generated)
- Create: `MortgageLaw.EdcTracker/Migrations/{ts}_AddSubStepTemplates.Designer.cs` (generated)
- Modify: `MortgageLaw.EdcTracker/Migrations/AppDbContextModelSnapshot.cs` (generated)

- [ ] **Step 1: Add DbSets and entity configs to `AppDbContext.cs`**

Add these properties next to the other `DbSet` declarations:
```csharp
public DbSet<SubStepTemplate> SubStepTemplates => Set<SubStepTemplate>();
public DbSet<SubStepTemplateItem> SubStepTemplateItems => Set<SubStepTemplateItem>();
```

In `OnModelCreating`, insert these two blocks **before** the `foreach (var entity in b.Model.GetEntityTypes())` convention loop (alongside the existing entity configs):

```csharp
b.Entity<SubStepTemplate>(e =>
{
    e.HasIndex(x => new { x.TemplateStepKey, x.EnvironmentType }).IsUnique();
});

b.Entity<SubStepTemplateItem>(e =>
{
    e.HasOne<SubStepTemplate>().WithMany().HasForeignKey(x => x.SubStepTemplateId).OnDelete(DeleteBehavior.Cascade);
    e.HasIndex(x => new { x.SubStepTemplateId, x.SequenceNumber });
});
```

- [ ] **Step 2: Build to verify**

Run: `dotnet build`
Expected: succeeds.

- [ ] **Step 3: Generate the migration**

Run: `dotnet tool run dotnet-ef migrations add AddSubStepTemplates --project MortgageLaw.EdcTracker`
Expected: three new files under `MortgageLaw.EdcTracker/Migrations/`: `{ts}_AddSubStepTemplates.cs`, `.Designer.cs`, and an updated `AppDbContextModelSnapshot.cs`.

- [ ] **Step 4: Sanity-check the generated migration**

Open `MortgageLaw.EdcTracker/Migrations/{ts}_AddSubStepTemplates.cs` and confirm:
- `Up()` calls TWO `CreateTable` operations: `SubStepTemplates` and `SubStepTemplateItems`. Nothing else.
- `SubStepTemplates` columns: `Id` (TEXT — Guid as string), `TemplateStepKey` (TEXT), `EnvironmentType` (TEXT — enum-as-string), `Notes` nullable, `CreatedUtc` (TEXT), `UpdatedUtc` (TEXT).
- `SubStepTemplateItems` columns: `Id`, `SubStepTemplateId`, `SequenceNumber` (INTEGER), `DisplayName` (TEXT), `OwnerRole` (TEXT, nullable — `IsNullable: true`), `Notes` nullable, `CreatedUtc`.
- FK from `SubStepTemplateItems` to `SubStepTemplates` with `Cascade`.
- Unique index `IX_SubStepTemplates_TemplateStepKey_EnvironmentType`.
- Index `IX_SubStepTemplateItems_SubStepTemplateId_SequenceNumber`.

If `Up()` touches any other table, STOP and report BLOCKED.

- [ ] **Step 5: Run tests**

Run: `dotnet test`
Expected: 92/92 passing. `HappyPathTests` (from v0.1) does a fresh `Migrate()` so it validates the new migration applies cleanly.

- [ ] **Step 6: Commit**

```bash
git add MortgageLaw.EdcTracker/Data/AppDbContext.cs MortgageLaw.EdcTracker/Migrations/
git commit -m "feat: EF mapping + AddSubStepTemplates migration"
```

---

### Task 3: SubStepTemplateService + integration tests

**Files:**
- Create: `MortgageLaw.EdcTracker/Services/SubStepTemplateService.cs`
- Create: `tests/EdcTracker.Tests/SubStepTemplateServiceTests.cs`
- Modify: `MortgageLaw.EdcTracker/Program.cs`

- [ ] **Step 1: Write the failing tests**

Create `tests/EdcTracker.Tests/SubStepTemplateServiceTests.cs`:

```csharp
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class SubStepTemplateServiceTests : IDisposable
{
    private readonly string _dbPath;
    private readonly AppDbContext _db;
    private readonly SubStepTemplateService _svc;

    public SubStepTemplateServiceTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"edc-tpl-{Guid.NewGuid():N}.db");
        var opts = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={_dbPath}").Options;
        _db = new AppDbContext(opts);
        _db.Database.Migrate();
        DbSeeder.SeedAsync(_db).GetAwaiter().GetResult();
        _svc = new SubStepTemplateService(_db);
    }

    public void Dispose()
    {
        _db.Dispose();
        try { File.Delete(_dbPath); } catch { }
    }

    [Fact]
    public async Task GetOrCreate_returns_existing_when_present()
    {
        var a = await _svc.GetOrCreateAsync("request_credentials", EnvironmentType.UAT);
        var b = await _svc.GetOrCreateAsync("request_credentials", EnvironmentType.UAT);
        b.Id.Should().Be(a.Id);
        (await _db.SubStepTemplates.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task GetOrCreate_creates_when_missing()
    {
        var t = await _svc.GetOrCreateAsync("await_credentials", EnvironmentType.Production);
        t.Id.Should().NotBe(Guid.Empty);
        t.TemplateStepKey.Should().Be("await_credentials");
        t.EnvironmentType.Should().Be(EnvironmentType.Production);
    }

    [Fact]
    public async Task AddItem_appends_with_next_sequence()
    {
        await _svc.AddItemAsync("k", EnvironmentType.UAT, "first", null);
        await _svc.AddItemAsync("k", EnvironmentType.UAT, "second", OwnerRole.LenderAdmin);
        var third = await _svc.AddItemAsync("k", EnvironmentType.UAT, "third", null);

        third.SequenceNumber.Should().Be(3);
        var template = await _svc.GetAsync("k", EnvironmentType.UAT);
        var items = await _svc.GetItemsAsync(template!.Id);
        items.Select(i => i.SequenceNumber).Should().Equal(1, 2, 3);
        items.Select(i => i.DisplayName).Should().Equal("first", "second", "third");
    }

    [Fact]
    public async Task AddItem_lazily_creates_template()
    {
        (await _db.SubStepTemplates.AnyAsync()).Should().BeFalse();
        await _svc.AddItemAsync("k", EnvironmentType.UAT, "first", null);
        (await _db.SubStepTemplates.CountAsync()).Should().Be(1);
        (await _db.SubStepTemplateItems.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task RenameItem_updates_name()
    {
        var item = await _svc.AddItemAsync("k", EnvironmentType.UAT, "Original", null);
        await _svc.RenameItemAsync(item.Id, "Renamed");
        var reloaded = await _db.SubStepTemplateItems.FindAsync(item.Id);
        reloaded!.DisplayName.Should().Be("Renamed");
    }

    [Fact]
    public async Task ReassignItem_supports_null_for_inherit()
    {
        var item = await _svc.AddItemAsync("k", EnvironmentType.UAT, "Item", OwnerRole.MortgageLaw);
        await _svc.ReassignItemAsync(item.Id, null);
        var reloaded = await _db.SubStepTemplateItems.FindAsync(item.Id);
        reloaded!.OwnerRole.Should().BeNull();
    }

    [Fact]
    public async Task MoveUp_swaps_with_prev()
    {
        var a = await _svc.AddItemAsync("k", EnvironmentType.UAT, "a", null);
        var b = await _svc.AddItemAsync("k", EnvironmentType.UAT, "b", null);

        await _svc.MoveItemUpAsync(b.Id);

        var template = await _svc.GetAsync("k", EnvironmentType.UAT);
        var items = await _svc.GetItemsAsync(template!.Id);
        items.Select(i => i.DisplayName).Should().Equal("b", "a");
        items.Select(i => i.SequenceNumber).Should().Equal(1, 2);
    }

    [Fact]
    public async Task MoveUp_throws_when_already_at_top()
    {
        var a = await _svc.AddItemAsync("k", EnvironmentType.UAT, "a", null);
        await _svc.AddItemAsync("k", EnvironmentType.UAT, "b", null);
        var act = () => _svc.MoveItemUpAsync(a.Id);
        await act.Should().ThrowAsync<WorkflowException>().WithMessage("*Already at top*");
    }

    [Fact]
    public async Task MoveDown_swaps_with_next()
    {
        var a = await _svc.AddItemAsync("k", EnvironmentType.UAT, "a", null);
        var b = await _svc.AddItemAsync("k", EnvironmentType.UAT, "b", null);

        await _svc.MoveItemDownAsync(a.Id);

        var template = await _svc.GetAsync("k", EnvironmentType.UAT);
        var items = await _svc.GetItemsAsync(template!.Id);
        items.Select(i => i.DisplayName).Should().Equal("b", "a");
    }

    [Fact]
    public async Task MoveDown_throws_when_already_at_bottom()
    {
        await _svc.AddItemAsync("k", EnvironmentType.UAT, "a", null);
        var b = await _svc.AddItemAsync("k", EnvironmentType.UAT, "b", null);
        var act = () => _svc.MoveItemDownAsync(b.Id);
        await act.Should().ThrowAsync<WorkflowException>().WithMessage("*Already at bottom*");
    }

    [Fact]
    public async Task DeleteItem_leaves_sequence_gap()
    {
        await _svc.AddItemAsync("k", EnvironmentType.UAT, "a", null);
        var b = await _svc.AddItemAsync("k", EnvironmentType.UAT, "b", null);
        await _svc.AddItemAsync("k", EnvironmentType.UAT, "c", null);

        await _svc.DeleteItemAsync(b.Id);

        var template = await _svc.GetAsync("k", EnvironmentType.UAT);
        var items = await _svc.GetItemsAsync(template!.Id);
        items.Select(i => i.SequenceNumber).Should().Equal(1, 3);
        items.Select(i => i.DisplayName).Should().Equal("a", "c");
    }

    [Fact]
    public async Task DeleteTemplate_cascades_to_items()
    {
        await _svc.AddItemAsync("k", EnvironmentType.UAT, "a", null);
        await _svc.AddItemAsync("k", EnvironmentType.UAT, "b", null);
        var template = await _svc.GetAsync("k", EnvironmentType.UAT);
        await _svc.DeleteTemplateAsync(template!.Id);
        (await _db.SubStepTemplates.AnyAsync()).Should().BeFalse();
        (await _db.SubStepTemplateItems.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task ListSummaries_returns_28_entries_with_counts()
    {
        await _svc.AddItemAsync("request_credentials", EnvironmentType.UAT, "a", null);
        await _svc.AddItemAsync("request_credentials", EnvironmentType.UAT, "b", null);
        await _svc.AddItemAsync("prod_kickoff", EnvironmentType.Production, "p", null);

        var summaries = await _svc.ListSummariesAsync();
        summaries.Should().HaveCount(28);
        summaries.Single(s => s.TemplateStepKey == "request_credentials" && s.EnvironmentType == EnvironmentType.UAT).ItemCount.Should().Be(2);
        summaries.Single(s => s.TemplateStepKey == "prod_kickoff" && s.EnvironmentType == EnvironmentType.Production).ItemCount.Should().Be(1);
        summaries.Where(s => s.ItemCount == 0).Should().HaveCount(25);
    }

    [Fact]
    public async Task EditTemplateNotes_persists()
    {
        await _svc.AddItemAsync("k", EnvironmentType.UAT, "a", null);
        var template = await _svc.GetAsync("k", EnvironmentType.UAT);
        await _svc.EditTemplateNotesAsync(template!.Id, "important note");
        var reloaded = await _db.SubStepTemplates.FindAsync(template.Id);
        reloaded!.Notes.Should().Be("important note");
    }
}
```

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet build`
Expected: compile errors — `SubStepTemplateService` and `TemplateSummary` don't exist yet.

- [ ] **Step 3: Implement `Services/SubStepTemplateService.cs`**

```csharp
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;

namespace MortgageLaw.EdcTracker.Services;

public record TemplateSummary(string TemplateStepKey, EnvironmentType EnvironmentType, int ItemCount, Guid? TemplateId);

public class SubStepTemplateService
{
    private readonly AppDbContext _db;
    public SubStepTemplateService(AppDbContext db) => _db = db;

    private static readonly IReadOnlyList<(string Key, EnvironmentType Env)> KnownKeys = BuildKnownKeys();

    private static IReadOnlyList<(string Key, EnvironmentType Env)> BuildKnownKeys()
    {
        var list = new List<(string, EnvironmentType)>();
        foreach (var step in WorkflowTemplates.Uat()) list.Add((step.Key, EnvironmentType.UAT));
        foreach (var step in WorkflowTemplates.Production()) list.Add((step.Key, EnvironmentType.Production));
        return list;
    }

    public async Task<IReadOnlyList<TemplateSummary>> ListSummariesAsync()
    {
        var existing = await _db.SubStepTemplates
            .Select(t => new
            {
                t.Id,
                t.TemplateStepKey,
                t.EnvironmentType,
                Count = _db.SubStepTemplateItems.Count(i => i.SubStepTemplateId == t.Id),
            })
            .ToListAsync();

        var byKey = existing.ToDictionary(e => (e.TemplateStepKey, e.EnvironmentType), e => e);

        var summaries = new List<TemplateSummary>(KnownKeys.Count);
        foreach (var (key, env) in KnownKeys)
        {
            if (byKey.TryGetValue((key, env), out var hit))
                summaries.Add(new TemplateSummary(key, env, hit.Count, hit.Id));
            else
                summaries.Add(new TemplateSummary(key, env, 0, null));
        }
        return summaries;
    }

    public async Task<SubStepTemplate?> GetAsync(string templateStepKey, EnvironmentType env)
    {
        var key = templateStepKey.Trim();
        return await _db.SubStepTemplates
            .FirstOrDefaultAsync(t => t.TemplateStepKey == key && t.EnvironmentType == env);
    }

    public async Task<IReadOnlyList<SubStepTemplateItem>> GetItemsAsync(Guid templateId)
    {
        return await _db.SubStepTemplateItems
            .Where(i => i.SubStepTemplateId == templateId)
            .OrderBy(i => i.SequenceNumber)
            .ToListAsync();
    }

    public async Task<SubStepTemplate> GetOrCreateAsync(string templateStepKey, EnvironmentType env)
    {
        var existing = await GetAsync(templateStepKey, env);
        if (existing is not null) return existing;
        var t = SubStepTemplate.Create(templateStepKey, env);
        _db.SubStepTemplates.Add(t);
        await _db.SaveChangesAsync();
        return t;
    }

    public async Task EditTemplateNotesAsync(Guid templateId, string? notes)
    {
        var t = await _db.SubStepTemplates.FindAsync(templateId) ?? throw new WorkflowException("Template not found.");
        t.EditNotes(notes);
        t.TouchUpdated();
        await _db.SaveChangesAsync();
    }

    public async Task DeleteTemplateAsync(Guid templateId)
    {
        var t = await _db.SubStepTemplates.FindAsync(templateId) ?? throw new WorkflowException("Template not found.");
        _db.SubStepTemplates.Remove(t);
        await _db.SaveChangesAsync();
    }

    public async Task<SubStepTemplateItem> AddItemAsync(string templateStepKey, EnvironmentType env, string displayName, OwnerRole? ownerRole)
    {
        var template = await GetOrCreateAsync(templateStepKey, env);
        var maxSeq = await _db.SubStepTemplateItems
            .Where(i => i.SubStepTemplateId == template.Id)
            .Select(i => (int?)i.SequenceNumber)
            .MaxAsync() ?? 0;
        var item = SubStepTemplateItem.Create(template.Id, displayName, maxSeq + 1, ownerRole);
        _db.SubStepTemplateItems.Add(item);
        template.TouchUpdated();
        await _db.SaveChangesAsync();
        return item;
    }

    public async Task RenameItemAsync(Guid itemId, string newName)
    {
        var item = await _db.SubStepTemplateItems.FindAsync(itemId) ?? throw new WorkflowException("Item not found.");
        item.Rename(newName);
        var template = await _db.SubStepTemplates.FindAsync(item.SubStepTemplateId);
        template?.TouchUpdated();
        await _db.SaveChangesAsync();
    }

    public async Task ReassignItemAsync(Guid itemId, OwnerRole? ownerRole)
    {
        var item = await _db.SubStepTemplateItems.FindAsync(itemId) ?? throw new WorkflowException("Item not found.");
        item.Reassign(ownerRole);
        var template = await _db.SubStepTemplates.FindAsync(item.SubStepTemplateId);
        template?.TouchUpdated();
        await _db.SaveChangesAsync();
    }

    public async Task EditItemNotesAsync(Guid itemId, string? notes)
    {
        var item = await _db.SubStepTemplateItems.FindAsync(itemId) ?? throw new WorkflowException("Item not found.");
        item.EditNotes(notes);
        var template = await _db.SubStepTemplates.FindAsync(item.SubStepTemplateId);
        template?.TouchUpdated();
        await _db.SaveChangesAsync();
    }

    public async Task MoveItemUpAsync(Guid itemId)
    {
        var item = await _db.SubStepTemplateItems.FindAsync(itemId) ?? throw new WorkflowException("Item not found.");
        var prev = await _db.SubStepTemplateItems
            .Where(i => i.SubStepTemplateId == item.SubStepTemplateId && i.SequenceNumber < item.SequenceNumber)
            .OrderByDescending(i => i.SequenceNumber)
            .FirstOrDefaultAsync();
        if (prev is null) throw new WorkflowException("Already at top.");
        var current = item.SequenceNumber;
        item.SetSequence(prev.SequenceNumber);
        prev.SetSequence(current);
        var template = await _db.SubStepTemplates.FindAsync(item.SubStepTemplateId);
        template?.TouchUpdated();
        await _db.SaveChangesAsync();
    }

    public async Task MoveItemDownAsync(Guid itemId)
    {
        var item = await _db.SubStepTemplateItems.FindAsync(itemId) ?? throw new WorkflowException("Item not found.");
        var next = await _db.SubStepTemplateItems
            .Where(i => i.SubStepTemplateId == item.SubStepTemplateId && i.SequenceNumber > item.SequenceNumber)
            .OrderBy(i => i.SequenceNumber)
            .FirstOrDefaultAsync();
        if (next is null) throw new WorkflowException("Already at bottom.");
        var current = item.SequenceNumber;
        item.SetSequence(next.SequenceNumber);
        next.SetSequence(current);
        var template = await _db.SubStepTemplates.FindAsync(item.SubStepTemplateId);
        template?.TouchUpdated();
        await _db.SaveChangesAsync();
    }

    public async Task DeleteItemAsync(Guid itemId)
    {
        var item = await _db.SubStepTemplateItems.FindAsync(itemId) ?? throw new WorkflowException("Item not found.");
        var templateId = item.SubStepTemplateId;
        _db.SubStepTemplateItems.Remove(item);
        var template = await _db.SubStepTemplates.FindAsync(templateId);
        template?.TouchUpdated();
        await _db.SaveChangesAsync();
    }
}
```

- [ ] **Step 4: Register DI in `Program.cs`**

Alongside the existing `builder.Services.AddScoped<WorkflowService>();` and similar lines, add:

```csharp
builder.Services.AddScoped<SubStepTemplateService>();
```

- [ ] **Step 5: Run tests**

Run: `dotnet test`
Expected: **106/106 passing** (92 prior + 14 new).

- [ ] **Step 6: Commit**

```bash
git add MortgageLaw.EdcTracker/Services/SubStepTemplateService.cs MortgageLaw.EdcTracker/Program.cs tests/EdcTracker.Tests/SubStepTemplateServiceTests.cs
git commit -m "feat: SubStepTemplateService + DI + integration tests"
```

---

### Task 4: WorkflowService seeding extension + integration tests

**Files:**
- Modify: `MortgageLaw.EdcTracker/Services/WorkflowService.cs`
- Create: `tests/EdcTracker.Tests/SubStepSeedingTests.cs`

- [ ] **Step 1: Write the failing tests**

Create `tests/EdcTracker.Tests/SubStepSeedingTests.cs`:

```csharp
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class SubStepSeedingTests : IDisposable
{
    private readonly string _dbPath;
    private readonly AppDbContext _db;
    private readonly WorkflowService _wf;
    private readonly SubStepTemplateService _tpl;

    public SubStepSeedingTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"edc-seed-{Guid.NewGuid():N}.db");
        var opts = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={_dbPath}").Options;
        _db = new AppDbContext(opts);
        _db.Database.Migrate();
        DbSeeder.SeedAsync(_db).GetAwaiter().GetResult();
        _wf = new WorkflowService(_db);
        _tpl = new SubStepTemplateService(_db);
    }

    public void Dispose()
    {
        _db.Dispose();
        try { File.Delete(_dbPath); } catch { }
    }

    private async Task<LenderClient> NewLender(bool startUat)
    {
        return await _wf.CreateLenderAsync("Acme",
            $"acme-{Guid.NewGuid():N}"[..12], "Dana", "dana@acme.test", startUat: startUat);
    }

    [Fact]
    public async Task Run_seeds_sub_steps_from_matching_template()
    {
        await _tpl.AddItemAsync("request_credentials", EnvironmentType.UAT, "Verify marketplace approval", OwnerRole.MortgageLaw);
        await _tpl.AddItemAsync("request_credentials", EnvironmentType.UAT, "Confirm Encompass UAT activated", OwnerRole.LenderAdmin);

        var lender = await NewLender(startUat: true);
        var run = await _db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        var step1 = run.Steps.Single(s => s.TemplateStepKey == "request_credentials");

        var subs = await _db.SubSteps.Where(s => s.WorkflowStepId == step1.Id).OrderBy(s => s.SequenceNumber).ToListAsync();
        subs.Should().HaveCount(2);
        subs[0].DisplayName.Should().Be("Verify marketplace approval");
        subs[0].OwnerRole.Should().Be(OwnerRole.MortgageLaw);
        subs[1].DisplayName.Should().Be("Confirm Encompass UAT activated");
        subs[1].OwnerRole.Should().Be(OwnerRole.LenderAdmin);
    }

    [Fact]
    public async Task Run_skips_steps_with_no_matching_template()
    {
        await _tpl.AddItemAsync("request_credentials", EnvironmentType.UAT, "only one", null);

        var lender = await NewLender(startUat: true);
        var run = await _db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);

        var step2 = run.Steps.Single(s => s.TemplateStepKey == "await_credentials");
        (await _db.SubSteps.AnyAsync(s => s.WorkflowStepId == step2.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task Run_ignores_templates_for_other_env()
    {
        await _tpl.AddItemAsync("request_credentials", EnvironmentType.Production, "prod-only", null);

        var lender = await NewLender(startUat: true);
        var run = await _db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        var step1 = run.Steps.Single(s => s.TemplateStepKey == "request_credentials");

        (await _db.SubSteps.AnyAsync(s => s.WorkflowStepId == step1.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task Seeded_sub_step_inherits_owner_when_template_item_has_null()
    {
        await _tpl.AddItemAsync("request_credentials", EnvironmentType.UAT, "inherit-me", null);

        var lender = await NewLender(startUat: true);
        var run = await _db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        var step1 = run.Steps.Single(s => s.TemplateStepKey == "request_credentials");

        var sub = await _db.SubSteps.SingleAsync(s => s.WorkflowStepId == step1.Id);
        sub.OwnerRole.Should().Be(step1.OwnerRole);
    }

    [Fact]
    public async Task Seeded_sub_step_uses_template_owner_when_specified()
    {
        await _tpl.AddItemAsync("request_credentials", EnvironmentType.UAT, "override-me", OwnerRole.ICEEncompass);

        var lender = await NewLender(startUat: true);
        var run = await _db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        var step1 = run.Steps.Single(s => s.TemplateStepKey == "request_credentials");

        var sub = await _db.SubSteps.SingleAsync(s => s.WorkflowStepId == step1.Id);
        sub.OwnerRole.Should().Be(OwnerRole.ICEEncompass);
    }

    [Fact]
    public async Task Sub_step_sequence_restarts_at_1_per_parent_step()
    {
        await _tpl.AddItemAsync("request_credentials", EnvironmentType.UAT, "a1", null);
        await _tpl.AddItemAsync("request_credentials", EnvironmentType.UAT, "a2", null);
        await _tpl.AddItemAsync("await_credentials", EnvironmentType.UAT, "b1", null);

        var lender = await NewLender(startUat: true);
        var run = await _db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        var step1 = run.Steps.Single(s => s.TemplateStepKey == "request_credentials");
        var step2 = run.Steps.Single(s => s.TemplateStepKey == "await_credentials");

        var sub1 = await _db.SubSteps.Where(s => s.WorkflowStepId == step1.Id).OrderBy(s => s.SequenceNumber).ToListAsync();
        var sub2 = await _db.SubSteps.Where(s => s.WorkflowStepId == step2.Id).OrderBy(s => s.SequenceNumber).ToListAsync();

        sub1.Select(s => s.SequenceNumber).Should().Equal(1, 2);
        sub2.Select(s => s.SequenceNumber).Should().Equal(1);
    }

    [Fact]
    public async Task Empty_template_seeds_no_sub_steps()
    {
        await _tpl.GetOrCreateAsync("request_credentials", EnvironmentType.UAT);

        var lender = await NewLender(startUat: true);
        var run = await _db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        var step1 = run.Steps.Single(s => s.TemplateStepKey == "request_credentials");

        (await _db.SubSteps.AnyAsync(s => s.WorkflowStepId == step1.Id)).Should().BeFalse();
    }
}
```

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test --filter "FullyQualifiedName~SubStepSeedingTests"`
Expected: all 7 fail — `WorkflowService` doesn't seed sub-steps yet.

- [ ] **Step 3: Modify `WorkflowService.cs`**

Find the existing `StartRunAsync` method:

```csharp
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
```

Add the seeding call before `SaveChangesAsync`, and add the new private helper after `StartRunAsync`:

```csharp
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

    await SeedSubStepsFromTemplatesAsync(run);

    await _db.SaveChangesAsync();
    return run;
}

private async Task SeedSubStepsFromTemplatesAsync(OnboardingRun run)
{
    var templates = await _db.SubStepTemplates
        .Where(t => t.EnvironmentType == run.EnvironmentType)
        .ToListAsync();
    if (templates.Count == 0) return;

    var templateIds = templates.Select(t => t.Id).ToList();
    var items = await _db.SubStepTemplateItems
        .Where(i => templateIds.Contains(i.SubStepTemplateId))
        .OrderBy(i => i.SequenceNumber)
        .ToListAsync();
    var itemsByTemplate = items.GroupBy(i => i.SubStepTemplateId).ToDictionary(g => g.Key, g => g.ToList());

    foreach (var step in run.Steps)
    {
        var template = templates.FirstOrDefault(t => t.TemplateStepKey == step.TemplateStepKey);
        if (template is null) continue;
        if (!itemsByTemplate.TryGetValue(template.Id, out var templateItems)) continue;

        var seq = 0;
        foreach (var item in templateItems)
        {
            seq++;
            var owner = item.OwnerRole ?? step.OwnerRole;
            var sub = WorkflowSubStep.Create(step.Id, item.DisplayName, seq, owner);
            _db.SubSteps.Add(sub);
        }
    }
}
```

- [ ] **Step 4: Run tests**

Run: `dotnet test`
Expected: **113/113 passing** (106 prior + 7 new).

- [ ] **Step 5: Commit**

```bash
git add MortgageLaw.EdcTracker/Services/WorkflowService.cs tests/EdcTracker.Tests/SubStepSeedingTests.cs
git commit -m "feat: WorkflowService seeds sub-steps from templates on StartRunAsync"
```

---

### Task 5: List page `/Templates/Index`

**Files:**
- Create: `MortgageLaw.EdcTracker/Pages/Templates/Index.cshtml`
- Create: `MortgageLaw.EdcTracker/Pages/Templates/Index.cshtml.cs`

- [ ] **Step 1: Create the PageModel**

`MortgageLaw.EdcTracker/Pages/Templates/Index.cshtml.cs`:

```csharp
using Microsoft.AspNetCore.Mvc.RazorPages;
using MortgageLaw.EdcTracker.Services;

namespace MortgageLaw.EdcTracker.Pages.Templates;

public class IndexModel : PageModel
{
    private readonly SubStepTemplateService _svc;
    public IndexModel(SubStepTemplateService svc) => _svc = svc;

    public IReadOnlyList<TemplateSummary> Summaries { get; private set; } = Array.Empty<TemplateSummary>();

    public async Task OnGetAsync() => Summaries = await _svc.ListSummariesAsync();
}
```

- [ ] **Step 2: Create the view**

`MortgageLaw.EdcTracker/Pages/Templates/Index.cshtml`:

```html
@page
@using MortgageLaw.EdcTracker.Models
@model MortgageLaw.EdcTracker.Pages.Templates.IndexModel
@{ ViewData["Title"] = "Sub-step templates"; }

<p><a href="/">&larr; Dashboard</a></p>
<hgroup>
  <h1>Sub-step templates</h1>
  <p>Default sub-step lists that get seeded when a lender's run is created.</p>
</hgroup>

@foreach (var env in new[] { EnvironmentType.UAT, EnvironmentType.Production })
{
  <article>
    <header><strong>@env</strong></header>
    <table>
      <thead><tr><th>Step key</th><th>Items</th></tr></thead>
      <tbody>
      @foreach (var s in Model.Summaries.Where(x => x.EnvironmentType == env))
      {
        <tr>
          <td><code>@s.TemplateStepKey</code></td>
          <td>
            <a asp-page="Edit" asp-route-key="@s.TemplateStepKey" asp-route-env="@env">
              @(s.ItemCount == 0 ? "(empty)" : $"{s.ItemCount} item{(s.ItemCount == 1 ? "" : "s")}")
            </a>
          </td>
        </tr>
      }
      </tbody>
    </table>
  </article>
}
```

- [ ] **Step 3: Build + run tests**

Run: `dotnet build`
Expected: succeeds. The pre-existing CS0618 warning on `HandlebarsTemplateRenderer.UnresolvedBindingFormatter` (carried since v0.2 T4) is still present — that's expected, not introduced by this task.

Run: `dotnet test`
Expected: 113/113 passing (no new tests in this task).

- [ ] **Step 4: Commit**

```bash
git add MortgageLaw.EdcTracker/Pages/Templates/Index.cshtml MortgageLaw.EdcTracker/Pages/Templates/Index.cshtml.cs
git commit -m "feat: /Templates list page (28-cell grid)"
```

---

### Task 6: Editor page `/Templates/Edit`

**Files:**
- Create: `MortgageLaw.EdcTracker/Pages/Templates/Edit.cshtml`
- Create: `MortgageLaw.EdcTracker/Pages/Templates/Edit.cshtml.cs`

The editor is the largest single task in v0.7. It has 9 POST handlers (Add, Rename, Reassign, MoveUp, MoveDown, Delete item, Edit notes, Delete template, plus the shared Run helper) and a view with three articles (template notes, items table with Up/Down/Edit/Delete, add-item form).

- [ ] **Step 1: Create the PageModel**

`MortgageLaw.EdcTracker/Pages/Templates/Edit.cshtml.cs`:

```csharp
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;

namespace MortgageLaw.EdcTracker.Pages.Templates;

public class EditModel : PageModel
{
    private readonly SubStepTemplateService _svc;
    public EditModel(SubStepTemplateService svc) => _svc = svc;

    public string TemplateStepKey { get; private set; } = "";
    public EnvironmentType EnvironmentType { get; private set; }
    public SubStepTemplate? Template { get; private set; }
    public IReadOnlyList<SubStepTemplateItem> Items { get; private set; } = Array.Empty<SubStepTemplateItem>();

    [BindProperty] public string DisplayName { get; set; } = "";
    [BindProperty] public OwnerRole? OwnerRole { get; set; }

    public async Task<IActionResult> OnGetAsync(string key, EnvironmentType env)
    {
        TemplateStepKey = key;
        EnvironmentType = env;
        Template = await _svc.GetAsync(key, env);
        Items = Template is null ? Array.Empty<SubStepTemplateItem>() : await _svc.GetItemsAsync(Template.Id);
        return Page();
    }

    public Task<IActionResult> OnPostAddItemAsync(string key, EnvironmentType env)
        => Run(key, env, async () => { await _svc.AddItemAsync(key, env, DisplayName, OwnerRole); });

    public Task<IActionResult> OnPostRenameItemAsync(string key, EnvironmentType env, Guid itemId, string displayName)
        => Run(key, env, () => _svc.RenameItemAsync(itemId, displayName));

    public Task<IActionResult> OnPostReassignItemAsync(string key, EnvironmentType env, Guid itemId, OwnerRole? ownerRole)
        => Run(key, env, () => _svc.ReassignItemAsync(itemId, ownerRole));

    public Task<IActionResult> OnPostMoveUpAsync(string key, EnvironmentType env, Guid itemId)
        => Run(key, env, () => _svc.MoveItemUpAsync(itemId));

    public Task<IActionResult> OnPostMoveDownAsync(string key, EnvironmentType env, Guid itemId)
        => Run(key, env, () => _svc.MoveItemDownAsync(itemId));

    public Task<IActionResult> OnPostDeleteItemAsync(string key, EnvironmentType env, Guid itemId)
        => Run(key, env, () => _svc.DeleteItemAsync(itemId));

    public Task<IActionResult> OnPostEditTemplateNotesAsync(string key, EnvironmentType env, Guid templateId, string? notes)
        => Run(key, env, () => _svc.EditTemplateNotesAsync(templateId, notes));

    public Task<IActionResult> OnPostDeleteTemplateAsync(string key, EnvironmentType env, Guid templateId)
        => Run(key, env, () => _svc.DeleteTemplateAsync(templateId));

    private async Task<IActionResult> Run(string key, EnvironmentType env, Func<Task> action)
    {
        try { await action(); }
        catch (WorkflowException ex) { TempData["Error"] = ex.Message; }
        return RedirectToPage("Edit", new { key, env });
    }
}
```

- [ ] **Step 2: Create the view**

`MortgageLaw.EdcTracker/Pages/Templates/Edit.cshtml`:

```html
@page
@using MortgageLaw.EdcTracker.Models
@model MortgageLaw.EdcTracker.Pages.Templates.EditModel
@{ ViewData["Title"] = $"{Model.TemplateStepKey} ({Model.EnvironmentType}) template"; }

<p><a asp-page="Index">&larr; All templates</a></p>
<hgroup>
  <h1>@Model.TemplateStepKey <small>(@Model.EnvironmentType)</small></h1>
  <p>Default sub-steps seeded onto each @Model.EnvironmentType run for this step.</p>
</hgroup>

@if (TempData["Error"] is string err) { <article class="contrast">@err</article> }

@if (Model.Template is null)
{
  <article><small>No template exists yet. Add the first item below to create one.</small></article>
}
else
{
  <article>
    <header><strong>Template notes</strong></header>
    <form method="post" asp-page-handler="EditTemplateNotes" asp-route-key="@Model.TemplateStepKey" asp-route-env="@Model.EnvironmentType">
      <input type="hidden" name="templateId" value="@Model.Template.Id" />
      <textarea name="notes" rows="3" placeholder="Optional admin note (max 500 chars)">@Model.Template.Notes</textarea>
      <button type="submit">Save notes</button>
    </form>

    <details>
      <summary role="button" class="secondary outline contrast">Delete entire template</summary>
      <form method="post" asp-page-handler="DeleteTemplate" asp-route-key="@Model.TemplateStepKey" asp-route-env="@Model.EnvironmentType">
        <input type="hidden" name="templateId" value="@Model.Template.Id" />
        <p><small>Removes the template and all its items. Existing runs are unaffected.</small></p>
        <button type="submit" class="contrast">Delete template</button>
      </form>
    </details>
  </article>
}

<article>
  <header><strong>Items</strong></header>

  @if (Model.Items.Count == 0) { <small>No items yet.</small> }
  else
  {
    <table>
      <thead><tr><th>#</th><th>Name</th><th>Owner</th><th>Order</th><th>Actions</th></tr></thead>
      <tbody>
      @for (var i = 0; i < Model.Items.Count; i++)
      {
        var item = Model.Items[i];
        var isFirst = i == 0;
        var isLast = i == Model.Items.Count - 1;
        <tr>
          <td>@item.SequenceNumber</td>
          <td>@item.DisplayName</td>
          <td>@(item.OwnerRole?.ToString() ?? "(inherit)")</td>
          <td>
            <form method="post" asp-page-handler="MoveUp" asp-route-key="@Model.TemplateStepKey" asp-route-env="@Model.EnvironmentType" style="display:inline">
              <input type="hidden" name="itemId" value="@item.Id" />
              <button type="submit" class="secondary outline" disabled="@isFirst">↑</button>
            </form>
            <form method="post" asp-page-handler="MoveDown" asp-route-key="@Model.TemplateStepKey" asp-route-env="@Model.EnvironmentType" style="display:inline">
              <input type="hidden" name="itemId" value="@item.Id" />
              <button type="submit" class="secondary outline" disabled="@isLast">↓</button>
            </form>
          </td>
          <td>
            <details style="display:inline">
              <summary role="button" class="secondary outline">Edit</summary>
              <form method="post" asp-page-handler="RenameItem" asp-route-key="@Model.TemplateStepKey" asp-route-env="@Model.EnvironmentType">
                <input type="hidden" name="itemId" value="@item.Id" />
                <label>Rename <input name="displayName" value="@item.DisplayName" required></label>
                <button type="submit">Rename</button>
              </form>
              <form method="post" asp-page-handler="ReassignItem" asp-route-key="@Model.TemplateStepKey" asp-route-env="@Model.EnvironmentType">
                <input type="hidden" name="itemId" value="@item.Id" />
                <label>Owner
                  <select name="ownerRole">
                    <option value="">(inherit parent step's owner)</option>
                    @foreach (var role in Enum.GetValues<OwnerRole>())
                    { <option value="@role" selected="@(role == item.OwnerRole)">@role</option> }
                  </select>
                </label>
                <button type="submit">Reassign</button>
              </form>
            </details>
            <form method="post" asp-page-handler="DeleteItem" asp-route-key="@Model.TemplateStepKey" asp-route-env="@Model.EnvironmentType" style="display:inline">
              <input type="hidden" name="itemId" value="@item.Id" />
              <button type="submit" class="contrast">Delete</button>
            </form>
          </td>
        </tr>
      }
      </tbody>
    </table>
  }

  <form method="post" asp-page-handler="AddItem" asp-route-key="@Model.TemplateStepKey" asp-route-env="@Model.EnvironmentType">
    <label>New item name <input asp-for="DisplayName" required placeholder="e.g. Verify marketplace approval email"></label>
    <label>Owner
      <select asp-for="OwnerRole">
        <option value="">(inherit parent step's owner)</option>
        @foreach (var role in Enum.GetValues<OwnerRole>())
        { <option value="@role">@role</option> }
      </select>
    </label>
    <button type="submit">Add item</button>
  </form>
</article>
```

- [ ] **Step 3: Build + run tests**

Run: `dotnet build`
Expected: succeeds.

Run: `dotnet test`
Expected: 113/113 passing (no new tests in this task).

- [ ] **Step 4: Commit**

```bash
git add MortgageLaw.EdcTracker/Pages/Templates/Edit.cshtml MortgageLaw.EdcTracker/Pages/Templates/Edit.cshtml.cs
git commit -m "feat: /Templates/Edit editor page (9 handlers + items table)"
```

---

### Task 7: Dashboard link + README + v0.7 tag

**Files:**
- Modify: `MortgageLaw.EdcTracker/Pages/Index.cshtml`
- Modify: `README.md`

The manual smoke step is interactive — skip it in subagent execution; user runs it manually.

- [ ] **Step 1: Add the dashboard link**

In `MortgageLaw.EdcTracker/Pages/Index.cshtml`, find the existing line:

```html
<p><a role="button" href="/Lenders/Create">+ Add lender</a></p>
```

Replace with:

```html
<p>
  <a role="button" href="/Lenders/Create">+ Add lender</a>
  <a role="button" class="secondary" asp-page="/Templates/Index">Manage sub-step templates</a>
</p>
```

- [ ] **Step 2: Append the README section**

After the existing "Detail page sub-step rollup (v0.6)" section in `README.md`, add:

```markdown
## Sub-step templates (v0.7)

Define default sub-step checklists per `(WorkflowStep.TemplateStepKey, EnvironmentType)`. When a new lender run is created, every matching step automatically gets its default sub-steps materialized.

- Click "Manage sub-step templates" on the dashboard to open the template list (`/Templates`).
- The list shows 14 step keys × 2 envs = 28 cells; click any cell to edit.
- The editor lets you add, rename, reorder, reassign owner, and delete sub-step items, plus add admin notes per template.
- Templates apply at run creation only. Editing a template later has no effect on existing runs.
- Item `OwnerRole = (inherit parent step's owner)` is the default; specifying a role overrides at seed time.
```

- [ ] **Step 3: Final build + test pass**

Run: `dotnet build`
Expected: succeeds (1 carried CS0618 warning from v0.2 T4 may still appear; expected).

Run: `dotnet test`
Expected: 113/113 passing.

- [ ] **Step 4: Commit + tag**

```bash
git add MortgageLaw.EdcTracker/Pages/Index.cshtml README.md
git commit -m "feat: dashboard link to templates + README v0.7 section"
git tag v0.7-substep-templates
```

- [ ] **Step 5: Verify the tag**

Run: `git tag -l v0.7-substep-templates; git show v0.7-substep-templates --no-patch --format="%H %s"`
Expected: outputs `v0.7-substep-templates` and the most recent commit's SHA + subject (`feat: dashboard link to templates + README v0.7 section`).

---

## Self-review notes

- **Spec coverage:** every spec section maps to a task:
  - §3 (data model — both entities + EF mapping + migration) → Tasks 1, 2.
  - §4 (service layer — SubStepTemplateService + WorkflowService extension) → Tasks 3, 4.
  - §5 (UI — list, editor, dashboard link) → Tasks 5, 6, 7.
  - §6 (error handling) → woven through each task; service-layer error tests in T3 (`MoveUp_throws_when_already_at_top`, etc.).
  - §7 (testing) → T1 (12 entity tests), T3 (14 service tests), T4 (7 seeding tests). Total 33 new tests.
  - §8 (deferrals) → none of those features appear in any task — correctly absent.
  - §9 (migration / deployment) → T2 (migration) + T3 Step 4 (DI registration).
- **Test count:** 80 (prior) + 12 (T1) + 14 (T3) + 7 (T4) = **113 passing at end**. Sligthly higher than the in-spec estimate of ~103-109; the extra coverage is the symmetric `Rename` / `Reassign` / `EditTemplateNotes` tests in T3.
- **Placeholder scan:** zero TBD / TODO. Every code change has the exact diff or full file content shown.
- **Type consistency:**
  - `TemplateSummary(string TemplateStepKey, EnvironmentType EnvironmentType, int ItemCount, Guid? TemplateId)` consistent across T3 (definition) and T5 (view consumption).
  - `SubStepTemplate.Create(string templateStepKey, EnvironmentType environmentType)` consistent across T1 (definition) and T3 (service usage).
  - `SubStepTemplateItem.Create(Guid subStepTemplateId, string displayName, int sequenceNumber, OwnerRole? ownerRole)` consistent across T1, T3.
  - `SubStepTemplateService.AddItemAsync(string templateStepKey, EnvironmentType env, string displayName, OwnerRole? ownerRole)` consistent across T3 (signature) and T6 (handler call).
  - `WorkflowSubStep.Create(Guid stepId, string displayName, int sequenceNumber, OwnerRole ownerRole)` matches the existing v0.5 signature.
- **Cadence:** 7 tasks + 1 tag = 8 atomic commits. Larger than v0.6 (3 commits) but smaller than v0.5 (~15 commits). Matches the spec's "medium-sized slice" estimate.
- **Tag name:** `v0.7-substep-templates` (consistent with `v0.1-spine` … `v0.6-detail-rollup`).
