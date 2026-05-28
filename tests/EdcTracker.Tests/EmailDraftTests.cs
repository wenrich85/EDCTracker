using FluentAssertions;
using MortgageLaw.EdcTracker.Models;
using Xunit;

namespace EdcTracker.Tests;

public class EmailDraftTests
{
    private static EmailDraft NewDraft() =>
        EmailDraft.Create(System.Guid.NewGuid(), null, "request_credentials_intro",
            subject: "Hi", body: "body", toCsv: "a@b.test", ccCsv: "");

    [Fact]
    public void Create_rejects_empty_subject()
    {
        var act = () => EmailDraft.Create(System.Guid.NewGuid(), null, "k", "", "b", "a@b.test", "");
        act.Should().Throw<WorkflowException>().WithMessage("*Subject*");
    }

    [Fact]
    public void Create_rejects_empty_to()
    {
        var act = () => EmailDraft.Create(System.Guid.NewGuid(), null, "k", "s", "b", "  ", "");
        act.Should().Throw<WorkflowException>().WithMessage("*recipient*");
    }

    [Fact]
    public void Edit_throws_when_status_is_Approved()
    {
        var d = NewDraft();
        d.Approve();
        var act = () => d.Edit("s2", "b2", "x@y.test", "");
        act.Should().Throw<WorkflowException>().WithMessage("*Draft*");
    }

    [Fact]
    public void Approve_sets_ApprovedUtc_and_status()
    {
        var d = NewDraft();
        d.Status.Should().Be(DraftStatus.Draft);
        d.Approve();
        d.Status.Should().Be(DraftStatus.Approved);
        d.ApprovedUtc.Should().NotBeNull();
    }

    [Fact]
    public void Approve_throws_when_already_Approved()
    {
        var d = NewDraft();
        d.Approve();
        var act = () => d.Approve();
        act.Should().Throw<WorkflowException>().WithMessage("*Approved*");
    }

    [Fact]
    public void Dismiss_is_idempotent()
    {
        var d = NewDraft();
        d.Dismiss();
        d.Status.Should().Be(DraftStatus.Dismissed);
        var firstUtc = d.DismissedUtc;
        d.Dismiss();
        d.Status.Should().Be(DraftStatus.Dismissed);
        d.DismissedUtc.Should().Be(firstUtc);
    }
}
