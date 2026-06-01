# Encompass Token-Acquire Probe (v0.3) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add a working credentials-storage + token-probe flow on top of v0.2-emails: enter Client ID / Client Secret / Instance ID per lender per env, click Test token, see OAuth2 result, and have step 3 (`store_credentials`) auto-advance to Completed on success.

**Architecture:** Extend v0.1-spine in place. New `EncompassEnvironment` aggregate (encrypted at rest via `IDataProtector`); `IEncompassClient` + real `EncompassClient` for the OAuth2 POST; `EncompassProbeService` orchestrates; new `/Lenders/Credentials` page; small additions to `Detail` page. Probe history rides on the existing `WorkflowStepEvent` audit log (no new history table).

**Tech Stack:** .NET 9, ASP.NET Core Razor Pages, EF Core 9 + SQLite, Pico.css, xUnit + FluentAssertions, **zero new NuGet dependencies**.

Spec: `docs/superpowers/specs/2026-06-01-encompass-token-probe-design.md`.

Branch is `master` (consistent with v0.1-spine and v0.2-emails). All commits use targeted `git add` to avoid `.claude/`, `run.*.log`, and the SQLite DB.

---

### Task 1: EncompassEnvironment aggregate + invariant tests (TDD)

**Files:**
- Create: `MortgageLaw.EdcTracker/Models/EncompassEnvironment.cs`
- Create: `tests/EdcTracker.Tests/EncompassEnvironmentTests.cs`

- [ ] **Step 1: Write the failing tests**

Create `tests/EdcTracker.Tests/EncompassEnvironmentTests.cs`:

```csharp
using FluentAssertions;
using MortgageLaw.EdcTracker.Models;
using Xunit;

namespace EdcTracker.Tests;

public class EncompassEnvironmentTests
{
    private static byte[] FakeEnc(string s = "ciphertext") => System.Text.Encoding.UTF8.GetBytes(s);

    [Fact]
    public void Create_rejects_empty_instanceId()
    {
        var act = () => EncompassEnvironment.Create(Guid.NewGuid(), EnvironmentType.UAT, "  ", FakeEnc(), FakeEnc());
        act.Should().Throw<WorkflowException>().WithMessage("*Instance ID*");
    }

    [Fact]
    public void Create_rejects_empty_clientIdEnc()
    {
        var act = () => EncompassEnvironment.Create(Guid.NewGuid(), EnvironmentType.UAT, "BE11111111", Array.Empty<byte>(), FakeEnc());
        act.Should().Throw<WorkflowException>().WithMessage("*Client ID*");
    }

    [Fact]
    public void Create_rejects_empty_clientSecretEnc()
    {
        var act = () => EncompassEnvironment.Create(Guid.NewGuid(), EnvironmentType.UAT, "BE11111111", FakeEnc(), Array.Empty<byte>());
        act.Should().Throw<WorkflowException>().WithMessage("*Client Secret*");
    }

    [Fact]
    public void RecordProbe_truncates_error_to_200_chars()
    {
        var env = EncompassEnvironment.Create(Guid.NewGuid(), EnvironmentType.UAT, "BE11111111", FakeEnc(), FakeEnc());
        var longErr = new string('x', 500);
        env.RecordProbe(success: false, errorSnippet: longErr);
        env.LastProbeError!.Length.Should().Be(200);
        env.LastProbeSuccess.Should().Be(false);
        env.LastProbeUtc.Should().NotBeNull();
    }

    [Fact]
    public void RecordProbe_clears_error_on_success()
    {
        var env = EncompassEnvironment.Create(Guid.NewGuid(), EnvironmentType.UAT, "BE11111111", FakeEnc(), FakeEnc());
        env.RecordProbe(success: false, errorSnippet: "earlier failure");
        env.LastProbeError.Should().Be("earlier failure");
        env.RecordProbe(success: true, errorSnippet: null);
        env.LastProbeSuccess.Should().Be(true);
        env.LastProbeError.Should().BeNull();
    }

    [Fact]
    public void Update_changes_all_three_fields_when_provided()
    {
        var env = EncompassEnvironment.Create(Guid.NewGuid(), EnvironmentType.UAT, "BE11111111", FakeEnc("old-id"), FakeEnc("old-secret"));
        env.Update("BE22222222", FakeEnc("new-id"), FakeEnc("new-secret"));
        env.InstanceId.Should().Be("BE22222222");
        env.ClientIdEnc.Should().BeEquivalentTo(FakeEnc("new-id"));
        env.ClientSecretEnc.Should().BeEquivalentTo(FakeEnc("new-secret"));
    }
}
```

- [ ] **Step 2: Run to verify they fail**

Run from `C:\Users\Wendell.Richards\Documents\Claude\Projects\EDC Integration`: `dotnet build`
Expected: compile errors — `EncompassEnvironment` doesn't exist yet.

- [ ] **Step 3: Implement `Models/EncompassEnvironment.cs`**

Create `MortgageLaw.EdcTracker/Models/EncompassEnvironment.cs`:

```csharp
namespace MortgageLaw.EdcTracker.Models;

public class EncompassEnvironment
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid LenderClientId { get; private set; }
    public EnvironmentType EnvironmentType { get; private set; }
    public string InstanceId { get; private set; } = "";
    public byte[] ClientIdEnc { get; private set; } = Array.Empty<byte>();
    public byte[] ClientSecretEnc { get; private set; } = Array.Empty<byte>();
    public DateTime CredentialsReceivedUtc { get; private set; } = DateTime.UtcNow;
    public DateTime? LastProbeUtc { get; private set; }
    public bool? LastProbeSuccess { get; private set; }
    public string? LastProbeError { get; private set; }

    private EncompassEnvironment() { }

    public static EncompassEnvironment Create(Guid lenderId, EnvironmentType env, string instanceId,
        byte[] clientIdEnc, byte[] clientSecretEnc)
    {
        if (string.IsNullOrWhiteSpace(instanceId)) throw new WorkflowException("Instance ID is required.");
        if (clientIdEnc is null || clientIdEnc.Length == 0) throw new WorkflowException("Client ID is required.");
        if (clientSecretEnc is null || clientSecretEnc.Length == 0) throw new WorkflowException("Client Secret is required.");
        return new EncompassEnvironment
        {
            LenderClientId = lenderId,
            EnvironmentType = env,
            InstanceId = instanceId.Trim(),
            ClientIdEnc = clientIdEnc,
            ClientSecretEnc = clientSecretEnc
        };
    }

    public void Update(string instanceId, byte[] clientIdEnc, byte[] clientSecretEnc)
    {
        if (string.IsNullOrWhiteSpace(instanceId)) throw new WorkflowException("Instance ID is required.");
        if (clientIdEnc is null || clientIdEnc.Length == 0) throw new WorkflowException("Client ID is required.");
        if (clientSecretEnc is null || clientSecretEnc.Length == 0) throw new WorkflowException("Client Secret is required.");
        InstanceId = instanceId.Trim();
        ClientIdEnc = clientIdEnc;
        ClientSecretEnc = clientSecretEnc;
    }

    public void RecordProbe(bool success, string? errorSnippet)
    {
        LastProbeUtc = DateTime.UtcNow;
        LastProbeSuccess = success;
        if (success)
        {
            LastProbeError = null;
        }
        else
        {
            LastProbeError = errorSnippet is null
                ? null
                : (errorSnippet.Length > 200 ? errorSnippet[..200] : errorSnippet);
        }
    }
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test`
Expected: 31/31 passing (25 prior + 6 new).

- [ ] **Step 5: Commit**

```bash
git add MortgageLaw.EdcTracker/Models/EncompassEnvironment.cs tests/EdcTracker.Tests/EncompassEnvironmentTests.cs
git commit -m "feat: EncompassEnvironment aggregate + invariants"
```

---

### Task 2: EF mapping + AddEncompassEnvironments migration

**Files:**
- Modify: `MortgageLaw.EdcTracker/Data/AppDbContext.cs`
- Create: `MortgageLaw.EdcTracker/Migrations/{timestamp}_AddEncompassEnvironments.cs` (generated)
- Create: `MortgageLaw.EdcTracker/Migrations/{timestamp}_AddEncompassEnvironments.Designer.cs` (generated)
- Modify: `MortgageLaw.EdcTracker/Migrations/AppDbContextModelSnapshot.cs` (generated)

- [ ] **Step 1: Add the `DbSet` and entity config to `AppDbContext.cs`**

Add this property next to the other `DbSet` declarations (after `EmailDrafts`):
```csharp
public DbSet<EncompassEnvironment> EncompassEnvironments => Set<EncompassEnvironment>();
```

In `OnModelCreating`, insert this block **before** the `foreach (var entity in b.Model.GetEntityTypes())` convention loop, alongside the existing `b.Entity<EmailDraft>` block:
```csharp
b.Entity<EncompassEnvironment>(e =>
{
    e.HasOne<LenderClient>().WithMany().HasForeignKey(x => x.LenderClientId).OnDelete(DeleteBehavior.Cascade);
    e.HasIndex(x => new { x.LenderClientId, x.EnvironmentType }).IsUnique();
});
```

The existing `ValueGenerated.Never` + enum-as-string convention loop picks up `EncompassEnvironment.Id` and `EnvironmentType` automatically.

- [ ] **Step 2: Build to verify**

Run: `dotnet build`
Expected: succeeds.

- [ ] **Step 3: Generate the migration**

Run: `dotnet tool run dotnet-ef migrations add AddEncompassEnvironments --project MortgageLaw.EdcTracker`
Expected: three files appear under `MortgageLaw.EdcTracker/Migrations/`: `{timestamp}_AddEncompassEnvironments.cs`, `{timestamp}_AddEncompassEnvironments.Designer.cs`, and an updated `AppDbContextModelSnapshot.cs`. Build succeeds.

- [ ] **Step 4: Sanity-check the generated migration**

Open `MortgageLaw.EdcTracker/Migrations/{timestamp}_AddEncompassEnvironments.cs` and confirm:
- `Up()` calls `CreateTable("EncompassEnvironments", …)` **only** — no other tables created or altered.
- Columns include `Id`, `LenderClientId`, `EnvironmentType` (TEXT — the enum-as-string convention), `InstanceId` (TEXT), `ClientIdEnc` (BLOB), `ClientSecretEnc` (BLOB), `CredentialsReceivedUtc` (TEXT), `LastProbeUtc` (TEXT nullable), `LastProbeSuccess` (INTEGER nullable for bool), `LastProbeError` (TEXT nullable).
- A unique index `IX_EncompassEnvironments_LenderClientId_EnvironmentType` is created.
- An FK to `Lenders` (cascade delete) is present.
- EF will also auto-emit a covering index `IX_EncompassEnvironments_LenderClientId` for the FK — that's normal, not a violation.

If `Up()` touches any other table, STOP and report BLOCKED — something has drifted in `AppDbContext`.

- [ ] **Step 5: Run tests**

Run: `dotnet test`
Expected: 31/31 passing. `HappyPathTests` runs a fresh `Migrate()` so it validates the new migration applies cleanly.

- [ ] **Step 6: Commit**

```bash
git add MortgageLaw.EdcTracker/Data/AppDbContext.cs MortgageLaw.EdcTracker/Migrations/
git commit -m "feat: EF mapping + AddEncompassEnvironments migration"
```

---

### Task 3: Domain additions for system audit events

**Files:**
- Modify: `MortgageLaw.EdcTracker/Models/WorkflowStep.cs`
- Modify: `MortgageLaw.EdcTracker/Models/OnboardingRun.cs`
- Modify: `MortgageLaw.EdcTracker/Services/WorkflowService.cs`

These additions are wired but not yet exercised by any test — `EncompassProbeServiceTests` in Task 6 covers them end-to-end. We keep this task small so any drift is easy to spot.

- [ ] **Step 1: Add `AppendSystemEvent` to `WorkflowStep.cs`**

Find the existing public methods on `WorkflowStep` (`AppendNote`, `Reassign` — both `internal` per current style). Add this **public** method after the existing internal `Reassign` method (around the end of the class):

```csharp
    public void AppendSystemEvent(string eventType, string payloadJson)
    {
        if (string.IsNullOrWhiteSpace(eventType)) throw new WorkflowException("Event type is required.");
        _events.Add(WorkflowStepEvent.Create(Id, ActorType.System, eventType, payloadJson ?? ""));
    }
```

> Note: the existing `AppendNote` and `Reassign` are `internal` because they're called via `OnboardingRun.AppendStepNote` / `ReassignStep`. We make `AppendSystemEvent` `public` so the parallel `OnboardingRun.AppendStepSystemEvent` we add below can call it via the public `_steps` element (same pattern, slightly relaxed visibility because the System-actor path doesn't need to go through the aggregate's policy gating). The aggregate-level wrapper on `OnboardingRun` is what services call; the public visibility on `WorkflowStep` is acceptable since the method only writes an audit event.

- [ ] **Step 2: Add `AppendStepSystemEvent` to `OnboardingRun.cs`**

Add this method near the existing `AppendStepNote` / `ReassignStep` methods:

```csharp
    public void AppendStepSystemEvent(Guid stepId, string eventType, string payloadJson)
        => (_steps.FirstOrDefault(s => s.Id == stepId) ?? throw new WorkflowException("Step not found."))
            .AppendSystemEvent(eventType, payloadJson);
```

- [ ] **Step 3: Add `AddSystemEventAsync` to `WorkflowService.cs`**

Add this method to `WorkflowService` (after `ReassignAsync`, before `PromoteToProductionAsync`):

```csharp
    public async Task AddSystemEventAsync(Guid stepId, string eventType, string payloadJson)
    {
        var run = await RunForStepAsync(stepId);
        run.AppendStepSystemEvent(stepId, eventType, payloadJson);
        await _db.SaveChangesAsync();
    }
```

The private `RunForStepAsync` helper already exists.

- [ ] **Step 4: Build + run tests**

Run: `dotnet build`
Expected: succeeds.

Run: `dotnet test`
Expected: 31/31 passing — no regressions.

- [ ] **Step 5: Commit**

```bash
git add MortgageLaw.EdcTracker/Models/WorkflowStep.cs MortgageLaw.EdcTracker/Models/OnboardingRun.cs MortgageLaw.EdcTracker/Services/WorkflowService.cs
git commit -m "feat: WorkflowService.AddSystemEventAsync + domain hooks"
```

---

### Task 4: CredentialCipher (IDataProtector wrapper) + tests

**Files:**
- Create: `MortgageLaw.EdcTracker/Services/CredentialCipher.cs`
- Create: `tests/EdcTracker.Tests/CredentialCipherTests.cs`
- Modify: `MortgageLaw.EdcTracker/Program.cs` (DI registration)

- [ ] **Step 1: Write the failing tests**

Create `tests/EdcTracker.Tests/CredentialCipherTests.cs`:

```csharp
using System.Security.Cryptography;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class CredentialCipherTests
{
    private static CredentialCipher NewCipher() => new(new EphemeralDataProtectionProvider());

    [Fact]
    public void Encrypt_then_decrypt_round_trips_utf8()
    {
        var c = NewCipher();
        var plain = "client-secret-with-Ünïcôdé-and-symbols-!@#$%";
        var cipher = c.Encrypt(plain);
        cipher.Length.Should().BeGreaterThan(0);
        cipher.Should().NotEqual(System.Text.Encoding.UTF8.GetBytes(plain));   // not stored plaintext
        c.Decrypt(cipher).Should().Be(plain);
    }

    [Fact]
    public void Decrypt_throws_CryptographicException_for_garbage_bytes()
    {
        var c = NewCipher();
        var garbage = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
        var act = () => c.Decrypt(garbage);
        act.Should().Throw<CryptographicException>();
    }
}
```

`EphemeralDataProtectionProvider` lives in `Microsoft.AspNetCore.DataProtection` (already transitively referenced via the Web SDK; the test project doesn't need to add it because it already references the Web project).

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet build`
Expected: compile errors — `CredentialCipher` doesn't exist yet.

- [ ] **Step 3: Implement `Services/CredentialCipher.cs`**

```csharp
using System.Text;
using Microsoft.AspNetCore.DataProtection;

namespace MortgageLaw.EdcTracker.Services;

public class CredentialCipher
{
    private readonly IDataProtector _protector;

    public CredentialCipher(IDataProtectionProvider dp)
        => _protector = dp.CreateProtector("EncompassCredentials.v1");

    public byte[] Encrypt(string plaintext) => _protector.Protect(Encoding.UTF8.GetBytes(plaintext));

    public string Decrypt(byte[] ciphertext) => Encoding.UTF8.GetString(_protector.Unprotect(ciphertext));
}
```

- [ ] **Step 4: Register Data Protection + the cipher in `Program.cs`**

In `MortgageLaw.EdcTracker/Program.cs`, alongside the existing `builder.Services.Add*` lines (right after the `AddDbContext<AppDbContext>` call is a good spot), add:

```csharp
builder.Services.AddDataProtection();
builder.Services.AddSingleton<CredentialCipher>();
```

Make sure `using MortgageLaw.EdcTracker.Services;` is at the top (it already is — `WorkflowService` lives in that namespace).

- [ ] **Step 5: Run tests**

Run: `dotnet test`
Expected: 33/33 passing (31 prior + 2 new).

- [ ] **Step 6: Commit**

```bash
git add MortgageLaw.EdcTracker/Services/CredentialCipher.cs tests/EdcTracker.Tests/CredentialCipherTests.cs MortgageLaw.EdcTracker/Program.cs
git commit -m "feat: CredentialCipher (IDataProtector wrapper) + DI"
```

---

### Task 5: Encompass HTTP client + options + tests

**Files:**
- Create: `MortgageLaw.EdcTracker/Services/Encompass/IEncompassClient.cs`
- Create: `MortgageLaw.EdcTracker/Services/Encompass/EncompassTokenResult.cs`
- Create: `MortgageLaw.EdcTracker/Services/Encompass/EncompassClientOptions.cs`
- Create: `MortgageLaw.EdcTracker/Services/Encompass/EncompassClient.cs`
- Create: `tests/EdcTracker.Tests/EncompassClientTests.cs`
- Modify: `MortgageLaw.EdcTracker/appsettings.json` (add `Encompass` section)
- Modify: `MortgageLaw.EdcTracker/Program.cs` (Configure + AddHttpClient)

- [ ] **Step 1: Create the interface + result + options**

`MortgageLaw.EdcTracker/Services/Encompass/IEncompassClient.cs`:
```csharp
namespace MortgageLaw.EdcTracker.Services.Encompass;

public interface IEncompassClient
{
    Task<EncompassTokenResult> AcquireTokenAsync(
        string clientId, string clientSecret, string instanceId, CancellationToken ct);
}
```

`MortgageLaw.EdcTracker/Services/Encompass/EncompassTokenResult.cs`:
```csharp
namespace MortgageLaw.EdcTracker.Services.Encompass;

public record EncompassTokenResult(
    bool Success,
    int? HttpStatus,
    string? AccessToken,
    int? ExpiresIn,
    string? Error);
```

`MortgageLaw.EdcTracker/Services/Encompass/EncompassClientOptions.cs`:
```csharp
namespace MortgageLaw.EdcTracker.Services.Encompass;

public class EncompassClientOptions
{
    public string TokenEndpoint { get; set; } = "https://api.elliemae.com/oauth2/v2/token";
    public string Scope { get; set; } = "lp";
    public int TimeoutSeconds { get; set; } = 10;
}
```

- [ ] **Step 2: Write the failing tests**

Create `tests/EdcTracker.Tests/EncompassClientTests.cs`:

```csharp
using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Options;
using MortgageLaw.EdcTracker.Services.Encompass;
using Xunit;

namespace EdcTracker.Tests;

public class EncompassClientTests
{
    private sealed class StubHandler : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBody { get; private set; }
        public Func<HttpRequestMessage, HttpResponseMessage>? Responder { get; set; }
        public Exception? Throw { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            LastRequest = request;
            if (request.Content is not null)
                LastBody = await request.Content.ReadAsStringAsync(ct);
            if (Throw is not null) throw Throw;
            return Responder!(request);
        }
    }

    private static EncompassClient NewClient(StubHandler handler, EncompassClientOptions? opts = null)
    {
        var http = new HttpClient(handler);
        return new EncompassClient(http, Options.Create(opts ?? new EncompassClientOptions
        {
            TokenEndpoint = "https://test.example/oauth2/v2/token",
            Scope = "lp",
            TimeoutSeconds = 10
        }));
    }

    [Fact]
    public async Task Returns_success_for_200_with_token_json()
    {
        var handler = new StubHandler
        {
            Responder = _ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"access_token\":\"tok-abc\",\"expires_in\":1800}",
                    Encoding.UTF8, "application/json")
            }
        };
        var client = NewClient(handler);

        var result = await client.AcquireTokenAsync("cid", "csec", "BE11111111", default);

        result.Success.Should().BeTrue();
        result.HttpStatus.Should().Be(200);
        result.AccessToken.Should().Be("tok-abc");
        result.ExpiresIn.Should().Be(1800);
        result.Error.Should().BeNull();
    }

    [Fact]
    public async Task Returns_failure_for_401_with_error_body()
    {
        var handler = new StubHandler
        {
            Responder = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized)
            {
                Content = new StringContent("{\"error\":\"invalid_client\"}", Encoding.UTF8, "application/json")
            }
        };
        var client = NewClient(handler);

        var result = await client.AcquireTokenAsync("cid", "csec", "BE11111111", default);

        result.Success.Should().BeFalse();
        result.HttpStatus.Should().Be(401);
        result.AccessToken.Should().BeNull();
        result.Error.Should().Contain("invalid_client");
    }

    [Fact]
    public async Task Returns_failure_with_null_status_on_TaskCanceledException()
    {
        var handler = new StubHandler { Throw = new TaskCanceledException("simulated timeout") };
        var client = NewClient(handler);

        var result = await client.AcquireTokenAsync("cid", "csec", "BE11111111", default);

        result.Success.Should().BeFalse();
        result.HttpStatus.Should().BeNull();
        result.Error.Should().StartWith("Timeout");
    }

    [Fact]
    public async Task Returns_failure_with_null_status_on_HttpRequestException()
    {
        var handler = new StubHandler { Throw = new HttpRequestException("dns failure") };
        var client = NewClient(handler);

        var result = await client.AcquireTokenAsync("cid", "csec", "BE11111111", default);

        result.Success.Should().BeFalse();
        result.HttpStatus.Should().BeNull();
        result.Error.Should().Be("dns failure");
    }

    [Fact]
    public async Task Posts_form_encoded_body_with_grant_type_client_credentials()
    {
        var handler = new StubHandler
        {
            Responder = _ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"access_token\":\"t\",\"expires_in\":1}", Encoding.UTF8, "application/json")
            }
        };
        var client = NewClient(handler);
        await client.AcquireTokenAsync("cid", "csec", "BE11111111", default);

        handler.LastRequest!.Method.Should().Be(HttpMethod.Post);
        handler.LastRequest.RequestUri!.ToString().Should().Be("https://test.example/oauth2/v2/token");
        handler.LastRequest.Content!.Headers.ContentType!.MediaType
            .Should().Be("application/x-www-form-urlencoded");
        handler.LastBody.Should().Contain("grant_type=client_credentials");
        handler.LastBody.Should().Contain("scope=lp");
    }

    [Fact]
    public async Task Composes_client_id_with_instance_id_suffix()
    {
        var handler = new StubHandler
        {
            Responder = _ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"access_token\":\"t\",\"expires_in\":1}", Encoding.UTF8, "application/json")
            }
        };
        var client = NewClient(handler);
        await client.AcquireTokenAsync("the-client-id", "the-secret", "BE99999999", default);

        // FormUrlEncodedContent percent-encodes @ as %40 and : as %3A
        handler.LastBody.Should().Contain("client_id=the-client-id%40encompass%3ABE99999999");
        handler.LastBody.Should().Contain("client_secret=the-secret");
    }
}
```

- [ ] **Step 3: Run to verify they fail**

Run: `dotnet build`
Expected: compile errors — `EncompassClient` not yet defined.

- [ ] **Step 4: Implement `EncompassClient.cs`**

`MortgageLaw.EdcTracker/Services/Encompass/EncompassClient.cs`:
```csharp
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace MortgageLaw.EdcTracker.Services.Encompass;

public class EncompassClient : IEncompassClient
{
    private readonly HttpClient _http;
    private readonly EncompassClientOptions _options;

    public EncompassClient(HttpClient http, IOptions<EncompassClientOptions> options)
    {
        _http = http;
        _options = options.Value;
        _http.Timeout = TimeSpan.FromSeconds(_options.TimeoutSeconds);
    }

    public async Task<EncompassTokenResult> AcquireTokenAsync(
        string clientId, string clientSecret, string instanceId, CancellationToken ct)
    {
        var body = new FormUrlEncodedContent(new[]
        {
            new KeyValuePair<string, string>("grant_type", "client_credentials"),
            new KeyValuePair<string, string>("client_id", $"{clientId}@encompass:{instanceId}"),
            new KeyValuePair<string, string>("client_secret", clientSecret),
            new KeyValuePair<string, string>("scope", _options.Scope),
        });
        try
        {
            using var resp = await _http.PostAsync(_options.TokenEndpoint, body, ct);
            var raw = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
                return new EncompassTokenResult(false, (int)resp.StatusCode, null, null, raw);
            var json = JsonSerializer.Deserialize<TokenResponse>(raw);
            return new EncompassTokenResult(true, (int)resp.StatusCode, json?.access_token, json?.expires_in, null);
        }
        catch (TaskCanceledException ex)
        {
            return new EncompassTokenResult(false, null, null, null, $"Timeout: {ex.Message}");
        }
        catch (HttpRequestException ex)
        {
            return new EncompassTokenResult(false, null, null, null, ex.Message);
        }
    }

    private record TokenResponse(string? access_token, int? expires_in);
}
```

- [ ] **Step 5: Add `Encompass` section to `appsettings.json`**

In `MortgageLaw.EdcTracker/appsettings.json`, add this key alongside the existing `Database` and `Logging` keys:
```json
"Encompass": {
  "TokenEndpoint": "https://api.elliemae.com/oauth2/v2/token",
  "Scope": "lp",
  "TimeoutSeconds": 10
}
```

(Watch the trailing commas — JSON is strict. If `Database` is the last key today, add a comma after its closing `}` before adding `Encompass`.)

- [ ] **Step 6: Wire DI in `Program.cs`**

After the `AddSingleton<CredentialCipher>()` line from Task 4, add:

```csharp
builder.Services.Configure<EncompassClientOptions>(builder.Configuration.GetSection("Encompass"));
builder.Services.AddHttpClient<IEncompassClient, EncompassClient>();
```

You may need to add `using MortgageLaw.EdcTracker.Services.Encompass;` at the top of `Program.cs`.

- [ ] **Step 7: Run tests**

Run: `dotnet test`
Expected: 39/39 passing (33 prior + 6 new).

- [ ] **Step 8: Commit**

```bash
git add MortgageLaw.EdcTracker/Services/Encompass/ MortgageLaw.EdcTracker/appsettings.json MortgageLaw.EdcTracker/Program.cs tests/EdcTracker.Tests/EncompassClientTests.cs
git commit -m "feat: EncompassClient + options + DI + tests"
```

---

### Task 6: EncompassProbeService + integration tests

**Files:**
- Create: `MortgageLaw.EdcTracker/Services/EncompassProbeService.cs`
- Create: `tests/EdcTracker.Tests/EncompassProbeServiceTests.cs`
- Modify: `MortgageLaw.EdcTracker/Program.cs` (DI registration)

- [ ] **Step 1: Write the failing tests**

Create `tests/EdcTracker.Tests/EncompassProbeServiceTests.cs`:

```csharp
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using MortgageLaw.EdcTracker.Services.Encompass;
using Xunit;

namespace EdcTracker.Tests;

public class EncompassProbeServiceTests
{
    private sealed class StubEncompassClient : IEncompassClient
    {
        public EncompassTokenResult Next { get; set; } = new(true, 200, "tok", 3600, null);
        public int CallCount { get; private set; }
        public Task<EncompassTokenResult> AcquireTokenAsync(string clientId, string clientSecret, string instanceId, CancellationToken ct)
        {
            CallCount++;
            return Task.FromResult(Next);
        }
    }

    private static (AppDbContext db, WorkflowService wf, CredentialCipher cipher, StubEncompassClient client, EncompassProbeService svc, string path) Wire()
    {
        var path = Path.Combine(Path.GetTempPath(), $"edc-probe-{Guid.NewGuid():N}.db");
        var opts = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={path}").Options;
        var db = new AppDbContext(opts);
        db.Database.Migrate();
        DbSeeder.SeedAsync(db).GetAwaiter().GetResult();
        var wf = new WorkflowService(db);
        var cipher = new CredentialCipher(new EphemeralDataProtectionProvider());
        var client = new StubEncompassClient();
        var svc = new EncompassProbeService(db, wf, client, cipher);
        return (db, wf, cipher, client, svc, path);
    }

    private static async Task<LenderClient> NewLenderWithUatRun(WorkflowService wf)
        => await wf.CreateLenderAsync("Acme", $"acme-{Guid.NewGuid():N}"[..12], "Dana Lender", "dana@acme.test", startUat: true);

    [Fact]
    public async Task Save_creates_env_record_with_encrypted_creds()
    {
        var (db, _, cipher, _, svc, path) = Wire();
        using (db)
        {
            var lender = await NewLenderWithUatRun(new WorkflowService(db));
            var env = await svc.SaveCredentialsAsync(lender.Id, EnvironmentType.UAT, "BE11111111", "client-abc", "secret-xyz");
            env.InstanceId.Should().Be("BE11111111");
            env.ClientIdEnc.Should().NotBeEmpty();
            env.ClientSecretEnc.Should().NotBeEmpty();
            cipher.Decrypt(env.ClientIdEnc).Should().Be("client-abc");
            cipher.Decrypt(env.ClientSecretEnc).Should().Be("secret-xyz");
            env.ClientSecretEnc.Should().NotEqual(System.Text.Encoding.UTF8.GetBytes("secret-xyz"));
        }
        try { File.Delete(path); } catch { }
    }

    [Fact]
    public async Task Save_updates_existing_env_record()
    {
        var (db, _, cipher, _, svc, path) = Wire();
        using (db)
        {
            var lender = await NewLenderWithUatRun(new WorkflowService(db));
            await svc.SaveCredentialsAsync(lender.Id, EnvironmentType.UAT, "BE11111111", "old-id", "old-secret");
            var updated = await svc.SaveCredentialsAsync(lender.Id, EnvironmentType.UAT, "BE22222222", "new-id", "new-secret");
            (await db.EncompassEnvironments.CountAsync(e => e.LenderClientId == lender.Id)).Should().Be(1);
            updated.InstanceId.Should().Be("BE22222222");
            cipher.Decrypt(updated.ClientIdEnc).Should().Be("new-id");
            cipher.Decrypt(updated.ClientSecretEnc).Should().Be("new-secret");
        }
        try { File.Delete(path); } catch { }
    }

    [Fact]
    public async Task Save_rejects_empty_client_id_plaintext()
    {
        var (db, _, _, _, svc, path) = Wire();
        using (db)
        {
            var lender = await NewLenderWithUatRun(new WorkflowService(db));
            var act = () => svc.SaveCredentialsAsync(lender.Id, EnvironmentType.UAT, "BE11111111", "   ", "secret");
            await act.Should().ThrowAsync<WorkflowException>().WithMessage("*Client ID*");
        }
        try { File.Delete(path); } catch { }
    }

    [Fact]
    public async Task Probe_success_records_audit_event_and_advances_step3()
    {
        var (db, wf, _, client, svc, path) = Wire();
        using (db)
        {
            var lender = await NewLenderWithUatRun(wf);
            var run = await db.Runs.Include(r => r.Steps).ThenInclude(s => s.Events).FirstAsync(r => r.LenderClientId == lender.Id);
            var step1 = run.Steps.Single(s => s.SequenceNumber == 1);
            var step2 = run.Steps.Single(s => s.SequenceNumber == 2);
            var step3 = run.Steps.Single(s => s.SequenceNumber == 3);
            await wf.AdvanceStepAsync(step1.Id, StepStatus.Completed, null, null);
            await wf.AdvanceStepAsync(step2.Id, StepStatus.Completed, null, null);

            var env = await svc.SaveCredentialsAsync(lender.Id, EnvironmentType.UAT, "BE11111111", "cid", "csec");
            client.Next = new(true, 200, "tok-abc", 3600, null);
            var outcome = await svc.RunTokenProbeAsync(env.Id);

            outcome.Success.Should().BeTrue();
            outcome.HttpStatus.Should().Be(200);

            var step3After = await db.Steps.Include(s => s.Events).FirstAsync(s => s.Id == step3.Id);
            step3After.Status.Should().Be(StepStatus.Completed);
            step3After.Events.Should().Contain(e => e.EventType == "ProbeRun");

            var probeEvent = step3After.Events.Single(e => e.EventType == "ProbeRun");
            probeEvent.PayloadJson.Should().Contain("\"success\":true");
            probeEvent.PayloadJson.Should().Contain("\"kind\":\"TokenAcquire\"");

            var envReloaded = await db.EncompassEnvironments.FindAsync(env.Id);
            envReloaded!.LastProbeSuccess.Should().Be(true);
            envReloaded.LastProbeUtc.Should().NotBeNull();
        }
        try { File.Delete(path); } catch { }
    }

    [Fact]
    public async Task Probe_failure_records_audit_event_without_advancing()
    {
        var (db, wf, _, client, svc, path) = Wire();
        using (db)
        {
            var lender = await NewLenderWithUatRun(wf);
            var run = await db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
            var step1 = run.Steps.Single(s => s.SequenceNumber == 1);
            var step2 = run.Steps.Single(s => s.SequenceNumber == 2);
            var step3 = run.Steps.Single(s => s.SequenceNumber == 3);
            await wf.AdvanceStepAsync(step1.Id, StepStatus.Completed, null, null);
            await wf.AdvanceStepAsync(step2.Id, StepStatus.Completed, null, null);

            var env = await svc.SaveCredentialsAsync(lender.Id, EnvironmentType.UAT, "BE11111111", "cid", "wrong");
            client.Next = new(false, 401, null, null, "{\"error\":\"invalid_client\"}");
            var outcome = await svc.RunTokenProbeAsync(env.Id);

            outcome.Success.Should().BeFalse();
            outcome.HttpStatus.Should().Be(401);

            var step3After = await db.Steps.Include(s => s.Events).FirstAsync(s => s.Id == step3.Id);
            step3After.Status.Should().Be(StepStatus.InProgress);
            step3After.Events.Should().Contain(e => e.EventType == "ProbeRun");

            var envReloaded = await db.EncompassEnvironments.FindAsync(env.Id);
            envReloaded!.LastProbeSuccess.Should().Be(false);
            envReloaded.LastProbeError.Should().Contain("invalid_client");
        }
        try { File.Delete(path); } catch { }
    }

    [Fact]
    public async Task Probe_success_with_unfulfilled_prereqs_records_but_does_not_advance()
    {
        var (db, wf, _, client, svc, path) = Wire();
        using (db)
        {
            var lender = await NewLenderWithUatRun(wf);
            var run = await db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
            var step3 = run.Steps.Single(s => s.SequenceNumber == 3);
            // Do NOT complete steps 1 and 2 — step 3 is still NotStarted.

            var env = await svc.SaveCredentialsAsync(lender.Id, EnvironmentType.UAT, "BE11111111", "cid", "csec");
            client.Next = new(true, 200, "tok", 3600, null);
            var outcome = await svc.RunTokenProbeAsync(env.Id);

            outcome.Success.Should().BeTrue();

            var step3After = await db.Steps.Include(s => s.Events).FirstAsync(s => s.Id == step3.Id);
            step3After.Status.Should().Be(StepStatus.NotStarted);     // did NOT advance
            step3After.Events.Should().Contain(e => e.EventType == "ProbeRun");   // but audit recorded
        }
        try { File.Delete(path); } catch { }
    }

    [Fact]
    public async Task Probe_with_no_active_run_updates_env_but_skips_audit()
    {
        var (db, wf, _, client, svc, path) = Wire();
        using (db)
        {
            // Create a lender WITHOUT starting a UAT run.
            var lender = await wf.CreateLenderAsync("Beta", $"beta-{Guid.NewGuid():N}"[..12], "Alex Lender", "alex@beta.test", startUat: false);
            var env = await svc.SaveCredentialsAsync(lender.Id, EnvironmentType.UAT, "BE11111111", "cid", "csec");
            client.Next = new(true, 200, "tok", 3600, null);
            var outcome = await svc.RunTokenProbeAsync(env.Id);

            outcome.Success.Should().BeTrue();

            (await db.Runs.AnyAsync(r => r.LenderClientId == lender.Id)).Should().BeFalse();   // no run was created
            (await db.StepEvents.AnyAsync(e => e.EventType == "ProbeRun")).Should().BeFalse();  // no audit event

            var envReloaded = await db.EncompassEnvironments.FindAsync(env.Id);
            envReloaded!.LastProbeSuccess.Should().Be(true);
        }
        try { File.Delete(path); } catch { }
    }

    [Fact]
    public async Task Probe_with_garbled_ciphertext_throws_friendly_error()
    {
        var (db, _, _, _, svc, path) = Wire();
        using (db)
        {
            var wf = new WorkflowService(db);
            var lender = await NewLenderWithUatRun(wf);
            var env = await svc.SaveCredentialsAsync(lender.Id, EnvironmentType.UAT, "BE11111111", "cid", "csec");

            // Tamper with the stored secret bytes via direct EF update.
            env.GetType().GetProperty("ClientIdEnc")!.SetValue(env, new byte[] { 9, 9, 9, 9 });
            await db.SaveChangesAsync();

            var act = () => svc.RunTokenProbeAsync(env.Id);
            await act.Should().ThrowAsync<WorkflowException>().WithMessage("*unreadable*");
        }
        try { File.Delete(path); } catch { }
    }
}
```

- [ ] **Step 2: Implement `Services/EncompassProbeService.cs`**

```csharp
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services.Encompass;

namespace MortgageLaw.EdcTracker.Services;

public record EncompassProbeOutcome(bool Success, int? HttpStatus, int DurationMs, string? Error);

public class EncompassProbeService
{
    private readonly AppDbContext _db;
    private readonly WorkflowService _wf;
    private readonly IEncompassClient _client;
    private readonly CredentialCipher _cipher;

    public EncompassProbeService(AppDbContext db, WorkflowService wf, IEncompassClient client, CredentialCipher cipher)
    {
        _db = db;
        _wf = wf;
        _client = client;
        _cipher = cipher;
    }

    public async Task<EncompassEnvironment> SaveCredentialsAsync(
        Guid lenderId, EnvironmentType env, string instanceId, string clientId, string clientSecret)
    {
        if (string.IsNullOrWhiteSpace(clientId))     throw new WorkflowException("Client ID is required.");
        if (string.IsNullOrWhiteSpace(clientSecret)) throw new WorkflowException("Client Secret is required.");

        var existing = await _db.EncompassEnvironments
            .FirstOrDefaultAsync(e => e.LenderClientId == lenderId && e.EnvironmentType == env);

        var clientIdEnc = _cipher.Encrypt(clientId.Trim());
        var secretEnc   = _cipher.Encrypt(clientSecret);

        if (existing is null)
        {
            existing = EncompassEnvironment.Create(lenderId, env, instanceId, clientIdEnc, secretEnc);
            _db.EncompassEnvironments.Add(existing);
        }
        else
        {
            existing.Update(instanceId, clientIdEnc, secretEnc);
        }
        await _db.SaveChangesAsync();
        return existing;
    }

    public async Task<EncompassProbeOutcome> RunTokenProbeAsync(Guid environmentId, CancellationToken ct = default)
    {
        var env = await _db.EncompassEnvironments.FindAsync(new object?[] { environmentId }, ct)
            ?? throw new WorkflowException("Encompass environment not found.");

        string clientId, clientSecret;
        try
        {
            clientId     = _cipher.Decrypt(env.ClientIdEnc);
            clientSecret = _cipher.Decrypt(env.ClientSecretEnc);
        }
        catch (CryptographicException)
        {
            throw new WorkflowException("Stored credentials are unreadable. Please re-enter them.");
        }

        var sw = Stopwatch.StartNew();
        var result = await _client.AcquireTokenAsync(clientId, clientSecret, env.InstanceId, ct);
        sw.Stop();

        env.RecordProbe(result.Success, result.Error);

        var run = await _db.Runs.Include(r => r.Steps).FirstOrDefaultAsync(
            r => r.LenderClientId == env.LenderClientId
              && r.EnvironmentType == env.EnvironmentType
              && r.Status != RunStatus.Cancelled, ct);
        var step = run?.Steps.FirstOrDefault(s => s.TemplateStepKey == "store_credentials");

        if (step is not null)
        {
            var payload = JsonSerializer.Serialize(new
            {
                kind = "TokenAcquire",
                success = result.Success,
                httpStatus = result.HttpStatus,
                durationMs = (int)sw.ElapsedMilliseconds,
                error = result.Error is null
                    ? null
                    : (result.Error.Length > 500 ? result.Error[..500] : result.Error)
            });
            await _wf.AddSystemEventAsync(step.Id, "ProbeRun", payload);

            if (result.Success && step.Status is not StepStatus.Completed and not StepStatus.Skipped)
            {
                try
                {
                    await _wf.AdvanceStepAsync(step.Id, StepStatus.Completed,
                        note: "Token probe succeeded.", blockerReason: null);
                }
                catch (WorkflowException)
                {
                    // Predecessors not met or invalid transition; probe recorded but step doesn't move.
                }
            }
        }

        await _db.SaveChangesAsync(ct);
        return new EncompassProbeOutcome(result.Success, result.HttpStatus, (int)sw.ElapsedMilliseconds, result.Error);
    }
}
```

- [ ] **Step 3: Register the service in `Program.cs`**

After the `AddHttpClient<IEncompassClient, EncompassClient>()` line from Task 5, add:

```csharp
builder.Services.AddScoped<EncompassProbeService>();
```

- [ ] **Step 4: Run tests**

Run: `dotnet test`
Expected: 47/47 passing (39 prior + 8 new).

If a probe test fails because of file-locking on Windows (the `try { File.Delete(path); } catch { }` swallows it, but the test runner may keep the file handle around), that's harmless — the test still passes. The leftover `edc-probe-*.db` files in `%TEMP%` are also harmless.

- [ ] **Step 5: Commit**

```bash
git add MortgageLaw.EdcTracker/Services/EncompassProbeService.cs tests/EdcTracker.Tests/EncompassProbeServiceTests.cs MortgageLaw.EdcTracker/Program.cs
git commit -m "feat: EncompassProbeService + integration tests"
```

---

### Task 7: Credentials page (Razor + PageModel)

**Files:**
- Create: `MortgageLaw.EdcTracker/Pages/Lenders/Credentials.cshtml`
- Create: `MortgageLaw.EdcTracker/Pages/Lenders/Credentials.cshtml.cs`

- [ ] **Step 1: Create the PageModel**

`MortgageLaw.EdcTracker/Pages/Lenders/Credentials.cshtml.cs`:
```csharp
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;

namespace MortgageLaw.EdcTracker.Pages.Lenders;

public class CredentialsModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly EncompassProbeService _svc;
    public CredentialsModel(AppDbContext db, EncompassProbeService svc) { _db = db; _svc = svc; }

    public LenderClient Lender { get; private set; } = null!;
    public EnvironmentType Env { get; private set; }
    public EncompassEnvironment? Current { get; private set; }
    public IReadOnlyList<WorkflowStepEvent> RecentProbes { get; private set; } = Array.Empty<WorkflowStepEvent>();

    [BindProperty] public string InstanceId { get; set; } = "";
    [BindProperty] public string ClientId { get; set; } = "";
    [BindProperty] public string ClientSecret { get; set; } = "";

    public async Task<IActionResult> OnGetAsync(Guid id, EnvironmentType env)
    {
        var lender = await _db.Lenders.FindAsync(id);
        if (lender is null) return NotFound();
        Lender = lender;
        Env = env;
        Current = await _db.EncompassEnvironments
            .FirstOrDefaultAsync(x => x.LenderClientId == id && x.EnvironmentType == env);
        if (Current is not null) InstanceId = Current.InstanceId;
        await LoadRecentProbesAsync(id, env);
        return Page();
    }

    public async Task<IActionResult> OnPostSaveAsync(Guid id, EnvironmentType env)
    {
        try
        {
            await _svc.SaveCredentialsAsync(id, env, InstanceId, ClientId, ClientSecret);
            TempData["Info"] = "Credentials saved.";
        }
        catch (WorkflowException ex)
        {
            TempData["Error"] = ex.Message;
        }
        return RedirectToPage("Credentials", new { id, env });
    }

    public async Task<IActionResult> OnPostProbeAsync(Guid id, EnvironmentType env)
    {
        var current = await _db.EncompassEnvironments
            .FirstOrDefaultAsync(x => x.LenderClientId == id && x.EnvironmentType == env);
        if (current is null)
        {
            TempData["Error"] = "Save credentials first.";
            return RedirectToPage("Credentials", new { id, env });
        }
        try
        {
            var outcome = await _svc.RunTokenProbeAsync(current.Id);
            if (outcome.Success)
            {
                TempData["Info"] = $"Token probe succeeded ({outcome.DurationMs} ms).";
            }
            else
            {
                var status = outcome.HttpStatus?.ToString() ?? "no response";
                var err = outcome.Error is null ? "" : (outcome.Error.Length > 200 ? outcome.Error[..200] : outcome.Error);
                TempData["Error"] = $"Token probe failed ({status}, {outcome.DurationMs} ms): {err}";
            }
        }
        catch (WorkflowException ex)
        {
            TempData["Error"] = ex.Message;
        }
        return RedirectToPage("Credentials", new { id, env });
    }

    private async Task LoadRecentProbesAsync(Guid lenderId, EnvironmentType env)
    {
        var query =
            from r in _db.Runs
            where r.LenderClientId == lenderId && r.EnvironmentType == env
            from s in r.Steps
            where s.TemplateStepKey == "store_credentials"
            from e in s.Events
            where e.EventType == "ProbeRun"
            orderby e.OccurredUtc descending
            select e;
        RecentProbes = await query.Take(5).ToListAsync();
    }
}
```

- [ ] **Step 2: Create the view**

`MortgageLaw.EdcTracker/Pages/Lenders/Credentials.cshtml`:
```html
@page
@using MortgageLaw.EdcTracker.Models
@model MortgageLaw.EdcTracker.Pages.Lenders.CredentialsModel
@{ ViewData["Title"] = $"{Model.Lender.Name} — {Model.Env} credentials"; }

<p><a asp-page="Detail" asp-route-id="@Model.Lender.Id">&larr; Back to lender</a></p>
<hgroup>
  <h1>Encompass credentials — @Model.Env</h1>
  <p>@Model.Lender.Name</p>
</hgroup>

@if (TempData["Error"] is string err) { <article class="contrast">@err</article> }
@if (TempData["Info"] is string info) { <article>@info</article> }

<form method="post" asp-page-handler="Save" asp-route-id="@Model.Lender.Id" asp-route-env="@Model.Env">
  <label>Instance ID <input asp-for="InstanceId" required></label>
  <label>Client ID
    <input asp-for="ClientId"
           placeholder="@(Model.Current is null ? "" : "(re-enter to change)")"
           autocomplete="off" required>
  </label>
  <label>Client Secret
    <input asp-for="ClientSecret" type="password"
           placeholder="@(Model.Current is null ? "" : "(re-enter to change)")"
           autocomplete="off" required>
  </label>
  <button type="submit">Save credentials</button>
</form>

@if (Model.Current is not null)
{
  <form method="post" asp-page-handler="Probe" asp-route-id="@Model.Lender.Id" asp-route-env="@Model.Env">
    <button type="submit">Test token</button>
  </form>

  @if (Model.RecentProbes.Count > 0)
  {
    <h4>Recent probes</h4>
    <ul>
    @foreach (var e in Model.RecentProbes)
    {
      <li><small>@e.OccurredUtc.ToString("yyyy-MM-dd HH:mm") UTC · <code>@e.PayloadJson</code></small></li>
    }
    </ul>
  }
}
```

- [ ] **Step 3: Build + run tests**

Run: `dotnet build`
Expected: succeeds.

Run: `dotnet test`
Expected: 47/47 passing (no regressions; no new tests in this task).

- [ ] **Step 4: Commit**

```bash
git add MortgageLaw.EdcTracker/Pages/Lenders/Credentials.cshtml MortgageLaw.EdcTracker/Pages/Lenders/Credentials.cshtml.cs
git commit -m "feat: Credentials composer page"
```

---

### Task 8: Detail page — per-env credentials summary + link

**Files:**
- Modify: `MortgageLaw.EdcTracker/Pages/Lenders/Detail.cshtml.cs`
- Modify: `MortgageLaw.EdcTracker/Pages/Lenders/Detail.cshtml`

- [ ] **Step 1: Update `Detail.cshtml.cs`**

Find the existing `DetailModel` class. Add this **field** alongside the existing `_draftsByRun` field:

```csharp
    public List<EncompassEnvironment> EnvCreds { get; private set; } = new();
    public EncompassEnvironment? CredsFor(EnvironmentType env)
        => EnvCreds.FirstOrDefault(x => x.EnvironmentType == env);
```

In `OnGetAsync`, after the existing block that loads `Runs` and `_draftsByRun`, add:

```csharp
        EnvCreds = await _db.EncompassEnvironments
            .Where(x => x.LenderClientId == id)
            .ToListAsync();
```

(Place this before `return Page();`.)

- [ ] **Step 2: Update `Detail.cshtml` — add per-env credentials block**

Find the existing env loop block — it starts with `@foreach (var env in new[] { EnvironmentType.UAT, EnvironmentType.Production })` and each iteration wraps its content in an `<article>`. Inside the `<article>` element, **after** the existing `<header>` line (which shows the env name and run status) and **before** the `@if (run is null)` block, insert this block:

```html
      @{ var creds = Model.CredsFor(env); }
      @if (creds is null)
      {
          <p>
            <small>No credentials stored.
              <a asp-page="Credentials" asp-route-id="@Model.Lender.Id" asp-route-env="@env">Add credentials</a></small>
          </p>
      }
      else
      {
          <p>
            <small>Credentials stored @creds.CredentialsReceivedUtc.ToString("yyyy-MM-dd") UTC.
              Last probe:
              @if (creds.LastProbeSuccess == true) { <span>success @creds.LastProbeUtc?.ToString("yyyy-MM-dd HH:mm") UTC</span> }
              else if (creds.LastProbeSuccess == false) { <span>FAILED @creds.LastProbeUtc?.ToString("yyyy-MM-dd HH:mm") UTC</span> }
              else { <span>never</span> }
              · <a asp-page="Credentials" asp-route-id="@Model.Lender.Id" asp-route-env="@env">Manage</a>
            </small>
          </p>
      }
```

- [ ] **Step 3: Build + run tests**

Run: `dotnet build`
Expected: succeeds.

Run: `dotnet test`
Expected: 47/47 passing.

- [ ] **Step 4: Commit**

```bash
git add MortgageLaw.EdcTracker/Pages/Lenders/Detail.cshtml MortgageLaw.EdcTracker/Pages/Lenders/Detail.cshtml.cs
git commit -m "feat: Detail page shows per-env credentials summary"
```

---

### Task 9: README + real-Encompass verification + tag

**Files:**
- Modify: `README.md`

- [ ] **Step 1: Append a "Token probe" section to `README.md`**

After the existing "Email drafts (v0.2)" section, add:

```markdown
## Encompass token probe (v0.3)

Validate Encompass UAT/Production credentials without leaving the app.

- Open a lender's detail page → click "Add credentials" under the UAT env article → enter Instance ID + Client ID + Client Secret.
- Back on the credentials page, click "Test token" to run an OAuth2 client_credentials call against Encompass.
- On success, step 3 (`store_credentials`) auto-advances to Completed (when prerequisites are met).
- Recent probe outcomes show on the same page; full audit history lives on step 3's events.

Credentials are encrypted at rest via ASP.NET Core Data Protection. Stored DB rows hold encrypted bytes, never plaintext. The Encompass token endpoint and timeout are configurable in `appsettings.json` under the `Encompass` section.
```

- [ ] **Step 2: Final test + build pass**

Run: `dotnet build`
Expected: succeeds.

Run: `dotnet test`
Expected: 47/47 passing.

- [ ] **Step 3: Real-Encompass smoke (manual; do not commit secrets)**

This is the one-time end-to-end verification against your actual UAT instance. The credentials never enter source control.

1. Start the app: `dotnet run --project MortgageLaw.EdcTracker --urls http://localhost:5080`
2. In a browser, open `http://localhost:5080/`.
3. Create a test lender (or open an existing one).
4. Click "Add credentials" under the UAT env article.
5. Enter your real UAT **Instance ID**, **Client ID**, and **Client Secret**.
6. Click **Save credentials** → should see "Credentials saved."
7. Click **Test token**.
   - Expected: green "Token probe succeeded (X ms)." banner.
   - Step 3 (`store_credentials`) should advance to Completed if steps 1 and 2 are already Completed.
   - If the probe fails with `401 invalid_client` or similar, see "Troubleshooting" below.
8. Stop the app.

**Troubleshooting:** If the `client_id` format is wrong for your Encompass deployment, the only line to change is in `MortgageLaw.EdcTracker/Services/Encompass/EncompassClient.cs`:
```csharp
new KeyValuePair<string, string>("client_id", $"{clientId}@encompass:{instanceId}"),
```
Adjust to whatever Encompass Partner Connect's spec requires for your instance. Re-run the test; the mocked unit tests remain green either way because they assert against whatever string format the code produces.

> **Do NOT commit anything from this step.** No real client_id, secret, or instance_id should land in source. If you accidentally typed creds into a test or a config file, revert before continuing.

- [ ] **Step 4: Commit + tag**

```bash
git add README.md
git commit -m "docs: README — token probe section"
git tag v0.3-token-probe
```

- [ ] **Step 5: Verify the tag**

Run: `git tag -l v0.3-token-probe && git show v0.3-token-probe --no-patch --format="%H %s"`
Expected: outputs `v0.3-token-probe` and the most recent commit's SHA + subject (`docs: README — token probe section`).

---

## Self-review notes

- **Spec coverage:** every section of `docs/superpowers/specs/2026-06-01-encompass-token-probe-design.md` maps to a task:
  - §3 (Data model): Task 1 (entity), Task 2 (EF + migration), Task 3 (domain audit hooks).
  - §4 (Encompass client + cipher): Task 4 (CredentialCipher), Task 5 (EncompassClient + options).
  - §5 (Probe orchestration): Task 6.
  - §6 (UI): Task 7 (Credentials page), Task 8 (Detail page integration).
  - §7 (Error handling): covered across Tasks 1, 6, 7 (TempData wiring in 7).
  - §8 (Testing): EncompassEnvironmentTests (T1), CredentialCipherTests (T4), EncompassClientTests (T5), EncompassProbeServiceTests (T6).
  - §8.2 (Real-Encompass verification): Task 9, Step 3.
  - §9 (Deferrals): none of those features appear in any task — correctly absent.
- **Test count:** 25 (prior) + 6 (T1) + 2 (T4) + 6 (T5) + 8 (T6) = **47 passing at end**.
- **Placeholder scan:** zero "TBD"/"TODO"/"implement later". The Encompass `client_id` format ambiguity has an explicit resolution path in Task 9 Step 3's troubleshooting note.
- **Type consistency:**
  - `EncompassEnvironment.Create` / `Update` signatures match the entity body in T1, the probe service uses in T6, and the page model uses in T7.
  - `EncompassTokenResult` shape used in `EncompassClient` (T5) matches probe service consumption (T6) and outcome record (T6).
  - `EncompassProbeOutcome` referenced in T6 service is also the return type used in the page handler in T7.
  - `WorkflowService.AddSystemEventAsync(stepId, eventType, payloadJson)` signature is consistent in T3 (definition) and T6 (usage).
- **Commit cadence:** 9 commits + 1 tag = 10 atomic units. Matches the v0.1 / v0.2 cadence.
- **Tag name:** `v0.3-token-probe` (consistent with `v0.1-spine`, `v0.2-emails`).
