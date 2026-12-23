namespace Querio.Application.Common.Abstractions;

/// <summary>Writes an answer from a prompt, a fragment at a time.</summary>
public interface IAnswerGenerator
{
    /// <summary>Stored beside every answer, so a change of model is visible in the history.</summary>
    string ModelIdentity { get; }

    /// <exception cref="AnswerProviderException">
    /// The provider refused, broke or cut the answer short. May be thrown part-way through.
    /// </exception>
    IAsyncEnumerable<string> StreamAsync(AnswerPrompt prompt, CancellationToken cancellationToken);
}

/// <param name="Instructions">Ours. Sent where the provider keeps instructions apart from content.</param>
/// <param name="Content">The passages and the question. Not trusted.</param>
public sealed record AnswerPrompt(string Instructions, string Content);

/// <summary>
/// The model could not finish an answer. The message is written for the person who asked, so it
/// can be shown as it is; what the provider actually said belongs in the inner exception.
/// </summary>
public sealed class AnswerProviderException(string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    public const string Busy = "The answering service is busy. Try again in a minute.";

    public const string Unavailable = "The answering service can't be reached. Try again shortly.";

    public const string Blocked = "The answering service declined this question. Try wording it differently.";

    public const string CutShort = "The answer was cut short. Try a narrower question.";

    /// <summary>
    /// Whether the model did the work anyway. Both of these can be brought about on purpose by the
    /// question itself, so treating them as our own failure would make them free to repeat.
    /// </summary>
    public bool WasSpent => Message is Blocked or CutShort;
}
