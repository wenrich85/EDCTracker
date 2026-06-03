using FluentAssertions;
using MortgageLaw.EdcTracker.Models;
using Xunit;

namespace EdcTracker.Tests;

public class SubStepTemplateItemAttachmentTests
{
    private static SubStepTemplateItemAttachment Make(
        string original = "screenshot.png",
        string stored = "abcdef.png",
        string contentType = "image/png",
        long size = 1024,
        string? caption = null)
        => SubStepTemplateItemAttachment.Create(
            id: Guid.NewGuid(),
            subStepTemplateItemId: Guid.NewGuid(),
            originalFileName: original,
            storedFileName: stored,
            contentType: contentType,
            sizeBytes: size,
            caption: caption);

    [Fact]
    public void Create_rejects_empty_OriginalFileName()
    {
        var act = () => Make(original: "  ");
        act.Should().Throw<WorkflowException>().WithMessage("*File name is required*");
    }

    [Fact]
    public void Create_rejects_empty_ContentType()
    {
        var act = () => Make(contentType: "");
        act.Should().Throw<WorkflowException>().WithMessage("*Content type is required*");
    }

    [Fact]
    public void Create_rejects_negative_SizeBytes()
    {
        var act = () => Make(size: -1);
        act.Should().Throw<WorkflowException>().WithMessage("*Size*");
    }

    [Fact]
    public void Create_trims_filename_and_caption()
    {
        var a = Make(original: "  hero.jpg  ", caption: "  marketplace screen  ");
        a.OriginalFileName.Should().Be("hero.jpg");
        a.Caption.Should().Be("marketplace screen");
    }

    [Fact]
    public void EditCaption_clears_on_whitespace_and_enforces_max_length()
    {
        var a = Make(caption: "original");
        a.EditCaption("   ");
        a.Caption.Should().BeNull();

        var act = () => a.EditCaption(new string('x', 501));
        act.Should().Throw<WorkflowException>().WithMessage("*too long*");
    }
}
