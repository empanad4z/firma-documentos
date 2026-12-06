using FirmaDocs.Domain.Batches;
using FirmaDocs.Domain.Clients;
using FirmaDocs.Domain.Documents;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FirmaDocs.Infrastructure.Documents;

internal sealed class DocumentConfiguration : IEntityTypeConfiguration<Document>
{
    public void Configure(EntityTypeBuilder<Document> builder)
    {
        builder.HasKey(document => document.Id);
        builder.Property(document => document.Id).ValueGeneratedNever();

        builder.Property(document => document.Title).HasMaxLength(Document.TitleMaxLength);
        builder.Property(document => document.Description).HasMaxLength(Document.DescriptionMaxLength);
        builder.Property(document => document.DocumentType).HasMaxLength(Document.DocumentTypeMaxLength);
        builder.Property(document => document.Metadata).HasColumnType("jsonb");

        // ADR 0023: only a reference, without a foreign key. The document keeps its own copy of the flow, and the
        // template can be deleted.
        builder.Property(document => document.TemplateId);

        // ADR 0010: the version grows with every change to the document or its signers. xmin would not do,
        // because it does not change when only a signer's row changes.
        builder.Property(document => document.Version).IsConcurrencyToken();

        // Read-only properties are mapped only when named, so EF Core can pass them to the record's constructor.
        builder.ComplexProperty(document => document.OriginalFile, file =>
        {
            file.Property(f => f.Id);
            file.Property(f => f.Sha256).HasMaxLength(DocumentFile.Sha256Length).IsFixedLength();
            file.Property(f => f.Length);
        });

        // Null until the signature that completes the document generates it (ADR 0013).
        builder.ComplexProperty(document => document.SignedFile, file =>
        {
            file.Property(f => f.Id);
            file.Property(f => f.Sha256).HasMaxLength(DocumentFile.Sha256Length).IsFixedLength();
            file.Property(f => f.Length);
        });

        builder.Ignore(document => document.Events);

        builder.HasMany(document => document.Signers)
            .WithOne()
            .HasForeignKey(signer => signer.DocumentId);

        builder.HasOne<Client>()
            .WithMany()
            .HasForeignKey(document => document.ClientId)
            .OnDelete(DeleteBehavior.Restrict);

        // ADR 0024: a batch is never deleted, so its documents can refer to it. The foreign key's index serves the
        // batch's progress and the batchId filter (ADR 0025).
        builder.HasOne<Batch>()
            .WithMany()
            .HasForeignKey(document => document.BatchId)
            .OnDelete(DeleteBehavior.Restrict);

        // Listings start by client (ADR 0008) and page by (created_at, id), newest first (ADR 0019); support's listing
        // covers every client.
        builder.HasIndex(document => new { document.ClientId, document.CreatedAt, document.Id });
        builder.HasIndex(document => new { document.CreatedAt, document.Id });

        // The periodic expiration check looks only at the documents that can still expire (docs/estados.md).
        builder.HasIndex(document => document.ExpiresAt)
            .HasFilter("status IN ('Received', 'InProgress') AND expires_at IS NOT NULL");
    }
}
