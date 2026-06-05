using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class RunServiceTests : IDisposable
{
    private readonly string _dbPath;
    private readonly string _artifactRoot;
    private readonly AppDbContext _db;
    private readonly RunService _svc;
    private readonly WorkflowService _wf;

    public RunServiceTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"edc-run-{Guid.NewGuid():N}.db");
        _artifactRoot = Path.Combine(Path.GetTempPath(), $"edc-artifacts-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_artifactRoot);

        var opts = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={_dbPath}").Options;
        _db = new AppDbContext(opts);
        _db.Database.EnsureCreated();
        DbSeeder.SeedAsync(_db).GetAwaiter().GetResult();

        var storageOpts = Options.Create(new AttachmentStorageOptions { RootPath = _artifactRoot, MaxBytes = 10_000_000 });
        _svc = new RunService(_db, storageOpts);
        _wf = new WorkflowService(_db);
    }

    public void Dispose()
    {
        _db.Dispose();
        try { File.Delete(_dbPath); } catch { }
        try { if (Directory.Exists(_artifactRoot)) Directory.Delete(_artifactRoot, recursive: true); } catch { }
    }

    private static OnboardingRun MakeRun(int stepCount = 3)
    {
        var defs = Enumerable.Range(1, stepCount).Select(i => ($"key_{i}", $"Step {i}", OwnerRole.MortgageLaw));
        return OnboardingRun.Create(Guid.NewGuid(), EnvironmentType.UAT, Guid.NewGuid(), 1, defs);
    }

    private async Task<(LenderClient lender, OnboardingRun run)> SeedStartedRun()
    {
        var lender = await _wf.CreateLenderAsync("Acme", $"acme-{Guid.NewGuid():N}"[..12], "Dana", "dana@acme.test", startUat: true);
        var run = await _db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        return (lender, run);
    }

    // -------- Domain invariants (3) --------

    [Fact]
    public void Cancel_rejects_when_status_is_Completed()
    {
        var run = MakeRun(stepCount: 1);
        run.Start();
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Completed, ActorType.User);
        var act = () => run.Cancel();
        act.Should().Throw<WorkflowException>().WithMessage("*completed*");
    }

    [Fact]
    public void Cancel_rejects_when_already_Cancelled()
    {
        var run = MakeRun();
        run.Start();
        run.Cancel();
        var act = () => run.Cancel();
        act.Should().Throw<WorkflowException>().WithMessage("*already cancelled*");
    }

    [Fact]
    public void Cancel_sets_Status_and_CompletedUtc()
    {
        var run = MakeRun();
        run.Start();
        var before = DateTime.UtcNow;
        run.Cancel();
        run.Status.Should().Be(RunStatus.Cancelled);
        run.CompletedUtc.Should().NotBeNull();
        run.CompletedUtc!.Value.Should().BeOnOrAfter(before);
    }

    // -------- Service integration (4) --------

    [Fact]
    public async Task CancelAsync_persists_status_change()
    {
        var (_, run) = await SeedStartedRun();
        await _svc.CancelAsync(run.Id);
        var reloaded = await _db.Runs.AsNoTracking().FirstAsync(r => r.Id == run.Id);
        reloaded.Status.Should().Be(RunStatus.Cancelled);
    }

    [Fact]
    public async Task CancelAsync_throws_when_run_not_found()
    {
        var act = () => _svc.CancelAsync(Guid.NewGuid());
        await act.Should().ThrowAsync<WorkflowException>().WithMessage("*not found*");
    }

    [Fact]
    public async Task DeleteAsync_cascades_steps_events_subs_drafts()
    {
        var (lender, run) = await SeedStartedRun();
        var stepId = run.Steps.First().Id;
        await _wf.AddSubStepAsync(stepId, "child", null);

        (await _db.Steps.AnyAsync(s => s.OnboardingRunId == run.Id)).Should().BeTrue();
        (await _db.SubSteps.AnyAsync(s => s.WorkflowStepId == stepId)).Should().BeTrue();

        await _svc.DeleteAsync(run.Id);

        (await _db.Runs.AnyAsync(r => r.Id == run.Id)).Should().BeFalse();
        (await _db.Steps.AnyAsync(s => s.OnboardingRunId == run.Id)).Should().BeFalse();
        (await _db.SubSteps.AnyAsync(s => s.WorkflowStepId == stepId)).Should().BeFalse();
        (await _db.StepEvents.AnyAsync(e => e.WorkflowStepId == stepId)).Should().BeFalse();
        // Lender still exists
        (await _db.Lenders.AnyAsync(l => l.Id == lender.Id)).Should().BeTrue();
    }

    [Fact]
    public async Task DeleteAsync_removes_attachment_step_directories_from_disk()
    {
        var (lender, run) = await SeedStartedRun();
        var step1Id = run.Steps[0].Id;
        var step2Id = run.Steps[1].Id;

        // Pre-create per-step directories with marker files
        var stepDir1 = Path.Combine(_artifactRoot, lender.Id.ToString("N"), step1Id.ToString("N"));
        var stepDir2 = Path.Combine(_artifactRoot, lender.Id.ToString("N"), step2Id.ToString("N"));
        Directory.CreateDirectory(stepDir1);
        Directory.CreateDirectory(stepDir2);
        await File.WriteAllTextAsync(Path.Combine(stepDir1, "marker.txt"), "1");
        await File.WriteAllTextAsync(Path.Combine(stepDir2, "marker.txt"), "2");

        await _svc.DeleteAsync(run.Id);

        Directory.Exists(stepDir1).Should().BeFalse();
        Directory.Exists(stepDir2).Should().BeFalse();
    }
}
