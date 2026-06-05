using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class LenderAutoProgressionTests : IDisposable
{
    private readonly string _dbPath;
    private readonly AppDbContext _db;
    private readonly WorkflowService _wf;

    public LenderAutoProgressionTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"edc-autoprog-{Guid.NewGuid():N}.db");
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

    private async Task<(LenderClient lender, OnboardingRun run)> SeedStartedUat()
    {
        var lender = await _wf.CreateLenderAsync("Acme", $"acme-{Guid.NewGuid():N}"[..12], "Dana", "dana@acme.test", startUat: true);
        var run = await _db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        return (lender, run);
    }

    private async Task CompleteAllSteps(OnboardingRun run)
    {
        foreach (var step in run.Steps.OrderBy(s => s.SequenceNumber))
        {
            await _wf.AdvanceStepAsync(step.Id, StepStatus.Completed, note: null, blockerReason: null);
        }
    }

    [Fact]
    public async Task Completing_UAT_run_auto_marks_lender_LiveUAT()
    {
        var (lender, run) = await SeedStartedUat();
        lender.Status.Should().Be(LenderStatus.InOnboarding);

        await CompleteAllSteps(run);

        var reloaded = await _db.Lenders.AsNoTracking().FirstAsync(l => l.Id == lender.Id);
        reloaded.Status.Should().Be(LenderStatus.LiveUAT);
    }

    [Fact]
    public async Task Completing_Production_run_auto_marks_lender_LiveProd()
    {
        var (lender, uatRun) = await SeedStartedUat();
        await CompleteAllSteps(uatRun);
        var prodRun = await _wf.PromoteToProductionAsync(uatRun.Id);
        var prodReloaded = await _db.Runs.Include(r => r.Steps).FirstAsync(r => r.Id == prodRun.Id);

        await CompleteAllSteps(prodReloaded);

        var reloaded = await _db.Lenders.AsNoTracking().FirstAsync(l => l.Id == lender.Id);
        reloaded.Status.Should().Be(LenderStatus.LiveProd);
    }
}
