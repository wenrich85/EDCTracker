using FluentAssertions;
using MortgageLaw.EdcTracker.Models;
using Xunit;

namespace EdcTracker.Tests;

public class WorkflowSubStepTests
{
    private static WorkflowSubStep New(string name = "Do thing", OwnerRole owner = OwnerRole.MortgageLaw) =>
        WorkflowSubStep.Create(Guid.NewGuid(), name, sequenceNumber: 1, owner);

    [Fact]
    public void Create_rejects_empty_name()
    {
        var act = () => WorkflowSubStep.Create(Guid.NewGuid(), "  ", 1, OwnerRole.MortgageLaw);
        act.Should().Throw<WorkflowException>().WithMessage("*name*");
    }

    [Fact]
    public void Create_sets_default_status_NotStarted()
    {
        var sub = New();
        sub.Status.Should().Be(StepStatus.NotStarted);
        sub.OwnerRole.Should().Be(OwnerRole.MortgageLaw);
        sub.SequenceNumber.Should().Be(1);
        sub.DisplayName.Should().Be("Do thing");
    }

    [Fact]
    public void Create_sets_CreatedUtc()
    {
        var before = DateTime.UtcNow.AddSeconds(-1);
        var sub = New();
        sub.CreatedUtc.Should().BeAfter(before);
    }

    [Fact]
    public void Create_trims_name()
    {
        var sub = WorkflowSubStep.Create(Guid.NewGuid(), "  Padded  ", 1, OwnerRole.MortgageLaw);
        sub.DisplayName.Should().Be("Padded");
    }

    [Fact]
    public void Rename_rejects_empty()
    {
        var sub = New();
        var act = () => sub.Rename("   ");
        act.Should().Throw<WorkflowException>().WithMessage("*name*");
    }

    [Fact]
    public void Rename_trims_and_applies()
    {
        var sub = New();
        sub.Rename("  New name ");
        sub.DisplayName.Should().Be("New name");
    }

    [Fact]
    public void TransitionTo_rejects_invalid_transition()
    {
        var sub = New();
        var act = () => sub.TransitionTo(StepStatus.Completed);
        act.Should().Throw<WorkflowException>().WithMessage("*NotStarted*Completed*");
    }

    [Fact]
    public void TransitionTo_to_Blocked_requires_reason()
    {
        var sub = New();
        sub.TransitionTo(StepStatus.InProgress);
        var act = () => sub.TransitionTo(StepStatus.Blocked);
        act.Should().Throw<WorkflowException>().WithMessage("*blocker reason*");
    }

    [Fact]
    public void TransitionTo_to_InProgress_first_time_stamps_StartedUtc()
    {
        var sub = New();
        sub.StartedUtc.Should().BeNull();
        sub.TransitionTo(StepStatus.InProgress);
        sub.StartedUtc.Should().NotBeNull();
        var firstStarted = sub.StartedUtc;
        sub.TransitionTo(StepStatus.Blocked, blockerReason: "waiting");
        sub.TransitionTo(StepStatus.InProgress);
        sub.StartedUtc.Should().Be(firstStarted);
    }

    [Fact]
    public void TransitionTo_to_Completed_stamps_CompletedUtc()
    {
        var sub = New();
        sub.TransitionTo(StepStatus.InProgress);
        sub.TransitionTo(StepStatus.Completed);
        sub.Status.Should().Be(StepStatus.Completed);
        sub.CompletedUtc.Should().NotBeNull();
    }

    [Fact]
    public void TransitionTo_leaving_Blocked_clears_BlockerReason()
    {
        var sub = New();
        sub.TransitionTo(StepStatus.InProgress);
        sub.TransitionTo(StepStatus.Blocked, blockerReason: "halt");
        sub.BlockerReason.Should().Be("halt");
        sub.TransitionTo(StepStatus.InProgress);
        sub.BlockerReason.Should().BeNull();
    }

    [Fact]
    public void AppendNote_silently_ignores_empty()
    {
        var sub = New();
        sub.AppendNote("  ");
        sub.Notes.Should().BeNull();
    }

    [Fact]
    public void AppendNote_appends_separator_between_entries()
    {
        var sub = New();
        sub.AppendNote("first");
        sub.AppendNote("second");
        sub.Notes.Should().Be("first\n---\nsecond");
    }
}
