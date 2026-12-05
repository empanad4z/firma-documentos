using FirmaDocs.Application.Idempotency;
using FirmaDocs.Domain.Clients;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FirmaDocs.Infrastructure.Idempotency;

/// <summary>
/// Read only by its key, which starts with the client, so it needs no tenant filter. The primary key makes two
/// requests with the same key wait for each other: the second fails when the first commits.
/// </summary>
internal sealed class IdempotencyRecordConfiguration : IEntityTypeConfiguration<IdempotencyRecord>
{
    public const string PrimaryKeyName = "pk_idempotency_keys";

    public void Configure(EntityTypeBuilder<IdempotencyRecord> builder)
    {
        builder.ToTable("idempotency_keys");

        builder.HasKey(record => new { record.ClientId, record.Key }).HasName(PrimaryKeyName);
        builder.Property(record => record.Key).HasMaxLength(IdempotencyRecord.KeyMaxLength);
        builder.Property(record => record.Operation).HasMaxLength(50);
        builder.Property(record => record.Fingerprint).HasMaxLength(64).IsFixedLength();
        builder.Property(record => record.Response).HasColumnType("jsonb");

        builder.HasOne<Client>()
            .WithMany()
            .HasForeignKey(record => record.ClientId)
            .OnDelete(DeleteBehavior.Restrict);

        // The dispatcher removes the expired ones.
        builder.HasIndex(record => record.ExpiresAt);
    }
}
