using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Options;
using MortgageLaw.EdcTracker.Services.Encompass;
using Xunit;

namespace EdcTracker.Tests;

public class EncompassClientTests
{
    private sealed class StubHandler : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBody { get; private set; }
        public Func<HttpRequestMessage, HttpResponseMessage>? Responder { get; set; }
        public Exception? Throw { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            LastRequest = request;
            if (request.Content is not null)
                LastBody = await request.Content.ReadAsStringAsync(ct);
            if (Throw is not null) throw Throw;
            return Responder!(request);
        }
    }

    private static EncompassClient NewClient(StubHandler handler, EncompassClientOptions? opts = null)
    {
        var http = new HttpClient(handler);
        return new EncompassClient(http, Options.Create(opts ?? new EncompassClientOptions
        {
            TokenEndpoint = "https://test.example/oauth2/v2/token",
            Scope = "lp",
            TimeoutSeconds = 10
        }));
    }

    [Fact]
    public async Task Returns_success_for_200_with_token_json()
    {
        var handler = new StubHandler
        {
            Responder = _ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"access_token\":\"tok-abc\",\"expires_in\":1800}",
                    Encoding.UTF8, "application/json")
            }
        };
        var client = NewClient(handler);

        var result = await client.AcquireTokenAsync("cid", "csec", "BE11111111", default);

        result.Success.Should().BeTrue();
        result.HttpStatus.Should().Be(200);
        result.AccessToken.Should().Be("tok-abc");
        result.ExpiresIn.Should().Be(1800);
        result.Error.Should().BeNull();
    }

    [Fact]
    public async Task Returns_failure_for_401_with_error_body()
    {
        var handler = new StubHandler
        {
            Responder = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized)
            {
                Content = new StringContent("{\"error\":\"invalid_client\"}", Encoding.UTF8, "application/json")
            }
        };
        var client = NewClient(handler);

        var result = await client.AcquireTokenAsync("cid", "csec", "BE11111111", default);

        result.Success.Should().BeFalse();
        result.HttpStatus.Should().Be(401);
        result.AccessToken.Should().BeNull();
        result.Error.Should().Contain("invalid_client");
    }

    [Fact]
    public async Task Returns_failure_with_null_status_on_TaskCanceledException()
    {
        var handler = new StubHandler { Throw = new TaskCanceledException("simulated timeout") };
        var client = NewClient(handler);

        var result = await client.AcquireTokenAsync("cid", "csec", "BE11111111", default);

        result.Success.Should().BeFalse();
        result.HttpStatus.Should().BeNull();
        result.Error.Should().StartWith("Timeout");
    }

    [Fact]
    public async Task Returns_failure_with_null_status_on_HttpRequestException()
    {
        var handler = new StubHandler { Throw = new HttpRequestException("dns failure") };
        var client = NewClient(handler);

        var result = await client.AcquireTokenAsync("cid", "csec", "BE11111111", default);

        result.Success.Should().BeFalse();
        result.HttpStatus.Should().BeNull();
        result.Error.Should().Be("dns failure");
    }

    [Fact]
    public async Task Posts_form_encoded_body_with_grant_type_client_credentials()
    {
        var handler = new StubHandler
        {
            Responder = _ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"access_token\":\"t\",\"expires_in\":1}", Encoding.UTF8, "application/json")
            }
        };
        var client = NewClient(handler);
        await client.AcquireTokenAsync("cid", "csec", "BE11111111", default);

        handler.LastRequest!.Method.Should().Be(HttpMethod.Post);
        handler.LastRequest.RequestUri!.ToString().Should().Be("https://test.example/oauth2/v2/token");
        handler.LastRequest.Content!.Headers.ContentType!.MediaType
            .Should().Be("application/x-www-form-urlencoded");
        handler.LastBody.Should().Contain("grant_type=client_credentials");
        handler.LastBody.Should().Contain("scope=lp");
    }

    [Fact]
    public async Task Composes_client_id_with_instance_id_suffix()
    {
        var handler = new StubHandler
        {
            Responder = _ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"access_token\":\"t\",\"expires_in\":1}", Encoding.UTF8, "application/json")
            }
        };
        var client = NewClient(handler);
        await client.AcquireTokenAsync("the-client-id", "the-secret", "BE99999999", default);

        // FormUrlEncodedContent percent-encodes @ as %40 and : as %3A
        handler.LastBody.Should().Contain("client_id=the-client-id%40encompass%3ABE99999999");
        handler.LastBody.Should().Contain("client_secret=the-secret");
    }
}
