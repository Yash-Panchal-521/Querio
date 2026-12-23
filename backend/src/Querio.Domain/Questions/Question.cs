using Querio.Domain.Common;

namespace Querio.Domain.Questions;

/// <summary>
/// One question put to an organization's documents, and what came back.
///
/// Recorded before the answer exists, because the row is also what the daily limit counts. A
/// limit checked first and recorded afterwards lets a burst of simultaneous questions through.
/// </summary>
public sealed class Question : Entity, IAuditable, IHasTenant
{
    public const int MaxAnswerModelLength = 128;

    private readonly List<QuestionCitation> citations = [];

    private Question()
    {
        Text = string.Empty;
    }

    private Question(Guid tenantId, Guid? askedByUserId, string text)
    {
        TenantId = tenantId;
        AskedByUserId = askedByUserId;
        Text = text;
        Outcome = QuestionOutcome.Asking;
    }

    public Guid TenantId { get; private set; }

    /// <summary>Null when a visitor asked through the public demo.</summary>
    public Guid? AskedByUserId { get; private set; }

    public string Text { get; private set; }

    /// <summary>With its citation markers in place. Null until there is one.</summary>
    public string? Answer { get; private set; }

    public QuestionOutcome Outcome { get; private set; }

    /// <summary>Which model wrote the answer.</summary>
    public string? AnswerModel { get; private set; }

    public IReadOnlyCollection<QuestionCitation> Citations => citations;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public static Question Ask(Guid tenantId, Guid? askedByUserId, string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(text.Length, QuestionLimits.MaxTextLength);

        return new Question(tenantId, askedByUserId, text);
    }

    /// <param name="answer">The answer as shown, markers included.</param>
    /// <param name="answerModel">Which model wrote it.</param>
    /// <param name="cited">
    /// Each number the answer used, and the passage it stands for. Null when that passage was
    /// deleted while the answer was being written: it was still cited, but cannot be pointed to.
    /// </param>
    public void Complete(string answer, string answerModel, IReadOnlyDictionary<int, Guid?> cited)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(answer);
        ArgumentException.ThrowIfNullOrWhiteSpace(answerModel);
        ArgumentNullException.ThrowIfNull(cited);

        Answer = answer;
        AnswerModel = answerModel;
        Outcome = cited.Count > 0 ? QuestionOutcome.Answered : QuestionOutcome.Uncited;

        foreach (var (number, chunkId) in cited.OrderBy(pair => pair.Key))
        {
            if (chunkId is { } existing)
            {
                citations.Add(new QuestionCitation(TenantId, Id, number, existing));
            }
        }
    }

    public void NotFound() => Outcome = QuestionOutcome.NotFound;

    public void Stop() => Outcome = QuestionOutcome.Stopped;

    public void CutOff() => Outcome = QuestionOutcome.CutOff;

    public void Fail() => Outcome = QuestionOutcome.Failed;
}
