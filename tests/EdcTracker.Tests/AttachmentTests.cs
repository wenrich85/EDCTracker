using FluentAssertions;
using MortgageLaw.EdcTracker.Models;
using Xunit;

namespace EdcTracker.Tests;

public class AttachmentTests
{
    private static Attachment NewAttachment(string? caption = null) =>
        Attachment.Create(
            id: Guid.NewGuid(),
            workflowStepId: Guid.NewGuid(),
            workflowSubStepId: null,
            originalFileName: "screenshot.png",
            storedFileName: "abcdef.png",
            contentType: "image/png",
            sizeBytes: 12345,
            caption: caption);

    [Fact]
    public void Create_rejects_empty_originalFileName()
    {
        var act = () => Attachment.Create(Guid.NewGuid(), Guid.NewGuid(), null,
            originalFileName: "  ", storedFileName: "abc.png", contentType: "image/png",
            sizeBytes: 1, caption: null);
        act.Should().Throw<WorkflowException>().WithMessage("*File name*");
    }

    [Fact]
    public void Create_rejects_empty_storedFileName()
    {
        var act = () => Attachment.Create(Guid.NewGuid(), Guid.NewGuid(), null,
            originalFileName: "x.png", storedFileName: "", contentType: "image/png",
            sizeBytes: 1, caption: null);
        act.Should().Throw<WorkflowException>().WithMessage("*Stored file name*");
    }

    [Fact]
    public void Create_rejects_caption_longer_than_500()
    {
        var longCaption = new string('x', 501);
        var act = () => NewAttachment(caption: longCaption);
        act.Should().Throw<WorkflowException>().WithMessage("*Caption*");
    }

    [Fact]
    public void Create_trims_caption()
    {
        var att = NewAttachment(caption: "  hi  ");
        att.Caption.Should().Be("hi");
    }

    [Fact]
    public void Create_allows_null_caption()
    {
        var att = NewAttachment(caption: null);
        att.Caption.Should().BeNull();
    }

    [Fact]
    public void EditCaption_allows_null_to_clear()
    {
        var att = NewAttachment(caption: "had one");
        att.EditCaption(null);
        att.Caption.Should().BeNull();
    }

    [Fact]
    public void EditCaption_rejects_too_long()
    {
        var att = NewAttachment();
        var act = () => att.EditCaption(new string('y', 501));
        act.Should().Throw<WorkflowException>().WithMessage("*Caption*");
    }
}
