# Sub-Step Templates (v0.7) — Design

**Status:** approved 2026-06-02 (pending file-level review)
**Builds on:** v0.6-detail-rollup (`docs/superpowers/specs/2026-06-02-detail-substep-rollup-design.md`, tag `v0.6-detail-rollup`).
**Architectural posture:** extend v0.1-spine in place. Two new aggregates, one new service, two new Razor Pages, one combined migration, one new line in `WorkflowService.StartRunAsync`. Zero new NuGet dependencies.

---

## 1. Goal and scope

Let an operator define a default sub-step checklist for each `(WorkflowStep.TemplateStepKey, EnvironmentType)` pair and have those defaults automatically materialized as `WorkflowSubStep` rows when a new lender run is created. This pays back the v0.5 ad-hoc-only model: instead of typing the same 5 sub-steps on every new lender's `request_credentials` step, define them once and let new runs inherit them.

**In scope for v0.7.**
- Two new aggregates: `SubStepTemplate` (one row per `(TemplateStepKey, EnvironmentType)` — the "container") and `SubStepTemplateItem` (many rows per template — `DisplayName`, `SequenceNumber`, optional `OwnerRole`).
- One new service: `SubStepTemplateService` with list / get / get-or-create / add-item / rename / reassign / move-up / move-down / delete-item / edit-notes / delete-template methods.
- Two new Razor Pages:
  - `/Templates` (list) — grid of all 28 (step key × env) cells with item counts; click a cell to edit.
  - `/Templates/Edit?key=…&env=…` — single-template editor with notes, items table (Up/Down/Rename/Reassign/Delete), Add-item form, "Delete entire template" inside a collapsed `<details>`.
- Eager seeding hook in `WorkflowService.StartRunAsync`: after creating the run + 14 main steps, materialize `WorkflowSubStep` rows for every step that has a matching template in the same env.
- A new "Manage sub-step templates" link on the dashboard (`Pages/Index.cshtml`) next to the existing "+ Add lender" button.
- One combined migration `AddSubStepTemplates`.

**Out of scope for v0.7 (explicitly deferred).**
- Per-lender template overrides. Templates are global defaults.
- Versioned templates (no `Version` field analog to `WorkflowTemplate.Version`).
- Audit events for template edits (no `SubStepTemplateChanged` event log).
- Audit events on seeded sub-steps (no `SubStepAdded` written per seeded item — would spam 70+ events at run creation).
- Retroactive seeding: editing a template AFTER a run is created has no effect on that run. The seeding decision is made once, at `StartRunAsync` time.
- Manual "Apply template" button on an existing step. Operator can still add ad-hoc sub-steps via the v0.5 path.
- A `SubStepTemplateService.ApplyTemplateAsync(stepId)` API. The seeding helper is private to `WorkflowService`.
- Drag-and-drop reorder. Up/Down buttons only.
- Auto-renumber to fill gaps after Delete. Sequences become non-contiguous; ordering still works.
- Global navigation refactor. The editor is reachable only from the dashboard.
- Bulk import / export of templates. JSON paste-import is a future v0.8+ feature.
- Lender-aware previews ("show me what a new lender would get if I save this template now"). The seeding behavior IS the preview — create a test lender to see the result.
- Page-level `WebApplicationFactory` smoke tests for the editor.

---

## 2. Architecture

```
MortgageLaw.EdcTracker/
├── Models/
│   ├── SubStepTemplate.cs                       NEW aggregate (container)
│   └── SubStepTemplateItem.cs                   NEW child entity
├── Services/
│   ├── SubStepTemplateService.cs                NEW (editor CRUD)
│   └── WorkflowService.cs                       MODIFIED: StartRunAsync seeds sub-steps
├── Pages/Templates/                             NEW folder
│   ├── Index.cshtml(.cs)                        NEW list page (28-cell grid)
│   └── Edit.cshtml(.cs)                         NEW editor page
├── Pages/Index.cshtml                           MODIFIED: dashboard link
├── Data/AppDbContext.cs                         MODIFIED: 2 DbSets + 2 entity configs
├── Migrations/{ts}_AddSubStepTemplates.cs       NEW combined migration
└── Program.cs                                   MODIFIED: AddScoped<SubStepTemplateService>

tests/EdcTracker.Tests/
├── SubStepTemplateTests.cs                      NEW domain invariants (~6 tests)
├── SubStepTemplateServiceTests.cs               NEW service CRUD + reorder (~11 tests)
└── SubStepSeedingTests.cs                       NEW seed-on-StartRun (~6 tests)
```

**Routing:**
- `/Templates` (Index) — list page.
- `/Templates/Edit?key={templateStepKey}&env={UAT|Production}` — editor.
- Discovery: dashboard `<a class="secondary" asp-page="/Templates/Index">Manage sub-step templates</a>` next to the existing "+ Add lender" button. No global navigation.

**Data flow — editor:**

1. User clicks "Manage sub-step templates" on the dashboard → GET `/Templates`.
2. `IndexModel.OnGetAsync` calls `SubStepTemplateService.ListSummariesAsync()` → returns 28 `TemplateSummary` records (14 step keys × 2 envs), each carrying `ItemCount` and a nullable `TemplateId`.
3. View renders two articles (UAT, Production), each with a 14-row table. Each row's Items cell links to `/Templates/Edit?key=...&env=...` whether the cell is "(empty)" or "N items".
4. On the editor: GET resolves `Template` (may be null) and `Items` (empty if no template). Renders Add form + items table + optional Template Notes section + collapsed "Delete entire template" details.
5. Add item: POST `?handler=AddItem` → `SubStepTemplateService.AddItemAsync(key, env, displayName, ownerRole)`. Lazy-creates the template row if missing. Computes `SequenceNumber = max+1`.
6. Move ↑ / ↓: POST → service swaps `SequenceNumber` with the prev/next item.
7. Rename / Reassign / Delete item: POST → matching service call.
8. Edit Notes: POST → `EditTemplateNotesAsync`.
9. Delete Template: POST → `DeleteTemplateAsync` → cascade-removes all items → redirect to editor (now empty page).
10. All handlers go through the `Run(key, env, action)` helper that catches `WorkflowException` → `TempData["Error"]` → redirect back to the editor.

**Data flow — eager seeding on run creation:**

1. User calls `WorkflowService.CreateLenderAsync(... startUat: true)` (or `StartRunAsync(lenderId, env)` directly).
2. Existing flow creates the `OnboardingRun` with 14 main steps, calls `run.Start()`, adds the run to `_db.Runs`.
3. **NEW** — `await SeedSubStepsFromTemplatesAsync(run);` runs before `SaveChangesAsync`.
4. The helper loads all `SubStepTemplate` rows for `run.EnvironmentType` and their `SubStepTemplateItem`s (two queries, grouped in memory).
5. For each step in `run.Steps`, looks up the template by `TemplateStepKey`. If found, materializes a `WorkflowSubStep` per item via `WorkflowSubStep.Create(step.Id, item.DisplayName, perStepSeq++, item.OwnerRole ?? step.OwnerRole)`.
6. All sub-steps added to `_db.SubSteps`.
7. Single `SaveChangesAsync` at the end persists run + steps + sub-steps atomically.

**Atomicity:** the entire `StartRunAsync` operation (lender existence check, run creation, sub-step seeding) commits in one transaction. Partial-seed scenarios cannot happen — if any `WorkflowSubStep.Create` throws, the whole `SaveChanges` rolls back.

**DI additions (1 line in `Program.cs`):**
```csharp
builder.Services.AddScoped<SubStepTemplateService>();
```

**Zero new NuGet dependencies.**

**One combined migration** `AddSubStepTemplates` creates both tables in a single `Up()`.

---

## 3. Data model

### 3.1 `SubStepTemplate` (container)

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

    public static SubStepTemplate Create(string templateStepKey, EnvironmentType environmentType);
    public void EditNotes(string? notes);
    public void TouchUpdated();
}
```

**Invariants:**
- `Create`: `templateStepKey` non-whitespace after trim → `WorkflowException("Template step key is required.")`. Trim `templateStepKey` on assignment. No format validation — the editor restricts the value to known keys via the list page's link structure; bogus keys persist harmlessly (no step matches at seed time).
- `EditNotes`: trim caption-style; reject if length > 500 → `WorkflowException("Notes too long (max 500 chars).")`. Null / empty / whitespace clears.
- `TouchUpdated`: sets `UpdatedUtc = DateTime.UtcNow`. Called by `SubStepTemplateService` whenever a child item is added / edited / removed.

### 3.2 `SubStepTemplateItem` (child)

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

    public static SubStepTemplateItem Create(Guid subStepTemplateId, string displayName, int sequenceNumber, OwnerRole? ownerRole);
    public void Rename(string newName);
    public void Reassign(OwnerRole? ownerRole);
    public void EditNotes(string? notes);
    public void SetSequence(int newSequence);
}
```

**Invariants:**
- `Create`: `displayName` non-whitespace → `WorkflowException("Item name is required.")`. `sequenceNumber > 0` → `WorkflowException("Sequence number must be positive.")`. Trim `displayName`.
- `Rename`: same non-whitespace + trim.
- `EditNotes`: same trim + max-500 rule.
- `SetSequence`: `newSequence > 0` → same exception.
- `Reassign`: accepts null (= inherit at seed time) or any `OwnerRole` enum value.

**`OwnerRole?` is nullable.** Null means "inherit the parent workflow step's owner at seed time." Maps directly to the seeding line: `var owner = item.OwnerRole ?? step.OwnerRole;`.

### 3.3 EF mapping (in `AppDbContext.cs`)

Add the two DbSets next to the existing ones:
```csharp
public DbSet<SubStepTemplate> SubStepTemplates => Set<SubStepTemplate>();
public DbSet<SubStepTemplateItem> SubStepTemplateItems => Set<SubStepTemplateItem>();
```

In `OnModelCreating`, insert these two blocks **before** the convention loop (alongside the existing entity configs):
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

**Unique index on `(TemplateStepKey, EnvironmentType)`** enforces "one template per key+env." The editor's lazy-create-on-first-add path relies on a `FirstOrDefaultAsync` lookup + insert; the unique index is a backstop against duplicate inserts under concurrent edits.

Cascade-from-template: `DeleteTemplate` wipes its items via the FK cascade.

The existing `ValueGenerated.Never` + enum-as-string convention loop picks up `Id`, `EnvironmentType`, and `OwnerRole` automatically — no per-entity tweaks.

### 3.4 Migration

One combined migration: `AddSubStepTemplates`. Generated via `dotnet tool run dotnet-ef migrations add AddSubStepTemplates --project MortgageLaw.EdcTracker`. Creates both tables, the unique index, the FK, in a single `Up()`. Applies on startup via `Database.MigrateAsync()` (already wired in `Program.cs`).

### 3.5 Design notes (deferred decisions)

- **No `Version` field.** v0.1's main-workflow templates are versioned because retroactive changes would corrupt in-flight runs. Sub-step templates don't have that problem — they capture a snapshot at run creation. If we ever need "show the template state at run creation time," that's a v0.8+ analytic feature.
- **No `IsActive` flag.** Empty templates are the "no defaults" state. No need for a soft-disable.
- **No history table.** Editor mutations are not audited.

---

## 4. Service layer

Two changes: a new `SubStepTemplateService` and a single new line + helper in `WorkflowService.StartRunAsync`.

### 4.1 `SubStepTemplateService` (new)

```csharp
namespace MortgageLaw.EdcTracker.Services;

public record TemplateSummary(string TemplateStepKey, EnvironmentType EnvironmentType, int ItemCount, Guid? TemplateId);

public class SubStepTemplateService
{
    private readonly AppDbContext _db;
    public SubStepTemplateService(AppDbContext db) => _db = db;

    public Task<IReadOnlyList<TemplateSummary>> ListSummariesAsync();
    public Task<SubStepTemplate?> GetAsync(string templateStepKey, EnvironmentType env);
    public Task<IReadOnlyList<SubStepTemplateItem>> GetItemsAsync(Guid templateId);

    public Task<SubStepTemplate> GetOrCreateAsync(string templateStepKey, EnvironmentType env);
    public Task EditTemplateNotesAsync(Guid templateId, string? notes);
    public Task DeleteTemplateAsync(Guid templateId);

    public Task<SubStepTemplateItem> AddItemAsync(string templateStepKey, EnvironmentType env, string displayName, OwnerRole? ownerRole);
    public Task RenameItemAsync(Guid itemId, string newName);
    public Task ReassignItemAsync(Guid itemId, OwnerRole? ownerRole);
    public Task EditItemNotesAsync(Guid itemId, string? notes);
    public Task MoveItemUpAsync(Guid itemId);
    public Task MoveItemDownAsync(Guid itemId);
    public Task DeleteItemAsync(Guid itemId);
}
```

### 4.2 Key method behaviors

**`ListSummariesAsync`:**
1. Enumerates known step keys from the existing v0.1 static lists `WorkflowTemplates.Uat()` and `WorkflowTemplates.Production()` — 14 + 14 = 28 entries.
2. Left-joins against `_db.SubStepTemplates` to fetch existing templates with their item counts.
3. Returns 28 `TemplateSummary` records. `ItemCount` is 0 when no template row exists OR the template is empty. `TemplateId` is null only when no template row exists.

**`GetOrCreateAsync`:**
- Loads by `(TemplateStepKey, EnvironmentType)`. If exists, returns. Otherwise creates an empty `SubStepTemplate` row via `SubStepTemplate.Create(key, env)` and saves.
- Called internally by `AddItemAsync` so the editor's "add first item" UX requires no separate "create template" step.

**`AddItemAsync`:**
1. `GetOrCreateAsync(key, env)` → ensures template exists.
2. `seq = (await _db.SubStepTemplateItems.Where(i => i.SubStepTemplateId == template.Id).Select(i => (int?)i.SequenceNumber).MaxAsync() ?? 0) + 1`.
3. `var item = SubStepTemplateItem.Create(template.Id, displayName, seq, ownerRole);` → domain validates.
4. `_db.SubStepTemplateItems.Add(item)`. Call `template.TouchUpdated()`. Save.

**`MoveItemUpAsync`:**
1. Load the item. Find the previous item: `_db.SubStepTemplateItems.Where(i => i.SubStepTemplateId == item.SubStepTemplateId && i.SequenceNumber < item.SequenceNumber).OrderByDescending(i => i.SequenceNumber).FirstOrDefaultAsync()`.
2. If null, throw `WorkflowException("Already at top.")`.
3. Capture both `SequenceNumber`s. Set `item.SetSequence(prev.SequenceNumber)` and `prev.SetSequence(originalItemSequence)`. Load template, `template.TouchUpdated()`. Save.

**`MoveItemDownAsync`:** mirror — find next item by `SequenceNumber > current` ordered ascending, throw `"Already at bottom."` if null.

**`DeleteItemAsync`:** removes the row; surviving items keep their existing sequences (gap-tolerant). Touch template's `UpdatedUtc`. Save.

**`DeleteTemplateAsync`:** removes the template row; cascade-FK handles items. No `TouchUpdated` needed.

### 4.3 `WorkflowService.StartRunAsync` extension

Existing body shape (from v0.1):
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

After modification:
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

    await SeedSubStepsFromTemplatesAsync(run);     // NEW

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

**Sub-step sequences restart at 1 per parent step.** Each step's seeded sub-steps are numbered 1, 2, 3 in template-item order, independent of the template item's own `SequenceNumber` (which is template-internal). Ensures subsequent v0.5 ad-hoc adds correctly receive `seq = maxExisting + 1` for that specific step.

**No audit events** for seeded sub-steps. Justified in spec §1 (deferred — would spam 70+ events at run creation).

**Single `SaveChangesAsync`** at the end of `StartRunAsync` persists the run, the 14 main steps, AND all seeded sub-steps atomically. Same transactional guarantee as before.

### 4.4 DI registration

In `Program.cs`, add one line next to the existing service registrations:
```csharp
builder.Services.AddScoped<SubStepTemplateService>();
```

`WorkflowService` constructor signature is unchanged — the seeding helper lives inside `WorkflowService` and uses the existing `_db` field.

---

## 5. UI

### 5.1 List page (`/Templates/Index`)

**PageModel** (`Pages/Templates/Index.cshtml.cs`):
```csharp
public class IndexModel : PageModel
{
    private readonly SubStepTemplateService _svc;
    public IndexModel(SubStepTemplateService svc) => _svc = svc;

    public IReadOnlyList<TemplateSummary> Summaries { get; private set; } = Array.Empty<TemplateSummary>();

    public async Task OnGetAsync() => Summaries = await _svc.ListSummariesAsync();
}
```

**View** (`Pages/Templates/Index.cshtml`): a back-link to dashboard, an `<hgroup>` title, then two `<article>` blocks (UAT + Production). Each renders a 14-row `<table>` of step keys + a clickable Items cell that links to the editor.

Cell text rules:
- `ItemCount == 0` → display `(empty)`.
- `ItemCount == 1` → display `1 item`.
- `ItemCount > 1` → display `N items`.

The link target is `asp-page="Edit" asp-route-key="..." asp-route-env="..."` regardless of cell state — empty cells route to the editor too so the user can add the first item.

### 5.2 Editor page (`/Templates/Edit`)

**PageModel** (`Pages/Templates/Edit.cshtml.cs`):
```csharp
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
    [BindProperty] public string? Notes { get; set; }

    public async Task<IActionResult> OnGetAsync(string key, EnvironmentType env);
    public Task<IActionResult> OnPostAddItemAsync(string key, EnvironmentType env);
    public Task<IActionResult> OnPostRenameItemAsync(string key, EnvironmentType env, Guid itemId, string displayName);
    public Task<IActionResult> OnPostReassignItemAsync(string key, EnvironmentType env, Guid itemId, OwnerRole? ownerRole);
    public Task<IActionResult> OnPostMoveUpAsync(string key, EnvironmentType env, Guid itemId);
    public Task<IActionResult> OnPostMoveDownAsync(string key, EnvironmentType env, Guid itemId);
    public Task<IActionResult> OnPostDeleteItemAsync(string key, EnvironmentType env, Guid itemId);
    public Task<IActionResult> OnPostEditTemplateNotesAsync(string key, EnvironmentType env, Guid templateId, string? notes);
    public Task<IActionResult> OnPostDeleteTemplateAsync(string key, EnvironmentType env, Guid templateId);

    private async Task<IActionResult> Run(string key, EnvironmentType env, Func<Task> action)
    {
        try { await action(); }
        catch (WorkflowException ex) { TempData["Error"] = ex.Message; }
        return RedirectToPage("Edit", new { key, env });
    }
}
```

Eight POST handlers all route through `Run`. `OnPostDeleteTemplateAsync` wraps the void-returning `DeleteTemplateAsync` in an async lambda because the helper expects `Func<Task>`.

**View** (`Pages/Templates/Edit.cshtml`) layout:
1. Back link to `/Templates`.
2. `<hgroup>` with `@Model.TemplateStepKey` + small `@Model.EnvironmentType`.
3. `TempData["Error"]` rendered as `<article class="contrast">`.
4. If `Model.Template is null`: a `<small>` note "No template exists yet. Add the first item below to create one." (no Notes section, no Delete option).
5. If `Model.Template is not null`: a Template Notes article with a `<textarea>` + Save button, plus a collapsed `<details>` "Delete entire template" with `class="contrast"` styling.
6. Items article:
   - If `Model.Items.Count == 0`: `<small>No items yet.</small>`.
   - Otherwise a `<table>` with columns `#`, `Name`, `Owner`, `Order` (Up/Down buttons), `Actions` (Edit collapse + Delete button).
   - Add-item form below the table with `DisplayName`, `OwnerRole` (select with "(inherit parent step's owner)" empty option), Add button.

**Move ↑ / ↓ disabled state:** the view computes `isFirst = i == 0` and `isLast = i == Items.Count - 1` and renders `disabled="@isFirst"` / `disabled="@isLast"` on the respective buttons. Razor's bool-attribute rendering correctly omits `disabled` when the expression is `false`.

**OwnerRole select rendering:**
```html
<select name="ownerRole">
  <option value="">(inherit parent step's owner)</option>
  @foreach (var role in Enum.GetValues<OwnerRole>())
  { <option value="@role" selected="@(role == item.OwnerRole)">@role</option> }
</select>
```

The empty-value `<option>` binds to `null` via ASP.NET Core's enum binder.

### 5.3 Dashboard link (`Pages/Index.cshtml`)

Find the existing line:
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

`class="secondary"` styles the templates link as the lower-prominence outline button.

### 5.4 No global navigation

The `_Layout.cshtml` (v0.1 baseline) has only `<main class="container">@RenderBody()</main>` — no header nav. We're not adding one here. v0.8+ can revisit when the page tree grows further.

---

## 6. Error handling

| Where | Failure | Surface |
|---|---|---|
| `SubStepTemplate.Create` | Empty `templateStepKey` | `WorkflowException("Template step key is required.")` |
| `SubStepTemplate.EditNotes` | Notes length > 500 | `WorkflowException("Notes too long (max 500 chars).")` |
| `SubStepTemplateItem.Create` | Empty `displayName` | `WorkflowException("Item name is required.")` |
| `SubStepTemplateItem.Create` | `sequenceNumber <= 0` | `WorkflowException("Sequence number must be positive.")` |
| `SubStepTemplateItem.Rename` | Empty new name | Same `"Item name is required."` |
| `SubStepTemplateItem.SetSequence` | `newSequence <= 0` | Same `"Sequence number must be positive."` |
| `SubStepTemplateService.MoveItemUpAsync` | Already at top | `WorkflowException("Already at top.")` |
| `SubStepTemplateService.MoveItemDownAsync` | Already at bottom | `WorkflowException("Already at bottom.")` |
| `SubStepTemplateService.*Async` | Item / template not found | `WorkflowException("Item not found.")` / `("Template not found.")` |
| `EditModel.Run` helper | Any `WorkflowException` | `TempData["Error"]` → redirect to Edit |
| `WorkflowService.SeedSubStepsFromTemplatesAsync` | `WorkflowSubStep.Create` invariant fails | Bubbles `WorkflowException` to `StartRunAsync` caller. Should be impossible since `AddItemAsync` validates name non-empty; defensive only. |
| `OnPostAddItemAsync` | Empty `DisplayName` submitted | Domain throws → `TempData["Error"]` → form re-renders with the bound value preserved |

**Concurrency.** No rowversion / If-Match. Two tabs editing the same template last-write-wins. A simultaneous MoveUp by two operators on adjacent items would race: both reads see original sequences; second swap undoes the first. Acceptable for single-developer internal tool; revisit if multi-staff editing ever lands.

**Sequence gaps after Delete.** Intentional. View orders by `SequenceNumber`; gaps are visually invisible. Next `AddItem` continues from `max+1`. No renumber.

**Unknown step key in URL.** `/Templates/Edit?key=bogus&env=UAT` renders normally. Items added under that key persist but never seed any run. Operator footgun, not a defect — the list page only links to keys from `WorkflowTemplates.Uat()` / `Production()` static lists.

---

## 7. Testing

Suite goes from **80 → 103** tests.

### 7.1 New test files

| File | Coverage |
|---|---|
| `tests/EdcTracker.Tests/SubStepTemplateTests.cs` | Domain invariants for both entities. `Template_Create_rejects_empty_step_key`, `Template_Create_trims_step_key`, `Template_EditNotes_rejects_too_long`, `Item_Create_rejects_empty_name`, `Item_Create_rejects_non_positive_sequence`, `Item_Rename_rejects_empty`, `Item_SetSequence_rejects_non_positive`, `Item_Reassign_accepts_null`. ~8 tests (a touch more than the in-section estimate of 6 — adding `Reassign(null)` + the trim coverage). |
| `tests/EdcTracker.Tests/SubStepTemplateServiceTests.cs` | Service CRUD + reorder against real SQLite. `GetOrCreate_returns_existing_when_present`, `GetOrCreate_creates_when_missing`, `AddItem_appends_with_next_sequence`, `AddItem_lazily_creates_template`, `RenameItem_updates_name`, `ReassignItem_supports_null_for_inherit`, `MoveUp_swaps_with_prev`, `MoveUp_throws_when_already_at_top`, `MoveDown_swaps_with_next`, `MoveDown_throws_when_already_at_bottom`, `DeleteItem_leaves_sequence_gap`, `DeleteTemplate_cascades_to_items`, `ListSummaries_returns_28_entries_with_counts`, `EditTemplateNotes_persists`. ~14 tests. |
| `tests/EdcTracker.Tests/SubStepSeedingTests.cs` | End-to-end seeding via `WorkflowService.StartRunAsync` against real SQLite + DbSeeder. `Run_seeds_sub_steps_from_matching_template`, `Run_skips_steps_with_no_matching_template`, `Run_ignores_templates_for_other_env`, `Seeded_sub_step_inherits_owner_when_template_item_has_null`, `Seeded_sub_step_uses_template_owner_when_specified`, `Sub_step_sequence_restarts_at_1_per_parent_step`, `Empty_template_seeds_no_sub_steps`. ~7 tests. |

Combined: ~29 new tests. Suite finishes at **109** (slightly higher than the section's ~103 estimate; the entity + service tests get an extra few each for symmetry).

### 7.2 Test fixture pattern

Both service and seeding tests use the standard `NewDb(out path)` SQLite-file fixture pattern from `HappyPathTests` / `EmailServiceTests` / `AttachmentServiceTests`: temp file, `Migrate()`, `DbSeeder.SeedAsync()`, best-effort `File.Delete` cleanup in `Dispose`/`finally`. No new test infrastructure required.

### 7.3 Coverage matrix vs. requirements

| Requirement | Covered by |
|---|---|
| Template entity invariants | `SubStepTemplateTests.Template_*` |
| TemplateItem entity invariants | `SubStepTemplateTests.Item_*` |
| Unique `(TemplateStepKey, EnvironmentType)` index | `GetOrCreate_returns_existing_when_present` |
| Sequence-as-max+1 on add | `AddItem_appends_with_next_sequence` |
| Lazy template creation | `AddItem_lazily_creates_template` |
| Reorder swap behavior | `MoveUp_swaps_with_prev`, `MoveDown_swaps_with_next` |
| Reorder edge guards | `MoveUp_throws_when_already_at_top`, `MoveDown_throws_when_already_at_bottom` |
| Delete leaves sequence gap | `DeleteItem_leaves_sequence_gap` |
| Cascade delete | `DeleteTemplate_cascades_to_items` |
| ListSummaries full grid | `ListSummaries_returns_28_entries_with_counts` |
| Seeding applies templates to matching steps | `Run_seeds_sub_steps_from_matching_template` |
| Seeding skips when no template | `Run_skips_steps_with_no_matching_template` |
| Seeding respects environment | `Run_ignores_templates_for_other_env` |
| OwnerRole = null inherits parent | `Seeded_sub_step_inherits_owner_when_template_item_has_null` |
| OwnerRole specified overrides parent | `Seeded_sub_step_uses_template_owner_when_specified` |
| Sub-step sequence per parent step | `Sub_step_sequence_restarts_at_1_per_parent_step` |
| Empty template seeds nothing | `Empty_template_seeds_no_sub_steps` |

### 7.4 No page-level smoke test in v0.7

Same posture as v0.4 / v0.5 / v0.6. The editor handlers are thin wrappers over `SubStepTemplateService` (already tested at the integration layer). If runtime issues with the Razor wiring surface, we add a `WebApplicationFactory` test in v0.8+.

### 7.5 Implementer manual smoke (T-last)

After all tests are green, run the app once and walk through:

1. Open the dashboard. Click "Manage sub-step templates". Land on `/Templates`. Confirm two articles (UAT + Production) each with 14 rows showing "(empty)".
2. Click the UAT cell for `request_credentials`. Land on the editor. Add an item ("Verify marketplace approval email"). Confirm sequence = 1.
3. Add a second item ("Confirm Encompass UAT activated for lender") with `OwnerRole = LenderAdmin`. Sequence = 2.
4. Click ↑ on item 2. Confirm sequences swap.
5. Edit notes: "Send this template to all new lenders". Save.
6. Click "← All templates". Confirm the UAT `request_credentials` cell now reads "2 items".
7. Back on the dashboard, click "+ Add lender". Create a test lender with "Start UAT" checked.
8. Open the new lender → click step 1 (`request_credentials`). Confirm 2 sub-steps are pre-populated under the Sub-steps article, in template order, with correct owners (one inherited from parent step, one `LenderAdmin`).
9. Verify the v0.5 parent-completion guard still works (Mark complete on step 1 is blocked until both sub-steps are closed).
10. Create another test lender WITHOUT "Start UAT". Open its detail page; confirm no run exists; sub-steps therefore not seeded (nothing to seed).

---

## 8. Out-of-scope: explicit deferrals

| Deferred | Reason |
|---|---|
| Per-lender overrides | Single global template per (key, env) is the v0.7 contract. Overrides land in v0.8+ if a real need emerges. |
| Versioned templates | YAGNI for v0.7 — runs capture a snapshot at creation. |
| Audit events for template edits | Editor mutations not audited. v0.8+ if multi-staff editing lands. |
| Audit events on seeded sub-steps | Would spam 70+ events at run creation. Seeded sub-steps appear silently. |
| Retroactive seeding | Editing a template after a run exists has no effect on that run. Intentional. |
| Manual "Apply template" on existing step | Ad-hoc adds via v0.5 path still work; explicit "apply now" not needed. |
| Drag-and-drop reorder | Up/Down buttons only. No JS. |
| Auto-renumber after Delete | Sequences become non-contiguous; ordering still correct. |
| Global navigation refactor | Editor reachable from dashboard link. |
| Bulk import/export | v0.8+ if cross-environment template sharing becomes a need. |
| Lender-aware previews | Create a test lender to see the seed result. |
| Page-level smoke tests | Service tests cover load-bearing paths. |
| Authentication / role gating | No auth in v0.1-spine; v0.8+. |
| Notes audit log | Notes are last-write-wins; no history. |

---

## 9. Migration / deployment notes

- Zero new NuGet dependencies.
- One EF migration `AddSubStepTemplates` — creates both new tables in a single `Up()`. Applies on startup.
- No `appsettings.json` changes.
- One new DI registration (`AddScoped<SubStepTemplateService>`).
- No changes to existing pages other than `Pages/Index.cshtml` (dashboard link) and `WorkflowService.StartRunAsync` (seeding hook).
- Tag at end: `v0.7-substep-templates`.

---

## 10. Self-review

- **Placeholder scan:** zero TBD / TODO. Every code-block sketch shows literal code that compiles against v0.5 / v0.6's existing types (`WorkflowSubStep`, `WorkflowStep`, `OnboardingRun`, `EnvironmentType`, `OwnerRole`, `WorkflowException`).
- **Internal consistency:** the seeding rule "OwnerRole? null → inherit parent step's owner" stated identically in §3.2 (entity), §4.2 (service), §4.3 (seeding helper), and §5.2 (editor select). The `(TemplateStepKey, EnvironmentType)` unique-index claim in §3.3 matches the `GetOrCreateAsync` logic in §4.2. The 28-cell grid in §5.1 matches `ListSummariesAsync`'s contract in §4.2.
- **Scope:** medium-sized slice. Larger than v0.6 (3 files) and v0.4 (3 files). Smaller than v0.5 (which had 2 new aggregates AND attachments). Estimate ~6-8 implementation tasks.
- **Ambiguity:** the one ambiguity worth noting — does an empty template seed nothing or seed something? Resolved in §3.5 and §7.3: empty template seeds zero sub-steps (`itemsByTemplate` skip on the empty grouping). Test `Empty_template_seeds_no_sub_steps` locks it in.
