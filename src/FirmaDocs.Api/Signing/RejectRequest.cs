using FirmaDocs.Api.Validation;
using FirmaDocs.Domain.Documents;
using FluentValidation;

namespace FirmaDocs.Api.Signing;

/// <summary>Body of POST /signer/reject.</summary>
public sealed record RejectRequest(string? Reason);

internal sealed class RejectRequestValidator : AbstractValidator<RejectRequest>
{
    public RejectRequestValidator() =>
        RuleFor(request => request.Reason)
            .NotEmpty()
            .WithMessage("A rejection needs a reason.")
            .MaximumLength(Signer.RejectionReasonMaxLength)
            .WithoutNul();
}
