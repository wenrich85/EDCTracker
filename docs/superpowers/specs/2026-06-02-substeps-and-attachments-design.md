# Sub-Steps + Attachments (v0.5) — Design

**Status:** approved 2026-06-02 (pending file-level review)
**Builds on:** v0.4-step-page (`docs/superpowers/specs/2026-06-01-step-page-design.md`, tag `v0.4-step-page`).
**Architectural posture:** extend v0.1-spine in place. Two new aggregates, one combined migration, one new service, ~8 new handlers on the existing Step page, one new download page. Zero new NuGet dependencies.

---

## 1. Goal and scope

Add the ability to (a) break a workflow step down into a checklist of mini-workflow sub-steps with their own state machine, and (b) attach one or many files (screenshots, PDFs, anything) to either a parent step or an individual sub-step. Both features land in the same slice (v0.5) at the user's request.

**In scope for v0.5.**
- New `WorkflowSubStep` aggregate per `WorkflowStep`: full status state machine (NotStarted/Waiting/InProgress/Blocked/Completed/Skipped) reusing the existing transition table, plus DisplayName, OwnerRole, BlockerReason, Notes, timestamps.
- Ad-hoc sub-step creation on the Step page (no templated seeds).
- 6 sub-step lifecycle methods on `WorkflowService`: Add, Rename, Reassign, Advance, AppendNote, Delete.
- **Parent-completion guard:** completing a parent step is blocked while any sub-step is not Completed/Skipped. Service-level pre-check in `WorkflowService.AdvanceStepAsync`.
- New `Attachment` aggregate: row references its parent step (required) and optionally a sub-step. Stores `OriginalFileName`, `StoredFileName`, `ContentType`, `SizeBytes`, optional `Caption`, timestamps.
- File storage on local filesystem under `data/artifacts/{lenderId-N}/{stepId-N}/{attachmentId-N}{ext}`.
- New `AttachmentService` with `UploadAsync` / `OpenForDownloadAsync` / `DeleteAsync`.
- New `/Lenders/Attachment?id={attachmentId}` download page returning `FileStreamResult` with the original filename.
- Step page gains two new sections — Sub-steps (table with row-level forms), Step attachments (parent-step files). Per-sub-step attachments render inline within each sub-step row.
- Audit trail for both features rides on the existing `WorkflowStepEvent` log on the parent step (no new event table).
- Any file type accepted, size-capped at 25 MB by default.

**Out of scope for v0.5 (explicitly deferred).**
- Templated/seeded sub-step lists per the 14 main step keys.
- Auto-advance parent step when sub-steps complete (operators picked strict-block-and-manual-complete).
- Sub-step audit events as a separate event log (folded into parent step's events).
- Image preview / thumbnail generation.
- Magic-number / MIME sniffing beyond `IFormFile.ContentType`.
- Virus scanning.
- Multi-machine / cloud blob storage.
- Detail page aggregating sub-step state (e.g. "step 1 has 2 of 3 sub-steps done").
- Re-linking attachments from sub-step to parent on sub-step delete (blocked instead).
- Page-level `WebApplicationFactory` smoke tests for the new handlers.
- Auth / role-based action visibility.
- Kestrel `MaxRequestBodySize` tuning to match `AttachmentStorageOptions.MaxBytes`.

---

## 2. Architecture

```
MortgageLaw.EdcTracker/
├── Models/
│   ├── WorkflowSubStep.cs                       NEW aggregate
│   └── Attachment.cs                            NEW aggregate
├── Services/
│   ├── AttachmentStorageOptions.cs              NEW (data/artifacts root path + MaxBytes)
│   ├── AttachmentService.cs                     NEW (upload/download/delete)
│   └── WorkflowService.cs                       MODIFIED (6 sub-step methods + AdvanceStepAsync guard)
├── Pages/Lenders/
│   ├── Attachment.cshtml(.cs)                   NEW download streaming page
│   └── Step.cshtml(.cs)                         MODIFIED (2 new sections, 8 new handlers, AttachmentService injection)
├── Data/AppDbContext.cs                         MODIFIED (2 DbSets + mappings + FKs)
├── Migrations/{ts}_AddSubStepsAndAttachments.cs NEW combined migration
├── Program.cs                                   MODIFIED (Configure + AddScoped<AttachmentService>)
└── appsettings.json                             MODIFIED (Attachments section)

tests/EdcTracker.Tests/
├── WorkflowSubStepTests.cs                      NEW domain invariants + state machine (~8 tests)
├── AttachmentTests.cs                           NEW domain invariants (~4 tests)
├── AttachmentServiceTests.cs                    NEW integration (~9 tests)
└── HappyPathTests.cs                            AUGMENTED with 1 new parent-completion-guard test
                                                 (or new SubStepBlocksParentTests.cs)
```

**Data flow — sub-step happy paths:**

1. *Create.* User on Step page → POST `?handler=AddSubStep` with `displayName` (+ optional `ownerRole`) → `WorkflowService.AddSubStepAsync(stepId, displayName, ownerRole)` resolves default owner from parent step, computes `sequenceNumber = max+1`, creates `WorkflowSubStep`, writes `SubStepAdded` audit event to parent. SaveChanges → redirect.
2. *Advance.* User clicks Done/Block on a sub-step row → POST `?handler=AdvanceSubStep` with `subStepId, status, note?, blocker?` → `WorkflowService.AdvanceSubStepAsync(...)` → `subStep.TransitionTo(status, note, blocker)` validates via `WorkflowStep.IsValidTransition(from, to)` static helper → writes `SubStepStatusChanged` audit event to parent. SaveChanges → redirect.
3. *Parent-completion guard.* User clicks Mark complete on parent → existing `OnPostAdvanceAsync` → `WorkflowService.AdvanceStepAsync(stepId, Completed, ...)` — **NEW pre-check**: queries `_db.SubSteps.AnyAsync(s => s.WorkflowStepId == stepId && s.Status != Completed && s.Status != Skipped)`. If any open, throws `WorkflowException("Complete all sub-steps before completing this step.")`. Otherwise delegates to existing domain `OnboardingRun.AdvanceStep` path.

**Data flow — attachment happy paths:**

1. *Upload.* User submits the upload form on Step page or inside a sub-step row (multipart POST `?handler=UploadAttachment` with `IFormFile file, string? caption, Guid? subStepId`) → `AttachmentService.UploadAsync(stepId, subStepId, file, caption)`:
   - Validates `file.Length > 0` and `file.Length <= MaxBytes`.
   - Loads step → resolves `lenderId` via parent run.
   - If `subStepId` provided, verifies it belongs to `stepId`.
   - Generates `attachmentId = Guid.NewGuid()`. Sanitizes extension: `ext = Path.GetExtension(file.FileName).ToLowerInvariant()`. If `ext` length > 16 or contains chars outside `[a-z0-9.]`, set `ext = ""`.
   - Storage path: `Path.Combine(options.RootPath, lenderId.ToString("N"), stepId.ToString("N"), $"{attachmentId:N}{ext}")`.
   - `Directory.CreateDirectory(parent)`.
   - Streams `file.CopyToAsync(FileStream)`.
   - Creates `Attachment.Create(id: attachmentId, stepId, subStepId, originalFileName, storedFileName, contentType, sizeBytes, caption)`.
   - On `IOException` during copy or `DbUpdateException` during save: best-effort `File.Delete(storagePath)` and rethrow as `WorkflowException`.
   - Writes `AttachmentUploaded` audit event to parent step. SaveChanges → redirect.

2. *Download.* User clicks attachment link → GET `/Lenders/Attachment?id={attachmentId}` → `AttachmentModel.OnGetAsync(id)` → `AttachmentService.OpenForDownloadAsync(id)` returns `(stream, attachment)` → page returns `File(stream, contentType, originalFileName)`. ASP.NET Core's `FileStreamResult` disposes the stream.

3. *Delete.* User clicks Remove → POST `?handler=DeleteAttachment` with `attachmentId` → `AttachmentService.DeleteAsync(id)`:
   - Removes the row. SaveChanges.
   - Best-effort `try { File.Delete(storagePath); } catch { }`. Orphan files are acceptable; DB-removed-but-link-still-renders is not.
   - Writes `AttachmentDeleted` audit event to parent step.

**DI wiring (additions in `Program.cs`):**
```csharp
builder.Services.Configure<AttachmentStorageOptions>(builder.Configuration.GetSection("Attachments"));
builder.Services.AddScoped<AttachmentService>();
```

`WorkflowService` already registered; sub-step methods are additions to its public surface.

**`appsettings.json` addition:**
```json
"Attachments": {
  "RootPath": "./data/artifacts",
  "MaxBytes": 26214400
}
```

**Zero new NuGet dependencies.** `IFormFile`, `Microsoft.Extensions.Options`, `System.IO.File` are all in the framework / Web SDK.

---

## 3. Sub-step domain model

### 3.1 `WorkflowSubStep` aggregate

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

    public static WorkflowSubStep Create(Guid workflowStepId, string displayName, int sequenceNumber, OwnerRole ownerRole);
    public void Rename(string newName);
    public void Reassign(OwnerRole owner);
    public void TransitionTo(StepStatus newStatus, string? note = null, string? blockerReason = null);
    public void AppendNote(string note);
}
```

### 3.2 Invariants

- `Create`: `displayName` non-whitespace after trim → `WorkflowException("Sub-step name is required.")`. `sequenceNumber > 0`. Trims `displayName`.
- `Rename`: same name validation.
- `TransitionTo`: reuses `WorkflowStep.IsValidTransition(currentStatus, newStatus)` (existing static helper from v0.1). Invalid → `WorkflowException("Cannot move sub-step '{name}' from {from} to {to}.")`. `Blocked` requires `blockerReason` non-empty → `WorkflowException("A blocker reason is required.")`.
- `TransitionTo`: stamps `StartedUtc = DateTime.UtcNow` on first transition to `InProgress` (only if currently null). Stamps `CompletedUtc = DateTime.UtcNow` on transition to `Completed` or `Skipped`. Clears `BlockerReason` when leaving `Blocked`.
- `AppendNote`: empty/whitespace note silently ignored (matches `WorkflowStep.AppendNote` semantics from v0.1). Notes appended with `\n---\n` separator between entries — same convention as parent step.
- No auto-advance behavior. Sub-steps don't participate in `OnboardingRun.AdvanceNextStep`.

### 3.3 EF mapping

In `AppDbContext.cs`:
```csharp
public DbSet<WorkflowSubStep> SubSteps => Set<WorkflowSubStep>();

// in OnModelCreating, before the convention loop:
b.Entity<WorkflowSubStep>(e =>
{
    e.HasOne<WorkflowStep>().WithMany().HasForeignKey(x => x.WorkflowStepId).OnDelete(DeleteBehavior.Cascade);
    e.HasIndex(x => new { x.WorkflowStepId, x.SequenceNumber });
});
```

Cascade-from-step: hard-deleting a step removes its sub-steps. The existing `ValueGenerated.Never` + enum-as-string convention loop picks up `Id` and `Status` automatically.

### 3.4 Audit-event payloads

Sub-step state changes write to the parent step's `WorkflowStepEvent` log via `WorkflowService.AddSystemEventAsync(stepId, eventType, payloadJson)` (v0.3 plumbing). No separate sub-step event log.

| EventType | Payload |
|---|---|
| `SubStepAdded` | `{ "subStepId": "...", "name": "..." }` |
| `SubStepStatusChanged` | `{ "subStepId": "...", "name": "...", "from": "NotStarted", "to": "InProgress", "note": "...", "blocker": "..." }` |
| `SubStepRenamed` | `{ "subStepId": "...", "from": "...", "to": "..." }` |
| `SubStepOwnerChanged` | `{ "subStepId": "...", "name": "...", "to": "LenderAdmin" }` |
| `SubStepNoteAdded` | `{ "subStepId": "...", "name": "...", "length": 42 }` |
| `SubStepDeleted` | `{ "subStepId": "...", "name": "..." }` |

Payloads truncate `note` and `blocker` values to 500 chars before serialization (consistent with v0.3's audit-payload conventions).

---

## 4. Attachment domain model + storage

### 4.1 `Attachment` aggregate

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

    public static Attachment Create(Guid id, Guid workflowStepId, Guid? workflowSubStepId,
        string originalFileName, string storedFileName, string contentType, long sizeBytes, string? caption);

    public void EditCaption(string? caption);
}
```

### 4.2 Invariants

- `Create`: `originalFileName` non-whitespace after trim → `WorkflowException("File name is required.")`. `storedFileName` non-whitespace. `contentType` non-whitespace (service falls back to `"application/octet-stream"` if `IFormFile.ContentType` is missing/empty). `sizeBytes >= 0`. `caption` (if not null) trimmed; reject if length > 500 → `WorkflowException("Caption too long (max 500 chars).")`.
- `Create` accepts explicit `id` so the on-disk filename matches the row Id deterministically.
- `EditCaption`: same length validation; nulls allowed (clears caption).

### 4.3 EF mapping

```csharp
public DbSet<Attachment> Attachments => Set<Attachment>();

// in OnModelCreating, before the convention loop:
b.Entity<Attachment>(e =>
{
    e.HasOne<WorkflowStep>().WithMany().HasForeignKey(x => x.WorkflowStepId).OnDelete(DeleteBehavior.Cascade);
    e.HasOne<WorkflowSubStep>().WithMany().HasForeignKey(x => x.WorkflowSubStepId).OnDelete(DeleteBehavior.NoAction);
    e.HasIndex(x => x.WorkflowStepId);
    e.HasIndex(x => x.WorkflowSubStepId);
});
```

Cascade-from-step: deleting a step removes its attachment rows (file cleanup happens via the service's higher-level path — direct DB delete of a step is a rare admin action, files become orphan, no harm). No-action-from-sub-step: sub-step delete is blocked by service if attachments reference it.

### 4.4 Storage layout

```
data/artifacts/
└── {lenderId-N}/
    └── {stepId-N}/
        ├── {attachmentId-N}{.ext}
        └── {attachmentId-N}{.ext}
```

Sub-step attachments live under the parent step's folder. The sub-step linkage is in the DB row, not the path. Simpler enumeration of "all files for this step."

### 4.5 Filename safety

- `storedFileName = $"{attachmentId:N}{extension}"`. The Guid is server-generated; no user input touches the storage path.
- `extension = Path.GetExtension(file.FileName).ToLowerInvariant()`. If length > 16 or contains characters outside `[a-z0-9.]` (Regex check), set `extension = ""`.
- `OriginalFileName` is preserved verbatim in the DB row for display and the `Content-Disposition` header on download.
- Path-traversal is impossible: all path segments are Guids; `Path.Combine` cannot escape the root.

### 4.6 Content-type handling

- Trusts `IFormFile.ContentType` for v0.5. Fallback to `"application/octet-stream"` when missing/empty.
- No MIME sniffing. No magic-number validation.
- Download returns whatever was stored. Browsers preview images and PDFs inline; download anything else.

### 4.7 Max size

`AttachmentStorageOptions.MaxBytes` default 26 214 400 (25 MB). Service throws `WorkflowException($"File too large ({sizeBytes:N0} bytes; max {maxBytes:N0}).")` before any disk write. ASP.NET Core's Kestrel default ~30 MB request body limit sits above this and provides a backstop. If a 40 MB upload is attempted, Kestrel rejects the request before our service runs; the user sees a generic browser error. Tuning Kestrel to match `MaxBytes * 1.05` is a v0.6 polish.

---

## 5. Service layer

### 5.1 `WorkflowService` additions

Six new public methods:

```csharp
public async Task<WorkflowSubStep> AddSubStepAsync(Guid stepId, string displayName, OwnerRole? ownerRole = null);
public async Task RenameSubStepAsync(Guid subStepId, string newName);
public async Task ReassignSubStepAsync(Guid subStepId, OwnerRole owner);
public async Task AdvanceSubStepAsync(Guid subStepId, StepStatus status, string? note, string? blockerReason);
public async Task AppendSubStepNoteAsync(Guid subStepId, string note);
public async Task DeleteSubStepAsync(Guid subStepId);
```

**`AddSubStepAsync`:**
1. Load step. Throw if null.
2. Resolve `ownerRole = ownerRole ?? step.OwnerRole`.
3. Compute `seq = (await _db.SubSteps.Where(s => s.WorkflowStepId == stepId).Select(s => (int?)s.SequenceNumber).MaxAsync() ?? 0) + 1`.
4. `var sub = WorkflowSubStep.Create(stepId, displayName, seq, ownerRole.Value);`
5. `_db.SubSteps.Add(sub)`.
6. `await AddSystemEventAsync(stepId, "SubStepAdded", JsonSerializer.Serialize(new { subStepId = sub.Id, name = sub.DisplayName }))` — internal call to existing v0.3 method.
7. SaveChanges. Return.

**`AdvanceSubStepAsync`:**
1. Load sub-step. Throw if null.
2. Capture `from = sub.Status`.
3. `sub.TransitionTo(status, note, blockerReason)`.
4. Write `SubStepStatusChanged` audit event to parent step.
5. SaveChanges.

**Other sub-step methods** follow the same pattern: load, mutate, audit, save.

**`DeleteSubStepAsync`:**
1. Load sub-step.
2. `if (await _db.Attachments.AnyAsync(a => a.WorkflowSubStepId == subStepId)) throw new WorkflowException("Cannot delete sub-step: it has attachments. Remove them first.");`
3. Capture name for audit.
4. `_db.SubSteps.Remove(sub)`.
5. Write `SubStepDeleted` audit event.
6. SaveChanges.

**`AdvanceStepAsync` guard (modification to existing v0.1 method):**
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

The guard runs *before* the domain call. Existing domain predecessor-check still fires after. Step status transitions other than `Completed` (Block, InProgress, Waiting, etc.) skip the guard entirely.

### 5.2 `AttachmentService`

```csharp
public class AttachmentService
{
    private readonly AppDbContext _db;
    private readonly AttachmentStorageOptions _options;
    private readonly WorkflowService _wf;   // for audit-event writes

    public AttachmentService(AppDbContext db, IOptions<AttachmentStorageOptions> options, WorkflowService wf);

    public async Task<Attachment> UploadAsync(Guid stepId, Guid? subStepId, IFormFile file, string? caption, CancellationToken ct = default);
    public async Task<(Stream stream, Attachment attachment)> OpenForDownloadAsync(Guid attachmentId, CancellationToken ct = default);
    public async Task DeleteAsync(Guid attachmentId, CancellationToken ct = default);
}

public class AttachmentStorageOptions
{
    public string RootPath { get; set; } = "./data/artifacts";
    public long MaxBytes { get; set; } = 26214400;
}
```

### 5.3 `UploadAsync` order of operations

1. `if (file is null || file.Length == 0) throw new WorkflowException("File is empty.")`.
2. `if (file.Length > _options.MaxBytes) throw new WorkflowException($"File too large ({file.Length:N0} bytes; max {_options.MaxBytes:N0}).")`.
3. Load step. Throw if null.
4. Resolve `lenderId` via `_db.Runs.Where(r => r.Id == step.OnboardingRunId).Select(r => r.LenderClientId).FirstAsync(ct)`.
5. If `subStepId` not null: `if (!await _db.SubSteps.AnyAsync(s => s.Id == subStepId && s.WorkflowStepId == stepId, ct)) throw new WorkflowException("Sub-step does not belong to this step.")`.
6. `var attachmentId = Guid.NewGuid();`.
7. Sanitize extension: `var rawExt = Path.GetExtension(file.FileName).ToLowerInvariant(); var ext = (rawExt.Length <= 16 && Regex.IsMatch(rawExt, "^\\.?[a-z0-9]*$")) ? rawExt : "";`.
8. Build storage path: `var path = Path.Combine(_options.RootPath, lenderId.ToString("N"), stepId.ToString("N"), $"{attachmentId:N}{ext}");`.
9. `Directory.CreateDirectory(Path.GetDirectoryName(path)!);`.
10. Stream to disk inside a try/catch:
    ```csharp
    try
    {
        await using var fs = File.Create(path);
        await file.CopyToAsync(fs, ct);
    }
    catch (IOException)
    {
        try { File.Delete(path); } catch { }
        throw new WorkflowException("Failed to save uploaded file.");
    }
    ```
11. Create entity:
    ```csharp
    var att = Attachment.Create(
        id: attachmentId,
        workflowStepId: stepId,
        workflowSubStepId: subStepId,
        originalFileName: file.FileName,
        storedFileName: $"{attachmentId:N}{ext}",
        contentType: string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType,
        sizeBytes: file.Length,
        caption: caption);
    ```
12. `_db.Attachments.Add(att);`.
13. Try saving:
    ```csharp
    try
    {
        await _wf.AddSystemEventAsync(stepId, "AttachmentUploaded",
            JsonSerializer.Serialize(new { attachmentId, originalFileName = file.FileName, subStepId }));
        await _db.SaveChangesAsync(ct);
    }
    catch (DbUpdateException)
    {
        try { File.Delete(path); } catch { }
        throw;
    }
    ```
14. Return `att`.

### 5.4 `OpenForDownloadAsync` order of operations

1. Load `Attachment`. Throw `WorkflowException("Attachment not found.")` if null.
2. Resolve `lenderId` via `_db.Runs.Where(r => r.Steps.Any(s => s.Id == att.WorkflowStepId)).Select(r => r.LenderClientId).FirstAsync(ct)`. (Single query thanks to `r.Steps` navigation.)
3. Build path: `Path.Combine(_options.RootPath, lenderId.ToString("N"), att.WorkflowStepId.ToString("N"), att.StoredFileName)`.
4. `if (!File.Exists(path)) throw new WorkflowException("Attachment file missing from disk.")`.
5. Return `(File.OpenRead(path), att)`. `FileStreamResult` (from the calling page) disposes the stream.

### 5.5 `DeleteAsync` order of operations

1. Load attachment. Throw if null.
2. Resolve `lenderId` same as download.
3. Build path same as download.
4. `_db.Attachments.Remove(att)`.
5. Write `AttachmentDeleted` audit event to parent step via `_wf.AddSystemEventAsync`.
6. SaveChanges.
7. After commit: `try { File.Delete(path); } catch { }`. Orphan files are recoverable; DB-removed-but-still-clickable is the worse failure to avoid.

### 5.6 DI registration

```csharp
builder.Services.Configure<AttachmentStorageOptions>(builder.Configuration.GetSection("Attachments"));
builder.Services.AddScoped<AttachmentService>();
```

---

## 6. UI surface

### 6.1 Step page section order after v0.5

1. Step details (unchanged)
2. Actions (conditional, unchanged)
3. Reassign owner (unchanged)
4. **Sub-steps (NEW)**
5. **Step attachments (NEW)** — files attached to the parent step
6. Emails for this step (unchanged)
7. Audit log (unchanged — picks up new event types automatically)

### 6.2 Sub-steps section

- Add form at the top (label "Add sub-step", inputs `displayName` + optional `ownerRole`).
- Empty state: `<small>No sub-steps yet.</small>`.
- Otherwise a `<table>` with columns `#`, `Name`, `Owner`, `Status`, plus a wide actions cell.
- Each row's actions cell:
  - If step is open: prominent **Done** button (Complete), a `<details>` labeled "More" containing Block/Note/Rename/Reassign/Delete forms, and a `<details>` labeled "Attach" containing the inline upload form (with hidden `subStepId`).
  - If step is Completed/Skipped: only "More" (with just Delete). No "Attach" — late evidence goes on the parent step instead.
- Attachments tied to the sub-step render *inline within the row* as a `<ul>` below the actions cell — operator sees evidence in context.
- Step rows show 📝 (notes exist) and 🚩 + blocker reason indicators next to the name, same convention as the parent Detail page.

### 6.3 Step attachments section

- Upload form with `file` + `caption` inputs. No `subStepId` (this section is parent-step-level).
- List with original filename (link), size (human-readable), content-type, uploaded timestamp, caption, and a `Remove` form per row.

### 6.4 `StepModel` additions

**Inject** `AttachmentService _attachments` alongside existing services.

**New properties:**
```csharp
public IReadOnlyList<WorkflowSubStep> SubSteps { get; private set; } = Array.Empty<WorkflowSubStep>();
private IReadOnlyDictionary<Guid?, List<Attachment>> _attachmentsByOwner = new Dictionary<Guid?, List<Attachment>>();
public IReadOnlyList<Attachment> AttachmentsFor(Guid? subStepId) =>
    _attachmentsByOwner.TryGetValue(subStepId, out var list) ? list : Array.Empty<Attachment>();
```

**Static helper for byte formatting:**
```csharp
public static string FormatBytes(long bytes)
{
    if (bytes < 1000) return $"{bytes} B";
    if (bytes < 1_000_000) return $"{bytes / 1000.0:F1} KB";
    return $"{bytes / 1_000_000.0:F1} MB";
}
```

**`OnGetAsync` additions** (after existing run/step/lender/events/drafts/templates loading):
```csharp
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
```

**New handlers** (all go through the existing `RunSvc(id, stepId, action)` helper from v0.4):
- `OnPostAddSubStepAsync(Guid id, Guid stepId, string displayName, OwnerRole? ownerRole)` — empty form value for `ownerRole` parses as null (inherits).
- `OnPostAdvanceSubStepAsync(Guid id, Guid stepId, Guid subStepId, StepStatus status, string? note, string? blocker)`.
- `OnPostNoteSubStepAsync(Guid id, Guid stepId, Guid subStepId, string note)`.
- `OnPostRenameSubStepAsync(Guid id, Guid stepId, Guid subStepId, string displayName)`.
- `OnPostReassignSubStepAsync(Guid id, Guid stepId, Guid subStepId, OwnerRole owner)`.
- `OnPostDeleteSubStepAsync(Guid id, Guid stepId, Guid subStepId)`.
- `OnPostUploadAttachmentAsync(Guid id, Guid stepId, IFormFile file, string? caption, Guid? subStepId)`.
- `OnPostDeleteAttachmentAsync(Guid id, Guid stepId, Guid attachmentId)`.

### 6.5 Download page — `/Lenders/Attachment?id={attachmentId}`

`AttachmentModel`:
```csharp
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

Companion `.cshtml`:
```html
@page
@model MortgageLaw.EdcTracker.Pages.Lenders.AttachmentModel
@* No view content — OnGetAsync returns File(...) directly. *@
```

`File(stream, contentType, originalFileName)` writes the appropriate `Content-Disposition` header; `FileStreamResult` disposes the stream after the response.

### 6.6 Detail page

No changes. v0.6 polish candidate: aggregate sub-step state (e.g. "step 1 [2/3 sub-steps done]") in the Detail steps table.

---

## 7. Error handling

| Where | Failure | Surface |
|---|---|---|
| `AddSubStepAsync` | Empty name / step not found | `WorkflowException` → `TempData["Error"]` → redirect to Step |
| `RenameSubStepAsync` | Empty new name | Same |
| `AdvanceSubStepAsync` | Invalid transition or empty blocker reason | `WorkflowException` from `WorkflowSubStep.TransitionTo` → same |
| `DeleteSubStepAsync` | Sub-step has attachments | `WorkflowException("Cannot delete sub-step: it has attachments. Remove them first.")` |
| `AdvanceStepAsync` (parent → Completed) | Any open sub-step | NEW guard: `WorkflowException("Complete all sub-steps before completing this step.")` |
| `AttachmentService.UploadAsync` | Empty / oversized file | `WorkflowException` with byte counts |
| `AttachmentService.UploadAsync` | Step not found | `WorkflowException` |
| `AttachmentService.UploadAsync` | `subStepId` not a child of `stepId` | `WorkflowException("Sub-step does not belong to this step.")` |
| `AttachmentService.UploadAsync` | `IOException` during stream copy | `File.Delete` cleanup + `WorkflowException("Failed to save uploaded file.")` |
| `AttachmentService.UploadAsync` | `DbUpdateException` after disk write | `File.Delete` cleanup + rethrow |
| `AttachmentService.OpenForDownloadAsync` | Row missing | `WorkflowException("Attachment not found.")` → `NotFound(message)` from the page |
| `AttachmentService.OpenForDownloadAsync` | File missing from disk | `WorkflowException("Attachment file missing from disk.")` → `NotFound(message)` |
| `AttachmentService.DeleteAsync` | Row missing | `WorkflowException` |
| `AttachmentService.DeleteAsync` | `File.Delete` fails after row removed | Caught & swallowed — orphan file recoverable |
| Anywhere | DB / framework exception | Bubbles to 500, consistent posture |

**Concurrency.** No rowversion / If-Match tokens. Two tabs editing the same sub-step last-write-wins. Two simultaneous uploads on the same step generate distinct attachment IDs and coexist.

**Multipart body size.** Kestrel's default ~30 MB request body limit sits above the 25 MB `MaxBytes`. Files larger than ~30 MB error at the HTTP layer before reaching our service — generic browser error. Acceptable for v0.5.

**Path-traversal safety.** Reconfirmed: stored filename is `{attachmentId:N}{sanitized-ext}`. Extension passes a `^\.[a-z0-9]{0,15}$` regex; falls back to `""` otherwise. All path segments are server-generated Guids. User input touches only `OriginalFileName` (DB-only) and `Caption` (DB-only).

---

## 8. Testing

Suite goes from **47 → ~62 tests**.

### 8.1 New test files

| File | Coverage |
|---|---|
| `tests/EdcTracker.Tests/WorkflowSubStepTests.cs` | Domain invariants + state machine: `Create_rejects_empty_name`, `Create_sets_default_status_NotStarted`, `Create_sets_CreatedUtc`, `Rename_rejects_empty`, `TransitionTo_rejects_invalid_transition`, `TransitionTo_to_Blocked_requires_reason`, `TransitionTo_to_InProgress_first_time_stamps_StartedUtc`, `TransitionTo_to_Completed_stamps_CompletedUtc`, `TransitionTo_leaving_Blocked_clears_BlockerReason`, `AppendNote_silently_ignores_empty`, `AppendNote_appends_separator_between_entries`. ~10 tests. |
| `tests/EdcTracker.Tests/AttachmentTests.cs` | `Create_rejects_empty_originalFileName`, `Create_rejects_empty_storedFileName`, `Create_rejects_caption_longer_than_500`, `Create_trims_caption`, `EditCaption_allows_null`. ~5 tests. |
| `tests/EdcTracker.Tests/AttachmentServiceTests.cs` | Integration vs. real SQLite + temp-folder root: `Upload_creates_row_and_file_on_disk`, `Upload_rejects_oversized_file`, `Upload_rejects_empty_file`, `Upload_rejects_subStep_not_belonging_to_step`, `Upload_to_subStep_links_correctly`, `Upload_writes_AttachmentUploaded_audit_event_on_parent_step`, `OpenForDownload_returns_stream_and_metadata`, `OpenForDownload_throws_when_file_missing_from_disk`, `Delete_removes_row_and_file`, `Delete_succeeds_when_disk_file_already_missing`, `Delete_writes_AttachmentDeleted_audit_event`. ~11 tests. |
| `tests/EdcTracker.Tests/SubStepBlocksParentTests.cs` *(or augment `HappyPathTests`)* | `Cannot_complete_parent_step_while_open_sub_step_exists`, `Can_complete_parent_step_when_all_sub_steps_Completed_or_Skipped`. ~2 tests. |

Total new tests: ~28. Counting against original 47 base and accounting for the fact that some new entities also need EF-mapping coverage that lands organically through service integration tests, suite ends around **62**.

### 8.2 Test infrastructure

- `AttachmentServiceTests` use a per-test temp root: `Path.Combine(Path.GetTempPath(), $"edc-att-{Guid.NewGuid():N}")`. `Directory.CreateDirectory` at setup; `try { Directory.Delete(path, recursive: true); } catch { }` at teardown.
- Test `IFormFile`: use `Microsoft.AspNetCore.Http.FormFile` (concrete framework type, backed by `MemoryStream`). No mocking library needed.
- `Options.Create(new AttachmentStorageOptions { RootPath = tempPath, MaxBytes = 1024 * 1024 })` for tight max-size tests without writing large files.

### 8.3 Coverage matrix vs. requirements

| Requirement | Covered by |
|---|---|
| Sub-step name required | `WorkflowSubStepTests.Create_rejects_empty_name` |
| Sub-step status state machine | `WorkflowSubStepTests.TransitionTo_*` |
| Sub-step blocker reason required | `WorkflowSubStepTests.TransitionTo_to_Blocked_requires_reason` |
| Parent completion blocked by open sub-step | `SubStepBlocksParentTests.Cannot_complete_*` |
| Attachment attaches to step or sub-step | `AttachmentServiceTests.Upload_to_subStep_links_correctly` + step-only path |
| Attachment size cap enforced | `AttachmentServiceTests.Upload_rejects_oversized_file` |
| Attachment file actually written to disk | `AttachmentServiceTests.Upload_creates_row_and_file_on_disk` |
| Attachment download streams from disk | `AttachmentServiceTests.OpenForDownload_*` |
| Attachment deletion removes file | `AttachmentServiceTests.Delete_removes_row_and_file` |
| Audit events for both features | `AttachmentServiceTests.*_audit_event_*` + parent-step assertion in `SubStepBlocksParentTests` |
| Sub-step delete blocked when attachments exist | `AttachmentServiceTests` (or `WorkflowSubStepTests` if check lives at service level — confirm during implementation) |
| Path-traversal safety | Implicit: all tests assert files land at expected Guid-named paths; if traversal worked, cleanup wouldn't find them |

### 8.4 No page-level smoke test in v0.5

Same posture as v0.4. The new Step page handlers are thin wrappers over already-tested services. If runtime issues surface in the multipart upload or the download Content-Disposition header, a `WebApplicationFactory` smoke test goes in v0.6 — v0.2's `EmailDraftPageTests` is the pattern.

### 8.5 Implementer manual smoke (T-last)

After all tests are green, run the app once and walk through:
1. Open a lender → click step 1 (or any open step).
2. Add a sub-step ("Submit marketplace request").
3. Mark it Done.
4. Add another sub-step, leave open. Try to Mark complete on the parent step — expect `"Complete all sub-steps before completing this step."` banner.
5. Mark the second sub-step Done. Try parent again — succeeds.
6. Upload a screenshot to the parent step.
7. Upload another screenshot to a sub-step.
8. Click both download links — verify each returns the right file with the original name.
9. Delete one attachment — verify the row is gone, file is gone from disk.
10. Try to delete a sub-step that has an attachment — expect the `"Cannot delete sub-step: it has attachments."` error.

---

## 9. Out-of-scope: explicit deferrals

| Deferred | Reason |
|---|---|
| Templated/seeded sub-steps per the 14 main step keys | YAGNI v0.5; ad-hoc creation works fine. v0.6+ if a pattern emerges. |
| Auto-advance parent when sub-steps close | Operator explicitly chose strict-block-and-manual-complete. |
| Sub-step events as separate event log | Folded into parent step's events for v0.5; one timeline per step. |
| Image preview / thumbnails | Out of scope. Browsers preview what they can via `Content-Disposition: inline`. |
| Magic-number / MIME sniffing | Trust `IFormFile.ContentType` for v0.5. v0.6+ if accuracy matters. |
| Virus scanning | Single-user local-only deployment; out of scope. |
| Cloud blob storage (Azure / S3) | Local filesystem is the v1.1 path; cloud is a later concern. |
| Detail page aggregating sub-step state | v0.6 polish. |
| Re-linking attachments on sub-step delete | Blocked instead — simpler. |
| Page-level `WebApplicationFactory` smoke tests | Service tests cover the load-bearing paths. |
| Auth / role-gated actions | No auth in v0.1-spine. |
| Kestrel `MaxRequestBodySize` tuning | v0.6 polish; current behavior errors at the HTTP layer for >30 MB, which is acceptable. |
| Re-upload / overwrite an attachment | Delete + upload is the workflow. |
| Drag-and-drop reordering of sub-steps | YAGNI; sequence on add is good enough. |
| Bulk operations (multi-select sub-steps, multi-file upload in one form) | YAGNI v0.5. |
| Edit caption after upload | `EditCaption` exists on the entity but not surfaced in UI for v0.5. |

---

## 10. Migration / deployment notes

- Zero new NuGet dependencies. `Microsoft.AspNetCore.Http`, `Microsoft.Extensions.Options`, `System.IO`, `System.Text.RegularExpressions` are all already referenced.
- One new EF migration: `AddSubStepsAndAttachments` — creates both tables in a single `Up()`. Applies on startup via the existing `Database.MigrateAsync()` call.
- New `appsettings.json` section `Attachments` with `RootPath` (default `./data/artifacts`) and `MaxBytes` (default 26 214 400).
- `data/artifacts/` directory is created lazily by the service on first upload. Existing `.gitignore` already excludes `data/` so artifacts stay out of source control automatically.
- DI graph adds: `AttachmentStorageOptions` (via `Configure<>`), `AttachmentService` (scoped). `WorkflowService` constructor signature unchanged; only its public method surface grows.
- Tag at end: `v0.5-substeps-and-attachments`.

---

## 11. Self-review

- **Placeholder scan:** zero TBD / TODO. Every code-block sketch shows literal signatures; storage flow has exact path templates.
- **Internal consistency:** `Attachment.Create(id, ...)` accepts an explicit Id in §4.1 and is consumed that way in §5.3 step 11. Sub-step audit events listed in §3.4 match the writes described in §5.1's per-method behavior. Parent-completion guard described identically in §2 data-flow, §5.1 service code, and §7 error table. UI sections in §6 reference `_attachmentsByOwner` keyed by `Guid?` matching the entity's nullable `WorkflowSubStepId`.
- **Scope:** larger than v0.4 (single page) but smaller than v0.3 (which had 9 tasks). ~9 implementation tasks expected. Clean two-feature boundary (sub-steps + attachments) shipped together because they share the Step page surface and the user explicitly requested combined.
- **Ambiguity:** the only ambiguity worth calling out is the order of audit-event write vs. SaveChanges inside `AddSystemEventAsync` — that method does its own `SaveChanges` (existing v0.3 behavior), so calling it inside `UploadAsync` mid-transaction is implicit two-step persistence. The cleanup paths in §5.3 step 13 explicitly handle the case where the audit-event save succeeds but a subsequent save fails. Acceptable.
