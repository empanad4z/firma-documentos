using FirmaDocs.Domain.Documents;
using FirmaDocs.Domain.Templates;

namespace FirmaDocs.Application.Templates;

/// <summary>A flow template as the API shows it (ADR 0023).</summary>
/// <param name="Roles">In signing order.</param>
public sealed record TemplateView(
    Guid Id,
    string Name,
    SigningOrder SigningOrder,
    IReadOnlyList<TemplateRoleView> Roles,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt)
{
    public static TemplateView Of(FlowTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        return new(
            template.Id,
            template.Name,
            template.SigningOrder,
            [.. template.Roles.Select(TemplateRoleView.Of)],
            ToMicroseconds(template.CreatedAt),
            ToMicroseconds(template.UpdatedAt));
    }

    // PostgreSQL keeps microseconds, so the answer to POST and PUT reads the same as a later GET.
    private static DateTimeOffset ToMicroseconds(DateTimeOffset value) =>
        value.AddTicks(-(value.UtcTicks % TimeSpan.TicksPerMicrosecond));
}

/// <param name="Signer">The fixed signer of the role, or null when each document says who takes it.</param>
public sealed record TemplateRoleView(string Name, TemplateSignerView? Signer)
{
    public static TemplateRoleView Of(TemplateRole role)
    {
        ArgumentNullException.ThrowIfNull(role);
        return new(
            role.Name,
            role.Signer is { } signer ? new TemplateSignerView(signer.Rut.ToString(), signer.Name, signer.Email.Value) : null);
    }
}

public sealed record TemplateSignerView(string Rut, string Name, string Email);
