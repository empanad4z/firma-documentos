using System.Text.Json;
using FirmaDocs.Domain.Clients;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Domain.Templates;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FirmaDocs.Infrastructure.Templates;

internal sealed class FlowTemplateConfiguration : IEntityTypeConfiguration<FlowTemplate>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public void Configure(EntityTypeBuilder<FlowTemplate> builder)
    {
        builder.ToTable("templates");

        builder.HasKey(template => template.Id);
        builder.Property(template => template.Id).ValueGeneratedNever();
        builder.Property(template => template.Name).HasMaxLength(FlowTemplate.NameMaxLength);

        // ADR 0023: the roles are always read and written with their template and nothing refers to them, so they are
        // one jsonb value instead of a table. Records compare by value, so EF Core sees a replaced list as a change.
        builder.Property(template => template.Roles)
            .HasConversion(
                roles => Serialize(roles),
                json => Deserialize(json),
                new ValueComparer<IReadOnlyList<TemplateRole>>(
                    (left, right) => left!.SequenceEqual(right!),
                    roles => roles.Aggregate(0, (hash, role) => HashCode.Combine(hash, role)),
                    roles => roles.ToList()))
            .HasColumnType("jsonb");

        builder.HasOne<Client>()
            .WithMany()
            .HasForeignKey(template => template.ClientId)
            .OnDelete(DeleteBehavior.Restrict);

        // The listing starts by client (ADR 0008) and pages by (created_at, id), newest first (ADR 0019).
        builder.HasIndex(template => new { template.ClientId, template.CreatedAt, template.Id });
    }

    private static string Serialize(IReadOnlyList<TemplateRole> roles) =>
        JsonSerializer.Serialize(
            roles.Select(role => new RoleJson(
                role.Name,
                role.Signer is { } signer ? new SignerJson(signer.Rut.ToString(), signer.Name, signer.Email.Value) : null)),
            JsonOptions);

    private static List<TemplateRole> Deserialize(string json) =>
        [.. JsonSerializer.Deserialize<List<RoleJson>>(json, JsonOptions)!.Select(role => new TemplateRole(
            role.Name,
            role.Signer is { } signer ? new NewSigner(Rut.Parse(signer.Rut), signer.Name, Email.Parse(signer.Email)) : null))];

    private sealed record RoleJson(string Name, SignerJson? Signer);

    private sealed record SignerJson(string Rut, string Name, string Email);
}
