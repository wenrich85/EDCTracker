using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace MortgageLaw.EdcTracker.Services.Encompass;

public class EncompassClient : IEncompassClient
{
    private readonly HttpClient _http;
    private readonly EncompassClientOptions _options;

    public EncompassClient(HttpClient http, IOptions<EncompassClientOptions> options)
    {
        _http = http;
        _options = options.Value;
    }

    public async Task<EncompassTokenResult> AcquireTokenAsync(
        string clientId, string clientSecret, string instanceId, CancellationToken ct)
    {
        var body = new FormUrlEncodedContent(new[]
        {
            new KeyValuePair<string, string>("grant_type", "client_credentials"),
            new KeyValuePair<string, string>("client_id", $"{clientId}@encompass:{instanceId}"),
            new KeyValuePair<string, string>("client_secret", clientSecret),
            new KeyValuePair<string, string>("scope", _options.Scope),
        });
        try
        {
            using var resp = await _http.PostAsync(_options.TokenEndpoint, body, ct);
            var raw = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
                return new EncompassTokenResult(false, (int)resp.StatusCode, null, null, raw);
            var json = JsonSerializer.Deserialize<TokenResponse>(raw);
            return new EncompassTokenResult(true, (int)resp.StatusCode, json?.AccessToken, json?.ExpiresIn, null);
        }
        catch (TaskCanceledException ex)
        {
            return new EncompassTokenResult(false, null, null, null, $"Timeout: {ex.Message}");
        }
        catch (HttpRequestException ex)
        {
            return new EncompassTokenResult(false, null, null, null, ex.Message);
        }
    }

    private record TokenResponse(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("expires_in")] int? ExpiresIn);
}
