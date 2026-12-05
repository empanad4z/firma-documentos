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
        builder.Property(signer => signer.SignatureReceipt).HasMaxLength(SignatureReceipt.IdMaxLength);
        builder.Property(signer => signer.RejectionReason).HasMaxLength(Signer.RejectionReasonMaxLength);

        builder.HasIndex(signer => new { signer.DocumentId, signer.Position }).IsUnique();

        // A signer is found by the hash of its token (ADR 0007); only the current one is stored (ADR 0016).
        builder.Property(signer => signer.TokenHash).HasMaxLength(Signer.TokenHashLength);
        builder.HasIndex(signer => signer.TokenHash).IsUnique();
    }
}
