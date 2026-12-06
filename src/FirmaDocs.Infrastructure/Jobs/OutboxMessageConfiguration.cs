using FirmaDocs.Application.Jobs;
using FirmaDocs.Domain.Documents;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FirmaDocs.Infrastructure.Jobs;

/// <summary>
/// The outbox is internal: only the dispatcher, the worker and the notifier read it, by ID or by availability, so it
/// has no tenant filter. Its client_id goes in each queue message and says whose URL a notice goes to.
/// </summary>
internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.HasKey(message => message.Id);
        builder.Property(message => message.Id).ValueGeneratedNever();
        builder.Property(message => message.Type).HasMaxLength(OutboxMessage.TypeMaxLength);
        builder.Property(message => message.TraceId).HasMaxLength(32);
        builder.Property(message => message.LastError).HasMaxLength(OutboxMessage.LastErrorMaxLength);

        // Text, not jsonb: jsonb reorders the keys, and a notice must send the same bytes it signs on every attempt.
        builder.Property(message => message.Payload).HasColumnType("text");

        builder.HasOne<Document>()
            .WithMany()
            .HasForeignKey(message => message.DocumentId)
            .OnDelete(DeleteBehavior.Restrict);

        // The dispatcher looks for due jobs and the notifier for due notices, both only pending ones; the rest stay out
        // of the index.
        builder.HasIndex(message => new { message.Kind, message.AvailableAt })
            .HasFilter($"status = '{nameof(OutboxStatus.Pending)}'");
    }
}
