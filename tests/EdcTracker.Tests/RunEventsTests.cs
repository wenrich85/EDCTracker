using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class RunEventsTests : IDisposable
{
    private readonly string _dbPath;
    private readonly string _artifactRoot;
    private readonly AppDbContext _db;
    private readonly WorkflowService _wf;
    private readonly RunService _runSvc;

    public RunEventsTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"edc-runevents-{Guid.NewGuid():N}.db");
        _artifactRoot = Path.Combine(Path.GetTempPath(), $"edc-artifacts-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_artifactRoot);

        var opts = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={_dbPath}").Options;
        _db = new AppDbContext(opts);
        _db.Database.EnsureCreated();
        DbSeeder.SeedAsync(_db).GetAwaiter().GetResult();

        var storageOpts = Options.Create(new AttachmentStorageOptions { RootPath = _artifactRoot, MaxBytes = 10_000_000 });
        _wf = new WorkflowService(_db);
        _runSvc = new RunService(_db, storageOpts);
    }

    public void Dispose()
    {
        _db.Dispose();
        try { File.Delete(_dbPath); } catch { }
        try { if (Directory.Exists(_artifactRoot)) Directory.Delete(_artifactRoot, recursive: true); } catch { }
    }

    private async Task<(LenderClient lender, OnboardingRun run)> SeedStartedUat()
    {
        var lender = await _wf.CreateLenderAsync("Acme", $"acme-{Guid.NewGuid():N}"[..12], "Dana", "dana@acme.test", startUat: true);
        var run = await _db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        return (lender, run);
    }

    [Fact]
    public async Task Starting_a_run_emits_RunStarted_event()
    {
        var (_, run) = await SeedStartedUat();
        var evs = await _db.RunEvents.Where(e => e.OnboardingRunId == run.Id).ToListAsync();
        evs.Should().ContainSingle(e => e.EventType == "RunStarted");
    }

    [Fact]
    public async Task Cancelling_a_run_emits_RunCancelled_event()
    {
        var (_, run) = await SeedStartedUat();
        await _runSvc.CancelAsync(run.Id);
        var evs = await _db.RunEvents.Where(e => e.OnboardingRunId == run.Id).ToListAsync();
        evs.Should().Contain(e => e.EventType == "RunCancelled");
    }

    [Fact]
    public async Task Cancelling_with_reason_embeds_reason_in_payload()
    {
        var (_, run) = await SeedStartedUat();
        await _runSvc.CancelAsync(run.Id, "lender backed out");
        var cancelEvent = await _db.RunEvents.SingleAsync(e => e.OnboardingRunId == run.Id && e.EventType == "RunCancelled");
        cancelEvent.PayloadJson.Should().Contain("lender backed out");
    }

    [Fact]
    public async Task Cancelling_with_reason_containing_quote_escapes_json()
    {
        var (_, run) = await SeedStartedUat();
        await _runSvc.CancelAsync(run.Id, "said \"no thanks\"");
        var cancelEvent = await _db.RunEvents.SingleAsync(e => e.OnboardingRunId == run.Id && e.EventType == "RunCancelled");
        // Payload should be valid JSON with the quote escaped
        cancelEvent.PayloadJson.Should().Contain("\\\"no thanks\\\"");
    }

    [Fact]
    public async Task Completing_a_run_emits_RunCompleted_event_exactly_once()
    {
        var (_, run) = await SeedStartedUat();
        foreach (var step in run.Steps.OrderBy(s => s.SequenceNumber))
        {
            await _wf.AdvanceStepAsync(step.Id, StepStatus.Completed, note: null, blockerReason: null);
        }

        var completionEvents = await _db.RunEvents
            .Where(e => e.OnboardingRunId == run.Id && e.EventType == "RunCompleted")
            .ToListAsync();
        completionEvents.Should().HaveCount(1);
    }

    [Fact]
    public async Task Promoting_to_Production_emits_RunPromoted_on_UAT_and_RunStarted_on_Prod()
    {
        var (_, uat) = await SeedStartedUat();
        foreach (var step in uat.Steps.OrderBy(s => s.SequenceNumber))
        {
            await _wf.AdvanceStepAsync(step.Id, StepStatus.Completed, note: null, blockerReason: null);
        }

        var prod = await _wf.PromoteToProductionAsync(uat.Id);

        var uatEvents = await _db.RunEvents.Where(e => e.OnboardingRunId == uat.Id).ToListAsync();
        uatEvents.Should().Contain(e => e.EventType == "RunPromoted");

        var prodEvents = await _db.RunEvents.Where(e => e.OnboardingRunId == prod.Id).ToListAsync();
        prodEvents.Should().Contain(e => e.EventType == "RunStarted");
    }
}
