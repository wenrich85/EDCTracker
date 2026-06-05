using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class SubStepBlocksParentTests
{
    private static AppDbContext NewDb(out string path)
    {
        path = Path.Combine(Path.GetTempPath(), $"edc-substep-{Guid.NewGuid():N}.db");
        var opts = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={path}").Options;
        var db = new AppDbContext(opts);
        db.Database.EnsureCreated();
        DbSeeder.SeedAsync(db).GetAwaiter().GetResult();
        return db;
    }

    [Fact]
    public async Task Cannot_complete_parent_step_while_open_sub_step_exists()
    {
        using var db = NewDb(out var path);
        var wf = new WorkflowService(db);
        var lender = await wf.CreateLenderAsync("Acme", $"acme-{Guid.NewGuid():N}"[..12], "Dana", "dana@acme.test", startUat: true);
        var run = await db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        var step1 = run.Steps.Single(s => s.SequenceNumber == 1);

        await wf.AddSubStepAsync(step1.Id, "Send marketplace request");

        var act = () => wf.AdvanceStepAsync(step1.Id, StepStatus.Completed, null, null);
        await act.Should().ThrowAsync<WorkflowException>().WithMessage("*sub-step*");

        db.Dispose();
        try { File.Delete(path); } catch { }
    }

    [Fact]
    public async Task Can_complete_parent_step_when_all_sub_steps_Completed_or_Skipped()
    {
        using var db = NewDb(out var path);
        var wf = new WorkflowService(db);
        var lender = await wf.CreateLenderAsync("Beta", $"beta-{Guid.NewGuid():N}"[..12], "Alex", "alex@beta.test", startUat: true);
        var run = await db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        var step1 = run.Steps.Single(s => s.SequenceNumber == 1);

        var subA = await wf.AddSubStepAsync(step1.Id, "First sub-step");
        var subB = await wf.AddSubStepAsync(step1.Id, "Second sub-step");

        // Walk subA NotStarted -> InProgress -> Completed
        await wf.AdvanceSubStepAsync(subA.Id, StepStatus.InProgress, null, null);
        await wf.AdvanceSubStepAsync(subA.Id, StepStatus.Completed, null, null);
        // Skip subB
        await wf.AdvanceSubStepAsync(subB.Id, StepStatus.Skipped, null, null);

        // Now the parent must complete cleanly.
        await wf.AdvanceStepAsync(step1.Id, StepStatus.Completed, null, null);

        var step1After = await db.Steps.FirstAsync(s => s.Id == step1.Id);
        step1After.Status.Should().Be(StepStatus.Completed);

        db.Dispose();
        try { File.Delete(path); } catch { }
    }
}
