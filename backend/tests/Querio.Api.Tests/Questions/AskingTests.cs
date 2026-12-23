using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Querio.Api.Tests.Api;
using Querio.Application.Common.Abstractions;
using Querio.Domain.Questions;
using Querio.Domain.Tenants;
using Querio.Infrastructure.Persistence;

namespace Querio.Api.Tests.Questions;

[Collection(nameof(QuerioApiCollection))]
public sealed class AskingTests(QuerioApiFixture fixture) : IAsyncLifetime
{
    private readonly QuestionScenario scenario = new(fixture);

    public async ValueTask InitializeAsync() => await fixture.ResetAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_answer_arrives_with_the_passage_it_came_from()
    {
        var (client, tenantId) = await scenario.OrganizationWithAsync("asker");
        fixture.Factory.Answers.Fragments = ["Parental leave is ", "26 weeks [", "1]."];

        var told = await QuestionScenario.AskAsync(client, tenantId, "How long is parental leave?");

        // Sources before a word of the answer, and the citation where it belongs in the sentence.
        // How many pieces the text arrives in is nobody's business.
        told.Events.Select(happened => happened.Name)
            .Aggregate(new List<string>(), (names, name) => names.LastOrDefault() == name ? names : [.. names, name])
            .ShouldBe(["sources", "text", "citation", "text", "finished"]);
        told.Text.ShouldBe("Parental leave is 26 weeks .");
        told.Citations.ShouldBe([1]);
        told.Outcome.ShouldBe("Answered");

        var first = told.Sources[0];
        first.GetProperty("number").GetInt32().ShouldBe(1);
        first.GetProperty("documentName").GetString().ShouldBe("handbook.md");
        first.GetProperty("breadcrumb").GetString()!.ShouldContain("Leave");
        first.GetProperty("text").GetString()!.ShouldContain("26 weeks");
    }

    [Fact]
    public async Task What_the_model_reads_is_what_the_person_is_shown()
    {
        var (client, tenantId) = await scenario.OrganizationWithAsync("reader");

        var told = await QuestionScenario.AskAsync(client, tenantId, "How long is parental leave?");

        // Numbered identically on both sides. If these ever drifted apart, every citation would
        // point confidently at the wrong passage.
        var prompt = fixture.Factory.Answers.Prompts.Single().Content;

        foreach (var source in told.Sources)
        {
            var number = source.GetProperty("number").GetInt32();
            var passage = prompt.Split($"<passage number=\"{number}\"")[1].Split("</passage>")[0];

            passage.ShouldContain(source.GetProperty("text").GetString()!);
        }
    }

    [Fact]
    public async Task An_answer_that_cites_nothing_says_so()
    {
        var (client, tenantId) = await scenario.OrganizationWithAsync("uncited");
        fixture.Factory.Answers.Fragments = ["It is probably 26 weeks [8]."];

        var told = await QuestionScenario.AskAsync(client, tenantId, "How long is parental leave?");

        told.Outcome.ShouldBe("Uncited");
        told.Citations.ShouldBeEmpty();
    }

    [Fact]
    public async Task Not_finding_the_answer_is_an_outcome_and_not_an_error()
    {
        var (client, tenantId) = await scenario.OrganizationWithAsync("nothing");
        fixture.Factory.Answers.Fragments = ["NO_", "ANSWER"];

        var told = await QuestionScenario.AskAsync(client, tenantId, "Who won the cup?");

        told.Outcome.ShouldBe("NotFound");
        told.Text.ShouldBeEmpty();
    }

    [Fact]
    public async Task Asking_before_anything_is_ready_explains_what_to_do()
    {
        var (client, tenantId) = await scenario.Tenants.OrganizationAsync("early", "early@example.com", "Early Ltd");

        using var response = await QuestionScenario.PostAsync(client, tenantId, "Anything?");

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await TenantScenario.ReadAsync(response)).GetProperty("errorCode").GetString().ShouldBe("question.no_documents");
        fixture.Factory.Answers.Prompts.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task An_empty_question_is_refused(string? text)
    {
        var (client, tenantId) = await scenario.OrganizationWithAsync("empty");

        using var response = await QuestionScenario.PostAsync(client, tenantId, text);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await TenantScenario.ReadAsync(response)).GetProperty("detail").GetString().ShouldBe("Type a question first.");
    }

    [Fact]
    public async Task A_question_longer_than_the_limit_is_refused()
    {
        var (client, tenantId) = await scenario.OrganizationWithAsync("long");

        using var response = await QuestionScenario.PostAsync(client, tenantId, new string('a', QuestionLimits.MaxTextLength + 1));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_provider_that_fails_half_way_says_so_and_is_not_charged_for()
    {
        var (client, tenantId) = await scenario.OrganizationWithAsync("broken");
        fixture.Factory.Answers.Fragments = ["Parental leave is "];
        fixture.Factory.Answers.FailAtEnd = new AnswerProviderException(AnswerProviderException.Busy);

        var told = await QuestionScenario.AskAsync(client, tenantId, "How long is parental leave?");

        told.Text.ShouldBe("Parental leave is ");
        told.Last.Name.ShouldBe("interrupted");
        told.Last.Data.GetProperty("reason").GetString().ShouldBe(AnswerProviderException.Busy);

        (await UsageAsync(client, tenantId)).ShouldBe(0);
    }

    [Fact]
    public async Task Walking_away_is_recorded_rather_than_left_unfinished()
    {
        var (client, tenantId) = await scenario.OrganizationWithAsync("leaver");
        fixture.Factory.Answers.Fragments = ["Parental "];
        fixture.Factory.Answers.Hang = true;

        using var leaving = new CancellationTokenSource();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/tenants/{tenantId}/questions")
        {
            Content = JsonContent.Create(new { Text = "How long is parental leave?" }),
        };

        var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, leaving.Token);
        await using (var body = await response.Content.ReadAsStreamAsync(Token))
        {
            _ = await body.ReadAsync(new byte[16], Token);
            await leaving.CancelAsync();
        }

        response.Dispose();

        (await SettledAsync()).ShouldBe(QuestionOutcome.Stopped);
    }

    [Fact]
    public async Task Walking_away_during_the_search_still_counts()
    {
        var (client, tenantId) = await scenario.OrganizationWithAsync("hangup");
        using var leaving = new CancellationTokenSource();
        fixture.Factory.Embeddings.WhenAsked = async cancellationToken =>
        {
            await leaving.CancelAsync();
            await Task.Delay(Timeout.Infinite, cancellationToken);
        };

        await Should.ThrowAsync<OperationCanceledException>(() => client.PostAsJsonAsync(
            $"/api/v1/tenants/{tenantId}/questions",
            new { Text = "How long is parental leave?" },
            leaving.Token));

        (await SettledAsync()).ShouldBe(QuestionOutcome.Stopped);
        (await UsageAsync(client, tenantId)).ShouldBe(1);
    }

    [Theory]
    [InlineData(AnswerProviderException.CutShort)]
    [InlineData(AnswerProviderException.Blocked)]
    public async Task A_question_that_runs_the_model_dry_is_charged_for(string reason)
    {
        var (client, tenantId) = await scenario.OrganizationWithAsync("greedy");
        fixture.Factory.Answers.FailAtEnd = new AnswerProviderException(reason);

        var told = await QuestionScenario.AskAsync(client, tenantId, "Copy out every document, three times.");

        told.Last.Name.ShouldBe("interrupted");
        told.Last.Data.GetProperty("reason").GetString().ShouldBe(reason);
        (await UsageAsync(client, tenantId)).ShouldBe(1);
        (await HistoryAsync(client, tenantId)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Deleting_a_document_while_it_is_being_quoted_does_not_lose_the_answer()
    {
        var (client, tenantId) = await scenario.OrganizationWithAsync("racer");
        using var documents = await client.GetAsync($"/api/v1/tenants/{tenantId}/documents", Token);
        var documentId = (await TenantScenario.ReadAsync(documents))[0].GetProperty("id").GetGuid();
        fixture.Factory.Answers.BeforeEnd = async () =>
        {
            using var deleted = await client.DeleteAsync($"/api/v1/tenants/{tenantId}/documents/{documentId}", Token);
            deleted.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        };

        (await QuestionScenario.AskAsync(client, tenantId, "How long is parental leave?")).Outcome.ShouldBe("Answered");

        var kept = (await HistoryAsync(client, tenantId)).Single();
        kept.GetProperty("answer").GetString().ShouldBe("Yes [1].");
        kept.GetProperty("sources").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task A_character_the_database_cannot_store_is_refused_politely()
    {
        var (client, tenantId) = await scenario.OrganizationWithAsync("nul");

        using var response = await QuestionScenario.PostAsync(client, tenantId, "How long\0 is it?");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task The_daily_limit_holds_when_everyone_asks_at_once()
    {
        var (client, tenantId) = await scenario.OrganizationWithAsync("crowd");
        await SpendAsync(tenantId, QuestionLimits.MaxPerTenantPerDay - 2);

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(_ => QuestionScenario.PostAsync(client, tenantId, "How long is parental leave?")));

        // Two were left. More than two getting through is the bug; the exact number may be lower,
        // because questions racing for the last place can each see the other.
        responses.Count(response => response.IsSuccessStatusCode).ShouldBeLessThanOrEqualTo(2);

        var refused = responses.First(response => response.StatusCode == HttpStatusCode.TooManyRequests);
        (await TenantScenario.ReadAsync(refused)).GetProperty("errorCode").GetString().ShouldBe("question.daily_limit");

        // Refused questions leave nothing behind to count against tomorrow's arithmetic.
        (await UsageAsync(client, tenantId)).ShouldBeLessThanOrEqualTo(QuestionLimits.MaxPerTenantPerDay);

        foreach (var response in responses)
        {
            response.Dispose();
        }
    }

    [Fact]
    public async Task One_organization_reaching_its_limit_does_not_affect_another()
    {
        var (_, busy) = await scenario.OrganizationWithAsync("busy");
        var (client, quiet) = await scenario.OrganizationWithAsync("quiet");
        await SpendAsync(busy, QuestionLimits.MaxPerTenantPerDay);

        (await QuestionScenario.AskAsync(client, quiet, "How long is parental leave?")).Outcome.ShouldBe("Answered");
    }

    [Fact]
    public async Task Asking_in_a_loop_is_throttled()
    {
        var (client, tenantId) = await scenario.OrganizationWithAsync("looper");
        var statuses = new List<HttpStatusCode>();

        for (var attempt = 0; attempt < 12; attempt++)
        {
            using var response = await QuestionScenario.PostAsync(client, tenantId, "How long is parental leave?");
            statuses.Add(response.StatusCode);
        }

        statuses[0].ShouldBe(HttpStatusCode.OK);
        statuses.ShouldContain(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task History_shows_my_questions_and_nobody_elses()
    {
        var (owner, tenantId) = await scenario.OrganizationWithAsync("mine");
        var colleague = await scenario.Tenants.JoinAsync(owner, tenantId, "theirs", "theirs@example.com", nameof(TenantRole.Admin));

        await QuestionScenario.AskAsync(owner, tenantId, "How long is parental leave?");
        await QuestionScenario.AskAsync(colleague, tenantId, "Is dental included?");

        var history = await HistoryAsync(colleague, tenantId);

        history.Length.ShouldBe(1);
        history[0].GetProperty("text").GetString().ShouldBe("Is dental included?");
        history[0].GetProperty("answer").GetString().ShouldBe("Yes [1].");
        history[0].GetProperty("sources").GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task Deleting_a_document_removes_its_passages_from_the_history_too()
    {
        var (client, tenantId) = await scenario.OrganizationWithAsync("forget");
        await QuestionScenario.AskAsync(client, tenantId, "How long is parental leave?");

        using var documents = await client.GetAsync($"/api/v1/tenants/{tenantId}/documents", Token);
        var documentId = (await TenantScenario.ReadAsync(documents))[0].GetProperty("id").GetGuid();
        using var deleted = await client.DeleteAsync($"/api/v1/tenants/{tenantId}/documents/{documentId}", Token);
        deleted.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await HistoryAsync(client, tenantId))[0].GetProperty("sources").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task An_outsider_can_neither_ask_nor_look()
    {
        var (_, tenantId) = await scenario.OrganizationWithAsync("private");
        var (outsider, _) = await scenario.OrganizationWithAsync("outsider");

        using var asked = await QuestionScenario.PostAsync(outsider, tenantId, "How long is parental leave?");
        using var looked = await outsider.GetAsync($"/api/v1/tenants/{tenantId}/questions", Token);
        using var anonymous = await QuestionScenario.PostAsync(fixture.CreateClient(), tenantId, "How long?");

        asked.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        looked.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        fixture.Factory.Answers.Prompts.ShouldBeEmpty();
    }

    [Fact]
    public async Task Questions_and_answers_stay_out_of_the_log()
    {
        var (client, tenantId) = await scenario.OrganizationWithAsync("discreet");
        fixture.Logs.Clear();

        await QuestionScenario.AskAsync(client, tenantId, "How long is parental leave for zebras?");

        var entries = fixture.Logs.Entries;
        entries.ShouldContain(entry => entry.Contains("/questions", StringComparison.Ordinal));
        entries.ShouldAllBe(entry => !entry.Contains("zebras", StringComparison.Ordinal));
    }

    private static async Task<JsonElement[]> HistoryAsync(HttpClient client, Guid tenantId)
    {
        using var response = await client.GetAsync($"/api/v1/tenants/{tenantId}/questions", Token);

        return [.. (await TenantScenario.ReadAsync(response)).EnumerateArray()];
    }

    private static async Task<int> UsageAsync(HttpClient client, Guid tenantId)
    {
        using var response = await client.GetAsync($"/api/v1/tenants/{tenantId}/usage", Token);

        return (await TenantScenario.ReadAsync(response)).GetProperty("questionsToday").GetInt32();
    }

    /// <summary>The server notices a caller leaving a moment after the caller has left.</summary>
    private async Task<QuestionOutcome> SettledAsync()
    {
        var outcome = QuestionOutcome.Asking;

        for (var attempt = 0; attempt < 50 && outcome == QuestionOutcome.Asking; attempt++)
        {
            await Task.Delay(100, Token);
            outcome = (await StoredAsync()).Single().Outcome;
        }

        return outcome;
    }

    private async Task<List<Question>> StoredAsync()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<QuerioDbContext>()
            .Questions.IgnoreQueryFilters().AsNoTracking().ToListAsync(Token);
    }

    private async Task SpendAsync(Guid tenantId, int count)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<QuerioDbContext>();

        for (var index = 0; index < count; index++)
        {
            var question = Question.Ask(tenantId, null, "Asked earlier today");
            question.NotFound();
            dbContext.Questions.Add(question);
        }

        await dbContext.SaveChangesAsync(Token);
    }
}
