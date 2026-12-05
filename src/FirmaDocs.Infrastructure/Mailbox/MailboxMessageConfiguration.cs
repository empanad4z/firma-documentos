using FirmaDocs.Application.Documents;
using FirmaDocs.Application.Mailbox;
using FirmaDocs.Domain.Documents;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FirmaDocs.Infrastructure.Mailbox;

/// <summary>
/// The demo mailbox represents the signers' inboxes, which are outside the platform, so it has no tenant filter:
/// its endpoint is anonymous and disabled outside the demo (ADR 0007).
/// </summary>
internal sealed class MailboxMessageConfiguration : IEntityTypeConfiguration<MailboxMessage>
{
    public void Configure(EntityTypeBuilder<MailboxMessage> builder)
    {
        builder.ToTable("demo_mailbox");

        builder.HasKey(message => message.Id);
        builder.Property(message => message.Id).ValueGeneratedNever();
        builder.Property(message => message.To).HasMaxLength(Email.MaxLength);
        builder.Property(message => message.SignerName).HasMaxLength(Signer.NameMaxLength);
        builder.Property(message => message.DocumentTitle).HasMaxLength(Document.TitleMaxLength);
        builder.Property(message => message.Token).HasMaxLength(SignerToken.Length);

        builder.HasOne<Document>()
            .WithMany()
            .HasForeignKey(message => message.DocumentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
