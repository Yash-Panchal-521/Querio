using Mediator;
using Microsoft.EntityFrameworkCore;
using Querio.Application.Common.Abstractions;
using Querio.Application.Common.Extensions;
using Querio.Domain.Questions;

namespace Querio.Application.Questions.ListQuestions;

internal sealed class ListQuestionsQueryHandler(IQuerioDbContext dbContext, ICurrentUser currentUser)
    : IQueryHandler<ListQuestionsQuery, IReadOnlyList<PastQuestion>>
{
    private static readonly QuestionOutcome[] Shown =
        [QuestionOutcome.Answered, QuestionOutcome.Uncited, QuestionOutcome.NotFound];

    public async ValueTask<IReadOnlyList<PastQuestion>> Handle(
        ListQuestionsQuery query,
        CancellationToken cancellationToken)
    {
        var userId = await currentUser.RequireUserIdAsync(dbContext, cancellationToken);

        // Ids are UUID v7, so ordering by them is ordering by when each was asked.
        var questions = await dbContext.Questions
            .AsNoTracking()
            .Where(question => question.AskedByUserId == userId && Shown.Contains(question.Outcome))
            .OrderByDescending(question => question.Id)
            .Take(QuestionLimits.HistoryLength)
            .Select(question => new { question.Id, question.Text, question.Answer, question.Outcome, question.CreatedAt })
            .ToListAsync(cancellationToken);

        var ids = questions.Select(question => question.Id).ToArray();

        var sources = await dbContext.QuestionCitations
            .AsNoTracking()
            .Where(citation => ids.Contains(citation.QuestionId))
            .Join(
                dbContext.DocumentChunks,
                citation => citation.ChunkId,
                chunk => chunk.Id,
                (citation, chunk) => new { citation, chunk })
            .Join(
                dbContext.Documents,
                pair => pair.chunk.DocumentId,
                document => document.Id,
                (pair, document) => new
                {
                    pair.citation.QuestionId,
                    Source = new AnswerSource(
                        pair.citation.Number,
                        document.Id,
                        document.FileName,
                        pair.chunk.Breadcrumb,
                        pair.chunk.PageNumber,
                        pair.chunk.Text),
                })
            .ToListAsync(cancellationToken);

        var byQuestion = sources.ToLookup(row => row.QuestionId, row => row.Source);

        return
        [
            .. questions.Select(question => new PastQuestion(
                question.Id,
                question.Text,
                question.Answer,
                question.Outcome,
                [.. byQuestion[question.Id].OrderBy(source => source.Number)],
                question.CreatedAt)),
        ];
    }
}
