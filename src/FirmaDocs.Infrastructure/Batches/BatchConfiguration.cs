using FirmaDocs.Domain.Batches;
using FirmaDocs.Domain.Clients;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FirmaDocs.Infrastructure.Batches;

internal sealed class BatchConfiguration : IEntityTypeConfiguration<Batch>
{
    public void Configure(EntityTypeBuilder<Batch> builder)
    {
        builder.ToTable("batches");

        builder.HasKey(batch => batch.Id);
        builder.Property(batch => batch.Id).ValueGeneratedNever();

        // ADR 0025: of two dispatchers that finish the same batch, only the first saves, so its notice goes out once.
        builder.Property(batch => batch.FinishedAt).IsConcurrencyToken();

        builder.HasOne<Client>()
            .WithMany()
            .HasForeignKey(batch => batch.ClientId)
            .OnDelete(DeleteBehavior.Restrict);

        // The listing starts by client (ADR 0008) and pages by (created_at, id), newest first (ADR 0019).
        builder.HasIndex(batch => new { batch.ClientId, batch.CreatedAt, batch.Id });

        // The periodic check looks only at the batches that have not finished (ADR 0025).
        builder.HasIndex(batch => batch.CreatedAt).HasFilter("finished_at IS NULL");
    }
}
