using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Querio.Domain.Documents;
using Querio.Domain.Questions;
using Querio.Domain.Tenants;

namespace Querio.Infrastructure.Persistence.Configurations;

internal sealed class QuestionConfiguration : IEntityTypeConfiguration<Question>
{
    public void Configure(EntityTypeBuilder<Question> builder)
    {
        builder.ToTable("questions");

        builder.HasKey(question => question.Id);

        builder.Property(question => question.Text)
            .HasMaxLength(QuestionLimits.MaxTextLength)
            .IsRequired();

        builder.Property(question => question.Outcome)
            .HasConversion<int>()
            .IsRequired();

        builder.Property(question => question.AnswerModel)
            .HasMaxLength(Question.MaxAnswerModelLength);

        builder.HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(question => question.TenantId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(question => question.Citations)
            .WithOne()
            .HasForeignKey(citation => citation.QuestionId)
            .OnDelete(DeleteBehavior.Cascade);

        // "How many today", asked on every question.
        builder.HasIndex(question => new { question.TenantId, question.CreatedAt });

        // "My questions here, newest first", which is the history screen.
        builder.HasIndex(question => new { question.TenantId, question.AskedByUserId, question.Id })
            .IsDescending(false, false, true);
    }
}

internal sealed class QuestionCitationConfiguration : IEntityTypeConfiguration<QuestionCitation>
{
    public void Configure(EntityTypeBuilder<QuestionCitation> builder)
    {
        builder.ToTable("question_citations");

        builder.HasKey(citation => citation.Id);

        // Goes with the passage, so deleting a document leaves no trace of it in anyone's history
        // beyond the answer they were already given.
        builder.HasOne<DocumentChunk>()
            .WithMany()
            .HasForeignKey(citation => citation.ChunkId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(citation => new { citation.QuestionId, citation.Number })
            .IsUnique();

        builder.HasIndex(citation => citation.ChunkId);
    }
}
