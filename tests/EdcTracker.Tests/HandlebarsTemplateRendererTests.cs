using FluentAssertions;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class HandlebarsTemplateRendererTests
{
    private static object SimpleContext() => new
    {
        lender = new { name = "Acme" },
        step = new { blockerReason = (string?)null }
    };

    [Fact]
    public void Render_substitutes_lender_name()
    {
        var r = new HandlebarsTemplateRenderer();
        r.Render("Hi {{lender.name}}", SimpleContext()).Should().Be("Hi Acme");
    }

    [Fact]
    public void Render_throws_when_referenced_path_is_unknown()
    {
        var r = new HandlebarsTemplateRenderer();
        var act = () => r.Render("Hi {{lender.unknownField}}", SimpleContext());
        act.Should().Throw<WorkflowException>().WithMessage("*unknownField*");
    }

    [Fact]
    public void Render_supports_if_blocks()
    {
        var r = new HandlebarsTemplateRenderer();
        var ctxNoBlock = new { step = new { blockerReason = (string?)null } };
        var ctxBlock   = new { step = new { blockerReason = "waiting on lender" } };
        var template = "{{#if step.blockerReason}}Blocked: {{step.blockerReason}}{{else}}OK{{/if}}";
        r.Render(template, ctxNoBlock).Should().Be("OK");
        r.Render(template, ctxBlock).Should().Be("Blocked: waiting on lender");
    }

    [Fact]
    public void Render_caches_compiled_template()
    {
        var r = new HandlebarsTemplateRenderer();
        var t = "Hi {{lender.name}}";
        var c = SimpleContext();
        r.Render(t, c);
        r.Render(t, c);
        r.CompileCount.Should().Be(1);
    }
}
