using FirmaDocs.Application.Jobs;
using FirmaDocs.Domain.Documents;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FirmaDocs.Infrastructure.Jobs;

/// <summary>
/// The outbox is internal: only the dispatcher and the worker read it, by job ID or by availability, so it has no
/// tenant filter. Its client_id goes in each queue message.
/// </summary>
internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.HasKey(message => message.Id);
        builder.Property(message => message.Id).ValueGeneratedNever();
        builder.Property(message => message.Type).HasMaxLength(OutboxMessage.TypeMaxLength);
        builder.Property(message => message.TraceId).HasMaxLength(32);

        builder.HasOne<Document>()
            .WithMany()
            .HasForeignKey(message => message.DocumentId)
            .OnDelete(DeleteBehavior.Restrict);

        // The dispatcher looks only for pending messages that are due; the rest stay out of the index.
        builder.HasIndex(message => message.AvailableAt)
            .HasFilter($"status = '{nameof(OutboxStatus.Pending)}'");
    }
}
