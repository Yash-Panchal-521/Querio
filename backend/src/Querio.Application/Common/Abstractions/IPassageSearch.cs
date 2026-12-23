namespace Querio.Application.Common.Abstractions;

/// <summary>Finds the passages most likely to answer a question, within the current organization.</summary>
public interface IPassageSearch
{
    /// <returns>Best first. Empty when the organization has nothing searchable.</returns>
    Task<IReadOnlyList<RetrievedPassage>> SearchAsync(string question, int take, CancellationToken cancellationToken);
}

/// <summary>A passage with everything needed to cite it.</summary>
public sealed record RetrievedPassage(
    Guid ChunkId,
    Guid DocumentId,
    string DocumentName,
    string? Breadcrumb,
    int? PageNumber,
    string Text);
