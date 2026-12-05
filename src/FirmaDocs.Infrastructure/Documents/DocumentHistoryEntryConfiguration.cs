using FirmaDocs.Application.Documents;
using FirmaDocs.Domain.Documents;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FirmaDocs.Infrastructure.Documents;

internal sealed class DocumentHistoryEntryConfiguration : IEntityTypeConfiguration<DocumentHistoryEntry>
{
    /// <summary>One entry per version of each document, which is the order the history is read in.</summary>
    public const string VersionIndexName = "ix_document_history_document_id_version";

    public void Configure(EntityTypeBuilder<DocumentHistoryEntry> builder)
    {
        builder.ToTable("document_history");

        builder.HasKey(entry => entry.Id);
        builder.Property(entry => entry.Id).ValueGeneratedNever();

        builder.HasOne<Document>()
            .WithMany()
            .HasForeignKey(entry => entry.DocumentId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Signer>()
            .WithMany()
            .HasForeignKey(entry => entry.SignerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(entry => new { entry.DocumentId, entry.Version }).IsUnique().HasDatabaseName(VersionIndexName);
    }
}
