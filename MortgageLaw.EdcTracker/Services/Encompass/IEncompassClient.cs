namespace MortgageLaw.EdcTracker.Services.Encompass;

public interface IEncompassClient
{
    Task<EncompassTokenResult> AcquireTokenAsync(
        string clientId, string clientSecret, string instanceId, CancellationToken ct);
}
