# EDC Tracker

A small internal tool for tracking lender EDC (Electronic Document Compliance) integrations through a fixed workflow: each lender moves through a sequence of steps in UAT and then gets promoted to Production. Built as an ASP.NET Core Razor Pages app backed by SQL Server via EF Core. Tests use ephemeral SQLite databases.

## First-time setup

1. Copy `.env.example` to `.env` and fill in:
   - `Database__ConnectionString` — SQL Server connection string. Database name should be `ML5staging`; the app creates and writes to a dedicated `edc` schema inside it.
   - `Attachments__RootPath` — directory where uploaded attachments are stored. Default is `I:\edc-tracker\artifacts` so both users see the same files.
2. Ensure the service account in the connection string has permission to create the `edc` schema and tables. The `InitialCreate` migration runs automatically on first launch.

`.env` is gitignored — never commit it.

## Run locally

```
dotnet run --project MortgageLaw.EdcTracker
```

Then open the URL printed in the console.

## Importing data from an old SQLite database

If you have a `data/edc-tracker.db` file from the SQLite era and want to seed SQL Server with that data, run once against an empty `edc` schema:

```
dotnet run --project MortgageLaw.EdcTracker -- --import-sqlite ./data/edc-tracker.db
```

The importer copies all entities in FK-safe order. The two identity-keyed event tables (`StepEvents`, `RunEvents`) get fresh `IDENTITY` values on insert; nothing FKs into them so that's safe. Target tables must be empty — re-running against a populated DB will throw on PK conflicts.

## Tests

```
dotnet test
```

## Where the data lives

The SQLite database file is at `MortgageLaw.EdcTracker/data/edc-tracker.db`. (On Windows's case-insensitive filesystem the directory shows up as `MortgageLaw.EdcTracker/Data/` — same place.)

## Design doc

See [`docs/2026-05-28-edc-tracker-v1-design.md`](docs/2026-05-28-edc-tracker-v1-design.md).

## Email drafts (v0.2)

Generate, edit, and approve outbound lender emails from a step's action menu. Drafts are persisted; approval opens the user's default mail client via a `mailto:` URL.

- Templates live as `.hbs` files under `MortgageLaw.EdcTracker/EmailTemplates/`, indexed by `templates.json`.
- The composer page is `/Lenders/EmailDraft?id={draftId}&lenderId={lenderId}`.
- Recent drafts appear on the lender detail page beneath each run's steps table.

To tweak a template, edit the `.hbs` file (or `templates.json` for subject lines and recipient strategy) and rebuild — templates are embedded resources, so a rebuild ships them.

## Encompass token probe (v0.3)

Validate Encompass UAT/Production credentials without leaving the app.

- Open a lender's detail page → click "Add credentials" under the UAT env article → enter Instance ID + Client ID + Client Secret.
- Back on the credentials page, click "Test token" to run an OAuth2 client_credentials call against Encompass.
- On success, step 3 (`store_credentials`) auto-advances to Completed (when prerequisites are met).
- Recent probe outcomes show on the same page; full audit history lives on step 3's events.

Credentials are encrypted at rest via ASP.NET Core Data Protection. Stored DB rows hold encrypted bytes, never plaintext. The Encompass token endpoint and timeout are configurable in `appsettings.json` under the `Encompass` section.

## Per-step page (v0.4)

Every workflow step has its own page at `/Lenders/Step?id={lenderId}&stepId={stepId}`.

- Detail page's steps table is now a navigator: click any step name to drill in.
- The step page hosts all step actions (Complete, Block, Note, Reassign, Generate email) plus the full audit log and any emails generated for that step.
- Reassigning a step's owner is newly exposed in the UI (the service method has existed since v0.1).
- The audit log shows raw event payloads — humanized rendering is a follow-on.

## Sub-steps and attachments (v0.5)

Every workflow step can be broken into ad-hoc sub-steps with their own status state machine, and any step or sub-step can host file attachments (any type, ≤25 MB).

- **Sub-steps** show up on the step page under a "Sub-steps" article. Add a sub-step with a name + owner, then walk it through the same status states the parent uses (NotStarted → InProgress → Blocked / Completed / Skipped). Completing the parent step is blocked while any sub-step is still open.
- **Attachments** attach to either a parent step or a sub-step. Click "Upload" on the parent's "Step attachments" article (parent-level) or "Attach" on a sub-step row (sub-step-level). Files stream to `data/artifacts/{lenderId}/{stepId}/` on disk; metadata lives in the SQLite database.
- Audit events for both features land on the parent step's existing event log.

Storage path and size cap are configurable in `appsettings.json` under the `Attachments` section.

## Detail page sub-step rollup (v0.6)

The lender Detail page's steps table now shows sub-step completion progress at a glance.

- A new "Sub-steps" column renders an HTML5 `<progress>` bar plus `done / total` text whenever a step has at least one sub-step.
- "Done" counts steps in `Completed` or `Skipped` status — matching the v0.5 parent-completion guard.
- Steps with zero sub-steps show an empty cell.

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

## Detail + Create restyle (v1.0b)

The Lender Detail page (`/Lenders/Detail?id=...`) and Add Lender form (`/Lenders/Create`) now match the design handoff.

- Detail header: serif title, run-status pill, lender-status pill, "Onboarding since…" line, and two actions ("Generate email", "Credentials").
- Phase progression card: UAT → arrow → Production. Each node shows status icon + label and step ratio. The active phase node is accent-outlined; completed nodes get the green wash.
- Workflow steps panel: UAT / Production toggle that drives a `?env=` query string. The page shows ONE phase at a time (the previous version showed both stacked).
- Steps table: current step row is accent-highlighted, sub-step ratio appears inline next to the step name, has-notes and blocker icons render next to the step name. Due column reserves space (always "—" until v1.0c populates SLA dates).
- Right rail: **Credentials & token** panel (metalist + probe-result chip), **Email drafts** panel, **Contacts** panel with avatar initials.
- Create form: cleaner card layout with new field/button tokens.

### Deferred to v1.0c

- Step page restyle, EmailDraft restyle, Credentials restyle.
- SLA-based due dates and `IsOverdue` flag.
- Audit timeline humanization + `AuditEventType` enum.
- "Promoted from UAT" line on the phase track (depends on a promote-to-prod flow that populates `ParentRunId`).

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

## Sub-step templates (v0.7)

Define default sub-step checklists per `(WorkflowStep.TemplateStepKey, EnvironmentType)`. When a new lender run is created, every matching step automatically gets its default sub-steps materialized.

- Click "Manage sub-step templates" on the dashboard to open the template list (`/Templates`).
- The list shows 14 step keys × 2 envs = 28 cells; click any cell to edit.
- The editor lets you add, rename, reorder, reassign owner, and delete sub-step items, plus add admin notes per template.
- Templates apply at run creation only. Editing a template later has no effect on existing runs.
- Item `OwnerRole = (inherit parent step's owner)` is the default; specifying a role overrides at seed time.

## Lender edit + delete (v1.1a)

Lender records can now be edited and permanently deleted.

### Edit (`/Lenders/Edit?id=<guid>`)
- Linked from the Detail page header "Edit lender" button.
- Editable fields: **Name**, **Slug** (must stay url-safe and unique), **Status** (`LenderStatus` enum — admin override; runs continue to auto-progress this field via `WorkflowService`), **Notes** (max 2000 chars, surfaced in italics under the Detail page subtitle when present).
- Slug collisions surface as a friendly error inline, not a 500.

### Delete (Detail page header)
- Type-to-confirm gate: must type the lender's exact name before the red "Permanently delete" button activates.
- Cascades through the entire entity tree: runs, steps, audit events, sub-steps, email drafts, encompass credentials, contacts.
- On-disk attachment artifacts at `data/artifacts/{lenderId:N}/` are also deleted (orphan directory tolerated if the FS delete fails).
- Delete is irreversible — no soft delete or restore.

### Test count
143 → 156 (13 new: 7 LenderClient invariant + 6 LenderService integration).

### Deferred to v1.1b+
- Lender contact CRUD (v1.1b).
- Step rename + direct notes/blocker edit (v1.1c).
- Run cancel / delete (v1.1d).
- Attachment caption edit, Credentials delete (v1.1e).

## Contact CRUD on Detail page (v1.1b)

Lender contacts can now be managed inline on the Detail page's Contacts panel.

### Per-contact actions
- **Edit** (popover): rename, change email, change role, "Promote to primary" button (only shown when not already primary).
- **Delete**: small red `x` icon.

### Add new contact
- Collapsed "+ Add contact" form at the bottom of the panel — Name / Email / Role / "primary" checkbox.

### Domain guarantees
- `LenderClient.PromoteContactToPrimary(contactId)` demotes every other contact before promoting the target.
- `(LenderClientId, Email)` uniqueness is enforced by an existing v0.1 index. Email collisions surface as `"Another contact for this lender already uses '<email>'."` instead of a generic 500.
- Removal is hard delete — no soft delete.

### Test count
156 → 171 (15 new: 9 invariant + 6 integration).

### Deferred to v1.1c+
- Step rename + direct notes/blocker edit (v1.1c).
- Run cancel / delete (v1.1d).
- Attachment caption + Credentials delete (v1.1e).

## Step rename + edit notes + edit blocker (v1.1c)

Three new direct-edit operations on a workflow step, each logged with a distinct audit-event type.

### New Step-page panel
"Edit step details" collapsed `<details>` (alongside existing "Block this step" and "Add a note"). Contains:
- **Rename step** — replaces `DisplayName`, max 200 chars.
- **Replace notes** — overwrites `Notes` (vs. the existing "Add a note" which appends with `---` separator). Max 5000 chars; empty value clears.
- **Edit blocker reason** — only rendered when status is Blocked; throws otherwise.

### Audit timeline
3 new `AuditEventType` values (`StepRenamed = 30`, `NotesEdited = 31`, `BlockerReasonEdited = 32`) plus humanized arms:
- "Step renamed to "Updated Title""
- "Notes edited"
- "Blocker reason updated"

The existing `NoteAdded` event for append-style notes stays — both append and replace are reachable and distinct in the timeline.

### Test count
171 → 183 (12 new: 6 invariant + 3 humanizer + 3 service).

### Deferred to v1.1d+
- Run cancel / delete (v1.1d).
- Attachment caption + Credentials delete (v1.1e).
- Sub-step direct rename / notes-edit (future polish; v0.5 ops already cover the common case).
- Step delete — never; use Skip status instead.

## Template item photos (v1.2a)

Sub-step template items can now have reference photos attached.

### Where they live
Inside the per-item "Edit" popover on the template editor (`/Templates/Edit?key=…&env=…`). The popover gains a "Photos" section below Owner with:
- Thumbnail strip showing existing photos (64x64, click to open full size).
- Inline file picker + optional caption.
- Red `x` delete button per thumbnail.

### Constraints
- Image only: JPEG, PNG, GIF, or WebP (validated by Content-Type).
- Max 5 MB per photo.
- Stored under `data/artifacts/template-items/{itemId:N}/{attachmentId:N}.ext`.

### Cascade
- Deleting an item also removes its photos (DB cascade) and cleans up the per-item directory.
- Deleting an entire template enumerates its items first and cleans up each item's directory after the DB cascade.

### Not yet (v1.2b)
Photos appear only in the **template editor**. The seeded runtime sub-steps do NOT see them. A follow-up slice will either copy photos at seed time or add a `WorkflowSubStep.SourceTemplateItemId` link so runtime sub-steps can display them read-only.

### Test count
183 → 195 (12 new: 5 entity invariant + 7 service integration).

## Template photos at runtime + editor polish (v1.2b)

The link is chosen: **link, not copy**. Single source of truth — edit a photo on the template and every linked runtime sub-step shows the update.

### `WorkflowSubStep.SourceTemplateItemId`
- New nullable `Guid?` column on `WorkflowSubStep`, populated at seed time by `WorkflowService.SeedSubStepsFromTemplatesAsync`.
- No FK constraint at the SQL level — treated as a soft hint so a template-item delete doesn't cascade into orphan-cleanup pain.

### Runtime display
- The Step page (`/Lenders/Step?id=…&stepId=…`) batch-loads each linked sub-step's photos in one query and renders a small "📎 Template reference:" thumbnail strip directly beneath the sub-step row.
- Thumbnails are 48×48 and click through to the full-size image via the existing `/Templates/PhotoDownload?id=…` route.

### Backfill for existing runs
A one-shot migration (`BackfillSourceTemplateItemIds`) matches existing sub-steps to template items by `(TemplateStepKey, EnvironmentType, DisplayName)` and populates `SourceTemplateItemId` wherever a unique match exists. Manually-added sub-steps and renamed runtime sub-steps stay NULL.

### Template editor UX polish (also shipped in v1.2b)
- Photos button pulled out of the per-item "Edit" popover into its own visible per-row button with a live count, so it's discoverable.
- Add-item form gained an optional photo + caption field — create an item and upload a reference photo in one shot.
- Item notes can now be edited; the items table shows a small note icon on rows that have them.
- Name / Owner / Notes are now **inline-editable** directly in the items table — no popover needed. Each cell is its own mini-form with a ✓ save button.

### Test count
195 (unchanged — v1.2b is wiring + UI; no new test surface).

## Run cancel + delete (v1.1d)

Onboarding runs can now be cancelled (soft) or hard-deleted from the Detail page.

### Cancel
- Sets `Status = Cancelled`, sets `CompletedUtc`. History preserved.
- Rejects when the run is already Cancelled or Completed (those terminal states stay terminal).
- Cancelled runs do NOT block new starts — once cancelled, a new run for the same phase can be started immediately. A "Start new [env] run" button appears under the cancelled run's data so the operator can begin fresh in one click.

### Delete
- Hard cascade: removes the run, all of its steps, every step event, every sub-step, every attachment (files removed from disk), and every email draft. The lender remains.
- Type-to-confirm gate: must type `delete run` to enable the danger button.
- On-disk artifact cleanup is per-step (`data/artifacts/{lenderId}/{stepId}/`) so the lender's other runs' files are untouched.

### UI
- Both actions live in a collapsed "Run actions" `<details>` at the bottom of the active phase's steps panel on the Detail page. Cancel button is hidden when the run is already Cancelled or Completed.

### Test count
195 → 202 (7 new: 3 invariant + 4 integration).

### Deferred to v1.1e
- Attachment caption edit on runtime sub-steps.
- Credentials delete (currently you can save/overwrite but not delete an `EncompassEnvironment`).

## Attachment caption edit + Credentials delete (v1.1e)

The final originally-planned v1.1x slice. Three small features filling out the CRUD surface.

### Attachment caption edit (workflow + template)
- Step page: every attachment row's metadata strip is now an inline edit form. Type a new caption, hit ✓, saved. Empty/whitespace clears the caption.
- Templates editor: each photo thumbnail in the per-item Photos popover gets a 78px caption field directly beneath it.
- Both surface the existing domain methods `Attachment.EditCaption` (v0.5) and `SubStepTemplateItemAttachment.EditCaption` (v1.2a).

### Credentials delete
- Sticky footer on the Credentials page (`/Lenders/Credentials?id=…&env=…`) gains a small **"Delete credentials…"** popover when an environment is registered.
- Type `delete` to enable the danger button. Removes the encrypted Client ID, Secret, and Instance ID. Probe history (system events on the `store_credentials` step) is preserved.
- Other environments for the same lender (e.g., Production when deleting UAT) are untouched.

### Test count
202 → 210 (8 new: 2 workflow-caption + 2 template-caption + 4 credentials-delete).

### Roadmap status
All originally-planned v1.1x slices are now shipped. Open follow-ups:
- Run-level audit events.
- Sub-step direct rename / notes-edit at runtime (v0.5 covers the basics).
- Lender soft-delete / restore.
- Tweaks panel (density, accent hue) from the design handoff.

## Tier 1 polish (v1.3a)

Two small Tier 1 polish items.

### Template `UpdatedUtc` regression fix
- v1.2a T4 rewrote `SubStepTemplateService.DeleteItemAsync` and accidentally dropped the call to `template.TouchUpdated()`. Restored: deleting an item now marks the parent template as modified again.

### 8 humanized audit-timeline event types
The `Humanize` switch now covers all 15 `AuditEventType` values instead of falling through to the generic "circle" arm for the 8 sub-step / attachment lifecycle events:
- `SubStepAdded` → "Sub-step added: "X"" with the play icon.
- `SubStepRenamed` → "Sub-step renamed to "X"".
- `SubStepOwnerChanged` → "Sub-step owner reassigned to X".
- `SubStepStatusChanged` → "Sub-step status changed from X to Y" (info tone via the existing TimelineTone mapping).
- `SubStepNoteAdded` → "Sub-step note added".
- `SubStepDeleted` → "Sub-step deleted: "X"".
- `AttachmentUploaded` → "Attachment uploaded: "filename.ext"".
- `AttachmentDeleted` → "Attachment removed: "filename.ext"".

### Test count
210 → 219 (9 new: 1 service regression + 8 humanizer arms).

## Promoted-from-UAT indicator (v1.3b)

The Detail page's Phase progression card now shows the "Promoted from UAT — credentials, contacts and form carry over from the prior run." muted line below the UAT→Production track when the Production run has `ParentRunId` set (i.e., it was created via the Promote-to-Production flow rather than as a standalone Production run).

The Kanban card's "UAT signed off ✓" badge — which fires when a lender's card has `HasPriorRun = true` — has been live since v1.0a; this slice completes the matching indicator on Detail.

### Test count
219 (unchanged — markup-only, no new behavior under test).

## Lender auto-progression + template click-through (v1.3c)

Two small workflow-quality items.

### Lender status auto-progression on run completion
`WorkflowService.AdvanceStepAsync` now checks whether the step transition just completed the parent run, and updates the lender's status accordingly:
- UAT run completes → if lender is currently `Prospect` or `InOnboarding`, mark `LiveUAT`.
- Production run completes → unless lender is already `LiveProd`, mark `LiveProd`.
Auto-progression is **upgrade-only** — a stale UAT run completing won't downgrade a lender that's already `LiveProd`. The lender's status field can still be manually adjusted on the Edit page (v1.1a).

### Template click-through on runtime sub-step photos
The "📎 Template reference:" strip beneath sub-step rows on the Step page gains a small "edit in template" link that opens the source template's editor (`/Templates/Edit?key=…&env=…`) in a new tab. The link uses the parent step's `TemplateStepKey` + run's `EnvironmentType` to navigate — the operator lands on the editor and can find the specific item by name.

### Test count
219 → 221 (2 new: UAT + Production auto-progression).

## Sub-step inline editing at runtime (v1.3d)

The Step page sub-step rows now support inline editing of Name + Owner directly in the row — same UX pattern as the v1.2b Templates editor.

- **Name** is now a small input + ✓ save button instead of a static span (for non-terminal sub-steps).
- **Owner** is now a select + ✓ save button instead of a read-only badge (non-terminal sub-steps).
- The "More" `<edit>` popover lost the Rename + Reassign forms (no longer needed — they're inline) but keeps **Note**, **Block**, **Attach**, and **Delete**.
- Completed / Skipped sub-steps still render read-only as before (no point editing a terminal sub-step).

### Test count
221 (unchanged — markup-only UI restyle; handler logic untouched).

## Toast notifications (v1.3e)

`TempData["Error"]` and `TempData["Info"]` flash messages now render as bottom-center toast pills (per the design handoff's notification pattern) instead of inline `.card` callouts at the top of each page.

- **Plumbing:** `_Layout.cshtml` renders a hidden `#toast-data` element carrying the current request's `TempData` values; `wwwroot/js/toast.js` reads it on `DOMContentLoaded` and pops a toast for each non-empty value.
- **Visual:** error toasts use the danger tone, info toasts use the success tone (variants added in `extras.css`).
- **Auto-dismiss:** info toasts fade out at 2.6s (matching the handoff spec); error toasts stay 6s to give the operator more time to read.
- **Inline callouts removed:** the 7 per-page `.card` callout divs across Detail / Edit / Step / EmailDraft / Credentials / Templates editor are gone. The toast is now the only flash-message surface.
- **API:** `window.showToast(message, type, durationMs?)` is exposed for other scripts to use.

### Test count
221 (unchanged — UI-only, no new behavior under test).

## Tweaks panel (v1.3f)

A small "Tweaks" cogwheel button in the top bar (next to the theme toggle) opens a popover with two operator-preference controls:

- **Accent hue** — 5 swatches: Forest (default), Slate, Indigo, Bronze, Graphite. Each swap overrides the `--accent` family of CSS custom properties (defined per-theme in `extras.css`) so the accent color stays right in light and dark mode.
- **Board density** — Regular / Compact segmented control. Compact mode triggers the handoff's existing `.board-compact` class on the Kanban board (tighter card padding, smaller card name).

Choices persist via `edc-accent` and `edc-density` cookies (1-year max-age) and are applied on every page load before paint. The popover closes on outside-click.

Files added: `wwwroot/js/tweaks.js`, accent + density rules in `wwwroot/css/extras.css`, cogwheel SVG in `_Layout.cshtml`.

### Test count
221 (unchanged — pure preference UI).

## Run-level audit events (v1.3g)

Closes the last open Tier 1 item — runs now have their own audit log distinct from per-step events.

### New `RunEvent` entity
- Table: `RunEvents` (`Id long, OnboardingRunId Guid, ActorType, EventType string, PayloadJson string, OccurredUtc`).
- FK to `OnboardingRun` with cascade delete — when a run is hard-deleted via `RunService.DeleteAsync`, its events go too.
- `EventType` is a string (not the `AuditEventType` enum), keeping the run audit domain decoupled from step events. Current values: `RunStarted`, `RunPromoted`, `RunCancelled`, `RunCompleted`.

### Emission points
- `WorkflowService.StartRunAsync` → `RunStarted` with `{ env }` payload.
- `WorkflowService.PromoteToProductionAsync` → `RunPromoted` on the UAT run + `RunStarted` on the new Production run (with `parentRunId` reference).
- `WorkflowService.AdvanceStepAsync` → `RunCompleted` exactly once, at the status transition boundary, with `{ steps }` count.
- `RunService.CancelAsync` → `RunCancelled`.

### UI surface
The Detail page's active phase panel gains a collapsed **"Run history (N)"** `<details>` (above "Run actions") that renders the events as a vertical `.timeline` with tone-coloured dots (info for start/promote, success for completion, danger for cancel) and `Operator/System · MMM d, yyyy h:mm tt UTC` metadata.

### Test count
221 → 225 (4 new: emission coverage for each event type).

## Cancel reason + RunEvents backfill (v1.3h)

Two small follow-ups to v1.3g.

### Cancel reason
- `RunService.CancelAsync(Guid runId, string? reason = null)` — optional second parameter, trimmed and embedded as `{"reason":"..."}` in the RunCancelled event's payload.
- Detail page's Cancel form gains an optional "Reason" input (300-char limit). When provided, the Run history timeline shows it inline: "Run cancelled — lender backed out".
- JSON quotes in the reason text are properly escaped via the existing `EscapeJson` pattern.

### Backfill for legacy runs
- New idempotent migration `BackfillRunEventsForLegacyRuns` synthesizes `RunStarted` / `RunCompleted` / `RunCancelled` / `RunPromoted` events from existing `Runs` table columns (`StartedUtc`, `CompletedUtc`, `ParentRunId`, `Status`).
- Each insert is guarded by `NOT EXISTS` so re-running adds nothing.
- The promotion event lives on the parent UAT run, using the Production run's `StartedUtc` as the timestamp (since the exact promotion moment isn't tracked separately).
- Not reversible — once synthesized, real and backfilled events are indistinguishable.

### Test count
225 → 227 (2 new: cancel-reason payload + JSON-quote-escape).

## Step page prev/next navigation (v1.3i)

Walking through 14 steps sequentially no longer requires bouncing back to the Detail page.

- The Step page's sheet header gains two small arrow buttons to the left of the close X: ← previous step and → next step, scoped to the current run.
- `StepModel.OnGetAsync` now eagerly loads the run's `Steps` collection and computes `PrevStepId` / `NextStepId` based on the current step's position in the `SequenceNumber`-sorted list.
- Arrows are visually disabled (greyed out) on the first / last step rather than hidden, so the layout doesn't shift.

### Test count
227 (unchanged — pure navigation UI).

## Step page keyboard shortcuts (v1.3j)

The Step page now responds to keyboard input for faster sequential walking:

- **← / →** navigate to previous / next step within the current run (no-ops on the first / last step).
- **Esc** closes the step back to the lender Detail page.
- The listener ignores keystrokes while focus is in an `<input>`, `<textarea>`, `<select>`, or contenteditable element, so typing notes / blocker reasons / sub-step names is unaffected. It also ignores meta/ctrl/alt-modified keys.
- Button tooltips were extended to advertise the shortcut (e.g. "Previous step (←)", "Close (Esc)").

### Test count
227 (unchanged — pure client-side UI).

## Sub-step reorder buttons (v1.3k)

Sub-steps now have ▲ / ▼ buttons on each row to swap with the immediate neighbor:

- `WorkflowSubStep.Reorder(int newSequence)` mutator added (mirrors `SubStepTemplateItem.Reorder`).
- `WorkflowService.MoveSubStepAsync(subStepId, direction)` rejects invalid directions, no-ops at the edges, swaps `SequenceNumber` with the neighbor, and writes a `SubStepReordered` audit event.
- New `AuditEventType.SubStepReordered = 16` (payload: `{ subStepId, name, direction }`).
- The Step page renders two tiny ghost icon buttons before the More menu on each sub-step row; first row's ▲ and last row's ▼ are visually disabled rather than hidden so the layout stays stable as items shuffle.
- Tests: `SubStepReorderTests` covers up/down swap, top/bottom no-ops, invalid-direction rejection, and audit-event emission.

### Test count
227 → 233 (6 new reorder tests).

## Inline lender notes on Detail page (v1.3l)

The lender Detail page now lets you edit the free-text `Notes` field in place instead of bouncing to the Edit page:

- `LenderService.EditNotesAsync(Guid id, string? notes)` added — focused mutator that calls `LenderClient.EditNotes` (already validates 2000-char limit and normalizes empty to null).
- New `DetailModel.OnPostEditNotesAsync(id, notes)` handler routes through the existing `RunContact` error-toast pipeline.
- Detail.cshtml renders the Notes block as a `<details>` whose summary is either the current notes (italic, with an underlined "edit" hint) or a "+ Add notes" muted link when blank. Opening reveals a 3-row textarea with a Save button.
- Tests: `EditNotesAsync_persists_trimmed_notes` + `EditNotesAsync_clears_notes_when_passed_empty`.

### Test count
233 → 235 (2 new EditNotesAsync tests).

## Skip UAT, start Production directly (v1.3m)

Two entry points now bypass the UAT-first convention when it doesn't apply:

- **Create lender page** — the "Start UAT run immediately" checkbox is replaced with a three-option radio: "Don't start a run", "Start UAT run (recommended)", and "Skip UAT, start Production directly". The Production option creates the lender with no UAT run and starts a Production run in the same request.
- **Detail page, UAT empty state** — when a lender has no Production run yet, the UAT empty state shows a secondary "Skip UAT → Production →" button with a JS confirm gate. After redirect the Detail page lands on the new Production run (it's the most recently started).

Service-level changes:

- `WorkflowService.StartRunAsync` now calls `lender.BeginOnboarding()` for either environment (previously only UAT), so a direct-Production start moves the lender from `Prospect` → `InOnboarding`.
- When a Production run is started with no UAT history, the `RunStarted` audit event's payload now includes `"skippedUat":true`. Production runs created via `PromoteToProductionAsync` continue to omit this marker.

### Test count
235 → 240 (5 new SkipUat tests covering the success path, lender-status transition, `skippedUat` payload presence on direct-Prod, and its absence on promoted-Prod and normal UAT).

## Update template from lender checklist (v1.3n)

The Step page now lets the user push refinements made during a real onboarding back into the sub-step template that future runs are seeded from:

- **Always-visible "Edit template (UAT/Production)" link** in the Sub-steps section header — opens `/Templates/Edit?key=…&env=…` in a new tab. Previously this link was buried in the conditional template-photo strip.
- **Per-sub-step "Save to template" action** in each row's More popover. Two cases:
  - **Ad-hoc sub-step** (no `SourceTemplateItemId`): label reads "+ Add to template". Creates a new `SubStepTemplateItem` at the end of the template (or auto-creates the template if none exists for this step key + env), then links the live sub-step back to it via `WorkflowSubStep.LinkToTemplateItem` so subsequent clicks become updates rather than duplicates.
  - **Template-linked sub-step**: label reads "Push changes to template". Updates the source item's `DisplayName` and `OwnerRole` to match the current sub-step. If the user already deleted the source item from the template since the run was seeded, the action recreates it.
- **Idempotent**: if the template item already matches the sub-step (no rename, no owner change), the call is a no-op — no audit event written.
- **Audit**: every successful sync writes a `SubStepSyncedToTemplate` event (new `AuditEventType = 17`) with payload `{ subStepId, itemId, action: "added" | "updated" | "recreated" }`.
- The live sub-step's `SourceTemplateItemId` is updated when promoting an ad-hoc item, so its template-reference photos start working for the rest of the run.

### Test count
240 → 245 (5 new sync-to-template tests: ad-hoc promotion, linked-item rename push, idempotent no-op, audit event payload, and template auto-create when missing).

## Uncheck steps and sub-steps (v1.3o)

Mark-complete is now reversible — both at the step and sub-step level.

**State machine changes** (`WorkflowStep.IsValidTransition`):

- `Completed → InProgress` ✓
- `Completed → NotStarted` ✓
- `Skipped → InProgress` ✓
- `Skipped → NotStarted` ✓

The state machine still rejects nonsensical jumps (`Completed → Blocked`, `Skipped → Completed`, etc.).

**Model changes**:

- `WorkflowStep.TransitionTo` and `WorkflowSubStep.TransitionTo` now clear `CompletedUtc` when the new status is anything other than `Completed`/`Skipped`. `StartedUtc` survives so the "first started at" record stays intact.
- `OnboardingRun.AdvanceStep` only calls `AdvanceNextStep` on forward motion (newStatus is `Completed` or `Skipped`). Reopening or resetting a step no longer triggers the auto-advance that previously would have undone the user's manual reset.
- `OnboardingRun.Recompute()` automatically downgrades a `Completed` run to `InProgress` (or `Blocked`) when any step transitions back out of a terminal state — this behavior was already in place; it just now actually gets exercised.

**UI**:

- On the Step page, the primary action bar at the top of a Completed or Skipped step is replaced by a muted "This step is completed." line plus two ghost buttons: **Reopen** (→ `InProgress`) and **Reset to Not Started** (→ `NotStarted`). Both have JS confirm gates to prevent accidents.
- On each sub-step row, the static green checkmark on Completed/Skipped sub-steps is now a clickable button — clicking it reopens the sub-step back to `InProgress` (after a JS confirm).

### Test count
245 → 253 (8 new uncheck tests: 4 model-level transition / `CompletedUtc`-clearing tests + 4 service-level integration tests covering run downgrade, step uncomplete, sub-step uncomplete, and full reset-to-NotStarted).

## Sub-step name autocomplete (v1.3p)

The "Add sub-step" input on the Step page is now backed by a `<datalist>` of frequently-used names sourced from the same template step.

- **Sources**: (1) `DisplayName`s of `WorkflowSubStep`s from any prior run with matching `EnvironmentType` and `TemplateStepKey` (excluding the current step's own sub-steps), unioned with (2) `DisplayName`s of `SubStepTemplateItem`s for the matching template.
- **Filtering**: case-insensitive dedupe; suggestions already present on the current step are excluded so the dropdown doesn't propose duplicates.
- **Ranking**: most-used first (frequency = combined historical + template-item occurrences), tiebreak alphabetical, capped at `MaxSuggestions = 20`.
- **UI**: native browser `<datalist>` — no popover, no JS. The input gains `list="substep-name-suggestions"` and `autocomplete="off"`. A muted "N suggestions available" caption sits to the right of the field label.
- **Logic location**: `Services/SubStepNameSuggestionBuilder.cs` (pure static method) — kept out of the page model so it can be tested directly.

### Test count
253 → 260 (7 new tests: historical inclusion, current-step exclusion, current-step's own names suppressed, template-item inclusion, frequency ranking, case-insensitive dedupe, and the `MaxSuggestions` cap).
