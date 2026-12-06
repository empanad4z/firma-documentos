using FirmaDocs.Domain.Documents;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FirmaDocs.Infrastructure.Documents;

internal sealed class SignerConfiguration : IEntityTypeConfiguration<Signer>
{
    // "99999999-K", the longest normalized RUT.
    private const int RutMaxLength = 10;

    public void Configure(EntityTypeBuilder<Signer> builder)
    {
        builder.ToTable("signers");

        builder.HasKey(signer => signer.Id);
        builder.Property(signer => signer.Id).ValueGeneratedNever();

        builder.Property(signer => signer.Rut)
            .HasConversion(rut => rut.ToString(), value => Rut.Parse(value))
            .HasMaxLength(RutMaxLength);
        builder.Property(signer => signer.Email)
            .HasConversion(email => email.Value, value => Email.Parse(value))
            .HasMaxLength(Email.MaxLength);
        builder.Property(signer => signer.Name).HasMaxLength(Signer.NameMaxLength);
        builder.Property(signer => signer.Role).HasMaxLength(Signer.RoleMaxLength);
        builder.Property(signer => signer.SignatureReceipt).HasMaxLength(SignatureReceipt.IdMaxLength);
        builder.Property(signer => signer.RejectionReason).HasMaxLength(Signer.RejectionReasonMaxLength);

        // A replaced signer keeps its row and its position, which its replacement takes (docs/estados.md).
        builder.HasIndex(signer => new { signer.DocumentId, signer.Position })
            .IsUnique()
            .HasFilter("status <> 'Replaced'");

        // Listings filter by signer (requirement "5. Gestión de documentos").
        builder.HasIndex(signer => signer.Rut);
        builder.HasIndex(signer => signer.Email);

        // A signer is found by the hash of its token (ADR 0007); only the current one is stored (ADR 0016).
        builder.Property(signer => signer.TokenHash).HasMaxLength(Signer.TokenHashLength);
        builder.HasIndex(signer => signer.TokenHash).IsUnique();
    }
}
