using FirmaDocs.Domain.Clients;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FirmaDocs.Infrastructure.Clients;

internal sealed class ClientConfiguration : IEntityTypeConfiguration<Client>
{
    public void Configure(EntityTypeBuilder<Client> builder)
    {
        builder.HasKey(client => client.Id);
        builder.Property(client => client.Id).ValueGeneratedNever();
        builder.Property(client => client.Name).HasMaxLength(Client.NameMaxLength);

        // Stored escaped, the same form the notifier sends to and the length rule counts (ADR 0020).
        builder.Property(client => client.WebhookUrl)
            .HasMaxLength(Client.WebhookUrlMaxLength)
            .HasConversion(url => url!.AbsoluteUri, value => new Uri(value));
        builder.Property(client => client.WebhookSecret).HasMaxLength(Client.WebhookSecretMaxLength);
    }
}
