using FluentValidation;
using Mediator;
using Querio.Domain.Questions;

namespace Querio.Application.Questions.AskQuestion;

/// <param name="TenantId">Whose documents to answer from.</param>
/// <param name="Text">The question, in plain language.</param>
/// <param name="FromVisitor">Asked through the public demo, so there is no account behind it.</param>
public sealed record AskQuestionCommand(Guid TenantId, string Text, bool FromVisitor = false)
    : ICommand<PendingAnswer>;

/// <summary>
/// An answer that has been accepted and is about to be written.
///
/// Returned rather than streamed from the mediator so that everything that can be refused is
/// refused first, while a proper status code can still be sent.
/// </summary>
public sealed record PendingAnswer(IAsyncEnumerable<AnswerEvent> Events);

internal sealed class AskQuestionCommandValidator : AbstractValidator<AskQuestionCommand>
{
    public AskQuestionCommandValidator()
    {
        RuleFor(command => command.Text)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .WithMessage("Type a question first.")
            .Must(text => text.Trim().Length <= QuestionLimits.MaxTextLength)
            .WithMessage($"Keep the question under {QuestionLimits.MaxTextLength} characters.")
            // The one character Postgres cannot store. Nobody types it.
            .Must(text => !text.Contains('\0', StringComparison.Ordinal))
            .WithMessage("The question contains a character that can't be read. Type it again.");
    }
}
