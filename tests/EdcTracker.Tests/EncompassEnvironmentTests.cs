using FluentAssertions;
using MortgageLaw.EdcTracker.Models;
using Xunit;

namespace EdcTracker.Tests;

public class EncompassEnvironmentTests
{
    private static byte[] FakeEnc(string s = "ciphertext") => System.Text.Encoding.UTF8.GetBytes(s);

    [Fact]
    public void Create_rejects_empty_instanceId()
    {
        var act = () => EncompassEnvironment.Create(Guid.NewGuid(), EnvironmentType.UAT, "  ", FakeEnc(), FakeEnc());
        act.Should().Throw<WorkflowException>().WithMessage("*Instance ID*");
    }

    [Fact]
    public void Create_rejects_empty_clientIdEnc()
    {
        var act = () => EncompassEnvironment.Create(Guid.NewGuid(), EnvironmentType.UAT, "BE11111111", Array.Empty<byte>(), FakeEnc());
        act.Should().Throw<WorkflowException>().WithMessage("*Client ID*");
    }

    [Fact]
    public void Create_rejects_empty_clientSecretEnc()
    {
        var act = () => EncompassEnvironment.Create(Guid.NewGuid(), EnvironmentType.UAT, "BE11111111", FakeEnc(), Array.Empty<byte>());
        act.Should().Throw<WorkflowException>().WithMessage("*Client Secret*");
    }

    [Fact]
    public void RecordProbe_truncates_error_to_200_chars()
    {
        var env = EncompassEnvironment.Create(Guid.NewGuid(), EnvironmentType.UAT, "BE11111111", FakeEnc(), FakeEnc());
        var longErr = new string('x', 500);
        env.RecordProbe(success: false, errorSnippet: longErr);
        env.LastProbeError!.Length.Should().Be(200);
        env.LastProbeSuccess.Should().Be(false);
        env.LastProbeUtc.Should().NotBeNull();
    }

    [Fact]
    public void RecordProbe_clears_error_on_success()
    {
        var env = EncompassEnvironment.Create(Guid.NewGuid(), EnvironmentType.UAT, "BE11111111", FakeEnc(), FakeEnc());
        env.RecordProbe(success: false, errorSnippet: "earlier failure");
        env.LastProbeError.Should().Be("earlier failure");
        env.RecordProbe(success: true, errorSnippet: null);
        env.LastProbeSuccess.Should().Be(true);
        env.LastProbeError.Should().BeNull();
    }

    [Fact]
    public void Update_changes_all_three_fields_when_provided()
    {
        var env = EncompassEnvironment.Create(Guid.NewGuid(), EnvironmentType.UAT, "BE11111111", FakeEnc("old-id"), FakeEnc("old-secret"));
        env.Update("BE22222222", FakeEnc("new-id"), FakeEnc("new-secret"));
        env.InstanceId.Should().Be("BE22222222");
        env.ClientIdEnc.Should().BeEquivalentTo(FakeEnc("new-id"));
        env.ClientSecretEnc.Should().BeEquivalentTo(FakeEnc("new-secret"));
    }
}
