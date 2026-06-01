namespace MortgageLaw.EdcTracker.Models;

public class EncompassEnvironment
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid LenderClientId { get; private set; }
    public EnvironmentType EnvironmentType { get; private set; }
    public string InstanceId { get; private set; } = "";
    public byte[] ClientIdEnc { get; private set; } = Array.Empty<byte>();
    public byte[] ClientSecretEnc { get; private set; } = Array.Empty<byte>();
    public DateTime CredentialsReceivedUtc { get; private set; } = DateTime.UtcNow;
    public DateTime? LastProbeUtc { get; private set; }
    public bool? LastProbeSuccess { get; private set; }
    public string? LastProbeError { get; private set; }

    private EncompassEnvironment() { }

    public static EncompassEnvironment Create(Guid lenderId, EnvironmentType env, string instanceId,
        byte[] clientIdEnc, byte[] clientSecretEnc)
    {
        if (string.IsNullOrWhiteSpace(instanceId)) throw new WorkflowException("Instance ID is required.");
        if (clientIdEnc is null || clientIdEnc.Length == 0) throw new WorkflowException("Client ID is required.");
        if (clientSecretEnc is null || clientSecretEnc.Length == 0) throw new WorkflowException("Client Secret is required.");
        return new EncompassEnvironment
        {
            LenderClientId = lenderId,
            EnvironmentType = env,
            InstanceId = instanceId.Trim(),
            ClientIdEnc = clientIdEnc,
            ClientSecretEnc = clientSecretEnc
        };
    }

    public void Update(string instanceId, byte[] clientIdEnc, byte[] clientSecretEnc)
    {
        if (string.IsNullOrWhiteSpace(instanceId)) throw new WorkflowException("Instance ID is required.");
        if (clientIdEnc is null || clientIdEnc.Length == 0) throw new WorkflowException("Client ID is required.");
        if (clientSecretEnc is null || clientSecretEnc.Length == 0) throw new WorkflowException("Client Secret is required.");
        InstanceId = instanceId.Trim();
        ClientIdEnc = clientIdEnc;
        ClientSecretEnc = clientSecretEnc;
    }

    public void RecordProbe(bool success, string? errorSnippet)
    {
        LastProbeUtc = DateTime.UtcNow;
        LastProbeSuccess = success;
        if (success)
        {
            LastProbeError = null;
        }
        else
        {
            LastProbeError = errorSnippet is null
                ? null
                : (errorSnippet.Length > 200 ? errorSnippet[..200] : errorSnippet);
        }
    }
}
