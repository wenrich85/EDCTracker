# Email Drafts (v0.2) — Design

**Status:** approved 2026-05-28 (pending file-level review)
**Builds on:** v0.1-spine (`docs/2026-05-28-edc-tracker-v1-plan.md`, tag `v0.1-spine`).
**Architectural posture:** extend v0.1-spine in place. No layered solution, no React, no auth, no background jobs. Adds one dependency (`HandlebarsDotNet`).

---

## 1. Goal and scope

Stop hand-rewriting the same lender-facing emails (credentials request, persona setup, test loan request, etc.) for every onboarding. Generate a draft from a template + run context, let the user edit it in a simple composer, and hand off to the user's default mail client via `mailto:` when approved.

**In scope for v0.2.**
- Seven server-side templates, sourced as files in the repo.
- Manual "Generate email" button on each open step on the lender detail page.
- Persistent `EmailDraft` table (Draft / Approved / Dismissed).
- `mailto:` send via 302 redirect from the Approve handler.
- A "Recent emails" card on the lender detail page.

**Out of scope for v0.2 (explicitly deferred).**
- Microsoft Graph send. `.eml` download for long bodies / attachments.
- LLM polish pass.
- Auto-generation on step entry (domain events / handlers).
- Admin UI for editing templates.
- Auth / multiple staff users / concurrency tokens.
- Real-time / SSE updates.
- Draft count on the dashboard.

---

## 2. Architecture

Five things land in `MortgageLaw.EdcTracker/`:

```
MortgageLaw.EdcTracker/
├── EmailTemplates/                          NEW: source-controlled template files
│   ├── templates.json
│   ├── request_credentials_intro.hbs        (UAT only)
│   ├── persona_setup_instructions.hbs       (env-agnostic)
│   ├── test_loan_request.hbs                (env-agnostic)
│   ├── form_delivery.hbs                    (env-agnostic)
│   ├── uat_signoff.hbs                      (UAT only)
│   ├── prod_kickoff.hbs                     (Production only)
│   └── weekly_status_update.hbs             (env-agnostic)
├── Models/
│   └── EmailDraft.cs                        NEW aggregate
├── Services/
│   ├── EmailService.cs                      NEW
│   ├── ITemplateRegistry.cs                 NEW
│   ├── JsonTemplateRegistry.cs              NEW
│   ├── ITemplateRenderer.cs                 NEW
│   ├── HandlebarsTemplateRenderer.cs        NEW
│   └── MailtoBuilder.cs                     NEW (static helper)
├── Pages/Lenders/
│   ├── Detail.cshtml(.cs)                   MODIFIED: Generate-email dropdown +
│   │                                                   Recent-emails card +
│   │                                                   OnPostGenerateEmailAsync handler
│   └── EmailDraft.cshtml(.cs)               NEW composer page
└── Migrations/{ts}_AddEmailDrafts.cs        NEW migration
```

**Data flow (happy path):**

1. User on `/Lenders/Detail?id={lenderId}` clicks `Generate` in the per-step Email dropdown.
2. POST `?handler=GenerateEmail` → `EmailService.GenerateDraftAsync(runId, stepId, templateKey)` → renders subject + body against a `DraftContext` → persists `EmailDraft` with `Status=Draft`.
3. Redirect to `/Lenders/EmailDraft?id={draftId}&lenderId={lenderId}`.
4. User edits subject / body / To / Cc, clicks Save.
5. User clicks Approve → `EmailService.ApproveAndBuildMailtoAsync(draftId)` → `Status=Approved` → handler returns 302 to a built `mailto:` URL → browser hands off to the OS mail client.

**One service, no layered application.** `EmailService` is a sibling of `WorkflowService`. No MediatR, no domain events, no event handlers. Razor pages call the service; the service talks to EF directly.

---

## 3. Templates and rendering

### 3.1 Manifest

`MortgageLaw.EdcTracker/EmailTemplates/templates.json` indexes the set:

```json
[
  {
    "key": "request_credentials_intro",
    "file": "request_credentials_intro.hbs",
    "environment": "UAT",
    "subject": "Encompass UAT credentials request for {{lender.name}}",
    "recipientStrategy": "PrimaryContact"
  },
  {
    "key": "persona_setup_instructions",
    "file": "persona_setup_instructions.hbs",
    "environment": null,
    "subject": "Persona / API user setup for {{lender.name}} ({{env}})",
    "recipientStrategy": "PrimaryContact"
  },
  {
    "key": "test_loan_request",
    "file": "test_loan_request.hbs",
    "environment": null,
    "subject": "Test loan number for {{lender.name}} ({{env}})",
    "recipientStrategy": "PrimaryContact"
  },
  {
    "key": "form_delivery",
    "file": "form_delivery.hbs",
    "environment": null,
    "subject": "Custom form package ready for {{lender.name}}",
    "recipientStrategy": "PrimaryContact"
  },
  {
    "key": "uat_signoff",
    "file": "uat_signoff.hbs",
    "environment": "UAT",
    "subject": "UAT sign-off for {{lender.name}}",
    "recipientStrategy": "PrimaryContact"
  },
  {
    "key": "prod_kickoff",
    "file": "prod_kickoff.hbs",
    "environment": "Production",
    "subject": "Production onboarding kickoff for {{lender.name}}",
    "recipientStrategy": "PrimaryContact"
  },
  {
    "key": "weekly_status_update",
    "file": "weekly_status_update.hbs",
    "environment": null,
    "subject": "Status update — {{lender.name}} ({{env}})",
    "recipientStrategy": "PrimaryContact"
  }
]
```

`environment: null` means the template renders for both UAT and Production runs. The seven `.hbs` files and `templates.json` are marked `<EmbeddedResource>` in the csproj so `dotnet publish` carries them with the binary.

### 3.2 Render context

```csharp
public record DraftContext(
    DraftLender Lender,         // Name, Slug, Status (string)
    DraftContact Contact,       // FullName, FirstName, Email, Role
    string Env,                 // "UAT" | "Production"
    DraftRun Run,               // Status, StartedUtc, current step number
    DraftStep? Step,            // Key, DisplayName, OwnerRole, BlockerReason
    DateTime NowUtc,
    string SenderName);         // hardcoded "Mortgage Law EDC Team" for v0.2

public record DraftLender(string Name, string Slug, string Status);
public record DraftContact(string FullName, string FirstName, string Email, string Role);
public record DraftRun(string Status, DateTime? StartedUtc, int CurrentStepNumber);
public record DraftStep(string Key, string DisplayName, string OwnerRole, string? BlockerReason);
```

`FirstName` is computed from `FullName` by splitting on the first space. `Contact` is resolved from the lender's primary contact at render time. The context exposes **no credential fields** — there is no path for a template to render a `ClientId` or `ClientSecret`, enforced by type.

### 3.3 Engine

`HandlebarsDotNet` (NuGet, MIT). Mustache-style placeholders, `{{#if}}`/`{{#each}}` for conditionals/loops.

A custom helper overrides the default missing-property behavior. Where stock Handlebars renders `""` for a null path, our helper throws `WorkflowException($"Cannot render: required placeholder '{path}' is empty.")`. This prevents shipping a `Hi ,` to a lender.

Compiled templates are cached by content hash in `HandlebarsTemplateRenderer`. The renderer is registered as a DI singleton.

### 3.4 Selection at "Generate email" time

The composer dropdown on each step is filtered server-side to templates whose `environment` is `null` or matches the run's `EnvironmentType`. There is no automatic mapping of `WorkflowStep.TemplateStepKey → email template key` in v0.2 — the user picks the template explicitly. (Auto-mapping is exactly the YAGNI overbuilding the v0.1-spine plan rejected.)

---

## 4. Data model

### 4.1 Entity

```csharp
namespace MortgageLaw.EdcTracker.Models;

public enum DraftStatus { Draft = 1, Approved = 2, Dismissed = 3 }

public class EmailDraft
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid OnboardingRunId { get; private set; }
    public Guid? WorkflowStepId { get; private set; }
    public string TemplateKey { get; private set; } = "";
    public string Subject { get; private set; } = "";
    public string Body { get; private set; } = "";
    public string ToCsv { get; private set; } = "";
    public string CcCsv { get; private set; } = "";
    public DraftStatus Status { get; private set; } = DraftStatus.Draft;
    public DateTime CreatedUtc { get; private set; } = DateTime.UtcNow;
    public DateTime? ApprovedUtc { get; private set; }
    public DateTime? DismissedUtc { get; private set; }

    private EmailDraft() { }

    internal static EmailDraft Create(Guid runId, Guid? stepId, string templateKey,
        string subject, string body, string toCsv, string ccCsv);

    public void Edit(string subject, string body, string toCsv, string ccCsv);
    public void Approve();
    public void Dismiss();
}
```

Invariants (enforced inside `Create`/`Edit`):
- `Subject` non-empty after trim.
- `ToCsv` non-empty after trim (≥ 1 recipient).
- `Edit` only allowed when `Status == Draft`.
- `Approve` only allowed when `Status == Draft`; sets `ApprovedUtc = DateTime.UtcNow`.
- `Dismiss` from any state is allowed; idempotent on `Dismissed`.

No `Sent` status. We cannot observe what the OS mail client does after handoff, so adding one would either lie or require a manual "I sent it" toggle. If/when Microsoft Graph send lands in a later release, `Sent` joins the enum with real meaning.

### 4.2 EF mapping

In `AppDbContext.cs`:

```csharp
public DbSet<EmailDraft> EmailDrafts => Set<EmailDraft>();

// in OnModelCreating, before the existing convention loop:
b.Entity<EmailDraft>(e =>
{
    e.HasIndex(x => new { x.OnboardingRunId, x.CreatedUtc });
    e.HasIndex(x => new { x.OnboardingRunId, x.Status });
});
```

Foreign keys:
- `OnboardingRunId` → `OnboardingRun.Id`, `OnDelete(Cascade)`.
- `WorkflowStepId?` → `WorkflowStep.Id`, `OnDelete(NoAction)` (drafts survive a step deletion since they reference the historical step).

The existing `ValueGenerated.Never` + enum-as-string convention loop at the bottom of `OnModelCreating` picks up `EmailDraft.Id` and `DraftStatus` automatically — no per-entity overrides.

### 4.3 Migration

One migration: `AddEmailDrafts`. Generated with `dotnet tool run dotnet-ef migrations add AddEmailDrafts --project MortgageLaw.EdcTracker`. Applies on startup via the existing `app.Services` scope in `Program.cs`.

---

## 5. Service layer

### 5.1 EmailService

```csharp
public class EmailService
{
    private readonly AppDbContext _db;
    private readonly ITemplateRegistry _templates;
    private readonly ITemplateRenderer _renderer;

    public EmailService(AppDbContext db, ITemplateRegistry templates, ITemplateRenderer renderer);

    public IReadOnlyList<TemplateDescriptor> TemplatesForRun(OnboardingRun run);

    public async Task<EmailDraft> GenerateDraftAsync(Guid runId, Guid? stepId, string templateKey);
    public async Task EditAsync(Guid draftId, string subject, string body, string toCsv, string ccCsv);
    public async Task<string> ApproveAndBuildMailtoAsync(Guid draftId);   // returns "mailto:..." URL
    public async Task DismissAsync(Guid draftId);
}
```

Throws `WorkflowException` on all validation/state failures (consistent with `WorkflowService`). Razor pages catch and surface via `TempData["Error"]`.

### 5.2 Collaborators

**`ITemplateRegistry`** (singleton). Loads `templates.json` and the `.hbs` files from embedded resources once at startup. Surface:
```csharp
public interface ITemplateRegistry
{
    IReadOnlyList<TemplateDescriptor> All();
    TemplateDescriptor? Get(string key);
}

public record TemplateDescriptor(
    string Key, string SubjectTemplate, string BodyTemplate,
    EnvironmentType? Environment, RecipientStrategy RecipientStrategy, string Label);

public enum RecipientStrategy { PrimaryContact = 1, TechContacts = 2, Custom = 3 }
```

`Label` is a human-readable name derived from the key (`"request_credentials_intro" → "Request credentials intro"`) for the dropdown UI.

**`ITemplateRenderer`** (singleton). Wraps `HandlebarsDotNet`. Caches compiled templates by content hash.
```csharp
public interface ITemplateRenderer { string Render(string template, object context); }
```

**`MailtoBuilder`** (pure static helper, no DI). Builds `mailto:to1,to2?cc=cc1&subject=...&body=...` with `Uri.EscapeDataString` on each component.

### 5.3 Recipient resolution (v0.2 defaults)

- `PrimaryContact` → `lender.Contacts.First(c => c.IsPrimary).Email`. If no primary, throw `WorkflowException("Lender has no primary contact; add one before generating an email.")`.
- `TechContacts` → all contacts with `Role == ContactRole.TechContact`. Empty → throw with a parallel message.
- `Custom` → no recipients pre-populated; user fills `To` in the composer.

In all cases the composer lets the user freely edit `To` and `Cc` before approving; `RecipientStrategy` is a seed default, not a constraint.

### 5.4 DI registration

In `Program.cs`, alongside the existing `WorkflowService` registration:

```csharp
builder.Services.AddSingleton<ITemplateRegistry, JsonTemplateRegistry>();
builder.Services.AddSingleton<ITemplateRenderer, HandlebarsTemplateRenderer>();
builder.Services.AddScoped<EmailService>();
```

### 5.5 mailto: length

RFC 2368 has no hard length cap, but Outlook / Windows / Edge truncate somewhere between 2 KB and 32 KB depending on configuration. v0.2 does not enforce a body-length limit in code; the composer shows a Pico-styled hint when `Body.Length > 2000` reminding the user that long URLs may truncate. A `.eml` fallback for long bodies is deferred to v0.3.

---

## 6. UI surface

### 6.1 Detail page — Generate-email dropdown per step

Inside each open step's action cell on `Pages/Lenders/Detail.cshtml`, a fourth `<details>` block sits alongside Complete / Block / Note:

```html
<details style="display:inline">
  <summary role="button" class="secondary outline">Email</summary>
  <form method="post" asp-page-handler="GenerateEmail" asp-route-id="@Model.Lender.Id">
    <input type="hidden" name="runId" value="@run.Id" />
    <input type="hidden" name="stepId" value="@s.Id" />
    <select name="templateKey" required>
      <option value="" disabled selected>Choose template…</option>
      @foreach (var t in Model.TemplatesFor(run))
      {
        <option value="@t.Key">@t.Label</option>
      }
    </select>
    <button type="submit">Generate</button>
  </form>
</details>
```

`DetailModel` gains a constructor parameter `EmailService _email`, an `IReadOnlyList<TemplateDescriptor> TemplatesFor(OnboardingRun run) => _email.TemplatesForRun(run)` projection used in the view, and a new handler:

```csharp
public async Task<IActionResult> OnPostGenerateEmailAsync(Guid id, Guid runId, Guid stepId, string templateKey)
    => await Run(id, async () =>
    {
        var draft = await _email.GenerateDraftAsync(runId, stepId, templateKey);
        return RedirectToPage("EmailDraft", new { id = draft.Id, lenderId = id });
    });
```

The existing `Run(Guid id, Func<Task> action)` helper is generalized to `Run<TResult>(Guid id, Func<Task<TResult>> action)` so the success path can return a custom redirect, while the `WorkflowException` path still redirects back to Detail with the error in `TempData`.

### 6.2 Detail page — Recent emails card

A new `<article>` rendered once per run (between the steps table and the Promote button) lists the last 10 drafts most-recent-first. Loaded once in `OnGetAsync` into `Dictionary<Guid, List<EmailDraft>>` keyed by run id (so we don't re-query inside the env loop):

```html
<h4>Recent emails</h4>
@if (Model.DraftsFor(run).Count == 0) { <small>No drafts yet.</small> }
else
{
  <ul>
  @foreach (var d in Model.DraftsFor(run))
  {
    <li>
      <a asp-page="EmailDraft" asp-route-id="@d.Id" asp-route-lenderId="@Model.Lender.Id">@d.Subject</a>
      — @d.Status @(d.Status == DraftStatus.Approved ? $"({d.ApprovedUtc:yyyy-MM-dd HH:mm} UTC)" : "")
      <small> · @d.TemplateKey · created @d.CreatedUtc.ToString("yyyy-MM-dd HH:mm") UTC</small>
    </li>
  }
  </ul>
}
```

### 6.3 New page — Pages/Lenders/EmailDraft.cshtml(.cs)

URL: `/Lenders/EmailDraft?id={draftId}&lenderId={lenderId}`. Single composer page.

**Page model**:

```csharp
public class EmailDraftModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly EmailService _svc;
    public EmailDraftModel(AppDbContext db, EmailService svc) { _db = db; _svc = svc; }

    public EmailDraft Draft { get; private set; } = null!;
    public Guid LenderId { get; private set; }

    [BindProperty] public string Subject { get; set; } = "";
    [BindProperty] public string Body    { get; set; } = "";
    [BindProperty] public string ToCsv   { get; set; } = "";
    [BindProperty] public string CcCsv   { get; set; } = "";

    public async Task<IActionResult> OnGetAsync(Guid id, Guid lenderId);
    public async Task<IActionResult> OnPostSaveAsync(Guid id, Guid lenderId);
    public async Task<IActionResult> OnPostApproveAsync(Guid id, Guid lenderId);
    public async Task<IActionResult> OnPostDismissAsync(Guid id, Guid lenderId);
}
```

`OnPostApproveAsync` is the only handler that doesn't redirect back to itself; on success it returns `Redirect(mailtoUrl)` (a 302 to `mailto:...`). The browser hands off to the OS mail client. On `WorkflowException`, message goes to `TempData["Error"]` and the page reloads in place.

**View**:
- When `Draft.Status == Draft`: editable `<input>`/`<textarea>` for `To`, `Cc`, `Subject`, `Body`. Save / Approve / Dismiss buttons.
- When `Draft.Status == Approved`: read-only summary with `Approved at: …`, body in a collapsed `<details>`. Only Dismiss is available.
- When `Draft.Status == Dismissed`: read-only summary, no actions.
- A Pico-styled `<small>` warning appears if `Body.Length > 2000`.

No JavaScript. Saving is explicit (the Save button); the Approve button operates on the persisted state, not the unsaved form, so the page tells the user to Save first if they have unsaved edits. (We surface this by always re-loading `Subject` / `Body` / `ToCsv` / `CcCsv` from the DB on every GET, so a user who navigates away and back sees the last saved version.)

### 6.4 Dashboard

No structural change on `Pages/Index.cshtml`. A draft count column is a v0.3 enhancement.

---

## 7. Error handling

Error model is consistent with v0.1-spine: domain throws `WorkflowException`, service propagates, page handlers catch and either set `TempData["Error"]` (for redirects) or `ModelState.AddModelError(string.Empty, msg)` (for form re-renders).

| Where | Failure | Surface |
|---|---|---|
| Detail page Generate dropdown | Unknown template, wrong env, missing required placeholder, missing primary contact | `WorkflowException` → caught by `DetailModel.Run` helper → `TempData["Error"]` → redirect back to Detail with message above article. Draft not persisted. |
| EmailDraft page Save | Empty subject or empty `To` | `WorkflowException` → `TempData["Error"]` → form re-renders. `[BindProperty]` values survive so the user doesn't retype. |
| EmailDraft page Edit/Approve | Status is already `Approved` or `Dismissed` | `WorkflowException("Only Draft emails can be edited.")` / similar. Defensive; UI hides buttons but covers tab-back/double-submit. |
| Approve handler | `mailto:` handoff | Cannot be observed. Draft is `Approved` regardless of whether the OS routed the URL. If user has no mail client, they navigate back and see the locked Approved view; the body is in a `<details>` they can copy/paste. |
| Anywhere | DB / framework exception | Not caught. 500s like v0.1-spine. |

**Concurrency.** v0.1-spine has no rowversion / If-Match. Two browser tabs editing the same draft are last-write-wins. Acceptable for a single-user internal tool; revisited if Auth + multiple staff lands.

---

## 8. Testing

Mirrors the v0.1-spine pattern (unit tests + one HTTP-aware happy path). Suite count goes from 9 → ~21.

### 8.1 New test files

| File | Coverage |
|---|---|
| `tests/EdcTracker.Tests/EmailDraftTests.cs` | Domain invariants: `Create_rejects_empty_subject`, `Create_rejects_empty_to`, `Edit_throws_when_status_is_Approved`, `Approve_sets_ApprovedUtc_and_status`, `Dismiss_is_idempotent`. |
| `tests/EdcTracker.Tests/HandlebarsTemplateRendererTests.cs` | `Render_substitutes_lender_name`, `Render_throws_when_referenced_placeholder_is_null`, `Render_supports_if_blocks`, `Render_caches_compiled_template`. |
| `tests/EdcTracker.Tests/TemplateRegistryTests.cs` | `Loads_seven_templates_from_manifest`, `Filters_by_environment` (UAT-only template absent for Production runs), `Get_returns_null_for_unknown_key`. |
| `tests/EdcTracker.Tests/EmailServiceTests.cs` | Integration via the existing `NewDb(out path)` SQLite helper. `Generate_walk_uat_then_generate_credentials_intro_and_approve` (full generate → edit → approve → mailto: URL). `Generate_throws_when_lender_has_no_primary_contact`. |
| `tests/EdcTracker.Tests/EmailDraftPageTests.cs` | `WebApplicationFactory<Program>` (the `partial class Program {}` shim already exists). POST generate → follow redirect → assert EmailDraft page returns 200 with expected subject. POST approve → assert response is 302 with `Location` starting with `mailto:`. Only test that needs the WebApplicationFactory. |

### 8.2 Coverage matrix vs. requirements

| Requirement | Covered by |
|---|---|
| Subject required | `EmailDraftTests.Create_rejects_empty_subject` |
| ≥1 recipient required | `EmailDraftTests.Create_rejects_empty_to` |
| Status state machine | `EmailDraftTests.Edit_throws_when_status_is_Approved`, `Approve_sets_…`, `Dismiss_is_idempotent` |
| Template loading from manifest + .hbs | `TemplateRegistryTests.Loads_seven_templates_from_manifest` |
| Environment filtering | `TemplateRegistryTests.Filters_by_environment` |
| Placeholder substitution | `HandlebarsTemplateRendererTests.Render_substitutes_lender_name` |
| Missing-placeholder guard | `HandlebarsTemplateRendererTests.Render_throws_when_referenced_placeholder_is_null` |
| Compile caching | `HandlebarsTemplateRendererTests.Render_caches_compiled_template` |
| End-to-end generate → approve → mailto: | `EmailServiceTests.Generate_walk_uat_…`, `EmailDraftPageTests` |
| No primary contact rejection | `EmailServiceTests.Generate_throws_when_lender_has_no_primary_contact` |
| URL encoding in mailto: | covered by the page test's `Location` assertion |
| Subject/Body/To/Cc round-trip through page | `EmailDraftPageTests` |

No browser-driven test for v0.2.

---

## 9. Open content work (not coded; written during implementation)

The seven `.hbs` template bodies are content, not code. The implementation plan will include first-pass drafts for each. You will edit them to your firm's voice during implementation. They are not part of the design; they are part of the build.

Suggested first-pass starting structure (per template):
- One-line greeting using `{{contact.firstName}}` (with a fallback `{{#if contact.firstName}}…{{else}}team{{/if}}`).
- One short paragraph stating the ask / status / next step.
- One bullet list of what's needed from the lender (where applicable).
- One-line sign-off using `{{senderName}}`.

---

## 10. Out-of-scope: explicit deferrals (so they don't sneak back in)

These items appeared in the v1.1 PDF's email section and are *intentionally absent* from v0.2. They are deferred to keep the slice small and testable.

| Deferred | Reason |
|---|---|
| Microsoft Graph send | OAuth app registration + token management + consent flow is bigger than the rest of v0.2 combined. v0.3 if/when actually needed. |
| `.eml` download fallback | Only matters once attachments or >2 KB bodies are a real pain point. |
| LLM polish pass | User chose templates-only. Reintroducing later is a per-template flag + an API key + a render-pipeline insertion. |
| Auto-generate on step entry | Domain events / handlers are a separate architectural commitment. Manual button proves the rest of the stack first. |
| Admin UI for editing templates | No Admin role exists in v0.1-spine. Files in source control work fine for a single-developer tool. |
| Recipient strategy beyond seed default | The composer's freely-editable `To`/`Cc` already covers "I want to send to someone else." |
| Body validation (email format, length) | YAGNI for v0.2. Last-mile validation is the user's mail client. |
| Optimistic concurrency on drafts | v0.1-spine doesn't have rowversion anywhere. Single user. |
| Dashboard draft count | Cosmetic. v0.3 enhancement once there are enough drafts to care. |

---

## 11. Migration / deployment notes

- New NuGet dependency: `HandlebarsDotNet` (latest stable). Added to `MortgageLaw.EdcTracker.csproj` only.
- New EF migration: `AddEmailDrafts`. Applies on startup. SQLite file at `./data/edc-tracker.db` (existing).
- Templates ship inside the assembly as `<EmbeddedResource>`. No new files to deploy alongside the binary.
- No `appsettings.json` changes.
- No tag in v0.2 specifically; we cut a `v0.2-emails` tag after the implementation plan completes and tests are green.

---

## 12. Self-review (for the spec author)

- **Placeholder scan:** zero TBD / TODO. The seven template *bodies* are noted as content work, but the *file names, keys, environments, recipient strategies, and subject lines* are fixed in §3.1.
- **Internal consistency:** the data model (§4) matches the service contract (§5) matches the UI handlers (§6) matches the test plan (§8). The "no Sent status" decision is consistent across §4.1, §5.2, §6.3, §10.
- **Scope:** focused enough for a single implementation plan, sized roughly the same as Tasks 5–8 of the original v1 plan.
- **Ambiguity:** the one ambiguity worth calling out is auto-mapping `WorkflowStep.TemplateStepKey → email template key`. §3.4 makes it explicit: **no auto-mapping in v0.2.** User picks from a filtered dropdown.
