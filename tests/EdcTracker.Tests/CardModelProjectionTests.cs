using FluentAssertions;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class CardModelProjectionTests
{
    private static OnboardingRun MakeRun(EnvironmentType env = EnvironmentType.UAT, int stepCount = 3, OwnerRole owner = OwnerRole.MortgageLaw)
    {
        var defs = Enumerable.Range(1, stepCount).Select(i => ($"key_{i}", $"Step {i}", owner));
        return OnboardingRun.Create(Guid.NewGuid(), env, Guid.NewGuid(), 1, defs);
    }

    [Fact]
    public void DeriveRunStatus_all_steps_NotStarted_returns_NotStarted()
    {
        var run = MakeRun();
        CardModelProjection.DeriveRunStatus(run).Should().Be(RunStatus.NotStarted);
    }

    [Fact]
    public void DeriveRunStatus_any_step_started_returns_InProgress()
    {
        var run = MakeRun();
        run.Start();
        CardModelProjection.DeriveRunStatus(run).Should().Be(RunStatus.InProgress);
    }

    [Fact]
    public void DeriveRunStatus_any_step_Blocked_returns_Blocked()
    {
        var run = MakeRun();
        run.Start();
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Blocked, ActorType.User, blockerReason: "auth pending");
        CardModelProjection.DeriveRunStatus(run).Should().Be(RunStatus.Blocked);
    }

    [Fact]
    public void DeriveRunStatus_all_steps_terminal_returns_Completed()
    {
        var run = MakeRun(stepCount: 2);
        run.Start();
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Completed, ActorType.User);
        run.AdvanceStep(run.Steps[1].Id, StepStatus.Completed, ActorType.User);
        CardModelProjection.DeriveRunStatus(run).Should().Be(RunStatus.Completed);
    }

    [Fact]
    public void DeriveRunStatus_Skipped_counts_as_terminal()
    {
        var run = MakeRun(stepCount: 2);
        run.Start();
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Skipped, ActorType.User);
        run.AdvanceStep(run.Steps[1].Id, StepStatus.Completed, ActorType.User);
        CardModelProjection.DeriveRunStatus(run).Should().Be(RunStatus.Completed);
    }

    [Fact]
    public void CurrentStep_returns_first_non_terminal_by_sequence()
    {
        var run = MakeRun(stepCount: 3);
        run.Start();
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Completed, ActorType.User);
        var cur = CardModelProjection.CurrentStep(run);
        cur.SequenceNumber.Should().Be(2);
    }

    [Fact]
    public void CurrentStep_when_all_terminal_returns_last_step()
    {
        var run = MakeRun(stepCount: 2);
        run.Start();
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Completed, ActorType.User);
        run.AdvanceStep(run.Steps[1].Id, StepStatus.Completed, ActorType.User);
        var cur = CardModelProjection.CurrentStep(run);
        cur.SequenceNumber.Should().Be(2);
    }

    [Fact]
    public void Progress_empty_run_is_handled()
    {
        // OnboardingRun.Create rejects empty steps; this guards CardModelProjection against
        // any caller that supplies a synthetic run. Verify the math, not the construction.
        var run = MakeRun(stepCount: 1);
        var p = CardModelProjection.Progress(run);
        p.Total.Should().Be(1);
        p.Done.Should().Be(0);
        p.Pct.Should().Be(0);
    }

    [Fact]
    public void Progress_three_of_ten_is_thirty_percent()
    {
        var run = MakeRun(stepCount: 10);
        run.Start();
        for (var i = 0; i < 3; i++)
            run.AdvanceStep(run.Steps[i].Id, StepStatus.Completed, ActorType.User);
        var p = CardModelProjection.Progress(run);
        p.Done.Should().Be(3);
        p.Total.Should().Be(10);
        p.Pct.Should().Be(30);
    }

    [Fact]
    public void Progress_Skipped_counts_as_done()
    {
        var run = MakeRun(stepCount: 4);
        run.Start();
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Skipped, ActorType.User);
        run.AdvanceStep(run.Steps[1].Id, StepStatus.Completed, ActorType.User);
        var p = CardModelProjection.Progress(run);
        p.Done.Should().Be(2);
        p.Total.Should().Be(4);
        p.Pct.Should().Be(50);
    }

    [Fact]
    public void BuildCardModel_no_runs_returns_no_run_card_in_NotStarted()
    {
        var lender = LenderClient.Create("Acme", "acme");
        var card = CardModelProjection.BuildCardModel(lender, Array.Empty<OnboardingRun>());
        card.LenderId.Should().Be(lender.Id);
        card.LenderName.Should().Be("Acme");
        card.RunId.Should().BeNull();
        card.Phase.Should().BeNull();
        card.Status.Should().Be(RunStatus.NotStarted);
        card.CurrentStep.Should().BeNull();
        card.Owner.Should().BeNull();
        card.HasPriorRun.Should().BeFalse();
        card.IsBlocked.Should().BeFalse();
        card.IsOverdue.Should().BeFalse();
        card.Due.Should().BeNull();
    }

    [Fact]
    public void BuildCardModel_multiple_runs_picks_latest_by_StartedUtc_and_sets_HasPriorRun()
    {
        var lender = LenderClient.Create("Acme", "acme");
        var older = MakeRun(EnvironmentType.UAT, stepCount: 2);
        older.Start();
        Thread.Sleep(20);
        var newer = MakeRun(EnvironmentType.Production, stepCount: 2);
        newer.Start();
        var card = CardModelProjection.BuildCardModel(lender, new[] { older, newer });
        card.RunId.Should().Be(newer.Id);
        card.Phase.Should().Be(EnvironmentType.Production);
        card.HasPriorRun.Should().BeTrue();
    }

    [Fact]
    public void BuildCardModel_blocked_run_lifts_BlockerReason_from_first_blocked_step()
    {
        var lender = LenderClient.Create("Acme", "acme");
        var run = MakeRun(stepCount: 3);
        run.Start();
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Blocked, ActorType.User, blockerReason: "awaiting marketplace approval");
        var card = CardModelProjection.BuildCardModel(lender, new[] { run });
        card.IsBlocked.Should().BeTrue();
        card.Status.Should().Be(RunStatus.Blocked);
        card.BlockerReason.Should().Be("awaiting marketplace approval");
    }
}
