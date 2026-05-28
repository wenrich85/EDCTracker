# Email Drafts (v0.2) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add a working "Generate, edit, approve" email-draft flow to v0.1-spine: seven file-based Handlebars templates, manual per-step button on the lender detail page, persisted `EmailDraft` rows (Draft / Approved / Dismissed), and `mailto:` send via 302 redirect.

**Architecture:** Extend v0.1-spine in place. One new `EmailService` sibling of `WorkflowService`, three small DI-registered collaborators (template registry, template renderer, mailto: builder), one new aggregate (`EmailDraft`), one EF migration, one new Razor page (composer), small surgical changes to `Detail.cshtml(.cs)`. No React, no auth, no background jobs.

**Tech Stack:** .NET 9, ASP.NET Core Razor Pages, EF Core 9 + SQLite, Pico.css, xUnit + FluentAssertions, **NEW: HandlebarsDotNet 2.1.6, Microsoft.AspNetCore.Mvc.Testing 9.0.0** (test project only).

Spec: `docs/superpowers/specs/2026-05-28-email-drafts-design.md`.

Branch is `master` (consistent with v0.1-spine). All commits use targeted `git add` to avoid `.claude/`, `run.*.log`, and the SQLite DB.

---

### Task 1: EmailDraft aggregate + DraftStatus enum (TDD)

**Files:**
- Create: `MortgageLaw.EdcTracker/Models/EmailDraft.cs`
- Create: `tests/EdcTracker.Tests/EmailDraftTests.cs`

- [ ] **Step 1: Write the failing tests**

Create `tests/EdcTracker.Tests/EmailDraftTests.cs`:

```csharp
using FluentAssertions;
using MortgageLaw.EdcTracker.Models;
using Xunit;

namespace EdcTracker.Tests;

public class EmailDraftTests
{
    private static EmailDraft NewDraft() =>
        EmailDraft.Create(System.Guid.NewGuid(), null, "request_credentials_intro",
            subject: "Hi", body: "body", toCsv: "a@b.test", ccCsv: "");

    [Fact]
    public void Create_rejects_empty_subject()
    {
        var act = () => EmailDraft.Create(System.Guid.NewGuid(), null, "k", "", "b", "a@b.test", "");
        act.Should().Throw<WorkflowException>().WithMessage("*Subject*");
    }

    [Fact]
    public void Create_rejects_empty_to()
    {
        var act = () => EmailDraft.Create(System.Guid.NewGuid(), null, "k", "s", "b", "  ", "");
        act.Should().Throw<WorkflowException>().WithMessage("*recipient*");
    }

    [Fact]
    public void Edit_throws_when_status_is_Approved()
    {
        var d = NewDraft();
        d.Approve();
        var act = () => d.Edit("s2", "b2", "x@y.test", "");
        act.Should().Throw<WorkflowException>().WithMessage("*Draft*");
    }

    [Fact]
    public void Approve_sets_ApprovedUtc_and_status()
    {
        var d = NewDraft();
        d.Status.Should().Be(DraftStatus.Draft);
        d.Approve();
        d.Status.Should().Be(DraftStatus.Approved);
        d.ApprovedUtc.Should().NotBeNull();
    }

    [Fact]
    public void Dismiss_is_idempotent()
    {
        var d = NewDraft();
        d.Dismiss();
        d.Status.Should().Be(DraftStatus.Dismissed);
        var firstUtc = d.DismissedUtc;
        d.Dismiss();
        d.Status.Should().Be(DraftStatus.Dismissed);
        d.DismissedUtc.Should().Be(firstUtc);
    }
}
```

- [ ] **Step 2: Run to verify they fail**

Run from `C:\Users\Wendell.Richards\Documents\Claude\Projects\EDC Integration`: `dotnet build`
Expected: compile errors — `EmailDraft` doesn't exist yet.

- [ ] **Step 3: Implement `Models/EmailDraft.cs`**

Create `MortgageLaw.EdcTracker/Models/EmailDraft.cs`:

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
        string subject, string body, string toCsv, string ccCsv)
    {
        if (string.IsNullOrWhiteSpace(subject)) throw new WorkflowException("Subject is required.");
        if (string.IsNullOrWhiteSpace(toCsv)) throw new WorkflowException("At least one recipient is required.");
        return new EmailDraft
        {
            OnboardingRunId = runId,
            WorkflowStepId = stepId,
            TemplateKey = templateKey,
            Subject = subject.Trim(),
            Body = body,
            ToCsv = toCsv.Trim(),
            CcCsv = ccCsv.Trim()
        };
    }

    public void Edit(string subject, string body, string toCsv, string ccCsv)
    {
        if (Status != DraftStatus.Draft) throw new WorkflowException("Only Draft emails can be edited.");
        if (string.IsNullOrWhiteSpace(subject)) throw new WorkflowException("Subject is required.");
        if (string.IsNullOrWhiteSpace(toCsv)) throw new WorkflowException("At least one recipient is required.");
        Subject = subject.Trim();
        Body = body;
        ToCsv = toCsv.Trim();
        CcCsv = ccCsv.Trim();
    }

    public void Approve()
    {
        if (Status != DraftStatus.Draft) throw new WorkflowException($"Cannot approve a {Status} email.");
        Status = DraftStatus.Approved;
        ApprovedUtc = DateTime.UtcNow;
    }

    public void Dismiss()
    {
        if (Status == DraftStatus.Dismissed) return;
        Status = DraftStatus.Dismissed;
        DismissedUtc = DateTime.UtcNow;
    }
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test`
Expected: 14/14 passing (9 prior + 5 new).

- [ ] **Step 5: Commit**

```bash
git add MortgageLaw.EdcTracker/Models/EmailDraft.cs tests/EdcTracker.Tests/EmailDraftTests.cs
git commit -m "feat: EmailDraft aggregate + DraftStatus enum"
```

---

### Task 2: EF Core mapping + AddEmailDrafts migration

**Files:**
- Modify: `MortgageLaw.EdcTracker/Data/AppDbContext.cs`
- Create: `MortgageLaw.EdcTracker/Migrations/{timestamp}_AddEmailDrafts.cs` (generated)
- Create: `MortgageLaw.EdcTracker/Migrations/{timestamp}_AddEmailDrafts.Designer.cs` (generated)
- Modify: `MortgageLaw.EdcTracker/Migrations/AppDbContextModelSnapshot.cs` (generated)

- [ ] **Step 1: Add the `DbSet` and indexes to `AppDbContext.cs`**

In `MortgageLaw.EdcTracker/Data/AppDbContext.cs`:

Add this property next to the other `DbSet` declarations:
```csharp
public DbSet<EmailDraft> EmailDrafts => Set<EmailDraft>();
```

In `OnModelCreating`, insert this block *before* the `foreach (var entity in b.Model.GetEntityTypes())` convention loop:
```csharp
b.Entity<EmailDraft>(e =>
{
    e.HasIndex(x => new { x.OnboardingRunId, x.CreatedUtc });
    e.HasIndex(x => new { x.OnboardingRunId, x.Status });
    e.HasOne<OnboardingRun>().WithMany().HasForeignKey(x => x.OnboardingRunId).OnDelete(DeleteBehavior.Cascade);
    e.HasOne<WorkflowStep>().WithMany().HasForeignKey(x => x.WorkflowStepId).OnDelete(DeleteBehavior.NoAction);
});
```

The existing `ValueGenerated.Never` + enum-as-string convention loop picks up `EmailDraft.Id` and `DraftStatus` automatically — no per-entity overrides needed.

- [ ] **Step 2: Build to verify**

Run: `dotnet build`
Expected: `Build succeeded` with 0 errors.

- [ ] **Step 3: Generate the migration**

Run: `dotnet tool run dotnet-ef migrations add AddEmailDrafts --project MortgageLaw.EdcTracker`
Expected: three files created under `MortgageLaw.EdcTracker/Migrations/`: `{timestamp}_AddEmailDrafts.cs`, `{timestamp}_AddEmailDrafts.Designer.cs`, and an updated `AppDbContextModelSnapshot.cs`. Build still succeeds.

- [ ] **Step 4: Sanity-check the generated migration**

Open `MortgageLaw.EdcTracker/Migrations/{timestamp}_AddEmailDrafts.cs` and confirm:
- `Up()` creates a `EmailDrafts` table with columns matching the entity (`Id`, `OnboardingRunId`, `WorkflowStepId`, `TemplateKey`, `Subject`, `Body`, `ToCsv`, `CcCsv`, `Status`, `CreatedUtc`, `ApprovedUtc`, `DismissedUtc`).
- Two indexes named `IX_EmailDrafts_OnboardingRunId_CreatedUtc` and `IX_EmailDrafts_OnboardingRunId_Status`.
- Foreign keys to `Runs` (cascade) and `Steps` (no action).
- No tables other than `EmailDrafts` are modified.

If the migration touches other tables (it shouldn't), STOP and report BLOCKED — something has drifted in `AppDbContext`.

- [ ] **Step 5: Run tests to confirm nothing broke**

Run: `dotnet test`
Expected: 14/14 passing. The `HappyPathTests` integration test creates a fresh SQLite DB and applies all migrations including the new one; if it passes, the migration is valid.

- [ ] **Step 6: Commit**

```bash
git add MortgageLaw.EdcTracker/Data/AppDbContext.cs MortgageLaw.EdcTracker/Migrations/
git commit -m "feat: EF mapping + AddEmailDrafts migration"
```

---

### Task 3: Template files + manifest + TemplateRegistry

**Files:**
- Create: `MortgageLaw.EdcTracker/EmailTemplates/templates.json`
- Create: `MortgageLaw.EdcTracker/EmailTemplates/request_credentials_intro.hbs`
- Create: `MortgageLaw.EdcTracker/EmailTemplates/persona_setup_instructions.hbs`
- Create: `MortgageLaw.EdcTracker/EmailTemplates/test_loan_request.hbs`
- Create: `MortgageLaw.EdcTracker/EmailTemplates/form_delivery.hbs`
- Create: `MortgageLaw.EdcTracker/EmailTemplates/uat_signoff.hbs`
- Create: `MortgageLaw.EdcTracker/EmailTemplates/prod_kickoff.hbs`
- Create: `MortgageLaw.EdcTracker/EmailTemplates/weekly_status_update.hbs`
- Create: `MortgageLaw.EdcTracker/Services/DraftContext.cs` (records + enums + descriptor)
- Create: `MortgageLaw.EdcTracker/Services/ITemplateRegistry.cs`
- Create: `MortgageLaw.EdcTracker/Services/JsonTemplateRegistry.cs`
- Create: `tests/EdcTracker.Tests/TemplateRegistryTests.cs`
- Modify: `MortgageLaw.EdcTracker/MortgageLaw.EdcTracker.csproj` (mark templates as `<EmbeddedResource>`)

> **Heads up:** the seven `.hbs` bodies below are first-pass content meant to be sane defaults. You (Wendell) should edit them in a follow-up commit to match your firm's voice before sending real emails. Don't try to polish them now — get the plumbing green first.

- [ ] **Step 1: Create the seven template files**

Create `MortgageLaw.EdcTracker/EmailTemplates/request_credentials_intro.hbs`:
```
Hi {{contact.firstName}},

We're ready to begin the Encompass EDC UAT onboarding for {{lender.name}}.

To get started, please request UAT credentials for our Encompass Developer Connect application via the Encompass Marketplace:

- Log in to your Encompass Marketplace admin portal
- Locate the "Mortgage Law EDC" application
- Approve it for UAT access
- Send us the Client ID, Client Secret, and your Encompass instance ID

Once we receive those, we'll validate the connection and walk through the next steps for persona setup.

Reply here if you have any questions or run into trouble in the marketplace flow.

Thanks,
{{senderName}}
```

Create `MortgageLaw.EdcTracker/EmailTemplates/persona_setup_instructions.hbs`:
```
Hi {{contact.firstName}},

Credentials received and validated — token acquisition for {{lender.name}} ({{env}}) is working.

Next step: we need a dedicated persona and API user in your Encompass {{env}} environment for our integration. Please create:

- Persona name: ml-edc-integration
- API user with the persona attached
- Required permissions: read loans, write to eFolder

Once the persona and API user are created, reply with the user name and we'll continue.

Thanks,
{{senderName}}
```

Create `MortgageLaw.EdcTracker/EmailTemplates/test_loan_request.hbs`:
```
Hi {{contact.firstName}},

Persona setup confirmed for {{lender.name}} ({{env}}).

For the next step, we need a test loan in your Encompass {{env}} environment so we can validate the data pull. Please:

- Pick or create a loan record we can use for integration testing
- Reply with the loan number

We'll pull loan data and documents and confirm the round-trip works.

Thanks,
{{senderName}}
```

Create `MortgageLaw.EdcTracker/EmailTemplates/form_delivery.hbs`:
```
Hi {{contact.firstName}},

The custom order form package for {{lender.name}} ({{env}}) is ready.

The .empkg file is attached separately (or linked below). To install:

1. Open Encompass Admin in your {{env}} environment
2. Navigate to Form Builder
3. Import the .empkg file
4. Publish to your users

Once installed, please send a loan through the new form and we'll confirm receipt on our end.

Thanks,
{{senderName}}
```

Create `MortgageLaw.EdcTracker/EmailTemplates/uat_signoff.hbs`:
```
Hi {{contact.firstName}},

UAT for {{lender.name}} is complete. All 14 steps verified end-to-end:

- Credentials validated, persona created
- Test loan pulled and documents returned
- Custom form delivered, installed, and round-tripped successfully
- Loan received and processed in ML5

Confirming we're ready to begin Production onboarding when you are. Reply here to schedule the kickoff.

Thanks,
{{senderName}}
```

Create `MortgageLaw.EdcTracker/EmailTemplates/prod_kickoff.hbs`:
```
Hi {{contact.firstName}},

Starting Production onboarding for {{lender.name}}.

UAT is complete and signed off — we're now switching to the {{env}} environment. The flow mirrors UAT but uses your Production Encompass credentials, and the form package we built together gets imported (no rebuild needed).

I'll be in touch with the first ask shortly. Reply here if you have questions.

Thanks,
{{senderName}}
```

Create `MortgageLaw.EdcTracker/EmailTemplates/weekly_status_update.hbs`:
```
Hi {{contact.firstName}},

Weekly status for the {{lender.name}} ({{env}}) onboarding:

Current step: #{{run.currentStepNumber}} - {{step.displayName}}
Owner: {{step.ownerRole}}
Run status: {{run.status}}
{{#if step.blockerReason}}Blocker: {{step.blockerReason}}{{/if}}

{{#if step.blockerReason}}We're held up here - happy to jump on a call to unblock.{{else}}On track.{{/if}}

Let me know if anything's changed on your end.

Thanks,
{{senderName}}
```

- [ ] **Step 2: Create the manifest `templates.json`**

Create `MortgageLaw.EdcTracker/EmailTemplates/templates.json`:
```json
[
  {
    "key": "request_credentials_intro",
    "file": "request_credentials_intro.hbs",
    "environment": "UAT",
    "subject": "Encompass UAT credentials request for {{lender.name}}",
    "recipientStrategy": "PrimaryContact",
    "label": "Request credentials intro (UAT)"
  },
  {
    "key": "persona_setup_instructions",
    "file": "persona_setup_instructions.hbs",
    "environment": null,
    "subject": "Persona / API user setup for {{lender.name}} ({{env}})",
    "recipientStrategy": "PrimaryContact",
    "label": "Persona setup instructions"
  },
  {
    "key": "test_loan_request",
    "file": "test_loan_request.hbs",
    "environment": null,
    "subject": "Test loan number for {{lender.name}} ({{env}})",
    "recipientStrategy": "PrimaryContact",
    "label": "Test loan request"
  },
  {
    "key": "form_delivery",
    "file": "form_delivery.hbs",
    "environment": null,
    "subject": "Custom form package ready for {{lender.name}}",
    "recipientStrategy": "PrimaryContact",
    "label": "Form delivery"
  },
  {
    "key": "uat_signoff",
    "file": "uat_signoff.hbs",
    "environment": "UAT",
    "subject": "UAT sign-off for {{lender.name}}",
    "recipientStrategy": "PrimaryContact",
    "label": "UAT sign-off"
  },
  {
    "key": "prod_kickoff",
    "file": "prod_kickoff.hbs",
    "environment": "Production",
    "subject": "Production onboarding kickoff for {{lender.name}}",
    "recipientStrategy": "PrimaryContact",
    "label": "Production kickoff"
  },
  {
    "key": "weekly_status_update",
    "file": "weekly_status_update.hbs",
    "environment": null,
    "subject": "Status update - {{lender.name}} ({{env}})",
    "recipientStrategy": "PrimaryContact",
    "label": "Weekly status update"
  }
]
```

- [ ] **Step 3: Mark templates as `<EmbeddedResource>`**

In `MortgageLaw.EdcTracker/MortgageLaw.EdcTracker.csproj`, add a new `<ItemGroup>` before the closing `</Project>`:
```xml
  <ItemGroup>
    <EmbeddedResource Include="EmailTemplates\**\*.hbs" />
    <EmbeddedResource Include="EmailTemplates\templates.json" />
  </ItemGroup>
```

- [ ] **Step 4: Create `Services/DraftContext.cs`** (records + enums + descriptor)

Create `MortgageLaw.EdcTracker/Services/DraftContext.cs`:
```csharp
using MortgageLaw.EdcTracker.Models;

namespace MortgageLaw.EdcTracker.Services;

public enum RecipientStrategy { PrimaryContact = 1, TechContacts = 2, Custom = 3 }

public record TemplateDescriptor(
    string Key,
    string SubjectTemplate,
    string BodyTemplate,
    EnvironmentType? Environment,
    RecipientStrategy RecipientStrategy,
    string Label);

public record DraftLender(string Name, string Slug, string Status);
public record DraftContact(string FullName, string FirstName, string Email, string Role);
public record DraftRun(string Status, DateTime? StartedUtc, int CurrentStepNumber);
public record DraftStep(string Key, string DisplayName, string OwnerRole, string? BlockerReason);

public record DraftContext(
    DraftLender Lender,
    DraftContact Contact,
    string Env,
    DraftRun Run,
    DraftStep? Step,
    DateTime NowUtc,
    string SenderName);
```

- [ ] **Step 5: Create `Services/ITemplateRegistry.cs`**

Create `MortgageLaw.EdcTracker/Services/ITemplateRegistry.cs`:
```csharp
namespace MortgageLaw.EdcTracker.Services;

public interface ITemplateRegistry
{
    IReadOnlyList<TemplateDescriptor> All();
    TemplateDescriptor? Get(string key);
}
```

- [ ] **Step 6: Write the registry tests**

Create `tests/EdcTracker.Tests/TemplateRegistryTests.cs`:
```csharp
using FluentAssertions;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class TemplateRegistryTests
{
    private static ITemplateRegistry NewRegistry() => new JsonTemplateRegistry();

    [Fact]
    public void Loads_seven_templates_from_manifest()
    {
        var reg = NewRegistry();
        reg.All().Should().HaveCount(7);
        reg.All().Select(t => t.Key).Should().Contain(new[] {
            "request_credentials_intro", "persona_setup_instructions", "test_loan_request",
            "form_delivery", "uat_signoff", "prod_kickoff", "weekly_status_update"
        });
    }

    [Fact]
    public void Filters_by_environment_is_visible_via_descriptors()
    {
        var reg = NewRegistry();
        reg.Get("request_credentials_intro")!.Environment.Should().Be(EnvironmentType.UAT);
        reg.Get("prod_kickoff")!.Environment.Should().Be(EnvironmentType.Production);
        reg.Get("persona_setup_instructions")!.Environment.Should().BeNull();
    }

    [Fact]
    public void Get_returns_null_for_unknown_key()
    {
        var reg = NewRegistry();
        reg.Get("does_not_exist").Should().BeNull();
    }
}
```

- [ ] **Step 7: Implement `JsonTemplateRegistry`**

Create `MortgageLaw.EdcTracker/Services/JsonTemplateRegistry.cs`:
```csharp
using System.Reflection;
using System.Text.Json;
using MortgageLaw.EdcTracker.Models;

namespace MortgageLaw.EdcTracker.Services;

public class JsonTemplateRegistry : ITemplateRegistry
{
    private readonly Dictionary<string, TemplateDescriptor> _byKey;

    public JsonTemplateRegistry()
    {
        var asm = typeof(JsonTemplateRegistry).Assembly;
        var manifestName = FindResource(asm, "EmailTemplates.templates.json")
            ?? throw new InvalidOperationException("Embedded resource EmailTemplates/templates.json not found.");

        using var manifestStream = asm.GetManifestResourceStream(manifestName)!;
        var manifestEntries = JsonSerializer.Deserialize<List<ManifestEntry>>(manifestStream,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException("templates.json failed to deserialize.");

        _byKey = new(StringComparer.Ordinal);
        foreach (var entry in manifestEntries)
        {
            var bodyResource = FindResource(asm, "EmailTemplates." + entry.File)
                ?? throw new InvalidOperationException($"Template body '{entry.File}' not found as embedded resource.");
            using var stream = asm.GetManifestResourceStream(bodyResource)!;
            using var reader = new StreamReader(stream);
            var body = reader.ReadToEnd();

            EnvironmentType? env = entry.Environment switch
            {
                "UAT" => EnvironmentType.UAT,
                "Production" => EnvironmentType.Production,
                null or "" => null,
                _ => throw new InvalidOperationException($"Unknown environment '{entry.Environment}' for template '{entry.Key}'.")
            };
            var strategy = Enum.Parse<RecipientStrategy>(entry.RecipientStrategy);

            _byKey[entry.Key] = new TemplateDescriptor(entry.Key, entry.Subject, body, env, strategy, entry.Label);
        }
    }

    public IReadOnlyList<TemplateDescriptor> All() => _byKey.Values.ToList();
    public TemplateDescriptor? Get(string key) => _byKey.TryGetValue(key, out var d) ? d : null;

    private static string? FindResource(Assembly asm, string suffix) =>
        asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(suffix, StringComparison.Ordinal));

    private record ManifestEntry(string Key, string File, string? Environment, string Subject,
        string RecipientStrategy, string Label);
}
```

- [ ] **Step 8: Build + run tests**

Run: `dotnet test`
Expected: 17/17 passing (14 prior + 3 new).

If a registry test fails with "Embedded resource ... not found", verify the `<EmbeddedResource>` glob in the csproj matches the files on disk and that the file names use `\` separators on Windows.

- [ ] **Step 9: Commit**

```bash
git add MortgageLaw.EdcTracker/EmailTemplates/ MortgageLaw.EdcTracker/Services/ITemplateRegistry.cs MortgageLaw.EdcTracker/Services/JsonTemplateRegistry.cs MortgageLaw.EdcTracker/Services/DraftContext.cs MortgageLaw.EdcTracker/MortgageLaw.EdcTracker.csproj tests/EdcTracker.Tests/TemplateRegistryTests.cs
git commit -m "feat: email templates + JsonTemplateRegistry"
```

---

### Task 4: HandlebarsTemplateRenderer

**Files:**
- Modify: `MortgageLaw.EdcTracker/MortgageLaw.EdcTracker.csproj` (add HandlebarsDotNet)
- Create: `MortgageLaw.EdcTracker/Services/ITemplateRenderer.cs`
- Create: `MortgageLaw.EdcTracker/Services/HandlebarsTemplateRenderer.cs`
- Create: `tests/EdcTracker.Tests/HandlebarsTemplateRendererTests.cs`

- [ ] **Step 1: Add the NuGet package**

Run: `dotnet add MortgageLaw.EdcTracker package Handlebars.Net -v 2.1.6`
Expected: package added under `<PackageReference>` in the csproj. Build still succeeds.

> Note: the NuGet package id is `Handlebars.Net` (the namespace is `HandlebarsDotNet`).

- [ ] **Step 2: Create `Services/ITemplateRenderer.cs`**

Create `MortgageLaw.EdcTracker/Services/ITemplateRenderer.cs`:
```csharp
namespace MortgageLaw.EdcTracker.Services;

public interface ITemplateRenderer
{
    string Render(string template, object context);
}
```

- [ ] **Step 3: Write the failing tests**

Create `tests/EdcTracker.Tests/HandlebarsTemplateRendererTests.cs`:
```csharp
using FluentAssertions;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class HandlebarsTemplateRendererTests
{
    private static object SimpleContext() => new
    {
        lender = new { name = "Acme" },
        step = new { blockerReason = (string?)null }
    };

    [Fact]
    public void Render_substitutes_lender_name()
    {
        var r = new HandlebarsTemplateRenderer();
        r.Render("Hi {{lender.name}}", SimpleContext()).Should().Be("Hi Acme");
    }

    [Fact]
    public void Render_throws_when_referenced_path_is_unknown()
    {
        var r = new HandlebarsTemplateRenderer();
        var act = () => r.Render("Hi {{lender.unknownField}}", SimpleContext());
        act.Should().Throw<WorkflowException>().WithMessage("*unknownField*");
    }

    [Fact]
    public void Render_supports_if_blocks()
    {
        var r = new HandlebarsTemplateRenderer();
        var ctxNoBlock = new { step = new { blockerReason = (string?)null } };
        var ctxBlock   = new { step = new { blockerReason = "waiting on lender" } };
        var template = "{{#if step.blockerReason}}Blocked: {{step.blockerReason}}{{else}}OK{{/if}}";
        r.Render(template, ctxNoBlock).Should().Be("OK");
        r.Render(template, ctxBlock).Should().Be("Blocked: waiting on lender");
    }

    [Fact]
    public void Render_caches_compiled_template()
    {
        var r = new HandlebarsTemplateRenderer();
        var t = "Hi {{lender.name}}";
        var c = SimpleContext();
        r.Render(t, c);
        r.Render(t, c);
        r.CompileCount.Should().Be(1);
    }
}
```

- [ ] **Step 4: Implement `HandlebarsTemplateRenderer`**

Create `MortgageLaw.EdcTracker/Services/HandlebarsTemplateRenderer.cs`:
```csharp
using System.Collections.Concurrent;
using HandlebarsDotNet;
using MortgageLaw.EdcTracker.Models;

namespace MortgageLaw.EdcTracker.Services;

public class HandlebarsTemplateRenderer : ITemplateRenderer
{
    private readonly IHandlebars _hb;
    private readonly ConcurrentDictionary<string, HandlebarsTemplate<object, object>> _cache = new();
    private int _compileCount;

    public int CompileCount => _compileCount;

    public HandlebarsTemplateRenderer()
    {
        _hb = Handlebars.Create();
        _hb.Configuration.ThrowOnUnresolvedBindingExpression = true;
        _hb.Configuration.UnresolvedBindingFormatter = "{{!path}}";
    }

    public string Render(string template, object context)
    {
        var compiled = _cache.GetOrAdd(template, t =>
        {
            Interlocked.Increment(ref _compileCount);
            return _hb.Compile(t);
        });
        try
        {
            return compiled(context);
        }
        catch (HandlebarsUndefinedBindingException ex)
        {
            throw new WorkflowException($"Cannot render: required placeholder '{ex.Path}' is missing or null.");
        }
    }
}
```

- [ ] **Step 5: Run tests**

Run: `dotnet test`
Expected: 21/21 passing (17 prior + 4 new).

If `HandlebarsUndefinedBindingException` doesn't exist in the installed version, check the actual API by running `dotnet list MortgageLaw.EdcTracker package` and consult the installed package's exceptions. The fallback is to catch the generic `Exception` from `compiled(context)` and rethrow as `WorkflowException` — but verify behavior with the test before doing that.

- [ ] **Step 6: Commit**

```bash
git add MortgageLaw.EdcTracker/MortgageLaw.EdcTracker.csproj MortgageLaw.EdcTracker/Services/ITemplateRenderer.cs MortgageLaw.EdcTracker/Services/HandlebarsTemplateRenderer.cs tests/EdcTracker.Tests/HandlebarsTemplateRendererTests.cs
git commit -m "feat: HandlebarsTemplateRenderer with unresolved-binding guard + compile cache"
```

---

### Task 5: MailtoBuilder

**Files:**
- Create: `MortgageLaw.EdcTracker/Services/MailtoBuilder.cs`

This is a pure static helper. No tests at this level; the page test in Task 9 verifies the redirect URL.

- [ ] **Step 1: Implement `Services/MailtoBuilder.cs`**

Create `MortgageLaw.EdcTracker/Services/MailtoBuilder.cs`:
```csharp
using MortgageLaw.EdcTracker.Models;

namespace MortgageLaw.EdcTracker.Services;

public static class MailtoBuilder
{
    public static string Build(EmailDraft draft)
    {
        var to = Uri.EscapeDataString(draft.ToCsv);
        var parts = new List<string>
        {
            "subject=" + Uri.EscapeDataString(draft.Subject),
            "body=" + Uri.EscapeDataString(draft.Body)
        };
        if (!string.IsNullOrWhiteSpace(draft.CcCsv))
            parts.Insert(0, "cc=" + Uri.EscapeDataString(draft.CcCsv));
        return $"mailto:{to}?{string.Join("&", parts)}";
    }
}
```

- [ ] **Step 2: Build to verify**

Run: `dotnet build`
Expected: `Build succeeded`.

- [ ] **Step 3: Commit**

```bash
git add MortgageLaw.EdcTracker/Services/MailtoBuilder.cs
git commit -m "feat: MailtoBuilder static helper"
```

---

### Task 6: EmailService + DI wiring

**Files:**
- Create: `MortgageLaw.EdcTracker/Services/EmailService.cs`
- Modify: `MortgageLaw.EdcTracker/Program.cs`
- Create: `tests/EdcTracker.Tests/EmailServiceTests.cs`

- [ ] **Step 1: Write the failing tests**

Create `tests/EdcTracker.Tests/EmailServiceTests.cs`:
```csharp
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class EmailServiceTests
{
    private static AppDbContext NewDb(out string path)
    {
        path = Path.Combine(Path.GetTempPath(), $"edc-email-{Guid.NewGuid():N}.db");
        var opts = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={path}").Options;
        var db = new AppDbContext(opts);
        db.Database.Migrate();
        DbSeeder.SeedAsync(db).GetAwaiter().GetResult();
        return db;
    }

    private static EmailService NewService(AppDbContext db) =>
        new(db, new JsonTemplateRegistry(), new HandlebarsTemplateRenderer());

    [Fact]
    public async Task Generate_walk_uat_then_generate_credentials_intro_and_approve()
    {
        using var db = NewDb(out var path);
        var wfsvc = new WorkflowService(db);
        var emailSvc = NewService(db);

        var lender = await wfsvc.CreateLenderAsync("Acme", $"acme-{Guid.NewGuid():N}"[..12],
            "Dana Lender", "dana@acme.test", startUat: true);
        var uat = await db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        var firstStep = uat.Steps.OrderBy(s => s.SequenceNumber).First();

        var draft = await emailSvc.GenerateDraftAsync(uat.Id, firstStep.Id, "request_credentials_intro");
        draft.Status.Should().Be(DraftStatus.Draft);
        draft.ToCsv.Should().Be("dana@acme.test");
        draft.Subject.Should().Contain("Acme");
        draft.Body.Should().Contain("Dana");

        await emailSvc.EditAsync(draft.Id, "Edited subject", draft.Body, draft.ToCsv, "");
        var mailto = await emailSvc.ApproveAndBuildMailtoAsync(draft.Id);

        mailto.Should().StartWith("mailto:dana%40acme.test");
        mailto.Should().Contain("subject=Edited%20subject");

        var reloaded = await db.EmailDrafts.FindAsync(draft.Id);
        reloaded!.Status.Should().Be(DraftStatus.Approved);
        reloaded.ApprovedUtc.Should().NotBeNull();

        db.Dispose();
        try { File.Delete(path); } catch { }
    }

    [Fact]
    public async Task Generate_throws_when_lender_has_no_primary_contact()
    {
        using var db = NewDb(out var path);
        var lender = LenderClient.Create("NoContacts", $"none-{Guid.NewGuid():N}"[..12]);
        db.Lenders.Add(lender);
        await db.SaveChangesAsync();

        var run = OnboardingRun.Create(lender.Id, EnvironmentType.UAT,
            (await db.Templates.FirstAsync(t => t.EnvironmentType == EnvironmentType.UAT)).Id, 1,
            new[] { ("k", "Step", OwnerRole.MortgageLaw) });
        run.Start();
        db.Runs.Add(run);
        await db.SaveChangesAsync();

        var emailSvc = NewService(db);
        var act = () => emailSvc.GenerateDraftAsync(run.Id, run.Steps.First().Id, "request_credentials_intro");
        await act.Should().ThrowAsync<WorkflowException>().WithMessage("*primary contact*");

        db.Dispose();
        try { File.Delete(path); } catch { }
    }
}
```

- [ ] **Step 2: Implement `Services/EmailService.cs`**

Create `MortgageLaw.EdcTracker/Services/EmailService.cs`:
```csharp
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;

namespace MortgageLaw.EdcTracker.Services;

public class EmailService
{
    private readonly AppDbContext _db;
    private readonly ITemplateRegistry _templates;
    private readonly ITemplateRenderer _renderer;
    private const string SenderName = "Mortgage Law EDC Team";

    public EmailService(AppDbContext db, ITemplateRegistry templates, ITemplateRenderer renderer)
    {
        _db = db;
        _templates = templates;
        _renderer = renderer;
    }

    public IReadOnlyList<TemplateDescriptor> TemplatesForRun(OnboardingRun run)
        => _templates.All()
            .Where(t => t.Environment is null || t.Environment == run.EnvironmentType)
            .OrderBy(t => t.Label)
            .ToList();

    public async Task<EmailDraft> GenerateDraftAsync(Guid runId, Guid? stepId, string templateKey)
    {
        var run = await _db.Runs.Include(r => r.Steps).FirstOrDefaultAsync(r => r.Id == runId)
            ?? throw new WorkflowException("Run not found.");
        var lender = await _db.Lenders.Include(l => l.Contacts).FirstOrDefaultAsync(l => l.Id == run.LenderClientId)
            ?? throw new WorkflowException("Lender not found.");

        var template = _templates.Get(templateKey)
            ?? throw new WorkflowException($"Unknown template '{templateKey}'.");
        if (template.Environment is not null && template.Environment != run.EnvironmentType)
            throw new WorkflowException($"Template '{templateKey}' is not valid for {run.EnvironmentType}.");

        var step = stepId is null ? null : run.Steps.FirstOrDefault(s => s.Id == stepId);

        var ctx = BuildContext(lender, run, step);
        var subject = _renderer.Render(template.SubjectTemplate, ctx);
        var body = _renderer.Render(template.BodyTemplate, ctx);
        var to = ResolveRecipients(template.RecipientStrategy, lender);

        var draft = EmailDraft.Create(run.Id, step?.Id, templateKey, subject, body, to, ccCsv: "");
        _db.EmailDrafts.Add(draft);
        await _db.SaveChangesAsync();
        return draft;
    }

    public async Task EditAsync(Guid draftId, string subject, string body, string toCsv, string ccCsv)
    {
        var draft = await _db.EmailDrafts.FindAsync(draftId)
            ?? throw new WorkflowException("Draft not found.");
        draft.Edit(subject, body, toCsv, ccCsv);
        await _db.SaveChangesAsync();
    }

    public async Task<string> ApproveAndBuildMailtoAsync(Guid draftId)
    {
        var draft = await _db.EmailDrafts.FindAsync(draftId)
            ?? throw new WorkflowException("Draft not found.");
        draft.Approve();
        await _db.SaveChangesAsync();
        return MailtoBuilder.Build(draft);
    }

    public async Task DismissAsync(Guid draftId)
    {
        var draft = await _db.EmailDrafts.FindAsync(draftId)
            ?? throw new WorkflowException("Draft not found.");
        draft.Dismiss();
        await _db.SaveChangesAsync();
    }

    private DraftContext BuildContext(LenderClient lender, OnboardingRun run, WorkflowStep? step)
    {
        var primary = lender.Contacts.FirstOrDefault(c => c.IsPrimary)
            ?? throw new WorkflowException("Lender has no primary contact; add one before generating an email.");
        var firstName = primary.FullName.Split(' ', 2)[0];
        var current = step ?? run.Steps
            .Where(s => s.Status is not StepStatus.Completed and not StepStatus.Skipped)
            .OrderBy(s => s.SequenceNumber)
            .FirstOrDefault();
        var stepDto = current is null ? null : new DraftStep(
            current.TemplateStepKey, current.DisplayName, current.OwnerRole.ToString(), current.BlockerReason);

        return new DraftContext(
            new DraftLender(lender.Name, lender.Slug, lender.Status.ToString()),
            new DraftContact(primary.FullName, firstName, primary.Email, primary.Role.ToString()),
            run.EnvironmentType.ToString(),
            new DraftRun(run.Status.ToString(), run.StartedUtc, current?.SequenceNumber ?? run.Steps.Count),
            stepDto,
            DateTime.UtcNow,
            SenderName);
    }

    private static string ResolveRecipients(RecipientStrategy strategy, LenderClient lender) => strategy switch
    {
        RecipientStrategy.PrimaryContact =>
            lender.Contacts.FirstOrDefault(c => c.IsPrimary)?.Email
            ?? throw new WorkflowException("Lender has no primary contact; add one before generating an email."),
        RecipientStrategy.TechContacts =>
            string.Join(",", lender.Contacts.Where(c => c.Role == ContactRole.TechContact).Select(c => c.Email))
                is var techCsv && !string.IsNullOrWhiteSpace(techCsv)
                ? techCsv
                : throw new WorkflowException("Lender has no tech contacts."),
        RecipientStrategy.Custom => "",
        _ => throw new WorkflowException($"Unknown recipient strategy '{strategy}'.")
    };
}
```

- [ ] **Step 3: Register the services in `Program.cs`**

In `MortgageLaw.EdcTracker/Program.cs`, add these three lines next to the existing `AddScoped<WorkflowService>()`:
```csharp
builder.Services.AddSingleton<ITemplateRegistry, JsonTemplateRegistry>();
builder.Services.AddSingleton<ITemplateRenderer, HandlebarsTemplateRenderer>();
builder.Services.AddScoped<EmailService>();
```

Make sure `using MortgageLaw.EdcTracker.Services;` is already at the top of the file (it should be — `WorkflowService` lives there).

- [ ] **Step 4: Run tests**

Run: `dotnet test`
Expected: 23/23 passing (21 prior + 2 new). The `EmailServiceTests.Generate_walk_uat_then_generate_credentials_intro_and_approve` test exercises the full Generate → Edit → Approve → mailto: URL flow end-to-end against a real SQLite DB.

- [ ] **Step 5: Commit**

```bash
git add MortgageLaw.EdcTracker/Services/EmailService.cs MortgageLaw.EdcTracker/Program.cs tests/EdcTracker.Tests/EmailServiceTests.cs
git commit -m "feat: EmailService + DI wiring"
```

---

### Task 7: Detail page — Generate dropdown + Recent emails card + handler

**Files:**
- Modify: `MortgageLaw.EdcTracker/Pages/Lenders/Detail.cshtml.cs`
- Modify: `MortgageLaw.EdcTracker/Pages/Lenders/Detail.cshtml`

- [ ] **Step 1: Update `Detail.cshtml.cs`**

Replace `MortgageLaw.EdcTracker/Pages/Lenders/Detail.cshtml.cs` with:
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
    private readonly EmailService _email;
    public DetailModel(AppDbContext db, WorkflowService svc, EmailService email)
    {
        _db = db; _svc = svc; _email = email;
    }

    public LenderClient Lender { get; private set; } = null!;
    public List<OnboardingRun> Runs { get; private set; } = new();
    private Dictionary<Guid, List<EmailDraft>> _draftsByRun = new();

    public IReadOnlyList<TemplateDescriptor> TemplatesFor(OnboardingRun run) => _email.TemplatesForRun(run);
    public IReadOnlyList<EmailDraft> DraftsFor(OnboardingRun run) =>
        _draftsByRun.TryGetValue(run.Id, out var list) ? list : Array.Empty<EmailDraft>();

    public async Task<IActionResult> OnGetAsync(Guid id)
    {
        var lender = await _db.Lenders.Include(l => l.Contacts).FirstOrDefaultAsync(l => l.Id == id);
        if (lender is null) return NotFound();
        Lender = lender;
        Runs = await _db.Runs.Include(r => r.Steps).Where(r => r.LenderClientId == id)
                             .OrderBy(r => r.EnvironmentType).ToListAsync();

        var runIds = Runs.Select(r => r.Id).ToList();
        var drafts = await _db.EmailDrafts
            .Where(d => runIds.Contains(d.OnboardingRunId))
            .OrderByDescending(d => d.CreatedUtc)
            .ToListAsync();
        _draftsByRun = drafts.GroupBy(d => d.OnboardingRunId)
                             .ToDictionary(g => g.Key, g => g.Take(10).ToList());
        return Page();
    }

    public Task<IActionResult> OnPostAdvanceAsync(Guid id, Guid stepId, StepStatus status, string? note, string? blocker)
        => Run(id, () => _svc.AdvanceStepAsync(stepId, status, note, blocker));

    public Task<IActionResult> OnPostNoteAsync(Guid id, Guid stepId, string note)
        => Run(id, () => _svc.AddNoteAsync(stepId, note));

    public Task<IActionResult> OnPostStartAsync(Guid id, EnvironmentType env)
        => Run(id, () => _svc.StartRunAsync(id, env));

    public Task<IActionResult> OnPostPromoteAsync(Guid id, Guid runId)
        => Run(id, () => _svc.PromoteToProductionAsync(runId));

    public async Task<IActionResult> OnPostGenerateEmailAsync(Guid id, Guid runId, Guid stepId, string templateKey)
    {
        try
        {
            var draft = await _email.GenerateDraftAsync(runId, stepId, templateKey);
            return RedirectToPage("EmailDraft", new { id = draft.Id, lenderId = id });
        }
        catch (WorkflowException ex)
        {
            TempData["Error"] = ex.Message;
            return RedirectToPage("Detail", new { id });
        }
    }

    private async Task<IActionResult> Run(Guid id, Func<Task> action)
    {
        try { await action(); }
        catch (WorkflowException ex) { TempData["Error"] = ex.Message; }
        return RedirectToPage("Detail", new { id });
    }
}
```

> Note: the existing handlers (`Advance`, `Note`, `Start`, `Promote`) keep using the original `Run` helper. The new `OnPostGenerateEmailAsync` handles its own try/catch inline because it needs a custom success redirect — this is simpler than introducing a generic helper for one extra call site.

- [ ] **Step 2: Update `Detail.cshtml`** — add the Email dropdown to each open step's action cell

In `MortgageLaw.EdcTracker/Pages/Lenders/Detail.cshtml`, find the existing Note `<details>` block inside the step actions cell (`@if (s.Status is not StepStatus.Completed and not StepStatus.Skipped)`). **After** the closing `</details>` of the Note block, add this new fourth `<details>` block:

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

- [ ] **Step 3: Update `Detail.cshtml`** — add the Recent emails card

In the same file, **after** the steps `<table>` closes (the `</table>` inside the env loop) and **before** the Promote-button `@if` block, add:

```html
        <h4>Recent emails</h4>
        @if (Model.DraftsFor(run).Count == 0)
        {
            <small>No drafts yet.</small>
        }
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

- [ ] **Step 4: Build + run all tests**

Run: `dotnet build`
Expected: succeeds.

Run: `dotnet test`
Expected: 23/23 passing (no regressions).

- [ ] **Step 5: Commit**

```bash
git add MortgageLaw.EdcTracker/Pages/Lenders/Detail.cshtml MortgageLaw.EdcTracker/Pages/Lenders/Detail.cshtml.cs
git commit -m "feat: Detail page wires Generate-email button + Recent emails card"
```

---

### Task 8: EmailDraft composer page

**Files:**
- Create: `MortgageLaw.EdcTracker/Pages/Lenders/EmailDraft.cshtml.cs`
- Create: `MortgageLaw.EdcTracker/Pages/Lenders/EmailDraft.cshtml`

- [ ] **Step 1: Create the PageModel**

Create `MortgageLaw.EdcTracker/Pages/Lenders/EmailDraft.cshtml.cs`:
```csharp
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;

namespace MortgageLaw.EdcTracker.Pages.Lenders;

public class EmailDraftModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly EmailService _svc;
    public EmailDraftModel(AppDbContext db, EmailService svc) { _db = db; _svc = svc; }

    public EmailDraft Draft { get; private set; } = null!;
    public Guid LenderId { get; private set; }

    [BindProperty] public string Subject { get; set; } = "";
    [BindProperty] public string Body { get; set; } = "";
    [BindProperty] public string ToCsv { get; set; } = "";
    [BindProperty] public string CcCsv { get; set; } = "";

    public async Task<IActionResult> OnGetAsync(Guid id, Guid lenderId)
    {
        var draft = await _db.EmailDrafts.FindAsync(id);
        if (draft is null) return NotFound();
        Draft = draft;
        LenderId = lenderId;
        Subject = draft.Subject;
        Body = draft.Body;
        ToCsv = draft.ToCsv;
        CcCsv = draft.CcCsv;
        return Page();
    }

    public async Task<IActionResult> OnPostSaveAsync(Guid id, Guid lenderId)
    {
        try { await _svc.EditAsync(id, Subject, Body, ToCsv, CcCsv); }
        catch (WorkflowException ex) { TempData["Error"] = ex.Message; }
        return RedirectToPage("EmailDraft", new { id, lenderId });
    }

    public async Task<IActionResult> OnPostApproveAsync(Guid id, Guid lenderId)
    {
        try
        {
            var mailto = await _svc.ApproveAndBuildMailtoAsync(id);
            return Redirect(mailto);
        }
        catch (WorkflowException ex)
        {
            TempData["Error"] = ex.Message;
            return RedirectToPage("EmailDraft", new { id, lenderId });
        }
    }

    public async Task<IActionResult> OnPostDismissAsync(Guid id, Guid lenderId)
    {
        try { await _svc.DismissAsync(id); }
        catch (WorkflowException ex) { TempData["Error"] = ex.Message; }
        return RedirectToPage("EmailDraft", new { id, lenderId });
    }
}
```

- [ ] **Step 2: Create the view**

Create `MortgageLaw.EdcTracker/Pages/Lenders/EmailDraft.cshtml`:
```html
@page
@using MortgageLaw.EdcTracker.Models
@model MortgageLaw.EdcTracker.Pages.Lenders.EmailDraftModel
@{ ViewData["Title"] = $"Draft: {Model.Draft.Subject}"; }

<p><a asp-page="Detail" asp-route-id="@Model.LenderId">&larr; Back to lender</a></p>

<hgroup>
  <h1>Email draft</h1>
  <p>Template <code>@Model.Draft.TemplateKey</code> · @Model.Draft.Status</p>
</hgroup>

@if (TempData["Error"] is string err) { <article class="contrast">@err</article> }

@if (Model.Draft.Status == DraftStatus.Draft)
{
  <form method="post" asp-page-handler="Save" asp-route-id="@Model.Draft.Id" asp-route-lenderId="@Model.LenderId">
    <label>To <input asp-for="ToCsv" required></label>
    <label>Cc <input asp-for="CcCsv"></label>
    <label>Subject <input asp-for="Subject" required></label>
    <label>Body <textarea asp-for="Body" rows="20"></textarea></label>
    <button type="submit">Save changes</button>
  </form>

  <form method="post" asp-page-handler="Approve" asp-route-id="@Model.Draft.Id" asp-route-lenderId="@Model.LenderId" style="display:inline">
    <button type="submit">Approve &amp; open in mail</button>
  </form>
  <form method="post" asp-page-handler="Dismiss" asp-route-id="@Model.Draft.Id" asp-route-lenderId="@Model.LenderId" style="display:inline">
    <button type="submit" class="secondary outline">Dismiss</button>
  </form>

  @if (Model.Body.Length > 2000)
  {
    <small>Body is @Model.Body.Length chars. Long mailto: URLs may be truncated by some mail clients. Consider trimming.</small>
  }
}
else if (Model.Draft.Status == DraftStatus.Approved)
{
  <article>
    <strong>Approved @Model.Draft.ApprovedUtc?.ToString("yyyy-MM-dd HH:mm") UTC.</strong>
    Editing is locked.
  </article>
  <details><summary>Show body</summary><pre>@Model.Draft.Body</pre></details>
  <form method="post" asp-page-handler="Dismiss" asp-route-id="@Model.Draft.Id" asp-route-lenderId="@Model.LenderId">
    <button type="submit" class="secondary outline">Dismiss</button>
  </form>
}
else
{
  <article>This draft is dismissed.</article>
  <details><summary>Show body</summary><pre>@Model.Draft.Body</pre></details>
}
```

- [ ] **Step 3: Build + run tests**

Run: `dotnet build`
Expected: succeeds.

Run: `dotnet test`
Expected: 23/23 passing.

- [ ] **Step 4: Commit**

```bash
git add MortgageLaw.EdcTracker/Pages/Lenders/EmailDraft.cshtml MortgageLaw.EdcTracker/Pages/Lenders/EmailDraft.cshtml.cs
git commit -m "feat: EmailDraft composer page"
```

---

### Task 9: Page-level smoke test (WebApplicationFactory)

**Files:**
- Modify: `tests/EdcTracker.Tests/EdcTracker.Tests.csproj` (add `Microsoft.AspNetCore.Mvc.Testing`)
- Create: `tests/EdcTracker.Tests/EmailDraftPageTests.cs`

- [ ] **Step 1: Add the Mvc.Testing NuGet to the test project**

Run: `dotnet add tests/EdcTracker.Tests package Microsoft.AspNetCore.Mvc.Testing -v 9.0.0`
Expected: package added to test csproj. Build still succeeds.

- [ ] **Step 2: Write the smoke test**

Create `tests/EdcTracker.Tests/EmailDraftPageTests.cs`:
```csharp
using System.Net;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class EmailDraftPageTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;
    public EmailDraftPageTests(WebApplicationFactory<Program> factory) => _factory = factory;

    [Fact]
    public async Task Approve_returns_302_to_mailto_url()
    {
        Guid draftId;
        Guid lenderId;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var wf = scope.ServiceProvider.GetRequiredService<WorkflowService>();
            var email = scope.ServiceProvider.GetRequiredService<EmailService>();

            var lender = await wf.CreateLenderAsync("PageTest",
                $"pg-{Guid.NewGuid():N}"[..10], "Pat Tester", "pat@page.test", startUat: true);
            lenderId = lender.Id;
            var run = await db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
            var draft = await email.GenerateDraftAsync(run.Id, run.Steps.OrderBy(s => s.SequenceNumber).First().Id,
                "request_credentials_intro");
            draftId = draft.Id;
        }

        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var get = await client.GetAsync($"/Lenders/EmailDraft?id={draftId}&lenderId={lenderId}");
        get.StatusCode.Should().Be(HttpStatusCode.OK);
        var html = await get.Content.ReadAsStringAsync();
        html.Should().Contain("Approve");

        var token = ExtractAntiforgeryToken(html);
        var cookies = get.Headers.GetValues("Set-Cookie");

        var post = new HttpRequestMessage(HttpMethod.Post,
            $"/Lenders/EmailDraft?id={draftId}&lenderId={lenderId}&handler=Approve");
        post.Headers.Add("Cookie", string.Join("; ", cookies));
        post.Content = new FormUrlEncodedContent(new[]
        {
            new KeyValuePair<string, string>("__RequestVerificationToken", token)
        });
        var resp = await client.SendAsync(post);

        resp.StatusCode.Should().Be(HttpStatusCode.Redirect);
        resp.Headers.Location!.ToString().Should().StartWith("mailto:");
    }

    private static string ExtractAntiforgeryToken(string html)
    {
        const string marker = "name=\"__RequestVerificationToken\"";
        var idx = html.IndexOf(marker);
        if (idx < 0) throw new InvalidOperationException("Antiforgery token not found in page.");
        var valueIdx = html.IndexOf("value=\"", idx) + "value=\"".Length;
        var end = html.IndexOf("\"", valueIdx);
        return html.Substring(valueIdx, end - valueIdx);
    }
}
```

> **Why the antiforgery dance:** Razor Pages emits an antiforgery token in every `<form>`. A POST without the matching cookie + form field is rejected (400). We GET the form first to harvest both the token and the antiforgery cookie, then replay them on the POST. This is the same pattern the v0.1-spine Task 8 smoke test used (via curl); here we do it with `HttpClient`.

- [ ] **Step 3: Run tests**

Run: `dotnet test`
Expected: 24/24 passing (23 prior + 1 new).

If the test fails with `"Antiforgery token not found in page."`, dump the HTML to the test output with `Console.WriteLine(html)` and inspect — the marker string may differ in your runtime.

- [ ] **Step 4: Commit**

```bash
git add tests/EdcTracker.Tests/EdcTracker.Tests.csproj tests/EdcTracker.Tests/EmailDraftPageTests.cs
git commit -m "test: page-level smoke for EmailDraft approve -> mailto: redirect"
```

---

### Task 10: README + tag

**Files:**
- Modify: `README.md`

- [ ] **Step 1: Append an "Email drafts" section to `README.md`**

After the existing sections in `README.md`, add:
```markdown
## Email drafts (v0.2)

Generate, edit, and approve outbound lender emails from a step's action menu. Drafts are persisted; approval opens the user's default mail client via a `mailto:` URL.

- Templates live as `.hbs` files under `MortgageLaw.EdcTracker/EmailTemplates/`, indexed by `templates.json`.
- The composer page is `/Lenders/EmailDraft?id={draftId}&lenderId={lenderId}`.
- Recent drafts appear on the lender detail page beneath each run's steps table.

To tweak a template, edit the `.hbs` file (or `templates.json` for subject lines and recipient strategy) and rebuild — templates are embedded resources, so a rebuild ships them.
```

- [ ] **Step 2: Build + run all tests one final time**

Run: `dotnet build`
Expected: succeeds.

Run: `dotnet test`
Expected: 24/24 passing.

- [ ] **Step 3: Commit + tag**

```bash
git add README.md
git commit -m "docs: README — email drafts section"
git tag v0.2-emails
```

- [ ] **Step 4: Verify the tag**

Run: `git tag -l v0.2-emails && git show v0.2-emails --no-patch --format="%H %s"`
Expected: outputs `v0.2-emails` and the most recent commit's SHA + subject (`docs: README — email drafts section`).

---

## Self-review notes

- **Spec §1 (goals/scope):** all in-scope items mapped to tasks 1–10; deferrals in §10 of the spec stay deferred (no Graph send, no `.eml`, no LLM polish, no auto-generation, no template-edit UI, no auth, no SSE, no dashboard count). ✓
- **Spec §2 (architecture):** the five new file groups (EmailTemplates/, Models/EmailDraft.cs, Services/, Pages/Lenders/EmailDraft.cshtml(.cs), Migrations/) all built in tasks 1–8. ✓
- **Spec §3 (templates/rendering):** all 7 templates created (Task 3), manifest with the seven entries (Task 3), `DraftContext` record types (Task 3), HandlebarsDotNet renderer with unresolved-binding guard + compile cache (Task 4), template selection by env (Task 7 dropdown filtered via `TemplatesForRun`). The "no auto-mapping of step → template" decision is implemented by making the user pick from the dropdown in Task 7. ✓
- **Spec §4 (data model):** EmailDraft entity + DraftStatus + invariants (Task 1), EF mapping + indexes + FKs + migration (Task 2). No `Sent` status. ✓
- **Spec §5 (service layer):** EmailService + ITemplateRegistry + ITemplateRenderer + MailtoBuilder + DI registration (Tasks 3, 4, 5, 6). Recipient resolution covers all three strategies (Task 6). DI lines added to Program.cs (Task 6). ✓
- **Spec §6 (UI surface):** Detail page Email dropdown (Task 7), Recent emails card (Task 7), `OnPostGenerateEmailAsync` handler (Task 7), EmailDraft composer page with status-conditional view (Task 8). The body-length warning (>2000 chars) is in Task 8's view. ✓
- **Spec §7 (error handling):** `WorkflowException` → `TempData["Error"]` pattern preserved (Tasks 7, 8). Edit/Approve guards on status (Task 1). DB exceptions not caught (consistent with v0.1-spine). ✓
- **Spec §8 (testing):** all five test files created — `EmailDraftTests` (Task 1, 5 tests), `TemplateRegistryTests` (Task 3, 3 tests), `HandlebarsTemplateRendererTests` (Task 4, 4 tests), `EmailServiceTests` (Task 6, 2 tests), `EmailDraftPageTests` (Task 9, 1 test). Final count: 24 tests. ✓
- **Placeholder scan:** zero TBD/TODO. Every code step shows literal code. The `.hbs` bodies are first-pass content explicitly flagged for follow-up tuning.
- **Type consistency:** `EmailService` constructor parameters match Task 6's DI registration. Page-model constructor parameters match the actual handler bodies. `TemplateDescriptor` shape is consistent across Tasks 3, 6, 7. `DraftStatus` enum is used identically across Tasks 1, 2, 6, 7, 8.
- **No spec ambiguity reintroduced:** the "auto-mapping step → template" no is preserved (Task 7 shows a manual dropdown). The "no Sent status" no is preserved (Task 1 enum has 3 values). The "manual button only" no is preserved (no event handlers, no domain events).
