using Microsoft.EntityFrameworkCore;
using Querio.Domain.Questions;

namespace Querio.Application.Questions;

/// <summary>One definition of "today" and of what counts, for the limit and for the usage shown.</summary>
internal static class QuestionCounting
{
    public static Task<int> CountTodayAsync(
        this DbSet<Question> questions,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var midnight = new DateTimeOffset(timeProvider.GetUtcNow().UtcDateTime.Date, TimeSpan.Zero);

        // Our own failures are not charged to the organization. Stopping an answer is.
        return questions.CountAsync(
            question => question.CreatedAt >= midnight && question.Outcome != QuestionOutcome.Failed,
            cancellationToken);
    }
}
