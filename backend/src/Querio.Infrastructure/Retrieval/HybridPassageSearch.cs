using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pgvector;
using Querio.Application.Common.Abstractions;
using Querio.Application.Questions;
using Querio.Domain.Documents;
using Querio.Infrastructure.Persistence;
using Querio.Infrastructure.Persistence.Converters;

namespace Querio.Infrastructure.Retrieval;

/// <summary>
/// Searches by meaning and by words, then merges the two. See ADR 0008.
///
/// Meaning finds "time off after a birth" under "Parental leave". Words find "clause 14.2" and
/// "SKU-8841", which an embedding blurs into every other clause and code. Each misses what the
/// other is good at.
///
/// Raw SQL is not covered by the tenant filters, so the two rankings name the organization
/// themselves and return nothing but ids. The passages are then loaded through the filtered sets,
/// which means a mistake in the SQL costs an answer rather than another organization's text.
/// </summary>
internal sealed partial class HybridPassageSearch(
    QuerioDbContext dbContext,
    IEmbeddingService embeddings,
    ITenantContext tenantContext,
    ILogger<HybridPassageSearch> logger) : IPassageSearch
{
    /// <summary>How deep each ranking goes before they are merged.</summary>
    private const int Candidates = 30;

    /// <summary>
    /// How long to wait for the question's embedding. Ingestion shares the provider's allowance
    /// and can hold the queue for a minute, which is far longer than anyone waits for an answer.
    /// </summary>
    private static readonly TimeSpan EmbeddingPatience = TimeSpan.FromSeconds(10);

    public async Task<IReadOnlyList<RetrievedPassage>> SearchAsync(
        string question,
        int take,
        CancellationToken cancellationToken)
    {
        var tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("Cannot search without an established organization.");

        var byMeaning = await RankByMeaningAsync(question, tenantId, cancellationToken);
        var byWords = await RankByWordsAsync(question, tenantId, cancellationToken);

        var best = ReciprocalRankFusion.Fuse(byMeaning, byWords).Take(take).ToList();

        var passages = await dbContext.DocumentChunks
            .AsNoTracking()
            .Where(chunk => best.Contains(chunk.Id))
            .Join(
                dbContext.Documents,
                chunk => chunk.DocumentId,
                document => document.Id,
                (chunk, document) => new RetrievedPassage(
                    chunk.Id,
                    document.Id,
                    document.FileName,
                    chunk.Breadcrumb,
                    chunk.PageNumber,
                    chunk.Text))
            .ToListAsync(cancellationToken);

        return [.. passages.OrderBy(passage => best.IndexOf(passage.ChunkId))];
    }

    private async Task<IReadOnlyList<Guid>> RankByMeaningAsync(
        string question,
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        var vector = await EmbedAsync(question, cancellationToken);

        if (vector is null)
        {
            return [];
        }

        var model = embeddings.ModelIdentity;
        var ready = (int)DocumentStatus.Ready;

        // "+ 0" keeps this an exact search. Postgres can only answer it by measuring every one of
        // the organization's passages, which takes milliseconds at the size an organization can
        // reach and cannot miss one. ADR 0008 has the measurements.
        return await dbContext.Database
            .SqlQuery<Guid>(
                $"""
                SELECT c.id AS "Value"
                FROM document_chunks c
                JOIN documents d ON d.id = c.document_id
                WHERE c.tenant_id = {tenantId}
                  AND c.embedding_model = {model}
                  AND d.status = {ready}
                ORDER BY (c.embedding <=> {vector}) + 0, c.id
                LIMIT {Candidates}
                """)
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Any of the question's words, best match first. Not all of them: "how long is parental
    /// leave" would otherwise need a passage that also says "long".
    /// </summary>
    private async Task<IReadOnlyList<Guid>> RankByWordsAsync(
        string question,
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        var ready = (int)DocumentStatus.Ready;

        return await dbContext.Database
            .SqlQuery<Guid>(
                $"""
                WITH asked AS (
                    SELECT string_agg(
                        '''' || replace(replace(lexeme, '\', '\\'), '''', '''''') || '''',
                        ' | ')::tsquery AS words
                    FROM unnest(to_tsvector('english'::regconfig, {question}))
                )
                SELECT c.id AS "Value"
                FROM asked, document_chunks c
                JOIN documents d ON d.id = c.document_id
                WHERE c.tenant_id = {tenantId}
                  AND d.status = {ready}
                  AND c.search_vector @@ asked.words
                ORDER BY ts_rank_cd(c.search_vector, asked.words) DESC, c.id
                LIMIT {Candidates}
                """)
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Null when the provider cannot embed the question in time. Searching by words alone is a
    /// worse answer; refusing to search at all is none.
    /// </summary>
    private async Task<HalfVector?> EmbedAsync(string question, CancellationToken cancellationToken)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        patience.CancelAfter(EmbeddingPatience);

        try
        {
            return EmbeddingConversion.ToStored(await embeddings.EmbedQueryAsync(question, patience.Token));
        }
        catch (Exception exception) when (
            !cancellationToken.IsCancellationRequested
            && exception is EmbeddingQuotaException or HttpRequestException or OperationCanceledException)
        {
            LogWordsOnly(logger, exception);

            return null;
        }
    }

    [LoggerMessage(
        EventId = 4510,
        Level = LogLevel.Warning,
        Message = "The question could not be embedded, so this search used words alone.")]
    private static partial void LogWordsOnly(ILogger logger, Exception exception);
}
