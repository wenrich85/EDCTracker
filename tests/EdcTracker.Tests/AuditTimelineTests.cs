using FluentAssertions;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class AuditTimelineTests
{
    private static OnboardingRun MakeRun(int stepCount = 2, OwnerRole owner = OwnerRole.MortgageLaw)
    {
        var defs = Enumerable.Range(1, stepCount).Select(i => ($"key_{i}", $"Step {i}", owner));
        return OnboardingRun.Create(Guid.NewGuid(), EnvironmentType.UAT, Guid.NewGuid(), 1, defs);
    }

    [Fact]
    public void NotStarted_step_returns_empty_timeline()
    {
        var run = MakeRun();
        var items = CardModelProjection.AuditTimeline(run.Steps[0]);
        items.Should().BeEmpty();
    }

    [Fact]
    public void Started_step_emits_Step_started_item()
    {
        var run = MakeRun();
        run.Start();
        var items = CardModelProjection.AuditTimeline(run.Steps[0]);
        items.Should().Contain(i => i.Text == "Step started" && i.Icon == "play");
    }

    [Fact]
    public void StatusChanged_event_humanized_with_from_to()
    {
        var run = MakeRun();
        run.Start();
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Blocked, ActorType.User, blockerReason: "auth");
        var items = CardModelProjection.AuditTimeline(run.Steps[0]);
        items.Should().Contain(i => i.Text.Contains("Status changed") && i.Text.Contains("Blocked"));
    }

    [Fact]
    public void OwnerChanged_event_humanized_with_to()
    {
        var run = MakeRun();
        run.Start();
        run.ReassignStep(run.Steps[0].Id, OwnerRole.ICEEncompass, ActorType.User);
        var items = CardModelProjection.AuditTimeline(run.Steps[0]);
        items.Should().Contain(i => i.Text.Contains("Owner reassigned") && i.Text.Contains("ICEEncompass"));
    }

    [Fact]
    public void NoteAdded_event_humanized()
    {
        var run = MakeRun();
        run.Start();
        run.AppendStepNote(run.Steps[0].Id, "hello world", ActorType.User);
        var items = CardModelProjection.AuditTimeline(run.Steps[0]);
        items.Should().Contain(i => i.Text == "Note added" && i.Icon == "note");
    }

    [Fact]
    public void Completed_step_emits_Step_completed_item()
    {
        var run = MakeRun();
        run.Start();
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Completed, ActorType.User);
        var items = CardModelProjection.AuditTimeline(run.Steps[0]);
        items.Should().Contain(i => i.Text == "Step completed" && i.Icon == "check");
    }

    [Fact]
    public void Blocked_step_appends_blocker_item_with_reason()
    {
        var run = MakeRun();
        run.Start();
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Blocked, ActorType.User, blockerReason: "awaiting marketplace approval");
        var items = CardModelProjection.AuditTimeline(run.Steps[0]);
        items.Should().Contain(i => i.IsBlocker && i.Text == "awaiting marketplace approval");
    }

    [Fact]
    public void Timeline_sorted_chronologically()
    {
        var run = MakeRun();
        run.Start();
        Thread.Sleep(10);
        run.ReassignStep(run.Steps[0].Id, OwnerRole.ICEEncompass, ActorType.User);
        Thread.Sleep(10);
        run.AppendStepNote(run.Steps[0].Id, "note", ActorType.User);
        var items = CardModelProjection.AuditTimeline(run.Steps[0]);
        items.Select(i => i.When).Should().BeInAscendingOrder();
    }

    [Fact]
    public void TokenProbe_success_humanized_with_check_icon()
    {
        // Simulate: build a step with a TokenProbe event manually via the public AppendStepSystemEvent flow.
        var run = MakeRun();
        run.Start();
        run.AppendStepSystemEvent(run.Steps[0].Id, AuditEventType.TokenProbe, "{\"success\":true,\"env\":\"UAT\"}");
        var items = CardModelProjection.AuditTimeline(run.Steps[0]);
        items.Should().Contain(i => i.Icon == "check" && i.Text.Contains("Token probe succeeded"));
    }

    [Fact]
    public void TokenProbe_failure_humanized_with_alert_icon()
    {
        var run = MakeRun();
        run.Start();
        run.AppendStepSystemEvent(run.Steps[0].Id, AuditEventType.TokenProbe, "{\"success\":false,\"env\":\"Production\"}");
        var items = CardModelProjection.AuditTimeline(run.Steps[0]);
        items.Should().Contain(i => i.Icon == "alert" && i.Text.Contains("Token probe failed"));
    }
}
