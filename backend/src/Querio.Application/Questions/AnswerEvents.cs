using Querio.Domain.Questions;

namespace Querio.Application.Questions;

/// <summary>What happens while an answer is written, in the order it happens.</summary>
public abstract record AnswerEvent;

/// <summary>Sent first, so the interface can show what is being read before a word is written.</summary>
public sealed record SourcesFound(IReadOnlyList<AnswerSource> Sources) : AnswerEvent;

public sealed record AnswerText(string Text) : AnswerEvent;

/// <summary>
/// A citation, already checked against the passages that were actually sent. Its own event rather
/// than "[2]" in the text, so that while an answer is arriving nothing has to look for one in half a sentence.
/// </summary>
public sealed record AnswerCitation(int Number) : AnswerEvent;

/// <param name="QuestionId">The stored question.</param>
/// <param name="Outcome">How it ended.</param>
/// <param name="QuestionsLeftToday">For the whole organization.</param>
public sealed record AnswerFinished(Guid QuestionId, QuestionOutcome Outcome, int QuestionsLeftToday) : AnswerEvent;

/// <summary>It broke after the response had begun, when a status code can no longer say so.</summary>
public sealed record AnswerInterrupted(string Reason) : AnswerEvent;

public sealed record AnswerSource(
    int Number,
    Guid DocumentId,
    string DocumentName,
    string? Breadcrumb,
    int? PageNumber,
    string Text);
