using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NpgsqlTypes;
using Querio.Domain.Documents;
using Querio.Infrastructure.Persistence.Converters;

namespace Querio.Infrastructure.Persistence.Configurations;

internal sealed class DocumentChunkConfiguration : IEntityTypeConfiguration<DocumentChunk>
{
    /// <summary>
    /// A shadow property: the words are Postgres's business, and nothing in the model reads them.
    /// </summary>
    public const string SearchVector = "SearchVector";

    public void Configure(EntityTypeBuilder<DocumentChunk> builder)
    {
        builder.ToTable("document_chunks");

        builder.HasKey(chunk => chunk.Id);

        builder.Property(chunk => chunk.Text)
            .IsRequired();

        builder.Property(chunk => chunk.Breadcrumb)
            .HasMaxLength(DocumentChunk.MaxBreadcrumbLength);

        builder.Property(chunk => chunk.Embedding)
            .HasColumnType($"halfvec({DocumentChunk.EmbeddingDimensions})")
            .HasConversion(EmbeddingConversion.Converter, EmbeddingConversion.Comparer);

        builder.HasOne<Document>()
            .WithMany()
            .HasForeignKey(chunk => chunk.DocumentId)
            .OnDelete(DeleteBehavior.Cascade);

        // Re-ingestion rewrites a document's chunks. The constraint is what makes that safe:
        // a retry that raced itself would otherwise leave two chunks claiming the same place.
        builder.Property(chunk => chunk.EmbeddingModel)
            .HasMaxLength(DocumentChunk.MaxEmbeddingModelLength);

        builder.HasIndex(chunk => new { chunk.DocumentId, chunk.Ordinal })
            .IsUnique();

        builder.HasIndex(chunk => chunk.TenantId);

        // No vector index, on purpose. Search measures every passage an organization has, which is
        // exact and takes milliseconds at this size; ADR 0008 has the numbers and says when that
        // stops being true.

        // Kept up to date by the database rather than by us, so a passage can never be stored
        // without being findable by its words. Headings weigh more than body text: a passage
        // under "Parental leave" is about parental leave even where it never repeats the phrase.
        builder.Property<NpgsqlTsVector>(SearchVector)
            .HasColumnType("tsvector")
            .HasComputedColumnSql(
                "setweight(to_tsvector('english'::regconfig, coalesce(breadcrumb, '')), 'A') || "
                + "setweight(to_tsvector('english'::regconfig, text), 'B')",
                stored: true);

        builder.HasIndex(SearchVector)
            .HasMethod("gin");
    }
}
