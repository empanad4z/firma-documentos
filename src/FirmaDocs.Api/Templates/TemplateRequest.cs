using FirmaDocs.Api.Documents;
using FirmaDocs.Api.Validation;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Domain.Templates;
using FluentValidation;

namespace FirmaDocs.Api.Templates;

/// <summary>
/// Body of POST /templates and PUT /templates/{id}: the whole flow template (ADR 0023). Every field is read as sent, so
/// the validator can answer each wrong field by name (ADR 0011).
/// </summary>
/// <param name="SigningOrder">SEQUENTIAL or PARALLEL.</param>
/// <param name="Roles">In signing order: in SEQUENTIAL, the first role signs first.</param>
public sealed record TemplateRequest(string? Name, string? SigningOrder, IReadOnlyList<TemplateRoleRequest>? Roles)
{
    /// <summary>The definition of a request the validator accepted.</summary>
    public TemplateDefinition ToDefinition() =>
        new(
            Name!.Trim(),
            SigningOrder == DocumentRequestValidator.Sequential ? Domain.Documents.SigningOrder.Sequential : Domain.Documents.SigningOrder.Parallel,
            [.. Roles!.Select(role => new TemplateRole(role.Name!.Trim(), role.Signer?.ToNewSigner()))]);
}

/// <param name="Signer">The person who always takes this role; omitted when each document says who does.</param>
public sealed record TemplateRoleRequest(string? Name, TemplateSignerRequest? Signer);

public sealed record TemplateSignerRequest(string? Rut, string? Name, string? Email)
{
    public NewSigner ToNewSigner() => new(Domain.Documents.Rut.Parse(Rut!), Name!.Trim(), Domain.Documents.Email.Parse(Email!));
}

/// <summary>Shape of a flow template (ADR 0011, first level): 400 with the error of each field.</summary>
internal sealed class TemplateRequestValidator : AbstractValidator<TemplateRequest>
{
    public TemplateRequestValidator()
    {
        RuleFor(request => request.Name).NotEmpty().MaximumLength(FlowTemplate.NameMaxLength).WithoutNul();

        RuleFor(request => request.SigningOrder)
            .NotEmpty()
            .Must(order => order is DocumentRequestValidator.Sequential or DocumentRequestValidator.Parallel)
            .WithMessage($"'signingOrder' must be {DocumentRequestValidator.Sequential} or {DocumentRequestValidator.Parallel}.");

        // Stop: without roles, the count must not run.
        RuleFor(request => request.Roles)
            .Cascade(CascadeMode.Stop)
            .NotNull()
            .Must(roles => roles!.Count is >= 1 and <= FlowTemplate.MaxRoles)
            .WithMessage($"A template has between 1 and {FlowTemplate.MaxRoles} roles.");

        // ChildRules skip a null element, so it needs its own rule.
        RuleForEach(request => request.Roles).NotNull().WithMessage("Each role is an object with its 'name'.");

        RuleForEach(request => request.Roles).ChildRules(role =>
        {
            role.RuleFor(r => r.Name).NotEmpty().MaximumLength(FlowTemplate.RoleNameMaxLength).WithoutNul();
            role.RuleFor(r => r.Signer).ChildRules(signer =>
            {
                signer.RuleFor(s => s!.Rut)
                    .Must(rut => Rut.TryParse(rut, out _))
                    .WithMessage("'rut' must be a valid RUT, with its check digit, e.g. 12.345.678-5.");
                signer.RuleFor(s => s!.Name).NotEmpty().MaximumLength(Signer.NameMaxLength).WithoutNul();
                signer.RuleFor(s => s!.Email)
                    .Must(email => Email.TryParse(email, out _))
                    .WithMessage("'email' must be a valid email address.");
            })
            .When(r => r.Signer is not null);
        });

        RuleFor(request => request.Roles)
            .Must(HaveDistinctNames)
            .WithMessage("A role name cannot appear twice in the same template, whatever its case.")
            .Must(HaveDistinctFixedRuts)
            .WithMessage("A RUT cannot be the fixed signer of two roles.")
            .When(request => request.Roles is { Count: > 0 });
    }

    private static bool HaveDistinctNames(IReadOnlyList<TemplateRoleRequest>? roles)
    {
        var names = roles!.Select(role => role?.Name?.Trim()).OfType<string>().ToList();
        return names.Distinct(StringComparer.OrdinalIgnoreCase).Count() == names.Count;
    }

    private static bool HaveDistinctFixedRuts(IReadOnlyList<TemplateRoleRequest>? roles)
    {
        var ruts = roles!
            .Select(role => Rut.TryParse(role?.Signer?.Rut, out var rut) ? rut : null)
            .OfType<Rut>()
            .ToList();
        return ruts.Distinct().Count() == ruts.Count;
    }
}
