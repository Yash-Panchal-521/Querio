using System.Runtime.CompilerServices;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Querio.Application.Common.Abstractions;
using Querio.Application.Common.Extensions;
using Querio.Domain.Common.Errors;
using Querio.Domain.Documents;
using Querio.Domain.Questions;

namespace Querio.Application.Questions.AskQuestion;

internal sealed partial class AskQuestionCommandHandler(
    IQuerioDbContext dbContext,
    IPassageSearch search,
    IAnswerGenerator generator,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    ILogger<AskQuestionCommandHandler> logger) : ICommandHandler<AskQuestionCommand, PendingAnswer>
{
    /// <summary>
    /// Longest silence before giving up. Between fragments rather than overall, because a long
    /// answer that is still arriving is not a problem. Generous because a local model on a laptop
    /// can take most of a minute over its first word; a hosted one takes a second or two.
    /// </summary>
    private static readonly TimeSpan LongestSilence = TimeSpan.FromMinutes(2);

    public async ValueTask<PendingAnswer> Handle(AskQuestionCommand command, CancellationToken cancellationToken)
    {
        Guid? askedBy = command.FromVisitor
            ? null
            : await currentUser.RequireUserIdAsync(dbContext, cancellationToken);

        var anythingToSearch = await dbContext.Documents
            .AnyAsync(document => document.Status == DocumentStatus.Ready, cancellationToken);

        if (!anythingToSearch)
        {
            throw new ConflictException(
                "There is nothing to search yet. Upload a document, or wait for one to finish processing.",
                "question.no_documents");
        }

        var question = Question.Ask(command.TenantId, askedBy, command.Text.Trim());
        var remaining = await SpendOneAsync(question, cancellationToken);

        try
        {
            var passages = await search.SearchAsync(question.Text, QuestionLimits.PassagesPerAnswer, cancellationToken);

            return new PendingAnswer(WriteAsync(question, passages, remaining, cancellationToken));
        }
        catch (Exception)
        {
            // Leaving during the search is the same as leaving during the answer. If it were free, a
            // script could ask and hang up all day, and each time spend a shared embedding.
            if (cancellationToken.IsCancellationRequested)
            {
                question.Stop();
            }
            else
            {
                question.Fail();
            }

            await dbContext.SaveChangesAsync(CancellationToken.None);

            throw;
        }
    }

    /// <summary>
    /// Records the question, then counts. The other order would let several people asking at once
    /// all read "49 of 50" and all go through.
    /// </summary>
    private async Task<int> SpendOneAsync(Question question, CancellationToken cancellationToken)
    {
        dbContext.Questions.Add(question);
        await dbContext.SaveChangesAsync(cancellationToken);

        // From here the row exists, so leaving must not skip the code that settles it.
        var used = await dbContext.Questions.CountTodayAsync(timeProvider, CancellationToken.None);

        if (used > QuestionLimits.MaxPerTenantPerDay)
        {
            dbContext.Questions.Remove(question);
            await dbContext.SaveChangesAsync(CancellationToken.None);

            throw new QuestionLimitException();
        }

        return QuestionLimits.MaxPerTenantPerDay - used;
    }

    private async IAsyncEnumerable<AnswerEvent> WriteAsync(
        Question question,
        IReadOnlyList<RetrievedPassage> passages,
        int remaining,
        CancellationToken requestAborted,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var stopped = CancellationTokenSource.CreateLinkedTokenSource(requestAborted, cancellationToken);

        var settled = false;

        try
        {
            yield return new SourcesFound(
                [.. passages.Select((passage, index) => new AnswerSource(
                    index + 1,
                    passage.DocumentId,
                    passage.DocumentName,
                    passage.Breadcrumb,
                    passage.PageNumber,
                    passage.Text))]);

            var reader = new AnswerReader(passages.Count);
            string? failure = null;
            var spent = false;

            if (passages.Count > 0)
            {
                using var silence = CancellationTokenSource.CreateLinkedTokenSource(stopped.Token);

                await using var fragments = generator
                    .StreamAsync(AnswerPrompts.Build(question.Text, passages), silence.Token)
                    .GetAsyncEnumerator(silence.Token);

                while (true)
                {
                    silence.CancelAfter(LongestSilence);

                    // Kept to the one call that can fail: an iterator may not yield from inside a
                    // try block that has a catch.
                    try
                    {
                        if (!await fragments.MoveNextAsync())
                        {
                            break;
                        }
                    }
                    catch (AnswerProviderException exception)
                    {
                        LogInterrupted(logger, question.Id, exception);
                        failure = exception.Message;
                        spent = exception.WasSpent;

                        break;
                    }
                    catch (OperationCanceledException exception) when (!stopped.IsCancellationRequested)
                    {
                        LogInterrupted(logger, question.Id, exception);
                        failure = AnswerProviderException.Unavailable;

                        break;
                    }

                    foreach (var happened in reader.Read(fragments.Current))
                    {
                        yield return happened;
                    }

                    if (reader.FoundNothing)
                    {
                        break;
                    }
                }

                foreach (var happened in reader.Complete())
                {
                    yield return happened;
                }
            }

            if (failure is null && passages.Count > 0 && !reader.FoundNothing && reader.Answer.Length == 0)
            {
                failure = AnswerProviderException.Unavailable;
            }

            if (spent)
            {
                question.CutOff();
            }
            else if (failure is not null)
            {
                question.Fail();
            }
            else if (passages.Count == 0 || reader.FoundNothing)
            {
                question.NotFound();
            }
            else
            {
                question.Complete(
                    reader.Answer,
                    generator.ModelIdentity,
                    await StillThereAsync(reader.Cited.ToDictionary(number => number, number => passages[number - 1].ChunkId)));
            }

            // Not cancellable: the answer has been written, so a closing tab must not lose it.
            await dbContext.SaveChangesAsync(CancellationToken.None);
            settled = true;

            yield return failure is null
                ? new AnswerFinished(question.Id, question.Outcome, remaining)
                : new AnswerInterrupted(failure);
        }
        finally
        {
            if (!settled)
            {
                // Straight to the row rather than through the tracker: if saving the answer is what
                // failed, saving again would only repeat whatever it could not store.
                await dbContext.Questions
                    .Where(row => row.Id == question.Id)
                    .ExecuteUpdateAsync(
                        row => row
                            .SetProperty(stored => stored.Outcome, QuestionOutcome.Stopped)
                            .SetProperty(stored => stored.UpdatedAt, timeProvider.GetUtcNow()),
                        CancellationToken.None);
            }
        }
    }

    /// <summary>
    /// An answer takes long enough to write that a document can be deleted meanwhile, and a
    /// citation cannot be stored against a passage that is gone.
    /// </summary>
    private async Task<IReadOnlyDictionary<int, Guid?>> StillThereAsync(IReadOnlyDictionary<int, Guid> cited)
    {
        var wanted = cited.Values.ToArray();

        var existing = await dbContext.DocumentChunks
            .Where(chunk => wanted.Contains(chunk.Id))
            .Select(chunk => chunk.Id)
            .ToListAsync(CancellationToken.None);

        return cited.ToDictionary(pair => pair.Key, pair => existing.Contains(pair.Value) ? pair.Value : (Guid?)null);
    }

    [LoggerMessage(
        EventId = 4500,
        Level = LogLevel.Warning,
        Message = "The answer to question {QuestionId} was interrupted.")]
    private static partial void LogInterrupted(ILogger logger, Guid questionId, Exception exception);
}
