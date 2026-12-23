using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Querio.Application.Common.Abstractions;
using Querio.Infrastructure.Answers;

namespace Querio.Api.Tests.Answers;

/// <summary>Both providers against a stub transport: what is sent, and what each reply becomes.</summary>
public sealed class AnswerGeneratorTests
{
    private static readonly AnswerPrompt Prompt = new("the rules", "the passages");

    [Fact]
    public async Task Gemini_sends_the_rules_apart_from_the_passages_and_the_key_in_a_header()
    {
        var transport = Reply("data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"Hi\"}]},\"finishReason\":\"STOP\"}]}\n\n");

        (await CollectAsync(Gemini(transport))).ShouldBe(["Hi"]);

        transport.Uri!.ToString().ShouldEndWith("models/test-model:streamGenerateContent?alt=sse");
        transport.Uri.Query.ShouldNotContain("key=");

        var sent = JsonDocument.Parse(transport.Body!).RootElement;
        sent.GetProperty("systemInstruction").GetProperty("parts")[0].GetProperty("text").GetString().ShouldBe("the rules");
        sent.GetProperty("contents")[0].GetProperty("role").GetString().ShouldBe("user");
        sent.GetProperty("contents")[0].GetProperty("parts")[0].GetProperty("text").GetString().ShouldBe("the passages");
    }

    [Fact]
    public async Task Gemini_reasoning_is_not_part_of_the_answer()
    {
        var transport = Reply(
            "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"Let me think\",\"thought\":true},{\"text\":\"26 weeks\"}]}}]}\n\n"
            + "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\" [1].\"}]},\"finishReason\":\"STOP\"}],\"usageMetadata\":{}}\n\n");

        (await CollectAsync(Gemini(transport))).ShouldBe(["26 weeks", " [1]."]);
    }

    [Theory]
    [InlineData("data: {\"promptFeedback\":{\"blockReason\":\"SAFETY\"}}\n\n", AnswerProviderException.Blocked)]
    [InlineData("data: {\"candidates\":[{\"finishReason\":\"RECITATION\"}]}\n\n", AnswerProviderException.Blocked)]
    [InlineData("data: {\"candidates\":[{\"finishReason\":\"MAX_TOKENS\"}]}\n\n", AnswerProviderException.CutShort)]
    [InlineData("data: not json\n\n", AnswerProviderException.Unavailable)]
    public async Task Gemini_ending_badly_is_never_passed_off_as_an_answer(string reply, string expected) =>
        (await Should.ThrowAsync<AnswerProviderException>(() => CollectAsync(Gemini(Reply(reply))))).Message.ShouldBe(expected);

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, AnswerProviderException.Busy)]
    [InlineData(HttpStatusCode.ServiceUnavailable, AnswerProviderException.Busy)]
    [InlineData(HttpStatusCode.Forbidden, AnswerProviderException.Unavailable)]
    public async Task A_refusal_becomes_a_sentence_and_keeps_the_details_for_the_log(HttpStatusCode status, string expected)
    {
        var failure = await Should.ThrowAsync<AnswerProviderException>(
            () => CollectAsync(Gemini(Reply("quota details", status))));

        failure.Message.ShouldBe(expected);
        failure.InnerException!.Message.ShouldContain("quota details");
    }

    [Fact]
    public async Task Ollama_reads_one_object_per_line_and_asks_for_room_to_read()
    {
        var transport = Reply(
            "{\"message\":{\"role\":\"assistant\",\"content\":\"26 \"},\"done\":false}\n"
            + "{\"message\":{\"role\":\"assistant\",\"content\":\"weeks\"},\"done\":false}\n"
            + "{\"message\":{\"role\":\"assistant\",\"content\":\"\"},\"done\":true,\"done_reason\":\"stop\"}\n");

        (await CollectAsync(Ollama(transport))).ShouldBe(["26 ", "weeks"]);

        var sent = JsonDocument.Parse(transport.Body!).RootElement;
        sent.GetProperty("messages")[0].GetProperty("role").GetString().ShouldBe("system");
        sent.GetProperty("stream").GetBoolean().ShouldBeTrue();
        sent.GetProperty("options").GetProperty("num_ctx").GetInt32().ShouldBeGreaterThanOrEqualTo(8_192);
    }

    [Theory]
    [InlineData("{\"error\":\"model not found\"}\n", AnswerProviderException.Unavailable)]
    [InlineData("{\"message\":{\"content\":\"26\"},\"done\":true,\"done_reason\":\"length\"}\n", AnswerProviderException.CutShort)]
    public async Task Ollama_ending_badly_is_never_passed_off_as_an_answer(string reply, string expected) =>
        (await Should.ThrowAsync<AnswerProviderException>(() => CollectAsync(Ollama(Reply(reply))))).Message.ShouldBe(expected);

    [Fact]
    public async Task Leaving_is_not_reported_as_the_provider_failing()
    {
        using var left = new CancellationTokenSource();
        await left.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in Gemini(Reply(string.Empty)).StreamAsync(Prompt, left.Token))
            {
            }
        });
    }

    private static async Task<List<string>> CollectAsync(IAnswerGenerator generator)
    {
        var fragments = new List<string>();

        await foreach (var fragment in generator.StreamAsync(Prompt, TestContext.Current.CancellationToken))
        {
            fragments.Add(fragment);
        }

        return fragments;
    }

    private static GeminiAnswerGenerator Gemini(StubTransport transport) =>
        new(Client(transport), Options.Create(new GeminiAnswerOptions { ApiKey = "k", Model = "test-model" }));

    private static OllamaAnswerGenerator Ollama(StubTransport transport) =>
        new(Client(transport), Options.Create(new OllamaAnswerOptions()));

    private static HttpClient Client(StubTransport transport) =>
        new(transport) { BaseAddress = new Uri("https://provider.invalid/") };

    private static StubTransport Reply(string body, HttpStatusCode status = HttpStatusCode.OK) => new(body, status);

    private sealed class StubTransport(string reply, HttpStatusCode status) : HttpMessageHandler
    {
        public Uri? Uri { get; private set; }

        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            Uri = request.RequestUri;
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);

            return new HttpResponseMessage(status) { Content = new StringContent(reply, Encoding.UTF8) };
        }
    }
}
