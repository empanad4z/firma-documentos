using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FirmaDocs.Domain.Documents;
using FluentValidation;

namespace FirmaDocs.Api.Documents;

/// <summary>
/// Shape of a document sent by a client (ADR 0011, first level): 400 with the error of each field. The RUT and the
/// email use the domain's own rules, so each rule exists once. Whether the PDF is readable is checked later, by the
/// worker (ADR 0014).
/// </summary>
public sealed partial class DocumentRequestValidator : AbstractValidator<DocumentRequest>
{
    /// <summary>The client's free data. Larger data belongs in its own system, referenced from here.</summary>
    public const int MetadataMaxBytes = 4096;

    public const string Sequential = "SEQUENTIAL";
    public const string Parallel = "PARALLEL";

    public DocumentRequestValidator(TimeProvider time)
    {
        RuleFor(request => request.Title).NotEmpty().MaximumLength(Document.TitleMaxLength);
        RuleFor(request => request.Description).MaximumLength(Document.DescriptionMaxLength);
        RuleFor(request => request.DocumentType).MaximumLength(Document.DocumentTypeMaxLength);

        RuleFor(request => request.Metadata)
            .Must(metadata => metadata!.Value.ValueKind == JsonValueKind.Object)
            .WithMessage("'metadata' must be a JSON object.")
            .Must(metadata => Encoding.UTF8.GetByteCount(metadata!.Value.GetRawText()) <= MetadataMaxBytes)
            .WithMessage($"'metadata' must have at most {MetadataMaxBytes} bytes.")
            .When(request => request.Metadata is { ValueKind: not JsonValueKind.Null });

        RuleFor(request => request.SigningOrder)
            .NotEmpty()
            .Must(order => order is Sequential or Parallel)
            .WithMessage($"'signingOrder' must be {Sequential} or {Parallel}.");

        RuleFor(request => request.ExpiresAt)
            .Must(value => TryParseExpiration(value, out _))
            .WithMessage("'expiresAt' must be an ISO 8601 date and time with a time zone, e.g. 2026-12-31T23:59:00-03:00.")
            .Must(value => !TryParseExpiration(value, out var expiresAt) || expiresAt > time.GetUtcNow())
            .WithMessage("'expiresAt' must be in the future.")
            .When(request => request.ExpiresAt is not null);

        RuleFor(request => request.Signers)
            .NotNull()
            .Must(signers => signers!.Count is >= 1 and <= Document.MaxSigners)
            .WithMessage($"A document has between 1 and {Document.MaxSigners} signers.");

        RuleForEach(request => request.Signers).ChildRules(signer =>
        {
            signer.RuleFor(s => s.Rut)
                .Must(rut => Rut.TryParse(rut, out _))
                .WithMessage("'rut' must be a valid RUT, with its check digit, e.g. 12.345.678-5.");
            signer.RuleFor(s => s.Name).NotEmpty().MaximumLength(Signer.NameMaxLength);
            signer.RuleFor(s => s.Email)
                .Must(email => Email.TryParse(email, out _))
                .WithMessage("'email' must be a valid email address.");
            signer.RuleFor(s => s.Position).GreaterThanOrEqualTo(1);
        });

        RuleFor(request => request.Signers)
            .Must(HaveDistinctRuts)
            .WithMessage("A RUT cannot appear twice in the same document.")
            .Must((request, signers) => HaveValidPositions(request.SigningOrder, signers!))
            .WithMessage("In SEQUENTIAL every signer needs a 'position' from 1 to the number of signers, without repeating; "
                + "in PARALLEL, positions are optional but follow the same rule if given.")
            .When(request => request.Signers is { Count: > 0 });
    }

    /// <summary>Accepts only dates with an explicit offset or "Z": without one, the moment would depend on the server.</summary>
    public static bool TryParseExpiration(string? value, out DateTimeOffset expiresAt)
    {
        expiresAt = default;
        return value is not null
            && ExplicitOffset().IsMatch(value)
            && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out expiresAt);
    }

    private static bool HaveDistinctRuts(IReadOnlyList<SignerRequest>? signers)
    {
        var ruts = signers!
            .Select(signer => Rut.TryParse(signer.Rut, out var rut) ? rut : null)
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

    [GeneratedRegex(@"(Z|[+-]\d{2}:\d{2})$", RegexOptions.IgnoreCase)]
    private static partial Regex ExplicitOffset();
}
