using Mediator;
using Querio.Domain.Questions;

namespace Querio.Application.Questions.ListQuestions;

/// <summary>
/// The caller's own recent questions. Not the organization's: what somebody asks about parental
/// leave or a disciplinary policy is nobody else's business, including an administrator's.
/// </summary>
public sealed record ListQuestionsQuery(Guid TenantId) : IQuery<IReadOnlyList<PastQuestion>>;

/// <param name="Id">The stored question.</param>
/// <param name="Text">As it was asked.</param>
/// <param name="Answer">With its "[n]" markers. Null when nothing was found.</param>
/// <param name="Outcome">How it ended.</param>
/// <param name="Sources">Only passages that still exist. Deleting a document removes them here too.</param>
/// <param name="AskedAt">When.</param>
public sealed record PastQuestion(
    Guid Id,
    string Text,
    string? Answer,
    QuestionOutcome Outcome,
    IReadOnlyList<AnswerSource> Sources,
    DateTimeOffset AskedAt);
