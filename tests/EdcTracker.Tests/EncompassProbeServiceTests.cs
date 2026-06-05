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
        db.Database.EnsureCreated();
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
            step3After.Events.Should().Contain(e => e.EventType == AuditEventType.TokenProbe);

            var probeEvent = step3After.Events.Single(e => e.EventType == AuditEventType.TokenProbe);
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
            step3After.Events.Should().Contain(e => e.EventType == AuditEventType.TokenProbe);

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
            step3After.Events.Should().Contain(e => e.EventType == AuditEventType.TokenProbe);   // but audit recorded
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
            (await db.StepEvents.AnyAsync(e => e.EventType == AuditEventType.TokenProbe)).Should().BeFalse();  // no audit event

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
