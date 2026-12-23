using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Querio.Api.Tests.Api;
using Querio.Application.Common.Abstractions;
using Querio.Domain.Documents;
using Querio.Infrastructure.Persistence;

namespace Querio.Api.Tests.Questions;

/// <summary>
/// Against a real Postgres with real indexes, because every failure worth catching here lives in
/// the database: a filter applied after an approximate index, a vector from another model, a word
/// that breaks the query syntax.
/// </summary>
[Collection(nameof(QuerioApiCollection))]
public sealed class PassageSearchTests(QuerioApiFixture fixture) : IAsyncLifetime
{
    private readonly QuestionScenario scenario = new(fixture);

    public async ValueTask InitializeAsync() => await fixture.ResetAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Another_organizations_passages_are_never_returned()
    {
        const string Secret = "# Plans\n\nThe merger closes in March and the code name is Bluebird.";

        await scenario.OrganizationWithAsync("rival", Secret, "plans.md");
        var (_, mine) = await scenario.OrganizationWithAsync("me");

        // Word for word what the other organization wrote, so both rankings would put it first.
        var found = await SearchAsync(mine, "The merger closes in March and the code name is Bluebird.");

        found.ShouldNotBeEmpty();
        found.ShouldAllBe(passage => passage.DocumentName == "handbook.md");
    }

    [Fact]
    public async Task A_small_organization_is_not_crowded_out_by_a_large_one()
    {
        var (_, large) = await scenario.OrganizationWithAsync("large");
        var (_, small) = await scenario.OrganizationWithAsync("small", "# Notes\n\nZinc oxide.", "notes.md");

        await FloodAsync(large, "quarterly totals", 400);

        // Words cannot help: nothing in the small organization shares one with this. By meaning
        // there are four hundred better matches, and every one belongs to somebody else.
        var found = await SearchAsync(small, "quarterly totals");

        found.ShouldHaveSingleItem().DocumentName.ShouldBe("notes.md");
    }

    [Fact]
    public async Task The_closest_passage_is_found_however_many_there_are()
    {
        var (_, tenantId) = await scenario.OrganizationWithAsync("needle");
        await FloodAsync(tenantId, "quarterly totals", 400, exactlyAt: 217);

        // An approximate index finds this most of the time, which is what makes it a bad surprise.
        (await SearchAsync(tenantId, "quarterly totals"))[0].Text.ShouldBe("Row 217");
    }

    [Fact]
    public async Task An_exact_code_is_found_by_its_words()
    {
        var (client, tenantId) = await scenario.OrganizationWithAsync("codes");
        await scenario.UploadAsync(client, tenantId, "parts.md", "# Parts\n\nReplace the seal with SKU-8841 every year.");

        // The fake embedding is a hash, so meaning is noise here and only words can find this.
        (await SearchAsync(tenantId, "What is SKU-8841 for?"))[0].DocumentName.ShouldBe("parts.md");
    }

    [Fact]
    public async Task A_heading_counts_for_more_than_a_passing_mention()
    {
        var (_, tenantId) = await scenario.OrganizationWithAsync(
            "headings",
            "# Guide\n\n## Travel\n\nBook early. Expenses are separate.\n\n## Expenses\n\nSend receipts within 30 days.");

        fixture.Factory.Embeddings.QueryFailure = new HttpRequestException("down");

        (await SearchAsync(tenantId, "expenses"))[0].Breadcrumb!.ShouldEndWith("Expenses");
    }

    [Fact]
    public async Task Losing_the_embedding_provider_still_leaves_search_by_words()
    {
        var (_, tenantId) = await scenario.OrganizationWithAsync("degraded");
        fixture.Factory.Embeddings.QueryFailure = new EmbeddingQuotaException("spent", null, isDailyLimit: true);

        (await SearchAsync(tenantId, "parental leave"))[0].Text.ShouldContain("26 weeks");
    }

    [Fact]
    public async Task A_vector_from_another_model_is_not_compared()
    {
        var (_, tenantId) = await scenario.OrganizationWithAsync("migrated");

        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<QuerioDbContext>().Database
                .ExecuteSqlRawAsync("UPDATE document_chunks SET embedding_model = 'another-model@768'", Token);
        }

        // No shared words either, so with the vectors ruled out nothing is left to find.
        (await SearchAsync(tenantId, "xylophone")).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("it's \\ a 'quoted' & (odd) | <-> question!:*")]
    [InlineData("'; DROP TABLE document_chunks; --")]
    [InlineData("the of and")]
    [InlineData("🙂")]
    public async Task Any_punctuation_is_only_a_question(string question)
    {
        var (_, tenantId) = await scenario.OrganizationWithAsync("punctuation");

        await Should.NotThrowAsync(() => SearchAsync(tenantId, question));
        (await SearchAsync(tenantId, "parental leave")).ShouldNotBeEmpty();
    }

    private async Task<IReadOnlyList<RetrievedPassage>> SearchAsync(Guid tenantId, string question)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantScope>().Establish(tenantId);

        return await scope.ServiceProvider.GetRequiredService<IPassageSearch>().SearchAsync(question, 6, Token);
    }

    /// <summary>Many passages scattered closely around the question's own vector.</summary>
    private async Task FloodAsync(Guid tenantId, string question, int count, int? exactlyAt = null)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantScope>().Establish(tenantId);

        var dbContext = scope.ServiceProvider.GetRequiredService<QuerioDbContext>();
        var embeddings = scope.ServiceProvider.GetRequiredService<IEmbeddingService>();
        var documentId = await dbContext.Documents.Select(document => document.Id).SingleAsync(Token);
        var vector = await embeddings.EmbedQueryAsync(question, Token);

        // Seeded, so a failure can be repeated.
        var random = new Random(20261223);

        for (var index = 0; index < count; index++)
        {
            var nudged = index == exactlyAt
                ? vector
                : [.. vector.Select(value => value + ((random.NextSingle() - 0.5f) * 0.04f))];

            var chunk = DocumentChunk.Create(tenantId, documentId, 1_000 + index, $"Row {index}", null, null, 0, 5, 1);
            chunk.AttachEmbedding(nudged, embeddings.ModelIdentity);
            dbContext.DocumentChunks.Add(chunk);
        }

        await dbContext.SaveChangesAsync(Token);
    }
}
