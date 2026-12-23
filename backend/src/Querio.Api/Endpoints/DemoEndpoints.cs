using Mediator;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Querio.Api.Common.Endpoints;
using Querio.Api.Common.RateLimiting;
using Querio.Application.Common.Abstractions;
using Querio.Application.Documents.ListDocuments;
using Querio.Application.Questions.AskQuestion;
using Querio.Domain.Common.Errors;
using Querio.Domain.Documents;

namespace Querio.Api.Endpoints;

/// <summary>
/// One organization, chosen in configuration, that anybody may ask questions of.
///
/// Off unless configured. Visitors can ask and can see the names of the documents they are asking
/// about; there is no way to upload, download, delete or list members from here, and their
/// questions count against that organization's daily limit like anyone else's.
/// </summary>
internal sealed class DemoEndpoints : IEndpoint
{
    private static readonly TimeSpan SummaryLifetime = TimeSpan.FromMinutes(15);

    public void MapEndpoint(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints
            .MapGroup("/api/v1/demo")
            .WithTags("Demo")
            .AllowAnonymous()
            .AddEndpointFilter(async (context, next) =>
            {
                var services = context.HttpContext.RequestServices;

                // The tenant comes from configuration and never from the request, which is what
                // keeps an unauthenticated route from becoming a way into anybody's organization.
                services.GetRequiredService<ITenantScope>().Establish(TenantIn(services));

                return await next(context);
            });

        group.MapGet("", async (
                IMediator mediator,
                IMemoryCache cache,
                IOptions<DemoOptions> options,
                CancellationToken cancellationToken) =>
            {
                var tenantId = options.Value.TenantId!.Value;

                // Anyone can poll this. Remembered for longer than the database takes to fall
                // asleep, so that a crawler cannot spend the month's compute by keeping it awake.
                var names = await cache.GetOrCreateAsync(
                    ("demo-documents", tenantId),
                    async entry =>
                    {
                        entry.AbsoluteExpirationRelativeToNow = SummaryLifetime;

                        var documents = await mediator.Send(new ListDocumentsQuery(tenantId), cancellationToken);

                        return documents
                            .Where(document => document.Status == DocumentStatus.Ready)
                            .Select(document => document.FileName)
                            .ToArray();
                    });

                return TypedResults.Ok(new DemoSummary(names ?? [], options.Value.SuggestedQuestions));
            })
            .WithName("GetDemo")
            .WithSummary("What the public demo can be asked about.")
            .Produces<DemoSummary>();

        group.MapPost("/questions", async (
                AskRequest request,
                IMediator mediator,
                IOptions<DemoOptions> options,
                CancellationToken cancellationToken) =>
            {
                var answer = await mediator.Send(
                    new AskQuestionCommand(options.Value.TenantId!.Value, request.Text ?? string.Empty, FromVisitor: true),
                    cancellationToken);

                return answer.ToEventStream();
            })
            .WithName("AskDemoQuestion")
            .WithSummary("Answers a question from the demo documents. No account needed.")
            .RequireRateLimiting(RateLimitPolicies.DemoQuestion)
            .Produces(StatusCodes.Status200OK, contentType: "text/event-stream");
    }

    private static Guid TenantIn(IServiceProvider services) =>
        services.GetRequiredService<IOptions<DemoOptions>>().Value.TenantId
        ?? throw new NotFoundException("There is no demo here.");

    internal sealed record DemoSummary(IReadOnlyList<string> Documents, IReadOnlyList<string> SuggestedQuestions);
}

internal sealed class DemoOptions
{
    public const string SectionName = "Demo";

    public Guid? TenantId { get; set; }

    public IReadOnlyList<string> SuggestedQuestions { get; set; } = [];
}
