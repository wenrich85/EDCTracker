# Encompass Token-Acquire Probe (v0.3) — Design

**Status:** approved 2026-06-01 (pending file-level review)
**Builds on:** v0.2-emails (`docs/superpowers/specs/2026-05-28-email-drafts-design.md`, tag `v0.2-emails`).
**Architectural posture:** extend v0.1-spine in place. No layered solution, no React, no auth, no background jobs. Zero new NuGet dependencies.

---

## 1. Goal and scope

Validate Encompass UAT/Production credentials without leaving the app. The user enters Client ID, Client Secret, and Instance ID for a lender's environment; clicks Test token; the app performs the OAuth2 client_credentials flow against Encompass Partner Connect; on success, step 3 (`store_credentials`) auto-advances to Completed.

**In scope for v0.3.**
- New `EncompassEnvironment` aggregate per `(LenderClient, EnvironmentType)`.
- Client ID and Client Secret encrypted at rest via ASP.NET Core `IDataProtector` (DPAPI-backed on Windows).
- `IEncompassClient` interface + real `EncompassClient` implementation that performs the OAuth2 POST.
- `EncompassProbeService` orchestrates: load env → decrypt → call client → record outcome → write `ProbeRun` audit event → auto-advance step 3 when eligible.
- New `/Lenders/Credentials?id={lenderId}&env={UAT|Production}` page (form + Test button + recent-probe list).
- Detail page gains a per-env "Credentials" link/summary in each env article header.
- Domain additions: `WorkflowStep.AppendSystemEvent`, `OnboardingRun.AppendStepSystemEvent`, `WorkflowService.AddSystemEventAsync`.

**Out of scope for v0.3 (explicitly deferred).**
- Polly retry / circuit breaker. Single HTTP attempt; user clicks Test again to retry.
- Token caching. Discard `access_token` after recording success.
- Persona/loan/document probes (steps 4-7, 8, 13 from the 14-step workflow). Each gets its own slice.
- Dedicated `EncompassProbe` history table. Audit history rides on the existing `WorkflowStepEvent` log.
- Auto-generating the `persona_setup_instructions` email draft on probe success (the v1.1 design's event-handler architecture).
- `PersonaName`, `ApiUserName`, `TestLoanNumber` columns on `EncompassEnvironment`. Added in v0.4 when their probes ship.
- Health checks, runbook, accessibility audit (Phase 5 of the v1.1 plan).
- Auth / multi-user / concurrency tokens.

---

## 2. Architecture

```
MortgageLaw.EdcTracker/
├── Models/
│   ├── EncompassEnvironment.cs                       NEW aggregate
│   ├── WorkflowStep.cs                               MODIFIED: AppendSystemEvent
│   └── OnboardingRun.cs                              MODIFIED: AppendStepSystemEvent
├── Services/
│   ├── Encompass/
│   │   ├── IEncompassClient.cs                       NEW interface
│   │   ├── EncompassClient.cs                        NEW real client
│   │   ├── EncompassClientOptions.cs                 NEW options binding
│   │   └── EncompassTokenResult.cs                   NEW outcome record
│   ├── CredentialCipher.cs                           NEW IDataProtector wrapper
│   ├── EncompassProbeService.cs                      NEW orchestrator
│   └── WorkflowService.cs                            MODIFIED: AddSystemEventAsync
├── Pages/Lenders/
│   ├── Credentials.cshtml                            NEW form page
│   ├── Credentials.cshtml.cs                         NEW PageModel
│   ├── Detail.cshtml                                 MODIFIED: per-env credentials block
│   └── Detail.cshtml.cs                              MODIFIED: load EncompassEnvironments
├── Data/AppDbContext.cs                              MODIFIED: DbSet + indexes + FK
├── Migrations/{ts}_AddEncompassEnvironments.cs       NEW migration
├── Program.cs                                        MODIFIED: AddDataProtection + DI lines
└── appsettings.json                                  MODIFIED: Encompass section
```

**Data flow (happy path):**

1. User navigates to lender detail → clicks "Add credentials" link in the UAT env article → lands at `/Lenders/Credentials?id={lenderId}&env=UAT`.
2. User enters Instance ID + Client ID + Client Secret → POST Save → `EncompassProbeService.SaveCredentialsAsync(...)` encrypts both secrets via `CredentialCipher` and persists `EncompassEnvironment`.
3. Page reloads; "Test token" button now visible.
4. User clicks Test token → POST Probe → `EncompassProbeService.RunTokenProbeAsync(envId)`.
5. Service loads env, decrypts, calls `IEncompassClient.AcquireTokenAsync(...)` (OAuth2 POST).
6. On result: writes `ProbeRun` audit event onto step 3's history via `WorkflowService.AddSystemEventAsync(...)`. Updates `env.LastProbeUtc / LastProbeSuccess / LastProbeError`.
7. On success: tries `WorkflowService.AdvanceStepAsync(step3.Id, Completed, ...)`. If prerequisites aren't met, the `WorkflowException` is caught and swallowed (probe still recorded, step doesn't move).
8. Page reloads, showing TempData banner + the recent-probes list with the new event.

**DI registrations (added to `Program.cs`):**

```csharp
builder.Services.AddDataProtection();
builder.Services.AddSingleton<CredentialCipher>();
builder.Services.Configure<EncompassClientOptions>(builder.Configuration.GetSection("Encompass"));
builder.Services.AddHttpClient<IEncompassClient, EncompassClient>();
builder.Services.AddScoped<EncompassProbeService>();
```

**Zero new NuGet packages.** `Microsoft.AspNetCore.DataProtection` is in the Web SDK. `HttpClient` and `IHttpClientFactory` are framework. `System.Text.Json` is built-in.

---

## 3. Domain model

### 3.1 `EncompassEnvironment` aggregate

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
        byte[] clientIdEnc, byte[] clientSecretEnc);

    public void Update(string instanceId, byte[] clientIdEnc, byte[] clientSecretEnc);
    public void RecordProbe(bool success, string? errorSnippet);
}
```

Invariants (enforced in `Create` and `Update`):
- `instanceId` non-whitespace after trim → `WorkflowException("Instance ID is required.")`.
- `clientIdEnc.Length > 0` → `WorkflowException("Client ID is required.")`.
- `clientSecretEnc.Length > 0` → `WorkflowException("Client Secret is required.")`.
- The byte-array length check is the load-bearing one — the service is responsible for not handing in `_cipher.Encrypt("")`. Service performs its own plaintext non-whitespace validation before encryption.

`RecordProbe` truncates `errorSnippet` to 200 characters and assigns `LastProbeUtc = DateTime.UtcNow`. On `success == true`, `LastProbeError` is set to `null`.

### 3.2 EF mapping

```csharp
public DbSet<EncompassEnvironment> EncompassEnvironments => Set<EncompassEnvironment>();

// in OnModelCreating, before the convention loop:
b.Entity<EncompassEnvironment>(e =>
{
    e.HasOne<LenderClient>().WithMany().HasForeignKey(x => x.LenderClientId).OnDelete(DeleteBehavior.Cascade);
    e.HasIndex(x => new { x.LenderClientId, x.EnvironmentType }).IsUnique();
});
```

The existing `ValueGenerated.Never` + enum-as-string convention loop picks up `EncompassEnvironment.Id` and `EnvironmentType` automatically.

`ClientIdEnc` / `ClientSecretEnc` map to SQLite BLOB columns by default for `byte[]`. No explicit configuration needed.

Migration name: `AddEncompassEnvironments`.

### 3.3 Domain additions for audit events

Both methods preserve the existing pattern: events flow through the aggregate root, not direct `_db.StepEvents.Add(...)`.

`WorkflowStep.cs`:
```csharp
public void AppendSystemEvent(string eventType, string payloadJson)
{
    _events.Add(WorkflowStepEvent.Create(Id, ActorType.System, eventType, payloadJson));
}
```

`OnboardingRun.cs`:
```csharp
public void AppendStepSystemEvent(Guid stepId, string eventType, string payloadJson)
    => (_steps.FirstOrDefault(s => s.Id == stepId) ?? throw new WorkflowException("Step not found."))
        .AppendSystemEvent(eventType, payloadJson);
```

`WorkflowService.cs` gets a new public method, mirroring the shape of `AddNoteAsync` and `ReassignAsync`:
```csharp
public async Task AddSystemEventAsync(Guid stepId, string eventType, string payloadJson)
{
    var run = await RunForStepAsync(stepId);
    run.AppendStepSystemEvent(stepId, eventType, payloadJson);
    await _db.SaveChangesAsync();
}
```

---

## 4. Encompass client

### 4.1 Interface and outcome record

```csharp
public interface IEncompassClient
{
    Task<EncompassTokenResult> AcquireTokenAsync(
        string clientId, string clientSecret, string instanceId, CancellationToken ct);
}

public record EncompassTokenResult(
    bool Success,
    int? HttpStatus,        // null when no response (timeout / network exception)
    string? AccessToken,
    int? ExpiresIn,
    string? Error);         // raw error body or exception message
```

### 4.2 Options

```csharp
public class EncompassClientOptions
{
    public string TokenEndpoint { get; set; } = "https://api.elliemae.com/oauth2/v2/token";
    public string Scope { get; set; } = "lp";
    public int TimeoutSeconds { get; set; } = 10;
}
```

Bound from `appsettings.json`:
```json
"Encompass": {
  "TokenEndpoint": "https://api.elliemae.com/oauth2/v2/token",
  "Scope": "lp",
  "TimeoutSeconds": 10
}
```

### 4.3 Real client

```csharp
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

**Implementation note:** the `{clientId}@encompass:{instanceId}` composition is the documented Partner Connect convention. If the live Encompass UAT response indicates the format is wrong (e.g. instance must be a header, not part of client_id), only this one line changes. The implementer should verify against the real UAT instance during the implementation smoke step.

**No Polly, no caching, no automatic retry.** Single attempt per call.

### 4.4 `CredentialCipher`

```csharp
public class CredentialCipher
{
    private readonly IDataProtector _protector;

    public CredentialCipher(IDataProtectionProvider dp)
        => _protector = dp.CreateProtector("EncompassCredentials.v1");

    public byte[] Encrypt(string plaintext) => _protector.Protect(Encoding.UTF8.GetBytes(plaintext));

    public string Decrypt(byte[] ciphertext) => Encoding.UTF8.GetString(_protector.Unprotect(ciphertext));
}
```

The `"EncompassCredentials.v1"` purpose string is stable for v0.3; future key rotation can introduce a v2 purpose without disturbing v1 ciphertexts.

**Per-machine key ring caveat.** ASP.NET Core's default Data Protection stores keys under `%LOCALAPPDATA%\ASP.NET\DataProtection-Keys\{app-name}` on Windows. Moving the DB to another machine without the key ring renders stored secrets unreadable. Acceptable for v0.3 single-developer deployment. The probe service catches `CryptographicException` on decrypt and rethrows as `WorkflowException("Stored credentials are unreadable. Please re-enter them.")`.

---

## 5. Probe orchestration service

```csharp
public class EncompassProbeService
{
    private readonly AppDbContext _db;
    private readonly WorkflowService _wf;
    private readonly IEncompassClient _client;
    private readonly CredentialCipher _cipher;

    public EncompassProbeService(AppDbContext db, WorkflowService wf,
        IEncompassClient client, CredentialCipher cipher);

    public async Task<EncompassEnvironment> SaveCredentialsAsync(
        Guid lenderId, EnvironmentType env, string instanceId, string clientId, string clientSecret);

    public async Task<EncompassProbeOutcome> RunTokenProbeAsync(
        Guid environmentId, CancellationToken ct = default);
}

public record EncompassProbeOutcome(bool Success, int? HttpStatus, int DurationMs, string? Error);
```

### 5.1 `SaveCredentialsAsync`

Order of operations:
1. Throw `WorkflowException` if `clientId` or `clientSecret` is whitespace-only (plaintext check; the entity-level check catches empty byte arrays as belt-and-suspenders).
2. Query for existing `EncompassEnvironment` for `(lenderId, env)`.
3. Encrypt both secrets via `_cipher.Encrypt(...)`. The `clientId` is trimmed before encryption; `clientSecret` is encrypted verbatim (whitespace inside a secret is meaningful).
4. If no existing record: call `EncompassEnvironment.Create(...)` and `_db.EncompassEnvironments.Add(...)`.
5. If existing record: call `existing.Update(...)`.
6. `SaveChangesAsync`.

Returns the persisted entity.

### 5.2 `RunTokenProbeAsync`

Order of operations:
1. Load `EncompassEnvironment` by id. Throw `WorkflowException("Encompass environment not found.")` if missing.
2. Decrypt both secrets. Catch `CryptographicException`, rethrow as `WorkflowException("Stored credentials are unreadable. Please re-enter them.")`.
3. Start a `Stopwatch`. Call `_client.AcquireTokenAsync(...)`. Stop the stopwatch.
4. Call `env.RecordProbe(result.Success, result.Error)`.
5. Find the active `store_credentials` step for this lender+env:
   ```csharp
   var run = await _db.Runs.Include(r => r.Steps).FirstOrDefaultAsync(
       r => r.LenderClientId == env.LenderClientId
         && r.EnvironmentType == env.EnvironmentType
         && r.Status != RunStatus.Cancelled, ct);
   var step = run?.Steps.FirstOrDefault(s => s.TemplateStepKey == "store_credentials");
   ```
6. If `step is not null`:
   a. Serialize a `ProbeRun` payload: `{ kind: "TokenAcquire", success, httpStatus, durationMs, error (truncated 500) }`.
   b. Call `_wf.AddSystemEventAsync(step.Id, "ProbeRun", payload)`.
   c. If `result.Success && step.Status is not Completed and not Skipped`:
      - Try `_wf.AdvanceStepAsync(step.Id, Completed, note: "Token probe succeeded.", blockerReason: null)`.
      - Catch `WorkflowException` and swallow. (Predecessors not met; probe still recorded.)
7. `SaveChangesAsync(ct)` to persist `env.RecordProbe` mutations.
8. Return `EncompassProbeOutcome`.

**Three `SaveChangesAsync` calls in the worst case** (one inside `AddSystemEventAsync`, one inside `AdvanceStepAsync`, one final for the env mutations). Acceptable for v0.3.

**`step.Status` guard** prevents re-advancing an already-Completed step when the user runs the probe again later (e.g., to verify rotated secrets).

---

## 6. UI surface

### 6.1 Detail page additions

`DetailModel` gains:
```csharp
public List<EncompassEnvironment> EnvCreds { get; private set; } = new();
public EncompassEnvironment? CredsFor(EnvironmentType env)
    => EnvCreds.FirstOrDefault(x => x.EnvironmentType == env);
```

In `OnGetAsync`, after the existing run + draft loading:
```csharp
EnvCreds = await _db.EncompassEnvironments
    .Where(x => x.LenderClientId == id)
    .ToListAsync();
```

In `Detail.cshtml`, inside the env-loop `<article>` (near the header, before the next-action line), add:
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

### 6.2 New `/Lenders/Credentials` page

**Route:** `/Lenders/Credentials?id={lenderId}&env={UAT|Production}`. The `env` parameter is bound via `OnGetAsync(Guid id, EnvironmentType env)` — ASP.NET Core's enum binding handles the string-to-enum conversion.

**PageModel responsibilities:**
- Inject `AppDbContext` and `EncompassProbeService`.
- `OnGetAsync`: load lender (404 if missing), look up existing `EncompassEnvironment`, populate `InstanceId` field (NOT `ClientId` or `ClientSecret` — leaving those blank with placeholder "(unchanged unless you re-enter)"), load up to 5 recent `ProbeRun` step events for display.
- `OnPostSaveAsync`: call `_svc.SaveCredentialsAsync(...)`. Set `TempData["Info"]` on success, `TempData["Error"]` on `WorkflowException`. Redirect back to the same page.
- `OnPostProbeAsync`: look up the current env record; if missing, `TempData["Error"] = "Save credentials first."` and redirect. Otherwise call `_svc.RunTokenProbeAsync(env.Id)`. Set `TempData["Info"]` or `TempData["Error"]` based on outcome. Redirect back.

**Recent probes query (in `OnGetAsync`):**

```csharp
var stepEventQuery =
    from r in _db.Runs
    where r.LenderClientId == lenderId && r.EnvironmentType == env
    from s in r.Steps
    where s.TemplateStepKey == "store_credentials"
    from e in s.Events
    where e.EventType == "ProbeRun"
    orderby e.OccurredUtc descending
    select e;
RecentProbes = await stepEventQuery.Take(5).ToListAsync();
```

**View structure:**
- Back link to Detail.
- `<hgroup>` with lender name + env.
- `TempData["Error"]` and `TempData["Info"]` banners.
- Save form (Instance ID, Client ID, Client Secret-as-password).
- If `Current` env record exists: Test token form button + Recent probes `<ul>`.
- The recent probes list renders each event's `OccurredUtc` and raw `PayloadJson` (in a `<code>` tag) — operators can read the JSON directly; no parsing needed for v0.3.

### 6.3 UX caveat: re-saving without re-typing the secret

The Save form leaves `Client ID` and `Client Secret` blank when an existing record is present, with placeholder text "(unchanged unless you re-enter)". Submitting Save with blank secrets throws (the service's plaintext validation rejects empty strings). For v0.3, re-saving requires re-entering all three fields. Smarter pass-through (only update changed fields) lands in v0.4.

---

## 7. Error handling

| Where | Failure | Surface |
|---|---|---|
| `SaveCredentialsAsync` | Empty `clientId` / `clientSecret` (whitespace) | `WorkflowException("Client ID is required.")` / `("Client Secret is required.")` → `TempData["Error"]` |
| `EncompassEnvironment.Create`/`Update` | Empty `instanceId` (backstop) | `WorkflowException("Instance ID is required.")` |
| `RunTokenProbeAsync` | Env not found by id | `WorkflowException("Encompass environment not found.")` — defensive; UI hides Probe button when missing |
| `RunTokenProbeAsync` | `IDataProtector.Unprotect` throws | Caught as `CryptographicException`, rethrown as `WorkflowException("Stored credentials are unreadable. Please re-enter them.")` |
| `EncompassClient.AcquireTokenAsync` | HTTP 4xx/5xx | Returned as `EncompassTokenResult(false, status, …, raw)` — NOT thrown |
| `EncompassClient.AcquireTokenAsync` | `TaskCanceledException` (timeout) | Returned as `(false, null, …, "Timeout: …")` |
| `EncompassClient.AcquireTokenAsync` | `HttpRequestException` (DNS/TLS/network) | Returned as `(false, null, …, ex.Message)` |
| `RunTokenProbeAsync` | Auto-advance fails (prereqs not met) | `WorkflowException` from `AdvanceStepAsync` caught and swallowed; probe outcome still recorded |
| `RunTokenProbeAsync` | No active run for this lender+env | `step is null` skips audit-event write; `env.LastProbe*` still updated |
| Anywhere | DB / framework exception | Bubbles to 500 (consistent with v0.1-spine) |

**Concurrency:** no rowversion / If-Match tokens, last-write-wins. Acceptable for single-user deployment.

**Secret hygiene:** plaintext `Client Secret` exists in three places during a Save request — form POST body, `[BindProperty]` field, local variable in `SaveCredentialsAsync`. After `_cipher.Encrypt(...)`, only ciphertext bytes survive. No `SecureString` or memory zeroing for v0.3; the runtime's normal string lifetime is acceptable for the local-only deployment.

**Encompass error bodies** are stored verbatim in `EncompassTokenResult.Error`, truncated to 500 chars in the audit-event payload and 200 chars in `EncompassEnvironment.LastProbeError`. No regex parsing — keep it raw for debugging.

---

## 8. Testing

Suite count goes from 25 → ~33. Five new test files.

### 8.1 New test files

| File | Tests |
|---|---|
| `EncompassEnvironmentTests.cs` | `Create_rejects_empty_instanceId`, `Create_rejects_empty_clientIdEnc`, `Create_rejects_empty_clientSecretEnc`, `RecordProbe_truncates_error_to_200_chars`, `RecordProbe_clears_error_on_success`, `Update_changes_all_three_fields_when_provided` |
| `CredentialCipherTests.cs` | `Encrypt_then_decrypt_round_trips_utf8`, `Decrypt_throws_CryptographicException_for_garbage_bytes` (uses `EphemeralDataProtectionProvider` so tests are self-contained, no key-ring dependency) |
| `EncompassClientTests.cs` | `Returns_success_for_200_with_token_json`, `Returns_failure_for_401_with_error_body`, `Returns_failure_with_null_status_on_TaskCanceledException`, `Returns_failure_with_null_status_on_HttpRequestException`, `Posts_form_encoded_body_with_grant_type_client_credentials`, `Composes_client_id_with_instance_id_suffix`. Uses a custom `HttpMessageHandler` test double that captures the outgoing request and returns canned responses. |
| `EncompassProbeServiceTests.cs` | `Save_creates_env_record_with_encrypted_creds`, `Save_updates_existing_env_record`, `Save_rejects_empty_client_id_plaintext`, `Probe_success_records_audit_event_and_advances_step3`, `Probe_failure_records_audit_event_without_advancing`, `Probe_success_with_unfulfilled_prereqs_records_but_does_not_advance`, `Probe_with_no_active_run_updates_env_but_skips_audit`, `Probe_with_garbled_ciphertext_throws_friendly_error`. Uses real SQLite + a stub `IEncompassClient` returning configurable canned results. |
| (no new page-level smoke) | The Credentials page's POST handlers are thin wrappers over the probe service; integration tests above cover the orchestration. Skipping `WebApplicationFactory` for v0.3. |

### 8.2 Real-Encompass verification

After all tests are green and before tagging, the implementer runs the app against your actual UAT instance:
1. Start the app.
2. Create a test lender (or use an existing one).
3. Navigate to its Credentials page.
4. Enter real UAT Instance ID + Client ID + Client Secret.
5. Click Test token. Expect a green success banner with a non-trivial `DurationMs`.
6. Confirm step 3 (`store_credentials`) is now Completed in the workflow.

If the live API returns a different shape or rejects the `{clientId}@encompass:{instanceId}` format, the implementer adapts `EncompassClient.AcquireTokenAsync` to match. The change is localized; mocked tests still pass.

This verification is **not** committed to the test suite (we don't ship real credentials in CI). It's a one-time smoke step documented in the implementation plan's final task.

### 8.3 Coverage matrix vs. requirements

| Requirement | Covered by |
|---|---|
| Instance ID / Client ID / Client Secret required | `EncompassEnvironmentTests.Create_rejects_*` + `EncompassProbeServiceTests.Save_rejects_empty_client_id_plaintext` |
| Encryption at rest | `CredentialCipherTests.Encrypt_then_decrypt_round_trips_utf8` + `EncompassProbeServiceTests.Save_creates_env_record_with_encrypted_creds` (asserts persisted bytes ≠ plaintext) |
| OAuth2 client_credentials POST shape | `EncompassClientTests.Posts_form_encoded_body_*` + `Composes_client_id_with_instance_id_suffix` |
| Network/timeout/HTTP-error handling | `EncompassClientTests.Returns_failure_*` |
| Probe outcome recorded on env entity | All `EncompassProbeServiceTests.Probe_*` assert `env.LastProbe*` after each run |
| Audit event on step 3 | `Probe_success_records_audit_event_and_advances_step3` + `Probe_failure_records_audit_event_without_advancing` |
| Auto-advance step 3 on success | `Probe_success_records_audit_event_and_advances_step3` |
| Auto-advance skipped when prereqs not done | `Probe_success_with_unfulfilled_prereqs_records_but_does_not_advance` |
| Graceful when no active run exists | `Probe_with_no_active_run_updates_env_but_skips_audit` |
| Unreadable credentials surface clear error | `Probe_with_garbled_ciphertext_throws_friendly_error` |

---

## 9. Out-of-scope: explicit deferrals

These items appeared in the v1.1 PDF's Encompass-integration section and are *intentionally absent* from v0.3.

| Deferred | Reason |
|---|---|
| Polly retry + circuit breaker | Single attempt per probe is fine for v0.3. Shared retry/timeout policy earns its keep when more probes ship in v0.4+. |
| Token caching (`EncompassTokenService`) | Token-acquire probe doesn't reuse the token. Persona / loan probes in v0.4 will, and `EncompassTokenService` ships then. |
| Dedicated `EncompassProbe` table | The existing `WorkflowStepEvent` audit log captures the necessary history. A dedicated table earns its keep when we need cross-lender probe analytics. |
| `PersonaName` / `ApiUserName` / `TestLoanNumber` columns | Belong to later probes. Adding now without consumers is YAGNI. |
| Auto-generate `persona_setup_instructions` email draft on probe success | Requires an event-handler architecture (domain events → handlers). v0.3 stays with manual email generation per v0.2. |
| Auth / multi-user / role checks on Credentials page | No auth in v0.1-spine. Adds in v0.4 or later. |
| HTTPS-only enforcement / HSTS | Local-only deployment. Production deployment in a future release adds the binding. |
| Health endpoint for Encompass reachability | Phase 5 hardening. |
| Polishing UI of the "Recent probes" list (parsed JSON, sortable, colored) | Raw JSON is enough for v0.3. UI polish in v0.4. |

---

## 10. Migration / deployment notes

- No new NuGet dependencies. `Microsoft.AspNetCore.DataProtection` is in the Web SDK.
- New EF migration: `AddEncompassEnvironments`. Applies on startup. SQLite file unchanged path.
- New appsettings section `Encompass` with `TokenEndpoint`, `Scope`, `TimeoutSeconds`. The defaults in code match the appsettings defaults; appsettings overrides if present.
- ASP.NET Core Data Protection key ring lands under `%LOCALAPPDATA%\ASP.NET\DataProtection-Keys\{app-name}`. Back this up alongside the SQLite DB if you ever want portability.
- Tag at end: `v0.3-encompass-token-probe`.

---

## 11. Self-review

- **Placeholder scan:** zero TBD / TODO. The Encompass `client_id` format is noted as "verify against real UAT during implementation" with a one-line fallback path documented.
- **Internal consistency:** data model (§3) → client (§4) → orchestration (§5) → UI (§6) → error handling (§7) → testing (§8) are all aligned. The `WorkflowStepEvent` audit channel is consistently the source of probe history across §3.3, §5.2, §6.2, §8.
- **Scope:** focused enough for a single implementation plan, sized roughly the same as v0.2 emails.
- **Ambiguity:** the only ambiguity worth calling out is the `{clientId}@encompass:{instanceId}` format. §4.3 makes the resolution path explicit ("verify against real UAT; only this line changes").
