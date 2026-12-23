using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using Querio.Application.Common.Abstractions;

namespace Querio.Infrastructure.Answers;

/// <summary>Answers from a locally-run Ollama, for development. One JSON object per line.</summary>
internal sealed class OllamaAnswerGenerator(HttpClient client, IOptions<OllamaAnswerOptions> options) : IAnswerGenerator
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly OllamaAnswerOptions options = options.Value;

    public string ModelIdentity => options.Model;

    public async IAsyncEnumerable<string> StreamAsync(
        AnswerPrompt prompt,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(prompt);

        using var request = new HttpRequestMessage(HttpMethod.Post, "api/chat")
        {
            Content = JsonContent.Create(
                new ChatRequest(
                    options.Model,
                    [new Message("system", prompt.Instructions), new Message("user", prompt.Content)],
                    Stream: true,
                    // Reasoning first makes a laptop silent for a minute before the first word.
                    Think: false,
                    new ChatOptions(0, options.MaxOutputTokens, options.ContextTokens)),
                options: Json),
        };

        using var response = await AnswerTransport.SendAsync(client, request, cancellationToken);
        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);

        var chunks = JsonSerializer.DeserializeAsyncEnumerable<ChatResponse>(
            body,
            topLevelValues: true,
            Json,
            cancellationToken);

        await foreach (var chunk in AnswerTransport.GuardAsync(chunks, cancellationToken))
        {
            if (chunk?.Error is { } error)
            {
                throw new AnswerProviderException(AnswerProviderException.Unavailable, new HttpRequestException(error));
            }

            if (chunk?.Message?.Content is { Length: > 0 } text)
            {
                yield return text;
            }

            if (chunk?.DoneReason == "length")
            {
                throw new AnswerProviderException(AnswerProviderException.CutShort);
            }
        }
    }

    private sealed record ChatRequest(
        string Model,
        IReadOnlyList<Message> Messages,
        bool Stream,
        bool Think,
        ChatOptions Options);

    private sealed record ChatOptions(
        [property: JsonPropertyName("temperature")] double Temperature,
        [property: JsonPropertyName("num_predict")] int MaxOutputTokens,
        [property: JsonPropertyName("num_ctx")] int ContextTokens);

    private sealed record Message(string Role, string? Content);

    private sealed record ChatResponse(
        Message? Message,
        string? Error,
        [property: JsonPropertyName("done_reason")] string? DoneReason);
}
