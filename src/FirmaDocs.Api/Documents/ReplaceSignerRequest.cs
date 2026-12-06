using FirmaDocs.Api.Validation;
using FirmaDocs.Domain.Documents;
using FluentValidation;

namespace FirmaDocs.Api.Documents;

/// <summary>Body of POST /documents/{documentId}/signers/{signerId}/replace: the new signer.</summary>
public sealed record ReplaceSignerRequest(string? Rut, string? Name, string? Email)
{
    /// <summary>The new signer of a request the validator accepted.</summary>
    public NewSigner ToNewSigner() => new(Domain.Documents.Rut.Parse(Rut!), Name!.Trim(), Domain.Documents.Email.Parse(Email!));
}

/// <summary>The same rules as a signer of a received document (ADR 0011); the RUT's uniqueness is the aggregate's (409).</summary>
internal sealed class ReplaceSignerRequestValidator : AbstractValidator<ReplaceSignerRequest>
{
    public ReplaceSignerRequestValidator()
    {
        RuleFor(request => request.Rut)
            .Must(rut => Rut.TryParse(rut, out _))
            .WithMessage("'rut' must be a valid RUT, with its check digit, e.g. 12.345.678-5.");
        RuleFor(request => request.Name).NotEmpty().MaximumLength(Signer.NameMaxLength).WithoutNul();
        RuleFor(request => request.Email)
            .Must(email => Email.TryParse(email, out _))
            .WithMessage("'email' must be a valid email address.");
    }
}
