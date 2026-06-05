using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class UncheckStepAndSubStepTests : IDisposable
{
    private readonly string _dbPath;
    private readonly AppDbContext _db;
    private readonly WorkflowService _wf;

    public UncheckStepAndSubStepTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"edc-uncheck-{Guid.NewGuid():N}.db");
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

    // ===== Pure model tests (no DB) =====

    [Fact]
    public void Step_can_transition_from_Completed_to_InProgress()
    {
        WorkflowStep.IsValidTransition(StepStatus.Completed, StepStatus.InProgress).Should().BeTrue();
        WorkflowStep.IsValidTransition(StepStatus.Completed, StepStatus.NotStarted).Should().BeTrue();
        WorkflowStep.IsValidTransition(StepStatus.Skipped, StepStatus.InProgress).Should().BeTrue();
        WorkflowStep.IsValidTransition(StepStatus.Skipped, StepStatus.NotStarted).Should().BeTrue();
    }

    [Fact]
    public void Step_still_blocks_invalid_back_transitions()
    {
        WorkflowStep.IsValidTransition(StepStatus.Completed, StepStatus.Blocked).Should().BeFalse();
        WorkflowStep.IsValidTransition(StepStatus.Skipped, StepStatus.Completed).Should().BeFalse();
    }

    [Fact]
    public void SubStep_uncheck_from_Completed_to_InProgress_clears_CompletedUtc()
    {
        var sub = WorkflowSubStep.Create(Guid.NewGuid(), "x", 1, OwnerRole.MortgageLaw);
        sub.TransitionTo(StepStatus.InProgress);
        sub.TransitionTo(StepStatus.Completed);
        sub.CompletedUtc.Should().NotBeNull();

        sub.TransitionTo(StepStatus.InProgress);

        sub.Status.Should().Be(StepStatus.InProgress);
        sub.CompletedUtc.Should().BeNull();
        sub.StartedUtc.Should().NotBeNull(); // first-start timestamp survives
    }

    [Fact]
    public void SubStep_uncheck_from_Skipped_to_NotStarted_clears_CompletedUtc()
    {
        var sub = WorkflowSubStep.Create(Guid.NewGuid(), "x", 1, OwnerRole.MortgageLaw);
        sub.TransitionTo(StepStatus.Skipped);
        sub.CompletedUtc.Should().NotBeNull();

        sub.TransitionTo(StepStatus.NotStarted);

        sub.Status.Should().Be(StepStatus.NotStarted);
        sub.CompletedUtc.Should().BeNull();
    }

    // ===== Integration tests through the service =====

    [Fact]
    public async Task Uncompleting_the_last_step_downgrades_the_run_from_Completed_to_InProgress()
    {
        var (_, run) = await SeedStartedUat();
        foreach (var step in run.Steps.OrderBy(s => s.SequenceNumber))
            await _wf.AdvanceStepAsync(step.Id, StepStatus.Completed, null, null);

        var reloadedRunBefore = await _db.Runs.FindAsync(run.Id);
        reloadedRunBefore!.Status.Should().Be(RunStatus.Completed);

        var lastStep = run.Steps.OrderByDescending(s => s.SequenceNumber).First();
        await _wf.AdvanceStepAsync(lastStep.Id, StepStatus.InProgress, null, null);

        var reloadedRunAfter = await _db.Runs.FindAsync(run.Id);
        reloadedRunAfter!.Status.Should().Be(RunStatus.InProgress);
    }

    [Fact]
    public async Task Uncompleting_a_step_clears_its_CompletedUtc()
    {
        var (_, run) = await SeedStartedUat();
        var step1 = run.Steps.OrderBy(s => s.SequenceNumber).First();
        await _wf.AdvanceStepAsync(step1.Id, StepStatus.Completed, null, null);

        var beforeReopen = await _db.Steps.FindAsync(step1.Id);
        beforeReopen!.CompletedUtc.Should().NotBeNull();

        await _wf.AdvanceStepAsync(step1.Id, StepStatus.InProgress, null, null);

        var afterReopen = await _db.Steps.FindAsync(step1.Id);
        afterReopen!.Status.Should().Be(StepStatus.InProgress);
        afterReopen.CompletedUtc.Should().BeNull();
    }

    [Fact]
    public async Task Uncompleting_a_sub_step_clears_its_CompletedUtc()
    {
        var (_, run) = await SeedStartedUat();
        var step1 = run.Steps.OrderBy(s => s.SequenceNumber).First();
        var sub = await _wf.AddSubStepAsync(step1.Id, "Confirm");
        await _wf.AdvanceSubStepAsync(sub.Id, StepStatus.InProgress, null, null);
        await _wf.AdvanceSubStepAsync(sub.Id, StepStatus.Completed, null, null);

        var beforeReopen = await _db.SubSteps.FindAsync(sub.Id);
        beforeReopen!.CompletedUtc.Should().NotBeNull();

        await _wf.AdvanceSubStepAsync(sub.Id, StepStatus.InProgress, null, null);

        var afterReopen = await _db.SubSteps.FindAsync(sub.Id);
        afterReopen!.Status.Should().Be(StepStatus.InProgress);
        afterReopen.CompletedUtc.Should().BeNull();
    }

    [Fact]
    public async Task Reset_to_NotStarted_works_on_a_Completed_step()
    {
        var (_, run) = await SeedStartedUat();
        var step1 = run.Steps.OrderBy(s => s.SequenceNumber).First();
        await _wf.AdvanceStepAsync(step1.Id, StepStatus.Completed, null, null);

        await _wf.AdvanceStepAsync(step1.Id, StepStatus.NotStarted, null, null);

        var reloaded = await _db.Steps.FindAsync(step1.Id);
        reloaded!.Status.Should().Be(StepStatus.NotStarted);
        reloaded.CompletedUtc.Should().BeNull();
    }
}
