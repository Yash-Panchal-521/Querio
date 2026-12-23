namespace Querio.Application.Questions;

/// <summary>
/// Merges ranked lists by position rather than by score.
///
/// Cosine distance and text-search rank are not on the same scale, or even on a stable one, so
/// adding them needs weights that would have to be tuned for every model. Positions are always
/// comparable. See ADR 0008.
/// </summary>
public static class ReciprocalRankFusion
{
    /// <summary>
    /// Damps the top of each list so one first place does not beat two good places. Sixty is the
    /// value from the original paper and the usual default.
    /// </summary>
    private const double Damping = 60;

    public static IReadOnlyList<Guid> Fuse(params IReadOnlyList<Guid>[] rankings)
    {
        ArgumentNullException.ThrowIfNull(rankings);

        var scores = new Dictionary<Guid, double>();

        foreach (var ranking in rankings)
        {
            for (var index = 0; index < ranking.Count; index++)
            {
                scores[ranking[index]] = scores.GetValueOrDefault(ranking[index]) + (1 / (Damping + index + 1));
            }
        }

        // The id settles ties, so the same question always reads the same passages.
        return [.. scores.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key).Select(pair => pair.Key)];
    }
}
