namespace Querio.Infrastructure.Answers;

/// <summary>
/// Which model writes answers. Explicit, like the embedding provider, and chosen separately from
/// it: the two have nothing to agree on, because an answer is text and not a vector.
/// </summary>
public enum AnswerProvider
{
    /// <summary>Hosted, metered, used in production.</summary>
    Gemini = 1,

    /// <summary>Local, unmetered, used in development.</summary>
    Ollama = 2,
}

public sealed class GeminiAnswerOptions
{
    public const string SectionName = "Answers:Gemini";

    /// <summary>
    /// Falls back to the embedding key, which belongs to the same account. A release that needed
    /// a new secret before it could start would be a release that stalls.
    /// </summary>
    public string ApiKey { get; set; } = string.Empty;

    public string BaseAddress { get; set; } = "https://generativelanguage.googleapis.com/";

    /// <summary>
    /// The small Flash model, on purpose. The passages already hold the answer, so what is left
    /// is reading and quoting, and the free tier is far more generous with this one.
    /// </summary>
    public string Model { get; set; } = "gemini-3.5-flash-lite";

    public int MaxOutputTokens { get; set; } = 2_048;
}

public sealed class OllamaAnswerOptions
{
    public const string SectionName = "Answers:Ollama";

    public string BaseAddress { get; set; } = "http://localhost:11434/";

    /// <summary>
    /// Apache-2.0, and small enough to answer on a laptop without a graphics card. Of the four
    /// small models tried, the only one that ignored an instruction planted in a document.
    /// </summary>
    public string Model { get; set; } = "qwen3:4b-instruct";

    public int MaxOutputTokens { get; set; } = 1_024;

    /// <summary>
    /// Room for six full passages, the instructions and the answer. The default is far smaller,
    /// and what does not fit is dropped from the front without a word: the instructions first.
    /// </summary>
    public int ContextTokens { get; set; } = 8_192;
}
