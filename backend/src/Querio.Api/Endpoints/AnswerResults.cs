using System.Net.ServerSentEvents;
using Querio.Application.Questions;
using Querio.Application.Questions.AskQuestion;

namespace Querio.Api.Endpoints;

/// <summary>Sends an answer as server-sent events, one named event per thing that happens.</summary>
internal static class AnswerResults
{
    public static IResult ToEventStream(this PendingAnswer answer) =>
        TypedResults.ServerSentEvents(NameAsync(answer.Events));

    private static async IAsyncEnumerable<SseItem<AnswerEvent>> NameAsync(IAsyncEnumerable<AnswerEvent> events)
    {
        await foreach (var happened in events)
        {
            yield return new SseItem<AnswerEvent>(happened, happened switch
            {
                SourcesFound => "sources",
                AnswerText => "text",
                AnswerCitation => "citation",
                AnswerFinished => "finished",
                AnswerInterrupted => "interrupted",
                _ => throw new InvalidOperationException($"Unnamed answer event: {happened.GetType().Name}."),
            });
        }
    }
}

internal sealed record AskRequest(string? Text);
