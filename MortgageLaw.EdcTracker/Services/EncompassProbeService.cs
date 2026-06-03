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
            await _wf.AddSystemEventAsync(step.Id, AuditEventType.TokenProbe, payload);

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

    public async Task DeleteCredentialsAsync(Guid environmentId)
    {
        var env = await _db.EncompassEnvironments.FindAsync(environmentId)
            ?? throw new WorkflowException("Credentials not found.");
        _db.EncompassEnvironments.Remove(env);
        await _db.SaveChangesAsync();
    }
}
