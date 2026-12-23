using System.Net;
using System.Net.Http.Json;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using Querio.Application.Common.Abstractions;

namespace Querio.Infrastructure.Answers;

/// <summary>Answers from Gemini's native API, streamed. See ADR 0009.</summary>
internal sealed class GeminiAnswerGenerator(HttpClient client, IOptions<GeminiAnswerOptions> options) : IAnswerGenerator
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly GeminiAnswerOptions options = options.Value;

    public string ModelIdentity => options.Model;

    public async IAsyncEnumerable<string> StreamAsync(
        AnswerPrompt prompt,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(prompt);

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"v1beta/models/{options.Model}:streamGenerateContent?alt=sse")
        {
            Content = JsonContent.Create(
                new GenerateRequest(
                    new Content([new Part(prompt.Instructions)]),
                    [new Content([new Part(prompt.Content)], "user")],
                    new GenerationConfig(options.MaxOutputTokens, Temperature: 0)),
                options: Json),
        };

        using var response = await AnswerTransport.SendAsync(client, request, cancellationToken);
        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);

        var chunks = SseParser
            .Create(body, (_, data) => JsonSerializer.Deserialize<GenerateResponse>(data, Json))
            .EnumerateAsync(cancellationToken);

        await foreach (var chunk in AnswerTransport.GuardAsync(chunks, cancellationToken))
        {
            if (chunk.Data?.PromptFeedback?.BlockReason is { } blockReason)
            {
                throw new AnswerProviderException(
                    AnswerProviderException.Blocked,
                    new HttpRequestException($"Prompt blocked: {blockReason}"));
            }

            var candidate = chunk.Data?.Candidates is { Count: > 0 } candidates ? candidates[0] : null;

            foreach (var part in candidate?.Content?.Parts ?? [])
            {
                // Reasoning summaries arrive in the same stream, and are not the answer.
                if (part.Text is { Length: > 0 } text && part.Thought is not true)
                {
                    yield return text;
                }
            }

            switch (candidate?.FinishReason)
            {
                case null or "STOP" or "FINISH_REASON_UNSPECIFIED":
                    break;

                case "MAX_TOKENS":
                    throw new AnswerProviderException(AnswerProviderException.CutShort);

                default:
                    throw new AnswerProviderException(
                        AnswerProviderException.Blocked,
                        new HttpRequestException($"Finished early: {candidate.FinishReason}"));
            }
        }
    }

    private sealed record GenerateRequest(
        Content SystemInstruction,
        IReadOnlyList<Content> Contents,
        GenerationConfig GenerationConfig);

    private sealed record GenerationConfig(int MaxOutputTokens, double Temperature);

    private sealed record Content(IReadOnlyList<Part>? Parts, string? Role = null);

    private sealed record Part(string? Text, bool? Thought = null);

    private sealed record GenerateResponse(IReadOnlyList<Candidate>? Candidates, PromptFeedback? PromptFeedback);

    private sealed record Candidate(Content? Content, string? FinishReason);

    private sealed record PromptFeedback(string? BlockReason);
}
