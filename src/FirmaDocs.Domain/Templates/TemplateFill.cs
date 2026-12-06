using FirmaDocs.Domain.Documents;

namespace FirmaDocs.Domain.Templates;

/// <summary>
/// A template filled with the signers of one document (ADR 0023): the flow to copy into the document, or why the
/// signers sent do not fill it.
/// </summary>
public sealed record TemplateFill
{
    private TemplateFill(SigningOrder signingOrder, IReadOnlyList<NewSigner> signers, IReadOnlyList<TemplateFillError> errors)
    {
        SigningOrder = signingOrder;
        Signers = signers;
        Errors = errors;
    }

    public SigningOrder SigningOrder { get; }

    /// <summary>In the template's order, each with the role it takes; empty when there are errors.</summary>
    public IReadOnlyList<NewSigner> Signers { get; }

    public IReadOnlyList<TemplateFillError> Errors { get; }

    public bool IsValid => Errors.Count == 0;

    internal static TemplateFill Filled(SigningOrder signingOrder, IReadOnlyList<NewSigner> signers) => new(signingOrder, signers, []);

    internal static TemplateFill Invalid(SigningOrder signingOrder, IReadOnlyList<TemplateFillError> errors) => new(signingOrder, [], errors);
}

/// <summary>Why the signers sent do not fill the template; the API answers it with 400 (ADR 0023).</summary>
/// <param name="SignerIndex">The signer sent that is wrong, or null when it is about the signers as a whole.</param>
/// <param name="Field">The wrong field of that signer ("role" or "rut"), or null.</param>
public sealed record TemplateFillError(int? SignerIndex, string? Field, string Message);
