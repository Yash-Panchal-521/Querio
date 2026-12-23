using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Querio.Api.Endpoints;
using Querio.Api.Tests.Api;

namespace Querio.Api.Tests.Questions;

/// <summary>The only unauthenticated way in, so what it cannot do matters more than what it can.</summary>
[Collection(nameof(QuerioApiCollection))]
public sealed class DemoTests(QuerioApiFixture fixture) : IAsyncLifetime
{
    private readonly QuestionScenario scenario = new(fixture);

    private DemoOptions Demo => fixture.Factory.Services.GetRequiredService<IOptions<DemoOptions>>().Value;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await fixture.ResetAsync();

    public ValueTask DisposeAsync()
    {
        Demo.TenantId = null;

        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task It_does_not_exist_until_it_is_configured()
    {
        await scenario.OrganizationWithAsync("undemonstrated");
        using var visitor = fixture.CreateClient();

        using var summary = await visitor.GetAsync("/api/v1/demo", Token);
        using var asked = await visitor.PostAsJsonAsync("/api/v1/demo/questions", new { Text = "How long?" }, Token);

        summary.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        asked.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_visitor_can_ask_only_the_chosen_organization()
    {
        await scenario.OrganizationWithAsync("bystander", "# Private\n\nParental leave is a secret here.", "private.md");
        var (_, demo) = await scenario.OrganizationWithAsync("showcase");
        Demo.TenantId = demo;

        using var visitor = fixture.CreateClient();
        using var summary = await visitor.GetAsync("/api/v1/demo", Token);
        (await TenantScenario.ReadAsync(summary)).GetProperty("documents")[0].GetString().ShouldBe("handbook.md");

        using var asked = await visitor.PostAsJsonAsync(
            "/api/v1/demo/questions",
            new { Text = "Is parental leave a secret here?" },
            Token);

        var told = await QuestionScenario.ReadAsync(asked);

        told.Outcome.ShouldBe("Answered");
        told.Sources.ShouldAllBe(source => source.GetProperty("documentName").GetString() == "handbook.md");
    }

    [Fact]
    public async Task A_visitor_gets_nothing_else()
    {
        var (_, demo) = await scenario.OrganizationWithAsync("lookonly");
        Demo.TenantId = demo;

        using var visitor = fixture.CreateClient();

        foreach (var path in new[] { "", "/documents", "/questions", "/members", "/usage" })
        {
            using var response = await visitor.GetAsync($"/api/v1/tenants/{demo}{path}", Token);

            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, path);
        }
    }

    [Fact]
    public async Task Polling_it_does_not_keep_the_database_awake()
    {
        var (owner, demo) = await scenario.OrganizationWithAsync("polled");
        Demo.TenantId = demo;

        using var visitor = fixture.CreateClient();
        using var first = await visitor.GetAsync("/api/v1/demo", Token);
        await scenario.UploadAsync(owner, demo, "later.md", "# Later\n\nAdded afterwards.");
        using var second = await visitor.GetAsync("/api/v1/demo", Token);

        // The new file is not seen yet, which is how we know nothing was asked of the database.
        (await TenantScenario.ReadAsync(second)).GetProperty("documents").GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task Visitors_are_throttled()
    {
        var (_, demo) = await scenario.OrganizationWithAsync("popular");
        Demo.TenantId = demo;

        // Signed in, only so that this uses up its own allowance. Every anonymous test shares one
        // address, and whichever ran after this one would find itself throttled.
        using var visitor = fixture.CreateAuthenticatedClient("eager-visitor");
        var statuses = new List<HttpStatusCode>();

        for (var attempt = 0; attempt < 8; attempt++)
        {
            using var response = await visitor.PostAsJsonAsync("/api/v1/demo/questions", new { Text = "How long?" }, Token);
            statuses.Add(response.StatusCode);
        }

        statuses.ShouldContain(HttpStatusCode.TooManyRequests);
    }
}
