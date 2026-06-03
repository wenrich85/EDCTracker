using FluentAssertions;
using MortgageLaw.EdcTracker.Models;
using Xunit;

namespace EdcTracker.Tests;

public class LenderContactTests
{
    private static LenderClient MakeLender() => LenderClient.Create("Acme", "acme");

    private static LenderContact MakeContact(LenderClient lender, string name = "Dana", string email = "dana@acme.test", bool primary = true)
        => lender.AddContact(name, email, ContactRole.ProjectLead, primary);

    [Fact]
    public void Rename_rejects_empty_or_whitespace()
    {
        var lender = MakeLender();
        var contact = MakeContact(lender);
        var act = () => contact.Rename("   ");
        act.Should().Throw<WorkflowException>().WithMessage("*name is required*");
    }

    [Fact]
    public void Rename_trims_and_applies()
    {
        var lender = MakeLender();
        var contact = MakeContact(lender);
        contact.Rename("  Dana Smith  ");
        contact.FullName.Should().Be("Dana Smith");
    }

    [Fact]
    public void ChangeEmail_rejects_missing_at_symbol()
    {
        var lender = MakeLender();
        var contact = MakeContact(lender);
        var act = () => contact.ChangeEmail("not-an-email");
        act.Should().Throw<WorkflowException>().WithMessage("*valid contact email*");
    }

    [Fact]
    public void ChangeEmail_lowercases_and_trims()
    {
        var lender = MakeLender();
        var contact = MakeContact(lender);
        contact.ChangeEmail("  NEW@Acme.TEST  ");
        contact.Email.Should().Be("new@acme.test");
    }

    [Fact]
    public void ChangeRole_assigns_directly()
    {
        var lender = MakeLender();
        var contact = MakeContact(lender);
        contact.ChangeRole(ContactRole.Executive);
        contact.Role.Should().Be(ContactRole.Executive);
    }

    [Fact]
    public void RemoveContact_removes_when_found()
    {
        var lender = MakeLender();
        var contact = MakeContact(lender);
        lender.RemoveContact(contact.Id);
        lender.Contacts.Should().BeEmpty();
    }

    [Fact]
    public void RemoveContact_throws_when_not_found()
    {
        var lender = MakeLender();
        var act = () => lender.RemoveContact(Guid.NewGuid());
        act.Should().Throw<WorkflowException>().WithMessage("*not found*");
    }

    [Fact]
    public void PromoteContactToPrimary_demotes_others_and_promotes_target()
    {
        var lender = MakeLender();
        var a = lender.AddContact("Alice", "alice@acme.test", ContactRole.ProjectLead, isPrimary: true);
        var b = lender.AddContact("Bob", "bob@acme.test", ContactRole.TechContact, isPrimary: false);

        lender.PromoteContactToPrimary(b.Id);

        lender.Contacts.Single(c => c.Id == a.Id).IsPrimary.Should().BeFalse();
        lender.Contacts.Single(c => c.Id == b.Id).IsPrimary.Should().BeTrue();
    }

    [Fact]
    public void PromoteContactToPrimary_throws_when_not_found()
    {
        var lender = MakeLender();
        MakeContact(lender);
        var act = () => lender.PromoteContactToPrimary(Guid.NewGuid());
        act.Should().Throw<WorkflowException>().WithMessage("*not found*");
    }
}
