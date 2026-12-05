using FirmaDocs.Domain.Clients;
using FirmaDocs.Domain.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FirmaDocs.Infrastructure.Authentication;

internal sealed class ApiKeyConfiguration : IEntityTypeConfiguration<ApiKey>
{
    public void Configure(EntityTypeBuilder<ApiKey> builder)
    {
        // A key belongs to exactly one owner: a client or a support agent.
        builder.ToTable(table => table.HasCheckConstraint(
            "ck_api_keys_single_owner",
            "(client_id IS NULL) <> (support_agent_id IS NULL)"));

        builder.HasKey(key => key.Id);
        builder.Property(key => key.Id).ValueGeneratedNever();

        // Every request looks up its key by hash (ADR 0007).
        builder.HasIndex(key => key.KeyHash).IsUnique();
        builder.Property(key => key.KeyPrefix).HasMaxLength(ApiKeyFormat.DisplayPrefixLength);
        builder.Ignore(key => key.IsRevoked);

        builder.HasOne<Client>()
            .WithMany()
            .HasForeignKey(key => key.ClientId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<SupportAgent>()
            .WithMany()
            .HasForeignKey(key => key.SupportAgentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
