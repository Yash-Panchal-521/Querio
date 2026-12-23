using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.ServerSentEvents;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Querio.Api.Tests.Api;
using Querio.Application.Common.Abstractions;
using Querio.Infrastructure.Ingestion;
using Querio.Infrastructure.Persistence;

namespace Querio.Api.Tests.Questions;

/// <summary>Uploads, ingests and asks through the real HTTP surface.</summary>
internal sealed class QuestionScenario(QuerioApiFixture fixture)
{
    public const string Handbook =
        "# Handbook\n\n## Leave\n\nParental leave is 26 weeks at full pay.\n\n## Benefits\n\nDental cover is included for partners.";

    public TenantScenario Tenants { get; } = new(fixture);

    public async Task<(HttpClient Client, Guid TenantId)> OrganizationWithAsync(
        string uid,
        string content = Handbook,
        string fileName = "handbook.md")
    {
        var (client, tenantId) = await Tenants.OrganizationAsync(uid, $"{uid}@example.com", $"{uid} Ltd");
        await UploadAsync(client, tenantId, fileName, content);

        return (client, tenantId);
    }

    public async Task<Guid> UploadAsync(HttpClient client, Guid tenantId, string fileName, string content)
    {
        using var form = new MultipartFormDataContent();
        using var file = new ByteArrayContent(Encoding.UTF8.GetBytes(content));
        file.Headers.ContentType = new MediaTypeHeaderValue("text/markdown");
        form.Add(file, "file", fileName);

        using var uploaded = await client.PostAsync($"/api/v1/tenants/{tenantId}/documents", form, Token);
        uploaded.EnsureSuccessStatusCode();

        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var job = await new IngestionJobStore(scope.ServiceProvider.GetRequiredService<QuerioDbContext>())
            .ClaimAsync("question-test", DateTimeOffset.UtcNow, TimeSpan.FromMinutes(2), Token);

        job.ShouldNotBeNull();
        scope.ServiceProvider.GetRequiredService<ITenantScope>().Establish(job.TenantId);
        await scope.ServiceProvider.GetRequiredService<IngestionJobRunner>().RunAsync(job, Token);

        return (await TenantScenario.ReadAsync(uploaded)).GetProperty("id").GetGuid();
    }

    public static Task<HttpResponseMessage> PostAsync(HttpClient client, Guid tenantId, string? text) =>
        client.PostAsJsonAsync($"/api/v1/tenants/{tenantId}/questions", new { Text = text }, Token);

    public static async Task<Told> AskAsync(HttpClient client, Guid tenantId, string text)
    {
        using var response = await PostAsync(client, tenantId, text);

        return await ReadAsync(response);
    }

    public static async Task<Told> ReadAsync(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        response.Content.Headers.ContentType!.MediaType.ShouldBe("text/event-stream");

        await using var body = await response.Content.ReadAsStreamAsync(Token);
        var events = new List<(string Name, JsonElement Data)>();

        await foreach (var item in SseParser.Create(body).EnumerateAsync(Token))
        {
            events.Add((item.EventType, JsonSerializer.Deserialize<JsonElement>(item.Data)));
        }

        return new Told(events);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Everything one answer sent, in order.</summary>
    internal sealed record Told(IReadOnlyList<(string Name, JsonElement Data)> Events)
    {
        public JsonElement[] Sources => [.. Events[0].Data.GetProperty("sources").EnumerateArray()];

        public string Text => string.Concat(
            Events.Where(happened => happened.Name == "text").Select(happened => happened.Data.GetProperty("text").GetString()));

        public int[] Citations =>
            [.. Events.Where(happened => happened.Name == "citation").Select(happened => happened.Data.GetProperty("number").GetInt32())];

        public (string Name, JsonElement Data) Last => Events[^1];

        public string? Outcome => Last.Data.TryGetProperty("outcome", out var outcome) ? outcome.GetString() : null;
    }
}
