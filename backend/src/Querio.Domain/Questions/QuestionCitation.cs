using Querio.Domain.Common;

namespace Querio.Domain.Questions;

/// <summary>
/// One passage an answer pointed at.
///
/// A reference to the passage, never a copy of it. Deleting a document promises that its content
/// is gone, and a quotation kept here would quietly break that promise.
/// </summary>
public sealed class QuestionCitation : Entity, IHasTenant
{
    private QuestionCitation()
    {
    }

    internal QuestionCitation(Guid tenantId, Guid questionId, int number, Guid chunkId)
    {
        TenantId = tenantId;
        QuestionId = questionId;
        Number = number;
        ChunkId = chunkId;
    }

    public Guid TenantId { get; private set; }

    public Guid QuestionId { get; private set; }

    /// <summary>The number shown in the answer, as in "[2]".</summary>
    public int Number { get; private set; }

    public Guid ChunkId { get; private set; }
}
