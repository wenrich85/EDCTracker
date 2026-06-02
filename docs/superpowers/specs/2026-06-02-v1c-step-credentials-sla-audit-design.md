# v1.0c — Step + Credentials Restyle + SLA + Audit Timeline — Design

**Status:** drafted 2026-06-02
**Builds on:** `v1.0b-detail-create-restyle` (commit `8cdde09`) plus the EmailDraft hotfix at `548f2be`. The handoff design system, theme toggle, shared partials, and `CardModelProjection` are all in place. v0.7 sub-step templates remain shelved.
**Design handoff:** `C:\Users\Wendell.Richards\Downloads\edc integration\design_handoff_edc_tracker\views.jsx` lines 247-353 (`StepDrawer`) and lines 463-562 (`CredentialsPanel`); `model.js` lines 83-167 (SLA + audit timeline).

---

## 1. Goal and scope

Close the last visual-inconsistency gap (Step + Credentials pages) and add the three mock-only behaviors that the user flagged as "implement if better":
1. **SLA-based due dates** and **`IsOverdue`** flag on active workflow steps.
2. **`AuditEventType` enum** to replace the freeform `WorkflowStepEvent.EventType` string column, with a data migration that fixes the existing `"ProbeRun"` rows to `"TokenProbe"`.
3. **Humanized audit timeline** rendered on the Step page (replaces the current raw `EventType / PayloadJson` `<ul>`).

**In scope.**

- **Step page restyle** (`Pages/Lenders/Step.cshtml`). Keep every existing handler (Advance / Note / Reassign / GenerateEmail / AddSubStep / AdvanceSubStep / NoteSubStep / RenameSubStep / ReassignSubStep / DeleteSubStep / UploadAttachment / DeleteAttachment). The mock's StepDrawer is leaner than what we ship; we keep our richer functionality and use the modal/sheet styling pattern. Sections in order: sheet-head (eyebrow + serif title + close-X link to Detail), status row (status pill + owner badge + due chip + phase badge), primary action buttons (Complete / Block / Note / Email / Reassign), blocker callout (if blocked), sub-steps card, notes section, attachments section, emails-for-this-step section, reassign-owner panel, humanized audit timeline.
- **Credentials page restyle** (`Pages/Lenders/Credentials.cshtml`). UAT / Production toggle that drives `?env=` query string (consistent with Detail's pattern). Client ID / Client Secret (password with reveal eye button) / Instance ID inputs styled with `.input.mono`. Probe result chip showing idle/running/ok/fail. Recent probes history list using `.probe-hist`. Sticky footer with "Encrypted at rest" note + Close + Test token.
- **SLA derivations** added to `Services/CardModelProjection.cs`:
  - `DueDateForStep(WorkflowStep step, DateTime now)` returns `DateTime?` (null for NotStarted/terminal/no-StartedUtc). SLA: `Waiting` → +10d, `Blocked` → +6d, else (InProgress) → +5d, all from `step.StartedUtc`.
  - `IsOverdue(WorkflowStep step, DateTime now)` returns `bool` (true only when active and due in the past).
  - `BuildCardModel` populates `Due` + `IsOverdue` on the returned `CardModel` (current step's values).
- **`AuditEventType` enum** (`Models/Enums.cs`): `StatusChanged = 1, OwnerChanged = 2, NoteAdded = 3, TokenProbe = 4`.
- **`WorkflowStepEvent.EventType`** column type changes from `string` to `AuditEventType` (EF stores enum-as-string).
- **Migration** `AddAuditEventType`:
  - `UPDATE WorkflowStepEvents SET EventType = 'TokenProbe' WHERE EventType = 'ProbeRun';` runs first.
  - No column-type change at the SQL level (still TEXT).
- **`AuditTimelineItem`** record and `CardModelProjection.AuditTimeline(WorkflowStep)` static function (port of `model.js auditTimeline`). Emits chronological items synthesized from `StartedUtc` + each humanized event + `CompletedUtc` + (if blocked) a blocker callout item. De-duplicates and sorts by `When`.
- **Kanban + Detail consumption of `Due` / `IsOverdue`:**
  - `_KanbanCard.cshtml`: replace the always-"Unscheduled" calendar chip with the formatted due date (with `.overdue` class when applicable). The "Overdue" flag chip already has rendering logic — it only needed `IsOverdue` to be non-false.
  - `IndexModel.OverdueCount` populated from `Cards.Count(c => c.IsOverdue && !c.IsBlocked)`.
  - Detail page's steps table populates the Due column per row using `CardModelProjection.DueDateForStep` instead of always "—".
- **9 new icons** added to `_Icon.cshtml`: `play`, `eye`, `refresh`, `lock`, `paperclip`, `download`, `file`, `send`, `edit`.

**Out of scope (explicit deferrals).**

- Drag-drop / SignalR / `cardLand` animation — still deferred indefinitely.
- `Run.ParentRunId` linking and the "Promoted from UAT" hint — still deferred (no promote-to-prod chain implemented).
- Sub-step events in the audit timeline — sub-steps emit their own events internally (v0.5 emission), but the Step page's timeline shows only main-step events. Sub-step state changes are already visible in the sub-step card; cross-referencing them in the timeline adds noise without value.
- Step page "Reassign" + "Email" header buttons opening modals (mock has them in the action bar). Our existing forms in dedicated sections work; the buttons in the action row just scroll/anchor to those sections.
- Tweaks panel / accent-hue picker — still deferred.
- Sub-step templates (v0.7) — shelved.
- `Lender.Notes` surfacing.

---

## 2. Architecture

**Files modified (15):**
- `MortgageLaw.EdcTracker/Models/Enums.cs` — add `AuditEventType` enum (12 values).
- `MortgageLaw.EdcTracker/Models/WorkflowStepEvent.cs` — change `EventType` from `string` to `AuditEventType`; update factory signature.
- `MortgageLaw.EdcTracker/Models/WorkflowStep.cs` — update internal event emission calls (`TransitionTo`, `AppendNote`, `Reassign`, `AppendSystemEvent`) to pass enum values.
- `MortgageLaw.EdcTracker/Models/OnboardingRun.cs:60-62` — `AppendStepSystemEvent` signature changes to take `AuditEventType`.
- `MortgageLaw.EdcTracker/Services/WorkflowService.cs` — `AddSystemEventAsync` signature update + 6 sub-step call sites use enum constants.
- `MortgageLaw.EdcTracker/Services/EncompassProbeService.cs:93` — pass `AuditEventType.TokenProbe`.
- `MortgageLaw.EdcTracker/Services/AttachmentService.cs` — 2 call sites use `AuditEventType.AttachmentUploaded` / `AttachmentDeleted`.
- `MortgageLaw.EdcTracker/Services/CardModelProjection.cs` — add `DueDateForStep`, `IsOverdue`, `AuditTimelineItem`, `AuditTimeline`; update `BuildCardModel`.
- `MortgageLaw.EdcTracker/Pages/Lenders/Credentials.cshtml.cs:90` — change query predicate to `e.EventType == AuditEventType.TokenProbe`.
- `MortgageLaw.EdcTracker/Pages/Lenders/Credentials.cshtml` — full rewrite.
- `MortgageLaw.EdcTracker/Pages/Lenders/Step.cshtml` — full rewrite.
- `MortgageLaw.EdcTracker/Pages/Lenders/Step.cshtml.cs` — add `DueDate` + `IsOverdue` properties computed in `OnGetAsync`.
- `MortgageLaw.EdcTracker/Pages/Index.cshtml.cs` — populate `OverdueCount`.
- `MortgageLaw.EdcTracker/Pages/Shared/Components/_KanbanCard.cshtml` — render real due date + overdue treatment.
- `MortgageLaw.EdcTracker/Pages/Shared/Components/_Icon.cshtml` — 9 new icon cases.
- `MortgageLaw.EdcTracker/Pages/Lenders/Detail.cshtml` — populate Due column per step row.

**Tests modified (2):**
- `tests/EdcTracker.Tests/EncompassProbeServiceTests.cs` — replace 4 string literals (`"ProbeRun"`) with `AuditEventType.TokenProbe`.
- `tests/EdcTracker.Tests/AttachmentServiceTests.cs` — replace 2 string literals with enum constants.

**Files created (3):**
- `MortgageLaw.EdcTracker/Migrations/<ts>_AddAuditEventType.cs` + `.Designer.cs`
- `tests/EdcTracker.Tests/CardModelProjectionSlaTests.cs` (~6 tests)
- `tests/EdcTracker.Tests/AuditTimelineTests.cs` (~7 tests)

**Files unchanged:** every other Razor Page (Index has minor PageModel tweak only, Detail has minor view tweak only), every other service, every other entity, every other test. **No new NuGet, no DI changes.**

**Test count:** 93 → **~106** (93 baseline + ~13 new). Existing tests stay green; the `WorkflowStep` invariant tests already exercise event emission and will validate the enum refactor automatically.

---

## 3. SLA derivation logic

```csharp
// Inside CardModelProjection

private static readonly HashSet<StepStatus> Active = new()
{
    StepStatus.InProgress, StepStatus.Waiting, StepStatus.Blocked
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
        _ => 5,  // InProgress
    };
    return step.StartedUtc.Value.AddDays(days);
}

public static bool IsOverdue(WorkflowStep step, DateTime now)
{
    var due = DueDateForStep(step, now);
    return due is not null && Active.Contains(step.Status) && due.Value < now;
}
```

`now` is a parameter for testability. All call sites pass `DateTime.UtcNow`.

`BuildCardModel` updates:

```csharp
var now = DateTime.UtcNow;
var due = CardModelProjection.DueDateForStep(current, now);
var isOverdue = CardModelProjection.IsOverdue(current, now);
// ...rest of CardModel construction with Due = due, IsOverdue = isOverdue
```

Optionally accept `now` as a parameter overload for testability. The internal helper signature: `BuildCardModel(LenderClient lender, IReadOnlyList<OnboardingRun> runs, DateTime now)`. The existing callers (`IndexModel`) get a convenience overload that passes `DateTime.UtcNow`.

---

## 4. `AuditEventType` enum

The current codebase emits **12 distinct event-type strings** (verified by `Grep` over `AddSystemEventAsync\(` and `EventType ==`): the 4 mock-defined ones plus 6 sub-step events (v0.5) and 2 attachment events (v0.5). Switching to an enum requires covering all 12 — otherwise the refactor breaks sub-step and attachment audit emission.

```csharp
public enum AuditEventType
{
    // Mock-defined types — humanized in the audit timeline
    StatusChanged = 1,
    OwnerChanged = 2,
    NoteAdded = 3,
    TokenProbe = 4,

    // System-emitted types — fall through to a generic timeline render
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

Values 1-21 are arbitrary (we don't expose them; EF stores names via the enum-as-string convention). The enum lives in `Models/Enums.cs` alongside the existing six. Future event types are added by extending the enum.

`WorkflowStepEvent.EventType` becomes:

```csharp
public AuditEventType EventType { get; private set; }
```

Factory signature:

```csharp
internal static WorkflowStepEvent Create(Guid stepId, ActorType actor, AuditEventType eventType, string payloadJson)
```

Updated call sites (12 total — verified via `Grep`):
- `WorkflowStep.TransitionTo` → `AuditEventType.StatusChanged`
- `WorkflowStep.AppendNote` → `AuditEventType.NoteAdded`
- `WorkflowStep.Reassign` → `AuditEventType.OwnerChanged`
- `WorkflowStep.AppendSystemEvent(string, ...)` → `AppendSystemEvent(AuditEventType, ...)` (signature change)
- `OnboardingRun.AppendStepSystemEvent(string, ...)` → cascades the same signature
- `WorkflowService.AddSystemEventAsync(Guid, string, string)` → `AddSystemEventAsync(Guid, AuditEventType, string)` (signature change)
- Six `WorkflowService` sub-step methods that emit events: `AddSubStepAsync` → `SubStepAdded`, `RenameSubStepAsync` → `SubStepRenamed`, `ReassignSubStepAsync` → `SubStepOwnerChanged`, `AdvanceSubStepAsync` → `SubStepStatusChanged`, `AppendSubStepNoteAsync` → `SubStepNoteAdded`, `DeleteSubStepAsync` → `SubStepDeleted`
- `AttachmentService.UploadAsync` → `AttachmentUploaded`
- `AttachmentService.DeleteAsync` → `AttachmentDeleted`
- `EncompassProbeService.RunTokenProbeAsync` → `TokenProbe` (was `"ProbeRun"`)
- `Credentials.cshtml.cs:90` query predicate → `e.EventType == AuditEventType.TokenProbe`

**Tests that reference event-type strings (must update to enum constants):**
- `tests/EdcTracker.Tests/EncompassProbeServiceTests.cs` — 4 occurrences of `"ProbeRun"`. Update to `AuditEventType.TokenProbe`.
- `tests/EdcTracker.Tests/AttachmentServiceTests.cs` — 2 occurrences of `"AttachmentUploaded"`/`"AttachmentDeleted"`. Update to enum constants.

No other test files reference event-type strings (verified via `Grep`).

---

## 5. Migration `AddAuditEventType`

EF Core 9 generates a migration when the model changes. Since the column is already TEXT (enum-as-string) and the only schema-level change is type-level metadata, EF may generate an empty `Up()` or just the migration file with no SQL. Either way, we add a custom SQL block:

```csharp
public partial class AddAuditEventType : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Fix existing "ProbeRun" rows so the new enum can deserialize them.
        migrationBuilder.Sql("UPDATE WorkflowStepEvents SET EventType = 'TokenProbe' WHERE EventType = 'ProbeRun';");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("UPDATE WorkflowStepEvents SET EventType = 'ProbeRun' WHERE EventType = 'TokenProbe';");
    }
}
```

The migration is idempotent — if EF's auto-detection ALSO generates schema changes (it shouldn't, since the column type doesn't change at the SQL level), keep them; otherwise the SQL block is the only content.

**Manual step:** after generating the migration via `dotnet tool run dotnet-ef migrations add AddAuditEventType --project MortgageLaw.EdcTracker`, open the generated `<ts>_AddAuditEventType.cs` and **add the `UPDATE` SQL block** to `Up()` and the inverse to `Down()`. Do NOT rely on EF to generate the data fix.

---

## 6. Audit timeline humanizer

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

    if (step.Status == StepStatus.Blocked && step.BlockerReason is not null)
    {
        var when = step.Events.FirstOrDefault()?.OccurredUtc ?? step.StartedUtc;
        if (when is not null)
            items.Add(new AuditTimelineItem("alert", step.BlockerReason, "A team member", when.Value, true));
    }

    // dedupe by (text, when) + sort chronologically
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
        AuditEventType.NoteAdded => new AuditTimelineItem("note", "Note added", actor, ev.OccurredUtc, false),
        AuditEventType.TokenProbe => HumanizeTokenProbe(ev),
        _ => new AuditTimelineItem("circle", ev.EventType.ToString(), actor, ev.OccurredUtc, false),
    };
}

private static AuditTimelineItem HumanizeTokenProbe(WorkflowStepEvent ev)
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
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        if (doc.RootElement.TryGetProperty(field, out var v))
            return v.ValueKind switch
            {
                System.Text.Json.JsonValueKind.True => "true",
                System.Text.Json.JsonValueKind.False => "false",
                System.Text.Json.JsonValueKind.Null => null,
                _ => v.ToString(),
            };
    }
    catch { /* malformed JSON → return null */ }
    return null;
}
```

`AuditTimelineItem.Icon` values map to existing entries in `_Icon.cshtml`. The Step page render block keys tone CSS from icon (matching `views.jsx` `AuditTimeline`):
- `check` → `tone-success`
- `alert` → `tone-danger`
- `progress`, `play` → `tone-info`
- everything else → no tone class

---

## 7. Step page rewrite — structure

```html
<!-- Top -->
<div class="detail-wrap" style="max-width: 820px;">
  <p>← Back to lender</p>
  @if (TempData["Error"] is string err) { <div class="card" style="color:var(--danger-fg);...">@err</div> }

  <div class="modal wide" style="position:static; box-shadow:var(--shadow-md); margin:0;">
    <!-- Sheet head: eyebrow + serif title + close X -->
    <div class="sheet-head">
      <div style="flex:1;">
        <div class="eyebrow" style="display:flex; gap:8px; align-items:center;">
          <span class="mono">@Lender.Name</span>
          <partial _PhaseBadge model="Run.EnvironmentType" />
          <span>Step @Step.SequenceNumber of @Run.Steps.Count</span>
        </div>
        <div class="sh-title">@Step.DisplayName</div>
        <div class="sh-sub mono">Template: @Step.TemplateStepKey</div>
      </div>
      <a class="btn btn--icon" href="/Lenders/Detail?id=@Lender.Id"><Icon "x"/></a>
    </div>

    <!-- Sheet body -->
    <div class="sheet-body">
      <!-- Status row -->
      <div style="display:flex; gap:10px; flex-wrap:wrap; margin-bottom:18px;">
        <partial _StatusPill model="StepStatusPill(Step.Status)" />
        <partial _OwnerBadge model="Step.OwnerRole" />
        @if (Model.DueDate is not null)
        {
          <span class="pill tone-@(Model.IsOverdue ? "warning" : "neutral")">
            <Icon "calendar"/> @(Model.IsOverdue ? "Overdue — due " : "Due ") @Model.DueDate.Value.ToString("MMM d")
          </span>
        }
      </div>

      <!-- Action buttons row -->
      @if (Step.Status is not Completed and not Skipped)
      {
        <div style="display:flex; gap:8px; flex-wrap:wrap; margin-bottom:20px;">
          Complete form (POST)
          Block trigger (toggle reveals blocker form below)
          Note trigger
          Email trigger (anchor to #generate-email)
          Reassign trigger (anchor to #reassign-owner)
        </div>
      }

      <!-- Blocker callout -->
      @if (Step.Status == Blocked && Step.BlockerReason is not null) { <div class="blocker-callout">...</div> }

      <!-- Sub-steps -->
      <Section "Sub-steps" aside="@(SubSteps.Count) total">
        <div class="card" style="overflow:hidden;">
          @foreach (sub) { restyled .substep row with check button + name + owner + status + collapsed .details for advanced }
        </div>
        <form to add sub-step... compact inline form>
      </Section>

      <!-- Notes -->
      <Section "Notes">
        @if (!empty) <pre style="..." /> existing notes
        <form to add note: textarea + button>
      </Section>

      <!-- Attachments -->
      <Section "Attachments" aside="@(allAttachments.Count) files">
        @foreach (attachment) { .attach row with file icon + name + meta + download/delete }
        <form upload>
      </Section>

      <!-- Emails for this step -->
      <Section "Emails for this step" aside="@Drafts.Count">
        @foreach (draft) { .draft-row link to EmailDraft page }
        <form #generate-email: template dropdown + button>
      </Section>

      <!-- Reassign -->
      <Section "Reassign owner" id="reassign-owner">
        <form select + button>
      </Section>

      <!-- Audit timeline -->
      <Section "Audit log">
        @if (timeline.Count == 0) <muted "No activity recorded yet.">
        else
          <div class="timeline">
            @foreach (item in timeline)
              <div class="tl-item">
                <span class="tl-dot @TimelineTone(item.Icon)"><Icon item.Icon size=10 /></span>
                <div class="tl-text @(item.IsBlocker ? "blocker" : "")">@item.Text</div>
                <div class="tl-meta">@item.Actor · @item.When.ToString("MMM d, yyyy h:mm tt") UTC</div>
              </div>
          </div>
      </Section>
    </div>
  </div>
</div>
```

Where `Section(title, aside?)` is built from the existing `_SectionLabel` partial wrapping a content div.

The page's `StepModel` gets two new computed properties for the view's convenience:
```csharp
public DateTime? DueDate { get; private set; }
public bool IsOverdue { get; private set; }
```
Both computed in `OnGetAsync` after `Step` loads:
```csharp
var now = DateTime.UtcNow;
DueDate = CardModelProjection.DueDateForStep(Step, now);
IsOverdue = CardModelProjection.IsOverdue(Step, now);
```

### Sub-step row restyle detail

Each `.substep` row keeps a "More" `<details>` panel for the rich advanced ops (rename, reassign-sub, note-sub, block-sub, delete-sub, attach-sub). The visible row contains: status check button (POST form, restyled `.substep-check`), display name with strike-through when done (`.substep-name.done`), owner badge, status pill, and (newest) a kebab `<details>` for the advanced panel. Attachment rows for the sub-step nest below the substep row when present.

---

## 8. Credentials page rewrite — structure

```html
<div class="detail-wrap" style="max-width: 820px;">
  <p>← Back to lender</p>
  @if (TempData["Error"] is string err) { ... } @if (TempData["Info"] is string info) { ... }

  <div class="modal wide" style="position:static; box-shadow:var(--shadow-md); margin:0;">
    <div class="sheet-head">
      <div style="flex:1;">
        <div class="eyebrow">Credentials · @Lender.Name</div>
        <div class="sh-title">Encompass token probe</div>
        <div class="sh-sub">Secrets are stored encrypted at rest. Probing acquires an OAuth token without persisting it.</div>
      </div>
      <a class="btn btn--icon" href="/Lenders/Detail?id=@Lender.Id"><Icon "x"/></a>
    </div>

    <div class="sheet-body">
      <!-- UAT/Production toggle (changes URL) -->
      <form method="get" class="run-toggle" style="margin-bottom:18px;">
        <input type="hidden" name="id" value="@Lender.Id" />
        <button type="submit" name="env" value="UAT" aria-pressed="@(Env == UAT)"><Icon "shield"/> UAT</button>
        <button type="submit" name="env" value="Production" aria-pressed="@(Env == Production)"><Icon "lock"/> Production</button>
      </form>

      <form method="post" asp-page-handler="Save" asp-route-id=Lender.Id asp-route-env=Env>
        <div style="margin-bottom:14px;">
          <label class="field-label">Client ID</label>
          <input asp-for="ClientId" class="input mono" autocomplete="off" required
                 placeholder="@(Current is null ? "" : "(re-enter to change)")" />
        </div>
        <div style="margin-bottom:14px;">
          <label class="field-label">Client Secret</label>
          <div style="display:flex; gap:8px;">
            <input asp-for="ClientSecret" class="input mono" type="password" autocomplete="off" required
                   placeholder="@(Current is null ? "" : "(re-enter to change)")" id="ClientSecret" />
            <button type="button" class="btn btn--icon" id="toggle-secret" title="Reveal"><Icon "eye"/></button>
          </div>
        </div>
        <div style="margin-bottom:18px;">
          <label class="field-label">Instance ID</label>
          <input asp-for="InstanceId" class="input mono" required />
        </div>
        <div style="display:flex; gap:8px; margin-bottom:18px;">
          <button type="submit" class="btn"><Icon "check"/> Save credentials</button>
        </div>
      </form>

      <!-- Probe result chip (shows current persisted state) -->
      @if (Current is not null)
      {
        @{ var probeClass = Current.LastProbeSuccess == true ? "ok" : Current.LastProbeSuccess == false ? "fail" : "idle"; }
        <div class="probe-result @probeClass" style="margin-bottom:18px;">
          <Icon for the state, with .probe-icon class />
          <div>
            <div style="font-weight:600;">@probeTitle</div>
            <div style="font-size:11.5px; opacity:0.85;">@probeSub</div>
          </div>
        </div>

        <!-- Recent probes history -->
        <partial _SectionLabel model='(Title: "Recent probes", Aside: (string?)null)' />
        @if (RecentProbes.Count == 0) <muted "No probe history.">
        else
          foreach (e) { .probe-hist row: .pip ok/fail, "Token acquired"/"Failed — {err}", .when relative date }
      }
    </div>

    <div class="sheet-foot">
      <span class="muted" style="font-size:11.5px; display:flex; align-items:center; gap:6px;">
        <Icon "lock"/> Encrypted at rest
      </span>
      <span class="spacer"></span>
      <a class="btn" href="/Lenders/Detail?id=@Lender.Id">Close</a>
      @if (Current is not null)
      {
        <form method="post" asp-page-handler="Probe" asp-route-id=Lender.Id asp-route-env=Env>
          <button type="submit" class="btn btn--primary"><Icon "refresh"/> Test token</button>
        </form>
      }
    </div>
  </div>
</div>

@section Scripts {
  <script>
    document.getElementById('toggle-secret')?.addEventListener('click', function() {
      var inp = document.getElementById('ClientSecret');
      if (!inp) return;
      inp.type = inp.type === 'password' ? 'text' : 'password';
    });
  </script>
}
```

The recent-probes query (`Credentials.cshtml.cs:84-93`) updates its filter to `e.EventType == AuditEventType.TokenProbe`. The display also humanizes the payload's `success` field (green pip for true, red for false). The "Test token" button submits the existing `OnPostProbeAsync` handler.

---

## 9. Kanban + Detail consumption of SLA

### Kanban card (`_KanbanCard.cshtml`)
Replace the always-"Unscheduled" calendar chip block with:

```html
<span class="kcard-due @(Model.IsOverdue ? "overdue" : "")">
  <partial name="Components/_Icon" model="@("calendar")" />
  @if (Model.Due is not null) { @Model.Due.Value.ToString("MMM d") }
  else { <span>Unscheduled</span> }
</span>
```

The `.kcard-due.overdue` styling already exists in `styles.css`. The "Overdue" flag pill in the card's flags row already renders when `Model.IsOverdue && !Model.IsBlocked` — that conditional was always there from v1.0a; it just never fired because `IsOverdue` was hardcoded `false`.

### Detail steps table (`Detail.cshtml`)
Replace `<td class="step-due">—</td>` with:

```html
<td class="step-due @(stepOverdue ? "overdue" : "")">@(stepDue?.ToString("MMM d") ?? "—")</td>
```

Where `stepDue` and `stepOverdue` are computed in the foreach via `CardModelProjection.DueDateForStep(s, DateTime.UtcNow)` and `.IsOverdue(s, DateTime.UtcNow)`.

### IndexModel `OverdueCount`
`OverdueCount = Cards.Count(c => c.IsOverdue && !c.IsBlocked);` — replaces the current `OverdueCount = 0;` line.

---

## 10. New icon cases for `_Icon.cshtml`

| Name | Stroke SVG | Width × Height |
|---|---|---|
| `play` | `<polygon points="6 4 20 12 6 20 6 4"/>` | 12 |
| `eye` | `<path d="M1 12s4-7 11-7 11 7 11 7-4 7-11 7-11-7-11-7z"/><circle cx="12" cy="12" r="3"/>` | 14 |
| `refresh` | `<polyline points="23 4 23 10 17 10"/><polyline points="1 20 1 14 7 14"/><path d="M3.51 9a9 9 0 0 1 14.85-3.36L23 10M1 14l4.64 4.36A9 9 0 0 0 20.49 15"/>` | 14 |
| `lock` | `<rect x="3" y="11" width="18" height="11" rx="2"/><path d="M7 11V7a5 5 0 0 1 10 0v4"/>` | 14 |
| `paperclip` | `<path d="M21.44 11.05l-9.19 9.19a6 6 0 0 1-8.49-8.49l9.19-9.19a4 4 0 0 1 5.66 5.66l-9.2 9.19a2 2 0 0 1-2.83-2.83l8.49-8.48"/>` | 14 |
| `download` | `<path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4"/><polyline points="7 10 12 15 17 10"/><line x1="12" y1="15" x2="12" y2="3"/>` | 14 |
| `file` | `<path d="M13 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V9z"/><polyline points="13 2 13 9 20 9"/>` | 16 |
| `send` | `<line x1="22" y1="2" x2="11" y2="13"/><polygon points="22 2 15 22 11 13 2 9 22 2"/>` | 14 |
| `edit` | `<path d="M11 4H4a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h14a2 2 0 0 0 2-2v-7"/><path d="M18.5 2.5a2.121 2.121 0 0 1 3 3L12 15l-4 1 1-4 9.5-9.5z"/>` | 14 |

(Note: `note` and `edit` happen to use the same paths. Keep both — `note` is the small badge in steps table; `edit` for buttons.)

All cases follow the same Lucide stroke style as existing icons.

---

## 11. Tests

**`CardModelProjectionSlaTests.cs` (~6 tests):**
- `DueDate_null_for_NotStarted` (synthesize via `MakeRun()` without `Start()`)
- `DueDate_null_for_Completed`
- `DueDate_5_days_from_StartedUtc_for_InProgress`
- `DueDate_10_days_from_StartedUtc_for_Waiting`
- `DueDate_6_days_from_StartedUtc_for_Blocked`
- `IsOverdue_true_when_due_in_past_and_active`
- `IsOverdue_false_when_Completed`

**`AuditTimelineTests.cs` (~7 tests):**
- `Empty_step_returns_empty_list`
- `Started_step_emits_Step_started_item`
- `StatusChanged_event_humanized_with_from_to`
- `OwnerChanged_event_humanized_with_to`
- `NoteAdded_event_humanized`
- `TokenProbe_success_humanized`
- `TokenProbe_failure_humanized`
- `Blocked_with_reason_appends_blocker_item`
- `Items_sorted_chronologically_and_deduped`

(That's 9; adjust as needed for redundancy.)

`MakeRun` helper from existing `CardModelProjectionTests.cs` is reused (might require visibility tweak — extract to a shared `TestRunFactory` static if both test files need it). The simpler path: duplicate the helper in the new test files. Plan picks the simpler path; revisit if duplication exceeds 3 files.

---

## 12. Error handling

No new error paths beyond existing patterns:
- `JsonDocument.Parse` failures in `ReadPayloadField` swallow exceptions and return null (malformed legacy payload → graceful degradation).
- Migration's `UPDATE ... WHERE EventType = 'ProbeRun'` is idempotent (zero rows affected if no legacy data) and safe to re-run.

`TempData["Error"]` continues to flow through existing handlers.

---

## 13. Migration / deployment notes

- **One new EF migration** (`AddAuditEventType`) with manual SQL block insertion. Generate via `dotnet tool run dotnet-ef migrations add AddAuditEventType --project MortgageLaw.EdcTracker`, then **edit the file** to add the `UPDATE` statement.
- **No NuGet additions.**
- **No DI changes.**
- **No `appsettings.json` changes.**
- The migration is **breaking for the in-flight DB** if it isn't run — old `"ProbeRun"` rows fail to deserialize into the new enum. Make sure the migration runs before any page that touches the audit query loads. `Program.cs` already calls `Migrate()` at startup; no action needed.
- Tag at end: `v1.0c-step-credentials-sla-audit`.

---

## 14. Out of scope: explicit deferrals

| Deferred | Reason |
|---|---|
| Drag-drop column override on Kanban | No business case. |
| SignalR live auto-move + animations | Needs WebSocket plumbing. |
| `Run.ParentRunId` + "Promoted from UAT" hint | Promote-to-prod flow incomplete. |
| Sub-step events in main step's audit timeline | Adds noise; sub-step states already visible in the sub-step card. |
| Tweaks panel | Prototype-only convenience. |
| `Lender.Notes` surfacing | No design touchpoint. |
| Toast notifications | `TempData["Error"]` callouts are sufficient. |
| Sub-step templates (v0.7) | Shelved with full spec/plan; resume after v1.0c. |

---

## 15. Self-review

- **Placeholder scan:** zero TBD / TODO.
- **Internal consistency:** `AuditEventType` enum defined in §4, used in §3 (Humanize), §6 (timeline), §8 (Credentials query). `DueDateForStep` / `IsOverdue` signatures consistent across §3, §7 (Step page consumes via Model properties), §9 (Kanban card + Detail consume via direct call).
- **Scope check:** 13 files modified + 3 created + 1 migration = larger than v1.0b but smaller than v0.5. Single plan suffices. Tasks: (1) SLA + tests + IndexModel surfacing, (2) AuditEventType enum + entity refactor + migration, (3) Audit timeline humanizer + tests, (4) 9 new icons, (5) Step page rewrite, (6) Credentials page rewrite, (7) KanbanCard + Detail steps table consumption, (8) README + tag. 8 tasks total.
- **Ambiguity:**
  - Resolved: `BuildCardModel(... DateTime now)` overload with `DateTime.UtcNow` convenience — settled in §3.
  - Resolved: action buttons in Step header anchor-link to existing forms vs opening modals — settled in §1 ("anchor-link, not modals").
- **Risk:**
  - HIGH: `AuditEventType` enum refactor touches 6 files across model + service + page layers. Strict TDD — keep existing 93 tests green after the change. If any seed data is broken, fix the seed data, not the enum.
  - MEDIUM: the data migration must run before any page that does `e.EventType == AuditEventType.TokenProbe` query loads. `Program.cs` already migrates at startup; verified.
  - LOW: Step page rewrite is large but mechanical — every existing form stays, only markup changes.
