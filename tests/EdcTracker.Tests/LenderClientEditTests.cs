using FluentAssertions;
using MortgageLaw.EdcTracker.Models;
using Xunit;

namespace EdcTracker.Tests;

public class LenderClientEditTests
{
    private static LenderClient MakeLender() => LenderClient.Create("Acme Mortgage", "acme");

    [Fact]
    public void Rename_rejects_empty_or_whitespace()
    {
        var lender = MakeLender();
        var act = () => lender.Rename("   ");
        act.Should().Throw<WorkflowException>().WithMessage("*name is required*");
    }

    [Fact]
    public void Rename_trims_and_applies()
    {
        var lender = MakeLender();
        lender.Rename("  New Name  ");
        lender.Name.Should().Be("New Name");
    }

    [Fact]
    public void Rename_rejects_over_200_chars()
    {
        var lender = MakeLender();
        var act = () => lender.Rename(new string('x', 201));
        act.Should().Throw<WorkflowException>().WithMessage("*too long*");
    }

    [Fact]
    public void ChangeSlug_normalizes_to_lowercase_and_trims()
    {
        var lender = MakeLender();
        lender.ChangeSlug("  NEW-Slug_42  ");
        lender.Slug.Should().Be("new-slug_42");
    }

    [Fact]
    public void ChangeSlug_rejects_spaces_and_punctuation()
    {
        var lender = MakeLender();
        var act = () => lender.ChangeSlug("has spaces");
        act.Should().Throw<WorkflowException>().WithMessage("*lowercase letters, digits*");

        var act2 = () => lender.ChangeSlug("has@symbols");
        act2.Should().Throw<WorkflowException>().WithMessage("*lowercase letters, digits*");
    }

    [Fact]
    public void SetStatus_assigns_directly()
    {
        var lender = MakeLender();
        lender.SetStatus(LenderStatus.Paused);
        lender.Status.Should().Be(LenderStatus.Paused);
    }

    [Fact]
    public void EditNotes_clears_on_empty_and_enforces_max_length()
    {
        var lender = MakeLender();
        lender.EditNotes("hello world");
        lender.Notes.Should().Be("hello world");
        lender.EditNotes("   ");
        lender.Notes.Should().BeNull();

        var act = () => lender.EditNotes(new string('y', 2001));
        act.Should().Throw<WorkflowException>().WithMessage("*too long*");
    }
}
