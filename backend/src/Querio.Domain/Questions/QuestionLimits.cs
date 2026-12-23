namespace Querio.Domain.Questions;

/// <summary>
/// What one organization may ask, and how much of its documents one answer may read.
///
/// The model provider's free allowance is shared by every organization, so without a ceiling per
/// organization the busiest one would spend everybody's day.
/// </summary>
public static class QuestionLimits
{
    public const int MaxTextLength = 500;

    public const int MaxPerTenantPerDay = 50;

    /// <summary>
    /// Passages handed to the model. Enough for an answer that spans two or three sections, few
    /// enough that the relevant one is not buried among near misses.
    /// </summary>
    public const int PassagesPerAnswer = 6;

    /// <summary>How many past questions the history shows.</summary>
    public const int HistoryLength = 20;
}
