using Mediator;
using Querio.Api.Common.Authorization;
using Querio.Api.Common.Endpoints;
using Querio.Api.Common.RateLimiting;
using Querio.Application.Questions.AskQuestion;
using Querio.Application.Questions.ListQuestions;

namespace Querio.Api.Endpoints;

internal sealed class QuestionEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints
            .MapGroup($"/api/v1/tenants/{{{TenantPolicies.TenantRouteKey}:guid}}/questions")
            .WithTags("Questions")
            .RequireAuthorization();

        group.MapPost("", async (
                Guid tenantId,
                AskRequest request,
                IMediator mediator,
                CancellationToken cancellationToken) =>
            {
                var answer = await mediator.Send(
                    new AskQuestionCommand(tenantId, request.Text ?? string.Empty),
                    cancellationToken);

                return answer.ToEventStream();
            })
            .WithName("AskQuestion")
            .WithSummary("Answers a question from the organization's documents, streamed with its citations.")
            .RequireAuthorization(TenantPolicies.Member)
            .RequireRateLimiting(RateLimitPolicies.Question)
            .Produces(StatusCodes.Status200OK, contentType: "text/event-stream");

        group.MapGet("", async (
                Guid tenantId,
                IMediator mediator,
                CancellationToken cancellationToken) =>
                TypedResults.Ok(await mediator.Send(new ListQuestionsQuery(tenantId), cancellationToken)))
            .WithName("ListQuestions")
            .WithSummary("Returns the caller's own recent questions, newest first.")
            .RequireAuthorization(TenantPolicies.Member)
            .Produces<IReadOnlyList<PastQuestion>>();
    }
}
