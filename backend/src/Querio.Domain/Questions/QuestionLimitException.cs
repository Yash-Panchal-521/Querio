using System.Globalization;
using Querio.Domain.Common.Errors;

namespace Querio.Domain.Questions;

/// <summary>The organization has asked everything it may ask today.</summary>
public sealed class QuestionLimitException() : QuerioException(
    string.Create(
        CultureInfo.InvariantCulture,
        $"All {QuestionLimits.MaxPerTenantPerDay} of today's questions have been asked. The count starts again at midnight UTC."))
{
    public override ErrorCategory Category => ErrorCategory.RateLimited;

    public override string ErrorCode => "question.daily_limit";
}
