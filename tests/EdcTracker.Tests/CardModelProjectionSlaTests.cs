using FluentAssertions;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class CardModelProjectionSlaTests
{
    private static OnboardingRun MakeRun(int stepCount = 3, OwnerRole owner = OwnerRole.MortgageLaw)
    {
        var defs = Enumerable.Range(1, stepCount).Select(i => ($"key_{i}", $"Step {i}", owner));
        return OnboardingRun.Create(Guid.NewGuid(), EnvironmentType.UAT, Guid.NewGuid(), 1, defs);
    }

    [Fact]
    public void DueDate_null_for_NotStarted_step()
    {
        var run = MakeRun();
        var step = run.Steps[0];
        CardModelProjection.DueDateForStep(step, DateTime.UtcNow).Should().BeNull();
    }

    [Fact]
    public void DueDate_null_for_Completed_step()
    {
        var run = MakeRun(stepCount: 2);
        run.Start();
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Completed, ActorType.User);
        CardModelProjection.DueDateForStep(run.Steps[0], DateTime.UtcNow).Should().BeNull();
    }

    [Fact]
    public void DueDate_5_days_from_StartedUtc_for_InProgress()
    {
        var run = MakeRun();
        run.Start();
        var step = run.Steps[0];
        var due = CardModelProjection.DueDateForStep(step, DateTime.UtcNow);
        due.Should().NotBeNull();
        due!.Value.Should().BeCloseTo(step.StartedUtc!.Value.AddDays(5), TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void DueDate_6_days_from_StartedUtc_for_Blocked()
    {
        var run = MakeRun();
        run.Start();
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Blocked, ActorType.User, blockerReason: "x");
        var step = run.Steps[0];
        var due = CardModelProjection.DueDateForStep(step, DateTime.UtcNow);
        due.Should().NotBeNull();
        due!.Value.Should().BeCloseTo(step.StartedUtc!.Value.AddDays(6), TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void DueDate_10_days_from_StartedUtc_for_Waiting()
    {
        // Status Waiting is auto-set when a non-MortgageLaw owned step is advanced to InProgress;
        // here we exercise the SLA table directly by mutating into Waiting via a Block→Waiting transition.
        var run = MakeRun();
        run.Start();
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Blocked, ActorType.User, blockerReason: "x");
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Waiting, ActorType.User);
        var step = run.Steps[0];
        var due = CardModelProjection.DueDateForStep(step, DateTime.UtcNow);
        due.Should().NotBeNull();
        due!.Value.Should().BeCloseTo(step.StartedUtc!.Value.AddDays(10), TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void IsOverdue_true_when_due_in_past_and_active()
    {
        var run = MakeRun();
        run.Start();
        var step = run.Steps[0];
        var future = step.StartedUtc!.Value.AddDays(6);  // 1 day past +5d SLA
        CardModelProjection.IsOverdue(step, future).Should().BeTrue();
    }

    [Fact]
    public void IsOverdue_false_when_Completed_even_if_past_due()
    {
        var run = MakeRun(stepCount: 2);
        run.Start();
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Completed, ActorType.User);
        var step = run.Steps[0];
        var future = DateTime.UtcNow.AddDays(100);
        CardModelProjection.IsOverdue(step, future).Should().BeFalse();
    }
}
