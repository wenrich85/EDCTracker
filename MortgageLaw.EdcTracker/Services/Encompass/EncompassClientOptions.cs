namespace MortgageLaw.EdcTracker.Services.Encompass;

public class EncompassClientOptions
{
    public string TokenEndpoint { get; set; } = "https://api.elliemae.com/oauth2/v2/token";
    public string Scope { get; set; } = "lp";
    public int TimeoutSeconds { get; set; } = 10;
}
