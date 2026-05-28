using FluentAssertions;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class TemplateRegistryTests
{
    private static ITemplateRegistry NewRegistry() => new JsonTemplateRegistry();

    [Fact]
    public void Loads_seven_templates_from_manifest()
    {
        var reg = NewRegistry();
        reg.All().Should().HaveCount(7);
        reg.All().Select(t => t.Key).Should().Contain(new[] {
            "request_credentials_intro", "persona_setup_instructions", "test_loan_request",
            "form_delivery", "uat_signoff", "prod_kickoff", "weekly_status_update"
        });
    }

    [Fact]
    public void Filters_by_environment_is_visible_via_descriptors()
    {
        var reg = NewRegistry();
        reg.Get("request_credentials_intro")!.Environment.Should().Be(EnvironmentType.UAT);
        reg.Get("prod_kickoff")!.Environment.Should().Be(EnvironmentType.Production);
        reg.Get("persona_setup_instructions")!.Environment.Should().BeNull();
    }

    [Fact]
    public void Get_returns_null_for_unknown_key()
    {
        var reg = NewRegistry();
        reg.Get("does_not_exist").Should().BeNull();
    }
}
