using FluentAssertions;
using MortgageLaw.EdcTracker.Models;
using Xunit;

namespace EdcTracker.Tests;

public class WorkflowEngineTests
{
    private static OnboardingRun NewUatRun()
    {
        var steps = new (string, string, OwnerRole)[]
        {
            ("s1", "Step 1", OwnerRole.MortgageLaw),
            ("s2", "Step 2", OwnerRole.LenderAdmin),
            ("s3", "Step 3", OwnerRole.MortgageLaw),
        };
        var run = OnboardingRun.Create(Guid.NewGuid(), EnvironmentType.UAT, Guid.NewGuid(), 1, steps);
        run.Start();
        return run;
    }

    [Fact]
    public void Start_sets_first_step_in_progress_and_run_in_progress()
    {
        var run = NewUatRun();
        run.Status.Should().Be(RunStatus.InProgress);
        run.Steps.Single(s => s.SequenceNumber == 1).Status.Should().Be(StepStatus.InProgress);
        run.Steps.Single(s => s.SequenceNumber == 2).Status.Should().Be(StepStatus.NotStarted);
    }

    [Fact]
    public void Completing_a_step_advances_lender_owned_next_step_to_waiting()
    {
        var run = NewUatRun();
        var s1 = run.Steps.Single(s => s.SequenceNumber == 1);
        run.AdvanceStep(s1.Id, StepStatus.Completed, ActorType.User);
        run.Steps.Single(s => s.SequenceNumber == 2).Status.Should().Be(StepStatus.Waiting);
    }

    [Fact]
    public void Completing_a_step_advances_mortgagelaw_next_step_to_in_progress()
    {
        var run = NewUatRun();
        run.AdvanceStep(run.Steps.Single(s => s.SequenceNumber == 1).Id, StepStatus.Completed, ActorType.User);
        run.AdvanceStep(run.Steps.Single(s => s.SequenceNumber == 2).Id, StepStatus.Completed, ActorType.User);
        run.Steps.Single(s => s.SequenceNumber == 3).Status.Should().Be(StepStatus.InProgress);
    }

    [Fact]
    public void Cannot_complete_a_step_out_of_order()
    {
        var run = NewUatRun();
        var s3 = run.Steps.Single(s => s.SequenceNumber == 3);
        var act = () => run.AdvanceStep(s3.Id, StepStatus.Completed, ActorType.User);
        act.Should().Throw<WorkflowException>().WithMessage("*earlier steps*");
    }

    [Fact]
    public void Blocking_requires_a_reason_and_blocks_the_run()
    {
        var run = NewUatRun();
        var s1 = run.Steps.Single(s => s.SequenceNumber == 1);
        var act = () => run.AdvanceStep(s1.Id, StepStatus.Blocked, ActorType.User);
        act.Should().Throw<WorkflowException>().WithMessage("*blocker reason*");

        run.AdvanceStep(s1.Id, StepStatus.Blocked, ActorType.User, blockerReason: "waiting on lender");
        run.Status.Should().Be(RunStatus.Blocked);
        s1.BlockerReason.Should().Be("waiting on lender");
    }

    [Fact]
    public void Completing_all_steps_completes_the_run()
    {
        var run = NewUatRun();
        foreach (var seq in new[] { 1, 2, 3 })
            run.AdvanceStep(run.Steps.Single(s => s.SequenceNumber == seq).Id, StepStatus.Completed, ActorType.User);
        run.Status.Should().Be(RunStatus.Completed);
        run.CompletedUtc.Should().NotBeNull();
        run.CanPromoteToProduction.Should().BeTrue();
    }

    [Fact]
    public void Each_change_writes_an_audit_event()
    {
        var run = NewUatRun();
        var s1 = run.Steps.Single(s => s.SequenceNumber == 1);
        run.AdvanceStep(s1.Id, StepStatus.Completed, ActorType.User, note: "done");
        s1.Events.Select(e => e.EventType).Should().Contain(AuditEventType.StatusChanged).And.Contain(AuditEventType.NoteAdded);
    }
}
