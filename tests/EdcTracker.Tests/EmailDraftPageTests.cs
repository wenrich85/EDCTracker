using System.Net;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class EmailDraftPageTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;
    public EmailDraftPageTests(WebApplicationFactory<Program> factory) => _factory = factory;

    [Fact]
    public async Task Approve_returns_302_to_mailto_url()
    {
        Guid draftId;
        Guid lenderId;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var wf = scope.ServiceProvider.GetRequiredService<WorkflowService>();
            var email = scope.ServiceProvider.GetRequiredService<EmailService>();

            var lender = await wf.CreateLenderAsync("PageTest",
                $"pg-{Guid.NewGuid():N}"[..10], "Pat Tester", "pat@page.test", startUat: true);
            lenderId = lender.Id;
            var run = await db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
            var draft = await email.GenerateDraftAsync(run.Id, run.Steps.OrderBy(s => s.SequenceNumber).First().Id,
                "request_credentials_intro");
            draftId = draft.Id;
        }

        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var get = await client.GetAsync($"/Lenders/EmailDraft?id={draftId}&lenderId={lenderId}");
        get.StatusCode.Should().Be(HttpStatusCode.OK);
        var html = await get.Content.ReadAsStringAsync();
        html.Should().Contain("Approve");

        var token = ExtractAntiforgeryToken(html);
        var cookies = get.Headers.GetValues("Set-Cookie");

        var post = new HttpRequestMessage(HttpMethod.Post,
            $"/Lenders/EmailDraft?id={draftId}&lenderId={lenderId}&handler=Approve");
        post.Headers.Add("Cookie", string.Join("; ", cookies));
        post.Content = new FormUrlEncodedContent(new[]
        {
            new KeyValuePair<string, string>("__RequestVerificationToken", token)
        });
        var resp = await client.SendAsync(post);

        resp.StatusCode.Should().Be(HttpStatusCode.Redirect);
        // Note: HttpResponseHeaders.Location's typed parser rejects mailto: URIs with query parameters
        // (stricter than Uri.TryCreate), so we read the raw header value instead.
        var locationHeader = resp.Headers.GetValues("Location").First();
        locationHeader.Should().StartWith("mailto:");
    }

    private static string ExtractAntiforgeryToken(string html)
    {
        const string marker = "name=\"__RequestVerificationToken\"";
        var idx = html.IndexOf(marker);
        if (idx < 0) throw new InvalidOperationException("Antiforgery token not found in page.");
        var valueIdx = html.IndexOf("value=\"", idx) + "value=\"".Length;
        var end = html.IndexOf("\"", valueIdx);
        return html.Substring(valueIdx, end - valueIdx);
    }
}
