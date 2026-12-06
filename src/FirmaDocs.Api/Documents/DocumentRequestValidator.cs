using System.Text;
using System.Text.Json;
using FirmaDocs.Api.Validation;
using FirmaDocs.Domain.Documents;
using FluentValidation;

namespace FirmaDocs.Api.Documents;

/// <summary>
/// Shape of a document sent by a client (ADR 0011, first level): 400 with the error of each field. The RUT and the
/// email use the domain's own rules, so each rule exists once. Whether the PDF is readable is checked later, by the
/// worker (ADR 0014). With a template, whether the signers fill its roles is checked when it is read (ADR 0023).
/// </summary>
public sealed class DocumentRequestValidator : AbstractValidator<DocumentRequest>
{
    /// <summary>The client's free data. Larger data belongs in its own system, referenced from here.</summary>
    public const int MetadataMaxBytes = 4096;

    public const string Sequential = "SEQUENTIAL";
    public const string Parallel = "PARALLEL";

    public DocumentRequestValidator(TimeProvider time)
    {
        RuleFor(request => request.Title).NotEmpty().MaximumLength(Document.TitleMaxLength).WithoutNul();
        RuleFor(request => request.Description).MaximumLength(Document.DescriptionMaxLength).WithoutNul();
        RuleFor(request => request.DocumentType).MaximumLength(Document.DocumentTypeMaxLength).WithoutNul();

        RuleFor(request => request.Metadata)
            .Must(metadata => metadata!.Value.ValueKind == JsonValueKind.Object)
            .WithMessage("'metadata' must be a JSON object.")
            .Must(metadata => Encoding.UTF8.GetByteCount(metadata!.Value.GetRawText()) <= MetadataMaxBytes)
            .WithMessage($"'metadata' must have at most {MetadataMaxBytes} bytes.")
            .Must(metadata => !NulCharacter.IsIn(metadata!.Value))
            .WithMessage(NulCharacter.MessageFor("metadata"))
            .When(request => request.Metadata is { ValueKind: not JsonValueKind.Null });

        RuleFor(request => request.TemplateId)
            .Must(id => Guid.TryParse(id, out _))
            .WithMessage("'templateId' must be the id of one of your templates.")
            .When(request => request.TemplateId is not null);

        RuleFor(request => request.SigningOrder)
            .NotEmpty()
            .Must(order => order is Sequential or Parallel)
            .WithMessage($"'signingOrder' must be {Sequential} or {Parallel}.")
            .When(request => request.TemplateId is null);

        RuleFor(request => request.SigningOrder)
            .Null()
            .WithMessage("Do not send 'signingOrder' with 'templateId': the template gives it.")
            .When(request => request.TemplateId is not null);

        RuleFor(request => request.ExpiresAt)
            .Must(value => TryParseExpiration(value, out _))
            .WithMessage("'expiresAt' must be an ISO 8601 date and time with a time zone, e.g. 2026-12-31T23:59:00-03:00.")
            .Must(value => !TryParseExpiration(value, out var expiresAt) || expiresAt > time.GetUtcNow())
            .WithMessage("'expiresAt' must be in the future.")
            .When(request => request.ExpiresAt is not null);

        // Stop: without signers, the count must not run.
        RuleFor(request => request.Signers)
            .Cascade(CascadeMode.Stop)
            .NotNull()
            .Must(signers => signers!.Count is >= 1 and <= Document.MaxSigners)
            .WithMessage($"A document has between 1 and {Document.MaxSigners} signers.")
            .When(request => request.TemplateId is null);

        // With a template, the roles with a fixed signer may be left out, so no signer at all is valid.
        RuleFor(request => request.Signers)
            .Must(signers => signers is null || signers.Count <= Document.MaxSigners)
            .WithMessage($"A document has between 1 and {Document.MaxSigners} signers.")
            .When(request => request.TemplateId is not null);

        // ChildRules skip a null element, so it needs its own rule; the rules over the whole list ignore it.
        RuleForEach(request => request.Signers)
            .NotNull()
            .WithMessage("Each signer is an object with its 'rut', 'name' and 'email'.");

        RuleForEach(request => request.Signers).ChildRules(signer =>
        {
            signer.RuleFor(s => s.Rut)
                .Must(rut => Rut.TryParse(rut, out _))
                .WithMessage("'rut' must be a valid RUT, with its check digit, e.g. 12.345.678-5.");
            signer.RuleFor(s => s.Name).NotEmpty().MaximumLength(Signer.NameMaxLength).WithoutNul();
            signer.RuleFor(s => s.Email)
                .Must(email => Email.TryParse(email, out _))
                .WithMessage("'email' must be a valid email address.");
            signer.RuleFor(s => s.Position).GreaterThanOrEqualTo(1);
            signer.RuleFor(s => s.Role).NotEmpty().MaximumLength(Signer.RoleMaxLength).WithoutNul().When(s => s.Role is not null);
        });

        RuleForEach(request => request.Signers).ChildRules(signer =>
        {
            signer.RuleFor(s => s.Role).NotEmpty().WithMessage("With 'templateId', each signer names the 'role' it takes.");
            signer.RuleFor(s => s.Position).Null().WithMessage("Do not send 'position' with 'templateId': the template's roles give the order.");
        })
        .When(request => request.TemplateId is not null);

        RuleFor(request => request.Signers)
            .Must(HaveDistinctRuts)
            .WithMessage("A RUT cannot appear twice in the same document.")
            .When(request => request.Signers is { Count: > 0 });

        RuleFor(request => request.Signers)
            .Must((request, signers) => HaveValidPositions(request.SigningOrder, signers!))
            .WithMessage("In SEQUENTIAL every signer needs a 'position' from 1 to the number of signers, without repeating; "
                + "in PARALLEL, positions are optional but follow the same rule if given.")
            .When(request => request.Signers is { Count: > 0 } signers
                && signers.All(signer => signer is not null)
                && request.TemplateId is null);
    }

    /// <summary>Accepts only dates with an explicit offset or "Z": without one, the moment would depend on the server.</summary>
    public static bool TryParseExpiration(string? value, out DateTimeOffset expiresAt) => DateTimeInput.TryParse(value, out expiresAt);

    private static bool HaveDistinctRuts(IReadOnlyList<SignerRequest>? signers)
    {
        var ruts = signers!
            .Select(signer => Rut.TryParse(signer?.Rut, out var rut) ? rut : null)
            .OfType<Rut>()
            .ToList();
        return ruts.Distinct().Count() == ruts.Count;
    }

    private static bool HaveValidPositions(string? signingOrder, IReadOnlyList<SignerRequest> signers)
    {
        var given = signers.Count(signer => signer.Position is not null);
        if (given == 0)
        {
            return signingOrder != Sequential;
        }

        return given == signers.Count
            && signers.Select(signer => signer.Position!.Value).Order().SequenceEqual(Enumerable.Range(1, signers.Count));
    }
}
