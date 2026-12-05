using FirmaDocs.Domain.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FirmaDocs.Infrastructure.Support;

internal sealed class SupportAgentConfiguration : IEntityTypeConfiguration<SupportAgent>
{
    public void Configure(EntityTypeBuilder<SupportAgent> builder)
    {
        builder.HasKey(agent => agent.Id);
        builder.Property(agent => agent.Id).ValueGeneratedNever();
        builder.Property(agent => agent.Name).HasMaxLength(SupportAgent.NameMaxLength);
        builder.Property(agent => agent.Email).HasMaxLength(SupportAgent.EmailMaxLength);
        builder.HasIndex(agent => agent.Email).IsUnique();
    }
}
