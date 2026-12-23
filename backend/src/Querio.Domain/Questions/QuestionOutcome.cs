namespace Querio.Domain.Questions;

/// <summary>
/// How a question ended, as the person who asked it would describe it.
///
/// Uncited is its own outcome rather than a kind of Answered. The product's promise is that every
/// answer can be checked against a passage, so an answer that points at none has to say so.
/// </summary>
public enum QuestionOutcome
{
    /// <summary>Accepted, and an answer is being written.</summary>
    Asking = 10,

    /// <summary>Answered, with at least one passage cited.</summary>
    Answered = 20,

    /// <summary>Answered, but no passage was cited. Shown with a warning.</summary>
    Uncited = 30,

    /// <summary>The documents do not contain the answer.</summary>
    NotFound = 40,

    /// <summary>The person stopped it or left. Counts towards the day, because it was paid for.</summary>
    Stopped = 50,

    /// <summary>
    /// The provider declined the question or ran out of room. Counts towards the day, because the
    /// question brought it about and it was paid for.
    /// </summary>
    CutOff = 55,

    /// <summary>Something on our side broke. Does not count towards the day.</summary>
    Failed = 60,
}
