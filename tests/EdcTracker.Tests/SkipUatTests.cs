using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class SkipUatTests : IDisposable
{
    private readonly string _dbPath;
    private readonly AppDbContext _db;
    private readonly WorkflowService _wf;

    public SkipUatTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"edc-skipuat-{Guid.NewGuid():N}.db");
        var opts = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={_dbPath}").Options;
        _db = new AppDbContext(opts);
        _db.Database.EnsureCreated();
        DbSeeder.SeedAsync(_db).GetAwaiter().GetResult();
        _wf = new WorkflowService(_db);
    }

    public void Dispose()
    {
        _db.Dispose();
        try { File.Delete(_dbPath); } catch { }
    }

    [Fact]
    public async Task Starting_a_Production_run_with_no_UAT_succeeds()
    {
        var lender = await _wf.CreateLenderAsync("Acme", $"acme-{Guid.NewGuid():N}"[..12], "Dana", "dana@acme.test", startUat: false);
        var prod = await _wf.StartRunAsync(lender.Id, EnvironmentType.Production);

        prod.EnvironmentType.Should().Be(EnvironmentType.Production);
        prod.Status.Should().Be(RunStatus.InProgress);
        var uatExists = await _db.Runs.AnyAsync(r => r.LenderClientId == lender.Id && r.EnvironmentType == EnvironmentType.UAT);
        uatExists.Should().BeFalse();
    }

    [Fact]
    public async Task Starting_a_Production_run_with_no_UAT_moves_lender_to_InOnboarding()
    {
        var lender = await _wf.CreateLenderAsync("Acme", $"acme-{Guid.NewGuid():N}"[..12], "Dana", "dana@acme.test", startUat: false);
        lender.Status.Should().Be(LenderStatus.Prospect);

        await _wf.StartRunAsync(lender.Id, EnvironmentType.Production);

        var reloaded = await _db.Lenders.FindAsync(lender.Id);
        reloaded!.Status.Should().Be(LenderStatus.InOnboarding);
    }

    [Fact]
    public async Task Production_run_started_without_UAT_emits_skippedUat_in_RunStarted_payload()
    {
        var lender = await _wf.CreateLenderAsync("Acme", $"acme-{Guid.NewGuid():N}"[..12], "Dana", "dana@acme.test", startUat: false);
        var prod = await _wf.StartRunAsync(lender.Id, EnvironmentType.Production);

        var runStarted = await _db.RunEvents.SingleAsync(e => e.OnboardingRunId == prod.Id && e.EventType == "RunStarted");
        runStarted.PayloadJson.Should().Contain("\"skippedUat\":true");
    }

    [Fact]
    public async Task Production_run_promoted_from_UAT_does_NOT_have_skippedUat_marker()
    {
        var lender = await _wf.CreateLenderAsync("Acme", $"acme-{Guid.NewGuid():N}"[..12], "Dana", "dana@acme.test", startUat: true);
        var uat = await _db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        foreach (var step in uat.Steps.OrderBy(s => s.SequenceNumber))
            await _wf.AdvanceStepAsync(step.Id, StepStatus.Completed, null, null);

        var prod = await _wf.PromoteToProductionAsync(uat.Id);

        var prodStarted = await _db.RunEvents.SingleAsync(e => e.OnboardingRunId == prod.Id && e.EventType == "RunStarted");
        prodStarted.PayloadJson.Should().NotContain("skippedUat");
    }

    [Fact]
    public async Task UAT_run_started_normally_does_NOT_have_skippedUat_marker()
    {
        var lender = await _wf.CreateLenderAsync("Acme", $"acme-{Guid.NewGuid():N}"[..12], "Dana", "dana@acme.test", startUat: true);
        var uat = await _db.Runs.FirstAsync(r => r.LenderClientId == lender.Id);

        var uatStarted = await _db.RunEvents.SingleAsync(e => e.OnboardingRunId == uat.Id && e.EventType == "RunStarted");
        uatStarted.PayloadJson.Should().NotContain("skippedUat");
    }
}
