using FluentAssertions;
using MortgageLaw.EdcTracker.Models;
using Xunit;

namespace EdcTracker.Tests;

public class SubStepTemplateTests
{
    [Fact]
    public void Template_Create_rejects_empty_step_key()
    {
        var act = () => SubStepTemplate.Create("  ", EnvironmentType.UAT);
        act.Should().Throw<WorkflowException>().WithMessage("*Template step key*");
    }

    [Fact]
    public void Template_Create_trims_step_key()
    {
        var t = SubStepTemplate.Create("  request_credentials  ", EnvironmentType.UAT);
        t.TemplateStepKey.Should().Be("request_credentials");
        t.EnvironmentType.Should().Be(EnvironmentType.UAT);
    }

    [Fact]
    public void Template_EditNotes_rejects_too_long()
    {
        var t = SubStepTemplate.Create("k", EnvironmentType.UAT);
        var act = () => t.EditNotes(new string('x', 501));
        act.Should().Throw<WorkflowException>().WithMessage("*Notes too long*");
    }

    [Fact]
    public void Template_EditNotes_clears_on_whitespace()
    {
        var t = SubStepTemplate.Create("k", EnvironmentType.UAT);
        t.EditNotes("hello");
        t.Notes.Should().Be("hello");
        t.EditNotes("   ");
        t.Notes.Should().BeNull();
    }

    [Fact]
    public void Template_TouchUpdated_advances_UpdatedUtc()
    {
        var t = SubStepTemplate.Create("k", EnvironmentType.UAT);
        var before = t.UpdatedUtc;
        Thread.Sleep(5);
        t.TouchUpdated();
        t.UpdatedUtc.Should().BeAfter(before);
    }

    [Fact]
    public void Item_Create_rejects_empty_name()
    {
        var act = () => SubStepTemplateItem.Create(Guid.NewGuid(), "  ", 1, OwnerRole.MortgageLaw);
        act.Should().Throw<WorkflowException>().WithMessage("*Item name*");
    }

    [Fact]
    public void Item_Create_rejects_non_positive_sequence()
    {
        var act = () => SubStepTemplateItem.Create(Guid.NewGuid(), "Name", 0, OwnerRole.MortgageLaw);
        act.Should().Throw<WorkflowException>().WithMessage("*Sequence number*");
    }

    [Fact]
    public void Item_Create_accepts_null_owner_role()
    {
        var i = SubStepTemplateItem.Create(Guid.NewGuid(), "Name", 1, null);
        i.OwnerRole.Should().BeNull();
    }

    [Fact]
    public void Item_Rename_rejects_empty()
    {
        var i = SubStepTemplateItem.Create(Guid.NewGuid(), "Original", 1, null);
        var act = () => i.Rename("  ");
        act.Should().Throw<WorkflowException>().WithMessage("*Item name*");
    }

    [Fact]
    public void Item_Rename_trims_and_applies()
    {
        var i = SubStepTemplateItem.Create(Guid.NewGuid(), "Original", 1, null);
        i.Rename("  New  ");
        i.DisplayName.Should().Be("New");
    }

    [Fact]
    public void Item_Reassign_accepts_null_for_inherit()
    {
        var i = SubStepTemplateItem.Create(Guid.NewGuid(), "Name", 1, OwnerRole.MortgageLaw);
        i.Reassign(null);
        i.OwnerRole.Should().BeNull();
    }

    [Fact]
    public void Item_SetSequence_rejects_non_positive()
    {
        var i = SubStepTemplateItem.Create(Guid.NewGuid(), "Name", 1, null);
        var act = () => i.SetSequence(0);
        act.Should().Throw<WorkflowException>().WithMessage("*Sequence number*");
    }
}
